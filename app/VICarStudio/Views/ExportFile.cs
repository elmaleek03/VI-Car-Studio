using GTA6TechStudio.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage.Pickers;

namespace GTA6TechStudio.Views;

/// <summary>The choice of the file a mod is exported to (<see cref="ModExport"/>), the same on every page that has it.</summary>
public static class ExportFile
{
    /// <summary>Asks at <paramref name="button"/> what the file is for, and goes on with .dll or .so.</summary>
    public static void Offer(FrameworkElement button, Func<string, Task> export)
    {
        var menu = new MenuFlyout();
        void Add(string text, string kind)
        {
            // a build without the other system's files can't make that one
            if (ModExport.Missing(kind) is { } missing) { App.Log($"no {kind} export: {missing} is missing"); return; }
            var item = new MenuFlyoutItem { Text = text };
            item.Click += async (_, _) => await export(kind);
            menu.Items.Add(item);
        }
        Add("For Windows launchers (.dll)…", ".dll");
        Add("For PengVIn on Linux (.so)…", ".so");
        if (menu.Items.Count == 0) menu.Items.Add(new MenuFlyoutItem { Text = "The files for this are missing: install VICS again", IsEnabled = false });
        menu.ShowAt(button);
    }

    public static async Task<string?> PickAsync(string name, string kind)
    {
        var picker = new FileSavePicker { SuggestedFileName = ModExport.IdOf(name) };
        WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindowHandle);
        picker.FileTypeChoices.Add(kind == ".dll" ? "Mod for Windows launchers" : "Mod for PengVIn", new List<string> { kind });
        return (await picker.PickSaveFileAsync())?.Path;
    }

    /// <summary>Null when written, else what is wrong.</summary>
    public static async Task<string?> WriteAsync(string folder, string file, Action<string>? log = null)
    {
        string? wrong = null;
        try { return wrong = await ModExport.WriteAsync(folder, file, log); }
        catch (Exception ex) { App.Log($"export {folder}: {ex}"); return wrong = ex.Message; }
        finally
        {
            // Windows' dialog makes an empty file at once
            if (wrong != null && new FileInfo(file) is { Exists: true, Length: 0 } empty) try { empty.Delete(); } catch (IOException) { }
        }
    }
}
