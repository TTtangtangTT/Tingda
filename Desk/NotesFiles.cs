using System.IO;
using System.Text;
using Microsoft.VisualBasic.FileIO;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;
using UglyToad.PdfPig.Exceptions;

namespace EchoDesk;

internal sealed record DocumentPart(string Location, string Text);
internal sealed record ProjectDocument(string Name, DocumentPart[] Parts)
{
    public int Length => Parts.Sum(p => p.Text.Length);
}

internal static class NotesFiles
{
    public const int MaxLength = 60000;
    internal const int DocumentLimit = 800_000;
    private const string Documents = "*.pdf;*.docx;*.pptx;*.xlsx;*.csv;*.txt;*.md;*.markdown";
    private const string Source = "*.cs;*.py;*.js;*.ts;*.java;*.cpp;*.c;*.h;*.go;*.rs;*.m;*.sql;*.r";
    public const string Filter = "项目资料|" + Documents + ";" + Source +
        "|文档与表格|" + Documents + "|源代码|" + Source;
    private static readonly HashSet<string> Extensions = (Documents + ";" + Source)
        .Split(';').Select(x => x[1..]).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static bool IsSupported(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Extensions.Contains(Path.GetExtension(path))) return false;
        string name = Path.GetFileName(path).ToLowerInvariant();
        if (name.StartsWith('.') || name.StartsWith("~$") || name.StartsWith("id_rsa") || name.StartsWith("id_ed25519"))
            return false;
        // Leave configuration, access tokens and other common credential files out of bulk imports.
        return !name.Split('.', '_', '-', ' ').Any(part => part is "env" or "config" or "appsettings" or "settings"
            or "password" or "passwords" or "secret" or "secrets" or "credentials" or "credential"
            or "apikey" or "key" or "keys" or "privatekey" or "token" or "tokens" or "密码" or "密钥");
    }

    public static string Read(string path)
    {
        var document = Load(path, CancellationToken.None, manual: true);
        string content = string.Join(Environment.NewLine, document.Parts.Select(p => p.Text));
        if (content.Length > MaxLength) throw new InvalidDataException("正文超过 6 万字，请通过项目资料库导入或只粘贴关键段落。");
        return content;
    }

    public static ProjectDocument ReadDocument(string path, CancellationToken ct, Action<int,int,string>? report = null) =>
        Load(path, ct, manual: false, report);

    private static ProjectDocument Load(string path, CancellationToken ct, bool manual, Action<int,int,string>? report = null)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsSupported(path)) throw new InvalidDataException("不支持该格式，或文件名属于配置、临时或凭据文件。");
        string ext = Path.GetExtension(path).ToLowerInvariant();
        try
        {
            string local = LocalFile(path);
            using var file = new FileStream(local, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (file.Length > 50_000_000) throw new ImportError("单个文件超过 50 MB，请拆分后导入。");
            if (file.Length == 0) throw new ImportError("文件为空。");
            var result = new DocumentBuilder(ct, report);
            switch (ext)
            {
                case ".pdf":
                    using (var pdf = PdfDocument.Open(file))
                    {
                        if (pdf.NumberOfPages > 1000) throw new ImportError("PDF 超过 1000 页，请按章节拆分。");
                        result.Track(pdf.NumberOfPages, "页");
                        for (int page = 1; page <= pdf.NumberOfPages; page++)
                        {
                            ct.ThrowIfCancellationRequested();
                            result.Add($"第 {page} 页", ContentOrderTextExtractor.GetText(pdf.GetPage(page)));
                            result.Advance(page);
                        }
                    }
                    break;
                case ".pptx": case ".xlsx": case ".docx":
                    OfficeReader.Read(file, ext, result);
                    break;
                default:
                    bool csv = ext == ".csv";
                    if (!csv) result.Track((int)file.Length, "字节");
                    string text = ReadText(file, result);
                    if (csv) ReadCsv(text, result);
                    else if (manual) result.Add("正文", text);
                    else
                    {
                        using var lines = new StringReader(text);
                        var group = new DocumentLines(result);
                        int number = 0;
                        while (lines.ReadLine() is string line) group.Append(++number, line);
                        group.Flush();
                    }
                    break;
            }
            ct.ThrowIfCancellationRequested();
            return result.Finish(Path.GetFileName(path));
        }
        catch (OperationCanceledException) { throw; }
        catch (ImportError ex) { throw new InvalidDataException(ex.Message); }
        catch (PdfDocumentEncryptedException) { throw new InvalidDataException("PDF 已加密，请先另存为未加密副本。"); }
        catch (DecoderFallbackException) { throw new InvalidDataException("文件编码无法识别，请另存为 UTF-8 文本。"); }
        catch (MalformedLineException ex) { throw new InvalidDataException($"CSV 第 {ex.LineNumber} 行的引号或分隔符有误。"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { throw new InvalidDataException("无法打开文件，请确认文件仍存在、已保存并且可读取。"); }
        catch (Exception ex) when (ex is not OutOfMemoryException and not AccessViolationException)
        {
            ct.ThrowIfCancellationRequested();
            throw new InvalidDataException($"无法解析 {ext[1..].ToUpperInvariant()}，请检查格式、加密状态或重新另存为副本。");
        }
    }

    private static string LocalFile(string input)
    {
        string path = Path.GetFullPath(input);
        if (path.StartsWith(@"\\") || new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Network)
            throw new ImportError("仅导入本地文件，请先将网络资料另存到本机。");
        // Inspect parents first. A local path can lead to a network share through a directory link.
        var file = new FileInfo(path);
        var components = new Stack<FileSystemInfo>();
        components.Push(file);
        for (var dir = file.Directory; dir != null; dir = dir.Parent) components.Push(dir);
        foreach (var component in components)
        {
            var attributes = File.GetAttributes(component.FullName);
            if ((attributes & FileAttributes.ReparsePoint) != 0 && component.LinkTarget != null)
                throw new ImportError("跳过链接文件或链接目录，请直接选择本地原件。");
            const FileAttributes notLocal = FileAttributes.Offline | (FileAttributes)0x00440000; // cloud recall flags
            if (component == file && (attributes & notLocal) != 0)
                throw new ImportError("文件尚未保存在本地，请先将云端文件下载到本机。");
        }
        return path;
    }

    private static string ReadText(Stream file, DocumentBuilder result)
    {
        Span<byte> prefix = stackalloc byte[4];
        int n = file.Read(prefix);
        Encoding[] bom = [new UTF32Encoding(false, true, true), new UTF32Encoding(true, true, true),
            new UnicodeEncoding(false, true, true), new UnicodeEncoding(true, true, true), new UTF8Encoding(true, true)];
        foreach (var encoding in bom)
            if (prefix[..n].StartsWith(encoding.Preamble)) return Decode(encoding, encoding.Preamble.Length);
        try { return Decode(new UTF8Encoding(false, true), 0); }
        catch (DecoderFallbackException)
        {
            var gb = CodePagesEncodingProvider.Instance.GetEncoding(54936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            if (gb == null) throw;
            return Decode(gb, 0);
        }

        string Decode(Encoding encoding, int skip)
        {
            file.Position = skip;
            using var reader = new StreamReader(file, encoding, false, 8192, true);
            var text = new StringBuilder();
            char[] buffer = new char[8192];
            int count;
            while ((count = reader.Read(buffer)) > 0)
            {
                result.Cancellation.ThrowIfCancellationRequested();
                if (text.Length + count > DocumentLimit) throw new ImportError(DocumentBuilder.OverLimit);
                if (buffer.AsSpan(0, count).Contains('\0')) throw new ImportError("文件含有二进制数据，请另存为 UTF-8 文本。");
                text.Append(buffer, 0, count);
                result.Advance((int)file.Position);
            }
            return text.ToString();
        }
    }

    private static void ReadCsv(string text, DocumentBuilder result)
    {
        // Count physical lines exactly as StringReader does, including line
        // breaks in quoted fields, blank lines and a possible sep= declaration.
        int total = 0;
        if (result.Reporting && text.Length > 0)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if ((i & 8191) == 0) result.Cancellation.ThrowIfCancellationRequested();
                if (text[i] == '\r' || (text[i] == '\n' && (i == 0 || text[i-1] != '\r'))) total++;
            }
            if (text[^1] is not ('\r' or '\n')) total++;
            result.Track(total, "行");
        }
        using var lines = new StringReader(text);
        string first = lines.ReadLine() ?? "";
        bool declared = first.Length == 5 && first.StartsWith("sep=", StringComparison.OrdinalIgnoreCase) &&
            first[4] is ',' or ';' or '\t' or '|';
        char delimiter = declared ? first[4] : Delimiter(first);
        using var csv = new TextFieldParser(declared ? lines : new StringReader(text))
        {
            TextFieldType = FieldType.Delimited, Delimiters = [delimiter.ToString()],
            HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = true
        };
        var group = new DocumentLines(result, repeatHeader: true);
        while (!csv.EndOfData)
        {
            result.Cancellation.ThrowIfCancellationRequested();
            int start = (int)csv.LineNumber;
            var fields = csv.ReadFields();
            if (fields == null) break;
            int end = csv.LineNumber > 0 ? (int)csv.LineNumber - 1 : start + fields.Sum(s => s.Count(c => c == '\n'));
            int offset = declared ? 1 : 0;
            if (!fields.All(string.IsNullOrWhiteSpace))
                group.Append(start + offset, string.Join(" | ", fields.Select(f => f.ReplaceLineEndings(" "))), end + offset);
            result.Advance(end + offset);
        }
        group.Flush();
        result.Advance(total); // EndOfData also consumes trailing blank lines.

        static char Delimiter(string line)
        {
            int commas = 0, semicolons = 0, tabs = 0;
            bool quoted = false;
            foreach (char c in line)
            {
                if (c == '"') quoted = !quoted;
                if (quoted) continue;
                if (c == ',') commas++;
                if (c == ';') semicolons++;
                if (c == '\t') tabs++;
            }
            if (tabs > commas && tabs > semicolons) return '\t';
            return semicolons > commas ? ';' : ',';
        }
    }
}

internal sealed class ImportError(string message) : Exception(message);

internal sealed class DocumentBuilder(CancellationToken cancellation, Action<int,int,string>? report = null)
{
    public const string OverLimit = "单份资料的文字超过 80 万字符，请按章节或工作表拆分。";
    private readonly List<DocumentPart> parts = [];
    private int length;
    public CancellationToken Cancellation => cancellation;
    public bool Reporting => report != null;
    private int position, total;
    private string unit = "";

    public void Track(int count, string label)
    {
        if (report == null || count <= 0) return;
        total = count;
        unit = label;
        Publish();
    }

    // At most 100 callbacks including start and success. Ignore read-ahead
    // repeats and previously counted bytes during UTF-8 -> GB18030 retry.
    public void Advance(int done)
    {
        if (total == 0 || done <= position || done > total) return;
        long previous = position * 99L / total;
        position = done;
        if (done < total && done * 99L / total > previous) Publish();
    }

    private void Publish()
    {
        cancellation.ThrowIfCancellationRequested();
        report?.Invoke(position, total, unit);
        cancellation.ThrowIfCancellationRequested();
    }

    public void Add(string location, string text)
    {
        cancellation.ThrowIfCancellationRequested();
        text = text.Trim();
        if (text.Length == 0) return;
        if (text.Length > NotesFiles.DocumentLimit - length) throw new ImportError(OverLimit);
        if (parts.Count >= 10_000) throw new ImportError("资料分段过多，请拆分为多个文件。");
        parts.Add(new(location, text));
        length += text.Length;
    }
    public ProjectDocument Finish(string name)
    {
        if (parts.Count == 0) throw new ImportError("没有可提取的正文。扫描件和图片需要先做文字识别。");
        var document = new ProjectDocument(name, parts.ToArray());
        if (total > 0 && position == total) Publish();
        return document;
    }
}

/// <summary>Keep a bounded set of adjacent lines together. Repeat the first visible table row for context.</summary>
internal sealed class DocumentLines(DocumentBuilder result, string prefix = "", string unit = "行", bool repeatHeader = false)
{
    private readonly StringBuilder text = new();
    private int first, last, count;
    private string? header;
    private bool repeated;

    public void Append(int number, string line, int? end = null)
    {
        result.Cancellation.ThrowIfCancellationRequested();
        if (text.Length == 0 && string.IsNullOrWhiteSpace(line)) return;
        if (line.Length > NotesFiles.DocumentLimit) throw new ImportError(DocumentBuilder.OverLimit);
        // A typical table block should fit a single retrieval passage with column names and units intact.
        int limit = repeatHeader ? Math.Max(220, (header?.Length ?? 0) + 80) : 1400;
        int prefixLength = repeated && header != null ? header.Length + Environment.NewLine.Length : 0;
        if (count > 0 && (prefixLength + text.Length + Environment.NewLine.Length + line.Length > limit || count >= 60)) Flush();
        if (count == 0) first = number;
        if (repeatHeader && header == null) header = line;
        if (count++ > 0) text.AppendLine();
        text.Append(line);
        last = end ?? number;
    }

    public void Flush()
    {
        if (count == 0) return;
        string span = first == last ? $"{first}" : $"{first}–{last}";
        string content = text.ToString();
        if (repeated && header != null) content = header + Environment.NewLine + content;
        result.Add($"{prefix}第 {span} {unit}", content);
        repeated = true;
        text.Clear();
        count = 0;
    }
}
