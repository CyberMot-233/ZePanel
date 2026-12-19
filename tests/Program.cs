using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ZePanel;
using ZePractice;

// A temporary installation with synthetic records. No server, network access or real IDs are needed.
static class Program
{
    static int passed;
    static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException("FAIL " + name);
        Console.WriteLine("PASS " + name);
        passed++;
    }
    static void Throws<T>(Action action, string name) where T : Exception
    {
        try { action(); }
        catch (T) { Check(true, name); return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name + " for " + name);
    }
    static IEnumerable<T> Descendants<T>(DependencyObject obj) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(obj); i++)
        {
            var child = VisualTreeHelper.GetChild(obj, i);
            if (child is T value) yield return value;
            foreach (var item in Descendants<T>(child)) yield return item;
        }
    }
    static void Pump(Window w)
    {
        w.UpdateLayout();
        w.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        w.UpdateLayout();
    }
    static void Render(Window w, string dir, string name)
    {
        var root = (FrameworkElement)w.Content;
        var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
        {
            var rect = new Rect(new Point(0, 0), root.RenderSize);
            dc.DrawRectangle(Brushes.White, null, rect);
            dc.DrawRectangle(new VisualBrush(root) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = rect }, null, rect);
        }
        bmp.Render(drawing);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        Directory.CreateDirectory(dir);
        using var stream = File.Create(Path.Combine(dir, name + ".png"));
        encoder.Save(stream);
    }
    [STAThread]
    static int Main(string[] args)
    {
        var root = Directory.CreateTempSubdirectory("ZePanel-Checks-");
        try
        {
            var screenshotDir = args.Length == 2 && args[0] == "--screenshots" ? args[1] :
                args.Length == 0 ? null : throw new ArgumentException("Use --screenshots <directory> to export UI previews.");
            Run(root.FullName, screenshotDir);
            Console.WriteLine($"Passed {passed} checks.");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally
        {
            if (root.Parent?.FullName == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) && root.Name.StartsWith("ZePanel-Checks-", StringComparison.Ordinal))
                root.Delete(true);
        }
    }
    static void Run(string root, string? screenshots)
    {
        string Under(string path) => Path.Combine(root, path);
        string Write(string path, string text)
        {
            string file = Under(path);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
            return file;
        }
        var prefs = new Preferences { Home = Under("ZePractice"), Content = Under("content"), Compiled = Under("compiled"), LastMap = "coast/ze_lighthouse" };
        string fixturePassword = Guid.NewGuid().ToString("N");
        Write(@"ZePractice\server-settings.json", JsonSerializer.Serialize(new
        {
            GameRoot = Under("game"),
            DiagnosticsRoot = Under("logs"),
            BindAddress = "127.0.0.1",
            Port = 27015,
            StartupMap = "ze_lighthouse",
            StartupWorkshopId = "",
            RconPassword = fixturePassword
        }));
        Write(@"ZePractice\tools\Start-ZePractice.ps1", "# Offline fixture");
        Write(@"game\csgo\cfg\ze-practice\server.cfg", "hostname \"ZE Workshop\"\nmp_roundtime 15\nsv_lan 1\nsv_autobunnyhopping 1\n");
        Write(@"game\bin\win64\cs2.exe", "");
        Write(@"game\csgo\steam.inf", "PatchVersion=1.0.0.0\nServerVersion=1000\n");
        const string css = @"game\csgo\addons\counterstrikesharp\";
        var adminsPath = Write(css + @"configs\admins.json", "{}");
        Write(@"game\csgo\addons\cs2fixes\configs\admins.jsonc", "{\n// keep this comment\n\"Admins\":{}\n}");
        Write(css + @"plugins\ZePractice\data\permissions.json", PermissionPolicy.DefaultJson);
        const ulong steamBase = 76561197960265728UL;
        string owner = (steamBase + uint.MaxValue).ToString(), id = (steamBase + uint.MaxValue - 1).ToString();
        Write(css + @"configs\plugins\ZePractice\ZePractice.json", JsonSerializer.Serialize(new { OwnerSteamIds = new[] { owner } }));
        var server = new Profile(prefs.Home);
        Check(server.Values.Capacity == 64, "legacy capacity");
        Throws<ArgumentException>(() => Profile.Validate(server.Values with { Capacity = 65 }), "capacity bounds");
        Throws<ArgumentException>(() => Profile.Validate(server.Values with { Name = "a;b" }), "reject unsafe hostname");
        Throws<ArgumentException>(() => Profile.Validate(server.Values with { Map = "../bad" }), "reject path traversal");
        File.AppendAllText(server.Config, "// external edit\n");
        Throws<IOException>(() => server.Save(server.Values), "preserve external CFG edits");
        server = new Profile(prefs.Home);
        server = server.Save(server.Values with { Capacity = 32, Name = "灯塔计划 · ZE 练习服" });
        Check(server.Values.Capacity == 32 && server.Values.Name == "灯塔计划 · ZE 练习服", "UTF-8 profile round trip");
        var admins = new Admins(server);
        Throws<ArgumentException>(() => admins.Change(owner, "", null, 0, true), "owner protection");
        Throws<ArgumentException>(() => admins.Change("123", "", Admins.Levels[0], 0, false), "invalid ID");
        for (int i = 0; i < 3; i++)
        {
            var level = Admins.Levels[i];
            admins.Change(id, "示例管理员", level, level.Immunity, i > 0);
            admins = new Admins(server);
            Check(admins.Rows.Single(x => x.Id == id).Level == level.Label, "three-plugin role: " + level.Label);
        }
        var before = File.ReadAllText(adminsPath);
        File.WriteAllText(adminsPath, before.Replace("\"identity\"", "\"groups\": [\"extra\"], \"identity\""));
        Throws<IOException>(() => admins.Change(id, "", null, 0, true), "external admin edit");
        Throws<ArgumentException>(() => new Admins(server).Change(id, "", null, 0, true), "custom group protection");
        File.WriteAllText(adminsPath, before);
        new Admins(server).Change(id, "", null, 0, true);
        Check(new Admins(server).Rows.Single().Owner, "remove only selected admin");
        Check(server.Redact("value=" + fixturePassword) == "value=***" && !server.Redact("rcon_password test").Contains("test"), "redaction");
        foreach (var (project, map, built) in new[]{("coast","ze_lighthouse",true),("coast","ze_tide",false),("harbor","ze_shipyard",true),
            ("foundry","ze_furnace",false),("forest","ze_pines",false),("garden","ze_greenhouse",false),("coast","ze_lighthouse_skybox",true)})
        {
            var file = Write($@"content\{project}\maps\{map}.vmap", "demo");
            File.SetLastWriteTime(file, new DateTime(2026, 6, 20, 9, 45, 0));
            if (!built) continue;
            var package = Write($@"compiled\{project}\maps\{map}.vpk", "");
            using (var writer = new BinaryWriter(File.OpenWrite(package)))
            {
                writer.Write(0x55AA1234);
                writer.Write(2);
                writer.Write(1);
                writer.BaseStream.SetLength((project == "coast" ? 4 : 2) * 1024 * 1024);
            }
            File.SetLastWriteTime(package, new DateTime(2026, 6, 20, 10, project == "coast" ? 34 : 15, 0));
        }
        Write(@"compiled\harbor\maps\ze_bridge.vpk", new string('x', 128));
        var maps = LocalMap.Scan(prefs);
        Check(maps.Count == 7 && maps.Count(x => x.Ready) == 2 && maps.All(x => !x.Stale), "Hammer pairing and skybox exclusion");
        Check(!maps.Single(x => x.Name == "ze_bridge").Ready, "invalid VPK blocked");
        var logFile = Write(@"ZePractice\zepanel-launch.log", "");
        var session = new Session(1, DateTime.Now, "ze_lighthouse", "coast", "127.0.0.1", 27069, 1, logFile, "", "");
        var client = Under(@"Steam Library\game");
        var compiled = Directory.CreateDirectory(Path.Combine(client, "csgo_addons")).FullName;
        Write(@"Steam Library\game\bin\win64\cs2.exe", "");
        var tag = "zepanel_" + Guid.NewGuid().ToString("N");
        var journal = Write(@"ZePractice\zepanel-solo.links", $"{tag}\t{session.Map}\t{session.Project}\t{client}\t{server.Game}\n");
        Write(@"game\csgo\maps\ze_lighthouse.vpk", "sample");
        Check(!SoloClient.Ready(server, session, compiled), "server-only VPK is not ready");
        Write(@"Steam Library\game\csgo\maps\ze_lighthouse.vpk", "sample");
        Check(SoloClient.Ready(server, session, compiled), "matching client and server session");
        Check(!SoloClient.Ready(server, session with { Project = "other" }, compiled), "unrelated project cannot reuse session");
        Check(!SoloClient.Ready(server, session with { Address = "0.0.0.0" }, compiled), "solo client requires explicit loopback");
        File.Delete(journal);
        Check(!SoloClient.Ready(server, session, compiled), "stale VPK without deployment journal");
        var steam = Under(@"Steam Library\steam.exe");
        var launch = SoloClient.LaunchInfo(steam, session);
        Check(!launch.UseShellExecute && launch.FileName == steam &&
            launch.ArgumentList.SequenceEqual(new[] { "-applaunch", "730", "-insecure", "+connect", "127.0.0.1:27069" }),
            "one-shot Steam launch with configured loopback port");
        Throws<IOException>(() => SoloClient.LaunchInfo(steam, session with { Project = "" }), "ordinary server never launches solo client");
        Throws<IOException>(() => SoloClient.LaunchInfo(steam, session with { Address = "192.0.2.1" }), "reject remote address");
        Throws<IOException>(() => SoloClient.LaunchInfo(steam, session with { Port = 65536 }), "reject bad solo port");
        Check(LogEntry.Create(server, "控制台", "Disconnect client: NETWORK_DISCONNECT_CLIENT_NO_MAP").Severity == 2 &&
            LogEntry.Create(server, "控制台", "NETWORK_DISCONNECT_DISCONNECT_BY_USER").Severity == 0, "missing map, not ordinary disconnect, is an error");
        File.WriteAllText(logFile, "12/19 11:00:00 Error: Different file already exists; not overwritten: maps\\ze_lighthouse.vpk\n");
        Check(Runtime.LaunchError(server, "").Contains("未覆盖") && Runtime.LaunchError(server, "").Contains("ze_lighthouse.vpk"),
            "startup error identifies conflicting map");
        File.WriteAllText(logFile, "12/19 11:00:00 Error: " + fixturePassword + "\n");
        Check(Runtime.LaunchError(server, "") == "***", "redact launcher details");
        var tail = new Tail();
        var utf8 = Encoding.UTF8.GetBytes("测图\n");
        File.WriteAllBytes(logFile, utf8[..2]);
        Check(!tail.Read(logFile).Any(), "partial UTF-8 codepoint");
        using (var append = File.Open(logFile, FileMode.Append)) append.Write(utf8.AsSpan(2));
        Check(tail.Read(logFile).Single() == "测图" && !tail.Read(logFile).Any(), "incremental UTF-8 tail");
        File.WriteAllText(logFile, "ok\n");
        Check(tail.Read(logFile).Single() == "ok", "log truncation");
        var lines = Enumerable.Range(0, 160).Select(i => $"12:00:{i % 60:00} 资源加载 · {i}");
        File.WriteAllLines(logFile, lines);
        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var window = new MainWindow(prefs) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000, ShowInTaskbar = false, ShowActivated = false };
        window.Show();
        Pump(window);
        Check(window.Server != null && window.Icon != null && window.Pages.ContainsKey("overview"), "window, resources and icon");
        foreach (var key in new[] { "overview", "settings", "tools", "admins", "maps", "logs" })
        {
            window.ShowPage(key);
            Pump(window);
            Check(window.Pages[key].ActualHeight > 100 && window.Pages[key].ActualWidth > 500, "WPF layout: " + key);
            if (screenshots != null && key is "overview" or "settings" or "maps") Render(window, screenshots, key);
        }
        var soloButton = Descendants<Button>(window.Pages["overview"]).Single(b => b.Content is StackPanel s &&
            s.Children.OfType<TextBlock>().Any(t => t.Text == "启动测图客户端"));
        Check(soloButton.Visibility == Visibility.Collapsed && !soloButton.IsEnabled, "no solo client action when stopped");
        var page = (LogPage)window.Pages["logs"];
        var list = Descendants<ListBox>(page).Single();
        var view = list.ItemsSource;
        var follow = Descendants<CheckBox>(page).Single();
        var scroll = Descendants<ScrollViewer>(list).First();
        follow.IsChecked = false;
        scroll.ScrollToVerticalOffset(350);
        Pump(window);
        var start = scroll.VerticalOffset;
        File.AppendAllText(logFile, "12:04:01 Error: demo\n12:04:02 Warning: demo\n");
        page.Sync(); Pump(window);
        Check(ReferenceEquals(view, list.ItemsSource) && list.Items.Count == 162 && start > 0 && Math.Abs(scroll.VerticalOffset - start) < 1, "reading position with follow off");
        Check(!Preferences.Load().Follow, "follow preference persisted");
        follow.IsChecked = true;
        File.AppendAllText(logFile, "12:04:03 Ready\n");
        page.Sync(); Pump(window);
        Check(scroll.VerticalOffset > start && scroll.ScrollableHeight - scroll.VerticalOffset < 3, "follow new messages");
        Descendants<ComboBox>(page).Single().SelectedIndex = 2;
        Check(list.Items.Count == 1 && list.Items[0] is LogEntry { Severity: 2 }, "error-only filter");
        var folder = new FolderDialog('"' + prefs.Compiled + '"') { Owner = window };
        Check(folder.Icon != null, "folder icon");
        folder.Close();
        window.Close();
        app.Shutdown();
    }
}
