using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace EchoDesk;

// Remote describes the historical answer. It is never permission to send anything.
internal sealed record SavedTurn(string Question, string Source, DateTimeOffset Time, bool Demo, bool Remote,
    bool DirectOnly, int Scope, Scene Topic, string Answer, string State, string Reference, bool Revised,
    bool Direct, bool MissingFigure,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? SpokenContext = null);
internal sealed record SavedChat(Guid Id, string Title, DateTimeOffset Updated, Scene Scene, AutoMode Mode,
    int Scope, ProjectLibrary? Project, Utterance[] Speech, SavedTurn[] Turns, int Selected, string Draft,
    Guid DiskRevision = default, bool ModelAnalysis = true);
internal sealed record ChatStub(Guid Id, string Title, DateTimeOffset Updated)
{
    [JsonIgnore] internal Guid DiskRevision { get; init; }
}

// Called on a worker for automatic and manual saves. Each save is
// one atomic file: version, encrypted header length, encrypted header, encrypted
// body. A fresh revision binds the two DPAPI blocks even across saves of one ID.
internal sealed partial class ChatArchive(string root)
{
    private readonly string folder = Path.GetFullPath(root);
    private const string Extension = ".tdchat";
    private const int MaxChats = 1000, MaxHeader = 8192, MaxBody = 81_000_000;
    private static readonly byte[] Magic = "TINGDA-CHAT-01\n"u8.ToArray();
    private static readonly JsonSerializerOptions Json = new()
    {
        IgnoreReadOnlyProperties = true, // e.g. ProjectDocument.Length
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All), // keep Chinese text compact before encryption
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 12
    };

    private sealed record Header(ChatStub Info, Guid Revision, int Bytes);
    // Persist the same four fields as ProjectSnapshot. No model settings, index,
    // prompt, request, error, generation buffer, audio or send queue is reachable.
    private sealed record Materials(ProjectDocument[] Files, string Notes, bool Strict, string Summary);
    private sealed record Content(Scene Scene, AutoMode Mode, int Scope, Materials? Project, Utterance[] Speech,
        SavedTurn[] Turns, int Selected, string Draft,
        [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] bool DisableAnalysis = false);

    internal int UnreadableCount { get; private set; }

    internal ChatStub[] List(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        UnreadableCount = 0;
        if (!FolderExists()) return [];
        var result = new List<ChatStub>();
        foreach (Guid id in Ids(ct))
        {
            if (result.Count >= MaxChats) { UnreadableCount++; continue; }
            try
            {
                using var stream = Open(PathFor(id));
                var header = ReadHeader(stream, id, ct);
                result.Add(header.Info with { DiskRevision = header.Revision });
            }
            catch (FileNotFoundException) { /* deleted between enumeration and open */ }
            catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                UnreadableCount++;
            }
        }
        ct.ThrowIfCancellationRequested();
        return result.OrderByDescending(s => s.Updated).ThenBy(s => s.Id).ToArray();
    }

    internal Guid Save(SavedChat chat, CancellationToken ct, Guid? expected = null, bool automatic = false)
    {
        ct.ThrowIfCancellationRequested();
        string path = PathFor(chat.Id);
        var info = new ChatStub(chat.Id, chat.Title, chat.Updated);
        CheckInfo(info, chat.Id);
        var project = chat.Project is { } p ? new Materials(p.Files, p.Notes, p.Strict, p.Summary) : null;
        var data = new Content(chat.Scene, chat.Mode, chat.Scope, project, chat.Speech, chat.Turns, chat.Selected, chat.Draft, !chat.ModelAnalysis);
        Check(data, ct);
        data = data with { Turns = data.Turns.Select(HistoryOnly).ToArray() };
        if (project != null) data = data with { Project = project with { Summary = VisibleText(project.Summary) } };

        var revision = Guid.NewGuid();
        byte[] body = Protect(data, Entropy(chat.Id, revision), MaxBody, ct);
        byte[] head = Protect(new Header(info, revision, body.Length), Entropy(chat.Id), MaxHeader, ct);
        ct.ThrowIfCancellationRequested();
        if (!FolderExists()) Directory.CreateDirectory(folder);
        string stage = Path.Combine(folder, $".{Guid.NewGuid():N}.tmp");
        bool created = false;
        try
        {
            using (var f = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                f.Write(Magic);
                f.Write(BitConverter.GetBytes(head.Length));
                f.Write(head);
                f.Write(body);
                f.Flush(true);
            }
            using var commit = new CommitLock();
            if (automatic && !ReadResume(ct).Enabled) throw new AutoSaveDisabled();
            bool replace = OwnFile(path, chat.Id, ct, expected);
            if (!replace && Ids(ct).Take(MaxChats).Count() == MaxChats)
                throw new InvalidDataException("本机已保留 1000 个聊天，请先移除不再需要的聊天。");
            ct.ThrowIfCancellationRequested();
            File.Move(stage, path, replace);
            created = false;
            return revision;
        }
        finally { if (created) File.Delete(stage); }
    }

    internal SavedChat Load(Guid id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        string path = PathFor(id);
        if (!FolderExists()) throw Missing();
        Header header;
        Content data;
        try
        {
            using var f = Open(path);
            header = ReadHeader(f, id, ct);
            data = ReadBlock<Content>(f, header.Bytes, Entropy(id, header.Revision), ct);
        }
        catch (FileNotFoundException) { throw Missing(); }
        catch (EndOfStreamException) { throw Invalid(); }
        Check(data, ct);
        ProjectLibrary? project = null;
        if (data.Project is { } p)
        {
            var library = ProjectLibrary.Create(p.Files, p.Notes, ct) ?? throw Invalid();
            project = library with { Strict = p.Strict, Summary = VisibleText(p.Summary) };
        }
        ct.ThrowIfCancellationRequested();
        return new(id, header.Info.Title, header.Info.Updated, data.Scene, data.Mode, data.Scope, project,
            data.Speech, data.Turns.Select(HistoryOnly).ToArray(), data.Selected, data.Draft, header.Revision, !data.DisableAnalysis);
    }

    internal void Delete(Guid id, Guid? expected = null)
    {
        string path = PathFor(id);
        using var commit = new CommitLock();
        if (FolderExists() && OwnFile(path, id, CancellationToken.None, expected)) File.Delete(path);
    }

    // Reject links and foreign files before deleting or replacing a previous save.
    private static bool OwnFile(string path, Guid id, CancellationToken ct, Guid? expected)
    {
        Guid actual = Guid.Empty;
        try
        {
            using var f = Open(path);
            actual = ReadHeader(f, id, ct).Revision;
        }
        catch (FileNotFoundException) {}
        if (expected.HasValue && expected.Value != actual)
            throw new ChatConflict();
        return actual != Guid.Empty;
    }

    private static FileStream Open(string path)
    {
        const FileAttributes unsafeFile = FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Offline;
        if ((File.GetAttributes(path) & unsafeFile) != 0) throw Invalid();
        // Do not prefetch the body while listing titles.
        return new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1);
    }

    private bool FolderExists()
    {
        if (folder.StartsWith(@"\\") || new DriveInfo(Path.GetPathRoot(folder)!).DriveType == DriveType.Network)
            throw new InvalidDataException("聊天只能保留在本机目录。");
        var parents = new Stack<DirectoryInfo>();
        for (var d = new DirectoryInfo(folder); d != null; d = d.Parent) parents.Push(d);
        foreach (var d in parents)
        {
            try
            {
                if ((File.GetAttributes(d.FullName) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != FileAttributes.Directory)
                    throw new InvalidDataException("聊天目录不可用，请使用本机普通文件夹。");
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return false; }
        }
        return true;
    }

    private string PathFor(Guid id) => id == Guid.Empty ? throw Invalid() : Path.Combine(folder, $"{id:N}{Extension}");
    private IEnumerable<Guid> Ids(CancellationToken ct)
    {
        foreach (string path in Directory.EnumerateFiles(folder, "*" + Extension))
        {
            ct.ThrowIfCancellationRequested();
            string name = Path.GetFileNameWithoutExtension(path);
            if (name.Length == 32 && Guid.TryParseExact(name, "N", out var id) && id != Guid.Empty)
                yield return id;
        }
    }

    private static Header ReadHeader(Stream stream, Guid id, CancellationToken ct)
    {
        if (stream.Length <= Magic.Length + sizeof(int) || stream.Length > Magic.Length + sizeof(int) + MaxHeader + MaxBody)
            throw Invalid();
        Span<byte> prefix = stackalloc byte[Magic.Length + sizeof(int)];
        stream.ReadExactly(prefix);
        int size = BitConverter.ToInt32(prefix[Magic.Length..]);
        if (!prefix[..Magic.Length].SequenceEqual(Magic) || size is <= 0 or > MaxHeader || size >= stream.Length - stream.Position)
            throw Invalid();
        var head = ReadBlock<Header>(stream, size, Entropy(id), ct);
        CheckInfo(head.Info, id);
        if (head.Revision == Guid.Empty || head.Bytes is <= 0 or > MaxBody || head.Bytes != stream.Length - stream.Position)
            throw Invalid();
        return head;
    }

    private static byte[] Entropy(Guid id, Guid? revision = null) =>
        Encoding.UTF8.GetBytes(revision == null ? $"Tingda.Chat.1.Header.{id:N}" : $"Tingda.Chat.1.Body.{id:N}.{revision:N}");

    private static byte[] Protect<T>(T value, byte[] purpose, int limit, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(value, Json);
        try
        {
            ct.ThrowIfCancellationRequested();
            if (plain.Length > limit) throw TooLarge();
            byte[] encrypted = ProtectedData.Protect(plain, purpose, DataProtectionScope.CurrentUser);
            return encrypted.Length <= limit ? encrypted : throw TooLarge();
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    private static T ReadBlock<T>(Stream f, int size, byte[] purpose, CancellationToken ct) where T : class
    {
        ct.ThrowIfCancellationRequested();
        byte[] encrypted = new byte[size];
        f.ReadExactly(encrypted);
        ct.ThrowIfCancellationRequested();
        byte[] plain;
        try { plain = ProtectedData.Unprotect(encrypted, purpose, DataProtectionScope.CurrentUser); }
        catch (CryptographicException) { throw Invalid(); }
        try
        {
            ct.ThrowIfCancellationRequested();
            return JsonSerializer.Deserialize<T>(plain, Json) ?? throw Invalid();
        }
        catch (JsonException) { throw Invalid(); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    // Never turn an in-flight request into a job when reopening history.
    private static SavedTurn HistoryOnly(SavedTurn t)
    {
        string source = t.Source switch
        {
            "手动提问" or "会议提问" or "选中转写" or "重新生成" or "音频试用" or "示例问题" or "模型问答" or "追问" or "试用" => t.Source,
            _ => "提问"
        };
        string state = t.State switch
        {
            "已完成" or "已停止" or "已取消" or "生成失败" or "未找到依据" or "等待过久，可重新生成" or "填空稿 · 请补充真实资料" => t.State,
            _ => "已停止"
        };
        string answer = state is "生成失败" or "已取消" ? "" : t.Direct ? t.Answer : VisibleText(t.Answer);
        return t with { Source = source, State = state, Answer = answer };
    }

    // Some compatible services embed their private reasoning in the content
    // stream. Exclude closed blocks and any still-open tail from saved replies.
    private static string VisibleText(string text)
    {
        int end = text.LastIndexOf("</think>", StringComparison.OrdinalIgnoreCase);
        if (end >= 0) text = text[(end + "</think>".Length)..].TrimStart();
        int start = text.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
        return start < 0 ? text : text[..start].TrimEnd();
    }

    private static void CheckInfo(ChatStub info, Guid id)
    {
        if (info == null || info.Id != id || string.IsNullOrWhiteSpace(info.Title) || info.Title.Length > 256)
            throw Invalid();
    }

    private static void Check(Content data, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Enum.IsDefined(data.Scene) || !Enum.IsDefined(data.Mode) || data.Scope is < 0 or int.MaxValue ||
            data.Speech == null || data.Turns == null || data.Draft == null ||
            data.Selected < -1 || data.Selected >= data.Turns.Length) throw Invalid();
        if (data.Speech.Length > 50_000 || data.Turns.Length > 10_000 || data.Draft.Length > 16_384) throw TooLarge();
        long length = data.Draft.Length;
        foreach (var s in data.Speech)
        {
            ct.ThrowIfCancellationRequested();
            if (s == null || string.IsNullOrWhiteSpace(s.Text) || s.Context == null || s.Scope < 0) throw Invalid();
            if (s.Text.Length > 16_384 || s.Context.Length > 512) throw TooLarge();
            length += s.Text.Length + s.Context.Length;
        }
        foreach (var t in data.Turns)
        {
            ct.ThrowIfCancellationRequested();
            if (t == null || string.IsNullOrWhiteSpace(t.Question) || t.Scope < 0 || !Enum.IsDefined(t.Topic) ||
                t.Source == null || t.State == null || t.Answer == null || t.Reference == null) throw Invalid();
            if (t.Question.Length > 16_384 || t.Answer.Length > 32_768 || t.Reference.Length > 32_768 ||
                t.SpokenContext?.Length > 12_000) throw TooLarge();
            length += t.Question.Length + t.Answer.Length + t.Reference.Length + (t.SpokenContext?.Length ?? 0);
        }
        if (length > 8_000_000) throw TooLarge();
        if (data.Project is not { } p) return;
        if (p.Files == null || p.Notes == null || p.Summary == null || p.Files.Length > ProjectLibrary.FileLimit ||
            p.Notes.Length > NotesFiles.MaxLength || p.Summary.Length > ProjectLibrary.SummaryLimit) throw Invalid();
        // Same name, part and text constraints as ProjectSnapshot and DocumentBuilder.
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ProjectLibrary.ManualName };
        int total = p.Notes.Length, metadata = 0;
        foreach (var file in p.Files)
        {
            ct.ThrowIfCancellationRequested();
            if (file == null || string.IsNullOrWhiteSpace(file.Name) || file.Name.Length > 300 ||
                file.Name != Path.GetFileName(file.Name) || !names.Add(file.Name) ||
                file.Parts == null || file.Parts.Length is 0 or > 10_000) throw Invalid();
            int chars = 0;
            foreach (var part in file.Parts)
            {
                if (part == null || part.Location == null || part.Location.Length > 512 || string.IsNullOrWhiteSpace(part.Text) ||
                    part.Text.Length > NotesFiles.DocumentLimit - chars) throw Invalid();
                // TextLimit excludes location labels. Bound those separately before
                // serializing a project with many tiny slides or table sections.
                metadata += 28 + part.Location.Length;
                if (metadata > 12_000_000) throw TooLarge();
                chars += part.Text.Length;
            }
            total += chars;
            if (total > ProjectLibrary.TextLimit) throw TooLarge();
        }
    }

    private static InvalidDataException Invalid() => new("无法读取聊天，请确认使用保存它的 Windows 账户，且文件完整、版本兼容。");
    private static InvalidDataException TooLarge() => new("聊天或资料过多，请另开一个聊天。");
    private static FileNotFoundException Missing() => new("找不到这条聊天，可能已被移除。");
}
