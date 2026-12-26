using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace EchoDesk;

public partial class ProjectWindow
{
    // The parser runs on a worker. Sample its most recent report on the UI
    // thread rather than queueing thousands of callbacks for large batches.
    private sealed class ReadMeter : IProgress<ImportProgress>
    {
        private ImportProgress? latest;
        public void Report(ImportProgress value) => Interlocked.Exchange(ref latest,value);
        internal ImportProgress? Take() => Interlocked.Exchange(ref latest,null);
    }

    private readonly DispatcherTimer pulse = new(DispatcherPriority.Background) { Interval=TimeSpan.FromMilliseconds(85) };
    private ReadMeter? meter;
    private long stageStart;
    private string stageCount="";
    private bool timing;

    private void HideWork()
    {
        meter=null;
        timing=false;
        pulse.Stop();
        WorkBar.IsIndeterminate=false;
        WorkBar.Visibility=ProgressDetail.Visibility=Visibility.Collapsed;
        ProgressText.TextWrapping=TextWrapping.Wrap;
        ProgressText.ToolTip=null;
        ProgressDetail.Text="";
    }

    private void Bar(string label, string detail, double? percent, bool warning=false)
    {
        if(closed)return;
        ProgressText.TextWrapping=TextWrapping.NoWrap;
        ProgressText.Text=label;
        ProgressText.ToolTip=label;
        ProgressText.SetResourceReference(TextBlock.ForegroundProperty,warning?"AlertInk":"Ink");
        ProgressDetail.Text=detail;
        ProgressDetail.SetResourceReference(TextBlock.ForegroundProperty,warning?"AlertInk":"Sea");
        WorkBar.Visibility=ProgressDetail.Visibility=Visibility.Visible;
        WorkBar.SetResourceReference(Control.ForegroundProperty,warning?"AlertInk":"CTA");
        WorkBar.IsIndeterminate=percent==null;
        WorkBar.Value=Math.Clamp(percent??0,0,100);
        WorkBar.ToolTip=label+"  ·  "+detail;
        System.Windows.Automation.AutomationProperties.SetName(WorkBar,WorkBar.ToolTip.ToString());
    }

    private void Reading(ImportProgress p)
    {
        if(p.Total<=0 || closed || job?.IsCancellationRequested==true) return;
        string part = p.Units<=0 ? "" : p.Unit switch
        {
            "字节" => p.Units>=1024*1024
                ? $"{p.Done/1048576d:0.0} / {p.Units/1048576d:0.0} MB"
                : $"{p.Done/1024d:0.#} / {p.Units/1024d:0.#} KB",
            _ => $"{p.Done:N0} / {p.Units:N0} {p.Unit}"
        };
        string title=p.File.Length==0 ? $"已处理 {p.Completed} / {p.Total} 份" :
            $"读取第 {p.Completed+1} / {p.Total} 份　{p.File}";
        string info=(part.Length>0?part+"    ":"")+$"{(int)p.Percent}%";
        Bar(title,info,p.Percent==0 ? null : p.Percent);
    }

    private void AdvanceWork(object? sender, EventArgs e)
    {
        if (closed || job==null || job.IsCancellationRequested) { pulse.Stop(); return; }
        if(meter?.Take() is { } report) Reading(report);
        if(timing)
        {
            var elapsed=Stopwatch.GetElapsedTime(stageStart);
            ProgressDetail.Text=stageCount+$"{(int)elapsed.TotalMinutes:00}:{elapsed.Seconds:00}";
        }
    }

    private void BusyStage(string title, string detail="")
    {
        if(closed || job?.IsCancellationRequested==true)return;
        meter=null;
        stageCount=detail.Length>0?detail+"    ":"";
        stageStart=Stopwatch.GetTimestamp();
        timing=true;
        Bar(title,stageCount+"00:00",null);
        pulse.Start();
    }

    private void ImportComplete(int added, int total)
    {
        HideWork();
        int skipped=Math.Max(0,total-added);
        string result=added>0 ? $"导入完成，新增 {added} 份文件" : "处理完成，未新增文件";
        if(skipped!=0) result+=$"，跳过 {skipped} 份";
        if(added>0 && !config.Remote && !LocalBrain.Installed)
            result+="。可直接查找原文，整理概览需先获取本地模型。";
        Bar(result,$"{total} / {total}    100%",100,skipped>0);
    }
}
