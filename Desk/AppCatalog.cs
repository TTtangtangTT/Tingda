using System.IO;

namespace EchoDesk;

// Never identify a running instance by a PID alone. Windows can reuse it.
internal sealed partial record PlaybackApp(int Id, string Exe, long Started, bool UsingAudio,
    bool HasSession, bool HasWindow, string Path = "", string Description = "", float Peak = 0)
{
    public float Level => UsingAudio && float.IsFinite(Peak) ? Math.Clamp(Peak,0f,1f) : 0;
    public bool SameInstance(PlaybackApp? other) =>
        other is not null && Id == other.Id && Started == other.Started;
}

internal sealed record AppGroup(string Key, string Name, bool Meeting, bool Browser,
    IReadOnlyList<PlaybackApp> Members, IReadOnlyList<PlaybackApp> Targets)
{
    public bool UsingAudio => Targets.Count != 0 && Targets[0].UsingAudio;
    public bool Primary => Meeting || Browser || UsingAudio;
    public bool Continues(AppGroup prior) =>
        StringComparer.OrdinalIgnoreCase.Equals(Key, prior.Key) &&
        Members.Any(now => prior.Members.Any(now.SameInstance));

    public bool Matches(string query)
    {
        var term = query.Trim();
        return term.Length == 0 || Name.Contains(term, StringComparison.OrdinalIgnoreCase)
            || (Name == "腾讯会议" && "TencentMeeting".Contains(term.Replace(" ",""), StringComparison.OrdinalIgnoreCase))
            || Members.Any(p => p.Exe.Contains(term,StringComparison.OrdinalIgnoreCase)
                || p.Description.Contains(term,StringComparison.OrdinalIgnoreCase));
    }
}

internal static class AppCatalog
{
    private enum Kind { Other, Meeting, Browser }
    private readonly record struct Product(string Name, Kind Type = Kind.Other);

    private static string Stem(string exe) =>
        exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe[..^4] : exe;

    private static Product Lookup(string exe) => Stem(exe).ToLowerInvariant() switch
    {
        "wemeetapp" or "wemeet" or "tencentmeeting" => new("腾讯会议", Kind.Meeting),
        "voovmeeting" or "voovmeetingapp" => new("VooV Meeting", Kind.Meeting),
        "zoom" or "zoomworkplace" or "cpthost" => new("Zoom", Kind.Meeting),
        "teams" or "ms-teams" => new("Microsoft Teams", Kind.Meeting),
        "feishu" => new("飞书", Kind.Meeting),
        "lark" => new("Lark", Kind.Meeting),
        "dingtalk" or "dingtalkapp" => new("钉钉", Kind.Meeting),
        "webex" or "webexmta" or "ciscocollabhost" => new("Webex", Kind.Meeting),
        "wxwork" or "wecom" => new("企业微信", Kind.Meeting),
        "huawei_cloud_meeting" or "hwcloudmeeting" or "huaweicloudmeeting" => new("华为云会议", Kind.Meeting),
        "skype" => new("Skype", Kind.Meeting),
        "chrome" => new("Google Chrome", Kind.Browser),
        "msedge" => new("Microsoft Edge", Kind.Browser),
        "firefox" => new("Firefox", Kind.Browser),
        "brave" => new("Brave", Kind.Browser),
        "opera" => new("Opera", Kind.Browser),
        "360se" => new("360 安全浏览器", Kind.Browser),
        "qqbrowser" => new("QQ 浏览器", Kind.Browser),
        "weixin" or "wechat" => new("微信"),
        "qq" or "qqnt" => new("QQ"),
        "discord" => new("Discord"),
        "slack" => new("Slack"),
        "cloudmusic" => new("网易云音乐"),
        "qqmusic" => new("QQ 音乐"),
        "explorer" => new("文件资源管理器"),
        "notepad" => new("记事本"),
        "code" => new("Visual Studio Code"),
        _ => new("")
    };

    public static bool IsMeeting(string exe) => Lookup(exe).Type == Kind.Meeting;
    public static bool NeedsDescription(string exe) => Lookup(exe).Name.Length == 0;

    private static string NameFor(PlaybackApp item)
    {
        string description = item.Description.Trim();
        return description.Length is > 0 and <= 80 && !description.Any(char.IsControl)
            ? Stem(description) : Stem(item.Exe);
    }

    public static IReadOnlyList<AppGroup> Group(IEnumerable<PlaybackApp> processes)
    {
        // Keep two installs of an app separate. A path-less helper may join only
        // when no second installation could be confused with the first.
        var items = processes.Where(x => x.Id > 0 && x.Started > 0 && !string.IsNullOrWhiteSpace(x.Exe))
            .Where(x => x.HasWindow || x.HasSession || x.UsingAudio || IsMeeting(x.Exe))
            .Select(x => {
                var product = Lookup(x.Exe);
                string family = product.Name == "" ? "exe/" + Stem(x.Exe) : "app/" + product.Name;
                string directory = string.IsNullOrEmpty(x.Path) ? "" : Path.GetDirectoryName(x.Path) ?? "";
                return (Item:x, Family:family, Directory:directory, Product:product);
            });
        var result = new List<AppGroup>();
        foreach (var family in items.GroupBy(x => x.Family, StringComparer.OrdinalIgnoreCase))
        {
            var paths = family.Select(x => x.Directory).Where(d => d.Length>0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var installation in family.GroupBy(x => paths.Length == 1 ? paths[0] : x.Directory, StringComparer.OrdinalIgnoreCase))
            {
                var members = installation.Select(x => x.Item)
                    .OrderByDescending(x => x.UsingAudio).ThenByDescending(x => x.Level).ThenByDescending(x => x.HasSession)
                    .ThenByDescending(x => x.HasWindow).ThenBy(x => x.Started).ThenBy(x => x.Id)
                    .DistinctBy(x => (x.Id,x.Started)).ToArray();
                var active = members.Where(x => x.UsingAudio).ToArray();
                // Idle helper processes are useful for tracking a running client,
                // but must not displace a real session or create picker rows.
                var targets = active.Length > 0 ? active : members.Where(x => x.HasSession || x.HasWindow).Take(1).ToArray();
                var product = installation.First().Product;
                var name = product.Name.Length > 0 ? product.Name : NameFor(members[0]);
                string key = family.Key + "|" + installation.Key;
                result.Add(new(key, name, product.Type == Kind.Meeting, product.Type == Kind.Browser, members, targets));
            }
        }
        return result.OrderByDescending(g => g.Meeting && g.UsingAudio)
            .ThenByDescending(g => g.Meeting).ThenByDescending(g => g.UsingAudio)
            .ThenByDescending(g => g.Browser).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static AppGroup? Restore(IReadOnlyList<AppGroup> groups, AppGroup? prior, bool suggest)
    {
        if (prior != null) return groups.FirstOrDefault(g => g.Continues(prior));
        if (!suggest) return null;
        var meetings = groups.Where(g => g.Meeting && g.Targets.Count>0).ToArray();
        return meetings.Where(g => g.UsingAudio)
            .OrderByDescending(g => g.Targets[0].Level)
            .ThenByDescending(g => g.Name=="腾讯会议")
            .ThenByDescending(g => g.Members.Any(p=>p.HasWindow))
            .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase).FirstOrDefault()
            ?? (meetings.Length == 1 ? meetings[0] : null);
    }

    public static PlaybackApp? Resolve(AppGroup? group, PlaybackApp? choice = null)
    {
        if (group == null) return null;
        if (choice != null) return group.Targets.FirstOrDefault(p => p.SameInstance(choice));
        return group.Targets.FirstOrDefault();
    }
}
