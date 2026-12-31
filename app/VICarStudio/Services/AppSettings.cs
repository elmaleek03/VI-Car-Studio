using System.Text.Json;

namespace GTA6TechStudio.Services;

/// <summary>Which compatibility layer runs the game: it decides where the mod loader and rebuilt archives go.</summary>
public enum RuntimeHost
{
    Darner,
    Victory,
    Custom,
    /// <summary>Vodka Continued, and VODKA before it: the mods folder is beside the program picked in Game Setup (or found).</summary>
    Vodka,
    /// <summary>The PengVIn port (Linux): mods go into the package of the studio's own loader in its mods folder (<see cref="PengVin"/>).</summary>
    PengVIn,
    // kept in the settings by number: new ones go to the end
    /// <summary>Tequila: its mods folder is beside tequila.exe, as with Vodka.</summary>
    Tequila,
    Suspect,
    /// <summary>Coroq loads only the mods switched on in it (<see cref="Launchers.Blocked"/>).</summary>
    Coroq,
    Vcrr
}

/// <summary>The app's settings, kept as JSON in %LOCALAPPDATA%\VICS - VI Car Studio\settings.json.</summary>
public sealed class AppSettings
{
    public static string DataFolder { get; } = Environment.GetEnvironmentVariable("VCS_DATA") is { Length: > 0 } own
        // (its path even when it isn't there yet, as on a new Linux account: else it would be the folder the app was started from)
        ? own : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "VICS - VI Car Studio");

    private static string DocumentsFolder { get; } = Environment.GetEnvironmentVariable("VCS_DOCUMENTS") is { Length: > 0 } own
        ? own : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private static string OwnFolder => Path.Combine(DocumentsFolder, "VICS - VI Car Studio");

    private static string SettingsFile => Path.Combine(DataFolder, "settings.json");

    /// <summary>The folder holding game_scarlett_master.exe and the .rpf archives.</summary>
    public string GameFolder { get; set; } = "";

    public RuntimeHost Host { get; set; } = OperatingSystem.IsWindows() ? RuntimeHost.Darner : RuntimeHost.PengVIn;

    /// <summary>Only used when <see cref="Host"/> is Custom.</summary>
    public string CustomModsFolder { get; set; } = "";

    /// <summary>The folder of Vodka Continued (or VODKA); its mods folder is beside that program.</summary>
    public string VodkaFolder { get; set; } = "";

    /// <summary>The folder holding tequila.exe.</summary>
    public string TequilaFolder { get; set; } = "";

    /// <summary>The folder picked for the chosen launcher, when its mods folder is beside its program (<see cref="Launcher.Beside"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string LauncherFolder
    {
        get => Host == RuntimeHost.Tequila ? TequilaFolder : Host == RuntimeHost.Vodka ? VodkaFolder : "";
        set { if (Host == RuntimeHost.Tequila) TequilaFolder = value; else if (Host == RuntimeHost.Vodka) VodkaFolder = value; }
    }

    /// <summary>PengVIn's mods folder, when it isn't the one its settings name.</summary>
    public string PengVinModsFolder { get; set; } = "";

    /// <summary>Scans, previews and exports (never inside the game folder).</summary>
    public string WorkFolder { get; set; } = Path.Combine(DataFolder, "work");

    /// <summary>Where new mod folders are created.</summary>
    public string ProjectsFolder { get; set; } = Path.Combine(OwnFolder, "Mods");

    /// <summary>The mod the editors save into.</summary>
    public string EditMod { get; set; } = "my-mod";

    /// <summary>The ids of the plugins that are turned on.</summary>
    public List<string> Plugins { get; set; } = new();

    /// <summary>Where the plugins are, a folder each.</summary>
    public static string PluginsFolder { get; } = Environment.GetEnvironmentVariable("VCS_DATA") is { Length: > 0 }
        ? Path.Combine(DataFolder, "Plugins") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VICS - VI Car Studio", "Plugins");

    public bool ShowGrid { get; set; } = true;
    /// <summary>Whether the 3D views of cars show them rendered in a workshop.</summary>
    public bool RenderCars { get; set; }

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
        RuntimeHost.Vodka or RuntimeHost.Tequila => Path.Combine(LauncherHome(), "mods"),
        RuntimeHost.Suspect => Path.Combine(SuspectHome(), "mods"),
        RuntimeHost.Coroq => Path.Combine(LocalAppData, "Coroq", "mods"),
        RuntimeHost.Vcrr => Path.Combine(LocalAppData, "vcrr", "mods"),
        RuntimeHost.PengVIn => PengVin.Package,
        _ => CustomModsFolder
    };

    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    private static string DarnerHome()
    {
        var home = Environment.GetEnvironmentVariable("DARNER_HOME");
        return string.IsNullOrWhiteSpace(home) ? Path.Combine(LocalAppData, "darner") : home;
    }

    /// <summary>The folder of a launcher that loads the mods beside its program.</summary>
    private string LauncherHome()
    {
        var launcher = Launchers.Of(Host);
        // The folder picked in Game Setup first. VODKA reads no VODKA_HOME, so that variable is only a fallback for setups
        // that set it themselves.
        if (!string.IsNullOrWhiteSpace(LauncherFolder)) return Launchers.ProgramFolder(LauncherFolder, launcher);
        if (Host == RuntimeHost.Vodka && Environment.GetEnvironmentVariable("VODKA_HOME") is { } home && !string.IsNullOrWhiteSpace(home)) return home.Trim().Trim('"');
        // Some portable installs keep the program beside the game.
        if (Launchers.HasProgram(GameFolder, launcher)) return GameFolder;
        // AmericasLauncher builds VODKA from source and runs it from there.
        if (Host == RuntimeHost.Vodka && LauncherVodka() is { } built) return built;
        return Path.Combine(LocalAppData, Host == RuntimeHost.Vodka ? "VODKA" : launcher.Name);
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

    /// <summary>Whether the folder of the chosen launcher holds its program; true for those that don't need one.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool LauncherFolderValid => Launchers.Of(Host) is not { Beside: true } l || Launchers.HasProgram(LauncherHome(), l);

    public string? ModsFolderError => Host switch
    {
        RuntimeHost.Vodka or RuntimeHost.Tequila when !LauncherFolderValid => $"Choose the folder with {Launchers.Of(Host).Programs[0]} in Game Setup.",
        RuntimeHost.Custom when !Path.IsPathFullyQualified(CustomModsFolder) => "Choose an absolute mods folder in Game Setup.",
        _ => null
    };

    /// <summary>The first name a variable or today's Suspect gives it; the one up to 2.4.0 while only that is there.</summary>
    private static string SuspectHome()
    {
        foreach (var name in new[] { "SUSPECT_HOME", "VICTORY_SUSPECT_HOME" })
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } home) return home;
        string now = Path.Combine(LocalAppData, "Suspect"), before = Path.Combine(LocalAppData, "VIctorySuspect");
        return !Directory.Exists(now) && Directory.Exists(before) ? before : now;
    }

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
