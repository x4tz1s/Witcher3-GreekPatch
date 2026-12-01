// The Witcher 3 Remastered (5.02+) — Greek translation patcher.
// X4Tz1S - Greek Translation Crew (GTC)
//
// Writes the Greek translation straight into the game's own files, so it works even when the game
// does not load mods:
//   * content/content0/en.w3strings          Greek text merged by string ID into YOUR file
//   * content/content0/bundles/*.bundle      Greek font + video subtitles appended at the end of the
//                                            bundle that holds the original file, TOC entry repointed
//   * movies.bundle recap_wip.usm             intro subtitles rewritten in place (size-neutral)
//   * content/metadata*.store                 offsets/sizes of the replaced files updated
// Everything is backed up in <game>/GreekPatch_backup and can be reverted with "uninstall".
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

static class Program
{
    const string BackupDirName = "GreekPatch_backup";
    public const string UsmName = @"movies\cutscenes\gamestart\recap_wip.usm";

    static int Main(string[] args)
    {
        try { Console.OutputEncoding = Encoding.UTF8; } catch { }
        bool uninstall = args.Any(a => a.Equals("uninstall", StringComparison.OrdinalIgnoreCase) || a == "--uninstall");
        bool noPause = args.Contains("--no-pause");
        int rc;
        try { rc = Run(uninstall, Arg(args, "--game"), Arg(args, "--data")); }
        catch (Exception e) { Err(e.Message); if (Environment.GetEnvironmentVariable("W3GP_DEBUG") != null) Console.WriteLine(e); rc = 1; }
        if (!noPause)
        {
            Console.WriteLine();
            Console.WriteLine("Πάτα Enter για έξοδο / Press Enter to exit");
            try { Console.ReadLine(); } catch { }
        }
        return rc;
    }

    static string Arg(string[] a, string name)
    {
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    static void Say(string s) => Console.WriteLine(s);
    static void Err(string s)
    {
        Console.WriteLine();
        Console.WriteLine("ΣΦΑΛΜΑ / ERROR: " + s);
    }

    static int Run(bool uninstall, string gameArg, string dataArg)
    {
        Say("The Witcher 3 Remastered — Ελληνική μετάφραση / Greek translation  v1.1.0");
        Say("X4Tz1S - Greek Translation Crew (GTC)");
        Say("");
        string game = FindGame(gameArg);
        if (game == null) { Err("Δεν βρέθηκε ο φάκελος του παιχνιδιού. / Game folder not found."); return 1; }
        Say("Φάκελος παιχνιδιού / Game folder: " + game);
        if (GameRunning()) { Err("Το παιχνίδι τρέχει — κλείσ' το πρώτα. / The game is running — close it first."); return 1; }

        var g = new Game(game);
        if (uninstall)
        {
            if (!g.HasState) { Say("Η μετάφραση δεν είναι εγκατεστημένη. / The translation is not installed."); return 0; }
            g.RestoreVanilla(out _);
            g.DeleteBackup();
            Say("");
            Say("ΕΤΟΙΜΟ — επαναφέρθηκαν τα αρχικά αρχεία. / DONE — original files restored.");
            return 0;
        }

        string data = FindData(dataArg);
        if (data == null)
        {
            Err("Δεν βρέθηκε ο φάκελος «Data» με τα αρχεία της μετάφρασης.\n" +
                "Κατέβασε το zip «Data» από τη σελίδα του mod στο Nexus Mods και βάλε τον φάκελο Data δίπλα σε αυτό το πρόγραμμα.\n" +
                "The «Data» folder with the translation files was not found. Download the Data zip from the mod's Nexus Mods page\n" +
                "and put the Data folder next to this program.");
            return 1;
        }
        Say("Δεδομένα / Data: " + data);
        g.Install(data);
        Say("");
        Say("ΕΤΟΙΜΟ! Στο παιχνίδι η γλώσσα κειμένου πρέπει να είναι ENGLISH.");
        Say("DONE! Keep the in-game text language on ENGLISH.");
        Say("Μετά από ενημέρωση ή «επαλήθευση αρχείων» ξανατρέξε το πρόγραμμα. / Run it again after a game update or file verification.");
        return 0;
    }

    // ---------------------------------------------------------------- locating things
    static bool IsGame(string d) =>
        d != null && File.Exists(Path.Combine(d, "content", "content0", "en.w3strings")) &&
        Directory.Exists(Path.Combine(d, "content", "content0", "bundles"));

    static string FindGame(string arg)
    {
        if (arg != null) return IsGame(arg) ? Path.GetFullPath(arg) : null;
        var cands = new List<string>();
        for (string d = AppContext.BaseDirectory; d != null; d = Path.GetDirectoryName(d)) cands.Add(d);
        cands.Add(Directory.GetCurrentDirectory());
        foreach (var lib in SteamLibraries()) cands.Add(Path.Combine(lib, "steamapps", "common", "The Witcher 3"));
        foreach (var drive in Drives())
            foreach (var rel in new[] { @"GOG Games\The Witcher 3 Wild Hunt GOTY", @"GOG Games\The Witcher 3 Wild Hunt",
                                        @"Program Files (x86)\GOG Galaxy\Games\The Witcher 3 Wild Hunt GOTY",
                                        @"Program Files (x86)\GOG Galaxy\Games\The Witcher 3 Wild Hunt",
                                        @"Program Files\Epic Games\TheWitcher3", @"Games\The Witcher 3 Wild Hunt GOTY",
                                        @"SteamLibrary\steamapps\common\The Witcher 3" })
                cands.Add(Path.Combine(drive, rel.Replace('\\', Path.DirectorySeparatorChar)));
        foreach (var c in cands) if (IsGame(c)) return Path.GetFullPath(c);
        Say("Δεν βρήκα αυτόματα το παιχνίδι. Γράψε τον φάκελο του (εκεί που είναι οι φάκελοι bin και content):");
        Say("Could not find the game automatically. Type its folder (the one containing bin and content):");
        Console.Write("> ");
        string s = Console.ReadLine()?.Trim().Trim('"');
        return IsGame(s) ? Path.GetFullPath(s) : null;
    }

    static IEnumerable<string> Drives()
    {
        if (!OperatingSystem.IsWindows()) yield break;
        foreach (var d in DriveInfo.GetDrives()) yield return d.Name;
    }

    static IEnumerable<string> SteamLibraries()
    {
        var roots = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            roots.Add(@"C:\Program Files (x86)\Steam"); roots.Add(@"C:\Program Files\Steam");
        }
        else
        {
            string h = Environment.GetEnvironmentVariable("HOME") ?? "";
            roots.Add(Path.Combine(h, ".local/share/Steam")); roots.Add(Path.Combine(h, ".steam/steam"));
            roots.Add(Path.Combine(h, ".var/app/com.valvesoftware.Steam/.local/share/Steam"));
        }
        var seen = new HashSet<string>();
        foreach (var r in roots)
        {
            if (seen.Add(r)) yield return r;
            string vdf = Path.Combine(r, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            foreach (var line in File.ReadAllLines(vdf))
            {
                var t = line.Trim();
                if (!t.StartsWith("\"path\"")) continue;
                var parts = t.Split('"');
                if (parts.Length >= 4)
                {
                    string p = parts[3].Replace(@"\\", @"\");
                    if (seen.Add(p)) yield return p;
                }
            }
        }
    }

    static string FindData(string arg)
    {
        var c = new List<string>();
        if (arg != null) c.Add(arg);
        c.Add(Path.Combine(AppContext.BaseDirectory, "Data"));
        c.Add(AppContext.BaseDirectory);
        c.Add(Path.Combine(Directory.GetCurrentDirectory(), "Data"));
        foreach (var d in c) if (File.Exists(Path.Combine(d, "strings_el.json"))) return Path.GetFullPath(d);
        return null;
    }

    static bool GameRunning()
    {
        try
        {
            if (OperatingSystem.IsWindows()) return Process.GetProcessesByName("witcher3").Length > 0;
            int me = Environment.ProcessId;
            foreach (var d in Directory.GetDirectories("/proc"))
            {
                if (!int.TryParse(Path.GetFileName(d), out int pid) || pid == me) continue;
                try
                {
                    var cmd = File.ReadAllText(Path.Combine(d, "cmdline")).Replace('\0', ' ');
                    var exe = cmd.Split(' ')[0];
                    if (exe.EndsWith("witcher3.exe", StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch { }
            }
        }
        catch { }
        return false;
    }
}

// =====================================================================================================
sealed class State
{
    public string Version { get; set; } = "1.1.0";
    public string StringsSha { get; set; }
    public Dictionary<string, string> MetaSha { get; set; } = new();
    public Dictionary<string, BundleState> Bundles { get; set; } = new();
}
sealed class BundleState
{
    public long OrigLen { get; set; }
    public long PatchedLen { get; set; }
    public string PatchedHeadSha { get; set; }
    public bool HasUsm { get; set; }
}
sealed class Repl { public long OldOff; public uint OldSize, OldZ; public long NewOff; public uint NewSize, NewZ; public string Name; }
sealed class BundlePatch { public long OldData, NewData; public uint DataOff; }

sealed class Game
{
    readonly string root, c0, backup, stateFile;
    State st;
    static readonly string[] MetaFiles = { "metadata.store", "metadata.censored.store" };

    public Game(string root)
    {
        this.root = root;
        c0 = Path.Combine(root, "content", "content0");
        backup = Path.Combine(root, "GreekPatch_backup");
        stateFile = Path.Combine(backup, "state.json");
        if (File.Exists(stateFile)) st = JsonSerializer.Deserialize<State>(File.ReadAllText(stateFile));
    }
    public bool HasState => st != null;
    string StringsPath => Path.Combine(c0, "en.w3strings");
    string MetaPath(string n) => Path.Combine(root, "content", n);
    string BundlePath(string n) => Path.Combine(c0, "bundles", n);
    static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b));
    static string ShaFile(string p) { using var f = File.OpenRead(p); return Convert.ToHexString(SHA256.HashData(f)); }

    static byte[] ReadHead(string bundle)
    {
        using var f = File.OpenRead(bundle);
        var h = new byte[32]; f.ReadExactly(h);
        if (Encoding.ASCII.GetString(h, 0, 8) != "POTATO70") throw new Exception("Άγνωστη μορφή bundle: " + bundle);
        uint toc = BitConverter.ToUInt32(h, 16);
        var all = new byte[32 + toc]; Array.Copy(h, all, 32); f.ReadExactly(all, 32, (int)toc);
        return all;
    }

    // ------------------------------------------------------------ bring files back to vanilla
    public void RestoreVanilla(out bool anyBundle)
    {
        anyBundle = false;
        if (st == null) return;
        if (st.StringsSha != null && File.Exists(StringsPath) && ShaFile(StringsPath) == st.StringsSha)
        {
            File.Copy(Path.Combine(backup, "en.w3strings"), StringsPath, true);
            Console.WriteLine("  επαναφορά / restored: en.w3strings");
        }
        foreach (var (name, b) in st.Bundles)
        {
            string p = BundlePath(name);
            if (!File.Exists(p)) continue;
            bool patched = new FileInfo(p).Length == b.PatchedLen && Sha(ReadHead(p)) == b.PatchedHeadSha;
            if (!patched) { Console.WriteLine("  " + name + ": άλλαξε από το παιχνίδι (update/verify) — θεωρείται αρχικό"); continue; }
            var head = File.ReadAllBytes(Path.Combine(backup, name + ".head"));
            using (var f = new FileStream(p, FileMode.Open, FileAccess.ReadWrite))
            {
                f.Write(head, 0, head.Length);
                f.SetLength(b.OrigLen);
                if (b.HasUsm) Usm.Restore(f, Path.Combine(backup, name + ".usmruns"));
            }
            anyBundle = true;
            Console.WriteLine("  επαναφορά / restored: " + name);
        }
        foreach (var (name, sha) in st.MetaSha)
        {
            string p = MetaPath(name), bk = Path.Combine(backup, name);
            if (!File.Exists(bk)) continue;
            if (anyBundle || (File.Exists(p) && ShaFile(p) == sha))
            {
                File.Copy(bk, p, true);
                Console.WriteLine("  επαναφορά / restored: " + name);
            }
        }
    }

    public void DeleteBackup() { try { Directory.Delete(backup, true); } catch { } }

    // ------------------------------------------------------------ install
    public void Install(string data)
    {
        Console.WriteLine();
        Console.WriteLine("[1/5] Έλεγχος προηγούμενης εγκατάστασης / checking previous install");
        RestoreVanilla(out _);
        st = new State();
        Directory.CreateDirectory(backup);

        Console.WriteLine("[2/5] Αντίγραφα ασφαλείας / backups -> " + backup);
        File.Copy(StringsPath, Path.Combine(backup, "en.w3strings"), true);
        foreach (var m in MetaFiles) if (File.Exists(MetaPath(m))) File.Copy(MetaPath(m), Path.Combine(backup, m), true);

        Console.WriteLine("[3/5] Κείμενα / text (en.w3strings)");
        var w = W3Strings.Read(File.ReadAllBytes(StringsPath));
        using (var js = File.OpenRead(Path.Combine(data, "strings_el.json")))
        {
            var el = JsonSerializer.Deserialize<Dictionary<string, string>>(js);
            int n = 0, skip = 0;
            foreach (var (k, v) in el)
            {
                uint id = uint.Parse(k);
                if (w.Strs.ContainsKey(id)) { w.Strs[id] = v; n++; } else skip++;
            }
            Console.WriteLine($"      {n} ελληνικά κείμενα / Greek strings" + (skip > 0 ? $" ({skip} δεν υπάρχουν πια στο παιχνίδι / no longer in game)" : ""));
        }
        var outBytes = W3Strings.Write(w);
        File.WriteAllBytes(StringsPath, outBytes);
        st.StringsSha = Sha(outBytes);
        Save();

        Console.WriteLine("[4/5] Γραμματοσειρά και υπότιτλοι / font and subtitles (bundles)");
        string filesDir = Path.Combine(data, "files");
        var wanted = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.GetFiles(filesDir, "*", SearchOption.AllDirectories))
            wanted[Path.GetRelativePath(filesDir, f).Replace('/', '\\')] = f;
        Dictionary<string, string> intro = null;
        string introPath = Path.Combine(data, "intro_usm.json");
        if (File.Exists(introPath)) intro = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(introPath));

        var allRepl = new List<Repl>(); var allBundles = new List<BundlePatch>();
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var bpath in Directory.GetFiles(Path.Combine(c0, "bundles"), "*.bundle").OrderBy(x => x))
        {
            var head = ReadHead(bpath);
            uint toc = BitConverter.ToUInt32(head, 16);
            if (toc % 0x130 != 0) continue;   // REDkit/5.x layout only (0x130 entries)
            var mine = new List<(int pos, string name)>();
            int usmPos = -1;
            for (int p = 0x20; p < 0x20 + toc; p += 0x130)
            {
                int e = Array.IndexOf(head, (byte)0, p, 0x100);
                string nm = Encoding.UTF8.GetString(head, p, (e < 0 ? p + 0x100 : e) - p);
                if (wanted.ContainsKey(nm)) mine.Add((p, nm));
                if (intro != null && nm.Equals(Program.UsmName, StringComparison.OrdinalIgnoreCase)) usmPos = p;
            }
            if (mine.Count == 0 && usmPos < 0) continue;
            string bname = Path.GetFileName(bpath);
            long origLen = BitConverter.ToInt64(head, 8);      // header keeps the real bundle size
            if (origLen < 0x20 + toc || origLen > new FileInfo(bpath).Length) origLen = new FileInfo(bpath).Length;
            File.WriteAllBytes(Path.Combine(backup, bname + ".head"), head);
            var bs = new BundleState { OrigLen = origLen };
            using (var f = new FileStream(bpath, FileMode.Open, FileAccess.ReadWrite))
            {
                if (f.Length > origLen) f.SetLength(origLen);      // leftovers of an interrupted run
                long pos = (origLen + 0xfff) & ~0xfffL;
                if (mine.Count > 0) f.SetLength(pos);
                foreach (var (p, nm) in mine)
                {
                    long oOff = BitConverter.ToInt64(head, p + 0x110);
                    uint oSize = BitConverter.ToUInt32(head, p + 0x118), oZ = BitConverter.ToUInt32(head, p + 0x11c);
                    uint oComp = BitConverter.ToUInt32(head, p + 0x124);
                    byte[] raw = File.ReadAllBytes(wanted[nm]);
                    byte[] stored = raw; uint comp = 0;
                    if (oComp != 0) { stored = Zlib(raw); comp = 1; }
                    f.Position = pos; f.Write(stored);
                    WriteU64(head, p + 0x110, (ulong)pos);
                    WriteU32(head, p + 0x118, (uint)raw.Length); WriteU32(head, p + 0x11c, (uint)stored.Length);
                    WriteU32(head, p + 0x120, Crc32.Compute(raw)); WriteU32(head, p + 0x124, comp);
                    allRepl.Add(new Repl { Name = nm, OldOff = oOff, OldSize = oSize, OldZ = oZ, NewOff = pos, NewSize = (uint)raw.Length, NewZ = (uint)stored.Length });
                    found.Add(nm);
                    pos = (pos + stored.Length + 0xf) & ~0xfL;
                }
                if (usmPos >= 0)
                {
                    long uOff = BitConverter.ToInt64(head, usmPos + 0x110);
                    uint uSize = BitConverter.ToUInt32(head, usmPos + 0x118), uZ = BitConverter.ToUInt32(head, usmPos + 0x11c);
                    if (uSize == uZ)
                    {
                        int n = Usm.Patch(f, uOff, uSize, intro, Path.Combine(backup, bname + ".usmruns"));
                        if (n > 0)
                        {
                            WriteU32(head, usmPos + 0x120, Usm.Crc(f, uOff, uSize));
                            bs.HasUsm = true;
                            Console.WriteLine($"      εισαγωγή / intro: {n} υπότιτλοι / subtitle lines");
                        }
                    }
                }
                long end = f.Length;
                WriteU64(head, 8, (ulong)end);
                f.Position = 0; f.Write(head);
                bs.PatchedLen = end;
                allBundles.Add(new BundlePatch { OldData = origLen - 0x20 - toc, NewData = end - 0x20 - toc, DataOff = 0x20 + toc });
                if (mine.Count == 0) allBundles.RemoveAt(allBundles.Count - 1);
            }
            bs.PatchedHeadSha = Sha(head);
            st.Bundles[bname] = bs;
            Save();
            Console.WriteLine($"      {bname}: {mine.Count} αρχεία / files");
        }
        foreach (var k in wanted.Keys.Where(k => !found.Contains(k)))
            Console.WriteLine("      (δεν υπάρχει στο παιχνίδι / not in game: " + k + ")");

        Console.WriteLine("[5/5] Ευρετήρια / metadata.store");
        foreach (var m in MetaFiles)
        {
            string p = MetaPath(m);
            if (!File.Exists(p)) continue;
            var bytes = File.ReadAllBytes(p);
            Meta.Patch(bytes, allRepl, allBundles);
            File.WriteAllBytes(p, bytes);
            st.MetaSha[m] = Sha(bytes);
            Console.WriteLine("      " + m);
        }
        Save();
    }

    void Save() => File.WriteAllText(stateFile, JsonSerializer.Serialize(st, new JsonSerializerOptions { WriteIndented = true }));

    static byte[] Zlib(byte[] raw)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.SmallestSize, true)) z.Write(raw);
        return ms.ToArray();
    }
    public static void WriteU32(byte[] b, int p, uint v) => BitConverter.TryWriteBytes(b.AsSpan(p, 4), v);
    public static void WriteU64(byte[] b, int p, ulong v) => BitConverter.TryWriteBytes(b.AsSpan(p, 8), v);
}

// =====================================================================================================
// metadata.store (VTM v7): file entries (pathoff,0,zsize,size,initIdx,...) and init entries
// (fileIdx,bundleIdx,offset u64,zsize,0). Entries are located by their old values.
static class Meta
{
    static List<int> FindAll(byte[] m, byte[] pat)
    {
        var r = new List<int>(); int i = 0; var span = m.AsSpan();
        while (true)
        {
            int k = span.Slice(i).IndexOf(pat);
            if (k < 0) return r;
            r.Add(i + k); i += k + 1;
        }
    }
    static int FindUnique(byte[] m, byte[] pat, string what)
    {
        var a = FindAll(m, pat);
        if (a.Count != 1) throw new Exception($"metadata.store: {what} βρέθηκε {a.Count} φορές (αναμενόταν 1). " +
            "Κάνε «επαλήθευση αρχείων» στο Steam/GOG και ξανατρέξε. / Verify game files in Steam/GOG and run again.");
        return a[0];
    }
    static byte[] P(params object[] vals)
    {
        var ms = new MemoryStream();
        foreach (var v in vals)
            switch (v) { case uint u: ms.Write(BitConverter.GetBytes(u)); break; case long l: ms.Write(BitConverter.GetBytes(l)); break; }
        return ms.ToArray();
    }

    public static void Patch(byte[] m, List<Repl> repl, List<BundlePatch> bundles)
    {
        if (repl.Count == 0) return;
        var ii = new Dictionary<Repl, int>();
        var cand = new Dictionary<long, int>();
        foreach (var r in repl)
        {
            int pos = FindUnique(m, P(r.OldOff, r.OldZ, 0u), "init " + r.Name) - 8;
            ii[r] = pos;
            var seen = new HashSet<long>();
            foreach (var fe in FindAll(m, P(r.OldZ, r.OldSize)))
            {
                if (fe + 12 > m.Length) continue;
                long idx = BitConverter.ToUInt32(m, fe + 8);
                long b = pos - idx * 24;
                if (seen.Add(b)) cand[b] = cand.GetValueOrDefault(b) + 1;
            }
        }
        var bases = cand.Where(kv => kv.Value == repl.Count).Select(kv => kv.Key).ToList();
        if (bases.Count != 1) throw new Exception("metadata.store: άγνωστη δομή / unknown layout (" + bases.Count + ")");
        long ibase = bases[0];
        foreach (var r in repl)
        {
            int pos = ii[r];
            uint idx = (uint)((pos - ibase) / 24);
            int fe = FindUnique(m, P(r.OldZ, r.OldSize, idx), "file " + r.Name);
            Game.WriteU32(m, fe, r.NewZ); Game.WriteU32(m, fe + 4, r.NewSize);
            Game.WriteU64(m, pos + 8, (ulong)r.NewOff); Game.WriteU32(m, pos + 16, r.NewZ);
        }
        foreach (var b in bundles)
        {
            int p = FindUnique(m, P(b.OldData, b.DataOff), "bundle size");
            Game.WriteU64(m, p, (ulong)b.NewData);
        }
    }
}

// =====================================================================================================
// en.w3strings v164 (UTF-8, per-byte XOR) reader/writer.
sealed class W3Strings
{
    public uint Version; public ushort Key1, Key2; public uint Magic;
    public List<(uint k, uint id)> B2 = new();
    public Dictionary<uint, string> Strs = new();
    const uint EnMagic = 0x79321793, EnLang = 0x43975139;

    static uint ReadBit6(byte[] d, ref int p)
    {
        uint res = 0; int shift = 0, i = 1;
        while (true)
        {
            byte b = d[p++]; int s = 6; int mask = 255;
            if (b > 127) { mask = 127; s = 7; }
            else if (b > 63 && i == 1) mask = 63;
            res |= (uint)(b & mask) << shift; shift += s;
            if (b < 64 || (i >= 3 && b < 128)) break;
            i++;
        }
        return res;
    }
    static void WriteBit6(MemoryStream o, uint c)
    {
        if (c == 0) { o.WriteByte(128); return; }
        var bs = new List<uint>(); uint left = c; int i = 0;
        while (left > 0)
        {
            if (i == 0) { bs.Add(left & 63); left >>= 6; } else { bs.Add(left & 255); left >>= 7; }
            i++;
        }
        for (int k = 0; k < bs.Count; k++)
        {
            uint v = bs[k]; bool last = k == bs.Count - 1; int cleft = bs.Count - 1 - k;
            if (!last)
            {
                if (cleft >= 1 && k >= 1) v |= 128;
                else if (v < 64) v |= 64;
                else v |= 128;
            }
            o.WriteByte((byte)v);
        }
    }
    static void Xor(byte[] buf, int off, int len, uint magic)
    {
        uint sk = (magic >> 8) & 0xffff;
        for (int i = 0; i < len; i++)
        {
            uint ck = ((uint)(len + 1) * sk) & 0xffff;
            buf[off + i] ^= (byte)(ck & 0xff);
            sk = ((sk << 1) | (sk >> 15)) & 0xffff;
        }
    }

    public static W3Strings Read(byte[] d)
    {
        if (Encoding.ASCII.GetString(d, 0, 4) != "RTSW") throw new Exception("en.w3strings: άγνωστη μορφή / unknown format");
        var w = new W3Strings { Version = BitConverter.ToUInt32(d, 4), Key1 = BitConverter.ToUInt16(d, 8), Key2 = BitConverter.ToUInt16(d, d.Length - 2) };
        if (w.Version != 164) throw new Exception($"en.w3strings έκδοση {w.Version}: αυτό το πρόγραμμα υποστηρίζει μόνο 164 (παιχνίδι 5.x). / unsupported version");
        if (((uint)w.Key1 << 16 | w.Key2) != EnLang) throw new Exception("en.w3strings: δεν είναι το αγγλικό αρχείο / not the English file");
        w.Magic = EnMagic;
        int p = 10;
        uint n = ReadBit6(d, ref p);
        var b1 = new List<(uint id, uint off, uint len)>();
        for (int i = 0; i < n; i++, p += 12)
            b1.Add((BitConverter.ToUInt32(d, p) ^ w.Magic, BitConverter.ToUInt32(d, p + 4), BitConverter.ToUInt32(d, p + 8)));
        n = ReadBit6(d, ref p);
        for (int i = 0; i < n; i++, p += 8)
            w.B2.Add((BitConverter.ToUInt32(d, p), BitConverter.ToUInt32(d, p + 4) ^ w.Magic));
        ReadBit6(d, ref p);
        int start = p;
        foreach (var (id, off, len) in b1)
        {
            var buf = new byte[len]; Array.Copy(d, start + (int)off, buf, 0, (int)len);
            Xor(buf, 0, (int)len, w.Magic);
            w.Strs[id] = Encoding.UTF8.GetString(buf);
        }
        return w;
    }

    public static byte[] Write(W3Strings w)
    {
        var ids = w.Strs.Keys.OrderBy(i => i ^ w.Magic).ToList();
        var buf = new MemoryStream(); var ents = new List<(uint h, uint off, uint len)>();
        foreach (var id in ids)
        {
            var u = Encoding.UTF8.GetBytes(w.Strs[id]);
            ents.Add((id ^ w.Magic, (uint)buf.Length, (uint)u.Length));
            Xor(u, 0, u.Length, w.Magic);
            buf.Write(u); buf.WriteByte(0);
        }
        var o = new MemoryStream();
        o.Write(Encoding.ASCII.GetBytes("RTSW")); o.Write(BitConverter.GetBytes(w.Version)); o.Write(BitConverter.GetBytes(w.Key1));
        WriteBit6(o, (uint)ents.Count);
        foreach (var e in ents) { o.Write(BitConverter.GetBytes(e.h)); o.Write(BitConverter.GetBytes(e.off)); o.Write(BitConverter.GetBytes(e.len)); }
        var b2 = w.B2.OrderBy(x => x.k).ThenBy(x => x.id).ToList();
        WriteBit6(o, (uint)b2.Count);
        foreach (var (k, id) in b2) { o.Write(BitConverter.GetBytes(k)); o.Write(BitConverter.GetBytes(id ^ w.Magic)); }
        WriteBit6(o, (uint)buf.Length);
        buf.Position = 0; buf.CopyTo(o);
        o.Write(BitConverter.GetBytes(w.Key2));
        return o.ToArray();
    }
}

// =====================================================================================================
// Intro video subtitles: CRI USM @SBT chunks inside recap_wip.usm. Each subtitle line is a contiguous run
// of one chunk per language; the English chunk (lang 0) is replaced by Greek and the run keeps its size.
static class Usm
{
    const int MaxText = 410, MaxChunk = 480;
    static uint BE32(byte[] b, int p) => (uint)(b[p] << 24 | b[p + 1] << 16 | b[p + 2] << 8 | b[p + 3]);
    static void PutBE32(byte[] b, int p, uint v) { b[p] = (byte)(v >> 24); b[p + 1] = (byte)(v >> 16); b[p + 2] = (byte)(v >> 8); b[p + 3] = (byte)v; }
    static ushort BE16(byte[] b, int p) => (ushort)(b[p] << 8 | b[p + 1]);
    static void PutBE16(byte[] b, int p, ushort v) { b[p] = (byte)(v >> 8); b[p + 1] = (byte)v; }

    public static int Patch(FileStream f, long off, uint size, Dictionary<string, string> gr, string backupFile)
    {
        // walk chunk headers
        var runs = new List<(long start, long end)>();
        long p = 0; var h = new byte[16]; long curS = -1, curE = -1;
        while (p < size)
        {
            f.Position = off + p; f.ReadExactly(h);
            long n = 8 + BE32(h, 4);
            bool sbt = h[0] == '@' && h[1] == 'S' && h[2] == 'B' && h[3] == 'T' && h[15] == 0;
            if (sbt)
            {
                if (curS >= 0 && curE == p) curE = p + n;
                else { if (curS >= 0) runs.Add((curS, curE)); curS = p; curE = p + n; }
            }
            p += n;
        }
        if (curS >= 0) runs.Add((curS, curE));
        if (p != size) throw new Exception("recap_wip.usm: άγνωστη δομή / unknown layout");

        var bk = new MemoryStream(); int done = 0;
        foreach (var (s, e) in runs)
        {
            var orig = new byte[e - s]; f.Position = off + s; f.ReadExactly(orig);
            var parts = new List<byte[]>(); int q = 0;
            while (q < orig.Length)
            {
                int n = 8 + (int)BE32(orig, q + 4);
                if (q + n > orig.Length) throw new Exception($"usm run {s}-{e} len {orig.Length} q {q} n {n} hdr {Convert.ToHexString(orig, q, 16)}");
                parts.Add(orig[q..(q + n)]); q += n;
            }
            var en = parts.FirstOrDefault(x => x.Length >= 52 && BitConverter.ToUInt32(x, 32) == 0);
            if (en == null) continue;
            uint ln = BitConverter.ToUInt32(en, 48);
            string text = Encoding.UTF8.GetString(en, 52, (int)ln).TrimEnd('\0');
            if (!gr.TryGetValue(text, out var g)) continue;
            var tb = Encoding.UTF8.GetBytes(g).Concat(new byte[2]).ToArray();
            if (tb.Length > MaxText) continue;
            var body = new MemoryStream();
            body.Write(en, 8, 24);
            body.Write(en, 32, 16);                                   // lang, ts, start, duration
            body.Write(BitConverter.GetBytes((uint)tb.Length)); body.Write(tb);
            int pad = (int)((32 - (8 + body.Length) % 32) % 32);
            var grc = new byte[8 + body.Length + pad];
            Array.Copy(en, grc, 8); body.ToArray().CopyTo(grc, 8);
            if (grc.Length > MaxChunk) continue;
            PutBE32(grc, 4, (uint)(grc.Length - 8)); PutBE16(grc, 10, (ushort)pad);
            var outp = new List<byte[]> { grc }; int used = grc.Length;
            foreach (var x in parts)
            {
                if (ReferenceEquals(x, en)) continue;
                if (used + x.Length <= orig.Length) { outp.Add((byte[])x.Clone()); used += x.Length; }
            }
            int extra = orig.Length - used;
            var last = outp[^1];
            uint cs = BE32(last, 4) + (uint)extra; int padsz = BE16(last, 10) + extra;
            if (extra % 32 != 0 || padsz >= 65536) continue;
            PutBE32(last, 4, cs); PutBE16(last, 10, (ushort)padsz);
            outp[^1] = last.Concat(new byte[extra]).ToArray();
            var blob = outp.SelectMany(x => x).ToArray();
            if (blob.Length != orig.Length) continue;
            bk.Write(BitConverter.GetBytes(off + s)); bk.Write(BitConverter.GetBytes(orig.Length)); bk.Write(orig);
            f.Position = off + s; f.Write(blob);
            done++;
        }
        if (done > 0) File.WriteAllBytes(backupFile, bk.ToArray());
        return done;
    }

    public static void Restore(FileStream f, string backupFile)
    {
        if (!File.Exists(backupFile)) return;
        var b = File.ReadAllBytes(backupFile); int p = 0;
        while (p < b.Length)
        {
            long at = BitConverter.ToInt64(b, p); int n = BitConverter.ToInt32(b, p + 8); p += 12;
            f.Position = at; f.Write(b, p, n); p += n;
        }
    }

    public static uint Crc(FileStream f, long off, uint size)
    {
        f.Position = off; var buf = new byte[1 << 20]; uint c = 0xffffffff; long left = size;
        while (left > 0)
        {
            int n = f.Read(buf, 0, (int)Math.Min(buf.Length, left));
            if (n <= 0) throw new EndOfStreamException();
            c = Crc32.Update(c, buf, n); left -= n;
        }
        return c ^ 0xffffffff;
    }
}

static class Crc32
{
    static readonly uint[] T = Enumerable.Range(0, 256).Select(i =>
    {
        uint c = (uint)i;
        for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();
    public static uint Update(uint c, byte[] b, int n) { for (int i = 0; i < n; i++) c = T[(c ^ b[i]) & 0xff] ^ (c >> 8); return c; }
    public static uint Compute(byte[] b) => Update(0xffffffff, b, b.Length) ^ 0xffffffff;
}
