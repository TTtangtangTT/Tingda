using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace EchoDesk;

public partial class LookWindow : Window
{
    private readonly Func<Appearance,bool> preview;
    private bool syncing = true;
    private bool effectOk = true;
    private sealed record FontChoice(TypefaceItem Item, FontFamily Family)
    {
        public string Label => Item.Label;
        public override string ToString() => Label;
    }
    private readonly List<FontChoice> fonts = [];
    internal Appearance Value { get; private set; }

    internal LookWindow(Appearance original, Func<Appearance,bool> update)
    {
        Value = original;
        preview = update;
        InitializeComponent();
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 8);
        AddMode("Light", "浅色");
        AddMode("Dark", "深色");
        AddMode("System", "跟随系统");
        foreach (var (label,hex) in Palette.Swatches)
        {
            var chip = new Button
            {
                Tag=hex, ToolTip=label + "  " + hex, Style=(Style)FindResource("Paint"), Background=BrushFor(hex),
                Content=new TextBlock { Text="\uE73E", FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize=14, Foreground=Brushes.White }
            };
            Automation(chip,label);
            chip.Click += (_,_) => HexBox.Text = hex;
            PaintRow.Children.Add(chip);
        }
        foreach (var item in ReadingFonts.List()) fonts.Add(new(item,ReadingFonts.Resolve(item.Id)));
        if (fonts.All(f => f.Item.Id != "Microsoft YaHei UI"))
            fonts.Insert(0,new(new("Microsoft YaHei UI","微软雅黑 UI",true), ReadingFonts.Resolve("Microsoft YaHei UI")));
        FontPicker.ItemsSource = fonts;
        SetEditor(original);
    }

    private static SolidColorBrush BrushFor(string hex)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static void Automation(Button b, string label) =>
        System.Windows.Automation.AutomationProperties.SetName(b,label);

    private void AddMode(string key, string name)
    {
        Grid miniature = new() { Height = 45, Margin = new(0,0,0,7), ClipToBounds=true };
        // Miniature two-column view stays legible even when the active theme is very different.
        bool night = key == "Dark";
        bool split = key == "System";
        miniature.ColumnDefinitions.Add(new() { Width=new(37,GridUnitType.Star) });
        miniature.ColumnDefinitions.Add(new() { Width=new(63,GridUnitType.Star) });
        var canvas = new Border { CornerRadius=new(5), Background=BrushFor(night?"#151B29":"#E3E9F3") };
        Grid.SetColumnSpan(canvas,2);
        miniature.Children.Add(canvas);
        Border ExamplePane(bool dark, int col)
        {
            var panel = new Border
            {
                CornerRadius=new(4,4,0,0), Background=BrushFor(dark ? "#293447" : "#FFFFFF"),
                Margin=col == 0 ? new(7,7,2,0) : new Thickness(2,7,7,0), Padding=new(6,6,6,0)
            };
            Grid.SetColumn(panel,col);
            miniature.Children.Add(panel);
            return panel;
        }
        var sidebar = ExamplePane(night,0);
        var right = ExamplePane(night || split,1);
        StackPanel leftStack = new(), rightStack = new();
        sidebar.Child=leftStack; right.Child=rightStack;
        var accentBar = new Border { CornerRadius=new(2), Height=7, Margin=new(0,0,0,3) };
        accentBar.SetResourceReference(Border.BackgroundProperty,"CTA");
        leftStack.Children.Add(accentBar);
        void Rule(Panel p, bool dark, int rightSpace)
        {
            p.Children.Add(new Border { Height=3, CornerRadius=new(2), Margin=new(0,4,rightSpace,0), Background=BrushFor(dark?"#62718B":"#D6DDE9") });
        }
        Rule(leftStack,night,3); Rule(leftStack,night,8);
        var bar = new Border { CornerRadius=new(2), Margin=new(0,1,16,4), Height=4, Background=BrushFor(night||split?"#C3D1EB":"#78869D") };
        rightStack.Children.Add(bar);
        Rule(rightStack,night||split,0); Rule(rightStack,night||split,8);
        var label = new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Center };
        var check = new TextBlock { Style=(Style)FindResource("Glyph"), Text="\uE73E", FontSize=13, Margin=new(0,0,5,0) };
        label.Children.Add(check);
        label.Children.Add(new TextBlock { Text=name });
        var wrap = new StackPanel();
        wrap.Children.Add(miniature);
        wrap.Children.Add(label);
        var button = new Button
        {
            Tag=key, Margin=new(4,0,4,0), Padding=new(7,7,7,8), Content=wrap,
            FontSize=13, HorizontalContentAlignment=HorizontalAlignment.Stretch
        };
        Automation(button,name);
        button.Click += (_,_) => { Value = Value with { Mode=key }; ApplyChanges(); };
        ModeRow.Children.Add(button);
    }

    private void SetEditor(Appearance appearance)
    {
        syncing=true;
        Value=appearance;
        HexBox.Text=appearance.Accent;
        Glass.Value=100-appearance.Opacity;
        TypeSize.Value=appearance.Size;
        Leading.Value=Math.Round(appearance.Spacing*100);
        FontPicker.SelectedIndex=Math.Max(0,fonts.FindIndex(f => f.Item.Id.Equals(appearance.Font,StringComparison.OrdinalIgnoreCase)));
        syncing=false;
        ApplyChanges();
    }
    private void ApplyChanges()
    {
        if (syncing || FontPicker.SelectedItem is not FontChoice font) return;
        string hex = HexBox.Text.Trim().ToUpperInvariant();
        if (hex.Length==6 && hex[0]!='#') hex="#" + hex;
        bool valid = Regex.IsMatch(hex, "^#[0-9A-F]{6}$", RegexOptions.CultureInvariant);
        var oldAlpha = Value.Opacity;
        Value = Value with {
            Accent=valid ? hex : Value.Accent, Font=font.Item.Id, Size=(int)Math.Round(TypeSize.Value),
            Spacing=Leading.Value / 100, Opacity=100 - (int)Math.Round(Glass.Value)
        };
        bool ok=preview(Value);
        if (!ok || oldAlpha != Value.Opacity || Value.Opacity == 100) effectOk=ok;
        ApplyLook.IsEnabled=valid && effectOk;
        Validation.Text = !valid ? "颜色应为 6 位十六进制数，例如 #2563EB。" : !effectOk ? "当前环境无法调整透明度。请将滑块调回 0%。" : "";
        Validation.Visibility = ApplyLook.IsEnabled ? Visibility.Collapsed : Visibility.Visible;
        GlassNumber.Text=(100-Value.Opacity) + "%";
        SizeNumber.Text=Value.Size.ToString(CultureInfo.InvariantCulture);
        LeadingNumber.Text=Value.Spacing.ToString("0.00", CultureInfo.InvariantCulture) + "×";
        FontTip.Text=font.Item.Chinese ? "用于问题、回答和转写" : "中文缺字时自动选用备用字体";
        BoldToggle.SetResourceReference(BackgroundProperty, Value.Bold ? "Wash" : "Surface");
        BoldToggle.SetResourceReference(ForegroundProperty, Value.Bold ? "Sea" : "ButtonInk");
        BoldToggle.SetResourceReference(BorderBrushProperty, Value.Bold ? "Sea" : "Edge");
        BoldToggle.FontWeight=Value.Bold ? FontWeights.SemiBold : FontWeights.Normal;
        ColorName.Text="自定义";
        foreach (Button b in ModeRow.Children)
        {
            bool chosen = (string)b.Tag==Value.Mode;
            b.SetResourceReference(BackgroundProperty,chosen ? "Tint" : "Surface");
            b.SetResourceReference(ForegroundProperty,chosen ? "Sea" : "ButtonInk");
            b.SetResourceReference(BorderBrushProperty,chosen ? "AccentStroke" : "Edge");
            b.FontWeight=chosen ? FontWeights.DemiBold : FontWeights.Normal;
            var row = (StackPanel)((StackPanel)b.Content).Children[1];
            row.Children[0].Visibility = chosen ? Visibility.Visible : Visibility.Collapsed;
        }
        int i=0;
        foreach (Button b in PaintRow.Children)
        {
            bool chosen = (string)b.Tag == Value.Accent;
            b.SetResourceReference(BorderBrushProperty, chosen ? "AccentStroke" : "TransparentBrush");
            ((TextBlock)b.Content).Visibility=chosen ? Visibility.Visible : Visibility.Collapsed;
            if (chosen) ColorName.Text=Palette.Swatches[i].Name;
            i++;
        }
    }
    private void Slide(object sender, RoutedPropertyChangedEventArgs<double> e) => ApplyChanges();
    private void HexChanged(object sender, TextChangedEventArgs e) => ApplyChanges();
    private void FontChanged(object sender, SelectionChangedEventArgs e) => ApplyChanges();
    private void ResetClick(object sender, RoutedEventArgs e) => SetEditor(new Appearance());
    private void BoldClick(object sender, RoutedEventArgs e) { Value=Value with { Bold=!Value.Bold }; ApplyChanges(); }
    private void ConfirmClick(object sender, RoutedEventArgs e)
    {
        if (ApplyLook.IsEnabled) DialogResult=true;
    }
    private void LookKeys(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.NumPad0 or Key.D0)
        {
            Glass.Value=0;
            e.Handled=true;
        }
    }
}
