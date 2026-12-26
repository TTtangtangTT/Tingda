using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using EchoDesk;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

int checks = 0;
string root = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, $"generated-{Guid.NewGuid():N}")).FullName;
string FileName(string name) => Path.Combine(root, name);
void Check(bool value, string detail)
{
    if (!value) throw new Exception(detail);
    checks++;
}
void Reject(Action action, string detail)
{
    try { action(); throw new Exception($"Accepted invalid input for {detail}"); }
    catch (InvalidDataException ex)
    {
        Check(ex.Message.Any(c => c >= 0x4e00 && c < 0x9fff) && !ex.Message.Contains(root), "unlocalized or leaked path");
        Console.WriteLine($"Rejected {detail}: {ex.Message}");
    }
}
ProjectDocument Read(string name)
{
    var doc = NotesFiles.ReadDocument(FileName(name), default);
    Check(doc.Name == name && doc.Length > 0 && doc.Parts.All(p => p.Location.Length > 0 && !p.Location.Contains(root)), "source labels");
    Console.WriteLine($"{doc.Name}: {doc.Parts.Length} parts, {doc.Length} chars, {doc.Parts[0].Location} ... {doc.Parts[^1].Location}");
    return doc;
}
void Progress(string name, int total, string unit, bool intermediate = true)
{
    var reports = new List<(int Done, int Total, string Unit)>();
    string path = FileName(name);
    var doc = NotesFiles.ReadDocument(path, default, (d,t,u) => reports.Add((d,t,u)));
    Check(reports.Count is >= 2 and <= 100 && (!intermediate || reports.Count > 2), "unexpected progress count: "+name);
    Check(reports[0] == (0,total,unit) && reports[^1] == (total,total,unit), "start/end units: "+name);
    Check(reports.All(p=>p.Total==total && p.Unit==unit && p.Done>=0 && p.Done<=total) &&
        reports.Zip(reports.Skip(1)).All(pair=>pair.First.Done<pair.Second.Done), "out-of-order progress: "+name);
    Check(doc.Parts.SequenceEqual(NotesFiles.ReadDocument(path,default).Parts), "progress changed text or locations: "+name);
    string sample = reports.Count>2 ? $" -> {reports[reports.Count/2].Done}" : "";
    Console.WriteLine($"Progress {name}: {reports.Count} events, 0{sample} -> {total} {unit}");
    if (!intermediate) return;
    using var stop = new CancellationTokenSource();
    bool completed = false;
    try
    {
        NotesFiles.ReadDocument(path,stop.Token,(d,t,_) => { if (d==t) completed=true; else if (d>0) stop.Cancel(); });
        throw new Exception("ignored cancellation during progress: "+name);
    }
    catch (OperationCanceledException) { Check(stop.IsCancellationRequested && !completed,"cancel emitted completion: "+name); }
}
void FailedProgress(string name)
{
    bool completed = false;
    Reject(() => NotesFiles.ReadDocument(FileName(name),default,(d,t,_) => completed |= d==t), name);
    Check(!completed, "invalid file emitted completion: "+name);
}
void Text(string name, string text, Encoding? encoding = null) => File.WriteAllText(FileName(name), text, encoding ?? new UTF8Encoding(false));
void Package(string name, params (string part, string xml)[] entries)
{
    using var zip = new ZipArchive(File.Create(FileName(name)), ZipArchiveMode.Create);
    foreach (var (part, xml) in entries)
    {
        using var writer = new StreamWriter(zip.CreateEntry(part).Open(), Encoding.UTF8);
        writer.Write(xml);
    }
}
const string office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
const string package = "http://schemas.openxmlformats.org/package/2006/relationships";
const string word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
const string excel = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
const string slides = "http://schemas.openxmlformats.org/presentationml/2006/main";
const string draw = "http://schemas.openxmlformats.org/drawingml/2006/main";
try
{
    Check(NotesFiles.MaxLength == 60000, "manual text limit");
    Check(NotesFiles.IsSupported("report.PdF") && NotesFiles.IsSupported("应用.PY") &&
        NotesFiles.IsSupported("README.md") && NotesFiles.IsSupported("xx.Ts"), "allowed extensions");
    foreach (var name in new[] { ".env", "config.py", "credentials.txt", "api-key.md", "settings.ts", "~$test.DOCX", "run.ps1", "macro.xlsm" })
        Check(!NotesFiles.IsSupported(name), "unsupported file accepted: " + name);
    Text("项目.md", "# 关键指标\r\n\r\n时延缩短到 42 ms。");
    var md = Read("项目.md");
    Check(md.Parts.Single().Text == "# 关键指标\r\n\r\n时延缩短到 42 ms。" && md.Parts[0].Location.Contains("1–3"), "Markdown");
    Text("中文.txt", "水体变化监测，基于遥感影像。", CodePagesEncodingProvider.Instance.GetEncoding(936)!);
    Check(Read("中文.txt").Parts.Single().Text.Contains("遥感影像"), "GBK");
    Text("文档.txt", "点云聚类。", Encoding.Unicode);
    Check(Read("文档.txt").Parts.Single().Text == "点云聚类。", "UTF-16");
    Text("sample.py", "def example():\n    return 43");
    Check(Read("sample.py").Parts[0].Text.Contains("    return 43"), "source indentation");
    Check(NotesFiles.Read(FileName("sample.py")) == "def example():\n    return 43", "legacy newlines");
    Text("separator.csv", "sep=;\n名称;时延\n\"包含,逗号\";37\n");
    var marker = Read("separator.csv");
    Check(marker.Parts[0].Text == "名称 | 时延\r\n包含,逗号 | 37" && marker.Parts[0].Location.Contains("2–3"), "explicit delimiter");
    Text("multi.csv", "项目,时延,说明\r\n\"导航,演示\",37,\"第一行\r\n第二行\"\r\n" +
        string.Concat(Enumerable.Range(0, 140).Select(i => $"实验{i},{i},\"双引号\"\"{i}\"\r\n")));
    var csv = Read("multi.csv");
    Check(csv.Parts.Length >= 3 && csv.Parts.All(p => p.Text.StartsWith("项目 | 时延 | 说明")) &&
        csv.Parts[0].Text.Contains("导航,演示 | 37 | 第一行 第二行") && csv.Parts[^1].Text.Contains("双引号\"139") &&
        csv.Parts[^1].Location.Contains("143"), "CSV quoting, headers and line numbers");
    Check(csv.Parts.All(p => p.Text.Length <= 234), "CSV retrieval window");
    Text("bad.csv", "A,B\n\"bad,C");
    Reject(() => Read("bad.csv"), "malformed CSV");

    Package("项目.docx", ("word/document.xml", $"""
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <w:document xmlns:w="{word}"><w:body>
          <w:p><w:r><w:t>方法</w:t><w:tab/><w:t>基线</w:t></w:r></w:p>
          <w:p><w:pPr><w:pStyle w:val="Heading1"/></w:pPr><w:r><w:t>结果</w:t></w:r></w:p>
          <w:tbl><w:tr><w:tc><w:p><w:r><w:t>95.7%</w:t></w:r><w:r><w:rPr><w:vanish/></w:rPr><w:t>SECRET</w:t></w:r></w:p></w:tc></w:tr></w:tbl>
          <w:del><w:p><w:r><w:t>DELETED</w:t></w:r></w:p></w:del>
        </w:body></w:document>
        """));
    var docx = Read("项目.docx");
    Check(docx.Parts.Length == 2 && docx.Parts[0].Text == "方法\t基线" && docx.Parts[1].Text == "结果\r\n95.7%", "Word body extraction");
    Package("legacy.docx", ("word/document.xml", $"<w:document xmlns:w=\"{word}\"><w:body><w:p><w:r><w:t>模拟文档</w:t></w:r></w:p></w:body></w:document>"));
    Check(NotesFiles.Read(FileName("legacy.docx")) == "模拟文档", "legacy .docx Read");
    if (args.Contains("--python-docx"))
    {
        var command = new ProcessStartInfo("python") { UseShellExecute = false, CreateNoWindow = true };
        command.ArgumentList.Add("-c");
        command.ArgumentList.Add("""
            import sys, docx
            d = docx.Document()
            d.add_heading("Independent export", level=1)
            d.add_paragraph("Evaluation of latency")
            d.add_table(rows=1, cols=1).cell(0,0).text = "37 ms"
            d.sections[0].header.paragraphs[0].text = "skip header"
            d.save(sys.argv[1])
            """);
        command.ArgumentList.Add(FileName("export.docx"));
        using var child = Process.Start(command)!;
        Check(child.WaitForExit(15000) && child.ExitCode == 0, "independent DOCX writer");
        string content = NotesFiles.Read(FileName("export.docx"));
        Check(content.Contains("Independent export") && content.Contains("37 ms") && !content.Contains("skip header"), "python-docx");
        using (var zip = ZipFile.OpenRead(FileName("export.docx")))
            Progress("export.docx",(int)zip.GetEntry("word/document.xml")!.Length,"字节",intermediate:false);
        Console.WriteLine("Independent python-docx export OK");
    }

    string Slide(string value, int visible = 1) => $"<p:sld xmlns:p=\"{slides}\" xmlns:a=\"{draw}\" show=\"{visible}\"><p:cSld><p:spTree><p:sp><p:txBody><a:p><a:r><a:t>{value}</a:t></a:r><a:r><a:t>页</a:t></a:r></a:p></p:txBody></p:sp></p:spTree></p:cSld></p:sld>";
    string main = $"<p:presentation xmlns:p=\"{slides}\" xmlns:r=\"{office}\"><p:sldIdLst><p:sldId id=\"256\" r:id=\"r2\"/><p:sldId id=\"257\" r:id=\"r3\"/><p:sldId id=\"258\" r:id=\"r1\"/></p:sldIdLst></p:presentation>";
    Package("项目.pptx", ("ppt/presentation.xml", main),
        ("ppt/_rels/presentation.xml.rels", $"<Relationships xmlns=\"{package}\"><Relationship Id=\"r1\" Target=\"slides/slide1.xml\"/><Relationship Id=\"r2\" Target=\"/ppt/slides/slide2.xml\"/><Relationship Id=\"r3\" Target=\"slides/slide3.xml\"/></Relationships>"),
        ("ppt/slides/slide1.xml", Slide("第三")), ("ppt/slides/slide2.xml", Slide("第一")), ("ppt/slides/slide3.xml", Slide("隐藏", 0)),
        ("ppt/notesSlides/notesSlide2.xml", Slide("不导入备注")));
    var pptx = Read("项目.pptx");
    Check(pptx.Parts.Select(p => p.Text).SequenceEqual(["第一页", "第三页"]) && pptx.Parts[1].Location.Contains("3"), "PowerPoint order or hidden slides");
    Package("external.pptx", ("ppt/presentation.xml", main),
        ("ppt/_rels/presentation.xml.rels", $"<Relationships xmlns=\"{package}\"><Relationship Id=\"r2\" Target=\"https://example.invalid/slide.xml\" TargetMode=\"External\"/></Relationships>"));
    Reject(() => Read("external.pptx"), "external slide target");

    string extraRows = string.Concat(Enumerable.Range(4, 135).Select(i => $"<row r=\"{i}\"><c r=\"A{i}\" t=\"inlineStr\"><is><t>组{i}</t></is></c><c r=\"B{i}\"><v>{i}</v></c></row>"));
    Package("结果.xlsx",
        ("xl/workbook.xml", $"<workbook xmlns=\"{excel}\" xmlns:r=\"{office}\"><workbookPr date1904=\"0\"/><sheets><sheet name=\"试验指标\" sheetId=\"1\" r:id=\"a\"/><sheet name=\"隐藏\" state=\"veryHidden\" sheetId=\"2\" r:id=\"b\"/></sheets></workbook>"),
        ("xl/_rels/workbook.xml.rels", $"<Relationships xmlns=\"{package}\"><Relationship Id=\"a\" Target=\"worksheets/sheet2.xml\"/></Relationships>"),
        ("xl/styles.xml", $"<styleSheet xmlns=\"{excel}\"><numFmts><numFmt numFmtId=\"165\" formatCode=\"yyyy-mm-dd\"/></numFmts><cellXfs><xf numFmtId=\"0\"/><xf numFmtId=\"10\"/><xf numFmtId=\"165\"/></cellXfs></styleSheet>"),
        ("xl/sharedStrings.xml", $"<sst xmlns=\"{excel}\"><si><t>组别</t></si><si><r><t>准确</t></r><r><t>率</t></r></si></sst>"),
        ("xl/worksheets/sheet2.xml", $"""
            <worksheet xmlns="{excel}">
              <cols><col min="6" max="8" hidden="1"/></cols>
              <sheetData>
                <row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1" t="s"><v>1</v></c></row>
                <row r="2"><c r="A2" t="inlineStr"><is><t>第三组</t></is></c>
                  <c r="B2" s="1"><f>ROUND(A4,2)</f><v>0.978</v></c><c r="C2" s="2"><v>45292</v></c>
                  <c r="D2" t="b"><v>1</v></c><c r="E2"><f>not_executed(A4)</f></c>
                  <c r="F2" t="str"><v>SECRET</v></c></row>
                <row r="3" hidden="1"><c r="A3" t="str"><v>SECRET</v></c></row>
                {extraRows}
              </sheetData>
            </worksheet>
            """));
    var book = Read("结果.xlsx");
    Check(book.Parts.Length >= 3 && book.Parts.All(p => p.Location.Contains("试验指标") && p.Text.StartsWith("组别 | 准确率") &&
        !p.Text.Contains("SECRET") && !p.Text.Contains("not_executed")), "Excel sheet/header/hidden data");
    Check(book.Parts[0].Text.Contains("第三组 | 97.8% | 2024-01-01 | 是 | [未缓存公式结果]"), "Excel typed data");
    Check(book.Parts[^1].Text.Contains("组138 | 138") && book.Parts[^1].Location.Contains("138"), "Excel rows");
    Check(book.Parts.All(p => p.Text.Length <= 234), "Excel retrieval window");

    var builder = new PdfDocumentBuilder();
    var font = builder.AddStandard14Font(Standard14Font.Helvetica);
    builder.AddPage(400, 400);
    builder.AddPage(400, 400).AddText("Test method", 14, new PdfPoint(20, 200), font);
    builder.AddPage(400, 400).AddText("Latency 37 ms", 14, new PdfPoint(20, 200), font);
    File.WriteAllBytes(FileName("report.pdf"), builder.Build());
    var pdf = Read("report.pdf");
    Check(pdf.Parts.Length == 2 && pdf.Parts[0].Location.Contains("2") && pdf.Parts[1].Text.Contains("Latency 37 ms"), "PDF page text");
    var many = new PdfDocumentBuilder();
    for (int i = 0; i < 1001; i++) many.AddPage(20, 20);
    File.WriteAllBytes(FileName("many.pdf"), many.Build());
    Reject(() => Read("many.pdf"), "PDF pages");
    var blank = new PdfDocumentBuilder();
    blank.AddPage(240, 240);
    File.WriteAllBytes(FileName("blank.pdf"), blank.Build());
    Reject(() => Read("blank.pdf"), "no extractable PDF text");

    Text("manual.txt", new string('a', 60_001));
    Reject(() => NotesFiles.Read(FileName("manual.txt")), "manual overflow");
    Check(Read("manual.txt").Length == 60_001, "library length");
    Text("max.txt", new string('字', 800_000));
    Check(Read("max.txt").Length == 800_000, "boundary document length");
    Text("large.txt", new string('中', 800_001));
    Reject(() => Read("large.txt"), "document overflow");
    using (var stream = File.Create(FileName("huge.pdf"))) stream.SetLength(50_000_001);
    Reject(() => Read("huge.pdf"), "file size");
    Text("binary.txt", "abc\0fake");
    Reject(() => Read("binary.txt"), "binary");
    Package("invalid.docx", ("word/document.xml", $"<!DOCTYPE root [<!ENTITY x 'fake'>]><w:document xmlns:w=\"{word}\"><w:p><w:r><w:t>&x;</w:t></w:r></w:p></w:document>"));
    Reject(() => Read("invalid.docx"), "DTD");
    Package("deep.docx", ("word/document.xml", $"<w:document xmlns:w=\"{word}\"><w:p>" + string.Concat(Enumerable.Repeat("<w:r>", 130)) + "<w:t>too deep</w:t>" + string.Concat(Enumerable.Repeat("</w:r>", 130)) + "</w:p></w:document>"));
    Reject(() => Read("deep.docx"), "XML depth");
    using (var zip = new ZipArchive(File.Create(FileName("bomb.docx")), ZipArchiveMode.Create))
    using (var stream = zip.CreateEntry("word/document.xml", CompressionLevel.Fastest).Open())
    {
        var bytes = new byte[1_000_000];
        for (int i = 0; i < 49; i++) stream.Write(bytes);
    }
    Reject(() => Read("bomb.docx"), "inflated Office part");
    Progress("report.pdf",3,"页"); // Includes the blank first page.
    Progress("项目.pptx",3,"张"); // The hidden slide is inspected, but its text is never imported.
    string repeated = string.Concat(Enumerable.Range(1,5).Select(i=>$"""<p:sldId id="{256+i}" r:id="slide"/>"""));
    Package("重复引用.pptx",
        ("ppt/presentation.xml",$"""<p:presentation xmlns:p="{slides}" xmlns:r="{office}"><p:sldIdLst>{repeated}</p:sldIdLst></p:presentation>"""),
        ("ppt/_rels/presentation.xml.rels",$"""<Relationships xmlns="{package}"><Relationship Id="slide" Target="slides/slide1.xml"/></Relationships>"""),
        ("ppt/slides/slide1.xml",Slide("重复")));
    int fallbackEvents = 0;
    var fallback = NotesFiles.ReadDocument(FileName("重复引用.pptx"),default,(_,_,_)=>fallbackEvents++);
    Check(fallbackEvents==0 && fallback.Parts.Length==5,"oversized reference list falls back to streaming without misleading totals");
    Progress("结果.xlsx",1,"个工作表",intermediate:false);
    Package("多表.xlsx",
        ("xl/workbook.xml",$"""<workbook xmlns="{excel}" xmlns:r="{office}"><sheets><sheet name="甲" r:id="a"/><sheet name="隐藏" state="hidden" r:id="b"/><sheet name="图表" r:id="c"/><sheet name="乙" r:id="d"/></sheets></workbook>"""),
        ("xl/_rels/workbook.xml.rels",$"""<Relationships xmlns="{package}"><Relationship Id="a" Target="worksheets/a.xml"/><Relationship Id="c" Type="{office}/chartsheet" Target="chartsheets/c.xml"/><Relationship Id="d" Target="worksheets/d.xml"/></Relationships>"""),
        ("xl/worksheets/a.xml",$"""<worksheet xmlns="{excel}"><sheetData><row><c><v>10</v></c></row></sheetData></worksheet>"""),
        ("xl/worksheets/d.xml",$"""<worksheet xmlns="{excel}"><sheetData><row><c><v>20</v></c></row></sheetData></worksheet>"""));
    Progress("多表.xlsx",2,"个工作表");
    string paras = string.Concat(Enumerable.Range(1,4000).Select(i=>$"<w:p><w:r><w:t>测试段落 {i}</w:t></w:r></w:p>"));
    Package("长文.docx",("word/document.xml",$"""<w:document xmlns:w="{word}"><w:body>{paras}</w:body></w:document>"""));
    using (var zip = ZipFile.OpenRead(FileName("长文.docx")))
        Progress("长文.docx",(int)zip.GetEntry("word/document.xml")!.Length,"字节");
    Progress("multi.csv",143,"行");
    Progress("separator.csv",3,"行");
    Text("mixed.csv","sep=;\r\n样本;结果\r\n\r\n甲;\"第一行\r第二行\"\n乙;结果\n\n");
    Progress("mixed.csv",7,"行");
    Progress("max.txt",2_400_000,"字节");
    Text("retry.txt",new string('a',100_000)+"中文",CodePagesEncodingProvider.Instance.GetEncoding(936)!);
    Progress("retry.txt",100_004,"字节"); // A late UTF-8 error must not roll progress back to zero.
    foreach (var bad in new[]{"bad.csv","blank.pdf","external.pptx","invalid.docx","large.txt","bomb.docx"})
        FailedProgress(bad);
    try { NotesFiles.ReadDocument(FileName("项目.md"), new CancellationToken(true)); throw new Exception("cancellation ignored"); }
    catch (OperationCanceledException) { checks++; }
    Console.WriteLine($"PASS: {checks} import checks, only generated test fixtures");
}
finally
{
    foreach (var path in Directory.EnumerateFiles(root)) File.Delete(path);
    Directory.Delete(root);
}
