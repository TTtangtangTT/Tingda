using System.IO;
using System.Security;
using System.Text.Json;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;

namespace EchoDesk;

internal sealed record Appearance(string Mode = "Light", string Accent = "#2563EB",
    string Font = "Microsoft YaHei UI", int Size = 19, double Spacing = 1.65,
    int Opacity = 100, bool Bold = false);

internal static class AppearanceData
{
    private static readonly Appearance Defaults = new();
    private static readonly object FileLock = new();
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true, WriteIndented = true, MaxDepth = 4
    };

    public static string FilePath
    {
        get
        {
#if VERIFICATION
            // A verification build must never touch a real user's preferences.
            string? dir = Environment.GetEnvironmentVariable("ECHODESK_PREFS_DIR");
            return string.IsNullOrWhiteSpace(dir) ? "" : Path.Combine(dir, "appearance.json");
#else
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return string.IsNullOrWhiteSpace(root) ? "" : Path.Combine(root, "TingDa", "appearance.json");
#endif
        }
    }

    public static Appearance Normalize(Appearance value)
    {
        if (value == null) return Defaults;
        string mode = value.Mode?.Trim().ToUpperInvariant() switch
        {
            "DARK" => "Dark",
            "SYSTEM" => "System",
            _ => "Light"
        };
        string? hex = value.Accent?.Trim();
        string accent = hex is { Length: 7 } && hex[0] == '#' && hex.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0
            ? hex.ToUpperInvariant() : Defaults.Accent;
        return new Appearance(mode, accent, ReadingFonts.Canonical(value.Font),
            Math.Clamp(value.Size, 14, 34),
            double.IsFinite(value.Spacing) ? Math.Clamp(value.Spacing, 1.25, 2.1) : Defaults.Spacing,
            Math.Clamp(value.Opacity, 35, 100), value.Bold);
    }

    private static bool Recoverable(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or JsonException or
            ArgumentException or NotSupportedException or SecurityException;

    public static Appearance Load()
    {
        lock (FileLock)
        {
            try
            {
                string path = FilePath;
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return Defaults;
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                if (stream.Length is 0 or > 16384) return Defaults;
                return Normalize(JsonSerializer.Deserialize<Appearance>(stream, Json) ?? Defaults);
            }
            catch (Exception ex) when (Recoverable(ex)) { return Defaults; }
        }
    }

    public static bool Save(Appearance appearance)
    {
        lock (FileLock)
        {
            string? ownedTemp = null;
            try
            {
                string path = FilePath;
                if (string.IsNullOrEmpty(path)) return false;
                string dir = Path.GetDirectoryName(path)!;
                Directory.CreateDirectory(dir);
                string temp = Path.Combine(dir, $".appearance-{Guid.NewGuid():N}.tmp");
                // Serialize ONLY the seven appearance fields. Replace on the same
                // volume so a failed write never truncates the last good file.
                var settings = Normalize(appearance);
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    ownedTemp = temp;
                    JsonSerializer.Serialize(output, settings, Json);
                    output.Flush(flushToDisk: true);
                }
                File.Move(temp, path, overwrite: true);
                ownedTemp = null;
                return true;
            }
            catch (Exception ex) when (Recoverable(ex)) { return false; }
            finally
            {
                if (ownedTemp != null)
                {
                    try { File.Delete(ownedTemp); }
                    catch (Exception ex) when (Recoverable(ex)) { }
                }
            }
        }
    }
}

internal sealed record TypefaceItem(string Id, string Label, bool Chinese);

internal static class ReadingFonts
{
    private const string DefaultFont = "Microsoft YaHei UI";
    private static readonly string[] Preferred = [
        DefaultFont, "Microsoft YaHei", "DengXian", "MiSans", "Alibaba PuHuiTi 3.0",
        "Source Han Sans SC", "Noto Sans SC", "SimSun", "SimHei", "KaiTi", "FangSong",
        "Source Han Serif SC", "Noto Serif SC", "Microsoft JhengHei UI", "Microsoft JhengHei"
    ];
    private static readonly string[] ChineseLanguages = ["zh-cn", "zh-hans", "zh-sg", "zh", "zh-tw", "zh-hk", "zh-hant"];
    private static readonly string[] Excluded = [
        "symbol", "wingdings", "webdings", "dingbat", "icons", "iconfont", "mdl2",
        "emoji", "marlett", "math", "segoe ui historic", "-extb", "-extg"
    ];
    private sealed record Catalog(IReadOnlyList<TypefaceItem> Items, Dictionary<string, string> Names);
    private static readonly Lazy<Catalog> Installed = new(Build);

    public static IReadOnlyList<TypefaceItem> List() => Installed.Value.Items;

    private static bool SafeName(string? s) =>
        s is { Length: > 0 and <= 128 } && s[0] != '@' &&
        s.IndexOfAny([':', '/', '\\', '#', ',', '%', '?', ';']) < 0 && !s.Any(char.IsControl);

    internal static string Canonical(string? id)
    {
        id = id?.Trim();
        // The default path needs no font scan during ordinary application startup.
        if (!SafeName(id) || string.Equals(id, DefaultFont, StringComparison.OrdinalIgnoreCase)) return DefaultFont;
        return Installed.Value.Names.TryGetValue(id!, out var name) ? name : DefaultFont;
    }

    public static FontFamily Resolve(string id)
    {
        // Never feed a file path, URI, or unchecked user string to WPF. Only
        // names from the local catalog and built-in fallback names get here.
        string name = Canonical(id);
        string[] families = [name, DefaultFont, "Microsoft YaHei", "Noto Sans SC", "SimSun", "Segoe UI"];
        return new FontFamily(string.Join(", ", families.Distinct(StringComparer.OrdinalIgnoreCase)));
    }

    private static string LocalLabel(FontFamily family, string id)
    {
        // UI variants and a few popular fonts have no Chinese display name
        // in their name tables, even on zh-CN editions of Windows.
        string? label = id switch
        {
            DefaultFont => "微软雅黑 UI",
            "Microsoft YaHei" => "微软雅黑",
            "Microsoft JhengHei UI" => "微软正黑体 UI",
            "Microsoft JhengHei" => "微软正黑体",
            "Source Han Sans SC" => "思源黑体",
            "Source Han Serif SC" => "思源宋体",
            "Noto Sans SC" => "Noto Sans SC（简体中文）",
            "Noto Serif SC" => "Noto Serif SC（简体中文）",
            _ => null
        };
        if (label != null) return label;
        foreach (string language in ChineseLanguages)
            if (family.FamilyNames.TryGetValue(XmlLanguage.GetLanguage(language), out var local) &&
                SafeName(local) && local.Any(c => c is >= '\u3400' and <= '\u9fff'))
                return local;
        return id;
    }

    private static bool Readable(FontFamily family, out bool chinese)
    {
        chinese = false;
        var face = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        if (!face.TryGetGlyphTypeface(out var glyph) || glyph.Symbol) return false;
        var map = glyph.CharacterToGlyphMap;
        bool Has(char c) => map.TryGetValue(c, out var index) && index != 0;
        // Test simplified characters from actual use. A single common Han
        // character would also match many Japanese and Korean typefaces.
        chinese = "中文会议问题回答技术面试".All(Has);
        return chinese || "AbcZg019".All(Has);
    }

    private static Catalog Build()
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var items = new Dictionary<string, TypefaceItem>(StringComparer.OrdinalIgnoreCase);
        var english = XmlLanguage.GetLanguage("en-us");
        try
        {
            foreach (var family in Fonts.SystemFontFamilies)
            {
                try
                {
                    string id = family.FamilyNames.TryGetValue(english, out var en) ? en : family.Source;
                    if (!SafeName(id) || items.ContainsKey(id) ||
                        Excluded.Any(term => id.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                        !Readable(family, out bool chinese)) continue;
                    var item = new TypefaceItem(id, LocalLabel(family, id), chinese);
                    items.Add(id, item);
                    names[id] = id;
                    names.TryAdd(item.Label, id);
                    foreach (string alias in family.FamilyNames.Values)
                        if (SafeName(alias)) names.TryAdd(alias, id);
                }
                catch (Exception ex) when (FontError(ex)) { /* Skip a broken or inaccessible font. */ }
            }
        }
        catch (Exception ex) when (FontError(ex)) { /* Keep any families already enumerated. */ }

        static int Rank(TypefaceItem item)
        {
            int index = Array.IndexOf(Preferred, item.Id);
            if (index >= 0) return index;
            if (item.Chinese) return Preferred.Length;
            return item.Id is "Segoe UI" or "Arial" or "Consolas" ? Preferred.Length + 1 : Preferred.Length + 2;
        }
        var sorted = items.Values.OrderBy(Rank)
            .ThenBy(f => f.Label, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(f => f.Id, StringComparer.OrdinalIgnoreCase).ToArray();
        // Cache only immutable names and metrics. WPF objects stay on the
        // thread that created them; Resolve creates a fresh FontFamily.
        return new Catalog(Array.AsReadOnly(sorted), names);
    }

    private static bool FontError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or FormatException or
            InvalidOperationException or NotSupportedException or SecurityException or
            System.Runtime.InteropServices.COMException;
}
