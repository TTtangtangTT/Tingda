using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace EchoDesk;

internal static class Palette
{
    public static readonly (string Name, string Hex)[] Swatches =
    [
        ("湖蓝","#2563EB"), ("青瓷","#087F73"), ("松绿","#258347"), ("靛紫","#7251DD"),
        ("莓红","#C43272"), ("珊瑚","#D74A3A"), ("琥珀","#C17C11"), ("石墨","#526279")
    ];
    public static Appearance Current { get; private set; } = new();
    public static bool IsDark { get; private set; }
    private static bool initialized;
    private static Color caption, ink;
    private static Color Hex(string s)
    {
        int n = int.Parse(s.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return Color.FromRgb((byte)(n >> 16), (byte)(n >> 8), (byte)n);
    }
    internal static Color Mix(Color a, Color b, double t)
    {
        byte Lerp(byte x, byte y) => (byte)Math.Round(x + (y - x) * t);
        return Color.FromRgb(Lerp(a.R,b.R), Lerp(a.G,b.G), Lerp(a.B,b.B));
    }
    internal static double Contrast(Color a, Color b)
    {
        static double Light(Color c)
        {
            static double Part(byte k)
            {
                double x = k/255.0;
                return x <= .04045 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4);
            }
            return .2126 * Part(c.R) + .7152 * Part(c.G) + .0722 * Part(c.B);
        }
        double x = Light(a), y = Light(b);
        return (Math.Max(x,y)+.05) / (Math.Min(x,y)+.05);
    }
    private static Color Readable(Color requested, Color backdrop, Color toward, double ratio)
    {
        for (int n = 0; n <= 100; n++)
        {
            var current = Mix(requested, toward, n * .01);
            if (Contrast(current, backdrop) >= ratio) return current;
        }
        return toward;
    }
    private static bool WindowsDark()
    {
        try { return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme", 1) is int n && n == 0; }
        catch { return false; }
    }
    public static void SetCaption(Window w)
    {
        if (new System.Windows.Interop.WindowInteropHelper(w).Handle != IntPtr.Zero) WindowEffects.ApplyCaption(w, IsDark, caption, ink);
    }
    public static void Apply(Appearance appearance)
    {
        var app = Application.Current;
        var resources = app.Resources;
        bool dark = appearance.Mode == "Dark" || (appearance.Mode == "System" && WindowsDark());
        bool colors = !initialized || dark != IsDark || !string.Equals(appearance.Accent, Current.Accent, StringComparison.OrdinalIgnoreCase);
        bool type = !initialized || appearance.Font != Current.Font;
        bool sizes = !initialized || appearance.Size != Current.Size || appearance.Spacing != Current.Spacing || appearance.Bold != Current.Bold;
        Current = appearance;
        IsDark = dark;
        initialized = true;
        if (type) resources["ReadingFont"] = ReadingFonts.Resolve(appearance.Font);
        if (sizes)
        {
            double answer = appearance.Size;
            double transcript = Math.Clamp(Math.Round(answer * .79), 14, 23);
            double question = Math.Clamp(Math.Round(answer * .9), 16, 25);
            resources["AnswerSize"] = answer;
            resources["ReadingWeight"] = appearance.Bold ? FontWeights.Bold : FontWeights.Normal;
            resources["AnswerLeading"] = Math.Round(answer * appearance.Spacing);
            resources["TranscriptSize"] = transcript;
            resources["TranscriptLeading"] = Math.Round(transcript * Math.Max(1.4, appearance.Spacing));
            resources["QuestionSize"] = question;
            resources["QuestionLeading"] = Math.Round(question * Math.Clamp(appearance.Spacing,1.35,1.60));
        }
        if (!colors) return;

        Color raw = Hex(appearance.Accent);
        Color tone(string day, string night) => Hex(dark ? night : day);
        void Solid(string key, Color c)
        {
            var brush = new SolidColorBrush(c);
            brush.Freeze();
            resources[key] = brush;
        }
        void Gradient(string key, Color a, Color b, double angle)
        {
            var brush = new LinearGradientBrush(a, b, angle);
            brush.Freeze();
            resources[key] = brush;
        }
        var surface = tone("#FFFFFF","#1A202D");
        var page = tone("#F5F7FC","#10141E");
        var soft = tone("#F7F9FD","#202a39");
        var edge = tone("#DFE5F0","#323F52");
        caption = surface;
        ink = tone("#18243D","#F1F5FF");
        var wash = Mix(surface,raw, dark ? .19 : .082);
        var foreground = dark ? Colors.White : Hex("#08132B");
        var link = raw;
        foreach (var bg in new[] { wash, surface, soft, Mix(surface,raw,dark?.24:.105), tone("#FFFFFF","#2A3549") })
            link = Readable(link, bg, foreground, 4.7);
        var primary = Readable(raw, Colors.White, Hex("#071328"), 4.65);
        var deep = Mix(primary, Hex("#040A38"), .135);
        var subtle = Mix(surface, raw, dark ? .09 : .035);
        Solid("Ink",ink);
        Solid("Muted",tone("#55637B","#B8C4D8"));
        Solid("Faint",tone("#68758B","#9AAAC4"));
        Solid("Edge",edge);
        Solid("Surface",surface);
        Solid("Soft",soft);
        Solid("FieldEdge",tone("#D2DCEA","#445268"));
        Solid("SwitchBase",tone("#EDF1F8","#101622"));
        Solid("SelectedTab",tone("#FFFFFF","#2A3549"));
        Solid("Sea",link);
        Solid("AccentStroke",Readable(raw, surface,foreground,3.4));
        Solid("AccentColor",raw);
        Solid("Wash",wash);
        Solid("Tint",subtle);
        Solid("QuestionInk", Mix(ink,link,.28));
        Solid("Danger",tone("#B42337","#FDA4AD"));
        Solid("StopFill",tone("#BE3046","#B73148"));
        Solid("AlertBackground",tone("#FFF0D7","#433221"));
        Solid("AlertInk",tone("#89420B","#FFD08C"));
        Solid("Idle",tone("#DDE4F1","#39475E"));
        Solid("Hover",Mix(surface,raw,dark?.24:.105));
        Solid("ButtonInk",tone("#34435E","#D8E4FA"));
        Solid("TransparentBrush",Colors.Transparent);
        Solid("Tick", Contrast(raw,Colors.White) >= 3.4 ? Colors.White : Hex("#122440"));
        Solid("Select",Mix(surface,raw,.65));
        Solid("SliderTrack",tone("#DFE6F1","#435069"));
        Solid("Over",Color.FromArgb(dark ? (byte)27 : (byte)15,link.R,link.G,link.B));
        Solid("Down",Color.FromArgb(dark ? (byte)50 : (byte)32,link.R,link.G,link.B));
        Gradient("Page", Mix(page,raw,dark?.055:.048),page,64);
        Solid("Emblem",raw == Hex("#2563EB") ? Hex("#3388FF") : Readable(raw,Colors.White,Hex("#071328"),3.05));
        Gradient("CTA",primary,deep,28);
        Gradient("QuestionFill",wash, Mix(surface,raw,dark?.08:.036),0);
        Gradient("Signal",Mix(surface,link,.50),link,82);
        foreach(Window w in app.Windows) SetCaption(w);
    }
}
