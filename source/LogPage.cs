using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZePanel;

internal sealed class LogPage : Page, IRefreshable
{
    const int MaxLines = 12000;
    readonly MainWindow host;
    readonly ListBox list = new();
    readonly TextBox search = new() { Width = 185, ToolTip = "在消息、来源中搜索" };
    readonly CheckBox follow = new() { Content = "自动滚动" };
    readonly ComboBox severity = Ui.Combo(["全部级别", "仅警告和错误", "仅错误"], "全部级别");
    readonly TextBlock status = Ui.Hint("");
    readonly ObservableCollection<LogEntry> items = [];
    readonly ICollectionView view;
    readonly Dictionary<string, Tail> tails = [];
    string? currentHome;
    string? currentGame;
    string query = "";
    int threshold;
    bool scrollPending;

    public LogPage(MainWindow h)
    {
        host = h;
        Background = Brushes.Transparent;
        var root = Ui.Grid(1, 3);
        root.RowDefinitions[0].Height = new GridLength(60);
        root.RowDefinitions[2].Height = new GridLength(36);
        var bar = new DockPanel();
        view = CollectionViewSource.GetDefaultView(items);
        view.Filter = o => o is LogEntry x && x.Severity >= threshold && (x.Text.Contains(query, StringComparison.OrdinalIgnoreCase) || x.Channel.Contains(query, StringComparison.OrdinalIgnoreCase));
        list.Style = (Style)Application.Current.FindResource("Console");
        list.ItemsSource = view;
        search.TextChanged += (_, _) => Filter();
        bar.Children.Add(search);
        severity.Width = 148;
        severity.Margin = new Thickness(10, 0, 14, 0);
        severity.SelectionChanged += (_, _) => Filter();
        bar.Children.Add(severity);
        follow.IsChecked = host.Prefs.Follow;
        follow.Checked += FollowChanged;
        follow.Unchecked += FollowChanged;
        bar.Children.Add(follow);
        var actions = Ui.Actions(Ui.Button("导出筛选结果", (_, _) => Export()), Ui.Button("清空视图", (_, _) => { items.Clear(); UpdateCount(); }));
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        bar.Children.Add(actions);
        Ui.Row(root, bar, 0);
        Ui.Row(root, Ui.Card(list, new Thickness(0)), 1);
        Ui.Row(root, status, 2);
        Loaded += (_, _) => ScrollEnd();
        Content = root;
    }
    void FollowChanged(object sender, RoutedEventArgs e)
    {
        host.Prefs.Follow = follow.IsChecked == true;
        try { host.Prefs.Save(); }
        catch (Exception ex) { host.Toast("未能保存滚动偏好：" + ex.Message, true); }
        UpdateCount();
        ScrollEnd();
    }
    void UpdateCount() => status.Text = $"显示 {list.Items.Count:N0} / {items.Count:N0} 行  ·  最近 {MaxLines:N0} 行  ·  " +
        (host.Prefs.Follow ? "跟随新消息" : "自动滚动已关，仍在接收日志");
    public void Refresh()
    {
        Sync();
        UpdateCount();
    }
    public void Sync()
    {
        if (host.Server is not Profile server) return;
        if (currentHome != server.Home || currentGame != server.Game)
        {
            currentHome = server.Home; currentGame = server.Game;
            tails.Clear(); items.Clear();
        }
        var sources = new[] { ("控制台", host.Current?.Log ?? server.ConsoleLog), ("插件", server.PluginLog), ("面板", server.LaunchLog) };
        bool added = false, visible = false;
        foreach (var (channel, file) in sources)
        {
            if (!tails.TryGetValue(channel, out var tail)) tails[channel] = tail = new Tail();
            foreach (var line in tail.Read(file))
            {
                var entry = LogEntry.Create(server, channel, line);
                items.Add(entry);
                added = true;
                visible |= view.Filter!(entry);
            }
        }
        if (!added) return;
        while (items.Count > MaxLines) items.RemoveAt(0);
        UpdateCount();
        if (visible) ScrollEnd();
    }
    void Filter()
    {
        query = search.Text.Trim();
        threshold = Math.Max(severity.SelectedIndex, 0);
        view.Refresh();
        UpdateCount();
        ScrollEnd();
    }
    void ScrollEnd()
    {
        if (scrollPending || !host.Prefs.Follow || list.Items.Count == 0) return;
        scrollPending = true;
        Dispatcher.InvokeAsync(() =>
        {
            scrollPending = false;
            if (host.Prefs.Follow && list.IsLoaded && list.Items.Count > 0) list.ScrollIntoView(list.Items[^1]);
        }, DispatcherPriority.Loaded);
    }
    void Export()
    {
        try
        {
            var dir = Path.Combine(Files.Data, "exports");
            Directory.CreateDirectory(dir);
            var name = $"ZePanel-{DateTime.Now:yyyyMMdd-HHmmss-fff}.log";
            File.WriteAllLines(Path.Combine(dir, name), view.Cast<LogEntry>().Select(x => x.ToString()), Encoding.UTF8);
            host.Toast("已导出 " + name);
            Files.OpenFolder(dir);
        }
        catch (Exception ex) { host.Toast("日志导出失败：" + ex.Message, true); }
    }
}
