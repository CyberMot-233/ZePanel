using Microsoft.Win32;

namespace ZePanel;

internal static class SoloClient
{
    public const string Journal = "zepanel-solo.links";
    static readonly StringComparer Same = StringComparer.OrdinalIgnoreCase;

    // A server process alone does not mean that the client has the right map.
    // Read just the header, not the thousands of file records, on UI refresh.
    public static bool Ready(Profile profile, Session run, string compiled)
    {
        if (!run.Solo || run.Address != "127.0.0.1" || run.Port is < 1024 or > 65535 ||
            !Regex.IsMatch(run.Map, Profile.MapPattern) || !Regex.IsMatch(run.Project, Profile.MapPattern)) return false;
        try
        {
            var root = Files.CleanPath(compiled);
            var client = Path.GetDirectoryName(root);
            if (client == null || !Same.Equals(Path.GetFileName(root), "csgo_addons") || Same.Equals(client, profile.Game))
                return false;
            using var reader = File.OpenText(Path.Combine(profile.Home, Journal));
            var record = reader.ReadLine()?.Split('\t');
            if (record is not { Length: 5 } || !Regex.IsMatch(record[0], @"\Azepanel_[0-9a-f]{32}\z") ||
                !Same.Equals(record[1], run.Map) || !Same.Equals(record[2], run.Project) ||
                !Same.Equals(record[3], client) || !Same.Equals(record[4], profile.Game)) return false;
            var package = Path.Combine("csgo", "maps", run.Map + ".vpk");
            var local = new FileInfo(Path.Combine(client, package));
            var remote = new FileInfo(Path.Combine(profile.Game, package));
            return File.Exists(Path.Combine(client, @"bin\win64\cs2.exe")) &&
                local.Exists && remote.Exists && local.Length > 0 && local.Length == remote.Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    public static ProcessStartInfo LaunchInfo(string steam, Session run)
    {
        if (!run.Solo || run.Address != "127.0.0.1" || run.Port is < 1024 or > 65535)
            throw new IOException("测图客户端仅能连接本机单人测试服。");
        // This mode applies to one Steam launch only. Do not change the user's launch options.
        var start = new ProcessStartInfo(steam) { UseShellExecute = false };
        foreach (var arg in new[] { "-applaunch", "730", "-insecure", "+connect", $"127.0.0.1:{run.Port}" })
            start.ArgumentList.Add(arg);
        return start;
    }

    public static void Start(Profile profile, Session run, string compiled)
    {
        var current = Runtime.Current(profile);
        if (current == null || current.Pid != run.Pid || current.Started != run.Started ||
            current.Port != run.Port || current.Map != run.Map || current.Project != run.Project ||
            !Ready(profile, current, compiled))
            throw new IOException("测图会话已变更或双端地图不完整，请重新单人启动。");
        var processes = Process.GetProcessesByName("cs2");
        try
        {
            if (processes.Any(p => p.Id != current.Pid && !p.HasExited))
                throw new IOException("CS2 已运行。若已用 -insecure 启动，请复制连接命令；否则先正常退出客户端，再点「启动测图客户端」。");
        }
        finally { foreach (var p in processes) p.Dispose(); }
        var path = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamExe", null) as string;
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            !Same.Equals(Path.GetFileName(path), "steam.exe") || !File.Exists(path))
            throw new IOException("未找到 Steam，请先启动并登录 Steam。");
        var steam = Path.GetFullPath(path);
        using var running = Runtime.Find(steam);
        if (running == null) throw new IOException("请先启动并登录 Steam。");
        using var launch = Process.Start(LaunchInfo(steam, current)) ?? throw new IOException("无法启动 Steam。");
    }
}
