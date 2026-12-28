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
        internal readonly QuestionWebCache PublicPages=new();
        internal AutoMode Mode;
        internal bool Saved, Dirty, AutoAttempted, Named;
        internal long Revision;
        internal Guid DiskRevision;
        internal int Writing;
        internal bool Deleting, Conflict, Temporary;
        // Only turns present on disk at open time, never a permission on disk.
        internal readonly HashSet<Turn> Reopened=[];
        internal int? HistoryApiScope;
        internal ReviewMemo? LastReview;
        internal string SaveError="";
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
        UpdateSaveControls();
        RefreshRestoredAccess();
        ChatCaption.Text=currentChat.Name!=""?currentChat.Name:
            string.IsNullOrWhiteSpace(Input?.Text)?"聊天":"草稿";
        SaveStatus.Text=SaveState(currentChat);
        LabelInk(SaveStatus,currentChat.SaveError==""?"Muted":"AlertInk");
        bool attention=currentChat.SaveError!="" || currentChat.Conflict || !AutoFor(currentChat);
        SaveStatus.Visibility=ShowWhen(attention);
        SaveIcon.Text=currentChat.Saved && !currentChat.Dirty && !attention?"\uE73E":"\uE74E";
        OpenChats.ToolTip=stealth?null:ChatCaption.Text+"\n聊天列表和自动保存设置";
        bool canSwitch=session==null && !chatBusy && !readingChatSettings && !stealth;
        NewChat.IsEnabled=DrawerNew.IsEnabled=canSwitch;
        NewChat.ToolTip=session!=null?"停止收听后可切换聊天":"新聊天  Ctrl+N";
        SaveChat.IsEnabled=DrawerSave.IsEnabled=OpenChats.IsEnabled=RenameChat.IsEnabled=!chatBusy && !readingChatSettings && !stealth;
        NotesText.Text="资料";
        NotesButton.ToolTip="项目资料　Ctrl+B\n导入文件、添加说明或查看资料分析";
        if(options.Project is {} library)
        {
            string phase=currentChat.Preparation.Length!=0?currentChat.Preparation :
                AnswerOptions(false).Project?.Strict==true?"仅查原文":
                library.Summary.Length!=0?"概览已就绪":"可检索";
            var reading=currentChat.Reading;
            string web=!reading.Enabled?"":reading.Busy || reading.Interrupted?reading.Status:
                reading.Ready>0?$"补充 {reading.Ready} 条":reading.Missing>0?"未查到出处":"分析完成";
            NotesText.Text=reading.Busy || preparation!=null?"分析中…":library.Files.Length>0?$"资料 {library.Files.Length}":"资料";
            NotesButton.ToolTip="项目资料　Ctrl+B\n"+phase+(web==""?"":"  ·  "+web)+"\n"+(library.Topics.Words.Length==0?"":string.Join("、",library.Topics.Words)+"\n")+
                (options.UsesApi?"当前聊天已允许将选取的原文发至 "+new Uri(options.Endpoint).Host:"当前聊天在本机查找原文、生成回答。")+
                (reading.Enabled?"\n"+reading.Status+"。":"")+
                (options.SmartTerms?"\n问答联网已开启，当前模型可提取新术语。":options.QuestionWeb?"\n问答联网已开启，可另查公开术语。":"")+
                "\n查看原文与项目概览";
        }
    }
    private static string SuggestedTitle(ProjectLibrary? project,Chat chat)
    {
        string? name=project?.Files.FirstOrDefault()?.Name is {} file ?
            Path.GetFileNameWithoutExtension(file) : chat.Turns.FirstOrDefault(t=>!t.Demo)?.Question ??
            (project!=null?"我的项目":chat.Speech.FirstOrDefault(s=>!s.Demo)?.Text);
        return name==null?"":Questions.Limit(name.ReplaceLineEndings(" ").Trim(),30);
    }
    private void TouchChat()
    {
        if(swapping || closing) return;
        if(currentChat.Name.Length==0) currentChat.Name=SuggestedTitle(options.Project,currentChat);
        currentChat.Updated=DateTimeOffset.Now;
        currentChat.Revision++;
        currentChat.Dirty=true;
        if(autoReady && !autoSave)currentChat.Temporary=true;
        ScheduleAutoSave();
        UpdateChatBar();
    }
    private void RememberCurrent()
    {
        currentChat.Settings=options;
        currentChat.Selected=current;
        currentChat.Draft=Input.Text;
        currentChat.Mode=Policy;
    }

    private void SwitchChat(Chat next,bool resumed=false)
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
            DropPending();
            FlushClearedChat();
            audioVersion++;
            consented=false;
            ResetSession(true);
            currentChat=next;
            if(autoReady && !autoSave)next.Temporary=true;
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
            UpdateHistoryCount();
            Export.IsEnabled=Clear.IsEnabled=history.Count+speech.Count>0;
            if((next.Selected??history.LastOrDefault()) is {} selection) ShowTurn(selection);
            if(options.Project!=null) PrepareChat();
        }
        finally { swapping=false; }
        if(!resumed)RememberOpenChat();
        if(currentChat.Dirty)ScheduleAutoSave();
        HideChats();
        UpdateChatBar();
        Input.Focus();
    }
    private void NewChatClick(object sender,RoutedEventArgs e)
    {
        if(stealth || chatBusy || readingChatSettings) return;
        if(session!=null) { ChatMessage("停止收听后再切换聊天。"); return; }
        // An unapproved project must not turn on remote answering in a blank chat.
        var blank=options with { Project=null, Scope=0, AllowProjectApi=false, Remote=options.UsesApi, QuestionWeb=false, SmartTerms=false };
        if(!blank.Remote) blank=blank with {Key="",Endpoint="",Model=""};
        SwitchChat(new Chat {Settings=blank, Mode=Policy});
    }
    private SavedChat Snapshot()
    {
        active?.RefreshAnswer();
        RememberCurrent();
        var turns=history.Where(t=>!t.Demo).ToArray();
        var saved=turns.Select(t=>new SavedTurn(t.Question,t.Source,t.Time,t.Demo,t.Remote,t.DirectOnly,t.Scope,
            t.Topic,t.Answer,t.State,t.Reference,t.Revised,t.Direct,t.MissingFigure,t.Context.Length>0?t.Context:null)).ToArray();
        // Each spoken line is stored in full. Avoid repeating a growing
        // transcript in every line's convenience preview. The turned-in
        // question retains its complete background separately.
        var transcript=speech.Where(s=>!s.Demo).Select(s=>
            s.Context.Length<=512?s:s with {Context=Questions.Limit(s.Context,511,true)}).ToArray();
        string title=currentChat.Name.Length==0 && !string.IsNullOrWhiteSpace(Input.Text)?"未发送的草稿":currentChat.Title;
        return new(currentChat.Id,title,DateTimeOffset.Now,options.Scene,Policy,options.Scope,
            options.Project,transcript,saved,current==null?-1:Array.IndexOf(turns,current),Input.Text,
            ModelAnalysis:options.ModelAnalysis);
    }
    private static Chat Restore(SavedChat saved)
    {
        // No live service, permission, queued requests or continuation state survives a restart.
        var result=new Chat { Id=saved.Id,Name=saved.Title,Saved=true,Named=true,Updated=saved.Updated,Mode=saved.Mode,
            DiskRevision=saved.DiskRevision,Draft=saved.Draft,Settings=new Options(saved.Scene,saved.Project,Scope:saved.Scope+1,ModelAnalysis:saved.ModelAnalysis) };
        result.Speech.AddRange(saved.Speech);
        foreach(var t in saved.Turns)
        {
            // Only completed turns within the last material/permission boundary
            // may seed local follow-ups. Transcripts keep their historical scope.
            int scope=t.Scope==saved.Scope && t.State=="已完成" && !t.Demo?result.Settings.Scope:t.Scope;
            var settings=new Options(t.Topic,Remote:t.Remote,Scope:scope);
            var turn=new Turn(t.Question,t.Source,t.SpokenContext??"",settings,t.Demo,t.DirectOnly)
            {
                Time=t.Time,Answer=t.Answer,Reference=t.Reference,State=t.State,Config=null,
                Revised=t.Revised,Direct=t.Direct,MissingFigure=t.MissingFigure
            };
            result.Turns.Add(turn);
            if(t.Scope==saved.Scope && t.State=="已完成" && !t.Demo)
                result.Reopened.Add(turn);
        }
        if(saved.Selected>=0) result.Selected=result.Turns[saved.Selected];
        var suggested=SuggestedTitle(saved.Project,result);
        if(saved.Title==suggested || (suggested=="" && saved.Title is "新聊天" or "未发送的草稿"))
        {
            result.Named=false;
            result.Name=suggested;
        }
        return result;
    }

    private void ChatMessage(string message)
    {
        if(closing) return;
        if(ChatOverlay.Visibility==Visibility.Visible) ArchiveStatus.Text=message;
        else Notify(message);
    }

    private bool CanUseRestored => options.UsesApi && currentChat.Reopened.Count>0;
    private bool SharesRestored => CanUseRestored && currentChat.HistoryApiScope==options.Scope;
    private void RefreshRestoredAccess()
    {
        RestoredAccess.Visibility=ShowWhen(CanUseRestored);
        AllowRestored.IsChecked=SharesRestored;
        AllowRestored.IsEnabled=!chatBusy && !stealth;
        RestoredNote.Text=CanUseRestored?
            $"启用后，后续提问可向 {new Uri(options.Endpoint).Authority} 发送相关发言、问答节选和要点，用于分析和回答。仅本次有效。":"";
    }
    private void ChangeRestoredAccess(object sender,RoutedEventArgs e)
    {
        CancelLive();
        if(CanUseRestored && !chatBusy && !stealth && ChatOverlay.Visibility==Visibility.Visible)
        {
            bool enabled=AllowRestored.IsChecked==true;
            if(active!=null || pending.Count>0 || session!=null)
                ChatMessage("请在停止收听、回答完成后再更改。");
            else
            {
                // A reply generated while sharing may quote the restored chat.
                // Begin a fresh context when the user withdraws this consent.
                if(!enabled && SharesRestored)
                {
                    InvalidateLookup(true);
                    options=options with {Scope=options.Scope+1};
                    currentChat.LastReview=null;
                    lastSpoken=null;
                    TouchChat();
                }
                currentChat.HistoryApiScope=enabled?options.Scope:null;
                ChatMessage(enabled?"已允许参考恢复的问答，勾选时不会发送内容。":"已停止分享。后续问答从新上下文开始。");
            }
        }
        RefreshRestoredAccess();
    }
    private async Task ArchiveWork(Func<CancellationToken,Task> action)
    {
        if(chatBusy || stealth || closing || readingChatSettings) return;
        chatBusy=true;
        ChatRows.IsEnabled=false;
        UpdateChatBar();
        try { await action(lifetime.Token); }
        catch(OperationCanceledException) when(closing) {}
        catch(Exception ex)
        {
            ChatMessage(ex is InvalidDataException or InvalidOperationException or ChatConflict ? ex.Message :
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
        ChatMessage("正在加密保存…");
        await SaveSnapshot(false,ct);
        if(!closing && currentChat.SaveError.Length==0)
            ChatMessage(!currentChat.Dirty?"已加密保存到本机。":AutoFor(currentChat)?"已保存当前内容，后续更改会自动保存。":"已保存当前内容，后续更改需手动保存。");
    });
    private async void ShowChats(object sender,RoutedEventArgs e)
    {
        if(stealth || chatBusy || readingChatSettings) return;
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
            string state=item==null?"已保存":SaveState(item);
            var dock=new DockPanel{Margin=new(0,3,0,2)};
            var remove=new Button{ Style=(Style)FindResource("IconButton"),Content="\uE74D",ToolTip="删除此聊天",VerticalAlignment=VerticalAlignment.Center,
                IsEnabled=session==null };
            System.Windows.Automation.AutomationProperties.SetName(remove,"删除 "+row.Title);
            DockPanel.SetDock(remove,Dock.Right);
            remove.Click+=async (_,_)=>await DeleteChat(row);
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
                Notify("已在本机恢复。可在「回答」旁切换 API 并授权资料。");
            }
        });
    }
    private async Task DeleteChat(ChatStub row)
    {
        if(chatBusy || session!=null || stealth) return;
        if(MessageBox.Show(this,$"删除「{row.Title}」？本机保存的聊天和其中的资料副本也会删除，原始文件不受影响。","删除聊天",MessageBoxButton.OKCancel,
            MessageBoxImage.Warning, MessageBoxResult.Cancel)!=MessageBoxResult.OK) return;
        await RemoveChat(row);
    }
    private Task RemoveChat(ChatStub row)=>ArchiveWork(async ct=>
    {
        var old=chats.Find(c=>c.Id==row.Id);
        if(old!=null)old.Deleting=true;
        try
        {
            // Even an unsaved row may have a pending first save. Drain it
            // before deleting and block all later snapshots for this chat.
            await writes;
            var storage=Archive;
            Guid expected=old?.DiskRevision??row.DiskRevision;
            if(expected!=Guid.Empty)await Task.Run(()=>storage.Delete(row.Id,expected),ct);
            if(closing)return;
            stored.RemoveAll(s=>s.Id==row.Id);
            if(old!=null)
            {
                if(old==currentChat) SwitchChat(chats.Where(c=>c!=old).OrderByDescending(c=>c.Updated).FirstOrDefault()??new Chat());
                old.Reading.Disable();
                chats.Remove(old);
            }
            ChatMessage("已删除聊天。");
        }
        finally
        {
            if(old!=null)
            {
                old.Deleting=false;
                if(old==currentChat && old.Dirty)ScheduleAutoSave();
            }
        }
    });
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
        ArchiveStatus.Text=AutoFor(currentChat)?"已修改名称。":"已修改名称。按 Ctrl+S 保存。";
    }
    private void DismissChats(object sender,MouseButtonEventArgs e) => HideChats();
    private void HideChatsClick(object sender,RoutedEventArgs e) => HideChats();
    private void HideChats()
    {
        if(ChatOverlay.Visibility!=Visibility.Visible || currentChat.Deleting) return;
        ChatOverlay.Visibility=Visibility.Collapsed;
        ChatRows.Children.Clear();
        RenameBox.Clear();
        ContentGrid.IsEnabled=HeaderFrame.IsEnabled=ChatBar.IsEnabled=Footer.IsEnabled=true;
        if(!closing) Input.Focus();
    }
}
