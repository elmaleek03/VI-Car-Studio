using System.Text.Json;

namespace GTA6TechStudio.Services;

/// <summary>Which compatibility layer runs the game: it decides where the mod loader and rebuilt archives go.</summary>
public enum RuntimeHost
{
    Darner,
    Victory,
    Custom,
    /// <summary>The VODKA port: its mods folder is beside the vodka.exe picked in Game Setup (or found).</summary>
    Vodka,
    /// <summary>The PengVIn port (Linux): mods go into the package of the studio's own loader in its mods folder (<see cref="PengVin"/>).</summary>
    PengVIn
}

/// <summary>The app's settings, kept as JSON in %LOCALAPPDATA%\VICS - VI Car Studio\settings.json.</summary>
public sealed class AppSettings
{
    public static string DataFolder { get; } = Environment.GetEnvironmentVariable("VCS_DATA") is { Length: > 0 } own
        ? own : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VICS - VI Car Studio");

    private static string DocumentsFolder { get; } = Environment.GetEnvironmentVariable("VCS_DOCUMENTS") is { Length: > 0 } own
        ? own : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private static string OwnFolder => Path.Combine(DocumentsFolder, "VICS - VI Car Studio");

    private static string SettingsFile => Path.Combine(DataFolder, "settings.json");

    /// <summary>The folder holding game_scarlett_master.exe and the .rpf archives.</summary>
    public string GameFolder { get; set; } = "";

    public RuntimeHost Host { get; set; } = OperatingSystem.IsWindows() ? RuntimeHost.Darner : RuntimeHost.PengVIn;

    /// <summary>Only used when <see cref="Host"/> is Custom.</summary>
    public string CustomModsFolder { get; set; } = "";

    /// <summary>The VODKA folder holding vodka.exe; its mods folder is beside that runner.</summary>
    public string VodkaFolder { get; set; } = "";

    /// <summary>PengVIn's mods folder, when it isn't the one its settings name.</summary>
    public string PengVinModsFolder { get; set; } = "";

    /// <summary>Scans, previews and exports (never inside the game folder).</summary>
    public string WorkFolder { get; set; } = Path.Combine(DataFolder, "work");

    /// <summary>Where new mod folders are created.</summary>
    public string ProjectsFolder { get; set; } = Path.Combine(OwnFolder, "Mods");

    public string LastExportFolder { get; set; } = "";

    /// <summary>The mod the editors save into.</summary>
    public string EditMod { get; set; } = "my-mod";

    /// <summary>The ids of the plugins that are turned on.</summary>
    public List<string> Plugins { get; set; } = new();

    /// <summary>Where the plugins are, a folder each.</summary>
    public static string PluginsFolder { get; } = Environment.GetEnvironmentVariable("VCS_DATA") is { Length: > 0 }
        ? Path.Combine(DataFolder, "Plugins") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VICS - VI Car Studio", "Plugins");

    public bool ShowGrid { get; set; } = true;

    /// <summary>Installed mods are full copies of the game's archives, not only what is new in them (<see cref="Vicerpf.Small"/>).</summary>
    public bool FullCopies { get; set; }

    /// <summary>The accent colour as #RRGGBB, "windows" for Windows' own, empty for VICS's orange.</summary>
    public string AccentColor { get; set; } = "";

    /// <summary>The cars folder of Forza Horizon 6, when it was picked by hand.</summary>
    public string ForzaFolder { get; set; } = "";
    /// <summary>A folder with other engine sound packs of Forza Horizon 6.</summary>
    public string ForzaSounds { get; set; } = "";

    public string GameExe => Path.Combine(GameFolder, "game_scarlett_master.exe");

    public bool GameFolderValid =>
        !string.IsNullOrWhiteSpace(GameFolder) && File.Exists(GameExe) && File.Exists(Path.Combine(GameFolder, "packs.rpf"));

    /// <summary>The folder the compatibility layer loads mod DLLs from; rebuilt archives go into its rpf\ subfolder.</summary>
    public string ModsFolder => Host switch
    {
        RuntimeHost.Darner => Path.Combine(DarnerHome(), "mods"),
        RuntimeHost.Victory => Path.Combine(VictoryHome(), "mods"),
        RuntimeHost.Vodka => Path.Combine(VodkaHome(), "mods"),
        RuntimeHost.PengVIn => PengVin.Package,
        _ => CustomModsFolder
    };

    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    private static string DarnerHome()
    {
        var home = Environment.GetEnvironmentVariable("DARNER_HOME");
        return string.IsNullOrWhiteSpace(home) ? Path.Combine(LocalAppData, "darner") : home;
    }

    private string VodkaHome()
    {
        // The folder picked in Game Setup first: VODKA loads mods beside its own exe (and from LARP_MODS_DIR), and
        // reads no VODKA_HOME, so that variable is only a fallback for setups that set it themselves.
        if (!string.IsNullOrWhiteSpace(VodkaFolder)) return VodkaFolder.Trim().Trim('"');
        var home = Environment.GetEnvironmentVariable("VODKA_HOME");
        if (!string.IsNullOrWhiteSpace(home)) return home.Trim().Trim('"');
        // Some portable VODKA installs keep the runner beside the game.
        if (File.Exists(Path.Combine(GameFolder, "vodka.exe"))) return GameFolder;
        // AmericasLauncher builds VODKA from source and runs it from there.
        if (LauncherVodka() is { } built) return built;
        return Path.Combine(LocalAppData, "VODKA");
    }

    /// <summary>
    /// The folder of the vodka.exe AmericasLauncher built and runs (sources\&lt;runner&gt;\target\release); null when
    /// there is none, or more than one to choose from.
    /// </summary>
    public static string? LauncherVodka()
    {
        try
        {
            var sources = Path.Combine(LocalAppData, "AmericasLauncher", "sources");
            if (!Directory.Exists(sources)) return null;
            var found = Directory.EnumerateDirectories(sources).Select(d => Path.Combine(d, "target", "release"))
                .Where(d => File.Exists(Path.Combine(d, "vodka.exe"))).Take(2).ToList();
            return found.Count == 1 ? found[0] : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Whether the configured VODKA folder is the folder VODKA itself runs from.</summary>
    public bool VodkaFolderValid => Host == RuntimeHost.Vodka && File.Exists(Path.Combine(VodkaHome(), "vodka.exe"));

    public string VodkaExe => Path.Combine(VodkaHome(), "vodka.exe");

    public string? ModsFolderError => Host switch
    {
        RuntimeHost.Vodka when !VodkaFolderValid => "Choose the VODKA folder containing vodka.exe in Game Setup.",
        RuntimeHost.Custom when !Path.IsPathFullyQualified(CustomModsFolder) => "Choose an absolute mods folder in Game Setup.",
        _ => null
    };

    private static string VictoryHome()
    {
        var home = Environment.GetEnvironmentVariable("VICTORY_HOME");
        return string.IsNullOrWhiteSpace(home) ? Path.Combine(LocalAppData, "victory") : home;
    }

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFile) && JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsFile)) is { } settings) return settings;
        }
        catch
        {
            // A damaged settings file starts over with the defaults.
        }
        return new AppSettings();
    }

    private static readonly object Saving = new();

    public void Save()
    {
        lock (Saving)
        {
            Directory.CreateDirectory(DataFolder);
            // a file cut short would start over with the defaults
            File.WriteAllText(SettingsFile + ".new", JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(SettingsFile + ".new", SettingsFile, true);
        }
    }
}
