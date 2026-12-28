#if VERIFICATION
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Windows;

namespace EchoDesk;

public partial class MainWindow
{
    private async Task VerifySmartApi(string folder,Action<string> log,Options api,
        Action<Options?,AutoMode> fresh,Func<string,int?,Task> prepare,
        Func<string,Func<Task>?,Task<string>> respond,Func<Func<bool>,string,Task> until,
        TcpListener server,CancellationToken ct)
    {
        const string ask="请问 GraphRAG 的工作原理是什么？";
        const string answer="可以先把文档组织成实体和关系，再结合图结构检索相关内容。";
        const string selected="[\"GraphRAG\"]";
        var normal=api with {QuestionWeb=true};
        var smart=normal with {SmartTerms=true};
        var stub=new SearchStub();
        publicSearch=stub;
        fresh(normal,AutoMode.Questions);
        var prefs=ModelSettings(false);
        Verify(prefs.SmartTermsRow.Visibility==Visibility.Visible && prefs.SmartTerms.IsEnabled &&
            prefs.SmartTerms.IsChecked==false,"smart opt-in is independent");
        prefs.SmartTerms.IsChecked=true;
        prefs.QuestionWeb.IsChecked=false;
        Verify(prefs.SmartTerms.IsChecked==false && prefs.SmartTermsRow.Visibility==Visibility.Collapsed,"closing web revokes new term option");
        prefs.QuestionWeb.IsChecked=true;
        prefs.SmartTerms.IsChecked=true;
        Verify(prefs.PrepareResult() && prefs.Result.SmartTerms && prefs.Result.QuestionWeb,"both options saved in open chat");
        Picture((FrameworkElement)prefs.Content,594,703,Path.Combine(folder,"smart-api.png"));
        prefs.Close();

        async Task Alone(string text,string context="")
        {
            var t=Ask(text,"手动提问",context)!;
            await respond(answer,null);
            await until(()=>active==null && check==null,"no additional POST");
            Verify(t.Answer==answer && t.State=="已完成","unchanged sole answer");
        }
        await Alone(ask);
        Verify(stub.Calls.IsEmpty,"web-only mode never chooses a novel name");
        fresh(smart,AutoMode.Questions);
        await Alone(ask,"前一句标明内部代号为 GraphRAG。");
        await Alone("请说明我们的内部模型 SkyLarkNet 的原理。");
        Verify(stub.Calls.IsEmpty,"no private label, context or model request");
        var project=ProjectLibrary.Create([],"纸船测试。团队使用本地环境。",default)!;
        fresh(smart with {Project=project,AllowProjectApi=true},AutoMode.Questions);
        await prepare(ask,null);
        Verify(!server.Pending() && stub.Calls.IsEmpty,"no extraction from ASR drafts");
        AcceptText(ask);
        string extraction="";
        await respond(answer,async ()=>
        {
            extraction=await respond(selected,()=>
            {
                Verify(Output.Text==answer && active!=null && stub.Calls.IsEmpty,"answer before picker, picker before website");
                return Task.CompletedTask;
            });
            await until(()=>stub.Calls.Count==1 && current?.WebReference.Length>0,"lookup while answer is still streaming");
        });
        await until(()=>active==null && check==null,"ordinary answer and extra lookup");
        Verify(extraction=="GraphRAG 的工作原理是什么","isolated exact question fragment, without the leading courtesy and end mark");
        Verify(stub.Calls.SequenceEqual(["GraphRAG"]) &&
            current?.Answer==answer && history.Count==1 && current.WebReference.Contains("example.invalid"),
            "only the actual question span given to selected API, one bare new term on the web");
        var saved=Restore(Snapshot());
        Verify(!saved.Settings.SmartTerms && !saved.Settings.QuestionWeb && saved.PublicPages.NewMatches(ask).Length==0,"no archive grants");
        await Alone("GraphRAG 有哪些缺点？");
        Verify(stub.Calls.Count==1 && current!.Reference.Contains("example.invalid"),"cache avoids a second picker and source lookup");
        ApplySettings(options with {SmartTerms=false},skipAuto:true);
        Verify(options.QuestionWeb && !options.SmartTerms && currentChat.PublicPages.NewMatches(ask).Length==0,"smart only revocation");
        await Alone(ask);
        Verify(!current!.Reference.Contains("example.invalid"),"no reuse after revocation");
        log("PASS smart chat opt-in, no raw context, streamed answer before extraction, follow-up cache and revoke");

        async Task Run(string question,string modelChoice,Action? whileChoosing=null)
        {
            fresh(smart,AutoMode.Questions);
            Ask(question,"手动提问","");
            await respond(answer,null);
            await untilAnswer();
            Verify(Output.Text==answer,"nonblocking completed answer");
            await respond(modelChoice,()=>{whileChoosing?.Invoke();return Task.CompletedTask;});
            await until(()=>active==null && check==null,"picker finished");
        }
        async Task untilAnswer()
        {
            while(active!=null)await Task.Delay(8,ct);
        }
        stub=new SearchStub();
        publicSearch=stub;
        await Run(ask,"[\"FlashInfer\"]");
        await Run(ask,"[\"RAG\"]");
        await Run(ask,"[\"https://example.invalid\"]");
        Verify(stub.Calls.IsEmpty,"hallucination, suffix and URL rejected");
        await Run("请问 GraphRAG 的原理是什么？不是 GraphRAG，是 FlashInfer。","[\"GraphRAG\",\"FlashInfer\"]");
        Verify(stub.Calls.SequenceEqual(["FlashInfer"]),"only corrected term reaches the website");
        stub=new SearchStub();
        publicSearch=stub;
        await Run("请比较 Redis、GraphRAG 和 FlashInfer 的优缺点。","[\"GraphRAG\",\"FlashInfer\"]");
        Verify(stub.Calls.Count==2 && stub.Calls.Contains("Redis") && stub.Calls.Contains("GraphRAG"),"combined two-term budget");
        publicSearch=stub=new SearchStub();
        await Run("请比较 FlashInfer、TensorRT 和 CUDA 的推理加速机制。","[\"FlashInfer\"]");
        Verify(stub.Calls.Count==2 && stub.Calls.Contains("FlashInfer"),"unseen technology not crowded out by two known terms");
        fresh(smart,AutoMode.Questions);
        stub=new SearchStub();
        publicSearch=stub;
        await Alone("Redis 的原理是什么？");
        Verify(stub.Calls.SequenceEqual(["Redis"]),"known term skips paid picker");

        fresh(smart,AutoMode.Questions);
        stub=new SearchStub();
        publicSearch=stub;
        Ask(ask,"手动提问","");
        await respond(answer,null);
        await untilAnswer();
        using(var client=await server.AcceptTcpClientAsync(ct))
        {
            using var stream=client.GetStream();
            using var input=new StreamReader(stream,Encoding.Latin1,false,4096,true);
            int length=0;
            while(await input.ReadLineAsync(ct) is {Length:>0} header)
                if(header.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase))length=int.Parse(header[15..]);
            Verify(length>0 && length<8192 && await input.ReadBlockAsync(new char[length],ct)==length,"received short extraction POST");
            const string err="{\"error\":{\"message\":\"Unsupported parameter: 'temperature'\",\"param\":\"temperature\",\"code\":\"unsupported_parameter\"}}";
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 400 Bad Request\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: "+err.Length+"\r\n\r\n"+err),ct);
        }
        await until(()=>check==null,"failed extraction ends without compatibility retry");
        Verify(stub.Calls.IsEmpty && current!.Answer==answer && current.Error=="","extraction failure isolated");
        fresh(smart,AutoMode.Questions);
        Ask(ask,"手动提问","");
        await respond(answer,null);
        await untilAnswer();
        using(var hold=await server.AcceptTcpClientAsync(ct))
        {
            ApplySettings(options with {SmartTerms=false},skipAuto:true);
            await until(()=>check==null,"revoke an in-flight extraction");
        }
        Verify(stub.Calls.IsEmpty && !currentChat.PublicPages.TryGet("GraphRAG",out _),"no late search on revoke");
        var late=new SearchStub{Delayed="GraphRAG"};
        publicSearch=late;
        fresh(smart,AutoMode.Questions);
        var previous=currentChat;
        var before=Ask(ask,"手动提问","")!;
        await respond(answer,null);
        await respond(selected,null);
        await until(()=>late.Started.Task.IsCompleted && active==null,"blocked dynamic search");
        fresh(normal,AutoMode.Questions);
        late.Release.TrySetResult();
        await Task.Delay(60,ct);
        Verify(!previous.PublicPages.TryGet("GraphRAG",out _) && before.WebReference=="" && before.Answer==answer,
            "delayed source ignored across chats");
        log("PASS new-term correction, shared budget, no parameter retry, cancellation and rejected non-source terms");
    }
}
#endif
