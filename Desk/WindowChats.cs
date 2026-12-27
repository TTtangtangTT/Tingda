using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace EchoDesk;

public partial class MainWindow
{
    private sealed class Chat
    {
        internal Guid Id=Guid.NewGuid();
        internal string Name="", Draft="", Preparation="";
        internal DateTimeOffset Updated=DateTimeOffset.Now;
        internal readonly List<Utterance> Speech=[];
        internal readonly List<Turn> Turns=[];
        internal Turn? Selected;
        internal Options Settings=new();
        internal ChatResearch Reading=new();
        internal AutoMode Mode;
        internal bool Saved, Dirty, AutoAttempted, Named;
        internal long Revision;
        internal string Title => Name.Length>0 ? Name : "新聊天";
    }
    private Chat currentChat=new();
    private readonly List<Chat> chats=[];
    private readonly List<ChatStub> stored=[];
    private bool swapping, chatBusy;
    private ChatArchive? archive;
    private ChatArchive Archive => archive??=new ChatArchive(Path.Combine(
        Path.GetDirectoryName(AppearanceData.FilePath) is { Length:>0 } root ? root :
            throw new InvalidOperationException("无法取得本地用户目录。"),"chats"));

    private Options AnswerOptions(bool demo) =>
        (demo?new Options(Scene.Technical):options.ForAnswer(LocalBrain.Installed)) with { Structured=stealth };

    private void UpdateChatBar()
    {
        if(ChatCaption==null || closing) return;
        ChatCaption.Text=(currentChat.Name.Length==0 ? "未命名聊天" : currentChat.Name) +
            (currentChat.Saved ? currentChat.Dirty?"  ·  有更改":"  ·  已保存":"  ·  临时");
        ChatCaption.ToolTip=stealth?null:ChatCaption.Text;
        bool canSwitch=session==null && !chatBusy && !stealth;
        NewChat.IsEnabled=DrawerNew.IsEnabled=canSwitch;
        NewChat.ToolTip=session!=null?"停止收听后可切换聊天":"从空白聊天开始  Ctrl+N";
        SaveChat.IsEnabled=DrawerSave.IsEnabled=OpenChats.IsEnabled=RenameChat.IsEnabled=!chatBusy && !stealth;
        SaveLabel.Text=currentChat.Saved?"更新保存":"保存聊天";
        ProjectStatus.Visibility=ShowWhen(!compact && options.Project!=null);
        ProjectLabel.Text="";
        ProjectStatus.ToolTip=null;
        if(options.Project is {} library)
        {
            string phase=currentChat.Preparation.Length!=0?currentChat.Preparation :
                AnswerOptions(false).Project?.Strict==true?"仅查原文":
                library.Summary.Length!=0?"概览已就绪":"可检索";
            var reading=currentChat.Reading;
            string web=!reading.Enabled?"":reading.Busy || reading.Interrupted?reading.Status:
                reading.Ready>0?$"补充 {reading.Ready} 条":reading.Missing>0?"未查到出处":"分析完成";
            ProjectLabel.Text=phase+(web==""?"":"  ·  "+web)+"  ·  "+(options.UsesApi?"API 模型":"本机回答");
            ProjectStatus.ToolTip=(library.Topics.Words.Length==0?"":string.Join("、",library.Topics.Words)+"\n")+
                (options.UsesApi?"当前聊天已允许将选取的原文发至 "+new Uri(options.Endpoint).Host:"当前聊天在本机查找原文、生成回答。")+
                (reading.Enabled?"\n"+reading.Status+"。提问只使用已查到的资料，不再发起网页检索。":"")+
                "\n查看原文与项目概览";
        }
    }
    private void TouchChat()
    {
        if(swapping || closing) return;
        if(currentChat.Name.Length==0)
        {
            string? name=options.Project?.Files.FirstOrDefault()?.Name is {} file ?
                Path.GetFileNameWithoutExtension(file) : history.FirstOrDefault()?.Question ??
                (options.Project!=null?"我的项目":speech.FirstOrDefault()?.Text);
            if(name!=null) currentChat.Name=Questions.Limit(name.ReplaceLineEndings(" ").Trim(),30);
        }
        currentChat.Updated=DateTimeOffset.Now;
        currentChat.Revision++;
        currentChat.Dirty=true;
        UpdateChatBar();
    }
    private void RememberCurrent()
    {
        currentChat.Settings=options;
        currentChat.Selected=current;
        currentChat.Draft=Input.Text;
        currentChat.Mode=Policy;
    }

    private void SwitchChat(Chat next)
    {
        if(currentChat==next || session!=null || stealth || closing) return;
        swapping=true;
        try
        {
            CloseFloatingMenus();
            CancelPreparation();
            PauseWeb();
            RememberCurrent();
            if(active!=null)
            {
                active.RefreshAnswer();
                active.State="已停止";
            }
            audioVersion++;
            consented=false;
            ResetSession(true);
            currentChat=next;
            if(!chats.Contains(next)) chats.Add(next);
            options=next.Settings;
            ResumeWeb();
            ScenePicker.SelectedIndex=(int)options.Scene;
            AutoPicker.SelectedIndex=(int)next.Mode;
            foreach(var box in new[]{Input,QuestionText,Output})
            {
                bool undo=box.IsUndoEnabled;
                box.IsUndoEnabled=false;
                if(box==Input) box.Text=next.Draft;
                box.IsUndoEnabled=undo;
            }
            Input.CaretIndex=Input.Text.Length;
            UpdateOptions();
            AudioControls();
            foreach(var u in speech.TakeLast(350)) DrawTranscript(u,false);
            History.IsEnabled=history.Count!=0;
            HistoryLabel.Text=history.Count==0?"历史问题":$"历史问题 {history.Count}";
            Export.IsEnabled=Clear.IsEnabled=history.Count+speech.Count>0;
            if((next.Selected??history.LastOrDefault()) is {} selection) ShowTurn(selection);
            if(options.Project!=null) PrepareChat();
        }
        finally { swapping=false; }
        HideChats();
        UpdateChatBar();
        Input.Focus();
    }
    private void NewChatClick(object sender,RoutedEventArgs e)
    {
        if(stealth || chatBusy) return;
        if(session!=null) { ChatMessage("停止收听后再切换聊天。"); return; }
        // An unapproved project must not turn on remote answering in a blank chat.
        var blank=options with { Project=null, Scope=0, AllowProjectApi=false, Remote=options.UsesApi };
        if(!blank.Remote) blank=blank with {Key="",Endpoint="",Model=""};
        SwitchChat(new Chat {Settings=blank, Mode=Policy});
    }
    private SavedChat Snapshot()
    {
        active?.RefreshAnswer();
        RememberCurrent();
        var saved=history.Select(t=>new SavedTurn(t.Question,t.Source,t.Time,t.Demo,t.Remote,t.DirectOnly,t.Scope,
            t.Topic,t.Answer,t.State,t.Reference,t.Revised,t.Direct,t.MissingFigure)).ToArray();
        return new(currentChat.Id,currentChat.Title,DateTimeOffset.Now,options.Scene,Policy,options.Scope,
            options.Project,speech.ToArray(),saved,current==null?-1:history.IndexOf(current),Input.Text);
    }
    private static Chat Restore(SavedChat saved)
    {
        // No live service, permission, queued requests or continuation state survives a restart.
        var result=new Chat { Id=saved.Id,Name=saved.Title,Saved=true,Named=true,Updated=saved.Updated,Mode=saved.Mode,
            Draft=saved.Draft,Settings=new Options(saved.Scene,saved.Project,Scope:saved.Scope+1) };
        result.Speech.AddRange(saved.Speech);
        foreach(var t in saved.Turns)
        {
            var settings=new Options(t.Topic,Remote:t.Remote,Scope:t.Scope);
            var turn=new Turn(t.Question,t.Source,"",settings,t.Demo,t.DirectOnly)
            {
                Time=t.Time,Answer=t.Answer,Reference=t.Reference,State=t.State,Config=null,
                Revised=t.Revised,Direct=t.Direct,MissingFigure=t.MissingFigure
            };
            result.Turns.Add(turn);
        }
        if(saved.Selected>=0) result.Selected=result.Turns[saved.Selected];
        return result;
    }

    private void ChatMessage(string message)
    {
        if(closing) return;
        if(ChatOverlay.Visibility==Visibility.Visible) ArchiveStatus.Text=message;
        else Notify(message);
    }
    private async Task ArchiveWork(Func<CancellationToken,Task> action)
    {
        if(chatBusy || stealth || closing) return;
        chatBusy=true;
        ChatRows.IsEnabled=false;
        UpdateChatBar();
        try { await action(lifetime.Token); }
        catch(OperationCanceledException) when(closing) {}
        catch(Exception ex)
        {
            ChatMessage(ex is InvalidDataException or InvalidOperationException ? ex.Message :
                "无法读写本机聊天。请检查账户、目录权限和剩余空间。");
        }
        finally
        {
            chatBusy=false;
            if(!closing)
            {
                ChatRows.IsEnabled=true;
                UpdateChatBar();
                if(ChatOverlay.Visibility==Visibility.Visible) RenderChats();
            }
        }
    }
    private async void SaveChatClick(object sender,RoutedEventArgs e) => await SaveCurrentChat();
    private Task SaveCurrentChat() => ArchiveWork(async ct=>
    {
        TouchChat();
        if(currentChat.Name.Length==0) currentChat.Name="聊天 "+DateTime.Now.ToString("MM-dd HH:mm");
        var snapshot=Snapshot();
        long revision=currentChat.Revision;
        var storage=Archive;
        ChatMessage("正在加密保存…");
        await Task.Run(()=>storage.Save(snapshot,ct),ct);
        if(closing) return;
        currentChat.Saved=true;
        if(currentChat.Revision==revision && active==null && pending.Count==0) currentChat.Dirty=false;
        stored.RemoveAll(x=>x.Id==snapshot.Id);
        stored.Add(new(snapshot.Id,snapshot.Title,snapshot.Updated));
        ChatMessage(active!=null || pending.Count!=0?"已保存当前片段，回答完成后请再次保存。":
            currentChat.Dirty?"保存时又有新内容，请再次保存。":"已加密保存到本机。后续更改需再次保存。");
    });
    private async void ShowChats(object sender,RoutedEventArgs e)
    {
        if(stealth || chatBusy) return;
        ChatOverlay.Visibility=Visibility.Visible;
        RenameBox.Text=currentChat.Title;
        ArchiveStatus.Text="正在读取本机聊天…";
        ContentGrid.IsEnabled=HeaderFrame.IsEnabled=ChatBar.IsEnabled=Footer.IsEnabled=false;
        RenderChats();
        RenameBox.Focus();
        RenameBox.SelectAll();
        await ArchiveWork(async ct=>
        {
            var storage=Archive;
            var rows=await Task.Run(()=>storage.List(ct),ct);
            stored.Clear(); stored.AddRange(rows);
            ArchiveStatus.Text=storage.UnreadableCount>0 ? $"有 {storage.UnreadableCount} 条聊天无法读取，已保留原文件。" :
                session!=null?"收听中，停止后可切换聊天。":"";
        });
    }
    private void RenderChats()
    {
        ChatRows.Children.Clear();
        var loaded=chats.Select(c=>c.Id).ToHashSet();
        var rows=chats.Select(c=>new ChatStub(c.Id,c.Title,c.Updated)).Concat(stored.Where(x=>!loaded.Contains(x.Id)));
        foreach(var row in rows.OrderByDescending(x=>x.Id==currentChat.Id).ThenByDescending(x=>x.Updated))
        {
            var item=chats.Find(c=>c.Id==row.Id);
            bool selected=row.Id==currentChat.Id;
            bool saved=item?.Saved??true;
            string state=saved?(item?.Dirty==true?"有更改":"已保存"):"临时";
            var dock=new DockPanel{Margin=new(0,3,0,2)};
            var remove=new Button{ Style=(Style)FindResource("IconButton"),Content="\uE74D",ToolTip="删除此聊天",VerticalAlignment=VerticalAlignment.Center,
                IsEnabled=session==null };
            System.Windows.Automation.AutomationProperties.SetName(remove,"删除 "+row.Title);
            DockPanel.SetDock(remove,Dock.Right);
            remove.Click+=async (_,_)=>await DeleteChat(row,saved);
            dock.Children.Add(remove);
            var title=new TextBlock{Text=row.Title,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=14,FontWeight=FontWeights.SemiBold};
            LabelInk(title,selected?"Sea":"Ink");
            var note=new TextBlock{Text=(selected?"当前  ·  ":"")+state+"  ·  "+row.Updated.ToLocalTime().ToString("MM-dd HH:mm"),
                FontSize=12,Margin=new(0,5,0,0)};
            LabelInk(note,"Muted");
            var block=new StackPanel(); block.Children.Add(title); block.Children.Add(note);
            var button=new Button{Content=block,Style=(Style)FindResource("Flat"),HorizontalContentAlignment=HorizontalAlignment.Stretch,
                Padding=new(11,9,10,9),ToolTip=row.Title,IsEnabled=selected || session==null};
            if(selected) SetBack(button,"Wash");
            button.Click+=async (_,_)=>await OpenChat(row.Id);
            dock.Children.Add(button);
            ChatRows.Children.Add(dock);
        }
    }
    private async Task OpenChat(Guid id)
    {
        if(stealth || chatBusy || session!=null) return;
        if(id==currentChat.Id) { HideChats(); return; }
        if(chats.Find(c=>c.Id==id) is {} loaded) { SwitchChat(loaded); return; }
        await ArchiveWork(async ct=>
        {
            ArchiveStatus.Text="正在恢复聊天和资料索引…";
            var storage=Archive;
            var restored=await Task.Run(()=>Restore(storage.Load(id,ct)),ct);
            if(!closing && session==null && ChatOverlay.Visibility==Visibility.Visible)
            {
                SwitchChat(restored);
                Notify("已在本机恢复聊天。需要使用 API 时，请在「回答建议」旁切换模型并确认资料权限。");
            }
        });
    }
    private async Task DeleteChat(ChatStub row,bool saved)
    {
        if(chatBusy || session!=null || stealth) return;
        string extra=saved?"也会删除本机保存的聊天和其中的资料副本。":"";
        if(MessageBox.Show(this,$"删除「{row.Title}」？{extra}原始文件不受影响。","删除聊天",MessageBoxButton.OKCancel,
            MessageBoxImage.Warning, MessageBoxResult.Cancel)!=MessageBoxResult.OK) return;
        await ArchiveWork(async ct=>
        {
            if(saved) { var storage=Archive; await Task.Run(()=>storage.Delete(row.Id),ct); }
            if(closing) return;
            stored.RemoveAll(s=>s.Id==row.Id);
            var old=chats.Find(c=>c.Id==row.Id);
            if(old!=null)
            {
                if(old==currentChat) SwitchChat(chats.Where(c=>c!=old).OrderByDescending(c=>c.Updated).FirstOrDefault()??new Chat());
                old.Reading.Disable();
                chats.Remove(old);
            }
            ChatMessage("已删除聊天。");
        });
    }
    private void RenameKey(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Enter) { e.Handled=true; RenameChatClick(sender,e); }
    }
    private void RenameChatClick(object sender,RoutedEventArgs e)
    {
        if(chatBusy || stealth) return;
        var text=RenameBox.Text.Trim();
        if(text.Length==0){ ArchiveStatus.Text="请先填写聊天名称。"; return; }
        currentChat.Name=text;
        currentChat.Named=true;
        TouchChat(); RenderChats();
        ArchiveStatus.Text=currentChat.Saved?"已修改名称，请再次保存。":"已修改名称。";
    }
    private void DismissChats(object sender,MouseButtonEventArgs e) => HideChats();
    private void HideChatsClick(object sender,RoutedEventArgs e) => HideChats();
    private void HideChats()
    {
        if(ChatOverlay.Visibility!=Visibility.Visible) return;
        ChatOverlay.Visibility=Visibility.Collapsed;
        ChatRows.Children.Clear();
        RenameBox.Clear();
        ContentGrid.IsEnabled=HeaderFrame.IsEnabled=ChatBar.IsEnabled=Footer.IsEnabled=true;
        if(!closing) Input.Focus();
    }
}
