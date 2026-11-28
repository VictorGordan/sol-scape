using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using SolScape.Core;
using SolScape.Engine;
using SolScape.Platform;
using SolScape.Sources;

namespace SolScape.UI
{
    /// <summary>
    /// The screens as Windows arranges them, each previewing its (unsaved) settings with the latest thumbnail of its
    /// source. Click a screen to select it.
    /// </summary>
    internal sealed class ScreenMap : Control
    {
        private readonly Ui _ui;
        private readonly IReadOnlyList<MonitorInfo> _monitors;
        private readonly Func<string, ScreenConfig> _config;
        private readonly ThumbnailStore _thumbs;
        private readonly Dictionary<string, RectangleF> _hit = new Dictionary<string, RectangleF>();
        private string _hover;

        public string SelectedId { get; set; }
        public event Action<string> SelectedChanged;

        public ScreenMap(Ui ui, IReadOnlyList<MonitorInfo> monitors, Func<string, ScreenConfig> config, ThumbnailStore thumbs)
        {
            _ui = ui; _monitors = monitors; _config = config; _thumbs = thumbs;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AccessibleRole = AccessibleRole.List;
            AccessibleName = "Screens";
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string id = HitTest(e.Location);
            Cursor = id != null && monitorCount > 1 ? Cursors.Hand : Cursors.Default;
            if (id != _hover) { _hover = id; Invalidate(); }
        }

        private int monitorCount => _monitors.Count;

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hover != null) { _hover = null; Invalidate(); }
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            string id = HitTest(e.Location);
            if (id != null && !string.Equals(id, SelectedId, StringComparison.OrdinalIgnoreCase))
            {
                SelectedId = id;
                Invalidate();
                SelectedChanged?.Invoke(id);
            }
        }

        private string HitTest(Point p)
        {
            foreach (var kv in _hit) if (kv.Value.Contains(p)) return kv.Key;
            return null;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Bg);
            _hit.Clear();
            if (_monitors.Count == 0) return;

            int minX = _monitors.Min(m => m.Bounds.Left), minY = _monitors.Min(m => m.Bounds.Top);
            int maxX = _monitors.Max(m => m.Bounds.Right), maxY = _monitors.Max(m => m.Bounds.Bottom);
            float pad = _ui.S(3);
            float k = Math.Min((Width - 2 * pad) / Math.Max(1, maxX - minX), (Height - 2 * pad) / Math.Max(1, maxY - minY));
            float ox = (Width - (maxX - minX) * k) / 2f - minX * k;
            float oy = (Height - (maxY - minY) * k) / 2f - minY * k;
            float gap = _monitors.Count > 1 ? _ui.S(12) : 0;

            foreach (var m in _monitors)
            {
                // Shrunk about its centre by the same factor both ways, so the preview keeps the screen's shape
                // (the picture is scaled by the width; a different height would crop its bottom).
                float w = m.Width * k, h = m.Height * k;
                float f = Math.Max(0.5f, (Math.Min(w, h) - gap) / Math.Min(w, h));
                var r = new RectangleF(ox + m.Bounds.X * k + w * (1 - f) / 2, oy + m.Bounds.Y * k + h * (1 - f) / 2, w * f, h * f);
                _hit[m.Id] = r;
                DrawScreen(g, m, r);
            }
        }

        private void DrawScreen(Graphics g, MonitorInfo m, RectangleF r)
        {
            var c = _config(m.Id);
            bool selected = string.Equals(m.Id, SelectedId, StringComparison.OrdinalIgnoreCase);
            bool hover = string.Equals(m.Id, _hover, StringComparison.OrdinalIgnoreCase);
            float radius = _ui.S(4);

            using (var path = Theme.RoundedRect(r, radius))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var src = c.Enabled ? ImageSource.ForKey(c.SourceKey) : null;
                using (var bg = new SolidBrush(src != null ? Color.Black : Theme.Control)) g.FillPath(bg, path);

                if (src != null)
                {
                    var state = g.Save();
                    g.SetClip(path, CombineMode.Intersect);
                    float s = r.Width / m.Width;
                    var placement = Framing.Resolve(c, m.Width, m.Height);
                    var sq = Framing.Square(placement, src.DiskFraction);
                    var squareF = new RectangleF(r.X + (float)(sq.X * s), r.Y + (float)(sq.Y * s), (float)(sq.W * s), (float)(sq.H * s));
                    var thumb = _thumbs.Get(src.Key);
                    if (thumb != null)
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(thumb, squareF);
                        if (src.MaskOutsideDisk)
                        {
                            float d = (float)(placement.Diameter * s * 1.002);
                            using (var around = new GraphicsPath(FillMode.Alternate))
                            {
                                around.AddRectangle(r);
                                around.AddEllipse(r.X + (float)(placement.CenterX * s) - d / 2, r.Y + (float)(placement.CenterY * s) - d / 2, d, d);
                                g.FillPath(Brushes.Black, around);
                            }
                        }
                    }
                    else
                    {
                        // No picture yet: the disk's outline still shows the framing.
                        float d = (float)(placement.Diameter * s);
                        var disk = new RectangleF(r.X + (float)(placement.CenterX * s) - d / 2, r.Y + (float)(placement.CenterY * s) - d / 2, d, d);
                        using (var b = new SolidBrush(Theme.ControlHover)) g.FillEllipse(b, disk);
                    }
                    g.Restore(state);
                }
                else
                {
                    TextRenderer.DrawText(g, "Off", _ui.Small, Rectangle.Round(r), Theme.Muted,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }

                float bw = selected ? Math.Max(2f, _ui.Scale * 2f) : 1f;
                var color = selected ? Theme.Accent : hover ? Theme.Muted : Theme.Border;
                using (var inner = Theme.RoundedRect(RectangleF.Inflate(r, -bw / 2, -bw / 2), radius))
                using (var pen = new Pen(color, bw))
                    g.DrawPath(pen, inner);
            }

            if (_monitors.Count > 1)
            {
                string n = m.Number.ToString();
                // A rounded square, the number centred on its ink (wider only for two digits).
                float side = _ui.S(24);
                float bwid = n.Length > 1
                    ? side + TextRenderer.MeasureText(n.Substring(1), _ui.Semibold, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width
                    : side;
                var badge = new RectangleF((float)Math.Round(r.X + _ui.S(6)), (float)Math.Round(r.Y + _ui.S(6)), bwid, side);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = Theme.RoundedRect(badge, _ui.S(5)))
                using (var b = new SolidBrush(selected ? Theme.Accent : Color.FromArgb(220, Theme.Surface)))
                    g.FillPath(b, path);
                Theme.DrawCentered(g, n, _ui.Semibold, badge, selected ? Theme.Bg : Theme.Text);
            }
        }
    }
}
