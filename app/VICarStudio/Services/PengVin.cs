using System.Runtime.InteropServices;

namespace GTA6TechStudio.Services;

/// <summary>
/// The PengVIn port (Linux). It loads mods as packages, a folder each in its mods folder. The studio's loader (pengvin/loader)
/// is one of them, and the rebuilt archives lie in its folder. pengvin/vcs-pengvin does the same from a terminal.
/// </summary>
public static class PengVin
{
    public const string Id = "vice-city-studio";
    internal const string Loader = "libvice_city_studio.so";
    internal const string Trainer = "libvice_city_studio_trainer.so";
    internal const string Manifest = "mod.toml";

    private static string Home(string variable, string otherwise)
    {
        var set = Environment.GetEnvironmentVariable(variable);
        return Path.Combine(set != null && Path.IsPathRooted(set) ? set : Path.Combine(User, otherwise), "PengVIn");
    }

    private static string User => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static string ConfigFile => Path.Combine(Home("XDG_CONFIG_HOME", ".config"), "config.toml");

    /// <summary>The folder PengVIn loads mods from, by its settings; when they name none it is its own.</summary>
    public static string OwnModsRoot => Setting(ConfigFile, "title", "mods") is { Length: > 0 } named ? FromHome(named) : Path.Combine(Home("XDG_DATA_HOME", ".local/share"), "mods");

    public static string ModsRoot => App.Settings.PengVinModsFolder is { Length: > 0 } picked ? picked : OwnModsRoot;

    /// <summary>The loader's package.</summary>
    public static string Package => Path.Combine(ModsRoot, Id);

    /// <summary>The game's folder as PengVIn's settings have it.</summary>
    public static string? GameFolder => Setting(ConfigFile, "", "game") is { Length: > 0 } named ? FromHome(named) : null;

    /// <summary>Whether PengVIn was started here at least once.</summary>
    public static bool Found => File.Exists(ConfigFile) || Directory.Exists(ModsRoot);

    public static string LoaderLog => Path.Combine(ModsRoot, ".pengvin", "logs", Id + ".log");

    private static string FromHome(string path) => path.StartsWith("~/") ? Path.Combine(User, path[2..]) : path;

    /// <summary>One value of a TOML file, in the simple forms PengVIn writes: a string without its quotes, or the word itself.</summary>
    internal static string? Setting(string file, string section, string key)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var at = "";
            foreach (var raw in File.ReadLines(file))
            {
                var line = raw.Trim();
                if (line.StartsWith('[')) { at = line.TrimStart('[').Split(']')[0].Trim(); continue; }
                int equals = line.IndexOf('=');
                if (at != section || equals < 0 || line.StartsWith('#') || line[..equals].Trim().Trim('"', '\'') != key) continue;
                var value = line[(equals + 1)..].Trim();
                if (value.Length == 0) return null;
                if (value[0] is not ('"' or '\'')) return value.Split('#')[0].Trim();
                int end = value.IndexOf(value[0], 1);
                return end < 0 ? null : value[1..end];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log($"{file}: {ex.Message}"); }
        return null;
    }

    /// <summary>Whether the loader was switched off on PengVIn's Mods page.</summary>
    public static bool SwitchedOff => Setting(Path.Combine(ModsRoot, ".pengvin", "state.toml"), "enabled", Id) == "false";

    public static bool LoaderInstalled => File.Exists(Path.Combine(Package, Loader)) && File.Exists(Path.Combine(Package, Manifest));

    /// <summary>The car trainer (pengvin/trainer): a mod of its own beside the loader, with its own switch on PengVIn's Mods page.</summary>
    public static string TrainerPackage => Path.Combine(ModsRoot, Id + "-trainer");

    /// <summary>What goes where: the app's files, and theirs in PengVIn's mods folder.</summary>
    private static (string From, string To)[] Files =>
    [
        (Loader, Path.Combine(Package, Loader)), (Manifest, Path.Combine(Package, Manifest)),
        (Trainer, Path.Combine(TrainerPackage, Trainer)), (Path.Combine("trainer", Manifest), Path.Combine(TrainerPackage, Manifest)),
    ];

    public static string InstallLoader()
    {
        foreach (var (name, _) in Files)
            if (!File.Exists(ToolRunner.ToolPath(name))) throw new ToolException($"{name} is missing from {ToolRunner.ToolsFolder}.");
        foreach (var (name, to) in Files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            // a new file under the old name: a running game goes on with the library it has open
            var part = Path.Combine(Path.GetDirectoryName(to)!, "." + Path.GetFileName(to) + ".new");
            File.Copy(ToolRunner.ToolPath(name), part, true);
            File.Move(part, to, true);
        }
        return Package;
    }

    /// <summary>Brings the loader and the car trainer up to date with the app's, where the loader is installed.</summary>
    public static void RefreshLoader()
    {
        if (!LoaderInstalled || Files.Any(f => !File.Exists(ToolRunner.ToolPath(f.From)))) return;
        if (Files.All(f => File.Exists(f.To) && File.ReadAllBytes(ToolRunner.ToolPath(f.From)).AsSpan().SequenceEqual(File.ReadAllBytes(f.To)))) return;
        App.Log($"mod loader updated: {InstallLoader()}");
    }

    /// <summary>The mark of a small file (third_party/vicerpf/core/src/thin.rs). It is also in the loaders that can read one.</summary>
    private const string Mark = "user.vcsmap";

    [DllImport("libc", EntryPoint = "getxattr", SetLastError = true)]
    private static extern nint GetMark([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, byte[] value, nint size);

    [DllImport("libc", EntryPoint = "setxattr", SetLastError = true)]
    private static extern int SetMark([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, byte[] value, nint size, int flags);

    [DllImport("libc", EntryPoint = "lseek64", SetLastError = true)]
    private static extern long Seek(Microsoft.Win32.SafeHandles.SafeFileHandle file, long offset, int whence);

    /// <summary>Whether mods can be installed small here: by the loader, and by the drive of the mods folder.</summary>
    public static bool Small
    {
        get
        {
            var loader = Path.Combine(Package, Loader);
            if (!OperatingSystem.IsLinux() || File.Exists(loader) && File.ReadAllBytes(loader).AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(Mark)) < 0) return false;
            return TakesSmall(Package);
        }
    }

    private static readonly Dictionary<string, bool> Drives = new();

    /// <summary>Found out with a file, as vicerpf does: one with a hole in it, and an attribute. exFAT has neither.</summary>
    private static bool TakesSmall(string folder)
    {
        while (!Directory.Exists(folder)) folder = Path.GetDirectoryName(folder)!;
        lock (Drives)
        {
            if (Drives.TryGetValue(folder, out var known)) return known;
            var file = Path.Combine(folder, $".vcs-small-{Guid.NewGuid():N}");
            try
            {
                bool hole;
                using (var f = new FileStream(file, FileMode.CreateNew, FileAccess.ReadWrite))
                {
                    f.SetLength(1 << 20);
                    f.WriteByte(1);
                    f.Flush(true);
                    const int seekHole = 4;
                    hole = Seek(f.SafeFileHandle, 0, seekHole) is >= 0 and < 1 << 20;
                }
                return Drives[folder] = hole && SetMark(file, Mark, new byte[1], 1, 0) == 0;
            }
            finally { File.Delete(file); }
        }
    }

    /// <summary>How many bytes of the installed archives are in whole copies.</summary>
    public static long WholeCopies()
    {
        var rpf = Path.Combine(Package, "rpf");
        if (!OperatingSystem.IsLinux() || !Directory.Exists(rpf)) return 0;
        return new DirectoryInfo(rpf).EnumerateFiles("*", SearchOption.AllDirectories).Where(f => GetMark(f.FullName, Mark, new byte[64], 64) < 0).Sum(f => f.Length);
    }

    /// <summary>The game's file an installed small archive was made from, when that has changed since: the loader then loads no mods.</summary>
    public static string? Outdated()
    {
        var rpf = Path.Combine(Package, "rpf");
        if (!OperatingSystem.IsLinux() || !Directory.Exists(rpf)) return null;
        foreach (var file in Directory.EnumerateFiles(rpf, "*", SearchOption.AllDirectories))
        {
            var mark = new byte[64];
            int n = (int)GetMark(file, Mark, mark, 64);
            if (n < 0 || System.Text.Encoding.ASCII.GetString(mark, 0, n).Split(' ') is not [var at, var size]) continue;
            // the map: a mark, then length, the game's length and time, how many holes, how long the path (thin.rs)
            var map = new byte[int.Parse(size)];
            using (var f = File.OpenRead(file)) RandomAccess.Read(f.SafeFileHandle, map, long.Parse(at));
            long Word(int k) => BitConverter.ToInt64(map, 8 + 8 * k);
            var game = System.Text.Encoding.UTF8.GetString(map, 48 + 24 * (int)Word(3), (int)Word(4));
            // .NET keeps times in steps of 100 ns
            if (new FileInfo(game) is not { Exists: true } now || now.Length != Word(1) || (now.LastWriteTimeUtc - DateTime.UnixEpoch).Ticks != Word(2) / 100) return game;
        }
        return null;
    }

    /// <summary>Whether a running game has rebuilt archives open. Changing them then would give it files of two installs at once.</summary>
    public static bool GameHasMods()
    {
        if (!OperatingSystem.IsLinux()) return false;
        // by the end of the path: the mods folder may be reached through a link
        var rpf = $"/{Id}/rpf/";
        foreach (var process in Directory.EnumerateDirectories("/proc").Where(d => int.TryParse(Path.GetFileName(d), out _)))
        {
            try
            {
                foreach (var open in new DirectoryInfo(Path.Combine(process, "fd")).EnumerateFileSystemInfos())
                    if (open.LinkTarget?.Contains(rpf, StringComparison.Ordinal) == true) return true;
            }
            // other users' processes, and ones that end meanwhile
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return false;
    }
}
