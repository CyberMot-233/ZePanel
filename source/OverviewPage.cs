using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ZePanel;

internal sealed class OverviewPage : Page, IRefreshable
{
    readonly MainWindow host;
    readonly TextBlock state = Ui.Value(), map = Ui.Value(), players = Ui.Value(), uptime = Ui.Value(),
        version = Ui.Value(), address = Ui.Value(), resources = Ui.Value("–"), name = Ui.Value(),
        detail = Ui.Hint(""), mode = Ui.Hint(""), usage = Ui.Hint(""), playerHint = Ui.Hint("");
    readonly Button start, stop, restart, copy;

    public OverviewPage(MainWindow h)
    {
        host = h;
        Background = Brushes.Transparent;
        var root = Ui.Stack();
        var stats = Ui.Grid(4);
        stats.ColumnDefinitions[1].Width = new GridLength(1.35, GridUnitType.Star);
        AddStat(stats, 0, "activity", "运行状态", state, uptime);
        AddStat(stats, 1, "map", "地图", map, mode);
        AddStat(stats, 2, "users", "在线人数", players, playerHint);
        AddStat(stats, 3, "monitor", "CPU · 内存", resources, usage);
        root.Children.Add(stats);

        var body = Ui.Grid(2);
        body.Margin = new Thickness(0, 18, 0, 18);
        body.ColumnDefinitions[1].Width = new GridLength(286);
        start = Ui.Action("play", "启动服务器", async (_, _) => await Run(() => host.Start(), "启动失败"), true);
        stop = Ui.Action("square", "停止", async (_, _) => await Run(host.Stop, "停止失败"));
        restart = Ui.Action("rotate-cw", "重启", async (_, _) => await Run(host.Restart, "重启失败"));
        var buttons = Ui.Actions(start, stop, restart);
        buttons.Margin = new Thickness(0, 22, 0, 2);
        var actions = Ui.Stack(Ui.Label("服务器控制"), name, detail, buttons);
        var control = Ui.Card(actions);
        control.Margin = new Thickness(0, 0, 14, 0);
        Ui.Row(body, control, 0);
        copy = Ui.Action("copy", "复制连接命令", (_, _) =>
        {
            try
            {
                if (host.Current == null) return;
                Clipboard.SetText(host.Current.Connect);
                host.Toast("连接命令已复制。");
            }
            catch (Exception ex) { host.Toast(ex.Message, true); }
        });
        copy.Margin = new Thickness(0, 22, 0, 2);
        Ui.Row(body, Ui.Card(Ui.Stack(Ui.Label("本机连接地址"), address, Ui.Hint("在 CS2 客户端控制台粘贴命令"), copy)), 0, 1);
        root.Children.Add(body);

        var shortcuts = Ui.Stack(Ui.Title("常用操作"));
        foreach (var (key, icon, label, hint) in new[] {
            ("settings", "sliders-horizontal", "开服参数", "服务器名称、人数、地图与端口"),
            ("maps", "map-pin", "本地测图", "选择已编译的 VPK，使用单人模式启动"),
            ("logs", "terminal", "实时日志", "定位启动错误，筛选控制台与插件消息") })
        {
            var line = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var open = Ui.Button("打开  ›", (_, _) => host.ShowPage(key));
            DockPanel.SetDock(open, Dock.Right);
            line.Children.Add(open);
            var glyph = Ui.Icon(icon, 18);
            glyph.Foreground = (Brush)Application.Current.FindResource("Accent");
            glyph.Margin = new Thickness(2, 0, 14, 0);
            line.Children.Add(glyph);
            line.Children.Add(new TextBlock { Text = label, Width = 98, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold });
            line.Children.Add(Ui.Hint(hint));
            shortcuts.Children.Add(line);
        }
        root.Children.Add(Ui.Card(shortcuts));
        version.FontSize = 12;
        version.Margin = new Thickness(2, 14, 0, 0);
        version.Foreground = (Brush)Application.Current.FindResource("Muted");
        root.Children.Add(version);
        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
    static void AddStat(Grid g, int col, string icon, string label, TextBlock value, TextBlock hint)
    {
        var heading = new DockPanel();
        var glyph = Ui.Icon(icon, 16);
        glyph.Foreground = (Brush)Application.Current.FindResource("Accent");
        glyph.Margin = new Thickness(0, 0, 8, 0);
        heading.Children.Add(glyph);
        var text = Ui.Label(label);
        text.Margin = new Thickness(0);
        heading.Children.Add(text);
        value.FontSize = 20;
        hint.FontSize = 13;
        hint.Margin = new Thickness(0, 4, 0, 0);
        hint.FontWeight = FontWeights.Normal;
        hint.Foreground = (Brush)Application.Current.FindResource("Muted");
        var card = Ui.Card(Ui.Stack(heading, value, hint), new Thickness(16));
        if (col != 3) card.Margin = new Thickness(0, 0, 12, 0);
        Ui.Row(g, card, 0, col);
    }
    async Task Run(Func<Task> action, string prefix)
    {
        try { IsEnabled = false; await action(); }
        catch (Exception e) { host.Toast(prefix + "：" + e.Message, true); }
        finally { IsEnabled = true; host.RefreshState(); }
    }
    public void Refresh() => Sync();
    public void Sync()
    {
        var r = host.Current;
        var p = host.Server;
        bool live = r != null;
        state.Text = live ? (r!.Solo ? "本地测图" : "运行中") : host.Busy ? "处理中" : p == null ? "未配置" : "已停止";
        state.Foreground = (Brush)Application.Current.FindResource(live ? "Accent" : "Muted");
        map.Text = live ? (host.ActiveMap.Length > 0 ? host.ActiveMap : r!.Map) : p?.Values.Map ?? "–";
        map.ToolTip = map.Text;
        mode.Text = r?.Solo == true ? "单人 · 本地 VPK" : (live ? "当前" : "启动") + (string.IsNullOrEmpty(r?.Workshop ?? p?.Values.Workshop) ? " · 本地地图" : " · 创意工坊");
        players.Text = $"{(live ? host.Humans.ToString() : "–")} / {r?.Capacity ?? p?.Values.Capacity ?? 0}";
        playerHint.Text = live ? $"另有 {host.Bots} 个机器人" : "玩家 / 人数上限";
        version.Text = p == null ? "请先在工具设置中选择服务器项目。" : $"CS2  {p.Version}    ·    Build {p.Build}";
        uptime.Text = live ? $"{(int)host.Uptime.TotalHours:00}:{host.Uptime:mm\\:ss}" : "等待启动";
        resources.Text = live ? $"{host.CpuPercent:0.0}%" : "–";
        usage.Text = live ? $"{host.MemoryBytes / 1048576.0:N0} MB" : "专服进程占用";
        var target = p?.Values.Address is "0.0.0.0" ? "127.0.0.1" : p?.Values.Address;
        address.Text = live ? $"{r!.Host}:{r.Port}" : p == null ? "–" : $"{target}:{p.Values.Port}";
        address.FontSize = 20;
        name.Text = p?.Values.Name ?? "尚未选择服务器";
        name.ToolTip = name.Text;
        detail.Text = live ? (r!.Error.Length > 0 ? "启动异常，请查看实时日志。" : $"PID {r.Pid}  ·  {r.Connect}") : host.Busy ? "正在启动或恢复文件，请稍候。" : "启动前可在服务器设置中更改参数。";
        start.IsEnabled = !live && !host.Busy && p != null;
        copy.IsEnabled = stop.IsEnabled = restart.IsEnabled = live;
    }
}
