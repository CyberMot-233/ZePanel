// Compiled by Windows PowerShell 5.1 (C# 5). No dependency on the lifetime of the UI.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace ZePanel
{
    public static class SoloFiles
    {
        const string JournalName = "zepanel-solo.links";
        static readonly Regex Name = new Regex(@"\A[a-zA-Z0-9_][a-zA-Z0-9_-]{0,127}\z");
        static readonly Regex Asset = new Regex(
            @"\A(?:maps|materials|models|sounds|soundevents|particles|panorama|scripts|resource|lighting|postprocess)\\.+\.[a-z0-9_]+_c\z",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly StringComparer Same = StringComparer.OrdinalIgnoreCase;

        [StructLayout(LayoutKind.Sequential)]
        struct FileInfoNative
        {
            public uint Attributes, CreatedLow, CreatedHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
            public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInfoNative info);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CreateHardLink(string path, string source, IntPtr reserved);

        // A pathname or a content hash alone cannot identify a link after a user replaces it.
        static string Identity(string path)
        {
            Plain(path);
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                FileInfoNative info;
                if (!GetFileInformationByHandle(stream.SafeFileHandle, out info)) throw new Win32Exception();
                return string.Format("{0:X8}{1:X8}{2:X8}", info.Volume, info.IndexHigh, info.IndexLow);
            }
        }

        static void Plain(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Refusing linked path: " + path);
        }

        static string Root(string path) { return Path.GetFullPath(path).TrimEnd('\\'); }
        public static string Client(string compiled, string server)
        {
            string root = Root(compiled);
            string game = Path.GetDirectoryName(root);
            if (!Same.Equals(Path.GetFileName(root), "csgo_addons") || string.IsNullOrEmpty(game) ||
                Same.Equals(game, Root(server)) || !File.Exists(Path.Combine(game, @"bin\win64\cs2.exe")) ||
                !File.Exists(Path.Combine(game, @"csgo\gameinfo.gi")))
                throw new IOException("Select the Steam client's game\\csgo_addons folder, separate from the server.");
            Plain(root);
            foreach (var dir in new[] { game, Root(server) })
            {
                Plain(dir);
                Plain(Path.Combine(dir, "csgo"));
                Plain(Path.Combine(dir, @"csgo\maps"));
            }
            return game;
        }

        static bool MapFile(string relative, string map)
        {
            return Regex.IsMatch(relative, @"\Amaps\\" + Regex.Escape(map) + @"(?:_sky(?:box[\w-]*)?)?\.vpk\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        static bool Allowed(string relative, string map)
        {
            if (relative.IndexOfAny(new[] { '/', ':', '\t', '\r', '\n' }) >= 0) return false;
            foreach (var part in relative.Split('\\'))
                if (part.Length == 0 || part.EndsWith(".") || part.EndsWith(" ")) return false;
            return MapFile(relative, map) || Asset.IsMatch(relative);
        }

        static string Digest(string file)
        {
            using (var hash = SHA256.Create())
            using (var stream = File.OpenRead(file))
                return BitConverter.ToString(hash.ComputeHash(stream));
        }

        // Walk down from the verified csgo root. Never traverse a junction in an asset subtree.
        static string Target(string game, string relative, HashSet<string> missing)
        {
            string dir = Path.Combine(game, "csgo");
            string[] parts = relative.Split('\\');
            for (int i = 0; i < parts.Length - 1; i++)
            {
                dir = Path.Combine(dir, parts[i]);
                if (Directory.Exists(dir)) Plain(dir);
                else if (File.Exists(dir)) throw new IOException("Asset folder blocked by a file: " + dir);
                else if (missing != null) missing.Add(dir);
            }
            string path = Path.Combine(dir, parts[parts.Length - 1]);
            if (File.Exists(path) || Directory.Exists(path)) Plain(path);
            return path;
        }

        public static string Prepare(string home, string server, string compiled, string project, string map, string tag)
        {
            if (!Name.IsMatch(project) || !Name.IsMatch(map) || !Regex.IsMatch(tag, @"\Azepanel_[0-9a-f]{32}\z"))
                throw new ArgumentException("Invalid solo session.");
            string client = Client(compiled, server);
            server = Root(server);
            string stage = Path.Combine(server, "csgo_addons", tag);
            string source = Path.Combine(Root(compiled), project);
            Plain(source);
            Plain(stage);
            string journal = Path.Combine(home, JournalName);
            var plan = new List<string> { string.Join("\t", tag, map, project, client, server) };
            var links = new List<Tuple<string, string, string, string>>();
            var dirs = new HashSet<string>(Same);
            int reused = 0;
            bool main = false;
            foreach (var file in Directory.EnumerateFiles(stage, "*", SearchOption.AllDirectories))
            {
                string relative = file.Substring(stage.Length + 1);
                if (!Allowed(relative, map)) continue;
                bool package = MapFile(relative, map);
                if (Same.Equals(relative, @"maps\" + map + ".vpk")) main = true;
                string original = Path.Combine(source, relative);
                if (new FileInfo(original).Length != new FileInfo(file).Length || (package && Digest(original) != Digest(file)))
                    throw new IOException("Map changed during staging. Stop compiling and retry: " + relative);
                foreach (bool local in new[] { true, false })
                {
                    string game = local ? client : server;
                    string from = local ? original : file;
                    string dest = Target(game, relative, dirs);
                    string id = Identity(from);
                    string old = "", prior = "-";
                    if (Directory.Exists(dest)) throw new IOException("Asset path is a directory: " + dest);
                    if (package && Directory.GetFiles(Path.GetDirectoryName(dest), Path.GetFileName(dest) + ".zepanel_*.bak").Length != 0)
                        throw new IOException("Restore the previous map backup first: " + dest);
                    if (File.Exists(dest))
                    {
                        prior = Identity(dest);
                        if (prior == id || Digest(dest) == Digest(from)) { reused++; continue; }
                        if (local || !package) throw new IOException("Different file already exists; not overwritten: " + dest);
                        old = dest + "." + tag + ".bak";
                    }
                    links.Add(Tuple.Create(from, dest, id, old));
                    plan.Add(string.Join("\t", local ? "C" : "S", relative, id, prior));
                }
            }
            if (!main) throw new IOException("Missing staged main VPK.");
            foreach (var dir in dirs) plan.Add("D\t" + dir);
            // Publish the entire recovery plan before touching either installation.
            string pending = journal + "." + tag + ".tmp";
            try
            {
                File.WriteAllLines(pending, plan, new UTF8Encoding(false));
                File.Move(pending, journal);
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
            foreach (var dir in dirs) Directory.CreateDirectory(dir);
            foreach (var link in links)
            {
                if (link.Item4.Length != 0) File.Move(link.Item2, link.Item4);
                if (!CreateHardLink(link.Item2, link.Item1, IntPtr.Zero))
                    throw new IOException("Could not create temporary link: " + link.Item2, new Win32Exception());
                if (Identity(link.Item2) != link.Item3) throw new IOException("Source changed: " + link.Item1);
            }
            return "Client + server ready: " + links.Count + " temporary links, " + reused + " reused. Client: " +
                Path.Combine(client, "csgo", "maps", map + ".vpk");
        }

        public static string Restore(string home, string server, string compiled, string expectedTag)
        {
            string journal = Path.Combine(home, JournalName);
            if (!File.Exists(journal)) return "";
            Plain(journal);
            var lines = File.ReadAllLines(journal);
            if (lines.Length == 0) throw new IOException("Empty solo file record: " + journal);
            var header = lines[0].Split('\t');
            string client = Client(compiled, server);
            server = Root(server);
            if (header.Length != 5 || !Regex.IsMatch(header[0], @"\Azepanel_[0-9a-f]{32}\z") ||
                !Name.IsMatch(header[1]) || !Name.IsMatch(header[2]) || !Same.Equals(header[3], client) ||
                !Same.Equals(header[4], server) || (expectedTag.Length != 0 && expectedTag != header[0]))
                throw new IOException("Wrong solo session or client folder. Check " + journal);
            var dirs = new HashSet<string>(Same);
            var empty = new List<string>();
            var errors = new List<string>();
            var records = new List<string[]>();
            // Reject a corrupted journal before removing even the first link.
            for (int i = 1; i < lines.Length; i++)
            {
                var fields = lines[i].Split('\t');
                if (fields.Length == 2 && fields[0] == "D") { empty.Add(fields[1]); continue; }
                if (fields.Length != 4 || (fields[0] != "C" && fields[0] != "S") || !Allowed(fields[1], header[1]) ||
                    !Regex.IsMatch(fields[2], @"\A[0-9A-F]{24}\z") ||
                    (fields[3] != "-" && (fields[0] != "S" || !MapFile(fields[1], header[1]) ||
                     !Regex.IsMatch(fields[3], @"\A[0-9A-F]{24}\z"))))
                    throw new IOException("Invalid solo file record: " + journal);
                records.Add(fields);
            }
            foreach (var fields in records)
            {
                string game = fields[0] == "C" ? client : server;
                try
                {
                    string dest = Target(game, fields[1], null);
                    for (string dir = Path.GetDirectoryName(dest); !Same.Equals(dir, Path.Combine(game, "csgo")); dir = Path.GetDirectoryName(dir))
                        dirs.Add(dir);
                    if (File.Exists(dest) && Identity(dest) == fields[2]) File.Delete(dest);
                    if (fields[3] == "-") continue;
                    string backup = dest + "." + header[0] + ".bak";
                    if (File.Exists(backup) && Identity(backup) == fields[3] && !File.Exists(dest)) File.Move(backup, dest);
                    if (!File.Exists(dest) || Identity(dest) != fields[3]) throw new IOException("Check map backup: " + backup);
                }
                catch (Exception e) { errors.Add(fields[1] + ": " + e.Message); }
            }
            empty.Sort((a, b) => b.Length.CompareTo(a.Length));
            foreach (string dir in empty)
            {
                if (!dirs.Contains(dir) || !Directory.Exists(dir)) continue;
                try { Plain(dir); Directory.Delete(dir, false); }
                catch (IOException) { /* Never remove unrelated files added during the session. */ }
            }
            if (errors.Count != 0) throw new IOException("Close CS2 and retry solo recovery. " + errors.Count + " pending: " + errors[0]);
            File.Delete(journal);
            return header[0];
        }
    }
}
