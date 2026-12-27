#if VERIFICATION
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace EchoDesk;

public partial class MainWindow
{
    private sealed class RecordingSearch:IPublicSearch
    {
        internal readonly System.Collections.Concurrent.ConcurrentQueue<string> Requests=new();
        public Task<WebPage?> FindAsync(string term,CancellationToken ct)
        {
            Requests.Enqueue(term);
            return PublicSearch.Default.FindAsync(term,ct);
        }
    }

    private async Task OnlineResearchCheck(string folder,Action<string> log)
    {
        // Opt-in QA uses only these synthetic project records, not an API key,
        // a real user's documents, microphone, or system audio.
        using var time=new CancellationTokenSource(TimeSpan.FromMinutes(4));
        var ct=time.Token;
        Verify(LocalBrain.Installed && !options.UsesApi && !currentChat.Reading.Enabled,"local model online QA setup");
        var provider=new RecordingSearch();
        publicSearch=provider;
        async Task Wait(Func<bool> done)
        {
            while(!done())await Task.Delay(35,ct);
        }
        async Task Try(string name,string document,string question,string expected,string shot,bool precheck)
        {
            if(!precheck)
            {
                NewChatClick(this,new RoutedEventArgs());
                Verify(!currentChat.Reading.Enabled && options.Project==null && history.Count==0,
                    "the next project starts without any prior project's analysis");
            }
            var location=Path.Combine(folder,name+".txt");
            File.WriteAllText(location,document,Encoding.UTF8);
            int start=provider.Requests.Count;
            var editor=new ProjectWindow(new(),brain,()=>true);
            editor.AttachResearch(new(),provider);
            if(precheck)editor.AutoLookup.IsChecked=true;
            var timer=Stopwatch.StartNew();
            await editor.AddAsync([location]);
            var project=editor.Preview!;
            Verify(project.Summary.Length>0 && !project.Summary.Contains("联网补充"),"ordinary summary is separate from web notes");
            if(!precheck)
            {
                Verify(provider.Requests.Count==start,"no network before explicit file analysis");
                editor.AutoLookup.IsChecked=true;
            }
            var store=editor.ResearchPreview!;
            var inspect=await Task.Run(()=>ResearchPlanner.Inspect(project,ct),ct);
            log("Candidates from "+name+" = "+string.Join(", ",inspect.Topics.Select(t=>t.Term)));
            Picture(editor.ProjectRoot,856,659,Path.Combine(folder,shot+"-busy.png"));
            await Wait(()=>!store.Busy);
            log("Review "+name+" after "+timer.ElapsedMilliseconds+"ms  model="+store.UsedModel+"  "+
                string.Join(", ",store.Items.Select(x=>x.Term+" "+(x.Page?.Url??x.State))));
            log("Reading notes: "+string.Join("; ",store.Items.Select(x=>x.Term+" "+x.Note)));
            Verify(store.UsedModel,"real reading plan "+name);
            Verify(store.Items.Any(x=>x.Term==expected && x.Page!=null),"found citation "+expected+" "+store.Status);
            if(precheck)Verify(store.Items.Any(x=>x.Term=="FlashAttention" && x.Page!=null),"second uncatalogued method");
            Verify(provider.Requests.Skip(start).All(t=>document.Contains(t,StringComparison.OrdinalIgnoreCase) ||
                PublicTerms.IsCanonical(t)),"no private credentials or new query text");
            Verify(store.Items.Where(x=>x.Page!=null).All(x=>editor.Overview.Text.Contains(
                ResearchNotes.Preview(x.Page!,x.Note))),"the project shows a readable web summary or an attributed extract");
            Picture(editor.ProjectRoot,856,774,Path.Combine(folder,shot+"-project.png"));
            Picture(editor.ProjectRoot,672,439,Path.Combine(folder,shot+"-project-small.png"));
            var preview=new ResearchWindow(store,provider);
            Picture((FrameworkElement)preview.Content,612,728,Path.Combine(folder,shot+"-sources.png"));
            Verify(preview.ResearchScroll.ScrollableWidth<1,"web source layout");
            preview.Close();
            var config=new Options(Project:project);
            var transferred=editor.TakeResearch(config);
            editor.Close();
            ApplySettings(config,true,transferred);
            Verify(store==currentChat.Reading && options.Project!.Summary==project.Summary,"same prepared sources and summary are reused");
            await Wait(()=>readingWarmup==null);
            int sent=provider.Requests.Count;
            var turn=Ask(question,"手动提问","")!;
            await Wait(()=>active==null);
            log("Local "+expected+" Q "+question+"  A "+turn.Answer+"  First "+turn.First.TotalSeconds.ToString("F2")+"s");
            Verify(turn.State=="已完成" && !turn.Remote && turn.Reference.Contains(ChatResearch.Marker+expected) &&
                turn.Reference.Contains(store.Items.Single(x=>x.Term==expected).Page!.Url) &&
                turn.Answer.Length>10 && !turn.Answer.Contains("〔数值待核对〕"),"real model and verified web source: "+turn.State+" "+turn.Error);
            Picture(Root,1054,705,Path.Combine(folder,shot+"-answer.png"));
            var follow=Ask("这个项目的实际准确率是多少？","手动提问","")!;
            await Wait(()=>active==null);
            Verify(follow.State=="已完成" && !follow.Reference.Contains(ChatResearch.Marker) && !follow.Answer.Contains('%') &&
                provider.Requests.Count==sent,"no question-triggered search or substitution of public metrics");
            log("PASS no extra searches on questions, project measurement: "+follow.Answer);
        }
        await Try("图像检索实验","为比较图像的相似性，我们使用 DINOv2 模型提取图像特征。\n训练时采用 FlashAttention 加速注意力计算。",
            "DINOv2 的工作原理是什么？","DINOv2","auto-vision",true);
        await Try("零件检测记录","我们使用 YOLOv8 检测传送带上的零件。我负责检查标注质量和清理重复样本。",
            "YOLOv8 的检测头有什么特点？","YOLOv8","auto-yolo",false);
        log("PASS file import -> model-driven search -> automatic reference use in local answers");
    }
}
#endif
