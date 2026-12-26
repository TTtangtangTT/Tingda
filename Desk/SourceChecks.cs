#if VERIFICATION
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EchoDesk;

public partial class MainWindow
{
    // Synthetic names and IDs only. Do not publish the user's app list or device names.
    private void VerifySourcePicker(string folder, Action<string> log, AppEntry[] available)
    {
        long origin = DateTime.UtcNow.AddMinutes(-8).ToFileTimeUtc();
        PlaybackApp Fake(int id,string exe,bool active=false,bool visible=false,float level=0)
            => new(id,exe,origin+id,active,active,visible,Peak:level);
        var nine=Enumerable.Range(1,9).Select(i=>Fake(i,"wemeetapp",i==7,i==1)).ToArray();
        var entries=AppCatalog.Group([..nine,Fake(12,"Zoom",false,true),Fake(13,"chrome",false,true),
            Fake(14,"notepad",false,true),Fake(15,"AcmeSuite",false,true) with { Description="用于布局测试的较长应用名称 · 窗口音频播放器" }]);
        AppEntry[] Describe(IReadOnlyList<AppGroup> catalog) => catalog.Select(g=>new AppEntry(g,g.Name,
            available.FirstOrDefault(e=>e.Group.Name==g.Name)?.Icon)).ToArray();
        var rows=Describe(entries);
        var pick=AppPicker;
        void Apply(AppEntry[] choices)
        {
            loadingSources=true;
            try { ApplyApps(choices,pick.Selected?.Group,pick.Target); }
            finally {loadingSources=false;AudioControls();}
        }
        void Menu(string name)
        {
            var menu=pick.MenuPanel;
            menu.Measure(new Size(440,double.PositiveInfinity));
            Picture(menu,(int)Math.Ceiling(menu.DesiredSize.Width),(int)Math.Ceiling(menu.DesiredSize.Height),Path.Combine(folder,name+".png"));
        }
        Appearance lookBefore=Palette.Current;
        SetSourceMode(false);
        loadingSources=true;
        try
        {
            automaticSource=false;
            Verify(!SuggestMeeting(rows) && !appMode,"explicit source stays selected");
            automaticSource=true;
            Verify(!SuggestMeeting(rows.Where(x=>!x.Active).ToArray()) && !appMode,"do not claim an idle meeting");
            Verify(SuggestMeeting(rows) && appMode && SelectedApp?.Id==7,"meeting started after app launch");
        }
        finally {loadingSources=false;AudioControls();}
        Verify(entries.Count==5 && pick.Rows.Items.Count==3 && pick.Selected?.Name=="腾讯会议"
               && pick.Opener.ToolTip?.ToString()?.Contains("wemeetapp")==false
               && SelectedApp?.Id==7 && Start.IsEnabled && SelectedId==null,"nine wemeet processes become one row; automatic source");
        Verify(pick.Entries.All(item => !item.AccessibleName.Contains("wemeetapp") && !item.AccessibleName.Contains("PID")),
            "no process jargon in rows");
        Picture(Root,1054,705,Path.Combine(folder,"app-source.png"));
        Menu("app-menu");
        pick.More.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Verify(pick.Rows.Items.Count==5,"all applications");
        Menu("app-expanded");
        pick.Filter.Text="记事";
        Verify(pick.Rows.Items.Count==1 && pick.Rows.SelectedItem is AppEntry {Name:"记事本"},"search extras");
        pick.Filter.Text="wemeet";
        Verify(pick.Rows.Items.Count==1 && pick.Rows.SelectedItem==pick.Selected,"search executable");
        pick.Filter.Text="完全不存在的应用";
        Verify(pick.Empty.Visibility==Visibility.Visible && pick.Target?.Id==7,"empty search does not change the selected source");
        Menu("app-search-empty");
        pick.Populate(rows,entries[0],true);
        PreviewLook(lookBefore with {Mode="Dark"});
        Picture(Root,842,521,Path.Combine(folder,"app-narrow-night.png"));
        Menu("app-menu-night");
        PreviewLook(lookBefore);
        consented=true;
        var moved=nine.Select(p=>p with {UsingAudio=p.Id==9,HasSession=p.Id==9}).ToArray();
        Apply(Describe(AppCatalog.Group(moved)));
        Verify(pick.Target?.Id==9 && !consented && Start.IsEnabled,"new worker preflight");
        Apply(Describe(AppCatalog.Group([..moved,Fake(10,"wemeetapp",true,false,.52f)])));
        Verify(pick.Target?.Id==10 && Start.IsEnabled && pick.Rows.Items.Count==1,"multiple active streams auto-select without second picker");
        consented=true;
        Apply(Describe(AppCatalog.Group([Fake(10,"wemeetapp",true) with {Started=origin+1111}])));
        Verify(pick.Target==null && !consented && !Start.IsEnabled,"restart cannot inherit consent");
        Apply([]);
        Verify(pick.Empty.Visibility==Visibility.Visible && !Start.IsEnabled && SelectedId==null,"no device fallback");
        Notify();
        Apply(rows);
        string first="请问数据库索引为什么？", whole="请问数据库索引为什么能提高查询速度？";
        ShowDraft(first);
        SetWaiting(true);
        Verify(MiniLive.Text.Contains(first[..^1]) && DraftText.Text==first[..^1]+"…" && history.Count==0 && DraftState.Text.Contains("等待续说"),"retained first half");
        Picture(Root,1054,705,Path.Combine(folder,"pause-preview.png"));
        SetWaiting(false);
        ShowDraft(whole);
        Verify(MiniLive.Text==whole[..^1]+"…" && DraftText.Text==MiniLive.Text && history.Count==0,"full question before commit");
        AutoPicker.SelectedIndex=2;
        AcceptText(whole);
        Verify(speech.Count==1 && speech[0].Text==whole && history.Count==0 && Feed.Children.Count==1 && DraftBox.Visibility==Visibility.Collapsed,"one full transcription");
        ResetSession();
        AutoPicker.SelectedIndex=0;
        pick.Populate(available,null,false);
        log("PASS WPF app picker, grouping, peak selection, refresh, search, no fallback, two themes, draft continuity");
    }
}
#endif
