using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;

namespace ZePanel;

internal sealed record Session(int Pid, DateTime Started, string Map, string Project, string Address, int Port,
    int Capacity, string Log, string Workshop, string Error)
{
    public bool Solo => Project.Length != 0;
    public string Host => Address is "0.0.0.0" or "::" ? "127.0.0.1" : Address;
    public string Connect => $"connect {Host}:{Port}";
}

internal static class Runtime
{
    public static Process? Find(Profile p) => Find(p.Exe);
    public static Process? Find(string exe)
    {
        Process? found = null;
        foreach (var proc in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)))
        {
            try
            {
                if (found == null && !proc.HasExited && string.Equals(proc.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase))
                    found = proc;
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            if (proc != found) proc.Dispose();
        }
        return found;
    }
    public static Session? Current(Profile p)
    {
        using var proc = Find(p);
        if (proc == null || !File.Exists(p.LastRun)) return null;
        try
        {
            var j = Files.Read(p.LastRun);
            var recorded = DateTimeOffset.Parse(j["StartedAt"]!.ToString()).LocalDateTime;
            if (j["ProcessId"]!.GetValue<int>() != proc.Id || (recorded - proc.StartTime).Duration().TotalMinutes > 2) return null;
            return new(proc.Id, proc.StartTime, j["Map"]!.ToString(), j["SoloProject"]?.ToString() ?? "",
                j["BindAddress"]!.ToString(), j["Port"]!.GetValue<int>(), j["MaxPlayers"]?.GetValue<int>() ?? p.Values.Capacity,
                j["ConsoleLog"]!.ToString(), j["WorkshopId"]?.ToString() ?? "", j["StartupError"]?.ToString() ?? "");
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidOperationException or FormatException or NullReferenceException or System.ComponentModel.Win32Exception) { return null; }
    }
    public static bool Launching(Profile p)
    {
        foreach (var name in new[] { "zepanel-launch.lock", "zepanel-solo.lock" })
        {
            var path = Path.Combine(p.Home, name);
            if (!File.Exists(path)) continue;
            try { using var f = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); }
            catch (IOException) { return true; }
        }
        return false;
    }
    public static string LaunchError(Profile p, string fallback)
    {
        var line = new Tail().Read(p.LaunchLog).LastOrDefault(s => s.Contains("Error: ", StringComparison.Ordinal));
        if (line == null) return fallback;
        var reason = p.Redact(line[(line.IndexOf("Error: ", StringComparison.Ordinal) + 7)..]);
        if (reason.Contains("Different file already exists", StringComparison.Ordinal))
            return "存在同名不同内容的文件，未覆盖。请先备份并移走冲突文件：" + reason.Split("not overwritten: ")[^1].TrimEnd('"');
        if (reason.Contains("pending:", StringComparison.Ordinal))
            return "部分文件仍被占用。退出 CS2 后重新单人启动以恢复：" + reason;
        return reason;
    }
    public static Process Start(Profile profile, Preferences prefs, LocalMap? solo = null)
    {
        profile.EnsureCurrent();
        var p = profile;
        using var proc = Find(p);
        if (proc != null || Launching(p)) throw new InvalidOperationException("专服已启动，或仍在处理上次运行。");
        if (!File.ReadAllText(p.Launcher).Contains("$SoloAddon")) throw new IOException("请按 README 安装 compat 中的兼容启动脚本。");
        var ports = IPGlobalProperties.GetIPGlobalProperties();
        if (ports.GetActiveUdpListeners().Concat(ports.GetActiveTcpListeners()).Any(x => x.Port == p.Values.Port))
            throw new IOException($"端口 {p.Values.Port} 正被占用，请检查其他服务或更改端口。");
        string launcher = Path.Combine(AppContext.BaseDirectory, @"tools\Launch.ps1");
        if (!File.Exists(launcher)) throw new IOException("找不到面板 tools\\Launch.ps1。");
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            WorkingDirectory = p.Home,
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };
        psi.Environment.Remove("PSModulePath");
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", launcher, "-InstallHome", p.Home })
            psi.ArgumentList.Add(arg);
        if (solo != null)
        {
            string compiled = Files.CleanPath(prefs.Compiled);
            if (!solo.Ready || !File.Exists(solo.Package) ||
                !string.Equals(solo.Package, Path.Combine(compiled, solo.Project, "maps", solo.Name + ".vpk"), StringComparison.OrdinalIgnoreCase))
                throw new IOException("找不到该项目的已编译 VPK，请刷新地图列表。");
            foreach (var arg in new[] { "-CompiledRoot", compiled, "-Project", solo.Project, "-Map", solo.Name })
                psi.ArgumentList.Add(arg);
        }
        else
        {
            if (File.Exists(Path.Combine(p.Home, SoloClient.Journal)))
                throw new IOException("上次测图的临时文件尚未恢复。请先退出 CS2，重新单人启动或按 README 执行恢复。");
            Profile.Validate(p.Values);
        }
        return Process.Start(psi) ?? throw new IOException("启动失败。");
    }
    public static async Task Stop(Profile p, Session run)
    {
        if (Current(p)?.Pid != run.Pid) throw new IOException("运行记录已变更，请刷新后再试。");
        using var process = Process.GetProcessById(run.Pid);
        try { await Command(p, run, "quit"); }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException)
        {
            if (!process.HasExited && !process.WaitForExit(1500)) throw;
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            while (Launching(p)) await Task.Delay(200, timeout.Token);
            if (run.Solo && File.Exists(Path.Combine(p.Home, SoloClient.Journal)))
                throw new IOException(LaunchError(p, "专服已退出，但测图文件尚未恢复，请查看实时日志。"));
        }
        catch (OperationCanceledException) { throw new IOException("仍在退出或恢复文件，请查看日志。未强制结束进程。"); }
    }
    public static async Task<string> Command(Profile p, Session run, string command)
    {
        var current = Current(p);
        if (current?.Pid != run.Pid || current.Port != run.Port || current.Started != run.Started ||
            current.Host != run.Host || !IPAddress.TryParse(run.Host, out var host) || !Profile.IsLocal(host))
            throw new IOException("当前会话与本机服务器不匹配。");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var ct = timeout.Token;
        using var client = new TcpClient { NoDelay = true };
        await client.ConnectAsync(host, run.Port, ct);
        using var stream = client.GetStream();
        async Task Send(int id, int type, string payload)
        {
            var packet = new byte[14 + Encoding.UTF8.GetByteCount(payload)];
            BitConverter.TryWriteBytes(packet.AsSpan(0), packet.Length - 4);
            BitConverter.TryWriteBytes(packet.AsSpan(4), id);
            BitConverter.TryWriteBytes(packet.AsSpan(8), type);
            Encoding.UTF8.GetBytes(payload, packet.AsSpan(12));
            await stream.WriteAsync(packet, ct);
        }
        async Task<(int id, int type, byte[] body)> Read()
        {
            var header = new byte[4];
            await stream.ReadExactlyAsync(header, ct);
            int size = BitConverter.ToInt32(header);
            if (size is < 10 or > 4194304) throw new IOException("RCON 响应长度异常。");
            var packet = new byte[size];
            await stream.ReadExactlyAsync(packet, ct);
            return (BitConverter.ToInt32(packet), BitConverter.ToInt32(packet, 4), packet[8..^2]);
        }
        await Send(1, 3, p.Password);
        for (int i = 0; ; i++)
        {
            var reply = await Read();
            if (reply.id == 1 && reply.type == 2) break;
            if (reply.id == -1 || i >= 4) throw new IOException("本机 RCON 认证失败，请检查服务器配置。");
        }
        await Send(2, 2, command);
        using var text = new MemoryStream();
        for (int i = 0; i < 64; i++)
        {
            var reply = await Read();
            if (reply.id != 2) continue;
            text.Write(reply.body);
            if (command == "quit") break;
            if (!stream.DataAvailable) await Task.Delay(95, ct);
            if (!stream.DataAvailable || text.Length > 2_000_000) break;
        }
        return Encoding.UTF8.GetString(text.ToArray());
    }
    public static async Task<(string Map, int Humans, int Bots)> Status(Profile profile, Session run)
    {
        var response = await Command(profile, run, "status");
        var map = Regex.Match(response, @"\[1:\s+([^\s|]+)\s+\|\s+main lump").Groups[1].Value;
        var match = Regex.Match(response, @"players\s*:\s*(\d+)\s+humans?,\s*(\d+)\s+bots?", RegexOptions.IgnoreCase);
        if (!match.Success) throw new IOException("等待服务器状态。");
        return (map, int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value));
    }
}
