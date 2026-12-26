using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace EchoDesk;

internal sealed partial record PlaybackApp
{
    public bool IsCurrent()
    {
        try
        {
            using var process = Process.GetProcessById(Id);
            return !process.HasExited && process.StartTime.ToFileTimeUtc() == Started;
        }
        catch { return false; }
    }

    // Local session and executable metadata only. No audio samples, window
    // titles, document names or command lines are needed to build the picker.
    public static IReadOnlyList<AppGroup> List()
    {
        var audio = new Dictionary<int, bool>();
        var peaks = new Dictionary<int, float>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device)
                {
                    try
                    {
                        var sessions = device.AudioSessionManager.Sessions;
                        for (int i=0; i<sessions.Count; i++)
                        {
                            try
                            {
                                using var control = sessions[i];
                                var state = control.State;
                                if (state == AudioSessionState.AudioSessionStateExpired) continue;
                                int pid = (int)control.GetProcessID;
                                audio[pid] = audio.GetValueOrDefault(pid) || state == AudioSessionState.AudioSessionStateActive;
                                if (state == AudioSessionState.AudioSessionStateActive)
                                {
                                    // Session meter metadata only; no sample stream is opened.
                                    float value = control.AudioMeterInformation.MasterPeakValue;
                                    if (float.IsFinite(value)) peaks[pid] = Math.Max(peaks.GetValueOrDefault(pid),value);
                                }
                            }
                            catch { /* A disappearing session must not hide the rest. */ }
                        }
                    }
                    catch { /* Hot-plug and access-denied errors affect only this endpoint. */ }
                }
            }
        }
        catch { /* Keep windowed conference clients available without session metadata. */ }

        var result = new List<PlaybackApp>();
        var descriptions = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        using var self = Process.GetCurrentProcess();
        int current = self.SessionId;
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.Id == Environment.ProcessId || p.SessionId != current || p.Id == 0) continue;
                    string exe = p.ProcessName;
                    bool hasSession = audio.TryGetValue(p.Id,out bool active);
                    bool window = p.MainWindowHandle != 0;
                    if (!hasSession && !window && !AppCatalog.IsMeeting(exe)) continue;
                    string file = LocalFile(p);
                    string? detail = "";
                    if (file.Length > 0 && AppCatalog.NeedsDescription(exe) && !descriptions.TryGetValue(file,out detail))
                    {
                        try { detail = FileVersionInfo.GetVersionInfo(file).FileDescription; }
                        catch { detail = ""; }
                        descriptions[file] = detail ?? "";
                    }
                    result.Add(new(p.Id, exe, p.StartTime.ToFileTimeUtc(), active, hasSession, window, file, detail ?? "",peaks.GetValueOrDefault(p.Id)));
                }
                catch { /* The process may already have exited or be protected. */ }
            }
        }
        return AppCatalog.Group(result);
    }

    private static string LocalFile(Process p)
    {
        try
        {
            string? file = p.MainModule?.FileName;
            if (!string.IsNullOrEmpty(file) && file.Length > 3 && file[1] == ':' &&
                new DriveInfo(file[..3]).DriveType == DriveType.Fixed) return file;
        }
        catch { /* Protected processes can still have an accessible audio session. */ }
        return "";
    }
}

// Create a single, frozen presentation object per application, on the worker
// that takes the snapshot. Icon handles never have to cross the UI boundary.
internal sealed class AppEntry(AppGroup group, string name, ImageSource? icon)
{
    public AppGroup Group { get; } = group;
    public string Name { get; } = name;
    public ImageSource? Icon { get; } = icon;
    public string Glyph => Group.Meeting ? "\uE714" : Group.Browser ? "\uE774" : "\uECAA";
    public bool Active => Group.UsingAudio;
    public string State => Active ? "音频活跃" : Group.Members.Any(p => p.HasWindow) ? "已打开" : "待播放";
    public string AccessibleName => Name + "，" + State;
    public string Hint => Name + (Group.Browser ? "\n同一浏览器的其他标签页也可能被收听。"
        : Active ? "\n检测到音频活动，开始前会再次确认来源。" : "\n开始收听前会重新检查音频活动。");
    public override string ToString() => Name;

    public static AppEntry[] Read() => Describe(PlaybackApp.List());

    internal static AppEntry[] Describe(IReadOnlyList<AppGroup> groups)
    {
        var duplicates = groups.GroupBy(x => x.Name,StringComparer.CurrentCultureIgnoreCase)
            .Where(g => g.Count()>1).Select(g => g.Key).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var ordinal = new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        foreach (var family in groups.Where(g => duplicates.Contains(g.Name)).GroupBy(g => g.Name,StringComparer.CurrentCultureIgnoreCase))
        {
            int n = 0;
            foreach (var g in family.OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase)) ordinal[g.Key] = ++n;
        }
        return groups.Select(g => {
            var display = ordinal.TryGetValue(g.Key,out var n) ? $"{g.Name} · {n}" : g.Name;
            var path = g.Members.OrderByDescending(p => p.HasWindow).Select(p => p.Path).FirstOrDefault(f => f.Length > 0);
            return new AppEntry(g,display,ReadIcon(path));
        }).ToArray();
    }

    internal static ImageSource? ReadIcon(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        nint handle = 0;
        try
        {
            if (ExtractIconExW(path,0,out handle,0,1) != 1 || handle == 0) return null;
            var source = Imaging.CreateBitmapSourceFromHIcon(handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        catch { return null; }
        finally { if (handle != 0) DestroyIcon(handle); }
    }

    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern uint ExtractIconExW(string path,int index,out nint large,nint small,uint count);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);
}
