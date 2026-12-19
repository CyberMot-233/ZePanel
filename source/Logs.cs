namespace ZePanel;

internal sealed class Tail
{
    string path = "";
    long offset;
    DateTime created;
    readonly Decoder decoder = Encoding.UTF8.GetDecoder();
    string pending = "";
    public void Reset() { path = ""; offset = 0; pending = ""; decoder.Reset(); }
    public IEnumerable<string> Read(string file, bool skipHistory = false)
    {
        var lines = new List<string>();
        try
        {
            if (!File.Exists(file)) return lines;
            var time = File.GetCreationTimeUtc(file);
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file != path || stream.Length < offset || created != time)
            {
                Reset();
                path = file;
                created = time;
                offset = skipHistory ? stream.Length : Math.Max(0, stream.Length - 256 * 1024);
                if (offset > 0 && !skipHistory)
                {
                    stream.Position = offset;
                    while (stream.ReadByte() is int c && c != -1 && c != 10) { }
                    offset = stream.Position;
                }
            }
            if (offset >= stream.Length) return lines;
            stream.Position = offset;
            byte[] input = new byte[Math.Min(262144, stream.Length - offset)];
            int n = stream.Read(input);
            offset += n;
            var output = new char[n + 2];
            int written = decoder.GetChars(input, 0, n, output, 0);
            string[] split = (pending + new string(output, 0, written)).Split('\n');
            pending = split[^1].Length > 65536 ? "" : split[^1];
            for (int i = 0; i < split.Length - 1; i++)
            {
                string line = split[i].TrimEnd('\r');
                if (line.Length != 0) lines.Add(line);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return lines;
    }
}

internal sealed record LogEntry(string Time, string Channel, string Text, int Severity)
{
    static readonly Regex When = new(@"^(?:(?:\d\d/\d\d|\d{4}-\d\d-\d\d)\s+)?(\d\d:\d\d:\d\d)(?:\.\d+ [+-]\d\d:\d\d)?\s+");
    static readonly Regex Error = new(@"(?i)\b(?:error|err|fatal|exception|assertion failed|failed|crash|critical|fail|NETWORK_DISCONNECT_CLIENT_NO_MAP)\b|\w+Exception\b|错误|崩溃|异常|失败|未加载");
    static readonly Regex Warn = new(@"(?i)\b(?:warn|wrn|warning|missing|invalid|unknown command|unable to)\b|警告|缺失|超时");
    public static LogEntry Create(Profile p, string channel, string line)
    {
        string text = p.Redact(line).Replace("\0", "");
        var time = When.Match(text);
        if (time.Success) text = text[time.Length..];
        if (text.Contains("NETWORK_DISCONNECT_CLIENT_NO_MAP", StringComparison.OrdinalIgnoreCase))
            text = "客户端缺少地图，请核对客户端 maps 目录中的 VPK。 · " + text;
        if (text.Length > 8192) text = text[..8192] + "…";
        return new(time.Success ? time.Groups[1].Value : DateTime.Now.ToString("HH:mm:ss"), channel, text,
            Error.IsMatch(text) ? 2 : Warn.IsMatch(text) ? 1 : 0);
    }
    public string Color => Severity switch { 2 => "#FF928D", 1 => "#F6C570", _ => "#D5DEEB" };
    public string Label => Severity switch { 2 => "错误", 1 => "警告", _ => Channel };
    public override string ToString() => $"{Time} [{Channel}] {Text}";
}
