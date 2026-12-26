using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using GTA6TechStudio.Services;

namespace GTA6TechStudio;

/// <summary>A mod as one file for people without Vice City Studio, that loads on its own: a .so for PengVIn ("Add a mod" takes it), or
/// a .dll for VODKA and the other Windows ports with a mods folder. It is the loader with the mod's files and vicerpf behind it
/// (read by pengvin/loader/src/carried.rs, and by modloader/shared.cpp and vicerpf's shared.rs).</summary>
public static class ModExport
{
    private const string List = "vicerpf-mod.json";
    /// <summary>The largest file PengVIn's "Add a mod" takes.</summary>
    internal const long Most = 256L << 20;

    public static string Version => typeof(ModExport).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0";

    /// <summary>The file's name without .so, which is what PengVIn's Mods page knows the mod by.</summary>
    public static string IdOf(string name) => name.Equals(PengVin.Id, StringComparison.OrdinalIgnoreCase) ? name + "-mod" : name;

    /// <summary>Writes the mod in <paramref name="folder"/> to the library <paramref name="to"/>. Null when done, else what is wrong.</summary>
    public static async Task<string?> WriteAsync(string folder, string to, Action<string>? log = null)
    {
        if (!ModActions.HasGameFiles(folder)) return "Nothing in this mod changes the game's files.";
        bool dll = IsDll(to);
        if (!dll && Path.GetExtension(to) != ".so" || Path.GetFileName(to).StartsWith('.')) return "The file's name has to end in .so for PengVIn, or in .dll for VODKA.";
        if (dll && Taken.Contains(Path.GetFileNameWithoutExtension(to), StringComparer.OrdinalIgnoreCase)) return "Another program has that name: take another one.";
        if (dll && new[] { WindowsLoader, WindowsBuilder }.FirstOrDefault(f => !File.Exists(f)) is { } missing) return $"{missing} is missing. Unpack Vice City Studio again.";
        if (!dll && IdOf(Path.GetFileNameWithoutExtension(to)) != Path.GetFileNameWithoutExtension(to)) return "Vice City Studio has that name in PengVIn itself: take another one.";
        if (await ModInstaller.ReadyAsync(folder, log) is { } wrong) return wrong;
        log?.Invoke("Packing…");
        await PutAsync(folder, to);
        return null;
    }

    /// <summary>Writes the file, of a mod that is known to be good.</summary>
    internal static async Task PutAsync(string folder, string to)
    {
        var part = to + ".partial";
        try
        {
            await Task.Run(() => Pack(folder, Path.GetFileNameWithoutExtension(to), part, IsDll(to)));
            File.Move(part, to, true);
        }
        finally { File.Delete(part); }
    }

    internal static bool IsDll(string file) => Path.GetExtension(file) == ".dll";

    // what runs on the Windows PC (modloader/build-windows.ps1 makes them)
    internal static string WindowsLoader => Path.Combine(ToolRunner.ToolsFolder, "windows", "vicerpf_mods.dll");
    internal static string WindowsBuilder => Path.Combine(ToolRunner.ToolsFolder, "windows", "vicerpf.exe");
    /// <summary>Names in a mods folder that the ports, or the studio's own loader, know as something else.</summary>
    private static readonly string[] Taken = { "vicerpf_mods", "vicehook", "vise_core", "winmm", "xinput1_4", "sdl3", "d3d12core", "mfgunlocker", "virage", "kernel32", "ntdll", "user32" };

    /// <summary>The version as one number, a later one larger: 0.7.0-linux.10 is 0, 7, 0 and 10, 16 bits each.</summary>
    internal static ulong Number(string version)
    {
        var parts = version.Split('.', '-').Where(p => ushort.TryParse(p, out _)).Select(ulong.Parse).Concat(new ulong[4]).Take(4).ToArray();
        return parts[0] << 48 | parts[1] << 32 | parts[2] << 16 | parts[3];
    }

    /// <summary>What to tell once it is written.</summary>
    public static string HowTo(string file)
    {
        long size = new FileInfo(file).Length;
        if (IsDll(file)) return $"{file} ({size / 1e6:0} MB)\nTo use it on Windows: copy this file into the mods folder of VODKA (Mods, Folders, Open folder), start the game.";
        return $"{file} ({size / 1e6:0} MB)\nTo use it: " + (size <= Most ? "in PengVIn's Mods tab press Add a mod, choose this file" : "copy this file into PengVIn's mods folder (it is too large for Add a mod)") + ", switch it on, start the game.";
    }

    private static void Pack(string folder, string id, string to, bool dll)
    {
        var list = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, List)))!;
        using var file = File.Create(to);
        using (var loader = File.OpenRead(dll ? WindowsLoader : ToolRunner.ToolPath(PengVin.Loader))) loader.CopyTo(file);
        long tool = file.Position;
        // the Windows loader takes its builder out by itself, before anything can unpack
        if (dll) using (var builder = File.OpenRead(WindowsBuilder)) builder.CopyTo(file);
        long at = file.Position;
        using (var zip = new GZipStream(file, CompressionLevel.Optimal, leaveOpen: true))
        using (var w = new BinaryWriter(zip))
        {
            void Entry(string path, DateTime time, Stream from)
            {
                var name = Encoding.UTF8.GetBytes(path);
                w.Write(name.Length); w.Write(name);
                w.Write((ulong)Math.Max(0, (time - DateTime.UnixEpoch).Ticks) * 100); w.Write((ulong)from.Length);
                w.Flush();
                from.CopyTo(zip);
            }
            void Add(string from, string path) { using var f = File.OpenRead(from); Entry(path, File.GetLastWriteTimeUtc(from), f); }
            w.Write("vcs1"u8);
            // first: the loader looks for the newest among several mods
            if (!dll)
            {
                Add(ToolRunner.ToolPath("vicerpf"), "vicerpf-" + Version);
                Entry("README.md", DateTime.UtcNow, new MemoryStream(Encoding.UTF8.GetBytes(ReadMe(id, list["build"]?.GetValue<string>() ?? "").ReplaceLineEndings("\n"))));
            }
            foreach (var licence in new[] { "LICENSE", "LICENSE.pengvin-mod", "LICENSE.vicerpf" })
                if (Path.Combine(AppContext.BaseDirectory, licence) is var l && File.Exists(l)) Add(l, licence);
            Add(Path.Combine(folder, List), $"mod/{List}");
            foreach (var f in list["files"]!.AsArray().Select(f => f!.GetValue<string>())) Add(Path.Combine(folder, f), "mod/" + f);
            w.Write(0);
        }
        long end = file.Position;
        file.Write(dll ? "VCSDLL01"u8 : "VCSCAR01"u8);
        if (dll) foreach (var n in new[] { Number(Version), (ulong)tool, (ulong)(at - tool) }) file.Write(BitConverter.GetBytes(n));
        file.Write(BitConverter.GetBytes(at));
        file.Write(BitConverter.GetBytes(end - at));
    }

    private static string ReadMe(string id, string build) => $"""
        # {id}

        A mod for GTA VI on PengVIn, for game version {build}. Nothing else is needed.

        The first start takes some seconds longer: the mod is combined with your copy of the game. That happens again only when your mods or the game change. The game's own files are never changed; switch the mod off, or delete it, and it is gone.

        Several of these mods work together. When two change the same thing, the one later in the alphabet wins.

        PengVIn's mods folder has to be on a drive with a Linux file system (ext4, Btrfs, XFS, F2FS), not exFAT, FAT32 or a network drive. The system needs glibc 2.39 or newer (Ubuntu 24.04, Fedora 40, Arch).

        If it doesn't load, the reason is in `.pengvin/logs` in the mods folder.

        Made with Vice City Studio {Version}. Its loader and `vicerpf`, both in this mod, are free software under the GPL 3.0 and the licenses in `third_party` of its source: https://github.com/DVS-code/Vice-City-Studio

        """;
}
