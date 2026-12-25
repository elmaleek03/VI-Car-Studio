namespace GTA6TechStudio.Services;

/// <summary>
/// The PengVIn port (Linux). It loads mods as packages, a folder each in its mods folder. The studio's loader (pengvin/loader)
/// is one of them, and the rebuilt archives lie in its folder. pengvin/vcs-pengvin does the same from a terminal.
/// </summary>
public static class PengVin
{
    public const string Id = "vice-city-studio";
    private const string Loader = "libvice_city_studio.so";
    private const string Manifest = "mod.toml";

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

    public static string InstallLoader()
    {
        foreach (var name in new[] { Loader, Manifest })
            if (!File.Exists(ToolRunner.ToolPath(name))) throw new ToolException($"{name} is missing from {ToolRunner.ToolsFolder}.");
        Directory.CreateDirectory(Package);
        foreach (var name in new[] { Loader, Manifest })
        {
            // a new file under the old name: a running game goes on with the library it has open
            var part = Path.Combine(Package, "." + name + ".new");
            File.Copy(ToolRunner.ToolPath(name), part, true);
            File.Move(part, Path.Combine(Package, name), true);
        }
        return Package;
    }

    /// <summary>Brings the loader up to date with the app's, where it is installed.</summary>
    public static void RefreshLoader()
    {
        if (!LoaderInstalled || !File.Exists(ToolRunner.ToolPath(Loader))) return;
        if (new[] { Loader, Manifest }.All(n => File.ReadAllBytes(ToolRunner.ToolPath(n)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(Package, n))))) return;
        App.Log($"mod loader updated: {InstallLoader()}");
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
