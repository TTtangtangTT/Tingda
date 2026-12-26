#if VERIFICATION
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;

namespace EchoDesk;

internal static class ModelDownloadChecks
{
    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (request.Method != HttpMethod.Get || request.Content != null || request.Headers.Authorization != null ||
                request.Headers.Referrer != null || request.Headers.Contains("Cookie"))
                throw new InvalidOperationException("Non-public request data");
            return Task.FromResult(answer(request));
        }
    }

    private sealed class Sink(Action<ModelDownload.Update> collect) : IProgress<ModelDownload.Update>
    {
        public void Report(ModelDownload.Update value) => collect(value);
    }

    private sealed class WaitingBody(int length) : MemoryStream(new byte[length])
    {
        public TaskCompletionSource Reading { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            Reading.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return 0;
        }
    }

    internal static async Task RunAsync(string folder, Action<string> log)
    {
        string root = Path.Combine(Path.GetFullPath(folder), "model-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await Task.Run(() => TestAsync(root));
            if (Environment.GetEnvironmentVariable("ECHODESK_TEST_MODEL_SOURCE") is string source)
            {
                var seen = new List<ModelDownload.Update>();
                var actual = await Task.Run(() => ModelDownload.InstallCoreAsync(root, ModelCatalog.Answer, source,
                    new Sink(seen.Add), default));
                if (actual != ModelDownload.Result.Installed ||
                    !seen.Any(x => x.Stage == ModelDownload.Stage.Copy && x.Bytes > 0 && x.Bytes < x.Total) ||
                    !seen.Any(x => x.Stage == ModelDownload.Stage.Verify && x.Bytes > 0 && x.Bytes < x.Total) ||
                    seen[^1].Bytes != ModelCatalog.Answer.Bytes || !File.Exists(source) ||
                    new FileInfo(Path.Combine(root, ModelCatalog.Answer.File)).Length != ModelCatalog.Answer.Bytes)
                    throw new InvalidDataException("Full-size model import did not finish correctly");
                log($"PASS full local model import and SHA-256 ({seen.Count} samples, {seen[^1].Bytes} bytes)");
            }
        }
        finally { Directory.Delete(root, recursive: true); }
        log("PASS model install: mock HTTPS, local import, checksums, cancellation, same path, races, failed transfers and cleanup");
    }

    private static async Task TestAsync(string root)
    {
        byte[] data = Enumerable.Range(0, 100).Select(i => (byte)i).ToArray();
        var model = new ModelCatalog.Asset(ModelCatalog.Answer.File, data.Length, Convert.ToHexString(SHA256.HashData(data)));
        string Target(string id) => Path.Combine(root, id, model.File);
        static void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException("Model fixture: " + why); }
        static HttpResponseMessage Redirect(string url) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(url) } };
        static HttpResponseMessage Body(byte[] body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        Task<ModelDownload.Result> Install(string id, string? selected = null, Stub? handler = null,
            Sink? progress = null, CancellationToken ct = default) =>
            ModelDownload.InstallCoreAsync(Path.Combine(root, id), model, selected, progress, ct,
                handler ?? new Stub(_ => throw new InvalidOperationException("Unexpected network request")));
        async Task Reject<T>(Task job, string id, bool preserve = false) where T : Exception
        {
            try { await job; }
            catch (T)
            {
                Check(File.Exists(Target(id)) == preserve, id + " final file state");
                Check(!Directory.EnumerateFiles(root, "*.part", SearchOption.AllDirectories).Any(), id + " partial left behind");
                return;
            }
            throw new InvalidOperationException("Expected " + typeof(T).Name + " for " + id);
        }

        Check(model.File == "brain/" + LocalBrain.ModelName && ModelCatalog.Answer.Bytes == 2497281120 &&
              ModelCatalog.Answer.Hash == LocalBrain.ModelHash, "loader identity");
        Check(ModelCatalog.Inspect(root, false, default) is { MissingAnswer: true, OtherProblems: true }, "missing status");
        var stages = new List<ModelDownload.Update>();
        int calls = 0;
        var mock = new Stub(request =>
        {
            if (++calls == 1)
            {
                Check(request.RequestUri!.AbsoluteUri ==
                    "https://modelscope.cn/models/unsloth/Qwen3-4B-Instruct-2507-GGUF/resolve/master/Qwen3-4B-Instruct-2507-Q4_K_M.gguf", "fixed public URL");
                return Redirect("https://cdn-lfs-cn-1.modelscope.cn/test.gguf");
            }
            return Body(data);
        });
        var result = await Install("web", handler: mock, progress: new(stages.Add));
        Check(calls == 2 && result == ModelDownload.Result.Installed && File.ReadAllBytes(Target("web")).SequenceEqual(data), "download");
        Check(stages.Any(s => s.Stage == ModelDownload.Stage.Download && s.Bytes == data.Length) &&
              stages[^1] == new ModelDownload.Update(ModelDownload.Stage.Verify, data.Length, data.Length), "progress");
        Check(ModelCatalog.Inspect(Path.Combine(root, "web"), false, default) is { MissingAnswer: false, AnswerProblem: true },
            "present but incomplete model must never enable auto replacement");

        var source = Path.Combine(root, "模型 副本.gguf");
        File.WriteAllBytes(source, data);
        await Install("copy", selected: source);
        Check(File.ReadAllBytes(source).SequenceEqual(data) && File.ReadAllBytes(Target("copy")).SequenceEqual(data), "copy preserves source");
        Check(await Install("copy", selected: Target("copy")) == ModelDownload.Result.AlreadyHere, "same path");
        await Reject<InvalidDataException>(Install("copy", selected: source), "copy", preserve: true);
        await Reject<InvalidDataException>(Install("copy"), "copy", preserve: true);
        Check(File.ReadAllBytes(Target("copy")).SequenceEqual(data), "existing file unchanged");
        using (var stop = new CancellationTokenSource())
        {
            await Reject<OperationCanceledException>(Install("import-cancel", selected: source, ct: stop.Token,
                progress: new(s => { if (s.Stage == ModelDownload.Stage.Copy && s.Bytes > 0) stop.Cancel(); })), "import-cancel");
            Check(File.ReadAllBytes(source).SequenceEqual(data), "cancelled import preserves source");
        }
        File.WriteAllBytes(Target("copy"), new byte[data.Length]);
        await Reject<InvalidDataException>(Install("copy", selected: Target("copy")), "copy", preserve: true);
        File.WriteAllBytes(source, new byte[data.Length]);
        await Reject<InvalidDataException>(Install("hash", selected: source), "hash");
        File.WriteAllBytes(source, [1]);
        await Reject<InvalidDataException>(Install("size", selected: source), "size");
        await Reject<FileNotFoundException>(Install("gone", selected: source + ".gone"), "gone");
        await Reject<InvalidDataException>(Install("corrupt", handler: new(_ => Body(new byte[data.Length]))), "corrupt");
        await Reject<InvalidDataException>(Install("header", handler: new(_ => Body([1]))), "header");
        foreach (int size in new[] { data.Length - 1, data.Length + 1 })
        {
            var bad = Body(new byte[size]);
            bad.Content.Headers.ContentLength = data.Length;
            await Reject<InvalidDataException>(Install("truncated", handler: new(_ => bad)), "truncated");
        }
        await Reject<HttpRequestException>(Install("offline", handler: new(_ => throw new HttpRequestException())), "offline");
        await Reject<HttpRequestException>(Install("http", handler: new(_ => new(HttpStatusCode.PartialContent))), "http");
        foreach (string url in new[] { "http://modelscope.cn/file", "https://modelscope.cn.invalid/file",
                     "https://name:pass@modelscope.cn/file", "https://modelscope.cn:9443/file", "https://modelscope.cn/loop" })
        {
            int hits = 0;
            await Reject<InvalidDataException>(Install("redirect", handler: new(_ => { hits++; return Redirect(url); })), "redirect");
            Check(hits == (url.EndsWith("/loop") ? 6 : 1), "redirect bound");
        }
        foreach (var stage in new[] { ModelDownload.Stage.Download, ModelDownload.Stage.Verify })
        {
            using var stop = new CancellationTokenSource();
            await Reject<OperationCanceledException>(Install("cancel", handler: new(_ => Body(data)), ct: stop.Token,
                progress: new(s => { if (s.Stage == stage && s.Bytes == s.Total) stop.Cancel(); })), "cancel");
        }
        await Reject<OperationCanceledException>(Install("stopped", ct: new CancellationToken(true)), "stopped");
        using (var stop = new CancellationTokenSource())
        using (var body = new WaitingBody(data.Length))
        {
            var pending = Install("interrupted", handler: new(_ => new(HttpStatusCode.OK) { Content = new StreamContent(body) }), ct: stop.Token);
            await body.Reading.Task.WaitAsync(TimeSpan.FromSeconds(5));
            stop.Cancel();
            await Reject<OperationCanceledException>(pending.WaitAsync(TimeSpan.FromSeconds(5)), "interrupted");
        }
        await Reject<InvalidDataException>(Install("race", handler: new(_ => Body(data)), progress: new(s =>
        {
            if (s.Stage == ModelDownload.Stage.Verify && s.Bytes == s.Total) File.WriteAllBytes(Target("race"), [42]);
        })), "race", preserve: true);
        await Reject<InvalidDataException>(Install("race", selected: Target("race")), "race", preserve: true);
        Check(File.ReadAllBytes(Target("race")).SequenceEqual(new byte[] { 42 }), "concurrent file preserved");
        Directory.CreateDirectory(Path.Combine(root, "blocked"));
        File.WriteAllBytes(Path.Combine(root, "blocked", "brain"), [1]);
        await Reject<IOException>(Install("blocked"), "blocked");
        Check(ModelDownload.Explain(new UnauthorizedAccessException()).Contains("可写"), "permission hint");
    }
}
#endif
