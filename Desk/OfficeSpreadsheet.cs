using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace EchoDesk;

internal sealed partial class OfficeReader
{
    private enum Display { Raw, Percent, Date, Time, Hidden }
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private void Excel()
    {
        var shared = new List<string>();
        if (package.GetEntry("xl/sharedStrings.xml") != null)
        {
            int chars = 0;
            foreach (var item in Fragments("xl/sharedStrings.xml", "si"))
            {
                string value = RichText(item);
                if ((chars += value.Length) > 5_000_000 || shared.Count >= 800_000)
                    throw new ImportError("工作簿的共享字符串表过大，请拆分工作簿。");
                shared.Add(value);
            }
        }
        bool date1904 = Fragments("xl/workbook.xml", "workbookPr").Any(n => On(Attribute(n, "date1904")));
        var formats = Formats();
        int sequence = 0;
        foreach (var (path, sheet) in OrderedParts("xl", "workbook", "sheet", "worksheets"))
        {
            sequence++;
            // Worksheet labels are metadata, not paths. Reject names that could masquerade as a path.
            string name = sheet.Length is > 0 and <= 31 && !sheet.Any(c => char.IsControl(c) || c is '/' or '\\' or ':')
                ? $"「{sheet}」" : $"{sequence} ";
            var rows = new DocumentLines(output, $"工作表{name} · ", repeatHeader: true);
            bool[] hidden = new bool[16385];
            int row = 0;
            foreach (var item in Fragments(path, "col", "row"))
            {
                if (item.Name.LocalName == "col")
                {
                    if (On(Attribute(item, "hidden")) && int.TryParse(Attribute(item, "min"), out int min) &&
                        int.TryParse(Attribute(item, "max"), out int max) && min >= 1 && max <= 16384 && min <= max)
                        Array.Fill(hidden, true, min, max - min + 1);
                    continue;
                }
                row = int.TryParse(Attribute(item, "r"), out int parsed) && parsed is > 0 and <= 1048576 ? parsed : row + 1;
                if (On(Attribute(item, "hidden"))) continue;
                var line = new StringBuilder();
                int previous = 0, current = 0;
                foreach (var cell in item.Elements().Where(e => e.Name.LocalName == "c"))
                {
                    output.Cancellation.ThrowIfCancellationRequested();
                    var address = Attribute(cell, "r");
                    current = Column(address, current + 1);
                    if (hidden[current]) continue;
                    Display format = int.TryParse(Attribute(cell, "s"), out int index) && index >= 0 && index < formats.Count
                        ? formats[index] : Display.Raw;
                    if (format == Display.Hidden) continue;
                    string value = CellValue(cell, shared, format, date1904);
                    if (string.IsNullOrWhiteSpace(value)) continue;
                    if (previous > 0) line.Append(" | ");
                    int skipped = current - previous - 1;
                    if (skipped > 16) line.Append("[第 ").Append(current).Append(" 列] ");
                    else for (int i = 0; i < skipped; i++) line.Append("— | ");
                    line.Append(value.ReplaceLineEndings(" "));
                    if (line.Length > NotesFiles.DocumentLimit) throw new ImportError(DocumentBuilder.OverLimit);
                    previous = current;
                }
                if (line.Length > 0) rows.Append(row, line.ToString());
            }
            rows.Flush();
        }
    }

    private static int Column(string address, int fallback)
    {
        int number = 0;
        foreach (char c in address)
        {
            if (!char.IsAsciiLetter(c)) break;
            number = number * 26 + char.ToUpperInvariant(c) - 'A' + 1;
            if (number > 16384) break;
        }
        if (number == 0) number = fallback;
        if (number is < 1 or > 16384) throw new ImportError("工作表列号无效。");
        return number;
    }

    private static string RichText(XElement value) => string.Concat(value.Descendants().Where(n =>
        n.Name.LocalName == "t" && !n.Ancestors().Any(a => a.Name.LocalName == "rPh")).Select(n => n.Value));

    private static string CellValue(XElement cell, List<string> shared, Display display, bool date1904)
    {
        string type = Attribute(cell, "t");
        if (type == "inlineStr") return RichText(cell);
        var value = cell.Elements().FirstOrDefault(e => e.Name.LocalName == "v")?.Value;
        if (string.IsNullOrEmpty(value))
            return cell.Elements().Any(e => e.Name.LocalName == "f") ? "[未缓存公式结果]" : "";
        if (type == "s") return int.TryParse(value, out int index) && index >= 0 && index < shared.Count
            ? shared[index] : throw new ImportError("工作表引用的共享文本不存在，请重新保存文件。");
        if (type == "b") return On(value) ? "是" : "否";
        if (type is not ("" or "n")) return value;
        if (display == Display.Percent && decimal.TryParse(value, NumberStyles.Float, Invariant, out decimal ratio) &&
            ratio is >= -1e25m and <= 1e25m) return (ratio * 100).ToString("G29", Invariant) + "%";
        if (display is Display.Date or Display.Time &&
            double.TryParse(value, NumberStyles.Float, Invariant, out double serial) && serial is >= 0 and < 2_955_000)
        {
            var date = DateTime.FromOADate(serial + (date1904 ? 1462 : serial < 60 ? 1 : 0));
            if (display == Display.Time) return date.ToString("HH:mm:ss", Invariant);
            return date.ToString(date.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", Invariant);
        }
        return value;
    }

    private List<Display> Formats()
    {
        var result = new List<Display>();
        if (package.GetEntry("xl/styles.xml") == null) return result;
        var custom = new Dictionary<int, Display>();
        foreach (var element in Fragments("xl/styles.xml", "numFmt", "cellXfs"))
        {
            if (element.Name.LocalName == "numFmt")
            {
                if (int.TryParse(Attribute(element, "numFmtId"), out int id)) custom[id] = Custom(Attribute(element, "formatCode"));
                continue;
            }
            foreach (var style in element.Elements().Where(x => x.Name.LocalName == "xf"))
            {
                int.TryParse(Attribute(style, "numFmtId"), out int id);
                result.Add(custom.TryGetValue(id, out var display) ? display : id switch
                {
                    9 or 10 => Display.Percent,
                    >= 14 and <= 17 or 22 or >= 27 and <= 36 or >= 50 and <= 58 => Display.Date,
                    >= 18 and <= 21 or 45 or 47 => Display.Time,
                    _ => Display.Raw
                });
            }
        }
        return result;
    }

    private static Display Custom(string pattern)
    {
        if (pattern.Trim() == ";;;") return Display.Hidden;
        var literal = new StringBuilder();
        bool quote = false, bracket = false;
        for (int i = 0; i < pattern.Length; i++)
        {
            char c = pattern[i];
            if (c == '\\') { i++; continue; }
            if (c == '"') { quote = !quote; continue; }
            if (quote) continue;
            if (c == '[') { bracket = true; continue; }
            if (c == ']') { bracket = false; continue; }
            if (!bracket) literal.Append(char.ToLowerInvariant(c));
        }
        string symbols = literal.ToString();
        if (symbols.Contains('%')) return Display.Percent;
        if (symbols.Contains('y') || symbols.Contains('d')) return Display.Date;
        if (symbols.Contains('h') && symbols.Contains(':')) return Display.Time;
        return Display.Raw;
    }
}
