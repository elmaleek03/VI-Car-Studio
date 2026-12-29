using System.Text.Json;
using System.Text.Json.Nodes;

namespace GTA6TechStudio.Services;

/// <summary>A program that runs the game, by how it takes mods.</summary>
/// <param name="Programs">Its programs, the one its mods folder is beside first.</param>
/// <param name="Beside">Its mods folder is beside that program, wherever that is, so its folder has to be known.</param>
public sealed record Launcher(RuntimeHost Host, string Name, string[] Programs, bool Beside = false);

/// <summary>The launchers the mod loader works with, and what is particular about each (KNOWLEDGE.md, "Launchers").</summary>
public static class Launchers
{
    /// <summary>In the order they are offered in on Windows.</summary>
    public static readonly Launcher[] Windows =
    {
        new(RuntimeHost.Tequila, "Tequila", new[] { "tequila.exe" }, Beside: true),
        new(RuntimeHost.Vodka, "Vodka Continued", new[] { "vodka-continued.exe", "vodka.exe" }, Beside: true),
        new(RuntimeHost.Suspect, "Suspect", new[] { "Suspect-Launcher.exe", "suspect-classic.exe", "victory-suspect.exe" }),
        new(RuntimeHost.Darner, "Darner", new[] { "darner.exe" }),
        new(RuntimeHost.Coroq, "Coroq", new[] { "coroq-engine.exe", "Coroq.exe" }),
        new(RuntimeHost.Vcrr, "VCRR", new[] { "vcrr.exe", "vcrr-launcher.exe" }),
        new(RuntimeHost.Victory, "VIctory", new[] { "victory.exe" }),
        new(RuntimeHost.Custom, "Another one (pick its mods folder)", Array.Empty<string>())
    };

    /// <summary>Those a mod exported as one .dll is for, as they are named to the user.</summary>
    public const string ForDll = "Tequila, Vodka Continued, Suspect, Darner, Coroq or VCRR";

    public static Launcher Of(RuntimeHost host) => Windows.FirstOrDefault(l => l.Host == host) ?? new(host, host.ToString(), Array.Empty<string>());

    public static string NameOf(RuntimeHost host) => host == RuntimeHost.Custom ? "your launcher" : Of(host).Name;

    /// <summary>The launcher beside the game, if any.</summary>
    public static RuntimeHost? BesideGame(string folder) =>
        Windows.FirstOrDefault(l => l.Programs.Any(p => File.Exists(Path.Combine(folder, p))))?.Host;

    /// <summary>The one launcher that was used on this PC, by the folders they keep; null when that is none or several.</summary>
    public static RuntimeHost? Used()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        // what they make themselves, not the mods folder, which this app may have made
        bool Has(string home, params string[] own) => own.Any(o => Path.Exists(Path.Combine(local, home, o)));
        var found = new List<RuntimeHost>();
        if (Has("darner", "data", "cache")) found.Add(RuntimeHost.Darner);
        if (Has("Suspect", "launcher", "data") || Has("VIctorySuspect", "launcher", "data")) found.Add(RuntimeHost.Suspect);
        if (File.Exists(CoroqSettings)) found.Add(RuntimeHost.Coroq);
        if (Has("vcrr", "data", "cache")) found.Add(RuntimeHost.Vcrr);
        if (Has("victory", "data", "cache")) found.Add(RuntimeHost.Victory);
        return found.Count == 1 ? found[0] : null;
    }

    /// <summary>The folder of the launcher's program when <paramref name="folder"/> is that, or the "native" or "mods" folder in it; else as it is.</summary>
    public static string ProgramFolder(string folder, Launcher launcher)
    {
        folder = folder.Trim().Trim('"');
        if (folder.Length == 0) return folder;
        var at = Path.TrimEndingDirectorySeparator(folder);
        // Tequila's native folder holds a program of the same name, made of the game
        if (Path.GetFileName(at).ToLowerInvariant() is "native" or "mods" && Path.GetDirectoryName(at) is { } above && HasProgram(above, launcher)) return above;
        return folder;
    }

    public static bool HasProgram(string folder, Launcher launcher) => launcher.Programs.Any(p => File.Exists(Path.Combine(folder, p)));

    /// <summary>What still keeps installed mods from loading, and what to do about it. Null when nothing is known to.</summary>
    public static string? Blocked(AppSettings s)
    {
        if (s.ModsFolderError != null) return null;
        if (s.Host == RuntimeHost.Coroq && InCoroq(CoroqSettings, s.GameFolder, Vicerpf.LoaderDll) != true)
            return $"Coroq loads only mods that are switched on: open the game's Mods tab in Coroq and switch on {Vicerpf.LoaderDll}. Once is enough for all mods.";
        if (s.Host is RuntimeHost.Tequila && File.Exists(Path.Combine(s.ModsFolder, "all-off.txt")))
            return "All mods are switched off in Tequila: switch them on again on its Mods page.";
        if (s.Host is RuntimeHost.Tequila && File.Exists(Path.Combine(s.ModsFolder, "disabled", Vicerpf.LoaderDll)) && !File.Exists(Path.Combine(s.ModsFolder, Vicerpf.LoaderDll)))
            return $"{Vicerpf.LoaderDll} is switched off in Tequila: switch it on again on its Mods page.";
        return null;
    }

    /// <summary>What to tell once a mod is installed.</summary>
    public static string Next(string usual) => Blocked(App.Settings) ?? usual;

    internal static string CoroqSettings => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Coroq", "settings");

    /// <summary>Whether Coroq has the DLL <paramref name="name"/> switched on for the game in <paramref name="game"/>: in the game's own list
    /// when it has one, else in the common one. Null when its settings can't be read. They are only read: Coroq asks the player itself.</summary>
    internal static bool? InCoroq(string settings, string game, string name)
    {
        try
        {
            if (!File.Exists(settings) || JsonNode.Parse(File.ReadAllText(settings)) is not JsonObject all) return null;
            var list = all["mods"];
            foreach (var entry in all["library"] as JsonArray ?? new JsonArray())
            {
                if (entry is not JsonObject g || g["path"]?.GetValue<string>() is not { Length: > 0 } path || g["ownMods"]?.GetValue<bool>() != true) continue;
                // the game's program, or its folder
                if (game.Length > 0 && (Path.GetFullPath(path) + Path.DirectorySeparatorChar).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(game)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) { list = g["mods"]; break; }
            }
            return list is JsonArray names && names.Any(n => string.Equals(n?.GetValue<string>(), name, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or ArgumentException)
        {
            App.Log($"{settings}: {ex.Message}");
            return null;
        }
    }

    private static (string File, DateTime Time, bool Itself) _darner;

    /// <summary>Whether the darner.exe beside the game needs the starter (<see cref="Vicerpf.DarnerStarter"/>): versions before Darner loaded the mods folder itself.</summary>
    public static bool DarnerNeedsStarter(string game)
    {
        var exe = Path.Combine(game, "darner.exe");
        try
        {
            if (!File.Exists(exe)) return false;
            var time = File.GetLastWriteTimeUtc(exe);
            if (_darner.File != exe || _darner.Time != time) _darner = (exe, time, File.ReadAllBytes(exe).AsSpan().IndexOf("DARNER_NO_MODS"u8) >= 0);
            return !_darner.Itself;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { App.Log($"{exe}: {ex.Message}"); return false; }
    }
}
