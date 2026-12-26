#if VERIFICATION
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EchoDesk;
public partial class MainWindow
{
    // Render only the two transcript controls from the built-in audio test.
    // Neither the application list nor local device names appear in this view.
    private static BitmapSource CaptureLine(FrameworkElement line)
    {
        int w=(int)Math.Ceiling(line.ActualWidth), h=(int)Math.Ceiling(line.ActualHeight);
        var image=new RenderTargetBitmap(w*2,h*2,192,192,PixelFormats.Pbgra32);
        var drawing=new DrawingVisual();
        using (var c=drawing.RenderOpen())
            c.DrawRectangle(new VisualBrush(line),null,new Rect(0,0,w,h));
        image.Render(drawing);
        image.Freeze();
        return image;
    }

    private void CompareTranscript(BitmapSource paused, BitmapSource finished, string path)
    {
        int width=(int)(paused.Width+finished.Width)+76, height=(int)Math.Max(paused.Height,finished.Height)+32;
        var drawing=new DrawingVisual();
        using (var c=drawing.RenderOpen())
        {
            c.DrawRoundedRectangle((Brush)FindResource("Surface"),null,new Rect(0,0,width,height),12,12);
            c.DrawImage(paused,new Rect(16,(height-paused.Height)/2,paused.Width,paused.Height));
            c.DrawImage(finished,new Rect(60+paused.Width,(height-finished.Height)/2,finished.Width,finished.Height));
            var pen=new Pen((Brush)FindResource("Sea"),1.75){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
            double x=paused.Width+38, y=height/2.0;
            c.DrawLine(pen,new Point(x-8,y),new Point(x+8,y));
            foreach(var d in new[]{-1,1}) c.DrawLine(pen,new Point(x+2,y+6*d),new Point(x+8,y));
        }
        var export=new RenderTargetBitmap(width*2,height*2,192,192,PixelFormats.Pbgra32);
        export.Render(drawing);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(export));
        using var file=File.Create(path);
        encoder.Save(file);
    }

    // Render two actual, independently arranged WPF panels with synthetic data.
    // No desktop capture, real meeting text or audio device name is exported.
    private void CompareViews(string file)
    {
        var original=Palette.Current;
        var oldSource=AppPicker.Entries;
        var selected=AppPicker.Selected?.Group;
        var previousMode=appMode;
        RenderTargetBitmap Panel(FrameworkElement view, int width, int height)
        {
            view.Measure(new Size(width,height));
            view.Arrange(new Rect(0,0,width,height));
            view.UpdateLayout();
            var result=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            var background=new DrawingVisual();
            using(var c=background.RenderOpen())
                c.DrawRectangle((Brush)FindResource("Surface"),null,new Rect(0,0,width,height));
            result.Render(background);
            result.Render(view);
            result.Freeze();
            return result;
        }
        PreviewLook(new Appearance());
        SetSourceMode(true);
        AppPicker.Populate(AppEntry.Describe(AppCatalog.Group(
            [new PlaybackApp(991,"wemeetapp",132000000000000000L,true,true,true)])),null,true);
        var light=Panel(Root,1054,705);
        var editor=new LookWindow(new Appearance(Mode:"Dark",Accent:"#7251DD",Size:22,Spacing:1.5,Opacity:78,Bold:true),PreviewLook);
        var night=Panel(editor.LookRoot,571,705);
        editor.Close();
        PreviewLook(original);
        SetSourceMode(previousMode);
        AppPicker.Populate(oldSource,selected,false);
        var visual=new DrawingVisual();
        using(var c=visual.RenderOpen())
        {
            SolidColorBrush Fill(string hex)=>new((Color)ColorConverter.ConvertFromString(hex));
            var ink=Fill("#223452");
            var muted=Fill("#536885");
            void Word(string text,int x,int y,double size,Brush color,bool bold=false)
            {
                var face=new Typeface(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal,bold?FontWeights.Bold:FontWeights.Normal,FontStretches.Normal);
                c.DrawText(new FormattedText(text,CultureInfo.GetCultureInfo("zh-CN"),FlowDirection.LeftToRight,face,size,color,1),new Point(x,y));
            }
            c.DrawRectangle(new LinearGradientBrush(Fill("#E0EAFE").Color,Fill("#EDEFF7").Color,36),null,new Rect(0,0,1713,817));
            c.DrawImage((DrawingImage)FindResource("TingDaLogo"),new Rect(30,22,38,38));
            Word("听答",78,25,23,ink,true);
            Word("浅色模式   /   项目问答示例",165,31,15,muted);
            Word("深色模式   /   外观设置",1110,31,15,muted);
            void Place(BitmapSource bitmap,int x)
            {
                var rect=new Rect(x,80,bitmap.PixelWidth,bitmap.PixelHeight);
                c.DrawRoundedRectangle(Fill("#150E305F"),null,new Rect(x,85,rect.Width,rect.Height),16,16);
                c.PushClip(new RectangleGeometry(rect,16,16));
                c.DrawImage(bitmap,rect);
                c.Pop();
                c.DrawRoundedRectangle(null,new Pen(Fill("#120F2548"),1),rect,16,16);
            }
            Place(light,32);
            Place(night,1110);
        }
        var export=new RenderTargetBitmap(1713,817,96,96,PixelFormats.Pbgra32);
        export.Render(visual);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(export));
        using var stream=File.Create(file);
        encoder.Save(stream);
    }
}
#endif
