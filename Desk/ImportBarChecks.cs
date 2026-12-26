#if VERIFICATION
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace EchoDesk;
public partial class ProjectWindow
{
    // Replay an actual parser sample through the same timer on fast test machines.
    internal Task ShowMeasuredProgress(ImportProgress report, Action renderReading, Action renderIndexing) =>
        Run(async ct =>
        {
            HideWork();
            meter=new ReadMeter();
            meter.Report(report);
            AdvanceWork(null, EventArgs.Empty);
            await System.Windows.Threading.Dispatcher.Yield();
            renderReading();
            BusyStage("正在提取要点并建立本地索引…","共 5 份");
            await Task.Delay(240,ct);
            renderIndexing();
            Explain();
        });
}

public partial class MainWindow
{
    private sealed class ImportSamples : IProgress<ImportProgress>
    {
        internal readonly List<ImportProgress> All=[];
        public void Report(ImportProgress value) => All.Add(value);
    }

    private async Task VerifyImportBar(string folder,Action<string> log)
    {
        string work=Directory.CreateDirectory(Path.Combine(folder,"fixtures","progress")).FullName;
        string Write(string name,string body)
        {
            string dest=Path.Combine(work,name);
            File.WriteAllText(dest,body,new UTF8Encoding(false));
            return dest;
        }
        var old=look;
        var cfg=new Options(Project:ProjectLibrary.Create([
            new("项目说明.md",[new("第 1 行","蓝桥订单平台用于查询历史订单。高峰期，商家查一笔订单要等好几秒。")]),
            new("开发记录.txt",[new("第 1 行","我负责定位慢查询，为商家编号和创建时间建立联合索引。")])
        ],"",default));
        var data=new StringBuilder("序号,耗时(ms)\n");
        for(int i=0;i<28500;i++)data.Append(i).Append(',').Append(88+i%12).Append('\n');
        string[] batch=[
            Write("测试计划.txt","测试范围包括最近三个月的历史订单。"),
            Write("查询耗时明细.csv",data.ToString()),
            Write("验收记录.md","同一批查询的 P95 从 430 毫秒降至 92 毫秒。")
        ];
        var samples=new ImportSamples();
        var read=await Task.Run(()=>ProjectImport.Read(batch,[],0,samples,default));
        Verify(read.Added==3 && samples.All[^1].Percent==100 && samples.All.Any(p=>p.File.EndsWith(".csv") && p.Done>0 && p.Done<p.Units)
            && samples.All.Zip(samples.All.Skip(1)).All(x=>x.First.Percent<=x.Second.Percent),"measured multi-file progress");
        var dialog=new ProjectWindow(cfg,brain,()=>false);
        string Shot(string name)=>Path.Combine(folder,name+".png");
        try
        {
            PreviewLook(new Appearance(Mode:"Light"));
            if(Environment.GetEnvironmentVariable("ECHODESK_TEST_LARGE_PDF") is string pdf && File.Exists(pdf))
                await VerifyLargePdfImport(cfg,pdf,Shot("import-pdf-reading"),log);
            var canceled=dialog.AddAsync(batch,false);
            Verify(dialog.WorkBar.Visibility==Visibility.Visible && dialog.WorkBar.IsIndeterminate && !dialog.AddFiles.IsEnabled,"immediate progress before read");
            dialog.StopWork.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await canceled;
            Verify(dialog.Preview==cfg.Project && dialog.WorkBar.Visibility==Visibility.Collapsed &&
                dialog.ProgressText.Text.Contains("取消") && dialog.AddFiles.IsEnabled,"cancel preserves current project");
            var actual=samples.All.First(p=>p.File.EndsWith(".csv") && p.Done>0 && p.Percent>=54 && p.Percent<=56);
            await dialog.ShowMeasuredProgress(actual,()=>{
                Picture(dialog.ProjectRoot,856,659,Shot("import-reading"));
                var fill=(Border)dialog.WorkBar.Template.FindName("PART_Indicator",dialog.WorkBar);
                Verify(dialog.WorkBar.Visibility==Visibility.Visible && !dialog.WorkBar.IsIndeterminate &&
                    Math.Abs(fill.ActualWidth/dialog.WorkBar.ActualWidth-actual.Percent/100)<.01 &&
                    dialog.ProgressText.Text.Contains(actual.File) && dialog.ProgressDetail.Text.Contains($"{(int)actual.Percent}%") &&
                    dialog.StopWork.IsEnabled,"bar fill and current file");
            },()=>{
                Picture(dialog.ProjectRoot,672,439,Shot("import-indexing"));
                Verify(dialog.WorkBar.IsIndeterminate && dialog.ProgressText.Text.Contains("索引") &&
                    dialog.ProgressDetail.Text.Contains("00:"),"indexing activity and elapsed time");
            });
            await dialog.AddAsync(batch,false);
            Verify(dialog.Preview?.Files.Length==5 && dialog.WorkBar.Value==100 && !dialog.WorkBar.IsIndeterminate &&
                dialog.ProgressText.Text.Contains("新增 3") && dialog.StopWork.Visibility==Visibility.Collapsed,"complete and ready");
            Picture(dialog.ProjectRoot,856,659,Shot("import-done"));
            PreviewLook(new Appearance(Mode:"Dark",Accent:"#7251DD"));
            var preview=dialog.Preview;
            await dialog.AddAsync([batch[0],batch[2],Write("空文档.md"," ")],false);
            Verify(dialog.Preview==preview && dialog.ProgressText.Text.Contains("跳过 3") &&
                dialog.Issues.Visibility==Visibility.Visible && dialog.WorkBar.Value==100,"all skipped without replacing current project");
            Picture(dialog.ProjectRoot,672,439,Shot("import-skipped"));
            var closing=dialog.AddAsync(batch,false);
            dialog.Close();
            await closing;
            Verify(dialog.Preview==preview, "closing cancels pending import");
            log($"PASS import progress {samples.All.Count} measured samples, bar fill, indexing, completion, cancel, retry, skipped, close");
        }
        finally { PreviewLook(old); }
    }

    private async Task VerifyLargePdfImport(Options cfg,string path,string shot,Action<string> log)
    {
        string name=Path.GetFileName(path);
        int pages=await Task.Run(()=>
        {
            using var stream=File.OpenRead(path);
            using var pdf=UglyToad.PdfPig.PdfDocument.Open(stream);
            return pdf.NumberOfPages;
        });
        Verify(pages>1,"large PDF fixture must contain multiple pages");
        var dialog=new ProjectWindow(cfg,brain,()=>false);
        var before=cfg.Project!;
        var original=before.Files.ToArray();
        string overview=dialog.Overview.Text;
        // Leave the dispatcher free to sample the worker. Resume outside ValueChanged
        // so the progress bar can finish updating its template before rendering.
        var sample=new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Observe(object sender,RoutedPropertyChangedEventArgs<double> e)
        {
            if(e.NewValue is >0 and <100 && !dialog.WorkBar.IsIndeterminate)
                sample.TrySetResult(e.NewValue);
        }
        dialog.WorkBar.ValueChanged+=Observe;
        try
        {
            var reading=dialog.AddAsync([path],false);
            await Task.WhenAny(sample.Task,reading).WaitAsync(TimeSpan.FromSeconds(90));
            Verify(sample.Task.IsCompletedSuccessfully && !reading.IsCompleted,
                $"no intermediate PDF progress for {pages} pages: {dialog.ProgressText.Text}");
            double percent=await sample.Task;
            int page=(int)Math.Round(percent*pages/100);
            string title=dialog.ProgressText.Text,detail=dialog.ProgressDetail.Text;
            Verify(page>0 && page<pages && Math.Abs(percent-100d*page/pages)<.001 &&
                title.Contains("第 1 / 1 份") && title.Contains(name) && detail.Contains($"{page:N0} / {pages:N0} 页") &&
                detail.EndsWith($"{(int)percent}%") && dialog.WorkBar.Value==percent &&
                dialog.WorkBar.Visibility==Visibility.Visible && !dialog.WorkBar.IsIndeterminate &&
                dialog.StopWork.IsEnabled && !dialog.AddFiles.IsEnabled,"live PDF progress: "+title+" "+detail);
            Picture(dialog.ProjectRoot,856,659,shot);
            var fill=(Border)dialog.WorkBar.Template.FindName("PART_Indicator",dialog.WorkBar);
            Verify(Math.Abs(fill.ActualWidth/dialog.WorkBar.ActualWidth-percent/100)<.01,"live PDF indicator width");
            dialog.StopWork.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await reading.WaitAsync(TimeSpan.FromSeconds(90));
            Verify(ReferenceEquals(dialog.Preview,before) && before.Files.SequenceEqual(original) &&
                dialog.FilesList.Children.Count==original.Length && dialog.Overview.Text==overview &&
                dialog.ProgressText.Text.Contains("取消") && dialog.WorkBar.Visibility==Visibility.Collapsed &&
                dialog.AddFiles.IsEnabled && dialog.StopWork.Visibility==Visibility.Collapsed,"cancel PDF preserves existing documents");
            log($"PASS single PDF live progress {title}  {detail}  value={percent:F2}, cancelled with {original.Length} files intact");

            await dialog.AddAsync([path],false).WaitAsync(TimeSpan.FromMinutes(3));
            Verify(dialog.Preview is { } after && after.Files.Length==original.Length+1 &&
                after.Files.Take(original.Length).SequenceEqual(original) && after.Files[^1].Name==name &&
                after.Files[^1].Length>0 && dialog.WorkBar.Value==100 && !dialog.WorkBar.IsIndeterminate &&
                dialog.ProgressDetail.Text.Contains("100%") && dialog.ProgressText.Text.Contains("新增 1") &&
                dialog.StopWork.Visibility==Visibility.Collapsed && dialog.AddFiles.IsEnabled &&
                dialog.Issues.Visibility==Visibility.Collapsed,"retry PDF: "+dialog.ProgressText.Text);
            log($"PASS single PDF retry {name}, {pages} pages, {dialog.ProgressDetail.Text}, {dialog.ProgressText.Text}");
        }
        finally
        {
            dialog.WorkBar.ValueChanged-=Observe;
            dialog.Close();
        }
    }
}
#endif
