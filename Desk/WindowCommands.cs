using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace EchoDesk;

public partial class MainWindow
{
    private void EditNotes(object sender, RoutedEventArgs e) => Configure(true);
    private void EditSettings(object sender, RoutedEventArgs e) => Configure(false);
    private void Configure(bool editNotes,string[]? paths=null,bool preferApi=false)
    {
        if(stealth || chatBusy || closing) return;
        var before=options;
        Options cfg;
        ChatResearch? analysis=null;
        bool skip=false;
        if(editNotes)
        {
            var dialog=ProjectEditor();
            dialog.Owner=this;
            if(paths!=null) dialog.Loaded+=async (_,_)=>await dialog.AddAsync(paths);
            if(dialog.ShowDialog()!=true) return;
            cfg=options with { Project=dialog.Result, AllowProjectApi=dialog.AllowApi };
            skip=dialog.SkipAutomaticAnalysis;
            analysis=dialog.TakeResearch(cfg);
        }
        else
        {
            var dialog=ModelSettings(preferApi);
            dialog.Owner=this;
            bool apply=dialog.ShowDialog()==true;
            RefreshLocalEntry();
            if(!apply) return;
            if(dialog.Forget){ForgetAnswerService();return;}
            RememberConfiguredService(dialog);
            cfg=dialog.Result;
            skip=cfg.Remote!=options.Remote || cfg.UsesApi!=options.UsesApi ||
                cfg.Endpoint!=options.Endpoint || cfg.Model!=options.Model || cfg.Key!=options.Key;
        }
        // A background summary can finish while this dialog is open. Preserve
        // it if the user hasn't changed the underlying files and notes.
        if(ReferenceEquals(before.Project?.Topics,cfg.Project?.Topics) && cfg.Project is {} same)
        {
            if(ReferenceEquals(before.Project,cfg.Project) || before.Project==cfg.Project) cfg=cfg with {Project=options.Project};
            else if(same.Summary.Length==0 && options.Project?.Summary is {Length:>0} digest)
                cfg=cfg with {Project=same with {Summary=digest}};
        }
        if(editNotes && !before.UsesApi && cfg.UsesApi && cfg.Project==null)
        {
            var prompt="移除资料后，是否将后续问题发至 "+new Uri(cfg.Endpoint).Host+"？选择「否」将使用本机回答。";
            if(MessageBox.Show(this,prompt,"选择回答模型",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)
                cfg=cfg with {Remote=false,Key=""};
        }
        ApplySettings(cfg,skip,analysis);
    }
    private void PinClick(object sender, RoutedEventArgs e)
    {
        if(!stealth) SetPin(!Topmost);
    }
    private void SetPin(bool value)
    {
        Topmost = value;
        string action=Topmost?"取消置顶":"置顶";
        Pin.ToolTip=action;
        System.Windows.Automation.AutomationProperties.SetName(Pin,action);
        PinIcon.Text = Topmost ? "\uE77A" : "\uE718";
        SetBack(Pin, Topmost ? "Wash" : "TransparentBrush");
        SetInk(Pin, Topmost ? "Sea" : "ButtonInk");
    }
    private void WindowKeys(object sender, KeyEventArgs e)
    {
        if(e.IsRepeat && e.Key==Key.Enter && e.OriginalSource is System.Windows.Controls.Primitives.ButtonBase)
        {
            e.Handled=true;
            return;
        }
        if(e.Key==Key.Escape && (PrivateSheet.Visibility==Visibility.Visible || ChatOverlay.Visibility==Visibility.Visible))
        {
            if(!protectionLost) { HidePrivateSheet(); HideChats(); }
            e.Handled=true;
            return;
        }
        if(Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift) && e.Key==Key.H)
        {
            if(!e.IsRepeat && ChatOverlay.Visibility!=Visibility.Visible) SetPrivacy(!stealth);
            e.Handled=true;
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (protectionLost || confirmation!=null) { e.Handled=true; return; }
        if(stealth && e.Key is Key.OemComma or Key.B or Key.NumPad0 or Key.D0 or Key.N or Key.S)
        {
            Notify("请先退出隐身模式。");
            e.Handled=true;
            return;
        }
        if(ChatOverlay.Visibility==Visibility.Visible && e.Key is not (Key.N or Key.S)) return;
        switch (e.Key)
        {
            case Key.N: if(!e.IsRepeat) NewChatClick(sender,e); break;
            case Key.S: if(!e.IsRepeat) SaveChatClick(sender,e); break;
            case Key.OemComma: OpenLook(sender, e); break;
            case Key.B: EditNotes(sender,e); break;
            case Key.NumPad0:
            case Key.D0: CommitLook(look with { Opacity = 100 }); break;
            case Key.Add:
            case Key.OemPlus: ChangeSize(1); break;
            case Key.Subtract:
            case Key.OemMinus: ChangeSize(-1); break;
            case Key.R: if (!e.IsRepeat && Start.IsEnabled) StartClick(sender, e); break;
            case Key.J: if (!stopping && running && session?.Demo == false) session.FlushPhrase(); break;
            case Key.L: Input.Focus(); Input.SelectAll(); break;
            default: return;
        }
        e.Handled = true;
    }
    private void CloseApp(object? sender, EventArgs e)
    {
        CancelLive();
        closing = true;
        InvalidateLookup(true);
        if (handle is { IsDisposed:false }) handle.RemoveHook(FollowWindows);
        timer.Stop();
        checkPrivacy.Stop();
        PauseWeb();
        answerService=storedService=null;
        confirmation?.TrySetResult(false);
        CancelPreparation();
        audioVersion++;
        session?.Stop(true);
        lifetime.Cancel();
        brain.Dispose();
        lifetime.Dispose();
        options = new Options();
        chats.Clear();
        currentChat=new();
    }
}
