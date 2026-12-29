using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;

namespace GTA6TechStudio.Services;

/// <summary>Puts a new version in this one's folder. It is unpacked beside it; a small script changes the two over once the app is closed, starts
/// the new one, and puts the old one back if that doesn't open its window.</summary>
public static partial class Updates
{
    private const string Program = "vi-car-studio", FileList = "files.txt", Stage = ".vi-car-studio-update-";

    private static string Here => AppContext.BaseDirectory.TrimEnd('/');

    /// <summary>Why this copy can't be updated by itself; null: it can.</summary>
    public static string? Hindrance()
    {
        if (!File.Exists(Path.Combine(Here, FileList)) || !File.Exists(Path.Combine(Here, Program)) || Path.GetDirectoryName(Here) is not { } above)
            return "This copy wasn't unpacked from a release, so it can't update itself.";
        try
        {
            var probe = Path.Combine(above, Stage + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(probe);
            Directory.Delete(probe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return $"VICS can't write to {above}, where its folder is."; }
        return Running() ? "Another window of VICS, or one of its tools, is still running. Close it first." : null;
    }

    /// <summary>Whether something else runs from this folder.</summary>
    private static bool Running()
    {
        foreach (var p in Directory.EnumerateDirectories("/proc"))
        {
            if (!int.TryParse(Path.GetFileName(p), out int id) || id == Environment.ProcessId) continue;
            try { if (File.ResolveLinkTarget(Path.Combine(p, "exe"), false)?.FullName.StartsWith(Here + "/") == true) return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // another user's, or gone
        }
        return false;
    }

    /// <summary>Unpacks a downloaded version beside this one and makes sure it is whole. Returns its folder.</summary>
    public static string Unpack(string archive)
    {
        var above = Path.GetDirectoryName(Here)!;
        // what an update that was never finished left; one that holds an old version stays
        foreach (var left in Directory.EnumerateDirectories(above, Stage + "*"))
            if (!Directory.Exists(Path.Combine(left, "old"))) Directory.Delete(left, true);
        var stage = Path.Combine(above, Stage + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(stage);
        try
        {
            using (var file = File.OpenRead(archive))
            using (var unzipped = new GZipStream(file, CompressionMode.Decompress))
                TarFile.ExtractToDirectory(unzipped, stage, false);
            var made = Path.Combine(stage, Program);
            var list = Path.Combine(made, FileList);
            if (!File.Exists(list) || !File.Exists(Path.Combine(made, Program)) || File.ReadLines(list).Any(f => !File.Exists(Path.Combine(made, f))))
                throw new InvalidDataException("The new version isn't complete.");
            File.Delete(archive);
            return made;
        }
        catch { Directory.Delete(stage, true); throw; }
    }

    /// <summary>What lies in this folder and didn't come with the app: it moves along. A folder with nothing of the app's counts as one.</summary>
    internal static List<string> Added(string folder)
    {
        var ours = File.ReadLines(Path.Combine(folder, FileList)).ToHashSet();
        var dirs = ours.SelectMany(f => Above(f)).ToHashSet();
        var found = new List<string>();
        void Look(string at)
        {
            foreach (var e in new DirectoryInfo(Path.Combine(folder, at)).EnumerateFileSystemInfos())
            {
                var name = at.Length == 0 ? e.Name : $"{at}/{e.Name}";
                if (ours.Contains(name)) continue;
                if (e is DirectoryInfo && e.LinkTarget == null && dirs.Contains(name)) Look(name);
                else if (!name.Contains('\n')) found.Add(name);
            }
        }
        Look("");
        return found;

        static IEnumerable<string> Above(string file)
        {
            for (int i = file.IndexOf('/'); i > 0; i = file.IndexOf('/', i + 1)) yield return file[..i];
        }
    }

    // $1 the app's folder, $2 the new version, $3 the folder both changes happen in, $4 the app's process, $5 the log.
    // The old version goes file by file, by its own list: whatever else is in its folder is never deleted.
    private const string Change = """
        trap '' HUP
        exec >>"$5" 2>&1 </dev/null
        here=$1 new=$2 stage=$3 old=$3/old
        cd / || exit 1
        while kill -0 "$4" 2>/dev/null; do
            grep -q '^State:[[:space:]]*Z' "/proc/$4/status" 2>/dev/null && break
            sleep 0.2
        done
        echo "$(date) changing $here"
        back() { echo "the old version stays: $1"; "$here/vi-car-studio" --update-failed & exit 1; }
        mv -- "$here" "$old" || back "its folder can't be moved"
        mv -- "$new" "$here" || { mv -- "$old" "$here"; back "the new folder can't be moved"; }
        "$here/vi-car-studio" --updated "$stage/started" &
        child=$!
        n=0
        while [ ! -e "$stage/started" ]; do
            if ! kill -0 "$child" 2>/dev/null; then
                [ -e "$stage/started" ] && break
                mv -- "$here" "$stage/new-failed" && mv -- "$old" "$here" && rm -rf -- "$stage/new-failed"
                rm -f -- "$stage/added" "$stage/old-files"
                rmdir -- "$stage"
                back "the new one didn't start"
            fi
            n=$((n + 1))
            [ $n -gt 600 ] && { echo "no window after two minutes; the old version is in $old"; exit 1; }
            sleep 0.2
        done
        while IFS= read -r f; do
            [ -e "$here/$f" ] && continue
            mkdir -p -- "$(dirname -- "$here/$f")" && mv -- "$old/$f" "$here/$f"
        done < "$stage/added"
        while IFS= read -r f; do rm -f -- "$old/$f"; done < "$stage/old-files"
        find "$old" -depth -type d -exec rmdir -- {} \; 2>/dev/null
        [ -e "$old" ] && echo "left in $old: files with a name the new version has too" || rm -f -- "$stage/added" "$stage/old-files" "$stage/started"
        rmdir -- "$stage" 2>/dev/null
        echo "$(date) done"
        """;

    /// <summary>Starts the script that changes the versions over when this process has ended.</summary>
    public static void Finish(string made)
    {
        var stage = Path.GetDirectoryName(made)!;
        File.WriteAllText(Path.Combine(stage, "added"), string.Concat(Added(Here).Select(f => f + "\n")));
        File.Copy(Path.Combine(Here, FileList), Path.Combine(stage, "old-files"), true);
        var p = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
        foreach (var a in new[] { "-c", Change.ReplaceLineEndings("\n"), "vics-update", Here, made, stage, $"{Environment.ProcessId}", Path.Combine(AppSettings.DataFolder, "updates", "update.log") }) p.ArgumentList.Add(a);
        Process.Start(p);
    }
}
