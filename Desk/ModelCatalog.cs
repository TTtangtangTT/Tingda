using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace EchoDesk;

// All names are relative to the installed application. Never include a user's
// project, file paths, connection settings or credentials in the copyable text.
internal static class ModelCatalog
{
    internal sealed record Asset(string File, long Bytes, string Hash);
    internal sealed record Entry(string Role, string Name, string Description, string Icon, Asset Asset)
    {
        public string Size => DiskSize(Asset.Bytes);
        public string File => Asset.File;
    }

    private static Asset Speech((string Name, long Bytes, string Hash) item) =>
        new("speech/" + item.Name, item.Bytes, item.Hash);

    internal static readonly Entry[] Models =
    [
        new("生成回答", LocalBrain.ModelId, $"约 40 亿参数  ·  GGUF  ·  {LocalBrain.Quantization} 量化",
            "M4,3.5 H20 Q22,3.5 22,5.5 V15 Q22,17 20,17 H11 L5,21 V17 H4 Q2,17 2,15 V5.5 Q2,3.5 4,3.5 Z M7,8.5 H17 M7,12.5 H14",
            new("brain/" + LocalBrain.ModelName, LocalBrain.ModelBytes, LocalBrain.ModelHash)),
        new("语音转写", "SenseVoiceSmall", "INT8 ONNX  ·  自动识别普通话、粤语、英语、日语和韩语",
            "M2,10 V14 M6,6 V18 M10,2 V22 M14,7 V17 M18,5 V19 M22,10 V14",
            Speech(Transcriber.Recognition)),
        new("人声检测", "Silero VAD v4", $"ONNX  ·  {Transcriber.Rate / 1000} kHz  ·  检测说话的起止和停顿",
            "M1,12 H5 L9,3 L14,21 L18,12 H23",
            Speech(Transcriber.Detector))
    ];

    internal static Asset Answer => Models[0].Asset;

    internal static readonly Asset[] Files =
    [
        .. Models.Select(m => m.Asset),
        new("brain/" + LocalBrain.EngineName, 2874368, "6554477ACA6F4FD978285CEEE573FE81E4A415F89BDE05993C1556D0F06C5799"),
        Speech(Transcriber.Vocabulary), Speech(Transcriber.Sherpa), Speech(Transcriber.Onnx)
    ];
    internal static string DiskSize(long bytes) => bytes switch
    {
        >= 1_000_000_000 => (bytes / 1e9).ToString("0.00", CultureInfo.InvariantCulture) + " GB",
        >= 1_000_000 => (bytes / 1e6).ToString("0.#", CultureInfo.InvariantCulture) + " MB",
        _ => (bytes / 1e3).ToString("0", CultureInfo.InvariantCulture) + " KB"
    };

    internal static string Mode(Options active) => active.Project?.Strict == true
        ? "当前仅依据资料回答。听答在本机转写并摘取原文，提问不发给回答模型。"
        : active.UsesApi
            ? "当前使用外部接口回答。语音在本机转写，问题及相关文字会发给所选服务。"
            : "当前使用本地模型。语音转写和回答均在本机完成，无需 API 密钥。";

    internal static readonly KeyValuePair<string, string>[] Details =
    [
        new("回答引擎", $"llama.cpp b6760  ·  CPU {LocalBrain.ThreadCount} 线程"),
        new("上下文", "共 4,096 个词元（token），输入最多 3,584，输出最多 512。"),
        new("语音引擎", $"sherpa-onnx 1.13.5  ·  ONNX Runtime 1.27.1  ·  转写 {Transcriber.ThreadCount} 线程"),
        new("停顿续接", $"本机按前后两句的措辞判断，最多回看 {QuestionContinuation.MaxGapMs / 1000} 秒。\n例如「补充一个条件」会合并重答，「下一个问题」另开一题。")
    ];

    internal static string Summary(Options active)
    {
        var text = new StringBuilder("听答 · 本地模型信息").AppendLine().AppendLine(Mode(active));
        foreach (var item in Models)
            text.AppendLine($"{item.Role}　{item.Name}　{item.Description}　{item.Size}").AppendLine(item.File);
        foreach (var pair in Details) text.AppendLine($"{pair.Key}　{pair.Value}");
        text.AppendLine("本地回答需要 x64 处理器，支持 AVX2、FMA、BMI2。");
        text.AppendLine("模型与组件来源见 brain/SOURCES.txt 和 speech/NOTICE.txt。");
        return text.ToString().TrimEnd();
    }

    // Opening the window only reads file metadata. A full pass is opt-in and
    // cancellable, and does not instantiate an engine or touch the active session.
    internal sealed record Inspection(string[] Issues, bool MissingAnswer, bool AnswerProblem)
    {
        internal bool OtherProblems => Issues.Length > (AnswerProblem ? 1 : 0);
    }

    internal static string[] CheckFiles(string root, bool verify, CancellationToken ct) =>
        Inspect(root, verify, ct).Issues;

    internal static Inspection Inspect(string root, bool verify, CancellationToken ct)
    {
        var issues = new List<string>();
        bool missing = false, problem = false;
        void Report(Asset asset, string reason, bool absent = false)
        {
            issues.Add(reason + " " + asset.File);
            if (asset != Answer) return;
            problem = true;
            missing = absent;
        }
        byte[] buffer = verify ? new byte[1024 * 1024] : [];
        foreach (var item in Files)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var file = new FileInfo(Path.Combine(root, item.File));
                if (file.Length != item.Bytes) { Report(item, "大小不符"); continue; }
                if (!verify) continue;
                using var input = new FileStream(file.FullName, FileMode.Open, FileAccess.Read,
                    FileShare.Read, 65536, FileOptions.SequentialScan);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                int read;
                while ((read = input.Read(buffer)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    hash.AppendData(buffer, 0, read);
                }
                if (Convert.ToHexString(hash.GetHashAndReset()) != item.Hash)
                    Report(item, "校验不符");
            }
            catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
            {
                if (Path.Exists(Path.Combine(root, item.File))) Report(item, "无法读取");
                else Report(item, "缺少", absent: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                Report(item, "无法读取");
            }
        }
        ct.ThrowIfCancellationRequested();
        return new Inspection(issues.ToArray(), missing, problem);
    }
}
