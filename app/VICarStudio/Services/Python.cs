namespace GTA6TechStudio.Services;

/// <summary>The Python that runs plugins: the one that comes with the app, or one on this PC.</summary>
internal static class Python
{
    internal static string? Find()
    {
        var bundled = Path.Combine(ToolRunner.ToolsFolder, "python", "python.exe");
        if (File.Exists(bundled)) return bundled;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = Path.Combine(dir.Trim(), "python.exe");
            if (File.Exists(p) && !p.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase)) return p;
        }
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Python");
        if (Directory.Exists(local))
            // Python313 before Python39
            return Directory.GetDirectories(local, "Python3*").OrderByDescending(d => int.TryParse(new string(Path.GetFileName(d)["Python3".Length..].TakeWhile(char.IsAsciiDigit).ToArray()), out var n) ? n : 0)
                .Select(d => Path.Combine(d, "python.exe")).FirstOrDefault(File.Exists);
        return null;
    }
}
