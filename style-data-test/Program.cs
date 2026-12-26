using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.IO;
using System.Windows;
using System.Windows.Media;
using EchoDesk;

static class Test
{
    static void Check(bool ok, string detail) { if (!ok) throw new Exception(detail); }
    static IEnumerable<GlyphRun> Runs(Drawing d)
    {
        if (d is GlyphRunDrawing r) yield return r.GlyphRun;
        if (d is DrawingGroup group) foreach (Drawing child in group.Children)
            foreach (GlyphRun run in Runs(child)) yield return run;
    }

    [STAThread]
    public static void Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var profile = Path.GetFullPath(args.Single());
#if !VERIFICATION
        Environment.SetEnvironmentVariable("ECHODESK_PREFS_DIR",profile);
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TingDa", "appearance.json");
        Check(AppearanceData.FilePath==path,"wrong production path");
        Console.WriteLine("PASS release path ignores ECHODESK_PREFS_DIR. No settings read or written.");
#else
        var defaults = new Appearance();
        Environment.SetEnvironmentVariable("ECHODESK_PREFS_DIR", null);
        Check(AppearanceData.FilePath == "" && !AppearanceData.Save(defaults) && AppearanceData.Load() == defaults, "no env");
        Environment.SetEnvironmentVariable("ECHODESK_PREFS_DIR", profile);
        var file = AppearanceData.FilePath;
        Check(file == Path.Combine(profile,"appearance.json") && AppearanceData.Load() == defaults, "isolated path");
        var timer = Stopwatch.StartNew();
        var initial = ReadingFonts.Resolve(defaults.Font);
        Console.WriteLine("Default font resolved in " + timer.ElapsedMilliseconds + "ms");
        timer.Restart();
        var fonts = Task.Run(ReadingFonts.List).GetAwaiter().GetResult();
        Console.WriteLine($"Usable {fonts.Count}, Chinese {fonts.Count(x=>x.Chinese)}, {timer.ElapsedMilliseconds}ms");
        Console.WriteLine(string.Join(" | ", fonts.Take(22).Select(f=>$"{f.Label}/{f.Id}/{f.Chinese}")));
        Check(fonts.Count > 5 && fonts[0].Id == defaults.Font, "top font");
        Check(fonts.Any(f=>f.Chinese && f.Label == "微软雅黑") && fonts.Any(f=>f.Chinese && f.Label == "宋体"),"Chinese label");
        Check(fonts.All(f=>!f.Id.Contains("Wingdings") && !f.Id.Contains("Symbol") && !f.Id.Contains("Emoji") && !f.Id.Contains("Icons")),"symbols");
        Check(fonts.Select(f=>f.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()==fonts.Count,"unique");
        foreach(var item in fonts)
        {
            Check(ReadingFonts.Resolve(item.Id).Source.StartsWith(item.Id,StringComparison.Ordinal),"font name " + item.Id);
            Check(AppearanceData.Normalize(defaults with { Font=item.Label }).Font==item.Id, "font label " + item.Label);
        }
        foreach (var unknown in new string?[] {"",null,"https://example.invalid/font#Broken",@"\\server\share\sample.ttf#Bad","Segoe UI, Wingdings","absent_0121345673","Segoe Fluent Icons","Wingdings"})
            Check(ReadingFonts.Resolve(unknown!).Source==initial.Source, "unsafe unknown");
        foreach(string requested in new[]{"Microsoft YaHei UI","Consolas","Arial","宋体","unknown-测试"})
        {
            var family = ReadingFonts.Resolve(requested);
            var formatted = new FormattedText("ABC123中文会议问题",CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),19,Brushes.Black,1.0);
            var output = new DrawingGroup();
            using(var dc=output.Open()) dc.DrawText(formatted,new Point(0,0));
            var runs = Runs(output).ToArray();
            Check(runs.Length > 0 && runs.All(r=>r.GlyphIndices.All(i=>i!=0)), "missing glyph " + requested);
            Console.WriteLine($"Mixed script {requested} -> {string.Join(" / ",runs.Select(r=>r.GlyphTypeface.FamilyNames.First().Value).Distinct())}");
        }
        Check(AppearanceData.Normalize(new("broken","pink","nonsense",-42,double.NaN,1))==defaults with{Size=14,Opacity=35},"low values");
        var normalized = AppearanceData.Normalize(new(" dark "," #c0FFee ","楷体",100,10,101,true));
        Check(normalized == new Appearance("Dark","#C0FFEE","KaiTi",34,2.1,100,true),"normalize");
        Check(AppearanceData.Save(normalized) && AppearanceData.Load()==normalized,"roundtrip");
        using (var json = JsonDocument.Parse(File.ReadAllText(file)))
        {
            var names = json.RootElement.EnumerateObject().Select(x=>x.Name).Order().ToArray();
            Check(names.SequenceEqual(new[]{"Accent","Bold","Font","Mode","Opacity","Size","Spacing"}),"unexpected field");
            Console.WriteLine(string.Join(" ",names));
        }
        File.WriteAllText(file,"{\"Mode\":\"System\",\"notes\":\"Synthetic\"}");
        Check(AppearanceData.Load()==defaults with { Mode="System" },"missing fields");
        Check(AppearanceData.Save(AppearanceData.Load()) && !File.ReadAllText(file).Contains("Synthetic"),"extra field removed");
        File.WriteAllText(file,"{\"mode\":\"dArK\",\"accent\":null,\"font\":null,\"spacing\":0.9,\"opacity\":35}");
        Check(AppearanceData.Load()==defaults with { Mode="Dark",Spacing=1.25,Opacity=35 },"partial normalization");
        foreach(var invalid in new[]{"","{","[]","null","{\"Size\":\"lots\"}",new string('x',20000)})
        {
            File.WriteAllText(file,invalid);
            Check(AppearanceData.Load()==defaults,"malformed");
        }
        Check(AppearanceData.Save(normalized),"replace corrupt");
        using(var held = File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read))
            Check(!AppearanceData.Save(defaults), "locked config should not be replaced");
        Check(AppearanceData.Load()==normalized && Directory.EnumerateFiles(profile).Count()==1,"retain prior and clean temporary files");
        Parallel.For(0,10,i=>{
            Check(AppearanceData.Save(normalized with {Opacity=50+i}),"concurrent save " + i);
            Check(AppearanceData.Load().Mode=="Dark", "partial read");
        });
        Check(Directory.EnumerateFiles(profile).Count()==1,"no temporary files left");
        Console.WriteLine("PASS all font, rendering, persistence, malformed & concurrent tests");
#endif
    }
}
