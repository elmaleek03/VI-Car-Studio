using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using GTA6TechStudio.Services;

namespace GTA6TechStudio;

/// <summary>A mod as an archive for people without Vice City Studio: its folder goes into PengVIn's mods folder and loads on its own
/// (pengvin/loader/src/shared.rs has the other half).</summary>
public static class ModExport
{
    private const string List = "vicerpf-mod.json";

    public static string Version => typeof(ModExport).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0";

    /// <summary>The folder's name in PengVIn, which is also what its Mods page knows the mod by.</summary>
    public static string IdOf(string name) => name.Equals(PengVin.Id, StringComparison.OrdinalIgnoreCase) ? name + "-mod" : name;

    /// <summary>Writes the mod in <paramref name="folder"/> to the archive <paramref name="to"/>. Null when done, else what is wrong.</summary>
    public static async Task<string?> WriteAsync(string folder, string name, string to, Action<string>? log = null)
    {
        if (!ModActions.HasGameFiles(folder)) return "Nothing in this mod changes the game's files.";
        if (await ModInstaller.ReadyAsync(folder, log) is { } wrong) return wrong;
        log?.Invoke("Packing…");
        var part = to + ".partial";
        try
        {
            await Task.Run(() => Pack(folder, IdOf(name), part));
            File.Move(part, to, true);
            return null;
        }
        finally { File.Delete(part); }
    }

    /// <summary>What to tell once it is written.</summary>
    public static string HowTo(string file) => $"{file} ({new FileInfo(file).Length / 1e6:0} MB)\nTo use it: unpack it into PengVIn's mods folder, switch it on in the Mods tab, start the game.";

    private static void Pack(string folder, string id, string to)
    {
        var list = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, List)))!;
        var files = list["files"]!.AsArray().Select(f => f!.GetValue<string>()).ToList();
        using var zip = new ZipArchive(File.Create(to), ZipArchiveMode.Create);
        // the permissions of a file on Linux, in the upper half
        void Mode(ZipArchiveEntry e, bool runs) => e.ExternalAttributes = Convert.ToInt32(runs ? "100755" : "100644", 8) << 16;
        void Add(string from, string at, bool runs = false) => Mode(zip.CreateEntryFromFile(from, $"{id}/{at}", CompressionLevel.Optimal), runs);
        void Text(string text, string at)
        {
            var e = zip.CreateEntry($"{id}/{at}");
            Mode(e, false);
            using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
            w.Write(text.ReplaceLineEndings("\n"));
        }
        Text($"""
            name = "{id}"
            version = "1.0"
            author = ""
            description = "Made with Vice City Studio. The game's own files are never changed."
            library = "{PengVin.Loader}"
            abi = "1.8"

            """, PengVin.Manifest);
        Text(ReadMe(id, list["build"]?.GetValue<string>() ?? ""), "README.md");
        Add(ToolRunner.ToolPath(PengVin.Loader), PengVin.Loader, true);
        Add(ToolRunner.ToolPath("vicerpf"), "vicerpf-" + Version, true);
        foreach (var licence in new[] { "LICENSE", "LICENSE.pengvin-mod", "LICENSE.vicerpf" })
            if (Path.Combine(AppContext.BaseDirectory, licence) is var l && File.Exists(l)) Add(l, licence);
        Add(Path.Combine(folder, List), $"mod/{List}");
        foreach (var f in files) Add(Path.Combine(folder, f), "mod/" + f);
    }

    private static string ReadMe(string id, string build) => $"""
        # {id}

        A mod for GTA VI on PengVIn, for game version {build}. Nothing else is needed.

        1. Put the folder `{id}` into PengVIn's mods folder (`~/.local/share/PengVIn/mods`).
        2. Switch it on in PengVIn's Mods tab.
        3. Start the game.

        The first start takes some seconds longer: the mod is combined with your copy of the game. That happens again only when your mods or the game change. The game's own files are never changed; switch the mod off, or delete its folder, and it is gone.

        Several of these mods work together. When two change the same thing, the one later in the alphabet wins.

        The mods folder has to be on a drive with a Linux file system (ext4, Btrfs, XFS, F2FS), not exFAT, FAT32 or a network drive. The system needs glibc 2.39 or newer (Ubuntu 24.04, Fedora 40, Arch).

        If it doesn't load, the reason is in `.pengvin/logs` in the mods folder.

        Made with Vice City Studio {Version}. The loader and `vicerpf` in this folder are free software, see the LICENSE files.

        """;
}
