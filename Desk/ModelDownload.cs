using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;

namespace EchoDesk;

// A fixed public artifact. No options, question, project or API credentials cross this boundary.
internal static class ModelDownload
{
    internal static readonly Uri Source = new(
        "https://modelscope.cn/models/unsloth/Qwen3-4B-Instruct-2507-GGUF/resolve/master/" + LocalBrain.ModelName);
    internal enum Stage { Download, Copy, Verify }
    internal readonly record struct Update(Stage Stage, long Bytes, long Total);
    internal enum Result { Installed, AlreadyHere }

    internal static Task<Result> InstallAsync(string? selected, IProgress<Update> progress, CancellationToken ct) =>
        InstallCoreAsync(AppContext.BaseDirectory, ModelCatalog.Answer, selected, progress, ct);

    // Internal seam for small offline fixtures. The UI never supplies a server or a destination.
    internal static async Task<Result> InstallCoreAsync(string root, ModelCatalog.Asset model, string? selected,
        IProgress<Update>? progress, CancellationToken ct, HttpMessageHandler? testHandler = null)
    {
        ct.ThrowIfCancellationRequested();
        string target = Path.GetFullPath(Path.Combine(root, model.File));
        string folder = Path.GetDirectoryName(target)!;
        if (selected != null) selected = Path.GetFullPath(selected);
        if (string.Equals(selected, target, StringComparison.OrdinalIgnoreCase))
        {
            // The user may have placed the GGUF in brain while the picker was open.
            using var existing = OpenSource(target, model);
            await TransferAsync(existing, null, model, Stage.Verify, progress, ct).ConfigureAwait(false);
            return Result.AlreadyHere;
        }
        if (Path.Exists(target)) throw Conflict();
        using var local = selected == null ? null : OpenSource(selected, model);
        Directory.CreateDirectory(folder);
        string part = Path.Combine(folder, ".qwen-" + Guid.NewGuid().ToString("N") + ".part");
        bool created = false;
        try
        {
            // Open and reserve space before any network request. The staging file shares
            // the destination's volume so the final move is atomic and cannot overwrite.
            using (var output = new FileStream(part, new FileStreamOptions
            {
                Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None,
                Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
                PreallocationSize = model.Bytes
            }))
            {
                created = true;
                if (local != null)
                    await TransferAsync(local, output, model, Stage.Copy, progress, ct).ConfigureAwait(false);
                else
                    await DownloadAsync(output, model, progress, ct, testHandler).ConfigureAwait(false);
                await output.FlushAsync(ct).ConfigureAwait(false);
                output.Position = 0;
                await TransferAsync(output, null, model, Stage.Verify, progress, ct).ConfigureAwait(false);
            }
            ct.ThrowIfCancellationRequested();
            try { File.Move(part, target, overwrite: false); }
            catch (IOException) when (Path.Exists(target)) { throw Conflict(); }
            created = false;
            return Result.Installed;
        }
        finally
        {
            if (created)
            {
                // Never remove the selected source, a prior installation or another transfer.
                try { File.Delete(part); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static InvalidDataException Conflict() =>
        new("brain 中已存在同名文件，已保留原文件。请先校验，若文件有误，请将它移到别处后重试。");
    private static InvalidDataException WrongSize(ModelCatalog.Asset model) =>
        new($"文件大小不符，需要 {model.Bytes:N0} 字节的 {Path.GetFileName(model.File)}。");

    private static FileStream OpenSource(string path, ModelCatalog.Asset model)
    {
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        try
        {
            if (file.Length != model.Bytes) throw WrongSize(model);
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    private static async Task DownloadAsync(Stream output, ModelCatalog.Asset model,
        IProgress<Update>? progress, CancellationToken ct, HttpMessageHandler? handler)
    {
        // A model download can take hours. Bound connection and idle time, not total duration.
        using var client = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(25)
        }) { Timeout = TimeSpan.FromSeconds(60) };
        Uri url = Source;
        for (int hops = 0; ; hops++)
        {
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or
                HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                Uri? next = response.Headers.Location;
                if (hops >= 5 || next == null || !Uri.TryCreate(url, next, out var redirected) || !Allowed(redirected))
                    throw new InvalidDataException("模型下载地址跳转异常，已停止。可以改用「选取已有文件」。");
                url = redirected;
                continue;
            }
            if (response.StatusCode != HttpStatusCode.OK)
                throw new HttpRequestException("模型下载失败", null, response.StatusCode);
            if (response.Content.Headers.ContentLength is long length && length != model.Bytes)
                throw WrongSize(model);
            using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await TransferAsync(source, output, model, Stage.Download, progress, ct).ConfigureAwait(false);
            return;
        }
    }

    private static bool Allowed(Uri uri)
    {
        string host = uri.IdnHost;
        return uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
            (host == "modelscope.cn" || host.EndsWith(".modelscope.cn", StringComparison.OrdinalIgnoreCase) ||
             host.EndsWith(".aliyuncs.com", StringComparison.OrdinalIgnoreCase) ||
             host.EndsWith(".alicdn.com", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task TransferAsync(Stream source, Stream? destination, ModelCatalog.Asset model,
        Stage stage, IProgress<Update>? progress, CancellationToken ct)
    {
        using var hash = destination == null ? IncrementalHash.CreateHash(HashAlgorithmName.SHA256) : null;
        using var idle = stage == Stage.Download ? CancellationTokenSource.CreateLinkedTokenSource(ct) : null;
        var buffer = new byte[256 * 1024];
        long count = 0;
        var timer = Stopwatch.StartNew();
        progress?.Report(new(stage, 0, model.Bytes));
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            idle?.CancelAfter(TimeSpan.FromSeconds(90));
            int n = await source.ReadAsync(buffer.AsMemory(), idle?.Token ?? ct).ConfigureAwait(false);
            idle?.CancelAfter(Timeout.InfiniteTimeSpan);
            if (n == 0) break;
            count += n;
            if (count > model.Bytes) throw WrongSize(model);
            if (destination == null) hash!.AppendData(buffer, 0, n);
            else await destination.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
            if (timer.ElapsedMilliseconds >= 120 || count == model.Bytes)
            {
                progress?.Report(new(stage, count, model.Bytes));
                timer.Restart();
            }
        }
        ct.ThrowIfCancellationRequested();
        if (count != model.Bytes) throw WrongSize(model);
        if (hash != null && Convert.ToHexString(hash.GetHashAndReset()) != model.Hash)
            throw new InvalidDataException("SHA-256 校验未通过。请重新下载，或选取与听答配套的原始 GGUF 文件。");
    }

    internal static string Explain(Exception ex) => ex switch
    {
        InvalidDataException => ex.Message,
        OperationCanceledException or TimeoutException => "连接超时，请检查网络后重试，或选取已有模型文件。",
        HttpRequestException { StatusCode: { } status } => $"下载服务返回 HTTP {(int)status}，请稍后重试，或选取已有文件。",
        HttpRequestException => "无法从 ModelScope 下载模型，请检查网络连接，或选取已有文件。",
        FileNotFoundException => "找不到选中的模型文件，请重新选取。",
        IOException io when (io.HResult & 0xffff) is 39 or 112 => "磁盘空间不足。请为模型预留至少 2.50 GB 后重试。",
        UnauthorizedAccessException or System.Security.SecurityException =>
            "没有文件读写权限。请检查所选文件，并把整个听答文件夹移到可写目录后重试。",
        IOException => "文件读写或传输中断。请检查网络、磁盘空间和 brain 目录写入权限后重试。",
        _ => "安装未完成。请检查模型文件和软件目录后重试。"
    };
}
