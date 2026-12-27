using System.IO;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Security.Cryptography;
using System.Text;

namespace EchoDesk;

/// <summary>Single-session, offline Qwen inference. No server, child process or files per prompt.</summary>
internal sealed class LocalBrain : IDisposable
{
    internal sealed class PromptTooLong() : InvalidOperationException("本次内容超过本地模型的上下文长度。请精简问题或背景后重试。") { }
    internal const string ModelId = "Qwen3-4B-Instruct-2507";
    internal const string Quantization = "Q4_K_M";
    internal const string ModelName = ModelId + "-" + Quantization + ".gguf";
    internal const long ModelBytes = 2497281120;
    internal const string ModelHash = "3605803B982CB64AEAD44F6C1B2AE36E3ACDB41D8E46C8A94C6533BC4C67E597";
    internal const string EngineName = "EchoBrain.dll";
    internal static bool CpuSupported => Environment.Is64BitProcess && Avx2.IsSupported && Fma.IsSupported && Bmi2.X64.IsSupported;
    internal static int ThreadCount => Math.Clamp(Environment.ProcessorCount / 2, 1, 6);
    private static readonly string DirectoryName = Path.Combine(AppContext.BaseDirectory, "brain");
    internal static bool Installed => File.Exists(Path.Combine(DirectoryName, ModelName));
    private static readonly Lazy<Bindings> Library = new(() => new Bindings());
    private readonly object _state = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private bool _closed;
    private nint _engine;

    public LocalBrain() { }

    public Task WarmupAsync(CancellationToken ct) => RunAsync(null, null, ct, 0);
    public Task WarmupAsync(CancellationToken ct, string system, string userPrefix)
        => RunAsync(Prefix(system, userPrefix), null, ct, 0);

    private static string Prefix(string system, string user)
    {
        // Qwen Instruct uses ChatML. Only the application may insert turn
        // boundaries. Strip embedded NUL before UTF-8 marshalling.
        static string Text(string s) => s.Replace('\0', ' ').Replace("<|", "＜|");
        return $"<|im_start|>system\n{Text(system)}<|im_end|>\n<|im_start|>user\n{Text(user)}";
    }

    public Task AnswerAsync(string system, string user, Action<string> onDelta, CancellationToken ct)
        => AnswerAsync(system, user, onDelta, ct, 130);

    public Task AnswerAsync(string system, string user, Action<string> onDelta, CancellationToken ct, int targetCharacters)
    {
        ArgumentNullException.ThrowIfNull(onDelta);
        ArgumentException.ThrowIfNullOrWhiteSpace(user);
        string prompt = Prefix(system, user) + "<|im_end|>\n<|im_start|>assistant\n";
        return RunAsync(prompt, onDelta, ct, Math.Clamp(targetCharacters, 60, 900));
    }

    private async Task RunAsync(string? prompt, Action<string>? emit, CancellationToken external, int targetCharacters)
    {
        CancellationTokenSource linked;
        lock (_state)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            linked = CancellationTokenSource.CreateLinkedTokenSource(external, _lifetime.Token);
        }
        using (linked)
        {
            var ct = linked.Token;
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                // Even on the first call, neither model validation nor the CPU
                // decoder ever executes on the WPF dispatcher.
                await Task.Run(() =>
                {
                    ct.ThrowIfCancellationRequested();
                    if (_engine == 0) Load(ct);
                    if (prompt != null) Generate(prompt, emit, ct, targetCharacters);
                }, ct).ConfigureAwait(false);
            }
            finally
            {
                lock (_state)
                {
                    if (_closed) ReleaseEngine();
                    _gate.Release();
                }
            }
        }
    }

    private void Load(CancellationToken ct)
    {
        if (!CpuSupported)
            throw new PlatformNotSupportedException("本地回答需要支持 AVX2、FMA、BMI2 的 x64 处理器。可在「模型设置」中选择 API 模型。");
        string model = Path.Combine(DirectoryName, ModelName);
        if (!File.Exists(model)) throw new FileNotFoundException("还没有本地回答模型。请打开「模型设置」里的「本地模型信息」，下载模型或选取已有文件。");
        using var input = new FileStream(model, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
        if (input.Length != ModelBytes) throw new InvalidDataException("本地回答模型不完整。请先移出 brain 中的 .gguf 文件，再到「本地模型信息」重新安装。");
        // Validate this fixed artifact before any untrusted bytes reach the native parser.
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var block = new byte[1024 * 512];
        int read;
        while ((read = input.Read(block)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            hash.AppendData(block, 0, read);
        }
        if (Convert.ToHexString(hash.GetHashAndReset()) != ModelHash)
            throw new InvalidDataException("本地回答模型校验失败。请先移出 brain 中的 .gguf 文件，再到「本地模型信息」重新安装。");
        ct.ThrowIfCancellationRequested();
        var native = Library.Value;
        var handle = native.Create();
        if (handle == 0) throw new InvalidOperationException("本地回答引擎初始化失败。请释放一些内存后重试。");
        try
        {
            using var cancel = ct.Register(() => native.Cancel(handle, 1));
            int result = native.Load(handle, model, ThreadCount);
            ct.ThrowIfCancellationRequested();
            if (result != 0) throw new InvalidOperationException("无法加载本地回答模型。请确认内存充足，并将软件解压到可读取的本地目录。");
            _engine = handle;
        }
        finally
        {
            if (_engine == 0) native.Destroy(handle);
        }
    }

    private void Generate(string prompt, Action<string>? emit, CancellationToken ct, int targetCharacters)
    {
        var native = Library.Value;
        native.Cancel(_engine, 0);
        using var cancel = ct.Register(() => native.Cancel(_engine, 1));
        if (emit == null)
        {
            // Prime only the common context. The first sampled token is
            // discarded before it can enter the cache or reach the user.
            int warmup = native.Generate(_engine, prompt, static (_, _) => 0);
            ct.ThrowIfCancellationRequested();
            if (warmup < 0 && warmup != -3)
                throw new InvalidOperationException("本地模型预热未能完成。请重新启动软件后重试。");
            return;
        }
        // One token may carry only part of a UTF-8 sequence (Chinese,
        // technical symbols, emoji). Keep the decoder state across callbacks.
        var decoder = Encoding.UTF8.GetDecoder();
        var bytes = new byte[1024];
        var chars = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];
        ExceptionDispatchInfo? callbackError = null;
        bool hasContent = false, atBoundary = false, inBold = false, pendingStar = false;
        char previous = '\n';
        int shown = 0;
        var output = new StringBuilder(128);
        int OnToken(nint pointer, int length)
        {
            if (ct.IsCancellationRequested) return 0;
            try
            {
                Marshal.Copy(pointer, bytes, 0, length);
                int n = decoder.GetChars(bytes, 0, length, chars, 0, false);
                if (n > 0)
                {
                    // Small models sometimes answer beyond the requested length.
                    // Finish at a sentence boundary, including the punctuation.
                    // Markdown bold markers may straddle two token callbacks.
                    output.Clear();
                    for (int i = 0; i < n; i++)
                    {
                        var ch = chars[i];
                        if (atBoundary && ch is not ('”' or '’' or '）' or '」' or '』')) break;
                        if (ch == '*')
                        {
                            if (pendingStar)
                            {
                                if (inBold || char.IsWhiteSpace(previous) || char.IsPunctuation(previous))
                                    inBold = !inBold;
                                else
                                    output.Append("**"); // e.g. Python x**2
                            }
                            pendingStar = !pendingStar;
                            continue;
                        }
                        if (pendingStar) { output.Append('*'); pendingStar = false; }
                        output.Append(ch);
                        previous = ch;
                        if (!char.IsWhiteSpace(ch)) shown++;
                        if (shown >= targetCharacters && ch is '。' or '！' or '？')
                            atBoundary = true;
                    }
                    if (output.Length > 0)
                    {
                        string fragment = output.ToString();
                        hasContent |= !string.IsNullOrWhiteSpace(fragment);
                        emit(fragment);
                    }
                }
                return atBoundary ? 0 : 1;
            }
            catch (Exception ex)
            {
                // Never allow a managed exception to unwind through C++.
                callbackError = ExceptionDispatchInfo.Capture(ex);
                return 0;
            }
        }
        int status = native.Generate(_engine, prompt, OnToken);
        callbackError?.Throw();
        ct.ThrowIfCancellationRequested();
        if (atBoundary) return;
        if (status == -3) throw new PromptTooLong();
        if (status is not (0 or 2)) throw new InvalidOperationException("本地推理未能完成。请精简问题后重试。");
        if (pendingStar) emit("*");
        if (!hasContent) throw new InvalidOperationException("本地模型没有返回内容。请补充问题或换一种问法。");
        if (status == 2) emit("…");
    }

    public void Dispose()
    {
        lock (_state)
        {
            if (_closed) return;
            _closed = true;
            _lifetime.Cancel();
            _lifetime.Dispose();
            // An active operation owns the native pointer until all callbacks
            // finish. Let its finally block free it without blocking the UI.
            if (_gate.Wait(0))
            {
                ReleaseEngine();
                _gate.Release();
            }
        }
    }

    private void ReleaseEngine()
    {
        if (_engine == 0) return;
        Library.Value.Destroy(_engine);
        _engine = 0;
    }

    private sealed class Bindings
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate nint Make();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void Delete(nint engine);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void Stop(nint engine, int value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int Open(nint engine, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int threads);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int Delta(nint data, int length);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate int Infer(nint engine, [MarshalAs(UnmanagedType.LPUTF8Str)] string prompt, Delta callback);
        internal readonly Make Create;
        internal readonly Delete Destroy;
        internal readonly Stop Cancel;
        internal readonly Open Load;
        internal readonly Infer Generate;

        internal Bindings()
        {
            try
            {
                // Absolute path only. The static, CPU-only DLL has no plugins.
                var dll = NativeLibrary.Load(Path.Combine(DirectoryName, EngineName));
                T Export<T>(string name) where T : Delegate =>
                    Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(dll, name));
                Create = Export<Make>("brain_create");
                Destroy = Export<Delete>("brain_destroy");
                Cancel = Export<Stop>("brain_cancel");
                Load = Export<Open>("brain_load");
                Generate = Export<Infer>("brain_generate");
            }
            catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
            {
                throw new InvalidOperationException("本地推理组件无法加载。请从完整软件包恢复 brain 文件夹。", ex);
            }
        }
    }
}
