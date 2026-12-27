#if VERIFICATION
using System.IO;
using System.Windows;

namespace EchoDesk;

public partial class MainWindow
{
    private static async Task VerifyAutoSave(string folder,Action<string> log)
    {
        string root=Path.Combine(Path.GetFullPath(folder),"autosave-"+Guid.NewGuid().ToString("N"));
        var windows=new List<MainWindow>();
        var storage=new ChatArchive(root);
        using var time=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct=time.Token;
        async Task<MainWindow> Open()
        {
            var window=new MainWindow{ShowActivated=false,ShowInTaskbar=false,archive=new ChatArchive(root)};
            windows.Add(window);
            await window.StartAutoSave();
            return window;
        }
        async Task WaitFor(Func<bool> condition)
        {
            while(!condition())await Task.Delay(25,ct);
        }
        try
        {
            var legacy=new SavedChat(Guid.NewGuid(),"旧版手动保存",DateTimeOffset.Now,Scene.Interview,
                AutoMode.Manual,0,null,[],[],-1,"旧草稿");
            storage.Save(legacy,ct);
            var first=await Open();
            Verify(first.autoSave && first.Input.Text=="" && first.currentChat.Id!=legacy.Id,
                "a legacy manual archive is not a startup instruction");
            first.AddTranscript(new(DateTimeOffset.Now,"试用音频",false,"",true),false);
            await first.DrainForExit();
            Verify(storage.List(ct).Length==1,"empty and audio-demo-only sessions create no chat files");
            first.Input.Text="临时草稿";
            first.Input.Text="尚未发送的草稿";
            Verify(!first.currentChat.Saved && first.saveDue>0,"debounced typing");
            await WaitFor(()=>first.currentChat.Saved && first.writes.IsCompleted);
            var original=first.currentChat;
            Verify(storage.Load(original.Id,ct) is {Draft:"尚未发送的草稿",Speech.Length:0},"timer persists the latest draft");

            var project=ProjectLibrary.Create([],"服务使用联合索引。",ct)! with {Strict=true};
            first.options=new Options(Project:project,Remote:true,Endpoint:"https://example.invalid/v1",
                Model:"synthetic",Key:"test-fixture",Scope:4);
            first.AddTranscript(new(DateTimeOffset.Now,"怎样优化？",true,"",Scope:4),false);
            first.history.Add(new Turn("旧资料的问题","手动提问","",new Options(Scope:2),false)
                {Answer="旧答",State="已完成",Config=null});
            var final=new Turn("怎样优化？","手动提问","",first.options,false)
                {Answer="联合索引。",State="已完成",Config=null};
            first.history.Add(final);
            first.ShowTurn(final);
            first.Input.Text="切换中";
            first.FlushClearedChat();
            first.Input.Text="切换前最后一笔";
            first.NewChatClick(first,new RoutedEventArgs());
            await first.writes;
            Verify(storage.Load(original.Id,ct) is {Draft:"切换前最后一笔",Turns.Length:2,Speech.Length:1}
                && first.Input.Text=="" && first.history.Count==0,"chat switch drains older writes without mixing chats");
            first.SwitchChat(original);
            first.Input.Text="继续上次的追问";
            await first.DrainForExit();
            Verify(storage.ReadResume(ct).Last==original.Id,"last-open chat marker");
            var other=await Open();
            Verify(other.currentChat.Id==original.Id && other.Input.Text=="继续上次的追问" &&
                other.options is {Remote:false,AllowProjectApi:false,Key:"",Project.Strict:true} &&
                other.current is {Config:null,Answer:"联合索引。"} && other.current.Scope==other.options.Scope &&
                other.history[0].Scope!=other.options.Scope && other.speech.Single().Scope!=other.options.Scope &&
                other.session==null && !other.currentChat.Reading.Enabled && !other.consented && !other.stealth,
                "restore only current-scope completed local context, without live permissions");
            var request=new Turn("再讲讲？","追问","",other.options,false,wasDirect:false);
            Verify(ConversationMemory.Snapshot([..other.history,request],request) is [{Question:"怎样优化？",Answer:""}],
                "restored local follow-up sees only the current project question, never the old API response");

            first.Input.Text="先保存的新内容";
            await first.DrainForExit();
            other.Input.Text="另一窗口的更改";
            await other.DrainForExit();
            Verify(other.currentChat.Conflict && storage.Load(original.Id,ct).Draft=="先保存的新内容",
                "concurrent windows cannot silently overwrite each other");
            await other.SaveCurrentChat();
            var copy=other.currentChat;
            Verify(copy.Id!=original.Id && !copy.Conflict && storage.Load(copy.Id,ct).Draft=="另一窗口的更改",
                "manual copy on revision conflict");
            var file=Path.Combine(root,copy.Id.ToString("N")+".tdchat");
            using(var hold=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                other.Input.Text="解锁后重试";
                await other.DrainForExit();
                Verify(copy.SaveError!="" && copy.Dirty,"failed writes are visible and remain dirty");
            }
            await other.SaveCurrentChat();
            Verify(copy.SaveError=="" && !copy.Dirty && storage.Load(copy.Id,ct).Draft=="解锁后重试","manual retry");

            other.Input.Text="即将清空";
            other.FlushClearedChat();
            other.ResetSession();
            await other.writes;
            Verify(storage.Load(copy.Id,ct) is {Turns.Length:0,Speech.Length:0,Draft:"",Project.Strict:true},
                "clear wins over a queued save and preserves materials");
            other.Input.Text="即将删除";
            other.FlushClearedChat();
            await other.RemoveChat(new(copy.Id,copy.Title,copy.Updated));
            await other.writes;
            Verify(storage.List(ct).All(c=>c.Id!=copy.Id),"deletion cannot be undone by pending writes");
            other.Input.Text="首次写入前删除";
            var removed=other.currentChat;
            other.FlushClearedChat();
            await other.RemoveChat(new(removed.Id,removed.Title,removed.Updated));
            await other.writes;
            Verify(storage.List(ct).All(c=>c.Id!=removed.Id),"delete handles the very first pending save");

            first.Input.Text="停用前未落盘的输入";
            await first.SetAutoSave(false);
            await first.DrainForExit();
            var temp=await Open();
            Verify(!temp.autoSave && temp.Input.Text=="" && storage.Load(original.Id,ct).Draft=="先保存的新内容",
                "turning autosave off retains the old file and disables startup restore");
            temp.Input.Text="手动保存仍可用";
            await temp.SaveCurrentChat();
            Verify(storage.Load(temp.currentChat.Id,ct).Draft==temp.Input.Text && !storage.ReadResume(ct).Enabled,
                "manual save when automatic writes are disabled");
            var manual=temp.currentChat;
            temp.Input.Text="仅在本次窗口临时修改";
            temp.NewChatClick(temp,new RoutedEventArgs());
            var converted=temp.currentChat;
            temp.Input.Text="只给这条聊天重新开启";
            await temp.SetAutoSave(true);
            await temp.writes;
            Verify(storage.Load(converted.Id,ct).Draft==temp.Input.Text &&
                storage.Load(manual.Id,ct).Draft=="手动保存仍可用","enabling commits only the active temporary chat");
            temp.SwitchChat(manual);
            Verify(temp.DrawerAutoSave.IsChecked==false,"previous temporary chat remains temporary");
            temp.SwitchChat(converted);
            await temp.writes;
            Verify(temp.DrawerAutoSave.IsChecked==true && storage.Load(manual.Id,ct).Draft=="手动保存仍可用",
                "switching cannot persist earlier private edits");
            temp.Input.Text="正常退出前的草稿";
            temp.Close();
            await WaitFor(()=>temp.closing);
            var resumed=await Open();
            Verify(resumed.Input.Text=="正常退出前的草稿","normal window close waits for the final draft");
            var rapid=new MainWindow{ShowActivated=false,ShowInTaskbar=false,archive=new ChatArchive(root)};
            windows.Add(rapid);
            var startup=rapid.StartAutoSave();
            rapid.Input.Text="启动过程中输入";
            rapid.Close();
            await startup;
            await WaitFor(()=>rapid.closing);
            Verify(storage.Load(storage.ReadResume(ct).Last,ct).Draft=="启动过程中输入",
                "late startup load does not replace edits or drop a rapid close");

            string broken=Path.Combine(root,"damaged");
            Directory.CreateDirectory(broken);
            string marker=Path.Combine(broken,"session.bin");
            File.WriteAllBytes(marker,"bad marker"u8.ToArray());
            var fallback=new MainWindow{ShowActivated=false,ShowInTaskbar=false,archive=new ChatArchive(broken)};
            windows.Add(fallback);
            await fallback.StartAutoSave();
            Verify(!fallback.autoSave && fallback.Input.Text=="","invalid marker disables automatic writes");
            fallback.Input.Text="手动重试";
            await fallback.SaveCurrentChat();
            Verify(fallback.currentChat.Saved && File.ReadAllBytes(marker).AsSpan().SequenceEqual("bad marker"u8),
                "damaged auto-save preference preserved without blocking Ctrl+S");
            log("PASS auto-save: debounce, switch, clear, delete, retry, conflicts, temporary isolation, quick exit, marker failure and local-only resume");
        }
        finally
        {
            foreach(var window in windows)
            {
                if(window.closing)continue;
                window.StopAutomaticWrites();
                await window.writes;
                window.closeAllowed=true;
                window.Close();
            }
            if(Directory.Exists(root))Directory.Delete(root,true);
        }
    }
}
#endif
