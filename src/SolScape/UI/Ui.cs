using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace SolScape.UI
{
    /// <summary>
    /// Explicit DPI scaling for one window: every size goes through <see cref="S(int)"/> and fonts are pixel-sized
    /// for the window's monitor (WinForms' own auto-scaling on .NET Framework is unreliable on mixed-DPI setups).
    /// </summary>
    internal sealed class Ui : IDisposable
    {
        public readonly float Scale;
        /// <summary>Type scale (px at 96 DPI): page title 24, section 16, body 13, notes 12.</summary>
        public readonly Font Text, Semibold, Small, Heading, Section, Brand, Greek;

        /// <summary>Line height of wrapped text, as a multiple of the font size.</summary>
        public const float LineSpacing = 1.5f;

        /// <summary>Corner radius of boxes, buttons and inputs (px at 96 DPI).</summary>
        public const int Radius = 6;

        public Ui(float scale)
        {
            Scale = scale <= 0 ? 1f : scale;
            Text = Px("Segoe UI", 13f);
            Semibold = Px("Segoe UI Semibold", 13f);
            Small = Px("Segoe UI", 12f);
            Heading = Px("Segoe UI Semibold", 24f);
            Section = Px("Segoe UI Semibold", 16f);
            Brand = Px("Segoe UI Semibold", 21f);
            Greek = new Font(Theme.GreekFontName, 14f * Scale, FontStyle.Italic, GraphicsUnit.Pixel);
        }

        public static Ui ForScreen(Screen s) => new Ui(Screens.Scale(s));

        private Font Px(string family, float px) => new Font(family, px * Scale, FontStyle.Regular, GraphicsUnit.Pixel);

        public int S(int v) => (int)Math.Round(v * Scale);
        public Size S(int w, int h) => new Size(S(w), S(h));
        public Padding P(int l, int t, int r, int b) => new Padding(S(l), S(t), S(r), S(b));

        public void Dispose()
        {
            Text.Dispose(); Semibold.Dispose(); Small.Dispose(); Heading.Dispose(); Section.Dispose(); Brand.Dispose(); Greek.Dispose();
        }

        // ---------------- control factories ----------------

        /// <summary>Height of a row of controls (buttons, inputs), px at 96 DPI.</summary>
        public const int RowHeight = 32;

        /// <summary>A one-line label, level with the controls in its row.</summary>
        public TextBlock Label(string text, bool muted = false, Font font = null) => new TextBlock(S(2000), 0, S(RowHeight))
        {
            Text = text,
            ForeColor = muted ? Theme.Muted : Theme.Text,
            Font = font ?? Text,
            Margin = P(0, 0, 8, 0),
        };

        /// <summary>A fixed-width label column so rows line up.</summary>
        public TextBlock Field(string text, int width) => new TextBlock(S(width), S(width), S(RowHeight))
        {
            Text = text,
            ForeColor = Theme.Muted,
            Font = Text,
            Margin = new Padding(0),
        };

        /// <summary>A page's title.</summary>
        public TextBlock Title(string text) => new TextBlock(S(2000), 0, 0, 1.25f)
        {
            Text = text,
            Font = Heading,
            ForeColor = Theme.Text,
            Margin = P(0, 0, 0, 10),
        };

        /// <summary>A muted paragraph, wrapped to <paramref name="width"/> with <see cref="LineSpacing"/>.</summary>
        public TextBlock Paragraph(string text, int width, int bottom = 8, Font font = null) => new TextBlock(S(width))
        {
            Text = text,
            Font = font ?? Text,
            ForeColor = Theme.Muted,
            Margin = P(0, 0, 0, bottom),
        };

        public TextBlock SectionTitle(string text) => new TextBlock(S(2000), 0, 0, 1.25f)
        {
            Text = text,
            Font = Section,
            ForeColor = Theme.Text,
            Margin = P(0, 28, 0, 10),
        };

        public RoundButton Button(string text, EventHandler onClick, bool accent = false)
        {
            var b = new RoundButton(this)
            {
                Text = text,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Font = accent ? Semibold : Text,
                Padding = P(10, 2, 10, 2),
                Margin = P(0, 0, 12, 0),
                MinimumSize = new Size(0, S(32)),
                Cursor = Cursors.Hand,
                UseMnemonic = false,
                Accent = accent,
            };
            if (onClick != null) b.Click += onClick;
            return b;
        }

        public static void StyleButton(Button b, bool accent)
        {
            if (b is RoundButton r) r.Accent = accent;
        }

        public CheckBox Check(string text, bool value, Action<bool> onChange)
        {
            var c = new DarkCheckBox(this)
            {
                Text = text,
                Checked = value,
                AutoSize = true,
                ForeColor = Theme.Text,
                Font = Text,
                Margin = P(0, 3, 0, 3),
                Cursor = Cursors.Hand,
            };
            c.CheckedChanged += (s, e) => onChange?.Invoke(c.Checked);
            return c;
        }

        /// <summary>A drop-down in the app's style (see <see cref="DropDown"/>).</summary>
        public DropDown Combo(int width) => new DropDown(this)
        {
            Font = Text,
            Size = S(width, RowHeight),
            Margin = P(0, 0, 8, 0),
        };

        /// <summary>An ⓘ that explains the control beside it; <paramref name="height"/> (px) matches that control's.</summary>
        public InfoIcon Info(string text, int height) => new InfoIcon(this, text, height);

        /// <summary>A faint horizontal line across a page.</summary>
        public Control Divider(int width, int top, int bottom) => new Panel
        {
            Size = new Size(S(width), Math.Max(1, (int)Scale)),
            BackColor = Theme.Divider,
            Margin = P(0, top, 0, bottom),
        };

        /// <summary>A muted paragraph after a bullet, its lines hanging clear of the bullet.</summary>
        public Control Bullet(string text, int width, int bottom = 6)
        {
            var dot = new TextBlock(S(16), S(16)) { Text = "•", Font = Text, ForeColor = Theme.Muted, Margin = Padding.Empty };
            var row = Row(dot, Paragraph(text, width - 16, 0));
            row.Margin = P(0, 0, 0, bottom);
            return row;
        }

        public NumberBox Number(int min, int max, int value, int step, string suffix, Action<int> onChange)
        {
            var n = new NumberBox(this, min, max, value, step, suffix);
            if (onChange != null) n.ValueChanged += onChange;
            return n;
        }

        public FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = P(0, 0, 0, 10),
                BackColor = Color.Transparent,
            };
            row.Controls.AddRange(controls);
            return row;
        }

        public FlowLayoutPanel Column() => new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = new Padding(0),
            BackColor = Color.Transparent,
        };
    }

    /// <summary>Tooltip drawn in the app's style.</summary>
    internal sealed class DarkToolTip : ToolTip
    {
        private const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.Left;
        private readonly Font _font;
        private readonly int _pad, _maxWidth;

        public DarkToolTip(Font font, float scale, int maxWidth = 380)
        {
            _font = font;
            _pad = (int)Math.Round(8 * scale);
            _maxWidth = (int)Math.Round(maxWidth * scale);
            OwnerDraw = true;
            ShowAlways = true;
            InitialDelay = 250;
            ReshowDelay = 100;
            AutoPopDelay = 30000;
            UseAnimation = false;
            UseFading = false;
            Popup += (s, e) =>
            {
                var t = TextRenderer.MeasureText(GetToolTip(e.AssociatedControl), _font, new Size(_maxWidth, int.MaxValue), Flags);
                e.ToolTipSize = new Size(t.Width + 2 * _pad, t.Height + 2 * _pad);
            };
            Draw += (s, e) =>
            {
                var g = e.Graphics;
                using (var bg = new SolidBrush(Theme.Surface)) g.FillRectangle(bg, e.Bounds);
                using (var pen = new Pen(Theme.Border))
                    g.DrawRectangle(pen, e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1);
                TextRenderer.DrawText(g, e.ToolTipText, _font, Rectangle.Inflate(e.Bounds, -_pad, -_pad), Theme.Text, Flags);
            };
        }
    }

    /// <summary>Check box drawn in the app's style: rounded box, accent fill + dark tick when checked.</summary>
    internal sealed class DarkCheckBox : CheckBox
    {
        private readonly Ui _ui;
        private bool _hover;

        public DarkCheckBox(Ui ui)
        {
            _ui = ui;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            var t = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            int box = _ui.S(16);
            return new Size(box + _ui.S(10) + t.Width + _ui.S(2), Math.Max(box, t.Height) + _ui.S(6));
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            int box = _ui.S(16);
            var r = new RectangleF(0.5f, (Height - box) / 2f, box - 1, box - 1);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (var path = Theme.RoundedRect(r, _ui.S(3)))
            {
                if (Checked)
                {
                    using (var b = new SolidBrush(_hover ? Theme.AccentHover : Theme.Accent)) g.FillPath(b, path);
                    using (var pen = new Pen(Theme.Bg, Math.Max(1.5f, _ui.Scale * 2f)))
                    {
                        pen.StartCap = pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                        g.DrawLines(pen, new[]
                        {
                            new PointF(r.X + r.Width * 0.24f, r.Y + r.Height * 0.52f),
                            new PointF(r.X + r.Width * 0.43f, r.Y + r.Height * 0.71f),
                            new PointF(r.X + r.Width * 0.77f, r.Y + r.Height * 0.31f),
                        });
                    }
                }
                else
                {
                    using (var b = new SolidBrush(Theme.Control)) g.FillPath(b, path);
                    using (var pen = new Pen(_hover ? Theme.Muted : Theme.Border)) g.DrawPath(pen, path);
                }
            }
            var textRect = new Rectangle(box + _ui.S(10), TextMetrics.CenterOffset(Font), Width - box - _ui.S(10), Height);
            TextRenderer.DrawText(g, Text, Font, textRect, Enabled ? Theme.Text : Theme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }

}
