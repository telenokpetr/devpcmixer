using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using DeckPanel.Core.Audio;
using DeckPanel.Core.Models;

namespace DeckPanel.Agent.Widget;

/// <summary>
/// Мини-микшер на рабочем столе ПК: маленькое окно поверх остальных с громкостью основного звука, микрофона и приложений.
/// Работает прямо в процессе агента и связан с микшером напрямую. Окно живёт в своём потоке с очередью сообщений,
/// поэтому доступно и без значка в трее. Положение и видимость запоминаются.
/// </summary>
internal sealed class MiniMixerHost : IDisposable
{
    private readonly MixerService _mixer;
    private readonly WidgetConfig _cfg;
    private readonly Action _persist;
    private readonly Thread _ui;
    private readonly ManualResetEventSlim _ready = new();
    private MiniMixerForm? _form;
    private bool _disposed;

    public MiniMixerHost(MixerService mixer, WidgetConfig cfg, Action persist)
    {
        _mixer = mixer;
        _cfg = cfg;
        _persist = persist;
        _ui = new Thread(Run) { IsBackground = true, Name = "DeckPanel.Widget" };
        _ui.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
        _mixer.StateChanged += OnMixerChanged;
        if (_cfg.Visible) Show();
    }

    private void Run()
    {
        _form = new MiniMixerForm(_mixer, _cfg, _persist);
        _form.CreateControl();
        _ = _form.Handle;
        _ready.Set();
        Application.Run();
    }

    public bool Visible => _cfg.Visible;

    public void Show() => OnUi(f => f.ShowWidget());
    public void Hide() => OnUi(f => f.HideWidget());
    public void Toggle() { if (_cfg.Visible) Hide(); else Show(); }

    private void OnMixerChanged(MixerState state) => OnUi(f => f.Apply(state), async: true);

    private void OnUi(Action<MiniMixerForm> action, bool async = false)
    {
        var f = _form;
        if (f is null || !f.IsHandleCreated || _disposed) return;
        try
        {
            if (async) f.BeginInvoke(() => action(f));
            else f.Invoke(() => action(f));
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _mixer.StateChanged -= OnMixerChanged;
        _disposed = true;
        try { _form?.BeginInvoke(() => { _form.Close(); Application.ExitThread(); }); } catch (Exception) { }
        _ui.Join(TimeSpan.FromSeconds(2));
    }
}

/// <summary>Плавный ползунок в тёмной теме: дорожка, заливка и круглая ручка. Перетаскивается мышью и пальцем.</summary>
internal sealed class Slider : Control
{
    private int _value;
    public Color Accent { get; set; } = Color.FromArgb(165, 67, 245);
    public bool Dragging { get; private set; }
    public event Action<int>? UserChanged;

    public Slider()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 26;
        Cursor = Cursors.Hand;
    }

    public int Value
    {
        get => _value;
        set { var v = Math.Clamp(value, 0, 100); if (v != _value) { _value = v; Invalidate(); } }
    }

    private int ValueAt(int x) => (int)Math.Round(Math.Clamp((x - 9.0) / Math.Max(1, Width - 18), 0, 1) * 100);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        Dragging = true;
        Capture = true;
        Update(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e) { if (Dragging) Update(e.X); }

    protected override void OnMouseUp(MouseEventArgs e) { Dragging = false; Capture = false; }

    private void Update(int x)
    {
        var v = ValueAt(x);
        if (v == _value) return;
        _value = v;
        Invalidate();
        UserChanged?.Invoke(v);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        var cy = Height / 2f;
        var x0 = 9f;
        var x1 = Width - 9f;
        using var track = new Pen(Color.FromArgb(59, 55, 69), 6) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(track, x0, cy, x1, cy);
        var xv = x0 + (x1 - x0) * _value / 100f;
        if (xv > x0)
        {
            using var fill = new Pen(Enabled ? Accent : Color.Gray, 6) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(fill, x0, cy, xv, cy);
        }
        using var knob = new SolidBrush(Color.FromArgb(244, 245, 247));
        g.FillEllipse(knob, xv - 8, cy - 8, 16, 16);
    }
}

/// <summary>Строка мини-микшера: название, ползунок, проценты и кнопка mute.</summary>
internal sealed class MixerRow : Control
{
    private readonly Label _name = new() { AutoEllipsis = true, ForeColor = Color.FromArgb(242, 243, 245), Font = AppFonts.Make(9f), TextAlign = ContentAlignment.MiddleLeft };
    private readonly Slider _slider = new();
    private readonly Label _percent = new() { ForeColor = Color.FromArgb(171, 164, 185), Font = AppFonts.Make(9f), TextAlign = ContentAlignment.MiddleRight };
    private readonly Button _mute = new() { Text = "M", FlatStyle = FlatStyle.Flat, Font = AppFonts.Make(8f, FontStyle.Bold), Cursor = Cursors.Hand, TabStop = false };
    private bool _muted;

    public event Action<int>? VolumeChanged;
    public event Action? MuteClicked;
    public string Key { get; }

    public MixerRow(string key, Color accent)
    {
        Key = key;
        Height = 32;
        _slider.Accent = accent;
        _mute.FlatAppearance.BorderColor = Color.FromArgb(59, 55, 69);
        _slider.UserChanged += v => { _percent.Text = $"{v}%"; VolumeChanged?.Invoke(v); };
        _mute.Click += (_, _) => MuteClicked?.Invoke();
        Controls.AddRange(new Control[] { _name, _slider, _percent, _mute });
        Resize += (_, _) => Layout();
        Layout();
        SetMuted(false);
    }

    private new void Layout()
    {
        var w = Width;
        _name.SetBounds(0, 0, 92, Height);
        _mute.SetBounds(w - 30, 3, 28, 26);
        _percent.SetBounds(w - 76, 0, 44, Height);
        _slider.SetBounds(96, 3, Math.Max(40, w - 96 - 80), 26);
    }

    public string Title { set => _name.Text = value; }

    public void SetValue(int value)
    {
        if (_slider.Dragging) return; // пользователь двигает ползунок: не перебиваем его старым значением
        _slider.Value = value;
        _percent.Text = $"{value}%";
    }

    public void SetMuted(bool muted)
    {
        _muted = muted;
        _mute.BackColor = muted ? Color.FromArgb(239, 68, 68) : Color.FromArgb(43, 41, 50);
        _mute.ForeColor = Color.White;
        _slider.Enabled = !muted;
        _slider.Invalidate();
    }

    public bool Muted => _muted;
    protected override void OnBackColorChanged(EventArgs e) { base.OnBackColorChanged(e); _slider.BackColor = BackColor; _name.BackColor = BackColor; _percent.BackColor = BackColor; }
}

internal sealed class MiniMixerForm : Form
{
    private const int WmNcLButtonDown = 0xA1, HtCaption = 2;
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

    private static readonly Color Bg = Color.FromArgb(34, 33, 39);
    private readonly MixerService _mixer;
    private readonly WidgetConfig _cfg;
    private readonly Action _persist;
    private readonly Dictionary<string, MixerRow> _rows = new();
    private readonly MixerRow _master, _mic;
    private readonly Button _muteAll = new() { Text = "Mute all", FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, TabStop = false, ForeColor = Color.White, Font = AppFonts.Make(9f, FontStyle.Bold) };
    private readonly Label _title = new() { Text = "DECKPANEL", ForeColor = Color.FromArgb(171, 164, 185), Font = AppFonts.Make(9f, FontStyle.Bold), AutoSize = false };
    private readonly Button _close = new() { Text = "✕", FlatStyle = FlatStyle.Flat, ForeColor = Color.FromArgb(171, 164, 185), Cursor = Cursors.Hand, TabStop = false };
    private string? _masterDevice;
    private float _masterVolume;
    private bool _masterMuted;
    private List<string> _appKeys = new();
    private int _appRowsTop;

    public MiniMixerForm(MixerService mixer, WidgetConfig cfg, Action persist)
    {
        _mixer = mixer;
        _cfg = cfg;
        _persist = persist;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Bg;
        Opacity = 0.97;
        Width = 340;
        Padding = new Padding(12, 8, 12, 10);
        DoubleBuffered = true;

        _title.SetBounds(12, 6, 200, 20);
        _close.SetBounds(Width - 36, 4, 26, 24);
        _close.FlatAppearance.BorderSize = 0;
        _close.Click += (_, _) => HideWidget();
        Controls.Add(_title);
        Controls.Add(_close);

        _master = new MixerRow("master", Color.FromArgb(165, 67, 245)) { Title = "Основной звук", BackColor = Bg };
        _mic = new MixerRow("mic", Color.FromArgb(205, 154, 250)) { Title = "Микрофон", BackColor = Bg };
        _master.VolumeChanged += v => { _masterVolume = v / 100f; if (_masterDevice is not null) _mixer.SetDeviceVolume(_masterDevice, _masterVolume, null); };
        _master.MuteClicked += () => { if (_masterDevice is not null) _mixer.SetDeviceVolume(_masterDevice, null, !_masterMuted); };
        _mic.VolumeChanged += v => _mixer.SetVolume(Channels.Microphone, MixNames.Creator, v);
        _mic.MuteClicked += () => _mixer.SetMute(Channels.Microphone, MixNames.Creator, !_mic.Muted);
        _muteAll.FlatAppearance.BorderSize = 0;
        _muteAll.Click += (_, _) => _mixer.SetMuteAll(!_mixer.GetState().MuteAll);
        Controls.Add(_master);
        Controls.Add(_mic);
        Controls.Add(_muteAll);

        // Перетаскивание за любое пустое место и за заголовок
        foreach (var c in new Control[] { this, _title })
            c.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) { ReleaseCapture(); SendMessage(Handle, WmNcLButtonDown, HtCaption, 0); } };
        MouseUp += (_, _) => SavePosition();
        LocationChanged += (_, _) => { if (Visible) _positionDirty = true; };

        PlaceRows();
        Apply(_mixer.GetState());
    }

    private bool _positionDirty;

    private void SavePosition()
    {
        if (!_positionDirty) return;
        _positionDirty = false;
        _cfg.X = Left;
        _cfg.Y = Top;
        try { _persist(); } catch (Exception) { }
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80;   // WS_EX_TOOLWINDOW: без значка в Alt+Tab
            cp.ClassStyle |= 0x20000; // тень окна без рамки
            return cp;
        }
    }

    public void ShowWidget()
    {
        // окно открывается на активном мониторе (там, где курсор); запомненное место сохраняется, если оно на этом же мониторе
        var active = Screen.FromPoint(Cursor.Position).WorkingArea;
        if (_cfg.X is { } x && _cfg.Y is { } y && active.Contains(x + 20, y + 20))
            Location = new Point(x, y);
        else
            Location = new Point(active.Right - Width - 24, active.Bottom - Height - 24);
        _cfg.Visible = true;
        Show();
        try { _persist(); } catch (Exception) { }
    }

    public void HideWidget()
    {
        _cfg.Visible = false;
        Hide();
        try { _persist(); } catch (Exception) { }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Color.FromArgb(59, 55, 69));
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }

    // ------------------------------------------------------------------ данные

    public void Apply(MixerState st)
    {
        var device = st.Devices?.FirstOrDefault(d => d.Flow == "render" && d.IsDefault);
        _masterDevice = device?.Id;
        _masterVolume = device?.Volume ?? 0;
        _masterMuted = device?.Muted ?? false;
        _master.Title = "Основной звук";
        _master.SetValue((int)Math.Round(_masterVolume * 100));
        _master.SetMuted(_masterMuted);

        var mic = st.Channels.FirstOrDefault(c => c.Id == Channels.Microphone);
        _mic.SetValue((int)Math.Round(mic?.Creator ?? 0));
        _mic.SetMuted(mic?.CreatorMuted ?? false);
        _mic.Enabled = mic?.Available ?? false;

        _muteAll.BackColor = st.MuteAll ? Color.FromArgb(239, 68, 68) : Color.FromArgb(43, 41, 50);
        _muteAll.Text = st.MuteAll ? "Звук выключен: включить" : "Выключить весь звук";

        // Приложения: играющие первыми, не больше шести
        var apps = st.Apps.Where(a => !string.Equals(a.Process, "SystemSounds", StringComparison.OrdinalIgnoreCase)).Take(6).ToList();
        var keys = apps.Select(a => a.Process).ToList();
        if (!keys.SequenceEqual(_appKeys))
        {
            foreach (var k in _appKeys.Except(keys)) if (_rows.Remove(k, out var gone)) { Controls.Remove(gone); gone.Dispose(); }
            foreach (var a in apps.Where(a => !_rows.ContainsKey(a.Process)))
            {
                var process = a.Process;
                var row = new MixerRow(process, Color.FromArgb(205, 154, 250)) { BackColor = Bg };
                row.VolumeChanged += v => _mixer.SetApp(process, v, null);
                row.MuteClicked += () => _mixer.SetApp(process, null, !row.Muted);
                _rows[process] = row;
                Controls.Add(row);
            }
            _appKeys = keys;
            PlaceRows();
        }
        foreach (var a in apps)
        {
            var row = _rows[a.Process];
            row.Title = a.Name;
            row.SetValue((int)a.Volume);
            row.SetMuted(a.Muted);
        }
    }

    private void PlaceRows()
    {
        var w = Width - 24;
        var y = 30;
        _master.SetBounds(12, y, w, 32); y += 34;
        _mic.SetBounds(12, y, w, 32); y += 34;
        foreach (var key in _appKeys)
            if (_rows.TryGetValue(key, out var row)) { row.SetBounds(12, y, w, 32); y += 34; }
        y += 4;
        _muteAll.SetBounds(12, y, w, 30);
        Height = y + 30 + 10;
        _appRowsTop = y;
    }
}

/// <summary>Шрифт Helvetica Neue из файлов панели (wwwroot\fonts); если их нет, обычный Segoe UI.</summary>
internal static class AppFonts
{
    private static readonly System.Drawing.Text.PrivateFontCollection Collection = new();
    private static readonly bool Loaded = Load();

    private static bool Load()
    {
        var any = false;
        foreach (var file in new[] { "HelveticaNeue-Roman.otf", "HelveticaNeue-Bold.otf" })
        {
            try
            {
                var path = Path.Combine(AppContext.BaseDirectory, "wwwroot", "fonts", file);
                if (File.Exists(path)) { Collection.AddFontFile(path); any = true; }
            }
            catch (Exception) { /* шрифт не загрузился: останется системный */ }
        }
        return any;
    }

    public static Font Make(float size, FontStyle style = FontStyle.Regular)
    {
        if (Loaded && Collection.Families.Length > 0)
        {
            var family = Collection.Families[0];
            if (family.IsStyleAvailable(style)) return new Font(family, size, style);
        }
        return new Font("Segoe UI", size, style);
    }
}
