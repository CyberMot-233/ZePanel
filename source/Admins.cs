using ZePractice;

namespace ZePanel;

internal sealed record AdminLevel(string Label, string Role, string Native, string[] Css, int Immunity);
internal sealed record AdminRow(string Id, string Name, string Level, string Roles, string Native, string Css, int Immunity, bool Owner);
internal sealed class Admins
{
    public static readonly AdminLevel[] Levels =
    [
        new("协管", "moderator", "bcfj", ["@css/generic","@css/kick","@css/slay","@css/chat"], 10),
        new("管理员", "admin", "bcdefgjk", ["@css/generic","@css/kick","@css/ban","@css/unban","@css/slay","@css/changemap","@css/chat","@css/vote"], 50),
        new("超级管理员", "admin", "z", ["@css/root"], 90)
    ];
    readonly Profile profile;
    readonly string cssFile, nativeFile, roleFile, ownerFile;
    readonly string[] originals, hashes;
    readonly JsonObject css, native, roles;
    readonly HashSet<string> owners;
    public readonly List<AdminRow> Rows = [];
    public readonly bool RootBypass;
    public readonly string[] RoleNames;
    static string[] Strings(JsonNode? n) => n?.AsArray().Select(x => x!.ToString()).ToArray() ?? [];
    static string Canonical(string value)
    {
        var match = Regex.Match(value, @"^STEAM_[01]:([01]):([0-9]+)$", RegexOptions.IgnoreCase);
        if (match.Success && uint.TryParse(match.Groups[2].Value, out var n))
            return (76561197960265728UL + n * 2UL + uint.Parse(match.Groups[1].Value)).ToString();
        match = Regex.Match(value, @"^\[U:1:(\d+)\]$");
        if (match.Success && uint.TryParse(match.Groups[1].Value, out var m)) return (76561197960265728UL + m).ToString();
        return value;
    }
    public Admins(Profile p)
    {
        profile = p;
        cssFile = Path.Combine(p.CssRoot, @"configs\admins.json");
        nativeFile = Path.Combine(p.Game, @"csgo\addons\cs2fixes\configs\admins.jsonc");
        roleFile = Path.Combine(p.CssRoot, @"plugins\ZePractice\data\permissions.json");
        ownerFile = Path.Combine(p.CssRoot, @"configs\plugins\ZePractice\ZePractice.json");
        string[] paths = [cssFile, nativeFile, roleFile, ownerFile];
        hashes = paths.Select(Files.Digest).ToArray();
        originals = paths.Select(File.ReadAllText).ToArray();
        css = Files.Parse(originals[0]);
        native = Files.Parse(originals[1])["Admins"]!.AsObject();
        roles = Files.Parse(originals[2]);
        var policy = PermissionPolicy.Parse(originals[2]);
        RootBypass = policy.CssRootBypass;
        owners = Strings(Files.Parse(originals[3])["OwnerSteamIds"]).ToHashSet();
        RoleNames = roles["Roles"]!.AsObject().Select(k => k.Key).ToArray();
        var users = roles["Users"]?.AsObject() ?? new();
        var byId = css.ToLookup(k => Canonical(k.Value!["identity"]!.ToString()));
        foreach (var id in owners.Concat(byId.Select(x => x.Key)).Concat(native.Select(k => k.Key)).Concat(users.Select(k => k.Key)).Distinct())
        {
            if (byId[id].Count() > 1) throw new InvalidDataException("CSS 管理员存在重复 SteamID，请先合并。");
            var c = byId[id].FirstOrDefault();
            var f = native[id];
            var z = Strings(users[id]);
            var cs = Strings(c.Value?["flags"]);
            string flags = f?["flags"]?.ToString() ?? "";
            bool owner = owners.Contains(id);
            bool custom = Strings(c.Value?["groups"]).Length != 0 || Strings(f?["groups"]).Length != 0 ||
                c.Value?["command_overrides"] != null || f?["command_overrides"] != null || z.Length != 1;
            string level = owner ? "服主" : custom ? "自定义" :
                Levels.FirstOrDefault(l => z[0] == l.Role && l.Native == flags && l.Css.ToHashSet().SetEquals(cs))?.Label ?? "自定义";
            Rows.Add(new(id, c.Key ?? f?["name"]?.ToString() ?? id, level, string.Join(", ", z),
                flags, string.Join(", ", cs), Math.Max(c.Value?["immunity"]?.GetValue<int>() ?? 0, f?["immunity"]?.GetValue<int>() ?? 0), owner));
        }
    }
    // Splice a single object member, leaving comments, other users and group definitions untouched.
    static string Patch(string text, string? container, string key, JsonNode? value)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        reader.Read();
        if (container != null)
        {
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                bool match = reader.ValueTextEquals(container);
                reader.Read();
                if (match) break;
                reader.Skip();
            }
        }
        if (reader.TokenType != JsonTokenType.StartObject) throw new InvalidDataException("未找到管理员对象。");
        var list = new List<(string name, int start, int val, int end)>();
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            var item = reader.GetString()!;
            int start = (int)reader.TokenStartIndex;
            reader.Read();
            int pos = (int)reader.TokenStartIndex;
            reader.Skip();
            list.Add((item, start, pos, (int)reader.BytesConsumed));
        }
        int close = (int)reader.TokenStartIndex;
        string Splice(int start, int end, string content) =>
            Encoding.UTF8.GetString(bytes.AsSpan(0, start)) + content + Encoding.UTF8.GetString(bytes.AsSpan(end));
        int index = list.FindIndex(x => x.name == key);
        string indent = container == null ? "  " : "    ";
        var json = value?.ToJsonString(Files.Json).Replace("\n", "\n" + indent);
        if (index < 0)
        {
            if (value == null) return text;
            int insert = list.Count > 0 ? list[0].start : close;
            return Splice(insert, insert, (list.Count == 0 ? "\n" + indent : "") + JsonSerializer.Serialize(key, Files.Json) + ": " + json +
                (list.Count > 0 ? ",\n" + indent : "\n" + indent[2..]));
        }
        var at = list[index];
        if (value != null) return Splice(at.val, at.end, json!);
        int next = index + 1 < list.Count ? list[index + 1].start : close;
        int Comma(int a, int b)
        {
            var x = Regex.Match(Encoding.UTF8.GetString(bytes.AsSpan(a, b - a)), @"\A(?:\s|//[^\n]*\n|/\*[\s\S]*?\*/)*,");
            return x.Success ? a + Encoding.UTF8.GetByteCount(x.Value) - 1 : -1;
        }
        int after = Comma(at.end, next);
        if (after >= 0) return Splice(at.start, after + 1, "");
        int before = index > 0 ? Comma(list[index - 1].end, at.start) : -1;
        return Splice(before < 0 ? at.start : before, at.end, "");
    }
    public void Change(string id, string name, AdminLevel? level, int immunity, bool editing)
    {
        profile.EnsureCurrent();
        if (!PermissionPolicy.IsSteamId64(id) || !ulong.TryParse(id, out ulong number) ||
            number <= 76561197960265728UL || number > 76561197960265728UL + uint.MaxValue)
            throw new ArgumentException("请填写有效的 17 位个人 SteamID64。");
        if (owners.Contains(id)) throw new ArgumentException("服主账号受保护。");
        if (editing != Rows.Any(r => r.Id == id)) throw new ArgumentException(editing ? "记录已不存在，请刷新。" : "此 SteamID 已存在，请编辑原记录。");
        if (editing && Rows.Single(r => r.Id == id).Level == "自定义")
            throw new ArgumentException("此账号使用自定义等级或标记，面板不会覆盖。请先在配置中整理为内置等级。");
        if (Files.Digest(ownerFile) != hashes[3]) throw new IOException("服主配置已变化，请刷新列表。");
        var old = css.FirstOrDefault(k => Canonical(k.Value!["identity"]!.ToString()) == id);
        var c = old.Value?.DeepClone().AsObject() ?? new();
        var f = native[id]?.DeepClone().AsObject() ?? new();
        if (level != null)
        {
            if (name.Length is < 1 or > 50 || name.Any(char.IsControl)) throw new ArgumentException("名称需为 1 到 50 个字符。");
            if (immunity is < 0 or > 1000000) throw new ArgumentException("豁免值范围：0 到 1000000。");
            if (!RoleNames.Contains(level.Role)) throw new ArgumentException($"ZePractice 不存在角色 {level.Role}。");
            if (css.Any(k => k.Key != old.Key && k.Key.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("管理员名称重复。");
            if (Strings(c["groups"]).Length != 0 || Strings(f["groups"]).Length != 0 || c["command_overrides"] != null)
                throw new ArgumentException("此人有额外组或命令覆盖，无法用普通等级替换，请单独编辑。");
            c["identity"] = id;
            c["flags"] = JsonSerializer.SerializeToNode(level.Css);
            c["immunity"] = immunity;
            f["name"] = name;
            f["flags"] = level.Native;
            f["immunity"] = immunity;
        }
        string cs = originals[0];
        if (old.Key != null && (level == null || name != old.Key)) cs = Patch(cs, null, old.Key, null);
        if (level != null) cs = Patch(cs, null, name, c);
        string fix = Patch(originals[1], "Admins", id, level == null ? null : f);
        string ze = roles["Users"] == null ? Patch(originals[2], null, "Users", new JsonObject()) : originals[2];
        ze = Patch(ze, "Users", id, level == null ? null : new JsonArray(level.Role));
        Files.Parse(cs);
        Files.Parse(fix);
        PermissionPolicy.Parse(ze);
        Files.Apply("admins", (cssFile, hashes[0], cs), (nativeFile, hashes[1], fix), (roleFile, hashes[2], ze));
    }
    public async Task Reload(Session run)
    {
        var reply = await Runtime.Command(profile, run, "css_admins_reload;css_admins_list;c_reload_admins;css_ze_permissions_reload");
        var list = Regex.Matches(reply, @"(?m)^\s*(\d{17}),\s*STEAM_\d:").Select(m => m.Groups[1].Value).ToHashSet();
        var loaded = Regex.Matches(reply, @"Loaded admin (\d{17})").Select(m => m.Groups[1].Value).ToHashSet();
        var expected = css.Select(k => Canonical(k.Value!["identity"]!.ToString())).ToHashSet();
        if (!list.SetEquals(expected) || !loaded.SetEquals(native.Select(x => x.Key)) ||
            !reply.Contains("Admins reloaded") || !reply.Contains("权限已重载") || reply.Contains("Unknown command"))
            throw new IOException("插件未全部确认重载，请检查管理员配置和日志。");
    }
}
