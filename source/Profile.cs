global using System.IO;
global using System.Text;
global using System.Text.Json;
global using System.Text.Json.Nodes;
global using System.Text.RegularExpressions;
global using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text.Encodings.Web;

namespace ZePanel;

internal static class Files
{
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public static string Data => Path.Combine(AppContext.BaseDirectory, "data");
    public static string Backup => Path.Combine(Data, "backups");
    public static JsonObject Parse(string text) => JsonNode.Parse(text, null, new JsonDocumentOptions
    { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, AllowDuplicateProperties = false })!.AsObject();
    public static JsonObject Read(string path) => Parse(File.ReadAllText(path));
    public static string Format(JsonNode node) => node.ToJsonString(Json) + Environment.NewLine;
    public static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    public static string Digest(string path) => Hash(File.ReadAllBytes(path));
    public static void Atomic(string path, byte[] contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, contents);
            for (int i = 0; ; i++)
            {
                try { File.Move(temp, path, true); break; }
                catch (IOException) when (i < 5) { Thread.Sleep(80); }
                catch (IOException e) { throw new IOException($"无法写入 {Path.GetFileName(path)}：{e.Message}", e); }
            }
        }
        finally { File.Delete(temp); }
    }
    public static void Save(string path, string text) => Atomic(path, Encoding.UTF8.GetBytes(text));
    public static void Apply(string kind, params (string path, string digest, string text)[] changes)
    {
        var dir = Path.Combine(Backup, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{kind}-{Guid.NewGuid():N}");
        var old = changes.Select(c => File.ReadAllBytes(c.path)).ToArray();
        for (int i = 0; i < changes.Length; i++)
            if (Hash(old[i]) != changes[i].digest) throw new IOException("配置已被外部修改，请刷新后再试。");
        Directory.CreateDirectory(dir);
        for (int i = 0; i < changes.Length; i++)
            File.WriteAllBytes(Path.Combine(dir, Path.GetFileName(changes[i].path)), old[i]);
        int done = 0;
        try
        {
            foreach (var c in changes)
            {
                if (Digest(c.path) != c.digest) throw new IOException("写入时检测到其他修改，已中止。");
                Save(c.path, c.text);
                done++;
            }
        }
        catch
        {
            for (int i = done - 1; i >= 0; i--) Atomic(changes[i].path, old[i]);
            throw;
        }
    }
    public static string CleanPath(string path)
    {
        path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        if (!Path.IsPathFullyQualified(path) || !Directory.Exists(path)) throw new IOException("文件夹不存在，请输入完整路径。");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }
    public static void OpenFolder(string path)
    {
        var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        psi.ArgumentList.Add(CleanPath(path));
        Process.Start(psi);
    }
}

internal sealed class Preferences
{
    const string Steam = @"D:\steam\steamapps\common\Counter-Strike Global Offensive\";
    public string Home { get; set; } = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\ZePractice"));
    public string Content { get; set; } = Steam + @"content\csgo_addons";
    public string Compiled { get; set; } = Steam + @"game\csgo_addons";
    public bool Follow { get; set; } = true;
    public string LastMap { get; set; } = "";
    static string FilePath => Path.Combine(Files.Data, "preferences.json");
    public static Preferences Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FilePath)) ?? new() : new(); }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return new(); }
    }
    public void Save() => Files.Save(FilePath, JsonSerializer.Serialize(this, Files.Json));
}

internal sealed record Setup(string Name, int Capacity, string Address, int Port, string Map, string Workshop,
    int Minutes, int Rounds, int RoundMinutes, int Bots, bool Lan, bool AutoBhop);

internal sealed class Profile
{
    public readonly string Home, Game, Diagnostics, Settings, Config, Launcher, Exe, Password, Version, Build;
    public string LastRun => Path.Combine(Home, "last-run.json");
    public string ConsoleLog => Path.Combine(Game, @"bin\win64\ze-practice-console.log");
    public string CssRoot => Path.Combine(Game, @"csgo\addons\counterstrikesharp");
    public string PluginLog => Path.Combine(CssRoot, "logs", $"log-all{DateTime.Today:yyyyMMdd}.txt");
    public string LaunchLog => Path.Combine(Home, "zepanel-launch.log");
    public readonly Setup Values;
    readonly string cfg, cfgHash, jsonHash;
    readonly JsonObject settings;
    public const string MapPattern = @"\A[a-zA-Z0-9_][a-zA-Z0-9_-]{0,127}\z";

    public Profile(string root)
    {
        Home = Files.CleanPath(root);
        Settings = Path.Combine(Home, "server-settings.json");
        if (!File.Exists(Settings)) throw new IOException("请选择包含 server-settings.json 的 ZePractice 目录。");
        jsonHash = Files.Digest(Settings);
        settings = Files.Read(Settings);
        string Required(string key) => settings[key]?.ToString() is { Length: > 0 } value
            ? value : throw new InvalidDataException($"server-settings.json 缺少 {key}。");
        Game = Files.CleanPath(Required("GameRoot"));
        Diagnostics = Required("DiagnosticsRoot");
        Password = settings["RconPassword"]?.ToString() ?? "";
        Config = Path.Combine(Game, @"csgo\cfg\ze-practice\server.cfg");
        Launcher = Path.Combine(Home, @"tools\Start-ZePractice.ps1");
        Exe = Path.Combine(Game, @"bin\win64\cs2.exe");
        if (!File.Exists(Launcher) || !File.Exists(Exe) || !File.Exists(Config))
            throw new IOException("启动脚本、cs2.exe 或练习服配置不完整。");
        var steam = File.ReadAllText(Path.Combine(Game, @"csgo\steam.inf"));
        Version = Regex.Match(steam, @"(?m)^PatchVersion=([\d.]+)").Groups[1].Value;
        Build = Regex.Match(steam, @"(?m)^ServerVersion=(\d+)").Groups[1].Value;
        cfgHash = Files.Digest(Config);
        cfg = File.ReadAllText(Config);
        string Get(string key, string other = "0") => Cvar(key).Matches(cfg).LastOrDefault()?.Groups["v"].Value.Trim('"') ?? other;
        int Int(string key, int other = 0) => int.TryParse(Get(key, ""), out int n) ? n : other;
        Values = new(Get("hostname", "ZE Practice"), int.Parse(settings["MaxPlayers"]?.ToString() ?? "64"),
            Required("BindAddress"), int.Parse(Required("Port")), Required("StartupMap"),
            settings["StartupWorkshopId"]?.ToString() ?? "", Int("mp_timelimit"), Int("mp_maxrounds"), Int("mp_roundtime", 60),
            Int("bot_quota"), Int("sv_lan") == 1, Int("sv_autobunnyhopping") == 1);
    }
    static Regex Cvar(string key) => new("^(?<k>[ \\t]*" + key + "[ \\t]+)(?<v>\"[^\"\\r\\n]*\"|[^\\s;]+)",
        RegexOptions.IgnoreCase | RegexOptions.Multiline);
    public static void Validate(Setup s)
    {
        if (string.IsNullOrWhiteSpace(s.Name) || Encoding.UTF8.GetByteCount(s.Name) > 120 ||
            s.Name.Any(c => char.IsControl(c) || c is '"' or ';' or '\\'))
            throw new ArgumentException("服务器名需为 1 到 120 个 UTF-8 字节，不能含双引号、反斜杠、分号或控制符。");
        if (!Regex.IsMatch(s.Map, MapPattern)) throw new ArgumentException("地图名只能使用英文字母、数字、下划线和连字符。");
        if (s.Workshop.Length > 0 && (!Regex.IsMatch(s.Workshop, "^[1-9][0-9]{0,19}$") || !ulong.TryParse(s.Workshop, out _)))
            throw new ArgumentException("工坊 ID 需要正整数，本地常规地图请留空。");
        if (!IPAddress.TryParse(s.Address, out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
            ip.ToString() != s.Address || !IsLocal(ip))
            throw new ArgumentException("绑定地址需为本机 IPv4、127.0.0.1 或 0.0.0.0。");
        if (s.Port is < 1024 or > 65535) throw new ArgumentException("端口范围：1024 到 65535。");
        if (s.Capacity is < 1 or > 64) throw new ArgumentException("人数范围：1 到 64。");
        if (s.Bots < 0 || s.Bots > s.Capacity) throw new ArgumentException("机器人数量不能超过人数限制。");
        if (s.Minutes is < 0 or > 1440 || s.Rounds is < 0 or > 999 || s.RoundMinutes is < 1 or > 60)
            throw new ArgumentException("地图时长 0 到 1440 分钟，回合上限 0 到 999，单回合 1 到 60 分钟。");
    }
    public static bool IsLocal(IPAddress address) => address.Equals(IPAddress.Any) || IPAddress.IsLoopback(address) ||
        NetworkInterface.GetAllNetworkInterfaces().Any(n => n.GetIPProperties().UnicastAddresses.Any(a => a.Address.Equals(address)));
    public void EnsureCurrent()
    {
        if (Files.Digest(Settings) != jsonHash || Files.Digest(Config) != cfgHash)
            throw new IOException("配置已被外部修改，请刷新后再试。");
    }
    public Profile Save(Setup s)
    {
        Validate(s);
        using var process = Runtime.Find(this);
        if (process != null || Runtime.Launching(this)) throw new InvalidOperationException("请先停服再保存启动参数。");
        if (Values.Map != s.Map && s.Workshop.Length != 0 && s.Workshop == Values.Workshop)
            throw new ArgumentException("地图名已改，但工坊 ID 没变。请同步修改 ID 或清空以使用本地图。");
        var json = settings.DeepClone().AsObject();
        json["StartupMap"] = s.Map;
        json["StartupWorkshopId"] = s.Workshop;
        json["Port"] = s.Port;
        json["BindAddress"] = s.Address;
        json["MaxPlayers"] = s.Capacity;
        var text = cfg;
        void Set(string key, object value)
        {
            var regex = Cvar(key);
            if (regex.IsMatch(text)) text = regex.Replace(text, m => m.Groups["k"].Value + value);
            else text += $"{Environment.NewLine}{key} {value}{Environment.NewLine}";
        }
        Set("hostname", $"\"{s.Name}\"");
        Set("sv_lan", s.Lan ? 1 : 0);
        Set("sv_autobunnyhopping", s.AutoBhop ? 1 : 0);
        Set("mp_timelimit", s.Minutes);
        Set("mp_maxrounds", s.Rounds);
        if (s.RoundMinutes != Values.RoundMinutes)
            foreach (var key in new[] { "mp_roundtime", "mp_roundtime_defuse", "mp_roundtime_hostage" }) Set(key, s.RoundMinutes);
        Set("bot_quota", s.Bots);
        Files.Apply("server", (Settings, jsonHash, Files.Format(json)), (Config, cfgHash, text));
        return new(Home);
    }
    public string Redact(string message)
    {
        if (Regex.IsMatch(message, @"(?i)password|sv_setsteamaccount|[a-z_]*token[""'\s:=]|api[_-]?key[""'\s:=]|authorization:"))
            return "已隐藏含敏感设置的日志行";
        return Password.Length == 0 ? message : message.Replace(Password, "***", StringComparison.Ordinal);
    }
}

internal sealed record LocalMap(string Project, string Name, string Source, string Package, long Bytes, DateTime Built, DateTime Edited, bool HeaderValid)
{
    public string Key => Project + "/" + Name;
    public bool ValidName => Regex.IsMatch(Project, Profile.MapPattern) && Regex.IsMatch(Name, Profile.MapPattern);
    public bool Ready => ValidName && HeaderValid;
    public bool Stale => Ready && Built < Edited;
    public string State => !ValidName ? "名称不支持" : !Ready ? (Bytes > 0 ? "请重新编译" : "待编译") : Stale ? "源文件较新" : "已编译";
    public string Size => !Ready ? "–" : $"{Bytes / 1048576.0:N1} MB";
    public string Stamp => Ready ? Built.ToString("MM-dd HH:mm") : "–";
    static bool ValidHeader(FileInfo file)
    {
        if (!file.Exists || file.Length < 13) return false;
        try
        {
            using var reader = new BinaryReader(file.OpenRead());
            if (reader.ReadUInt32() != 0x55AA1234) return false;
            int header = reader.ReadUInt32() switch { 1 => 12, 2 => 28, _ => 0 };
            uint tree = reader.ReadUInt32();
            return header != 0 && tree > 0 && tree <= reader.BaseStream.Length - header;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }
    public static List<LocalMap> Scan(Preferences p)
    {
        string content = Files.CleanPath(p.Content), compiled = Files.CleanPath(p.Compiled);
        var result = new List<LocalMap>();
        IEnumerable<string> Names(string root, string pattern) => Directory.Exists(root)
            ? Directory.EnumerateFiles(root, pattern).Select(f => Path.GetFileNameWithoutExtension(f)!) : [];
        foreach (var dir in Directory.EnumerateDirectories(content))
        {
            var project = Path.GetFileName(dir);
            if (project is "addon_template" or "toolsbak" or "workshop_items") continue;
            string src = Path.Combine(dir, "maps"), dst = Path.Combine(compiled, project, "maps");
            foreach (var name in Names(src, "*.vmap").Union(Names(dst, "*.vpk"), StringComparer.OrdinalIgnoreCase))
            {
                if (Regex.IsMatch(name, @"(?i)(?:_skybox(?:_\w+)?|_sky|_prefab|_dir|_\d{3})$") && !File.Exists(Path.Combine(src, name + ".vmap"))) continue;
                if (Regex.IsMatch(name, @"(?i)(?:_skybox(?:_\w+)?|_sky|_prefab)$")) continue;
                var vmap = new FileInfo(Path.Combine(src, name + ".vmap"));
                var vpk = new FileInfo(Path.Combine(dst, name + ".vpk"));
                result.Add(new(project, name, vmap.FullName, vpk.FullName, vpk.Exists ? vpk.Length : 0, vpk.LastWriteTime, vmap.LastWriteTime, ValidHeader(vpk)));
            }
        }
        return result.OrderByDescending(m => m.Ready).ThenByDescending(m => m.Built).ThenBy(m => m.Key).ToList();
    }
}
