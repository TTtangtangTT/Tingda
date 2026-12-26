#if VERIFICATION
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace EchoDesk;

public partial class MainWindow
{
    private async Task OnlineResearchCheck(string folder,Action<string> log)
    {
        // Explicit opt-in for the test build only. The only network requests
        // are the ordinary public lookups for YOLO and YOLOv8. No model API.
        using var time=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var ct=time.Token;
        Verify(LocalBrain.Installed && !options.UsesApi && !currentChat.Reading.Enabled,"local model online QA setup");
        var store=currentChat.Reading;
        async Task Wait(Func<bool> done)
        {
            while(!done())await Task.Delay(35,ct);
        }
        async Task Try(string term,string document,string q,string site,string shot)
        {
            var project=ProjectLibrary.Create([new("零件检测记录.txt",[new("第 1 行",document)])],"",ct)!;
            Verify(project.Topics.Public.SequenceEqual([term]),"only public term allowed for live test");
            ApplySettings(new Options(Scene.Technical,project with {Summary=document}),skipAuto:true);
            var timer=Stopwatch.StartNew();
            store.Enable(project.Topics.Public,false,publicSearch);
            ChangeWebScope();
            await Wait(()=>!store.Busy);
            Verify(store.Items.Count==1 && store.Ready==1 && store.Items[0].Page?.Site==site,"public lookup "+term+" "+store.Status);
            log("PASS public reference "+term+" "+store.Items[0].Page!.Url+" in "+timer.ElapsedMilliseconds+"ms");
            await Wait(()=>readingWarmup==null);
            Verify(prefetched?.Page==store.Items[0].Page && isWarm,"web page warmed without any answer");
            log("PASS ready for cached question after "+timer.ElapsedMilliseconds+"ms");
            var window=new ResearchWindow(store,publicSearch,WebTopics,false,ChangeWebScope);
            var row=(Expander)((Border)window.Results.Children[0]).Child;
            row.IsExpanded=true;
            Picture((FrameworkElement)window.Content,572,786,Path.Combine(folder,"read-"+shot+".png"));
            Verify(((TextBox)row.Content).ActualHeight>20 && window.ResearchScroll.ScrollableWidth<1,"expanded web source fits");
            window.Close();
            var turn=Ask(q,"手动提问","")!;
            await Wait(()=>active==null);
            log("Local "+term+" Q "+q+"  A "+turn.Answer+"  First "+turn.First.TotalSeconds.ToString("F2")+"s");
            Verify(turn.State=="已完成" && !turn.Remote && turn.Reference.Contains(ChatResearch.Marker+term) &&
                turn.Reference.Contains(store.Items[0].Page!.Url) && turn.Reference.Contains("零件检测记录.txt") &&
                turn.Answer.Length>10 && !turn.Answer.Contains("〔数值待核对〕"),"real model with a document and a web source: "+turn.State+" "+turn.Error);
            Verify(options.Project?.Summary==document && store.Ready==1,"project overview retained");
            Picture(Root,1054,705,Path.Combine(folder,shot+".png"));
            var follow=Ask(term+" 项目的实际准确率是多少？","手动提问","")!;
            await Wait(()=>active==null);
            log("Project-only "+term+" "+follow.Answer);
            Verify(follow.State=="已完成" && !follow.Reference.Contains(ChatResearch.Marker) && !follow.Answer.Contains('%'),
                "a website cannot substantiate project results");
            if(term=="YOLOv8")
            {
                var mixed=Ask("结合项目说明，为什么选择 YOLOv8 来检测零件？","手动提问","")!;
                await Wait(()=>active==null);
                log("Mixed "+term+" "+mixed.Answer);
                Verify(mixed.State=="已完成" && mixed.Reference.Contains(ChatResearch.Marker+term) &&
                    mixed.Reference.Contains("零件检测记录.txt") && !mixed.Answer.Contains('%'),
                    "project and published facts on the same question");
            }
            store.Disable();
            ChangeWebScope();
        }
        await Try("YOLO","本项目采用 YOLO 识别传送带上的零件。我负责检查图片标注和样本划分。","YOLO 为什么能实时检测目标？","arXiv","live-yolo");
        await Try("YOLOv8","使用 YOLOv8 识别传送带上的零件。我负责清理重复样本并检查标注。","YOLOv8 的检测头有什么特点？","Ultralytics","live-v8");
        log("PASS actual local model / public retrieval / project evidence separation");
    }
}
#endif
