using System.IO.Compression;

namespace GTA6TechStudio.Services;

/// <summary>Packs of cars as they are downloaded. A .zip is read here; .7z and .rar need one of the programs that Linux has for them.</summary>
internal static class Unpacking
{
    private static bool Wanted(string name) => Path.GetExtension(name).ToLowerInvariant() is ".yft" or ".ytd" or ".awc" or ".kn5"
        || IsSkin(name.Replace('\\', '/'))
        || Path.GetExtension(name).Equals(".meta", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(name).Contains("carvariations", StringComparison.OrdinalIgnoreCase);

    /// <summary>A picture of an Assetto Corsa car's skin: cars/NAME/skins/SKIN/NAME.dds.</summary>
    private static bool IsSkin(string path) => Path.GetExtension(path).ToLowerInvariant() is ".dds" or ".png" or ".jpg" && $"/{path}".Contains("/skins/", StringComparison.OrdinalIgnoreCase);

    /// <summary>The program and what it is told to unpack all of a pack into a folder.</summary>
    private static readonly (string Program, Func<string, string, string[]> Args)[] Programs =
    {
        ("bsdtar", (pack, to) => new[] { "-xf", pack, "-C", to }),
        ("7zz", (pack, to) => new[] { "x", "-y", "-o" + to, "--", pack }),
        ("7z", (pack, to) => new[] { "x", "-y", "-o" + to, "--", pack }),
        ("unrar", (pack, to) => new[] { "x", "-y", "-p-", "--", pack, to + "/" }),
        ("unar", (pack, to) => new[] { "-q", "-f", "-o", to, pack }),
    };

    private static string? Find(string program) => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Where(d => d.Length > 0).Select(d => Path.Combine(d, program)).FirstOrDefault(File.Exists);

    /// <summary>Puts a pack's models, textures, sounds and list of colours into a folder; nothing else of it stays there.</summary>
    public static async Task CarAsync(string pack, string folder)
    {
        bool inner = false;
        if (Path.GetExtension(pack).Equals(".zip", StringComparison.OrdinalIgnoreCase)) inner = await Task.Run(() => Zip(pack, folder));
        else
        {
            var tried = new List<string>();
            bool done = false;
            foreach (var (program, args) in Programs)
            {
                if (program == "unrar" && !pack.EndsWith(".rar", StringComparison.OrdinalIgnoreCase) || Find(program) is not { } at) continue;
                var said = await ToolRunner.RunAsync(at, args(pack, folder));
                if (done = said.Ok) break;
                tried.Add($"{program}: {said.Combined}");
            }
            if (!done)
            {
                foreach (var t in tried) App.Log($"unpacking {pack}: {t}");
                throw new InvalidDataException(tried.Count == 0
                    ? $"Nothing on this computer unpacks {Path.GetExtension(pack)} files. Install 7-Zip (the package 7zip or p7zip), or unpack it yourself and choose the car's .yft or .kn5 file."
                    : "It could not be unpacked. Unpack it yourself and choose the car's .yft or .kn5 file.");
            }
            inner = await Task.Run(() => Tidy(folder));
        }
        if (!Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any(f => Path.GetExtension(f).ToLowerInvariant() is ".yft" or ".kn5"))
            throw new InvalidDataException(inner ? "Its car is inside an .rpf, for GTA V's story mode. Use the FiveM version of the car, which has .yft and .ytd files." : "There is no car (.yft or .kn5) in it.");
    }

    /// <summary>Whether there is an .rpf in it.</summary>
    private static bool Zip(string pack, string folder)
    {
        using var zip = ZipFile.OpenRead(pack);
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        foreach (var x in zip.Entries.Where(x => Wanted(x.FullName)))
        {
            // packs made on Windows can have its separators
            var to = Path.GetFullPath(Path.Combine(folder, x.FullName.Replace('\\', '/')));
            if (!to.StartsWith(root, StringComparison.Ordinal)) continue;   // a name that leads out of the folder
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            x.ExtractToFile(to, overwrite: true);
        }
        return zip.Entries.Any(x => x.FullName.EndsWith(".rpf", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Takes out what isn't a car's, links first: they could lead anywhere.</summary>
    private static bool Tidy(string folder)
    {
        bool inner = false;
        foreach (var f in new DirectoryInfo(folder).EnumerateFileSystemInfos().ToList())
        {
            if (f.LinkTarget != null) f.Delete();
            else if (f is DirectoryInfo d) inner |= Tidy(d.FullName);
            else if (!Wanted(f.FullName)) { inner |= f.Extension.Equals(".rpf", StringComparison.OrdinalIgnoreCase); f.Delete(); }
        }
        return inner;
    }
}
