using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Windows.Forms;
using MulticlassRace.Platform;
using MulticlassRace.Services.Updates;

namespace MulticlassRace.Infrastructure;

/// <summary>
/// The window shown while the app starts: checking for an update, downloading and verifying it, then
/// loading the dashboard. The setup script draws the same splash while it installs an update, so an
/// update reads as one continuous screen.
///
/// Like the tray, it lives on its own STA thread with its own message loop, because the main thread is
/// busy starting the web app. Every public member is safe to call from any thread.
/// </summary>
internal sealed class SplashScreen : IStartupScreen
{
    private readonly ManualResetEventSlim _ready = new(false);
    private SplashForm? _form;
    private bool _disposed;

    private SplashScreen()
    {
    }

    /// <param name="visible">False starts it hidden: it then only appears if an update is installed.</param>
    public static SplashScreen Start(bool visible)
    {
        var splash = new SplashScreen();

        try
        {
            var thread = new Thread(() => splash.Run(visible))
            {
                IsBackground = true,
                Name = "EnduranceRace.Splash"
            };

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            splash._ready.Wait(TimeSpan.FromSeconds(5));
        }
        catch
        {
            // No splash is not a reason not to start.
        }

        return splash;
    }

    private void Run(bool visible)
    {
        try
        {
            WinFormsStartup.EnsureInitialized();

            using var form = new SplashForm();
            form.CreateControl();
            _ = form.Handle;
            _form = form;
            _ready.Set();

            if (visible)
            {
                form.Show();
            }

            Application.Run(form.Context);
        }
        catch
        {
            _form = null;
            _ready.Set();
        }
    }

    public void Report(string status, int? percent = null, string? detail = null) =>
        Post(form => form.SetStatus(status, percent, detail));

    public void Reveal() => Post(form =>
    {
        if (!form.Visible)
        {
            form.Show();
            form.Activate();
        }
    });

    private void Post(Action<SplashForm> action)
    {
        var form = _form;

        if (_disposed || form is null || form.IsDisposed || !form.IsHandleCreated)
        {
            return;
        }

        try
        {
            form.BeginInvoke(() =>
            {
                if (!form.IsDisposed)
                {
                    action(form);
                }
            });
        }
        catch (InvalidOperationException)
        {
            // Closed in the meantime.
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Post(form => form.Context.ExitThread());
        _disposed = true;
    }

    private sealed class SplashForm : Form
    {
        private const int BaseWidth = 640;
        private const int BaseHeight = 360;

        // The look of the main menu. The picture comes from installer-assets\make-wizard-images.ps1, which
        // makes the setup's from the same drawing; the text and the bar are placed as in BuildUpdateSplash
        // in the .iss, which the setup shows while it installs an update: keep them in step.
        private static readonly Color Background = Color.FromArgb(0x08, 0x09, 0x0c);
        private static readonly Color Accent = Color.FromArgb(0xb5, 0x26, 0x20);
        private static readonly Color Track = Color.FromArgb(0x2a, 0x2b, 0x31);
        private static readonly Color Foreground = Color.FromArgb(0xf3, 0xf3, 0xf5);
        private static readonly Color Muted = Color.FromArgb(0xb4, 0xb6, 0xbe);

        private readonly Icon? _icon = DashboardIcon.Load();
        private readonly Bitmap? _picture = LoadPicture();
        private Bitmap? _background;
        private readonly System.Windows.Forms.Timer _animation = new() { Interval = 16 };
        private readonly string _version = $"v{new AppVersionProvider().CurrentVersion}";

        private string _status = string.Empty;
        private string? _detail;
        private int? _percent;
        private float _sweep;

        public SplashForm()
        {
            Context = new ApplicationContext();

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = true;
            Text = "Endurance Race Dashboard";
            BackColor = Background;

            // Without its own icon the taskbar shows the generic Windows Forms one.
            if (_icon is not null)
            {
                Icon = _icon;
            }

            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);

            _animation.Tick += (_, _) =>
            {
                _sweep = (_sweep + 0.012f) % 1.4f;
                Invalidate(ProgressBounds());
            };
            _animation.Start();
        }

        /// <summary>Its message loop; ended to close the splash.</summary>
        public ApplicationContext Context { get; }

        private float DpiScale => DeviceDpi / 96f;

        protected override CreateParams CreateParams
        {
            get
            {
                // A drop shadow, which a borderless window otherwise lacks.
                const int CsDropShadow = 0x00020000;
                var parameters = base.CreateParams;
                parameters.ClassStyle |= CsDropShadow;
                return parameters;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            PlaceOnScreen();
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            PlaceOnScreen();
        }

        private void PlaceOnScreen()
        {
            var size = new Size((int)(BaseWidth * DpiScale), (int)(BaseHeight * DpiScale));
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Bounds = new Rectangle(
                area.Left + (area.Width - size.Width) / 2,
                area.Top + (area.Height - size.Height) / 2,
                size.Width,
                size.Height);
        }

        public void SetStatus(string status, int? percent, string? detail)
        {
            _status = status;
            _percent = percent is null ? null : Math.Clamp(percent.Value, 0, 100);
            _detail = detail;
            Invalidate();
        }

        // Dragging anywhere moves the window, as there is no title bar.
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            if (e.Button == MouseButtons.Left)
            {
                Capture = false;
                var message = Message.Create(Handle, 0x00A1 /* WM_NCLBUTTONDOWN */, 2 /* HTCAPTION */, IntPtr.Zero);
                WndProc(ref message);
            }
        }

        private Rectangle ProgressBounds()
        {
            var s = DpiScale;
            var height = Math.Max(3, (int)(4 * s));
            return new Rectangle(0, ClientSize.Height - height, ClientSize.Width, height);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            _background?.Dispose();
            _background = null;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var s = DpiScale;

            // Everything that does not change while the splash is up is drawn once.
            _background ??= RenderBackground();
            g.DrawImageUnscaled(_background, 0, 0);

            var width = ClientSize.Width;
            var left = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                       TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            var right = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                        TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            var hasDetail = !string.IsNullOrEmpty(_detail);

            // Beside the red mark in the picture; in the middle of it when there is no second line.
            var status = _status.ToUpper();
            var room = width - (int)((_percent is null ? 72 : 170) * s);

            int WidthIn(Font font) => TextRenderer.MeasureText(g, status, font, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width;

            using (var statusFont = new Font("Segoe UI Black", 17f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var smallFont = new Font("Segoe UI Black", 14f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                // A long message is set smaller, and only then on two lines.
                var font = WidthIn(statusFont) <= room ? statusFont : smallFont;

                if (hasDetail || WidthIn(font) <= room)
                {
                    TextRenderer.DrawText(g, status, font,
                        new Rectangle((int)(44 * s), (int)((hasDetail ? 290 : 301) * s), room, (int)(24 * s)), Foreground, left);
                }
                else
                {
                    TextRenderer.DrawText(g, status, font, new Rectangle((int)(44 * s), (int)(292 * s), room, (int)(44 * s)), Foreground,
                        TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                }
            }

            using (var detailFont = new Font("Segoe UI", 12.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                if (hasDetail)
                {
                    TextRenderer.DrawText(g, _detail, detailFont,
                        new Rectangle((int)(44 * s), (int)(315 * s), room, (int)(20 * s)), Muted, left);
                }
            }

            using (var versionFont = new Font("Segoe UI Semibold", 11f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                TextRenderer.DrawText(g, _version, versionFont,
                    new Rectangle(width - (int)(228 * s), (int)(26 * s), (int)(200 * s), (int)(18 * s)), Muted, right);
            }

            if (_percent is { } shown)
            {
                using var percentFont = new Font("Segoe UI Black", 26f * s, FontStyle.Regular, GraphicsUnit.Pixel);
                TextRenderer.DrawText(g, $"{shown}%", percentFont,
                    new Rectangle(width - (int)(128 * s), (int)(294 * s), (int)(100 * s), (int)(38 * s)), Foreground, right);
            }

            DrawProgress(g, ProgressBounds());
        }

        private Bitmap RenderBackground()
        {
            var size = ClientSize;
            var bitmap = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height));

            using var g = Graphics.FromImage(bitmap);
            g.Clear(Background);

            if (_picture is not null)
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                // Mirrored at its edges, or they would blend with the empty space around it.
                using var edges = new ImageAttributes();
                edges.SetWrapMode(WrapMode.TileFlipXY);
                g.DrawImage(_picture, new Rectangle(Point.Empty, size), 0, 0, _picture.Width, _picture.Height, GraphicsUnit.Pixel, edges);
            }

            return bitmap;
        }

        private void DrawProgress(Graphics g, Rectangle bar)
        {
            using var track = new SolidBrush(Track);
            using var fill = new SolidBrush(Accent);
            g.FillRectangle(track, bar);

            if (_percent is { } percent)
            {
                g.FillRectangle(fill, bar with { Width = bar.Width * percent / 100 });
                return;
            }

            // Busy without a known length: a segment sweeps across the track.
            var segment = bar.Width * 0.3f;
            var left = bar.Left + (bar.Width + segment) * _sweep / 1.4f - segment;
            var start = Math.Max(bar.Left, left);
            var end = Math.Min(bar.Right, left + segment);

            if (end - start > 1)
            {
                g.FillRectangle(fill, start, bar.Top, end - start, bar.Height);
            }
        }

        private static Bitmap? LoadPicture()
        {
            try
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("EnduranceRace.splash.jpg");

                if (stream is null)
                {
                    return null;
                }

                // Copied, because a bitmap read from a stream needs that stream for as long as it lives.
                using var source = Image.FromStream(stream);
                return new Bitmap(source);
            }
            catch
            {
                return null;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _animation.Dispose();
                _picture?.Dispose();
                _background?.Dispose();
            }

            base.Dispose(disposing);

            if (disposing)
            {
                _icon?.Dispose();
            }
        }
    }
}

