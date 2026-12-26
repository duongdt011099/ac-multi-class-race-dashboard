using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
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
internal sealed class SplashScreen : IStartupProgress, IDisposable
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
        private const int BaseWidth = 520;
        private const int BaseHeight = 320;

        // The same design as the splash the setup shows while it installs an update
        // (installer-assets\make-wizard-images.ps1 and BuildUpdateSplash in the .iss): keep them in step.
        private static readonly Color BackgroundTop = Color.FromArgb(0x16, 0x16, 0x1b);
        private static readonly Color BackgroundBottom = Color.FromArgb(0x06, 0x06, 0x07);
        private static readonly Color Border = Color.FromArgb(0x24, 0x24, 0x2b);
        private static readonly Color Accent = Color.FromArgb(0xe1, 0x06, 0x00);
        private static readonly Color AccentHot = Color.FromArgb(0xff, 0x2e, 0x24);
        private static readonly Color AccentDeep = Color.FromArgb(0xa3, 0x04, 0x00);
        private static readonly Color Track = Color.FromArgb(0x22, 0x22, 0x2a);
        private static readonly Color Foreground = Color.FromArgb(0xf3, 0xf3, 0xf5);
        private static readonly Color Muted = Color.FromArgb(0x8d, 0x8d, 0x99);

        private readonly Icon? _icon = DashboardIcon.Load();
        private readonly Bitmap? _logo = LoadLogo();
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
            BackColor = BackgroundBottom;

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
            return new Rectangle((int)(60 * s), (int)(266 * s), (int)(400 * s), Math.Max(3, (int)(4 * s)));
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

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            var width = ClientSize.Width;
            var centered = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                           TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

            using (var statusFont = new Font("Segoe UI Semibold", 16f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                TextRenderer.DrawText(g, _status, statusFont,
                    new Rectangle((int)(24 * s), (int)(200 * s), width - (int)(48 * s), (int)(28 * s)), Foreground, centered);
            }

            using (var detailFont = new Font("Segoe UI", 12.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                if (!string.IsNullOrEmpty(_detail))
                {
                    TextRenderer.DrawText(g, _detail, detailFont,
                        new Rectangle((int)(24 * s), (int)(228 * s), width - (int)(48 * s), (int)(22 * s)), Muted, centered);
                }
            }

            using (var footerFont = new Font("Segoe UI", 11f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                TextRenderer.DrawText(g, _version, footerFont,
                    new Rectangle((int)(20 * s), (int)(288 * s), (int)(200 * s), (int)(20 * s)), Muted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                if (_percent is { } shown)
                {
                    TextRenderer.DrawText(g, $"{shown}%", footerFont,
                        new Rectangle(width - (int)(220 * s), (int)(288 * s), (int)(200 * s), (int)(20 * s)), Muted,
                        TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
            }

            DrawProgress(g, ProgressBounds());
        }

        private Bitmap RenderBackground()
        {
            var s = DpiScale;
            var size = ClientSize;
            var bitmap = new Bitmap(Math.Max(1, size.Width), Math.Max(1, size.Height));

            using var g = Graphics.FromImage(bitmap);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            var all = new Rectangle(Point.Empty, size);
            using (var fill = new LinearGradientBrush(all, BackgroundTop, BackgroundBottom, 90f))
            {
                g.FillRectangle(fill, all);
            }

            // A soft red glow rising from below the progress bar.
            using (var glowPath = new GraphicsPath())
            {
                glowPath.AddEllipse(-40 * s, 200 * s, 600 * s, 260 * s);
                using var glow = new PathGradientBrush(glowPath)
                {
                    CenterColor = Color.FromArgb(64, Accent),
                    SurroundColors = [Color.FromArgb(0, Accent)]
                };
                g.FillPath(glow, glowPath);
            }

            // Accent line along the top, brightest in the middle.
            var accentBounds = new Rectangle(0, 0, size.Width, Math.Max(2, (int)(3 * s)));
            using (var accent = new LinearGradientBrush(accentBounds, Accent, Accent, 0f))
            {
                accent.InterpolationColors = new ColorBlend
                {
                    Colors = [Color.FromArgb(0, Accent), AccentHot, Color.FromArgb(0, Accent)],
                    Positions = [0f, 0.5f, 1f]
                };
                g.FillRectangle(accent, accentBounds);
            }

            using (var border = new Pen(Border, 1))
            {
                g.DrawRectangle(border, 0, 0, size.Width - 1, size.Height - 1);
            }

            if (_logo is not null)
            {
                var height = 140 * s;
                var width = _logo.Width * height / _logo.Height;
                g.DrawImage(_logo, (size.Width - width) / 2, 34 * s, width, height);
            }

            return bitmap;
        }

        private void DrawProgress(Graphics g, Rectangle bar)
        {
            using var trackBrush = new SolidBrush(Track);
            using var fillBrush = new LinearGradientBrush(bar with { Width = Math.Max(1, bar.Width) }, AccentDeep, AccentHot, 0f);
            FillRounded(g, trackBrush, bar);

            if (_percent is { } percent)
            {
                if (percent > 0)
                {
                    FillRounded(g, fillBrush, bar with { Width = Math.Max(bar.Height, bar.Width * percent / 100) });
                }

                return;
            }

            // Busy without a known length: a segment sweeps across the track.
            var segment = bar.Width * 0.3f;
            var left = bar.Left + (bar.Width + segment) * _sweep / 1.4f - segment;
            var start = Math.Max(bar.Left, left);
            var end = Math.Min(bar.Right, left + segment);

            if (end - start > 1)
            {
                var state = g.Save();
                g.SetClip(bar);
                FillRounded(g, fillBrush, new RectangleF(start, bar.Top, end - start, bar.Height));
                g.Restore(state);
            }
        }

        private static void FillRounded(Graphics g, Brush brush, RectangleF rect)
        {
            var radius = rect.Height;

            using var path = new GraphicsPath();
            path.AddArc(rect.Left, rect.Top, radius, radius, 90, 180);
            path.AddArc(rect.Right - radius, rect.Top, radius, radius, 270, 180);
            path.CloseFigure();
            g.FillPath(brush, path);
        }

        /// <summary>
        /// The logo is white and red on solid black. Its brightness becomes its opacity, so it sits on the
        /// gradient without a black box around it. Shrunk first: it is only ever drawn about 210 px wide.
        /// </summary>
        private static Bitmap? LoadLogo()
        {
            try
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("EnduranceRace.logo.png");

                if (stream is null)
                {
                    return null;
                }

                using var source = Image.FromStream(stream);
                const int height = 420;
                var width = source.Width * height / source.Height;
                var logo = new Bitmap(width, height, PixelFormat.Format32bppArgb);

                using (var g = Graphics.FromImage(logo))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(source, 0, 0, width, height);
                }

                var data = logo.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                var pixels = new byte[data.Stride * height];
                Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);

                for (var i = 0; i < pixels.Length; i += 4)
                {
                    int blue = pixels[i], green = pixels[i + 1], red = pixels[i + 2];
                    var brightness = Math.Max(red, Math.Max(green, blue));

                    if (brightness == 0)
                    {
                        pixels[i + 3] = 0;
                        continue;
                    }

                    pixels[i] = (byte)(blue * 255 / brightness);
                    pixels[i + 1] = (byte)(green * 255 / brightness);
                    pixels[i + 2] = (byte)(red * 255 / brightness);
                    pixels[i + 3] = (byte)brightness;
                }

                Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
                logo.UnlockBits(data);

                return logo;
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
                _logo?.Dispose();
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

