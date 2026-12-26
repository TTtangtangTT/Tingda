using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace EchoDesk;

public partial class SourcePicker : UserControl
{
    private AppEntry[] entries = [];
    private bool expanded;
    internal AppEntry? Selected { get; private set; }
    internal AppEntry[] Entries => entries;
    internal PlaybackApp? Target => AppCatalog.Resolve(Selected?.Group);
    internal event EventHandler? Changed;
    internal event EventHandler? ReloadRequested;

    public SourcePicker() => InitializeComponent();

    internal void Populate(AppEntry[] source, AppGroup? prior, bool suggest)
    {
        entries = source;
        var group = AppCatalog.Restore(source.Select(x=>x.Group).ToArray(),prior,suggest);
        Choose(group == null ? null : source.First(x=>ReferenceEquals(x.Group,group)));
        expanded = false;
        Filter.Clear();
        Rebuild();
    }

    internal void Choose(AppEntry? row)
    {
        Selected = row;
        Chosen.Content = row;
        Chosen.Visibility = row == null ? Visibility.Collapsed : Visibility.Visible;
        Placeholder.Visibility = row == null ? Visibility.Visible : Visibility.Collapsed;
        Placeholder.Text = entries.Length == 0 ? "未找到应用，点此刷新" : "选择会议应用";
        Opener.ToolTip = row?.Hint ?? "选择会议应用，支持按名称搜索";
        AutomationProperties.SetName(Opener, "选择会议应用，" + (row?.AccessibleName ?? Placeholder.Text));
        Changed?.Invoke(this,EventArgs.Empty);
    }

    internal void Rebuild()
    {
        var query = Filter.Text.Trim();
        bool searching = query.Length>0;
        int hidden = entries.Count(x => !x.Group.Primary && x != Selected);
        bool otherOnly = hidden == entries.Length;
        var rows = entries.Where(x => searching
            ? x.Group.Matches(query) || x.Name.Contains(query,StringComparison.OrdinalIgnoreCase)
            : x.Group.Primary || x == Selected || expanded || otherOnly).ToArray();
        Rows.ItemsSource = rows;
        Rows.SelectedIndex = rows.Length == 0 ? -1 : Math.Max(0,Array.FindIndex(rows,x=>x==Selected));
        SearchHint.Visibility = Filter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = searching ? "没有匹配的应用\n试试其他名称，或刷新应用列表" : "还没有找到可选应用\n请先打开会议，再点刷新";
        bool showMore = !searching && hidden>0 && !otherOnly;
        More.Visibility = showMore ? Visibility.Visible : Visibility.Collapsed;
        More.Content = expanded ? "收起其他应用" : $"更多应用（{hidden}）";
        Summary.Visibility = showMore ? Visibility.Collapsed : Visibility.Visible;
        Summary.Text = searching ? $"找到 {rows.Length} 个应用" : $"共 {entries.Length} 个应用";
        if (Rows.SelectedItem != null) Rows.ScrollIntoView(Rows.SelectedItem);
    }

    private void FilterChanged(object sender,TextChangedEventArgs e) { if (Rows != null) Rebuild(); }
    private void Expand(object sender,RoutedEventArgs e)
    {
        expanded = !expanded;
        Rebuild();
        if (expanded && entries.FirstOrDefault(x => !x.Group.Primary && x != Selected) is { } first)
        {
            Rows.SelectedItem = first;
            Rows.ScrollIntoView(first);
        }
        Filter.Focus();
    }
    private void Refresh(object sender,RoutedEventArgs e)
    {
        CloseMenu();
        ReloadRequested?.Invoke(this,EventArgs.Empty);
    }
    private void Opened(object sender,EventArgs e)
    {
        expanded=false;
        Filter.Clear();
        Rebuild();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => {
            if (Flyout.IsOpen) Keyboard.Focus(Filter);
        }));
    }
    private void ClosedPopup(object sender,EventArgs e) => Opener.IsChecked=false;
    private void EnabledChanged(object sender,DependencyPropertyChangedEventArgs e)
    {
        if (!IsEnabled && Opener != null) Opener.IsChecked=false;
    }
    private void CloseMenu()
    {
        Opener.IsChecked=false;
        Opener.Focus();
    }
    private void FieldKeys(object sender,KeyEventArgs e)
    {
        if (e.Key is not (Key.Down or Key.Enter or Key.F4)) return;
        e.Handled=true;
        Opener.IsChecked = true;
    }
    private void MenuKeys(object sender,KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { CloseMenu(); e.Handled=true; return; }
        if (e.Key == Key.Enter && (Filter.IsKeyboardFocusWithin || Rows.IsKeyboardFocusWithin))
        {
            e.Handled=true;
            if (Rows.SelectedItem is AppEntry item) Commit(item);
            return;
        }
        if (Filter.IsKeyboardFocusWithin && Rows.Items.Count>0 && e.Key is Key.Down or Key.Up)
        {
            e.Handled=true;
            Rows.SelectedIndex=Math.Clamp(Rows.SelectedIndex+(e.Key==Key.Up ? -1 : 1),0,Rows.Items.Count-1);
            Rows.ScrollIntoView(Rows.SelectedItem);
        }
    }
    private void ClickedRow(object sender,MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(Rows,source) is ListBoxItem {DataContext:AppEntry row})
        {
            e.Handled=true;
            Commit(row);
        }
    }
    private void Commit(AppEntry row)
    {
        CloseMenu();
        Choose(row);
    }
}
