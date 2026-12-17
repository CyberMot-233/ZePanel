using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ZePanel;

internal sealed class SettingsPage : Page, IRefreshable
{
    readonly MainWindow host;
    readonly TextBox name = Ui.Input(), capacity = Ui.Input(), address = Ui.Input(), port = Ui.Input(),
        map = Ui.Input(), workshop = Ui.Input(), minutes = Ui.Input(), rounds = Ui.Input(), roundMin = Ui.Input(), bots = Ui.Input();
    readonly CheckBox lan = new() { Content = "仅局域网" }, bhop = new() { Content = "自动连跳" };
    readonly TextBlock status = Ui.Hint("");
    Profile? original;
    public SettingsPage(MainWindow h)
    {
        host = h;
        Background = Brushes.Transparent;
        var root = Ui.Grid(1, 2);
        root.VerticalAlignment = VerticalAlignment.Top;
        root.MaxHeight = 510;
        root.RowDefinitions[1].Height = new GridLength(58);
        var body = Ui.Grid(2);
        var general = Ui.Grid(2, 3);
        foreach (var row in general.RowDefinitions) row.Height = new GridLength(104);
        Add(general, 0, 0, "服务器名称", name, "连接时显示的名称");
        Add(general, 0, 1, "最大人数", capacity, "1–64 人");
        Add(general, 1, 0, "绑定地址", address, "0.0.0.0 监听全部网卡");
        Add(general, 1, 1, "端口", port, "1024–65535");
        Add(general, 2, 0, "启动地图", map, "地图文件名，不含扩展名");
        Add(general, 2, 1, "工坊 ID", workshop, "常规本地图请留空");
        var rules = Ui.Grid(2, 3);
        foreach (var row in rules.RowDefinitions) row.Height = new GridLength(104);
        Add(rules, 0, 0, "地图时长（分钟）", minutes, "0 表示不限制");
        Add(rules, 0, 1, "最大回合数", rounds, "0 表示不限制");
        Add(rules, 1, 0, "单回合时长", roundMin, "1–60 分钟");
        Add(rules, 1, 1, "机器人数量", bots, "不超过人数上限");
        Ui.Row(rules, lan, 2);
        Ui.Row(rules, bhop, 2, 1);
        general.Margin = rules.Margin = new Thickness(0, 22, 0, 0);
        var left = Ui.Card(Ui.Stack(Ui.Title("基础参数"), Ui.Hint("常规开服使用以下网络与地图设置。"), general));
        left.Margin = new Thickness(0, 0, 8, 0);
        Ui.Row(body, left, 0);
        var right = Ui.Card(Ui.Stack(Ui.Title("游戏规则"), Ui.Hint("单人测图会临时启用局域网模式并禁用机器人。"), rules));
        right.Margin = new Thickness(8, 0, 0, 0);
        Ui.Row(body, right, 0, 1);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body };
        Ui.Row(root, scroll, 0);
        var bar = new DockPanel();
        var save = Ui.Action("save", "保存设置", (_, _) => Save(), true);
        DockPanel.SetDock(save, Dock.Right);
        bar.Children.Add(save);
        bar.Children.Add(status);
        Ui.Row(root, bar, 1);
        Content = root;
    }
    static void Add(Grid grid, int row, int col, string title, TextBox input, string hint)
    {
        var field = Ui.Stack(Ui.Label(title), input, Ui.Hint(hint));
        field.Margin = new Thickness(col == 0 ? 0 : 8, 0, col == 0 ? 8 : 0, 0);
        Ui.Row(grid, field, row, col);
    }
    public void Refresh()
    {
        original = host.Server;
        IsEnabled = original != null;
        if (original == null) { status.Text = "请在工具设置中选择服务器项目。"; return; }
        var v = original.Values;
        name.Text = v.Name; capacity.Text = v.Capacity.ToString(); address.Text = v.Address; port.Text = v.Port.ToString();
        map.Text = v.Map; workshop.Text = v.Workshop; minutes.Text = v.Minutes.ToString(); rounds.Text = v.Rounds.ToString();
        roundMin.Text = v.RoundMinutes.ToString(); bots.Text = v.Bots.ToString(); lan.IsChecked = v.Lan; bhop.IsChecked = v.AutoBhop;
        status.Text = "请停服后保存。写入前将自动备份配置。";
    }
    void Save()
    {
        try
        {
            if (original == null || original != host.Server) throw new IOException("服务器已切换，请刷新后再保存。");
            int Number(TextBox field, string label) => int.TryParse(field.Text, out int n) ? n : throw new ArgumentException(label + "需要整数。");
            var setup = new Setup(name.Text.Trim(), Number(capacity, "最大人数"), address.Text.Trim(), Number(port, "端口"), map.Text.Trim(),
                workshop.Text.Trim(), Number(minutes, "地图时长"), Number(rounds, "最大回合数"), Number(roundMin, "单回合时长"),
                Number(bots, "机器人数量"), lan.IsChecked == true, bhop.IsChecked == true);
            host.UseProfile(original.Save(setup));
            Refresh();
            status.Text = "已备份并保存，下次开服生效。";
        }
        catch (Exception e) { status.Text = "保存失败：" + e.Message; host.Toast(status.Text, true); }
    }
}

internal sealed class ToolsPage : Page, IRefreshable
{
    readonly MainWindow host;
    readonly TextBox home = Ui.Input(), content = Ui.Input(), compiled = Ui.Input();
    readonly TextBlock status = Ui.Hint("");
    public ToolsPage(MainWindow h)
    {
        host = h;
        var paths = Ui.Grid(2, 3);
        paths.ColumnDefinitions[0].Width = new GridLength(145);
        paths.Margin = new Thickness(0, 15, 0, 14);
        foreach (var r in paths.RowDefinitions) r.Height = new GridLength(64);
        Ui.FolderBox(paths, 0, "服务器项目目录", home, (_, _) => Pick(home));
        Ui.FolderBox(paths, 1, "地图源目录", content, (_, _) => Pick(content));
        Ui.FolderBox(paths, 2, "地图编译目录", compiled, (_, _) => Pick(compiled));
        var actions = Ui.Actions(Ui.Action("folder-open", "打开备份目录", (_, _) =>
        {
            try { Directory.CreateDirectory(Files.Backup); Files.OpenFolder(Files.Backup); }
            catch (Exception e) { host.Toast(e.Message, true); }
        }), Ui.Action("save", "保存路径", (_, _) => Save(), true));
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        status.Margin = new Thickness(0, 16, 0, 0);
        var body = Ui.Stack(Ui.Title("项目与文件夹"), Ui.Hint("可以直接粘贴完整路径。切换项目只读取新服配置，不会把原服参数写到新服。"),
            paths, actions, status);
        var info = Ui.Card(Ui.Stack(Ui.Title("如何选择目录"),
            Ui.Hint("服务器：选择含 server-settings.json 和 tools 的 ZePractice 文件夹。"),
            Ui.Hint(@"地图源：客户端 content\csgo_addons。地图编译：同一客户端的 game\csgo_addons。"),
            Ui.Hint("只管理普通服务器时，可暂不设置地图路径。备份可能包含本机私密配置，请勿分享。")));
        info.Margin = new Thickness(0, 16, 0, 0);
        Content = new ScrollViewer { Content = Ui.Stack(Ui.Card(body), info), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }
    void Pick(TextBox field)
    {
        var dialog = new FolderDialog(field.Text) { Owner = host };
        if (dialog.ShowDialog() == true) field.Text = dialog.PathText;
    }
    public void Refresh()
    {
        home.Text = host.Prefs.Home;
        content.Text = host.Prefs.Content;
        compiled.Text = host.Prefs.Compiled;
        status.Text = host.Server == null ? "请先选择有效的 ZePractice 服务器项目。" : "";
    }
    void Save()
    {
        try
        {
            var profile = new Profile(home.Text);
            bool switching = host.Server != null && (!string.Equals(profile.Home, host.Server.Home, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(profile.Game, host.Server.Game, StringComparison.OrdinalIgnoreCase));
            if (switching && (host.Current != null || host.Busy)) throw new IOException("请先停止当前服务器，再切换项目。");
            string Optional(string value, string previous) => string.IsNullOrWhiteSpace(value) ? "" : value == previous ? previous : Files.CleanPath(value);
            var updated = new Preferences
            {
                Home = profile.Home,
                Content = Optional(content.Text, host.Prefs.Content),
                Compiled = Optional(compiled.Text, host.Prefs.Compiled),
                Follow = host.Prefs.Follow,
                LastMap = switching ? "" : host.Prefs.LastMap
            };
            updated.Save();
            host.Prefs.Home = updated.Home;
            host.Prefs.Content = updated.Content;
            host.Prefs.Compiled = updated.Compiled;
            host.Prefs.LastMap = updated.LastMap;
            host.UseProfile(profile);
            Refresh();
            status.Text = "路径已保存，已读取服务器配置。";
        }
        catch (Exception e) { status.Text = "保存失败：" + e.Message; host.Toast(status.Text, true); }
    }
}
