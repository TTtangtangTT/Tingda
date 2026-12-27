using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace EchoDesk;

public partial class MainWindow
{
    // The dispatcher owns every Chat and captures a stable snapshot. Encryption,
    // disk access and rebuilding restored indices always run on a worker.
    private bool autoSave=true, autoReady, readingChatSettings, restoring, finishing, closeAllowed;
    private long saveDue, saveDeadline;
    private Task writes=Task.CompletedTask;
    private CancellationTokenSource autoWrites=new();
    // Enabling the default in one conversation must not silently persist
    // content entered while another conversation was temporary.
    private bool AutoFor(Chat chat) => autoSave && !chat.Temporary;
    private bool CanAutoSave => autoReady && AutoFor(currentChat) && !currentChat.Deleting && !currentChat.Conflict;
    private bool HasChatContent => options.Project!=null || !string.IsNullOrWhiteSpace(Input?.Text) ||
        history.Any(t=>!t.Demo) || speech.Any(s=>!s.Demo);

    private string SaveState(Chat chat)
    {
        if((restoring || readingChatSettings) && chat==currentChat)return "正在恢复";
        if(chat.Conflict)return "请另存副本";
        if(chat.SaveError!="")return "保存失败";
        if(chat.Writing>0)return "正在保存";
        if(chat.Saved)return chat.Dirty?"有更改":"已保存";
        if(!AutoFor(chat))return "临时";
        return chat.Dirty && (chat!=currentChat || HasChatContent)?"待保存":"本机加密";
    }

    private void UpdateSaveControls()
    {
        bool enabled=AutoFor(currentChat);
        DrawerAutoSave.IsChecked=enabled;
        DrawerAutoSave.IsEnabled=!readingChatSettings && !chatBusy && !stealth && !finishing;
        string action=currentChat.Conflict?"另存聊天副本":"立即保存到本机";
        SaveChat.ToolTip=SaveState(currentChat)+"  ·  "+(enabled?"自动保存已开":"仅手动保存")+"\n"+action+"　Ctrl+S";
        System.Windows.Automation.AutomationProperties.SetName(SaveChat,action);
        DrawerSave.Content=action;
        ArchiveHint.Text=(enabled?"重启后继续上次聊天。":"当前聊天仅手动保存，退出时放弃未保存的更改。")+
            "资料、转写、问答和草稿使用当前 Windows 账户加密，不含录音和密钥。";
    }

    // First run starts empty, even if an older version left manual archives.
    // A late load must not replace a new conversation the user has begun.
    private async Task StartAutoSave()
    {
        if(autoReady || readingChatSettings || finishing || closing)return;
        readingChatSettings=true;
        UpdateChatBar();
        var blank=currentChat;
        var originalWrites=autoWrites;
        long revision=blank.Revision;
        var ct=lifetime.Token;
        try
        {
            var storage=Archive;
            var state=await Task.Run(()=>storage.ReadResume(ct),ct);
            if(closing)return;
            readingChatSettings=false;
            autoSave=state.Enabled;
            if(!autoSave)currentChat.Temporary=true;
            autoReady=true;
            if(blank!=currentChat || blank.Revision!=revision || HasChatContent)
            {
                ScheduleAutoSave();
                return;
            }
            if(!autoSave || state.Last==Guid.Empty)return;
            restoring=true;
            UpdateChatBar();
            var previous=await Task.Run(()=>Restore(storage.Load(state.Last,ct)),ct);
            if(closing || finishing || !autoSave || autoWrites!=originalWrites || !IsEnabled || chatBusy || session!=null || stealth ||
                currentChat!=blank || blank.Revision!=revision || HasChatContent ||
                ChatOverlay.Visibility==Visibility.Visible || chats.Any(c=>c.Id==previous.Id))return;
            SwitchChat(previous,resumed:true);
            chats.Remove(blank);
            Notify("已在本机恢复上次聊天。收听、联网分析和 API 需重新开启。");
        }
        catch(OperationCanceledException) when(closing) {}
        catch(FileNotFoundException) { /* another window removed the last chat */ }
        catch(Exception)
        {
            if(!autoReady)
            {
                autoReady=true;
                autoSave=false;
                ChatMessage("无法读取自动保存设置，已暂停自动保存。可按 Ctrl+S 手动保存。");
            }
            else ChatMessage("未能恢复上次聊天。原文件已保留，可以从「聊天」中重新打开。");
        }
        finally
        {
            readingChatSettings=restoring=false;
            UpdateChatBar();
        }
    }

    private async void ChangeAutoSave(object sender,RoutedEventArgs e)
    {
        bool enabled=((CheckBox)sender).IsChecked==true;
        await SetAutoSave(enabled);
        UpdateChatBar();
    }

    private Task SetAutoSave(bool enabled)=>ArchiveWork(async ct=>
    {
        if(!autoReady || enabled==AutoFor(currentChat))return;
        if(!enabled)StopAutomaticWrites();
        await writes;
        var storage=Archive;
        try
        {
            var state=new ChatResume(enabled,enabled && currentChat.Saved?currentChat.Id:Guid.Empty);
            await Task.Run(()=>storage.WriteResume(state,ct,explicitChange:true),ct);
        }
        catch(Exception) when(!ct.IsCancellationRequested)
        {
            autoSave=false;
            ChatMessage("未能记住开关。本次已暂停自动保存，重启后请检查设置。");
            return;
        }
        autoSave=enabled;
        currentChat.Temporary=!enabled;
        if(autoSave)
        {
            ChatMessage("当前聊天和新聊天将自动保存。其他临时聊天保持原状。");
            FlushClearedChat();
        }
        else ChatMessage("已关闭自动保存和启动恢复。已有存档保留，可按 Ctrl+S 手动保存。");
    });

    private void StopAutomaticWrites()
    {
        autoSave=false;
        foreach(var chat in chats)
            if(chat==currentChat || chat.Dirty || chat.Writing>0)chat.Temporary=true;
        saveDue=saveDeadline=0;
        autoWrites.Cancel();
        autoWrites.Dispose();
        autoWrites=new();
    }

    // Coalesce typing and incoming speech, but never defer indefinitely during
    // a long uninterrupted contribution. The main window already ticks at 10 Hz.
    private void ScheduleAutoSave()
    {
        if(!CanAutoSave || finishing)return;
        long now=Environment.TickCount64;
        if(saveDeadline==0)saveDeadline=now+8000;
        saveDue=Math.Min(now+1250,saveDeadline);
    }

    private void TickAutoSave()
    {
        if(!finishing && saveDue>0 && Environment.TickCount64>=saveDue && writes.IsCompleted)
            FlushClearedChat();
    }

    private void FlushClearedChat()
    {
        saveDue=saveDeadline=0;
        if(CanAutoSave && currentChat.Dirty && (HasChatContent || currentChat.Saved || currentChat.Writing>0))
            _=SaveSnapshot(true,autoWrites.Token);
    }

    // A single ordered queue covers automatic saves, Ctrl+S and session markers.
    // A subsequent switch, clear or delete always observes the preceding commit.
    private Task EnqueueWrite(Func<Task> work)
    {
        var before=writes;
        async Task Run()
        {
            await Task.Yield();
            await before;
            await work();
        }
        return writes=Run();
    }

    private void RememberOpenChat()
    {
        if(!autoReady || !autoSave)return;
        var chat=currentChat;
        var ct=autoWrites.Token;
        _=EnqueueWrite(()=>WriteMarker(chat,ct));
    }

    private async Task WriteMarker(Chat chat,CancellationToken ct)
    {
        if(!autoSave || chat!=currentChat || chat.Deleting || ct.IsCancellationRequested)return;
        try
        {
            var storage=Archive;
            var state=new ChatResume(true,!chat.Temporary && chat.Saved && HasChatContent?chat.Id:Guid.Empty);
            await Task.Run(()=>storage.WriteResume(state,ct),ct);
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested) {}
        catch(AutoSaveDisabled ex) { StopAutomaticWrites(); ChatMessage(ex.Message); UpdateChatBar(); }
        catch(Exception)
        {
            ChatMessage("未能记住上次聊天，重启后可从「聊天」中打开已保存的内容。");
        }
    }

    private Task SaveSnapshot(bool automatic,CancellationToken ct)
    {
        var chat=currentChat;
        long revision=chat.Revision;
        var snapshot=Snapshot();
        saveDue=saveDeadline=0;
        chat.Writing++;
        UpdateChatBar();
        return EnqueueWrite(async ()=>
        {
            try
            {
                if(chat.Deleting || ct.IsCancellationRequested || (automatic && chat.Conflict))return;
                bool copy=!automatic && chat.Conflict;
                if(copy)snapshot=snapshot with {Id=Guid.NewGuid()};
                Guid expected=copy?Guid.Empty:chat.DiskRevision;
                var storage=Archive;
                var disk=await Task.Run(()=>storage.Save(snapshot,ct,expected,automatic),ct);
                chat.Id=snapshot.Id;
                chat.DiskRevision=disk;
                chat.Saved=true;
                chat.SaveError="";
                chat.Conflict=false;
                if(chat.Revision==revision && (chat!=currentChat || active==null && pending.Count==0))chat.Dirty=false;
                stored.RemoveAll(x=>x.Id==chat.Id);
                stored.Add(new(chat.Id,snapshot.Title,snapshot.Updated){DiskRevision=disk});
                if(autoReady && autoSave)await WriteMarker(chat,ct);
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested) {}
            catch(AutoSaveDisabled ex) { StopAutomaticWrites(); ChatMessage(ex.Message); }
            catch(Exception ex)
            {
                chat.Dirty=true;
                chat.Conflict=ex is ChatConflict;
                string error=ex is ChatConflict or InvalidDataException?ex.Message:
                    "保存失败。请检查目录权限和磁盘空间，按 Ctrl+S 重试。";
                if(chat.SaveError!=error || !automatic)ChatMessage(error);
                chat.SaveError=error;
            }
            finally
            {
                chat.Writing--;
                UpdateChatBar();
                if(!closing && ChatOverlay.Visibility==Visibility.Visible && !chatBusy)RenderChats();
            }
        });
    }

    private async Task DrainForExit()
    {
        // Let already queued disk operations settle before taking a final
        // snapshot. A newer edit is still dirty when the older write returns.
        await writes;
        FlushClearedChat();
        await writes;
    }

    private async void FlushBeforeClose(object? sender,CancelEventArgs e)
    {
        if(closeAllowed || e.Cancel)return;
        if(finishing){e.Cancel=true;return;}
        if(!readingChatSettings && !autoReady && writes.IsCompleted && !chatBusy)return;
        e.Cancel=true;
        finishing=true;
        Root.IsEnabled=false;
        await Task.Yield(); // leave WPF's original Closing event before Close()
        try
        {
            while((chatBusy || readingChatSettings) && !closing)await Task.Delay(30);
            if(closing)return;
            audioVersion++;
            CancelLive();
            session?.Stop(true);
            CancelPreparation();
            DropPending();
            generation?.Cancel();
            generation=null;
            if(active!=null)
            {
                active.RefreshAnswer();
                active.State="已停止";
                active=null;
                currentChat.Dirty=true;
                currentChat.Revision++;
            }
            await DrainForExit();
            Root.IsEnabled=true;
            if(chats.Any(chat=>AutoFor(chat) && chat.SaveError!=""))
            {
                const string warning="部分聊天未能保存。退出会丢失未保存的更改，确定退出吗？";
                if(stealth)
                {
                    if(protectionLost || confirmation!=null)return;
                    ShowPrivateSheet("保存失败",warning,"仍然退出");
                    confirmation=new(TaskCreationOptions.RunContinuationsAsynchronously);
                    if(!await confirmation.Task)return;
                }
                else if(MessageBox.Show(this,warning,"保存失败",MessageBoxButton.OKCancel,
                    MessageBoxImage.Warning,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
            }
            closeAllowed=true;
            Close();
        }
        finally
        {
            finishing=false;
            if(!closing)
            {
                Root.IsEnabled=true;
                UpdateChatBar();
                if(current!=null)UpdateAnswer();
            }
        }
    }
}
