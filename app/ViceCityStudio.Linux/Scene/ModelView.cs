using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;

namespace GTA6TechStudio.Scene;

/// <summary>A model to look at from all sides: drag turns it, the right or middle button moves it, the wheel comes closer, a double click shows all of it.</summary>
public sealed class ModelView : UserControl
{
    private readonly Surface _surface;
    private readonly TextBlock _text = Ui.Text(muted: true), _info = Ui.Text(size: 12, muted: true, wrap: false);
    private readonly ProgressBar _busy = new() { IsIndeterminate = true, IsVisible = false, Height = 3, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
    private Point _last;
    private int _asked;
    private Scene3D? _scene;

    public Camera Camera { get; } = new();

    public ModelView()
    {
        _surface = new Surface(this);
        (_text.HorizontalAlignment, _text.Margin) = (Avalonia.Layout.HorizontalAlignment.Center, new Thickness(24));
        (_info.VerticalAlignment, _info.Margin, _info.IsHitTestVisible) = (Avalonia.Layout.VerticalAlignment.Bottom, new Thickness(12, 8), false);
        // the surface itself takes no pointer
        var over = new Border { Background = Brushes.Transparent, Child = new Panel { Children = { _text, _info, _busy } } };
        over.PointerPressed += (_, e) => { _last = e.GetPosition(this); e.Pointer.Capture(over); if (e.ClickCount == 2) Reset(); };
        over.PointerMoved += (_, e) =>
        {
            var p = e.GetCurrentPoint(this);
            var (dx, dy) = ((float)(p.Position.X - _last.X), (float)(p.Position.Y - _last.Y));
            _last = p.Position;
            if (_scene == null) return;
            if (p.Properties.IsRightButtonPressed || p.Properties.IsMiddleButtonPressed) Camera.Pan(dx / (float)Math.Max(Bounds.Height, 1), dy / (float)Math.Max(Bounds.Height, 1));
            else if (p.Properties.IsLeftButtonPressed) Camera.Orbit(dx * 0.008f, dy * 0.008f);
            else return;
            Redraw();
        };
        over.PointerWheelChanged += (_, e) => { if (_scene == null) return; Camera.Zoom((float)e.Delta.Y); e.Handled = true; Redraw(); };
        Content = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Background = Brush.Parse("#202021"), Child = new Panel { Children = { _surface, over } } };
        Say("");
    }

    internal Scene3D? Scene => _scene;
    /// <summary>Why nothing can be drawn here, or null.</summary>
    internal string? Problem { get; private set; }
    internal bool Drawn => _surface.Drawn;
    internal string Driver => _surface.Driver;
    internal Task<byte[]> SnapshotAsync() => _surface.SnapshotAsync();

    public void Reset()
    {
        if (_scene == null) return;
        Camera.Fit(_scene.Min, _scene.Max);
        Redraw();
    }

    /// <summary>A line in the middle of the view.</summary>
    public void Say(string text, bool busy = false)
    {
        (_text.Text, _busy.IsVisible) = (text, busy);
    }

    public void Clear()
    {
        _asked++;
        _scene = null;
        _info.Text = "";
        Redraw();
    }

    /// <summary>Shows a model file. False when something else was asked for meanwhile.</summary>
    /// <param name="keep">looks at it from where the one before was seen</param>
    public Task<bool> ShowAsync(string glb, bool keep = false) => ShowAsync(() => Scene3D.Load(glb), keep);

    /// <param name="make">makes what is shown, away from the window's thread</param>
    public async Task<bool> ShowAsync(Func<Scene3D> make, bool keep = false)
    {
        int asked = ++_asked;
        var scene = await Task.Run(make);
        if (asked != _asked) return false;
        bool first = _scene == null || !keep;
        _scene = scene;
        if (first) Camera.Fit(scene.Min, scene.Max);
        var size = scene.Max - scene.Min;
        _info.Text = $"{scene.Triangles:N0} triangles  ·  {scene.Materials.Count:N0} materials  ·  {size.Z:0.0} × {size.X:0.0} × {size.Y:0.0} m";
        Say(Problem ?? "");
        Redraw();
        _ = WatchAsync();
        return true;
    }

    /// <summary>Where there is no OpenGL the surface is never asked to draw, and nothing says so.</summary>
    private async Task WatchAsync()
    {
        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(100);
            if (_surface.Started || Problem != null || !IsEffectivelyVisible || TopLevel.GetTopLevel(this) == null) return;
        }
        Failed("there is no OpenGL. Check that the graphics driver is installed.");
    }

    private void Redraw() => _surface.RequestNextFrameRendering();

    private void Failed(string what)
    {
        App.Log($"3D view: {what}");
        Problem = $"The 3D view doesn't work on this computer: {what}";
        Dispatcher.UIThread.Post(() => Say(Problem));
    }

    private sealed class Surface : OpenGlControlBase
    {
        private readonly ModelView _view;
        private Renderer? _renderer;
        private TaskCompletionSource<byte[]>? _snapshot;

        public Surface(ModelView view) => _view = view;

        public bool Drawn { get; private set; }
        /// <summary>OpenGL was there at least once.</summary>
        public bool Started { get; private set; }
        public string Driver => _renderer?.Driver ?? "";

        public Task<byte[]> SnapshotAsync()
        {
            _snapshot ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
            RequestNextFrameRendering();
            return _snapshot.Task;
        }

        // the page can leave the window and come back: the card then gets everything anew
        protected override void OnOpenGlInit(GlInterface gl)
        {
            Started = true;
            try
            {
                _renderer = new Renderer(new Gl(gl.GetProcAddress));
                _renderer.Changed += () => Dispatcher.UIThread.Post(RequestNextFrameRendering);
                App.Log($"3D view: {_renderer.Driver}");
            }
            catch (Exception ex) { _view.Failed(ex.Message); }
        }

        protected override void OnOpenGlDeinit(GlInterface gl)
        {
            _renderer?.Dispose();
            _renderer = null;
            Drawn = false;
        }

        protected override void OnOpenGlLost()
        {
            _renderer = null;
            Drawn = false;
            base.OnOpenGlLost();
        }

        protected override void OnOpenGlRender(GlInterface gl, int fb)
        {
            if (_renderer is not { } r) return;
            double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            var (w, h) = (Math.Max(1, (int)(Bounds.Width * scale)), Math.Max(1, (int)(Bounds.Height * scale)));
            try
            {
                r.Show(_view._scene);
                r.Draw(_view.Camera, fb, w, h);
                Drawn = _view._scene != null;
                if (r.Waiting > 0) RequestNextFrameRendering();
                else if (_snapshot is { } s) { _snapshot = null; s.TrySetResult(r.Png()); }
            }
            catch (Exception ex)
            {
                _renderer = null;
                _view.Failed(ex.Message);
            }
        }
    }
}
