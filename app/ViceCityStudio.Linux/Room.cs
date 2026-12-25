using GTA6TechStudio.Services;

namespace GTA6TechStudio;

/// <summary>Under PengVIn each archive a mod changes is a whole copy: a car's is 81 GB. That is asked before, not found out after.</summary>
internal static class Room
{
    /// <summary>What installing a mod copies out of the game, in bytes: the archives it is the first to change.</summary>
    public static long Needed(string folder) => Directory.EnumerateDirectories(folder, "*.rpf").Select(d => Path.GetFileName(d)!)
        .Where(n => !File.Exists(Path.Combine(App.Settings.ModsFolder, "rpf", n))).Select(n => new FileInfo(Path.Combine(App.Settings.GameFolder, n))).Where(f => f.Exists).Sum(f => f.Length);

    /// <summary>False when the user would rather not.</summary>
    public static async Task<bool> AskAsync(string folder)
    {
        long need = Needed(folder);
        if (need < 5_000_000_000) return true;
        return await App.ConfirmAsync($"This takes {need / 1e9:0} GB", $"Mods for PengVIn are whole copies of the game's archives they change. This is the first mod that changes these, so {need / 1e9:0} GB are copied to {App.Settings.ModsFolder}. "
            + "It takes a while. More mods that change the same archives need no more room, and uninstalling gives it back.", "Install");
    }
}
