// Reading, understanding and writing the hosts file. No UI code here.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace HostsEditor
{
    // One line of the file. Lines that are not host entries are kept exactly as they are.
    public class HostLine : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        public string Raw;
        public bool IsEntry;
        public string[] Names = new string[0];
        public string Ip { get; private set; }
        public string Comment { get; private set; }
        public string Kind { get; private set; }

        bool enabled;
        public bool Enabled { get { return enabled; } }

        string warning = "";
        public string Warning
        {
            get { return warning; }
            set { if (warning != value) { warning = value; Raise("Warning"); } }
        }

        public string Hosts { get { return string.Join("  ", Names); } }

        public string KindLabel
        {
            get { return Kind == "Blocked" ? "Blocked" : Kind == "Local" ? "This PC" : ""; }
        }

        void Raise(string name)
        {
            PropertyChangedEventHandler h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }

        public void SetEnabled(bool on)
        {
            if (!IsEntry || on == enabled) return;
            Raw = on ? Raw.TrimStart(' ', '\t', '#') : "# " + Raw.TrimStart();
            enabled = on;
            Raise("Enabled");
        }

        public static HostLine Create(bool on, string ip, IEnumerable<string> names, string comment)
        {
            string s = (on ? "" : "# ") + ip.PadRight(15) + " " + string.Join(" ", names);
            comment = Regex.Replace(comment ?? "", @"\s+", " ").Trim();
            if (comment.Length > 0) s += "  # " + comment;
            return Parse(s);
        }

        public static HostLine Parse(string raw)
        {
            HostLine line = new HostLine();
            line.Raw = raw;
            line.Ip = "";
            line.Comment = "";
            line.Kind = "";

            string body = raw.Trim();
            bool on = !body.StartsWith("#");
            if (!on) body = body.TrimStart('#', ' ', '\t');

            string note = "";
            int hash = body.IndexOf('#');
            if (hash >= 0) { note = body.Substring(hash + 1).Trim(' ', '\t', '#'); body = body.Substring(0, hash); }

            string[] parts = body.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !Rules.IsIp(parts[0])) return line;
            string[] names = parts.Skip(1).ToArray();
            // A commented-out line only counts as an entry when every word is a valid name,
            // otherwise it is ordinary text. The two samples Microsoft ships are ignored too.
            if (!on && (!names.All(Rules.IsName) || parts[0] == "102.54.94.97" || parts[0] == "38.25.63.10")) return line;

            line.IsEntry = true;
            line.enabled = on;
            line.Ip = parts[0];
            line.Names = names;
            line.Comment = note;
            line.Kind = Rules.KindOf(parts[0]);
            return line;
        }
    }

    public static class Rules
    {
        static readonly Regex NameRx = new Regex(@"^(?=.{1,253}$)[a-z0-9_]([a-z0-9_-]{0,61}[a-z0-9_])?(\.[a-z0-9_]([a-z0-9_-]{0,61}[a-z0-9_])?)*\.?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static bool IsName(string s) { return NameRx.IsMatch(s); }

        public static bool IsIp(string s)
        {
            IPAddress a;
            if (!IPAddress.TryParse(s, out a)) return false;
            if (a.AddressFamily == AddressFamily.InterNetworkV6) return s.IndexOf('[') < 0;
            return s.Split('.').Length == 4; // "1" and "0x7f000001" also parse, but are not wanted
        }

        public static string KindOf(string ip)
        {
            IPAddress a;
            if (!IPAddress.TryParse(ip, out a)) return "Other";
            if (a.Equals(IPAddress.Any) || a.Equals(IPAddress.IPv6Any)) return "Blocked";
            return IPAddress.IsLoopback(a) ? "Local" : "Other";
        }

        // Turns what was typed or pasted into clean names. Returns an error message, or null.
        public static string ReadNames(string input, List<string> names)
        {
            foreach (string word in (input ?? "").Split(new char[] { ' ', '\t', '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string s = word;
                int scheme = s.IndexOf("://", StringComparison.Ordinal);
                if (scheme >= 0)
                {
                    Uri u;
                    if (!Uri.TryCreate(s, UriKind.Absolute, out u) || u.Host.Length == 0) return "\"" + word + "\" is not a valid link.";
                    s = u.Host;
                }
                int slash = s.IndexOf('/');
                if (slash > 0) s = s.Substring(0, slash);
                if (s.IndexOf('*') >= 0) return "The hosts file does not support wildcards (*). Add each name on its own.";
                if (Regex.IsMatch(s, @":\d+$")) return "The hosts file does not support ports. Remove the \"" + s.Substring(s.LastIndexOf(':')) + "\" part.";
                try { s = new IdnMapping().GetAscii(s); } catch (ArgumentException) { }
                s = s.ToLowerInvariant();
                if (IsIp(s) || !IsName(s)) return "\"" + word + "\" is not a valid host name.";
                if (!names.Contains(s)) names.Add(s);
            }
            return names.Count == 0 ? "Enter a host name, for example example.com." : null;
        }
    }

    public class HostsDocument
    {
        public List<HostLine> Lines = new List<HostLine>();

        public static string Normalize(string s) { return s.Replace("\r\n", "\n").Replace('\r', '\n'); }

        public static HostsDocument FromText(string text)
        {
            HostsDocument d = new HostsDocument();
            foreach (string l in Normalize(text).Split('\n')) d.Lines.Add(HostLine.Parse(l));
            return d;
        }

        public string ToText() { return string.Join("\n", Lines.Select(l => l.Raw)); }

        // Adds before the trailing blank lines, so the file still ends with a line break.
        public void Append(IEnumerable<HostLine> added)
        {
            int at = Lines.Count;
            while (at > 0 && Lines[at - 1].Raw.Trim().Length == 0) at--;
            Lines.InsertRange(at, added);
            if (Lines[Lines.Count - 1].Raw.Length > 0) Lines.Add(HostLine.Parse(""));
        }

        // Windows uses the first active line for a name, so later ones with another address do nothing.
        public void FindConflicts()
        {
            Dictionary<string, string> first = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (HostLine l in Lines)
            {
                if (!l.IsEntry) continue;
                string warn = "";
                if (l.Enabled)
                {
                    string family = l.Ip.IndexOf(':') >= 0 ? "6 " : "4 ";
                    foreach (string n in l.Names)
                    {
                        string ip;
                        if (!first.TryGetValue(family + n, out ip)) first[family + n] = l.Ip;
                        else if (!string.Equals(ip, l.Ip, StringComparison.OrdinalIgnoreCase))
                            warn = "Not used: an earlier line sends " + n + " to " + ip;
                    }
                }
                l.Warning = warn;
            }
        }
    }

    public class Backup
    {
        public string Path { get; set; }
        public string When { get; set; }
        public string Size { get; set; }
    }

    // Everything that touches the disk.
    public class HostsStore
    {
        const int KeepBackups = 30;
        public readonly string FilePath;
        public readonly string BackupFolder;
        Encoding encoding = new UTF8Encoding(false);
        string newLine = "\r\n";

        public HostsStore(string path, string dataFolder)
        {
            FilePath = path;
            BackupFolder = Path.Combine(dataFolder, "Backups");
        }

        public string Read()
        {
            if (!File.Exists(FilePath)) return "";
            string text = Decode(File.ReadAllBytes(FilePath), out encoding);
            newLine = text.IndexOf("\r\n", StringComparison.Ordinal) >= 0 || text.IndexOf('\n') < 0 ? "\r\n" : "\n";
            return HostsDocument.Normalize(text);
        }

        public static string ReadBackup(string path)
        {
            Encoding ignored;
            return HostsDocument.Normalize(Decode(File.ReadAllBytes(path), out ignored));
        }

        static string Decode(byte[] b, out Encoding enc)
        {
            enc = new UTF8Encoding(false);
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
            if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
            int skip = b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF ? 3 : 0;
            try { return new UTF8Encoding(false, true).GetString(b, skip, b.Length - skip); }
            catch (DecoderFallbackException) { enc = Encoding.Default; return enc.GetString(b); }
        }

        public void Write(string text)
        {
            byte[] bytes = encoding.GetBytes(text.Replace("\n", newLine));
            if (encoding.CodePage != 65001 && HostsDocument.Normalize(encoding.GetString(bytes)) != text)
            {
                encoding = new UTF8Encoding(false);
                bytes = encoding.GetBytes(text.Replace("\n", newLine));
            }

            bool existed = File.Exists(FilePath);
            FileAttributes attr = existed ? File.GetAttributes(FilePath) : FileAttributes.Normal;
            bool locked = (attr & (FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System)) != 0;
            // The backup comes first: if it can't be made, nothing is written.
            string backup = existed ? MakeBackup() : null;
            try
            {
                if (locked) File.SetAttributes(FilePath, FileAttributes.Normal);
                // Written in place (not replaced) so the file keeps its Windows permissions.
                File.WriteAllBytes(FilePath, bytes);
            }
            catch
            {
                DropUnneeded(backup);
                throw;
            }
            finally { if (locked) File.SetAttributes(FilePath, attr); }
            PruneBackups();
        }

        // After a failed save the backup is removed, but only if the hosts file is still intact.
        // If the write stopped halfway, the backup is the only good copy and stays.
        void DropUnneeded(string backup)
        {
            if (backup == null) return;
            try { if (File.ReadAllBytes(FilePath).SequenceEqual(File.ReadAllBytes(backup))) File.Delete(backup); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        string MakeBackup()
        {
            Directory.CreateDirectory(BackupFolder);
            string name = "hosts-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".txt";
            string path = Path.Combine(BackupFolder, name);
            File.WriteAllBytes(path, File.ReadAllBytes(FilePath));
            return path;
        }

        void PruneBackups()
        {
            foreach (string old in BackupFiles().Skip(KeepBackups))
            {
                try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        IEnumerable<string> BackupFiles()
        {
            if (!Directory.Exists(BackupFolder)) return new string[0];
            return Directory.GetFiles(BackupFolder, "hosts-*.txt").OrderByDescending(f => Path.GetFileName(f), StringComparer.Ordinal).ToArray();
        }

        public List<Backup> Backups()
        {
            List<Backup> list = new List<Backup>();
            foreach (string f in BackupFiles())
            {
                DateTime t;
                string stamp = Path.GetFileNameWithoutExtension(f).Substring(6);
                if (!DateTime.TryParseExact(stamp, "yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) continue;
                Backup b = new Backup();
                b.Path = f;
                b.When = t.ToString("d MMMM yyyy, h:mm:ss tt", CultureInfo.InvariantCulture);
                b.Size = (new FileInfo(f).Length / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
                list.Add(b);
            }
            return list;
        }
    }
}
