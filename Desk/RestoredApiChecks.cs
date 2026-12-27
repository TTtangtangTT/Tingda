#if VERIFICATION
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace EchoDesk;

public partial class MainWindow
{
    private static async Task VerifyRestoredApiAccess(string folder,Action<string> log)
    {
        var ui=new MainWindow { ShowActivated=false,ShowInTaskbar=false,
            archive=new ChatArchive(Path.Combine(folder,"test-history-access")) };
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var ct=timeout.Token;
        using var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        var endpoint="http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port+"/v1/chat/completions";
        var config=new Options(Scene.Technical,Remote:true,Endpoint:endpoint,Model:"loopback");
        const string kept="存档里的订单查询结果", excluded="旧资料回答不得发送";
        SavedTurn Before(int scope,string answer)=>new("Redis 缓存了什么？","手动提问",
            DateTimeOffset.Now.AddHours(-2),false,true,false,scope,Scene.Technical,answer,
            "已完成","",false,false,false);
        var saved=new SavedChat(Guid.NewGuid(),"缓存讨论",DateTimeOffset.Now,Scene.Technical,AutoMode.Questions,2,
            null,[],[Before(1,excluded),Before(2,kept),
                ..Enumerable.Range(1,120).Select(i=>Before(2,"与缓存无关的技术讨论，不应随提问发送。") with {
                    Question=$"第 {i} 个练习，如何设计联合索引以加快查询？"})],121,"");
        async Task<string> Receive(bool reject)
        {
            using var client=await server.AcceptTcpClientAsync(ct);
            using var stream=client.GetStream();
            using var input=new StreamReader(stream,Encoding.ASCII,false,4096,true);
            int size=0;
            while(await input.ReadLineAsync(ct) is {Length:>0} line)
                if(line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase))size=int.Parse(line[15..]);
            Verify(size is >0 and <120000,"bounded local request size");
            var raw=new char[size];
            Verify(await input.ReadBlockAsync(raw,ct)==size,"complete local API request");
            using var doc=JsonDocument.Parse(new string(raw));
            var contents=doc.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!;
            const string body="HTTP/1.1 200 OK\r\nContent-Type: text/event-stream\r\nConnection: close\r\n\r\n"+
                "data: {\"choices\":[{\"delta\":{\"content\":\"已收到本轮问题。\"}}]}\n\ndata: [DONE]\n\n";
            const string error="""{"error":{"code":"context_length_exceeded"}}""";
            string response=reject?$"HTTP/1.1 400 Bad Request\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: {error.Length}\r\n\r\n"+error:body;
            await stream.WriteAsync(Encoding.UTF8.GetBytes(response),ct);
            return contents;
        }
        async Task<string> ReadPayload(string question,bool reject=false)
        {
            var turn=ui.Ask(question,"手动提问","")!;
            if(ui.SharesRestored)
            {
                // A malformed review must fall back to approved excerpts.
                var analysis=await Receive(false);
                Verify(analysis.Contains("【较早对话】") && analysis.Contains(kept) &&
                    !analysis.Contains(excluded) && !analysis.Contains("联合索引"),"only opted-in and relevant review input");
            }
            string original=reject?await Receive(true):"";
            string contents=await Receive(false);
            while(ui.active!=null)await Task.Delay(15,ct);
            if(reject)
                Verify(original.Contains(kept) && original.Contains(turn.InitialContext) && turn.InitialContext.Length>0 &&
                    !original.Contains(excluded) && contents.Length<original.Length && contents.EndsWith(question) &&
                    contents.StartsWith(turn.UsedContext) && !server.Pending() && ui.ViewContext.Visibility==Visibility.Visible &&
                    ContextDetail(turn).Contains(turn.InitialContext.TrimEnd()) && ContextDetail(turn).Contains("重试后"),
                    "a single overflow retry shows the submitted contexts from both attempts");
            Verify(turn.State=="已完成" && !contents.Contains(excluded),"old project excluded even when sharing");
            return contents;
        }
        async Task Change(bool value)
        {
            ui.ShowChats(ui,new RoutedEventArgs());
            while(ui.chatBusy)await Task.Delay(15,ct);
            Verify(ui.RestoredAccess.Visibility==Visibility.Visible && ui.AllowRestored.IsEnabled &&
                ui.RestoredNote.Text.Contains("127.0.0.1"),"history permission is specific to the selected service");
            ui.AllowRestored.IsChecked=value;
            ui.ChangeRestoredAccess(ui.AllowRestored,new RoutedEventArgs());
            Verify(ui.SharesRestored==value && !server.Pending(),"grant alone never sends a message");
            if(value)Picture(ui.Root,842,521,Path.Combine(folder,"history-grant.png"));
            ui.HideChats();
        }
        try
        {
            ui.SwitchChat(Restore(saved));
            Verify(!ui.options.UsesApi && !ui.CanUseRestored,"no service on resume");
            ui.ApplySettings(config,skipAuto:true);
            Verify(!ui.SharesRestored && !(await ReadPayload("刚才说的 Redis 存什么？")).Contains(kept),
                "selecting API does not authorize old history");
            await Change(true);
            var disclosed=await ReadPayload("回到之前的 Redis，它缓存的内容是什么？");
            Verify(disclosed.Contains(kept) && disclosed.Contains("较早对话要点") && !disclosed.Contains("联合索引") &&
                ui.history[^1].CompressedRounds>0,"explicit opt-in condenses only the related restored context");
            await ReadPayload("回到前面的 Redis，具体缓存了什么？",true);
            await Change(false);
            Verify(!(await ReadPayload("还记得刚才 Redis 缓存的内容吗？")).Contains(kept),
                "opt-out stops future sharing");
            await Change(true);
            ui.ApplySettings(config with { Model="another-model" },skipAuto:true);
            Verify(!ui.SharesRestored && !server.Pending(),"model switch revokes access without a replay");
            ui.ResetSession();
            Verify(!ui.CanUseRestored && ui.currentChat.Reopened.Count==0,"clear discards recovered context");
            log("PASS loopback: reopened history private by default, scoped opt-in after 120 intervening turns, bounded context retry, revocation, model switch and clear");
        }
        finally { ui.Close(); }
    }
}
#endif
