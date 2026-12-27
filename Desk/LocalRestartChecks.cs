#if VERIFICATION
using System.IO;
using System.Windows;

namespace EchoDesk;

public partial class MainWindow
{
    // Run the two halves in separate processes with the same output path.
    // The test is opt-in: it needs the local model and never calls an API.
    private async Task VerifyLocalRestart(string folder,Action<string> log,bool first)
    {
        string path=Path.Combine(Path.GetFullPath(folder),"resume-chat");
        Verify(LocalBrain.Installed && (first?!Directory.Exists(path):Directory.Exists(path)),
            "use a fresh QA folder for phase one and reuse it for phase two");
        archive=new ChatArchive(path);
        var store=Archive;
        using var limit=new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var ct=limit.Token;
        async Task Until(Func<bool> done)
        {
            while(!done())await Task.Delay(30,ct);
        }
        async Task<Turn> AskLocal(string question)
        {
            int before=history.Count;
            Input.Text=question;
            AskClick(this,new RoutedEventArgs());
            await Until(()=>active==null && pending.Count==0);
            Verify(history.Count==before+1,"one turn per question");
            var reply=history[^1];
            Verify(reply.State=="已完成" && !reply.Remote && reply.Answer.Length>0,"local response "+reply.State);
            log($"Q{history.Count} ({reply.UsedRounds} prior turns): {question}\n{reply.Answer}");
            return reply;
        }
        await StartAutoSave();
        Verify(CanAutoSave && !options.UsesApi && !options.Remote && !currentChat.Reading.Enabled &&
            !stealth && !consented && session==null,"no permissions inferred from startup");
        const string last="那现在它多久失效，存什么？";
        if(first)
        {
            Verify(history.Count==0 && Input.Text=="","blank QA workspace");
            ScenePicker.SelectedIndex=(int)Scene.Technical;
            await AskLocal("我们想把订单查询结果放在 Redis 里，缓存 5 分钟。为什么要设过期时间？");
            var unrelated=await AskLocal("换个话题，数据库里的联合索引怎么加快查询？");
            var back=await AskLocal("回到刚才提到的 Redis，它存的是什么，多久过期？");
            Verify(unrelated.UsedRounds==0 && back.UsedRounds==1,"explicit topic switch and recall");
            await AskLocal("更正一下，Redis 缓存改成 20 秒。有哪些影响？");
            Input.Text=last;
        }
        else
        {
            Verify(history.Count==4 && Input.Text==last && options.Scene==Scene.Technical &&
                history.All(t=>t.State=="已完成" && t.Config==null),"restore completed turns and unsent draft");
            Notify();
            var reply=await AskLocal(Input.Text);
            await Until(()=>!currentChat.Dirty && writes.IsCompleted);
            Verify(reply.UsedRounds==3 && Status.Text.Contains("参考 3 轮"),"three related turns after restart");
            Picture(Root,1054,705,Path.Combine(folder,"resumed-answer.png"));
            log("Review final answer for the updated TTL and the cached value.");
        }
        var id=currentChat.Id;
        Close();
        await Until(()=>closing);
        var disk=await Task.Run(()=>store.Load(id,ct),ct);
        Verify(disk.Turns.Length==(first?4:5) && disk.Draft==(first?last:"") &&
            store.ReadResume(ct).Last==id,"normal close flushes latest revision");
        log(first?"PASS saved four answers and a draft before process exit":
            "PASS fresh local process reopened the draft and selected only the relevant turns");
    }
}
#endif
