using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace EchoDesk;

/// <summary>Read text-bearing Open XML parts only. Never extract files or dereference external targets.</summary>
internal sealed partial class OfficeReader(ZipArchive package, DocumentBuilder output)
{
    private const long XmlPartLimit = 48_000_000;
    private long xmlBudget = 110_000_000;

    public static void Read(Stream source, string extension, DocumentBuilder result)
    {
        using var zip = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        if (zip.Entries.Count > 8192) throw new ImportError("Office 文档内部文件过多，请分拆后导入。");
        var reader = new OfficeReader(zip, result);
        switch (extension)
        {
            case ".docx": reader.Word(); break;
            case ".pptx": reader.PowerPoint(); break;
            case ".xlsx": reader.Excel(); break;
        }
    }

    // Materialize one paragraph, row, shared string or relationship at a time.
    // The dictionary reader prohibits DTDs and limits nesting inside individual subtrees too.
    private IEnumerable<XElement> Fragments(string path, params string[] names)
    {
        output.Cancellation.ThrowIfCancellationRequested();
        var entry = package.GetEntry(path) ?? throw new ImportError("Office 文档缺少正文或引用的页面，请重新另存为副本。");
        if (entry.Length > XmlPartLimit || (xmlBudget -= entry.Length) < 0)
            throw new ImportError("Office 文档的 XML 数据过大，请按章节或工作表拆分。");
        using var source = entry.Open();
        // DOCX does not provide a dependable paragraph or page count. The
        // uncompressed main document stream has a known, bounded byte length.
        bool word = output.Reporting && path == "word/document.xml";
        if (word) output.Track((int)entry.Length, "字节");
        using var input = new BoundedXml(source, entry.Length, output.Cancellation, word ? output.Advance : null);
        using var reader = XmlDictionaryReader.CreateTextReader(input, new XmlDictionaryReaderQuotas
        {
            MaxDepth = 100, MaxStringContentLength = 1_000_000, MaxNameTableCharCount = 100_000,
            MaxArrayLength = 1_000_000, MaxBytesPerRead = 128_000
        });
        while (reader.Read())
        {
            output.Cancellation.ThrowIfCancellationRequested();
            if (reader.NodeType != XmlNodeType.Element) continue;
            if (reader.Depth == 0 && reader.LocalName == "sld" && reader.GetAttribute("show") is "0" or "false")
                yield break;
            if (reader.LocalName is "del" or "moveFrom" && path == "word/document.xml")
            {
                using var ignored = reader.ReadSubtree();
                continue;
            }
            if (!names.Contains(reader.LocalName)) continue;
            using var subtree = reader.ReadSubtree();
            yield return XElement.Load(subtree, LoadOptions.PreserveWhitespace);
        }
    }

    // Check the bytes produced by the ZIP decoder, not just the size in its central directory.
    private sealed class BoundedXml(Stream input, long limit, CancellationToken cancellation, Action<int>? progress) : Stream
    {
        private long read;
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            cancellation.ThrowIfCancellationRequested();
            int size = input.Read(buffer);
            if ((read += size) > limit) throw new ImportError("Office 文档的解压长度异常，请重新保存。");
            progress?.Invoke((int)read);
            return size;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => limit;
        public override long Position { get => read; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static string Attribute(XElement node, string name) =>
        node.Attributes().FirstOrDefault(a => a.Name.LocalName == name)?.Value ?? "";
    private static bool On(string? value) => value is "1" or "true" or "on";

    private string Paragraph(XElement p, bool word)
    {
        var text = new StringBuilder();
        var hidden = word ? p.Descendants().Where(n => n.Name.LocalName == "vanish" &&
            Attribute(n, "val") is not ("0" or "false")).Select(n => n.Parent?.Parent).ToHashSet() : null;
        foreach (var node in p.Descendants())
        {
            output.Cancellation.ThrowIfCancellationRequested();
            if (node.Name.LocalName is not ("t" or "tab" or "br" or "cr")) continue;
            if (hidden != null && node.Ancestors().Any(a => a.Name.LocalName is "del" or "moveFrom" || hidden.Contains(a)))
                continue;
            text.Append(node.Name.LocalName switch { "t" => node.Value, "tab" => "\t", _ => "\n" });
            if (text.Length > NotesFiles.DocumentLimit) throw new ImportError(DocumentBuilder.OverLimit);
        }
        return text.ToString().Trim();
    }

    private void Word()
    {
        int number = 0;
        var group = new DocumentLines(output, unit: "段");
        foreach (var p in Fragments("word/document.xml", "p"))
        {
            number++;
            string content = Paragraph(p, true);
            if (content.Length == 0) continue;
            var style = p.Descendants().FirstOrDefault(e => e.Name.LocalName == "pStyle");
            if (style != null && (Attribute(style, "val").StartsWith("Heading", StringComparison.OrdinalIgnoreCase) ||
                Attribute(style, "val").StartsWith("标题"))) group.Flush();
            group.Append(number, content);
        }
        group.Flush();
    }

    private void PowerPoint()
    {
        int number = 0;
        foreach (var (part, _) in OrderedParts("ppt", "presentation", "sldId", "slides"))
        {
            number++;
            var slide = new StringBuilder();
            foreach (var p in Fragments(part, "p"))
            {
                string content = Paragraph(p, false);
                if (content.Length > 0) slide.AppendLine(content);
                if (slide.Length > NotesFiles.DocumentLimit + 2) throw new ImportError(DocumentBuilder.OverLimit);
            }
            output.Add($"第 {number} 张幻灯片", slide.ToString());
        }
    }

    // Respect the order in the presentation/workbook, which can differ from the numbers in ZIP member names.
    private IEnumerable<(string Path, string Name)> OrderedParts(string folder, string root, string member, string area)
    {
        var relations = new Dictionary<string, string>(StringComparer.Ordinal);
        var chartSheets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rel in Fragments($"{folder}/_rels/{root}.xml.rels", "Relationship"))
        {
            if (Attribute(rel, "TargetMode").Equals("External", StringComparison.OrdinalIgnoreCase)) continue;
            if (folder == "xl" && Attribute(rel, "Type").EndsWith("/chartsheet", StringComparison.Ordinal))
            {
                chartSheets.Add(Attribute(rel, "Id"));
                continue;
            }
            string target = Attribute(rel, "Target");
            string relative = target.StartsWith('/') ? target[1..] : folder + "/" + target;
            if (!relative.StartsWith($"{folder}/{area}/", StringComparison.Ordinal) ||
                !relative.EndsWith(".xml", StringComparison.Ordinal) || relative.Contains("..") || relative.Contains('\\') ||
                relative.Contains(':') || relative.Contains('%')) continue;
            relations.Add(Attribute(rel, "Id"), relative);
        }
        // Collect only the ordered references, not page contents. A malformed
        // manifest may repeat the same reference arbitrarily often. Fall back
        // to streaming in that case instead of growing a second unbounded list.
        List<(string Path, string Name)>? pending = output.Reporting ? [] : null;
        foreach (var item in Fragments($"{folder}/{root}.xml", member))
        {
            if (Attribute(item, "state") is "hidden" or "veryHidden") continue;
            string id = item.Attributes().FirstOrDefault(a => a.Name.LocalName == "id" && a.Name.Namespace != XNamespace.None)?.Value ?? "";
            if (chartSheets.Contains(id)) continue;
            if (!relations.TryGetValue(id, out string? path))
                throw new ImportError("文档页面引用无效或指向外部资源，未读取外部内容。请另存为普通文档。");
            if (pending != null && pending.Count == package.Entries.Count)
            {
                foreach (var previous in pending) yield return previous;
                pending = null;
            }
            var part = (path, Attribute(item, "name"));
            if (pending == null) yield return part;
            else pending.Add(part);
        }
        if (pending == null) yield break;
        output.Track(pending.Count, folder == "ppt" ? "张" : "个工作表");
        for (int i = 0; i < pending.Count; i++)
        {
            yield return pending[i];
            // Enumeration resumes only after the caller finished the entire
            // slide or worksheet, including filters and text extraction.
            output.Advance(i + 1);
        }
    }
}
