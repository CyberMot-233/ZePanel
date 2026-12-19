using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace ZePanel;

internal sealed class MapPage : Page, IRefreshable
{
    readonly MainWindow host;
    readonly DataGrid table = new();
    readonly TextBox search = new() { Width = 215, ToolTip = "搜索项目名或地图名" };
    readonly TextBlock summary = Ui.Hint("");
    readonly Button run;
    List<LocalMap> all = [];
    bool starting;
    public MapPage(MainWindow h)
    {
        host = h;
        Background = Brushes.Transparent;
        var root = Ui.Grid(1, 3);
        root.RowDefinitions[0].Height = new GridLength(64);
        root.RowDefinitions[2].Height = new GridLength(62);
        var bar = new DockPanel();
        search.TextChanged += (_, _) => Filter();
        bar.Children.Add(search);
        run = Ui.Action("play", "单人启动", async (_, _) => await Start(), true);
        var actions = Ui.Actions(Ui.Action("refresh-cw", "刷新地图", (_, _) => Refresh()), run);
        DockPanel.SetDock(actions, Dock.Right);
        bar.Children.Add(actions);
        summary.Margin = new Thickness(14, 0, 6, 0);
        bar.Children.Add(summary);
        Ui.Row(root, bar, 0);
        void Column(string title, string binding, double size) => table.Columns.Add(new DataGridTextColumn
        {
            Header = title,
            Binding = new Binding(binding),
            Width = new DataGridLength(size, DataGridLengthUnitType.Star),
            ElementStyle = (Style)Application.Current.FindResource("CellText")
        });
        Column("项目", nameof(LocalMap.Project), 1.45);
        Column("地图", nameof(LocalMap.Name), 1.75);
        Column("状态", nameof(LocalMap.State), 1.0);
        Column("VPK", nameof(LocalMap.Size), 0.94);
        Column("编译时间", nameof(LocalMap.Stamp), 1.15);
        table.SelectionChanged += (_, _) => Sync();
        table.MouseDoubleClick += async (_, e) =>
        {
            if (e.OriginalSource is DependencyObject x && ItemsControl.ContainerFromElement(table, x) is DataGridRow && run.IsEnabled) await Start();
        };
        Ui.Row(root, Ui.Card(table, new Thickness(0)), 1);
        Ui.Row(root, Ui.Hint("仅本机  ·  1 人  ·  不上传工坊。启动时为客户端和专服准备临时资源，停服后恢复。\n请先退出普通 CS2，单人启动后在概览点击「启动测图客户端」。"), 2);
        Content = root;
    }
    void Filter()
    {
        var q = search.Text.Trim();
        var items = all.Where(m => m.Key.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        table.ItemsSource = items;
        table.SelectedItem = items.FirstOrDefault(m => m.Key == host.Prefs.LastMap);
        summary.Text = $"{items.Count} 张地图 · {items.Count(x => x.Ready)} 张可运行";
        Sync();
    }
    public void Sync() => run.IsEnabled = !starting && table.SelectedItem is LocalMap { Ready: true } && host.Server != null && host.Current == null && !host.Busy;
    public void Refresh()
    {
        try { all = LocalMap.Scan(host.Prefs); Filter(); }
        catch (Exception e)
        {
            all.Clear(); Filter(); summary.Text = "请在工具设置中指定地图目录。";
            host.Toast("扫描地图失败：" + e.Message, true);
        }
    }
    async Task Start()
    {
        if (table.SelectedItem is not LocalMap map || !run.IsEnabled) return;
        if (map.Stale && MessageBox.Show(host, "源文件比 VPK 更新，仍运行上次编译的版本？", "本地测图", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            starting = true; Sync();
            await host.Start(map);
            host.Prefs.LastMap = map.Key;
            host.ShowPage("overview");
            try { host.Prefs.Save(); } catch (IOException ex) { host.Toast("未记住最近地图：" + ex.Message, true); }
        }
        catch (Exception e) { host.Toast("本地测图失败：" + e.Message, true); }
        finally { starting = false; Sync(); }
    }
}
