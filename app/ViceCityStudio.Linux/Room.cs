using GTA6TechStudio.Services;

namespace GTA6TechStudio;

/// <summary>Mods are installed small. Where they can't be, each archive a mod changes is a whole copy: a car's is 81 GB. That is asked before,
/// not found out after.</summary>
internal static class Room
{
    /// <summary>What installing a mod copies out of the game, in bytes: the archives it is the first to change. Nothing when it is installed small.</summary>
    public static long Needed(string folder) => Vicerpf.Small ? 0 : Copied(folder);

    internal static long Copied(string folder) => Directory.EnumerateDirectories(folder, "*.rpf").Select(d => Path.GetFileName(d)!)
        .Where(n => !File.Exists(Path.Combine(App.Settings.ModsFolder, "rpf", n))).Select(n => new FileInfo(Path.Combine(App.Settings.GameFolder, n))).Where(f => f.Exists).Sum(f => f.Length);

    /// <summary>False when the user would rather not.</summary>
    public static async Task<bool> AskAsync(string folder)
    {
        // an older loader can't read small installs: it is brought up to date first
        Vicerpf.RefreshLoader();
        long need = Needed(folder);
        if (need < 5_000_000_000) return true;
        var why = App.Settings.FullCopies ? "Whole copies are switched on in Game Setup." : "The drive of the mods folder can't hold small installs. One with ext4, Btrfs or XFS can.";
        return await App.ConfirmAsync($"This takes {need / 1e9:0} GB", $"{why} So {need / 1e9:0} GB of the game's archives are copied to {App.Settings.ModsFolder}. "
            + "More mods that change the same archives need no more room, and uninstalling gives it back.", "Install");
    }
}
