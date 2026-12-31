using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
#if DEBUG
// Drives the page without a mouse, for tests on a desktop nobody sees: VCS_TEST names a file of commands, one a line.
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using GTA6TechStudio.Services;

namespace GTA6TechStudio.Views;

public sealed partial class PartsPage
{
    public static async Task RunTestAsync(string file)
    {
        var log = file + ".log";
        void Say(string t) => File.AppendAllText(log, t + "\n");
        File.WriteAllText(log, "");
        // Report constructor and XAML failures even before the first command.
        try
        {
            ShellPage.Current.Navigate(typeof(PartsPage));
            await Task.Delay(1500);
        }
        catch (Exception ex) { Say($"FAILED starting Parts: {ex}"); }
        if (ShellPage.Current.TestPage is not PartsPage page)
        {
            Say($"FAILED starting Parts, got {ShellPage.Current.TestPage?.GetType().Name}");
            Say("END");
            return;
        }
        foreach (var line in File.ReadAllLines(file))
        {
            var a = line.Split('|', StringSplitOptions.TrimEntries);
            if (a[0].Length == 0) continue;
            var current = ShellPage.Current.TestPage as PartsPage ?? page;
            var took = System.Diagnostics.Stopwatch.StartNew();
            try { Say($"{line}: {await current.TestStepAsync(a, Path.GetDirectoryName(file)!)} [{took.Elapsed.TotalSeconds:0.0} s]"); }
            catch (Exception ex) { Say($"{line}: FAILED {ex} [{took.Elapsed.TotalSeconds:0.0} s]"); }
            await Task.Delay(300);
        }
        Say("END");
    }

    private static FileEditorPage Files => (FileEditorPage)ShellPage.Current.TestPage;

    private static float F(string s) => float.Parse(s, CultureInfo.InvariantCulture);

    private async Task<string> TestStepAsync(string[] a, string folder)
    {
        PartState Part(string n) => _project!.Parts.LastOrDefault(p => p.OnCar && !p.Hidden && p.Label == n) ?? _project.Parts.Last(p => p.Bone == n || p.Label == n);
        switch (a[0])
        {
            case "open":   // open | <vehicle> | <RRGGBB on the screen it is shown in>
                await OpenAsync((await Vehicles.AllAsync()).First(v => v.Name == a[1]), a.Length > 2 ? VehiclePaint.Linear(a[2]) : null);
                return $"{_project!.Parts.Length} parts, {_rows.Count} listed";
            case "select": Select(Part(a[1]).Id, a.Length > 2); break;
            case "mode": SetMode(Enum.Parse<GizmoMode>(a[1])); break;
            case "frame": FrameSelected(); break;
            case "look":   // look | <yaw>,<pitch>,<distance>,<x>,<y>,<z>
            {
                var v = a[1].Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                _orbit.Look(v[0], v[1], v[2], new(v[3], v[4], v[5]));
                break;
            }
            case "colour":   // colour | <RRGGBB on the screen, or nothing for the game's> | <RRGGBB of its shine> | <its finish>
                SetPaint(a.Length > 1 && a[1].Length == 6 ? a[1] : null);
                if (a.Length > 2) SetShine(a[2].Length == 6 ? a[2] : null);
                if (a.Length > 3) SetCoat(PaintCoat.Of(a[3])?.Id);
                return PaintText.Text;
            case "paint-colours":   // paint-colours | <file>: a picture of what the button opens, and how much of it is seen
            {
                PaintButton.Flyout.ShowAt(PaintButton);
                await Task.Delay(900);
                var picture = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
                await picture.RenderAsync(PaintColours);
                var bytes = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.ToArray(await picture.GetPixelsAsync());
                using (var stream = File.Create(a[1]))
                {
                    var png = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, stream.AsRandomAccessStream());
                    png.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied, (uint)picture.PixelWidth, (uint)picture.PixelHeight, 96, 96, bytes);
                    await png.FlushAsync();
                }
                Microsoft.UI.Xaml.DependencyObject at = PaintColours;
                while (at is not null and not ScrollViewer) at = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(at);
                var said = $"{PaintColours.ActualWidth:0} x {PaintColours.ActualHeight:0}, scrolls {(at as ScrollViewer)?.ScrollableWidth:0} x {(at as ScrollViewer)?.ScrollableHeight:0}";
                PaintButton.Flyout.Hide();
                return said;
            }
            case "hide":   // hide | <bone>,<bone>: what hangs on them, in the view only until undone
                var gone = _project!.Parts.Where(p => !p.Hidden && a[1].Split(',').Contains(p.Bone)).Select(p => p.Id).ToList();
                Change(gone, p => p with { Hidden = true });
                return $"{gone.Count} hidden";
            case "project":
            {
                // our projection against Helix's own
                var worst = 0f;
                foreach (var p in _project!.Parts.Take(60))
                {
                    var c = Pivot(p);
                    if (_orbit.Project(c) is not { } ours) continue;
                    var rc = _viewport!.RenderHost.RenderContext;
                    var t = SharpDX.Vector4.Transform(new SharpDX.Vector4(c.X, c.Y, c.Z, 1), rc.ViewMatrix * rc.ProjectionMatrix);
                    var vp = new Vector2((t.X / t.W + 1) / 2 * (float)_viewport.ActualWidth, (1 - t.Y / t.W) / 2 * (float)_viewport.ActualHeight);
                    worst = MathF.Max(worst, Vector2.Distance(ours, vp));
                }
                return $"worst difference {worst} px, viewport {_viewport!.ActualWidth}x{_viewport.ActualHeight}";
            }
            case "click":
            {
                // at a part's centre on the screen
                var at = _orbit.Project(Pivot(Part(a[1])) + Part(a[1]).Pose.Move)!.Value;
                Viewport_Clicked(at, a.Length > 2);
                return $"at {at}: selected {string.Join(", ", Selected.Select(p => p.Bone))}";
            }
            case "drag":
            {
                // a handle of the gizmo, by pixels
                var p = Primary!;
                var pivot = Pivot(p) + p.Pose.Move;
                float scale = Vector3.Distance(_orbit.Position, pivot) * 0.24f;
                var h = Enum.Parse<GizmoHandle>(a[1]);
                Vector2? from = null;
                for (int i = 0; i < 200 && from == null; i++)
                {
                    var axis = h switch { GizmoHandle.X => Vector3.UnitX, GizmoHandle.Y => Vector3.UnitY, _ => Vector3.UnitZ };
                    Vector3 q = _gizmo.Mode == GizmoMode.Turn
                        ? pivot + scale * 0.7f * Vector3.Transform(h == GizmoHandle.Y ? Vector3.UnitX : h == GizmoHandle.X ? Vector3.UnitZ : Vector3.UnitY, Quaternion.CreateFromAxisAngle(axis, i * 0.0314f))
                        : h == GizmoHandle.All ? pivot : pivot + axis * scale * (0.5f + i * 0.001f);
                    if (_orbit.Project(q) is { } s && _gizmo.HandleAt(s, _orbit) == h) from = s;
                }
                if (from == null) return "no handle found";
                if (!BeginDrag(from.Value)) return "not grabbed";
                var to = from.Value + new Vector2(F(a[2]), F(a[3]));
                for (int i = 1; i <= 10; i++) Drag(Vector2.Lerp(from.Value, to, i / 10f), a.Length > 4);
                EndDrag();
                p = Primary!;
                return $"{from} to {to}: move {p.Pose.Move * 100} turn {p.Pose.Degrees} size {p.Pose.Size}";
            }
            case "field":
                Fields[int.Parse(a[1])].Value = F(a[2]);
                await Task.Delay(100);
                return $"move {Primary!.Pose.Move} turn {Primary.Pose.Degrees} size {Primary.Pose.Size}";
            case "file": await AddFileAsync(a[1], a.Length > 2); return State();
            case "part":
            {
                var v = (await Vehicles.AllAsync()).First(x => x.Name == a[1]);
                var entry = v.Parts.FirstOrDefault(x => Path.GetFileNameWithoutExtension(x) == a[2]);
                await AddPickedAsync(new PickedPart { Vehicle = v, Entry = entry, Name = entry == null ? a[2] : Models.VehiclePart.Stem(entry), Title = a[2] }, a.Length > 3);
                return State();
            }
            case "bone": BoneBox.SelectedItem = ((List<Choice>)BoneBox.ItemsSource).First(c => c.Value == a[1]); return $"on {Primary!.Bone}";   // bone | <what it is attached to>
            case "finish": FinishBox.SelectedIndex = int.TryParse(a[1], out int nth) ? nth : ((List<Choice>)FinishBox.ItemsSource).FindIndex(c => c.ToString() == a[1]); return Primary!.Finish ?? "auto";
            // picture | on|<file>, place|<file>|<x>,<y>, lit, flat, turn or mirror
            case "picture":
                switch (a[1])
                {
                    case "on": await PutPictureAsync(a[2]); break;
                    case "place":
                        await PlaceAsync(a[2]);
                        // or "middle"
                        var spot = a[3] == "middle" ? new[] { (float)_viewport!.ActualWidth / 2, (float)_viewport.ActualHeight / 2 } : a[3].Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                        await PlaceAtAsync(new(spot[0], spot[1]));
                        break;
                    case "lit": await LayAsync(p => p with { Lit = !p.Lit }); break;
                    case "flat": await LayAsync(p => p with { Flat = !p.Flat }); break;
                    case "turn": await LayAsync(p => p with { Turn = (p.Turn + 1) % 4 }); break;
                    case "mirror": await LayAsync(p => p with { Mirror = !p.Mirror }); break;
                }
                return Primary is { } its ? $"{its.Label}@{its.Bone} {its.Finish} {its.Picture} | {PartDetail.Text} | {FinishBox.SelectedItem}, panel {PicturePanel.Visibility}" : "nothing selected";
            case "group": GroupBox.SelectedItem = a[1]; return $"{_rows.Count} listed: {string.Join(", ", _rows.Select(r => r.Label))}";
            case "lights": return string.Join("; ", _project!.Parts.Where(p => p.Light).Select(p => $"{p.Bone} {Pivot(p) + p.Pose.Move:0.00} from {Pivot(p):0.00}"));
            case "plates": return await ((PartsPage)ShellPage.Current.TestPage).TestPlatesAsync(a);
            case "lamps": return await ((PartsPage)ShellPage.Current.TestPage).TestLampsAsync(a);
            case "upgrades": return await ((PartsPage)ShellPage.Current.TestPage).TestUpgradesAsync(a);
            case "browse":   // browse | <vehicle>: the Vehicle Browser's pick and its model box
                return await ((VehiclesPage)ShellPage.Current.TestPage).TestAsync(a);
            case "pick":   // pick | <bone or name>[|more]
                Select(_project!.Parts.Last(p => (p.Bone == a[1] || p.Label == a[1]) && p.OnCar && !p.Hidden).Id, a.Length > 2);
                return $"{PartTitle.Text} | {PartDetail.Text.Replace("\n", " ")} | {JoinButton.Content} {(JoinButton.IsEnabled ? "on" : "off")}, apart {ApartButton.Visibility}, bone {BoneBox.Visibility}, finish {NewPartPanel.Visibility}";
            case "join":
            case "apart":
                if (a[0] == "join") Join_Click(this, null!); else Apart_Click(this, null!);
                return $"{PartTitle.Text} | {PartDetail.Text.Replace("\n", " ")} | {_rows.Count} rows, {_selection.Count} in it, {string.Join(", ", Selected.Select(p => $"{p.Label}@{p.Bone}{(p.IsStock ? "" : " new")} {p.Finish}"))}";
            case "copy": Duplicate_Click(this, null!); return State();
            case "other": OtherSide_Click(this, null!); return State();
            case "flip": Flip_Click(this, null!); break;
            case "remove": RemoveSelected(); return State();
            // piece | on, finer, own, remove or inside; piece | pick|<part's label>|<number by size>[|more]; piece | click|<x>,<y>[|more]
            case "piece":
            {
                switch (a[1])
                {
                    case "on": SetPieces(true); break;
                    case "finer": FinerCheck.IsChecked = FinerCheck.IsChecked != true; Finer_Click(this, null!); break;
                    case "own": await CutAsync(keep: true); break;
                    case "remove": await CutAsync(keep: false); break;
                    case "inside": Inside_Click(this, null!); break;
                    case "again": if (!ClickBehind()) return "nothing behind"; break;
                    case "open":   // piece | open|<hood, trunk or doors>
                        var button = a[2] == "hood" ? OpenHood : a[2] == "trunk" ? OpenTrunk : OpenDoors;
                        button.IsChecked = button.IsChecked != true;
                        OpenBar_Click(button, null!);
                        await Task.Delay(1000);
                        break;
                    case "click":
                        var xy = a[2].Split(',').Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                        Viewport_Clicked(new(xy[0], xy[1]), a.Length > 3);
                        break;
                    case "pick":
                        var part = _project!.Parts.First(p => p.Label == a[2] && HasPieces(p) && (OnUpgrades ? KeyOf(p) == _upgrade : p.OnCar));
                        var loose = Loose(ShapeOf(part)!);
                        Pick(part, new[] { Enumerable.Range(0, loose.Count).OrderByDescending(n => loose.Triangles[n]).ElementAt(int.Parse(a[3])) }, a.Length > 4);
                        break;
                }
                return $"{PieceTitle.Text} | {PieceDetail.Text.Replace("\n", " ")} | {PiecePanel.Visibility} | mode {_pieces} | selected {string.Join(", ", Selected.Select(p => p.Label))} | {_project!.Parts.Count(p => !p.IsStock)} own parts, "
                    + $"{_project.Parts.Where(p => !p.IsStock).Sum(p => ShapeOf(p)?.Triangles ?? 0)} triangles";
            }
            // spots | lamp, then list, put (number), drag (number, pixels beside it) or strip (on or off)
            case "spots":
            {
                Select(_project!.Parts.First(p => p.Light && p.Bone == a[1]).Id);
                for (int i = 0; i < 100 && Spots.All.Count == 0; i++) await Task.Delay(100);
                var spots = Spots.For(Primary);
                if (a[2] == "put") await Spots.PutAsync(Primary!, spots[int.Parse(a[3])]);
                else if (a[2] == "strip") await Spots.ShineAsync(Primary!, a[3] == "on");
                else if (a[2] == "drag")
                {
                    if (_orbit.Project(Pivot(Primary!) + Primary!.Pose.Move) is not { } from || _orbit.Project(spots[int.Parse(a[3])].Middle) is not { } to || !BeginDrag(from)) return "not grabbed";
                    to += new Vector2(float.Parse(a[4]), 0);
                    for (int i = 1; i <= 10; i++) Drag(Vector2.Lerp(from, to, i / 10f), false);
                    EndDrag();
                    await Task.Delay(1500);
                }
                await Spots.FindAsync();
                ShowSpots();
                var lamp = Primary!;
                return $"{lamp.Bone} at {Pivot(lamp) + lamp.Pose.Move:0.000} shines {Spots.Shines(lamp)}; own: {string.Join(", ", _project.Parts.Where(p => p.Strip != null).Select(p => $"{p.Bone} {ShapeOf(p)?.Triangles}"))}; undo {_project.CanUndo}\n    "
                    + string.Join("\n    ", Spots.For(lamp).Select(s => $"{LampShapes.NameOf(s, Spots.For(lamp))} on {s.Lamp} at {s.Middle:0.000}"));
            }
            case "hitbox":   // hitbox | on or off
                HitboxButton.IsChecked = a[1] == "on"; Hitbox_Click(this, null!);
                for (int i = 0; i < 1200 && (_working || i < 2); i++) await Task.Delay(100);
                return $"{(_hitbox?.Geometry?.Indices?.Count ?? 0) / 2} lines, button {HitboxButton.IsChecked}; {ResultBar.Title}: {ResultBar.Message}";
            case "undo": Undo_Click(this, null!); return State();
            case "redo": Redo_Click(this, null!); return State();
            case "box":
                var (lo, hi) = BoxOf(Selected);
                return $"{lo} .. {hi}";
            case "addon":   // addon | <model name>, or addon | - to replace the vehicle
                SetAddOn(a[1] == "-" ? null : a[1], a.Length > 2 ? a[2] : null);
                await Task.Delay(300);   // TextChanged comes after this returns
                return $"{AddOnName ?? "-"}: {AddOnText.Text} (save {(SaveButton.IsEnabled ? "on" : "off")})";
            case "save":
                NameBox.Text = a[1];
                await Task.Delay(100);   // the box tells of its new name afterwards
                return $"{await SaveAsync()} {ResultBar.Title} {ResultBar.Message}";
            case "parts-install":
                if (_project == null) throw new InvalidOperationException("No conversion open");
                await InstallAsync();
                return $"{ResultBar.Severity}: {ResultBar.Title} {ResultBar.Message}";
            case "check": return await TestCheckAsync(a.Length > 1 && a[1] == "fix");
            case "reopen": await OpenProjectAsync(ModInstaller.FolderOf(a[1])); return State();
            case "state":
                for (int i = 0; i < 600 && _busy; i++) await Task.Delay(100);
                return $"name {NameBox.Text}, vehicle {_vehicle?.Name}, saved as {(SavedAs == null ? "-" : Path.GetFileName(SavedAs))}, " +
                    $"{_project?.Parts.Count(p => !p.IsStock)} added parts, {_project?.Parts.Count(p => p.IsStock && p.Hidden)} hidden, add-on {AddOnName ?? "-"}";
            case "plan": return _project!.Plan(Pivot, _vehicle!.Parts.Concat(_vehicle.Loose), _options).ToJsonString();
            // clean|on or clean|off: the Clean paint box; clean alone says how it is
            case "clean":
                if (a.Length > 1) { CleanCheck.IsChecked = a[1] == "on"; SavedAs = null; }
                return $"clean {CleanCheck.IsChecked}";
            case "car":
            {
                var v = (await Vehicles.AllAsync()).First(x => x.Name == a[2]);
                var near = await Vehicles.DonorsAsync(a[1]);
                _pendingCar = (await Vehicles.SplitAsync(a[1], v, "wheels", 0, "test"), "test-car");
                _pending = v;
                await OpenPendingAsync();
                return $"nearest {near[0]}; {string.Join(", ", _project!.Parts.Where(p => !p.IsStock).Select(p => $"{p.Label}:{p.Bone}:{p.Finish}"))}; kept {string.Join(",", _project.Parts.Where(p => p.IsStock && !p.Hidden).Select(p => p.Bone))}";
            }
            case "forza": _ = new ForzaCarDialog().PickAsync(); await Task.Delay(1500); break;
            case "glb": ViewportPage.Open(a[1], "test", ViewportPage.GameSlot); await Task.Delay(500); break;
            case "view": return await ((ViewportPage)ShellPage.Current.TestPage).TestAsync(a);
            case "model": ((CarConverterPage)ShellPage.Current.TestPage).TestModel(a[1]); await Task.Delay(9000); break;
            case "convert": await ((CarConverterPage)ShellPage.Current.TestPage).TestConvert(); await Task.Delay(8000); break;
            case "workshop": return await ((CarConverterPage)ShellPage.Current.TestPage).TestAsync(a);
            case "page":
                ShellPage.Current.Navigate(typeof(PartsPage).Assembly.GetType("GTA6TechStudio.Views." + a[1], true)!);
                await Task.Delay(1500);
                if (ShellPage.Current.TestPage.GetType().Name != a[1]) throw new InvalidOperationException("Navigation did not complete.");
                break;
            case "find":   // find | <words>: opens the first the search finds
                var found = await Finder.FindAsync(a[1]);
                found.FirstOrDefault()?.Go();
                await Task.Delay(1100);
                return $"{ShellPage.Current.TestPage.GetType().Name} of {string.Join("; ", found)}";
            case "nav": return await ShellPage.Current.TestNavigateAsync(a[1]);
            // the busy texts shown since the last time: `said`, or `said|TEXT` for only those holding TEXT
            case "said":
            {
                var all = new List<string>();
                while (EditMod.Trail.TryDequeue(out var t)) all.Add(t);
                var some = all.Where(t => a.Length < 2 || t.Contains(a[1], StringComparison.Ordinal)).Distinct().ToList();
                return $"{some.Count} of {all.Count}: {string.Join(" | ", some.Take(12))}";
            }
            case "mod": await EditMod.OpenAsync(a[1]); return EditMod.Name;
            case "mods": return await ((ModManagerPage)ShellPage.Current.TestPage).TestAsync(a);
            case "uninstall": return (await Vicerpf.ModUninstallAsync(a[1])).Combined;
            case "picker":
                _ = new PartPickerDialog(a.Length > 1, a.Length > 1 ? a[1] : null, _vehicle).PickAsync();
                await Task.Delay(int.Parse(a.Length > 2 ? a[2] : "4000"));
                break;
            case "fopen":
            {
                FileEditorPage.Open(a[1]);
                for (int i = 0; i < 300; i++) { await Task.Delay(100); if (Files.Last is { } v && v.File.Entry == a[1]) break; }
                await Task.Delay(800);
                return Files.Last is { } w ? $"{w.GetType().Name} {w.File.Form} changed {w.Changed}" : "not open";
            }
            case "texture": return await ((TextureEditorPage)ShellPage.Current.TestPage).TestAsync(a);
            case "film":   // film | <folder> | <frames> | rest, stops (hardly moves, and stops, over and over), creep (turns slowly) or turn: each frame as a picture
            {
                var render = Services.Render.RenderSwitch.Latest;
                var view = Services.Render.CarView.Latest ?? throw new InvalidOperationException("not rendered");
                Directory.CreateDirectory(a[1]);
                int had = view.Changes;
                (view.Filmed, view.FilmLength) = (0, int.Parse(a[2]));
                view.FilmStep = n => { if (a[3] is "turn" or "creep" || a[3] == "stops" && n % 8 < 2) render?.TestTurn(a[3] == "turn" ? 0.5f : a[3] == "creep" ? 0.04f : n % 16 < 8 ? 0.002f : -0.002f); };
                view.Film = a[1];
                for (int i = 0; i < 1200 && view.Film != null; i++) await Task.Delay(50);
                return $"{view.Filmed} frames, the page's things changed {view.Changes - had} times, {view.Told}";
            }
            case "render":   // render | on or off | <file for a picture, once it has settled>
            {
                var render = Services.Render.RenderSwitch.Latest ?? throw new InvalidOperationException("no page with the button");
                render.Set(a[1] == "on");
                for (int i = 0; i < 120 && a[1] == "on" && render.View?.Settled != true; i++) await Task.Delay(50);
                if (a.Length > 2) render.View!.Save(a[2]);
                return render.View?.Told ?? "off";
            }
            case "livery": return await ((LiveryEditorPage)ShellPage.Current.TestPage).TestAsync(a);
            case "tuning": return await ((CarTuningPage)ShellPage.Current.TestPage).TestAsync(a);
            case "freplace": return $"{((CodeFileView)Files.Last!).ReplaceAll(a[1], a[2])} replaced, changed {Files.Last!.Changed}";
            case "tset": return $"{((TableFileView)Files.Last!).Set(a[1], a[2])}";
            case "tput":
            {
                var t = (TextureFileView)Files.Last!;
                if (await t.OpenTextureAsync(a[1]) is not { } tile) return "no such texture";
                await t.PutAsync(tile, a[2]);
                return $"{tile.Size} {tile.Edit}";
            }
            case "fundo": Files.Last!.Undo(); return $"changed {Files.Last.Changed}, undo {Files.Last.CanUndo}, redo {Files.Last.CanRedo}";
            case "fredo": Files.Last!.Redo(); return $"changed {Files.Last.Changed}";
            case "fsave": EditMod.Name = a[1]; return $"{await Files.TestSave()}: {string.Join(", ", EditMod.Files())}";
            case "fdialog": {
                var d = new GameFileDialog();
                _ = d.PickAsync();
                await Task.Delay(int.Parse(a[1]));
                DispatcherQueue.GetForCurrentThread().TryEnqueue(async () => { await Task.Delay(2500); d.Hide(); });
                break;
            }
            // launcher|<host>|<folder>: on the Setup page; pack|<mod folder>|<file>: the export itself, without the check that needs the game
            case "launcher": return ((SetupPage)ShellPage.Current.TestPage).TestLauncher(a[1], a.Length > 2 ? a[2] : null);
            case "loader": return Vicerpf.InstallLoader();
            case "incoroq": return $"{Launchers.InCoroq(a[1], a[2], a[3])}";
            case "pack": await ModExport.PutAsync(a[1], a[2]); return ModExport.HowTo(a[2]);
            case "refused": return $"{await ExportFile.WriteAsync(a[1], a[2])}; left behind: {File.Exists(a[2])}";
            case "offer":
            {
                static FrameworkElement? In(DependencyObject o)
                {
                    if (o is FrameworkElement { Name: "ExportButton" } f) return f;
                    for (int n = 0; n < VisualTreeHelper.GetChildrenCount(o); n++) if (In(VisualTreeHelper.GetChild(o, n)) is { } there) return there;
                    return null;
                }
                if (In((DependencyObject)ShellPage.Current.TestPage) is not { } button) return "no button";
                ExportFile.Offer(button, _ => Task.CompletedTask);
                await Task.Delay(int.Parse(a[1]));
                return string.Join(", ", VisualTreeHelper.GetOpenPopupsForXamlRoot(button.XamlRoot).Select(o => (o.Child as MenuFlyoutPresenter)?.Items.Count));
            }
            case "accent": ((SetupPage)ShellPage.Current.TestPage).TestAccent(a[1]); await Task.Delay(500); break;
            case "update":
            {
                var d = new UpdateDialog(App.MainWindow.Content.XamlRoot);
                _ = d.ShowAsync();
                await Task.Delay(int.Parse(a[1]));
                if (a.Length > 2) _ = d.TestInstall();
                break;
            }
            case "scripts": return await ((ScriptsPage)ShellPage.Current.TestPage).TestAsync(a);
            case "wheel": return await (((PartsPage)ShellPage.Current.TestPage).WheelPage ?? throw new InvalidOperationException("The Wheels tab wasn't shown")).TestAsync(a);
            case "wheels-tab": await ((PartsPage)ShellPage.Current.TestPage).ShowTestTabAsync(a[1] == "on"); await Task.Delay(1500); return ((PartsPage)ShellPage.Current.TestPage).WheelState();
            case "uv": return await ((UvEditorPage)ShellPage.Current.TestPage).TestAsync(a);
            case "light": return await ((CarLightsPage)ShellPage.Current.TestPage).TestAsync(a);
            case "backfire": return await ((CarTuningPage)ShellPage.Current.TestPage).TestAsync(new[] { "tuning" }.Concat(a).ToArray());
            case "plug":
            {
                if (a[1] == "open") { PluginPage.Open(a[2], a.Length > 3 ? a[3] : null, a.Length > 4 ? a[4] : null); await Task.Delay(800); return "ok"; }
                if (a[1] == "on") { Plugins.Enable(Plugins.All.First(p => p.Id == a[2]), a[3] == "1"); return "ok"; }
                if (a[1] == "list") return string.Join("; ", Plugins.All.Select(p => $"{p.Id} {p.Version} on={p.Enabled} problem={p.Problem}"));
                if (a[1] == "run") return await ((PluginPage)ShellPage.Current.TestPage).TestRun(a.Length > 2 ? int.Parse(a[2]) : 0);
                if (a[1] == "set") { ((PluginPage)ShellPage.Current.TestPage).Test(a[2], a[3]); return "ok"; }
                var page = (PluginsPage)ShellPage.Current.TestPage;
                switch (a[1])
                {
                    case "install": await page.InstallAsync(a[2]); break;
                    case "new": page.Create(a[2]); break;
                    case "remove": await page.RemoveAsync(Plugins.All.First(p => p.Id == a[2])); break;
                }
                var bar = (Microsoft.UI.Xaml.Controls.InfoBar)page.FindName("ResultBar");
                return $"{bar.Severity}: {bar.Title} {bar.Message}";
            }
            // library|plugins: from the Plugins page to the plugins of the site; library|install|<plugin id>; library|open|<plugin id>: its dialog, which stays; library|state
            case "library":
            {
                if (a[1] == "plugins") { ShellPage.Current.Navigate(typeof(LibraryPage), new LibraryPage.ShowPlugins()); await Task.Delay(3000); }
                var shelf = (LibraryPage)ShellPage.Current.TestPage;
                var rows = ((Microsoft.UI.Xaml.Controls.GridView)shelf.FindName("ModGrid")).Items.OfType<LibraryRow>().ToList();
                if (a[1] == "install") await shelf.InstallPluginAsync(rows.First(r => r.Mod.Plugin == a[2]).Mod);
                if (a[1] == "open") { _ = shelf.OpenAsync(rows.First(r => r.Mod.Plugin == a[2])); await Task.Delay(1500); return "ok"; }
                var tells = (Microsoft.UI.Xaml.Controls.InfoBar)shelf.FindName("ResultBar");
                return string.Join("; ", ((Microsoft.UI.Xaml.Controls.GridView)shelf.FindName("ModGrid")).Items.OfType<LibraryRow>().Select(r => $"{r.Mod.Name} {r.Mod.Plugin} v{r.Mod.Version} [{r.State}] {r.Numbers}")) + (tells.IsOpen ? $" | {tells.Severity}: {tells.Title} {tells.Message}" : "");
            }
            case "doc": ShellPage.Current.Navigate(typeof(DocsPage), a[1]); await Task.Delay(800); break;
            case "swap": return await ((ModelSwapPage)ShellPage.Current.TestPage).TestBuild(a[1], a[2], a[3]);
            case "wait": await Task.Delay(int.Parse(a[1])); break;
            case "install":
            {
                var last = "";
                await EditMod.OpenAsync(a[1]);
                var wrong = await ModInstaller.PackageAsync(EditMod.Folder, a[1]) ?? await ModInstaller.InstallAsync(EditMod.Folder, l => { last = l; EditMod.Leave(l); });
                return $"{wrong ?? "installed"}; {last}";
            }
            case "sounds": return await ((SoundsPage)ShellPage.Current.TestPage).TestAsync(a);
            case "opens":   // opens: the Animations tab and its openings; opens | <bone>|<0..1>: opens one; opens | all|<0..1>
            {
                if (!OnAnims) { await ShowViewAsync(AnimItem); await Task.Delay(300); }
                if (a.Length > 2)
                {
                    // as the user does: by the switches
                    foreach (var t in AnimList.Children.OfType<ToggleSwitch>().Where(t => a[1] == "all" || (string)t.Tag == a[1])) t.IsOn = F(a[2]) > 0.5f;
                    await Task.Delay(1200);
                }
                var moved = _project!.Parts.Count(p => OpenOf(p) != Matrix4x4.Identity);
                return $"openings: {string.Join(", ", OpeningsHere.Select(o => $"{o.Bone} {(_open.TryGetValue(o.Bone, out var f) ? f.Now : 0):0.00}"))}; {moved} parts moved; switches on {string.Join(",", AnimList.Children.OfType<ToggleSwitch>().Select(t => t.IsOn ? 1 : 0))}";
            }
            case "shot":
                File.WriteAllText(Path.Combine(folder, a[1] + ".req"), "");
                for (int i = 0; i < 100 && File.Exists(Path.Combine(folder, a[1] + ".req")); i++) await Task.Delay(100);
                break;
            default: throw new ArgumentException($"Unknown test command {a[0]}");
        }
        return "ok";
    }

    internal Task ShowTestTabAsync(bool wheels) => ShowViewAsync(wheels ? WheelsItem : PartsItem);

    /// <summary>Which tab shows, and the vehicle of the Wheels tab's Wheel Editor.</summary>
    internal string WheelState() =>
        $"tab {(OnWheels ? "wheels" : OnLights ? "lights" : OnUpgrades ? "upgrades" : "parts")}; parts {PartsView.Visibility}, wheels {WheelFrame.Visibility}; part editor {_vehicle?.Name ?? "-"}, wheel editor {WheelPage?.Vehicle ?? "-"}, mod {EditMod.Name}, wheels shown {_wheelsShown ?? "the game's"} ({_drawn.Count(d => d.Key < 0)} pieces)";

    private string State() => string.Join("; ", _project!.Parts.Where(p => p.IsChanged).Select(p =>
        $"{p.Label}[{p.Bone}]{(p.Hidden ? " hidden" : "")} move {p.Pose.Move * 100} size {p.Pose.Size} {(p.IsStock ? "" : $"box {BoxOf(new[] { p })}")}"));
}
#endif
