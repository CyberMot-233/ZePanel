using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZePanel;

public partial class MainWindow : Window
{
    internal Preferences Prefs { get; }
    internal Profile? Server { get; private set; }
    internal Session? Current { get; private set; }
    internal readonly Dictionary<string, Page> Pages = [];
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(850) };
    DateTime lastStatus = DateTime.MinValue;
    bool polling;
    internal bool Busy { get; private set; }
    internal int Humans { get; private set; }
    internal int Bots { get; private set; }
    internal string ActiveMap { get; private set; } = "";
    internal TimeSpan Uptime { get; private set; }
    internal double CpuPercent { get; private set; }
    internal long MemoryBytes { get; private set; }
    int? lastProcessId;
    TimeSpan lastCpu;
    DateTime lastCpuAt;
    string selectedKey = "overview";

    public MainWindow() : this(Preferences.Load()) { }
    internal MainWindow(Preferences prefs)
    {
        InitializeComponent();
        Prefs = prefs;
        timer.Tick += async (_, _) => { RefreshState(); await PollStatus(); };
        Loaded += (_, _) =>
        {
            try { UseProfile(new Profile(Prefs.Home)); ShowPage("overview"); }
            catch (Exception e) { ShowPage("tools"); Toast(e.Message, true); }
            timer.Start();
        };
        Closed += (_, _) => timer.Stop();
        ContentFrame.Navigated += (_, _) => { while (ContentFrame.CanGoBack) ContentFrame.RemoveBackEntry(); };
    }

    internal void UseProfile(Profile profile)
    {
        Server = profile;
        Toast($"CS2 {profile.Version} · {profile.Build}");
        RefreshState();
    }
    internal void RefreshState()
    {
        if (Server == null) return;
        var previous = Current;
        try
        {
            Current = Runtime.Current(Server);
            Busy = Current == null && Runtime.Launching(Server);
        }
        catch (Exception e) { Toast(e.Message, true); return; }
        if (Current?.Pid != previous?.Pid || Current?.Started != previous?.Started)
        {
            lastProcessId = null;
            lastStatus = DateTime.MinValue;
            Humans = Bots = 0;
            MemoryBytes = 0;
            CpuPercent = 0;
            ActiveMap = "";
            if (previous != null && Current == null) Toast("服务器已退出，可在实时日志查看退出记录。");
        }
        Uptime = Current == null ? TimeSpan.Zero : DateTime.Now - Current.Started;
        bool live = Current != null;
        StateText.Text = live ? (Current!.Solo ? "本地测图运行中" : "服务器运行中") : Busy ? "正在处理" : "已停止";
        StateDot.Fill = (Brush)FindResource(live ? "Accent" : "Muted");
        StateBadge.Background = (Brush)FindResource(live ? "Mint" : "Soft");
        if (Pages.GetValueOrDefault("overview") is OverviewPage overview) overview.Sync();
        if (Pages.GetValueOrDefault("maps") is MapPage maps) maps.Sync();
        if (selectedKey == "logs" && Pages.GetValueOrDefault("logs") is LogPage logs) logs.Sync();
    }
    async Task PollStatus()
    {
        if (polling || Server == null || Current == null || DateTime.UtcNow - lastStatus < TimeSpan.FromSeconds(2)) return;
        polling = true;
        lastStatus = DateTime.UtcNow;
        var current = Current;
        var server = Server;
        try
        {
            var status = await Runtime.Status(server, current);
            if (Current?.Pid != current.Pid || Current.Started != current.Started || Server != server) return;
            Humans = status.Humans;
            Bots = status.Bots;
            ActiveMap = status.Map;
            using var process = Process.GetProcessById(current.Pid);
            var now = DateTime.UtcNow;
            var cpu = process.TotalProcessorTime;
            if (lastProcessId == current.Pid && (now - lastCpuAt).TotalMilliseconds > 1)
                CpuPercent = Math.Clamp((cpu - lastCpu).TotalMilliseconds / (now - lastCpuAt).TotalMilliseconds / Environment.ProcessorCount * 100, 0, 100);
            MemoryBytes = process.WorkingSet64;
            lastProcessId = current.Pid;
            lastCpu = cpu;
            lastCpuAt = now;
        }
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or OperationCanceledException
            or ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            if (Current?.Pid == current.Pid) Toast("等待服务器 RCON 状态…");
        }
        finally { polling = false; }
    }
    internal async Task Start(LocalMap? local = null)
    {
        if (Server == null) throw new IOException("请先在工具设置中选择服务器目录。");
        if (Busy) throw new IOException("服务器正在启动或恢复文件，请稍候。");
        var profile = Server;
        using var launcher = Runtime.Start(profile, Prefs, local);
        Busy = true;
        Toast(local == null ? "正在启动专服…" : $"正在准备客户端和专服资源：{local.Name}");
        try
        {
            // Check the wrapper, not just Process.Start: staging can fail before cs2.exe exists.
            while (Current == null && !launcher.HasExited)
            {
                await Task.Delay(350);
                RefreshState();
            }
            if (launcher.HasExited && launcher.ExitCode != 0)
                throw new IOException(Runtime.LaunchError(profile, $"启动脚本退出（{launcher.ExitCode}），请查看实时日志。"));
            if (Current != null) Toast("已启动服务器进程，正在加载地图。");
        }
        finally { RefreshState(); }
    }
    internal async Task Stop()
    {
        if (Server == null || Current == null) return;
        await Runtime.Stop(Server, Current);
        RefreshState();
        Toast("服务器已正常停止。");
    }
    internal async Task Restart()
    {
        if (Current == null) throw new IOException("当前没有运行中的服务器。");
        var session = Current;
        var profile = Server;
        LocalMap? map = session.Solo ? LocalMap.Scan(Prefs).FirstOrDefault(x => x.Ready &&
            string.Equals(x.Key, session.Project + "/" + session.Map, StringComparison.OrdinalIgnoreCase))
            ?? throw new IOException("找不到原测图项目，已保留当前服务。请检查编译目录。") : null;
        profile!.EnsureCurrent();
        await Stop();
        if (Server != profile) throw new IOException("服务器项目已切换，已取消重启。");
        await Start(map);
    }
    internal void ShowPage(string key)
    {
        if (!Pages.TryGetValue(key, out var page))
        {
            page = key switch
            {
                "overview" => new OverviewPage(this),
                "settings" => new SettingsPage(this),
                "admins" => new AdminPage(this),
                "maps" => new MapPage(this),
                "logs" => new LogPage(this),
                _ => new ToolsPage(this)
            };
            Pages[key] = page;
        }
        selectedKey = key;
        ContentFrame.Content = page;
        (page as IRefreshable)?.Refresh();
        PageTitle.Text = key switch { "overview" => "服务器概览", "settings" => "服务器设置", "admins" => "管理员权限", "maps" => "本地测图", "logs" => "实时日志", _ => "工具设置" };
        PageDescription.Text = key switch { "overview" => "管理 ZE 练习服，查看当前地图和资源占用", "settings" => "开服前设置地图、网络和回合规则", "admins" => "按 SteamID64 管理三套插件的权限配置", "maps" => "从 Hammer 项目运行已编译地图，无需发布到创意工坊", "logs" => "查看控制台、插件和面板启动记录", _ => "选择 ZePractice 项目与客户端地图目录" };
        foreach (var (button, selected) in new[] { (OverviewNav, key == "overview"), (SettingsNav, key == "settings"), (AdminNav, key == "admins"), (MapNav, key == "maps"), (LogNav, key == "logs"), (ToolsNav, key == "tools") })
        {
            button.Background = selected ? (Brush)FindResource("Mint") : Brushes.Transparent;
            button.Foreground = (Brush)FindResource(selected ? "Accent" : "Muted");
            button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }
    void OverviewNav_Click(object s, RoutedEventArgs e) => ShowPage("overview");
    void SettingsNav_Click(object s, RoutedEventArgs e) => ShowPage("settings");
    void AdminNav_Click(object s, RoutedEventArgs e) => ShowPage("admins");
    void MapNav_Click(object s, RoutedEventArgs e) => ShowPage("maps");
    void LogNav_Click(object s, RoutedEventArgs e) => ShowPage("logs");
    void ToolsNav_Click(object s, RoutedEventArgs e) => ShowPage("tools");
    void Refresh_Click(object s, RoutedEventArgs e)
    {
        try
        {
            if (selectedKey != "tools" || Server != null) UseProfile(new Profile(Prefs.Home));
            (Pages.GetValueOrDefault(selectedKey) as IRefreshable)?.Refresh();
        }
        catch (Exception ex) { Toast(ex.Message, true); }
    }
    internal void Toast(string text, bool error = false)
    {
        text = Server?.Redact(text) ?? text;
        VersionText.ToolTip = text;
        VersionText.Text = text.Length > 58 ? text[..58] + "…" : text;
        VersionText.Foreground = (Brush)FindResource(error ? "Danger" : "Muted");
    }
}
internal interface IRefreshable { void Refresh(); }
