using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using SolScape.Core;
using SolScape.Platform;
using SolScape.Sources;

namespace SolScape.UI
{
    /// <summary>
    /// The one settings window. Built in code, scaled explicitly for its monitor's DPI (rebuilt when dragged to a
    /// monitor with a different DPI), and disposed when closed so the tray app stays light.
    /// </summary>
    internal sealed class SettingsForm : Form
    {
        private const int FieldWidth = 100;
        private const int ContentWidth = 560;
        private const int SidebarWidth = 184;
        private const int Width96 = 820, Height96 = 750;
        /// <summary>Space between the sidebar and a page, and above it (px at 96 DPI).</summary>
        private const int PageLeft = 44, PageTop = 26;
        private const string UpdatesPage = "Screen Updates";
        private static readonly string[] Pages = { "Screens", UpdatesPage, "Theme", "General" };
        public static IReadOnlyList<string> PageNames => Pages;

        private readonly IAppHost _host;
        private readonly List<RoundButton> _nav = new List<RoundButton>();
        private Ui _ui;
        private DarkToolTip _tip;
        private Icon _icon;
        private bool _taskbarIdentity;
        private Panel _sidebar, _content;
        private string _page = Pages[0];

        // Screens page: edits stay drafts until Apply.
        private List<MonitorInfo> _monitors = new List<MonitorInfo>();
        private readonly Dictionary<string, ScreenConfig> _drafts = new Dictionary<string, ScreenConfig>(StringComparer.OrdinalIgnoreCase);
        private string _selectedId;
        private ScreenMap _map;
        private NumberBox _sizeBox, _xBox, _yBox;
        private readonly List<Button> _presetButtons = new List<Button>();
        private Button _applyButton, _undoButton;
        private TextBlock _screenStatus, _updatesStatus;
        private Button _nowButton, _pauseButton;

        // General page: updating SolScape itself (rebuilt in place as its state changes).
        private FlowLayoutPanel _appUpdateBox;
        private TextBlock _appUpdateLabel;
        private DropDown _versionList;
        private bool _fillingVersions, _shownListing, _appUpdateRefreshQueued;
        private List<Version> _shownVersions;
        private AppUpdateStage _shownStage;

        /// <summary>The page on screen (reopened after an in-app update).</summary>
        public string CurrentPage => _page;

        public SettingsForm(IAppHost host, string page = null)
        {
            _host = host;
            if (page != null && Array.IndexOf(Pages, page) >= 0) _page = page;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Text = "SolScape";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.Manual;
            SetIcon();

            // Open centred on the monitor under the mouse, sized for that monitor's DPI.
            var screen = Screen.FromPoint(Cursor.Position);
            _ui = Ui.ForScreen(screen);
            Font = _ui.Text;
            ClientSize = _ui.S(Width96, Height96);
            var wa = screen.WorkingArea;
            if (Height > wa.Height) // a short screen: the page scrolls instead
                ClientSize = new Size(ClientSize.Width, Math.Max(_ui.S(400), ClientSize.Height - (Height - wa.Height)));
            Location = new Point(wa.Left + Math.Max(0, (wa.Width - Width) / 2), wa.Top + Math.Max(0, (wa.Height - Height) / 2));

            _host.StatusChanged += OnStatusChanged;
            _host.Thumbnails.Changed += OnThumbnailsChanged;
            _host.AppUpdates.Changed += OnAppUpdateChanged;
            Build();
        }

        private void SetIcon()
        {
            var old = _icon;
            _icon = AppIcon.Create();
            Icon = _icon;
            old?.Dispose();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.DarkTitleBar(Handle);
            // Every theme, the default included: a taskbar identity of its own, so the button shows the themed icon
            // (see TaskbarIdentity). Its .ico file is named after its content, so Windows' icon cache can never show
            // an outdated logo (as it did for the exe's own icon after the logo changed).
            string theme = Theme.Current?.Id ?? ThemeIds.Default;
            string icon = AppIcon.CurrentFile();
            _taskbarIdentity = icon != null;
            if (_taskbarIdentity)
                TaskbarIdentity.Set(Handle, "VictorGordan.SolScape.Theme." + theme, icon + ",0",
                    "\"" + Application.ExecutablePath + "\"", "SolScape");
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            // The shell asks windows to clear these before they go away.
            if (_taskbarIdentity) TaskbarIdentity.Set(Handle, null, null, null, null);
            _taskbarIdentity = false;
            base.OnHandleDestroyed(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _host.StatusChanged -= OnStatusChanged;
            _host.Thumbnails.Changed -= OnThumbnailsChanged;
            _host.AppUpdates.Changed -= OnAppUpdateChanged;
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _tip?.Dispose();
                _ui?.Dispose();
                _icon?.Dispose();
            }
            base.Dispose(disposing);
        }

        /// <summary>Moved to a monitor with another DPI: rebuild everything at the new scale.</summary>
        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            e.Cancel = true; // we scale ourselves
            var old = _ui;
            _ui = new Ui(e.DeviceDpiNew / 96f);
            Font = _ui.Text;
            var loc = e.SuggestedRectangle.Location;
            ClientSize = _ui.S(Width96, Height96);
            Location = loc;
            // Rebuild after this message: WM_DPICHANGED is an input-synchronous call, during which COM refuses
            // outgoing calls (the Screens page asks the wallpaper API for the monitors).
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed) return;
                Build();
                old.Dispose();
            }));
        }

        private void OnStatusChanged()
        {
            if (IsDisposed) return;
            UpdateUpdatesControls();
            if (_screenStatus != null && !_screenStatus.IsDisposed) _screenStatus.Text = ScreenStatus(Selected);
            UpdateApplyState();
        }

        private void OnThumbnailsChanged() => _map?.Invalidate();

        private void Build()
        {
            SuspendLayout();
            foreach (Control c in Controls.Cast<Control>().ToList()) c.Dispose();
            _nav.Clear();
            _tip?.Dispose();
            _tip = new DarkToolTip(_ui.Small, _ui.Scale);
            BackColor = Theme.Bg;

            _content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, AutoScroll = true };
            _content.HandleCreated += (s, e) => Native.SetWindowTheme(((Control)s).Handle, "DarkMode_Explorer", null);
            _sidebar = new Panel { Dock = DockStyle.Left, Width = _ui.S(SidebarWidth), BackColor = Theme.Surface };
            Controls.Add(_content);
            Controls.Add(_sidebar);
            BuildSidebar();
            ShowPage(_page);
            ResumeLayout(true);
        }

        /// <summary>The theme changed: redraw everything in it (after the click that changed it has finished).</summary>
        public void ThemeChanged()
        {
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed) return;
                if (IsHandleCreated) Theme.DarkTitleBar(Handle);
                SetIcon(); // the title bar and Alt+Tab follow right away
                Build();
                // The taskbar identity is set as the window is created (OnHandleCreated), and the taskbar doesn't
                // follow later icon changes: a new window handle gets a new button in the new colours. The controls
                // and the page stay.
                if (IsHandleCreated && Visible)
                {
                    bool wasActive = ActiveForm == this;
                    RecreateHandle();
                    if (wasActive) Activate();
                }
            }));
        }

        /// <summary>Screens were added, removed or resized.</summary>
        public void MonitorsChanged()
        {
            if (_page == "Screens") ShowPage("Screens");
        }

        public void ShowPage(string page)
        {
            if (Array.IndexOf(Pages, page) < 0) page = Pages[0];
            _page = page;
            foreach (var b in _nav) StyleNav(b, (string)b.Tag == page);
            _content.AutoScrollPosition = Point.Empty;

            _content.SuspendLayout();
            _tip.RemoveAll();
            InfoBubble.HideAll(this);
            _map = null; _sizeBox = _xBox = _yBox = null; _applyButton = _undoButton = null;
            _screenStatus = _updatesStatus = null;
            _nowButton = _pauseButton = null;
            _appUpdateBox = null; _appUpdateLabel = null; _versionList = null;
            _presetButtons.Clear();
            foreach (Control c in _content.Controls.Cast<Control>().ToList()) c.Dispose();
            Control body;
            switch (page)
            {
                case UpdatesPage: body = BuildUpdates(); break;
                case "Theme": body = BuildTheme(); break;
                case "General": body = BuildGeneral(); break;
                default: body = BuildScreens(); break;
            }
            // Placed, not docked (a docked page would fill the width), with room around it.
            body.Location = new Point(_ui.S(PageLeft), _ui.S(PageTop));
            body.Padding = _ui.P(0, 0, 0, 28);
            _content.Controls.Add(body);
            _content.ResumeLayout(true);
        }

        // ---------------- sidebar ----------------

        private void BuildSidebar()
        {
            _sidebar.Controls.Add(new Label
            {
                Text = "SolScape", Font = _ui.Brand, ForeColor = Theme.Text, AutoSize = true, Location = new Point(_ui.S(20), _ui.S(22)),
            });
            _sidebar.Controls.Add(new Label
            {
                // "the earth, from the sky"
                Text = "γαῖα ἐξ οὐρανοῦ", Font = _ui.Greek, ForeColor = Theme.Accent, AutoSize = true,
                Location = new Point(_ui.S(21), _ui.S(56)), UseMnemonic = false,
            });

            int y = _ui.S(104);
            foreach (var p in Pages)
            {
                var page = p;
                var b = new RoundButton(_ui)
                {
                    Text = page,
                    Tag = page,
                    Nav = true,
                    Backdrop = Theme.Surface,
                    Padding = _ui.P(18, 0, 6, 0),
                    Location = new Point(_ui.S(10), y),
                    Size = new Size(_ui.S(SidebarWidth - 20), _ui.S(38)),
                    Cursor = Cursors.Hand,
                    TabStop = false,
                };
                b.Click += (s, e) => ShowPage(page);
                _nav.Add(b);
                _sidebar.Controls.Add(b);
                y += _ui.S(42);
            }

            // A faint Greek key along the bottom: the one ornament. As tall as the motto's letters, border to border.
            int keyHeight = Math.Max(6, (int)Math.Round(_ui.Greek.Size * 0.86f));
            var meander = new Panel { Dock = DockStyle.Bottom, Height = keyHeight + _ui.S(32), BackColor = Theme.Surface };
            meander.Paint += (s, e) => Theme.DrawMeander(e.Graphics, new RectangleF(0, _ui.S(12), meander.Width, keyHeight),
                Theme.Border, keyHeight / 2f, Math.Max(1f, _ui.Scale), stretch: true);
            _sidebar.Controls.Add(meander);
        }

        private void StyleNav(RoundButton b, bool selected)
        {
            b.Selected = selected;
            b.Font = selected ? _ui.Semibold : _ui.Text;
        }

        // ---------------- page helpers ----------------

        /// <summary>A page: its title (with an ⓘ if <paramref name="info"/> is given), a faint line, an optional intro.</summary>
        private FlowLayoutPanel Page(string title, string subtitle, string info = null)
        {
            var col = _ui.Column();
            var heading = _ui.Title(title);
            heading.Margin = Padding.Empty;
            var row = _ui.Row(heading);
            if (info != null)
            {
                var i = _ui.Info(info, heading.Height);
                i.Margin = _ui.P(2, 0, 0, 0);
                row.Controls.Add(i);
            }
            row.Margin = Padding.Empty;
            col.Controls.Add(row);
            col.Controls.Add(_ui.Divider(ContentWidth, 14, 22));
            if (!string.IsNullOrEmpty(subtitle)) col.Controls.Add(_ui.Paragraph(subtitle, ContentWidth, 20));
            return col;
        }

        /// <summary>A check box with an ⓘ after it.</summary>
        private Control WithInfo(CheckBox check, string info)
        {
            var i = _ui.Info(info, check.GetPreferredSize(Size.Empty).Height);
            i.Margin = new Padding(0, check.Margin.Top, 0, 0);
            var row = _ui.Row(check, i);
            row.Margin = Padding.Empty;
            return row;
        }

        /// <summary>A section title with an ⓘ after it.</summary>
        private Control SectionWithInfo(string title, string info)
        {
            var t = _ui.SectionTitle(title);
            var row = _ui.Row(t);
            row.Margin = t.Margin;
            t.Margin = Padding.Empty;
            var i = _ui.Info(info, t.Height);
            i.Margin = _ui.P(2, 0, 0, 0);
            row.Controls.Add(i);
            return row;
        }

        /// <summary>Room for the ⓘ after a full-width input (its width plus the input's right margin), at 96 DPI.</summary>
        private const int InfoRoom = 30;

        private TextBlock Field(string text) => _ui.Field(text, FieldWidth);

        private Control Indent(Control c, int bottom = 8)
        {
            c.Margin = new Padding(_ui.S(FieldWidth), 0, 0, _ui.S(bottom));
            return c;
        }

        private static void OpenFolder(string path)
        {
            try
            {
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = true });
            }
            catch (Exception ex) { Program.LogError(ex); }
        }

        // ---------------- Screens ----------------

        private MonitorInfo Selected => _monitors.FirstOrDefault(m => string.Equals(m.Id, _selectedId, StringComparison.OrdinalIgnoreCase));

        private ScreenConfig Draft(string id) => _drafts[id];

        private Control BuildScreens()
        {
            var col = Page("Screens", "Choose what each screen shows and how the Earth is framed on it.");
            _monitors = _host.CurrentMonitors();
            if (_monitors.Count == 0)
            {
                col.Controls.Add(_ui.Paragraph("Windows didn't report any screens.", ContentWidth));
                return col;
            }
            foreach (var m in _monitors)
                if (!_drafts.ContainsKey(m.Id)) _drafts[m.Id] = _host.Settings.ScreenFor(m.Id, m.FriendlyName).Clone();
            if (Selected == null) _selectedId = (_monitors.FirstOrDefault(m => m.Primary) ?? _monitors[0]).Id;
            var mon = Selected;
            var d = Draft(mon.Id);

            _map = new ScreenMap(_ui, _monitors, Draft, _host.Thumbnails)
            {
                Size = _ui.S(ContentWidth, _monitors.Count > 1 ? 164 : 190),
                SelectedId = _selectedId,
                Margin = _ui.P(0, 0, 0, 16),
            };
            _map.SelectedChanged += id => { _selectedId = id; BeginInvoke(new Action(() => ShowPage("Screens"))); };
            col.Controls.Add(_map);

            var which = _ui.Label((_monitors.Count > 1 ? $"Screen {mon.Number}  ·  " : "") + mon.Describe(), font: _ui.Semibold);
            which.Margin = _ui.P(0, 0, 14, 0);
            var whichRow = _ui.Row(which);
            if (_monitors.Count > 1) whichRow.Controls.Add(_ui.Button("Identify", (o, e) => IdentifyOverlay.ShowAll(_monitors)));
            whichRow.Margin = Padding.Empty;
            col.Controls.Add(whichRow);
            col.Controls.Add(_ui.Divider(ContentWidth, 14, 18));

            // What it shows
            var sources = new[] { SourceIds.Himawari, SourceIds.Eumetsat, SourceIds.Sun, SourceIds.Moon, SourceIds.Off };
            var source = _ui.Combo(ContentWidth - FieldWidth - InfoRoom);
            source.Items.AddRange(new[]
            {
                "Himawari  ·  Asia and the Pacific",
                "EUMETSAT Earth View  ·  Europe and Africa",
                "The Sun  ·  NASA SDO, visible light",
                "The Moon  ·  this hour's phase (NASA render)",
                "Off  ·  keep my own wallpaper",
            });
            source.SelectedIndex = Math.Max(0, Array.IndexOf(sources, d.Source));
            source.SelectedIndexChanged += (o, e) =>
            {
                d.Source = sources[source.SelectedIndex];
                BeginInvoke(new Action(() => ShowPage("Screens")));
            };
            col.Controls.Add(_ui.Row(Field("View"), source, _ui.Info(SourceText(d.Source), source.Height)));

            if (d.Source == SourceIds.Eumetsat)
            {
                var styles = StyleIds.All;
                var style = _ui.Combo(ContentWidth - FieldWidth - InfoRoom);
                style.Items.AddRange(new[]
                {
                    "GeoColour  ·  daylight, with city lights at night",
                    "True colour  ·  daylight only",
                });
                style.SelectedIndex = Math.Max(0, Array.IndexOf(styles, d.Style));
                style.SelectedIndexChanged += (o, e) => { d.Style = styles[style.SelectedIndex]; DraftChanged(); };
                col.Controls.Add(_ui.Row(Field("Style"), style));
            }

            if (d.Enabled)
            {
                var presets = _ui.Row(Field("Framing"));
                foreach (var (id, label, tip) in new[]
                {
                    (PresetIds.Whole, "Whole " + (ImageSource.ForKey(d.SourceKey)?.Body ?? "Earth"), "The full disk with a little space around it."),
                    (PresetIds.Fill, "Fill", "The disk as wide as the screen; the poles run off the top and bottom."),
                    (PresetIds.Horizon, "Horizon", "A huge Earth whose edge arcs across the lower part of the screen."),
                    (PresetIds.Custom, "Custom", "Your own size and position, set below."),
                })
                {
                    var preset = id;
                    var b = _ui.Button(label, (o, e) => SetPreset(preset));
                    b.Tag = preset;
                    b.Margin = _ui.P(0, 0, 10, 0);
                    _tip.SetToolTip(b, tip);
                    _presetButtons.Add(b);
                    presets.Controls.Add(b);
                }
                presets.Margin = _ui.P(0, 4, 0, 14);
                col.Controls.Add(presets);

                Framing.Values(d, mon.Width, mon.Height, out double size, out double ox, out double oy);
                _sizeBox = _ui.Number((int)Framing.MinSize, (int)Framing.MaxSize, (int)Math.Round(size), 5, " %", v => EditFraming(v, null, null));
                _xBox = _ui.Number(-(int)Framing.MaxOffset, (int)Framing.MaxOffset, (int)Math.Round(ox), 5, " %", v => EditFraming(null, v, null));
                _yBox = _ui.Number(-(int)Framing.MaxOffset, (int)Framing.MaxOffset, (int)Math.Round(oy), 5, " %", v => EditFraming(null, null, v));
                col.Controls.Add(_ui.Row(Field("Size"), _sizeBox, _ui.Label("of the screen's height", muted: true, font: _ui.Small)));
                col.Controls.Add(_ui.Row(Field("Across"), _xBox, _ui.Label("of the width, to the right", muted: true, font: _ui.Small)));
                col.Controls.Add(_ui.Row(Field("Down"), _yBox, _ui.Label("of the height, downwards", muted: true, font: _ui.Small)));
                StylePresetButtons();

                var caption = _ui.Check("Show the satellite and the time in a corner", d.Caption,
                    v => { d.Caption = v; DraftChanged(); });
                col.Controls.Add(Indent(caption, 16));
                caption.Margin = new Padding(caption.Margin.Left, _ui.S(4), 0, caption.Margin.Bottom);
            }

            _applyButton = _ui.Button("Apply", (o, e) => Apply(), accent: true);
            _undoButton = _ui.Button("Undo changes", (o, e) => UndoDrafts());
            var actions = _ui.Row(_applyButton, _undoButton);
            if (_monitors.Count > 1)
            {
                var all = _ui.Button("Use on all screens", (o, e) =>
                {
                    foreach (var other in _drafts.Values) if (!ReferenceEquals(other, d)) other.CopyLookFrom(d);
                    DraftChanged();
                });
                _tip.SetToolTip(all, "Gives every screen this screen's source, style and framing. Each is still rendered at its own resolution.");
                actions.Controls.Add(all);
            }
            col.Controls.Add(Indent(actions, 8));
            _screenStatus = _ui.Paragraph(ScreenStatus(mon), ContentWidth - FieldWidth, 0, _ui.Small);
            col.Controls.Add(Indent(_screenStatus, 0));
            UpdateApplyState();

            _host.Thumbnails.RefreshIfStale(_drafts.Values.Where(c => c.Enabled).Select(c => c.SourceKey));
            return col;
        }

        private static string SourceText(string source)
        {
            switch (source)
            {
                case SourceIds.Himawari:
                    return "The real-time full disk from Himawari-9 (Himawari-8's successor, at 140.7°E), in true colour " +
                           "and without drawn-in shorelines. From NICT; a new image every 10 minutes.";
                case SourceIds.Sun:
                    return "The Sun in visible light, with its sunspots, from NASA's Solar Dynamics Observatory. " +
                           "Published every 15 minutes; SolScape refreshes it hourly, as it changes slowly.";
                case SourceIds.Moon:
                    return "A render, not a photograph: NASA's Scientific Visualization Studio shows the Moon as it looks " +
                           "at this hour (phase, tilt and size), made from Lunar Reconnaissance Orbiter maps. Refreshed every 2 hours.";
                case SourceIds.Eumetsat:
                    return "The imagery behind EUMETSAT's Earth View: Meteosat-12 at 0°, from EUMETView. " +
                           "A new image every 10 minutes.";
                default:
                    return "SolScape leaves this screen alone. If it had set a wallpaper here, the one from before comes back.";
            }
        }

        private string ScreenStatus(MonitorInfo mon)
        {
            if (mon == null) return "";
            var d = Draft(mon.Id);
            var saved = _host.Settings.FindScreen(mon.Id);
            if (saved == null || saved.Signature != d.Signature) return "Not applied yet.";
            if (!d.Enabled) return "Off.";
            var rec = _host.AppliedFor(mon.Id);
            var src = ImageSource.ForKey(d.SourceKey);
            if (_host.Busy) return "Updating…";
            if (rec?.ImageTimeUtc is DateTime t && rec.SourceKey == d.SourceKey)
                return $"Showing {src?.Satellite}'s image of {t.ToLocalTime():HH:mm} ({t:HH:mm} UTC), rendered at {mon.Width} × {mon.Height}.";
            return "Waiting for the next update.";
        }

        private void SetPreset(string preset)
        {
            var mon = Selected;
            if (mon == null) return;
            var d = Draft(mon.Id);
            if (preset == PresetIds.Custom && d.Preset != PresetIds.Custom)
            {
                // Custom starts from what's on screen now.
                Framing.Values(d, mon.Width, mon.Height, out d.Size, out d.OffsetX, out d.OffsetY);
            }
            d.Preset = preset;
            d.Normalize();
            ShowFramingValues();
            DraftChanged();
        }

        private void EditFraming(int? size, int? ox, int? oy)
        {
            var mon = Selected;
            if (mon == null) return;
            var d = Draft(mon.Id);
            if (d.Preset != PresetIds.Custom)
            {
                Framing.Values(d, mon.Width, mon.Height, out d.Size, out d.OffsetX, out d.OffsetY);
                d.Preset = PresetIds.Custom;
            }
            if (size != null) d.Size = size.Value;
            if (ox != null) d.OffsetX = ox.Value;
            if (oy != null) d.OffsetY = oy.Value;
            d.Normalize();
            DraftChanged();
        }

        private void ShowFramingValues()
        {
            var mon = Selected;
            if (mon == null || _sizeBox == null) return;
            Framing.Values(Draft(mon.Id), mon.Width, mon.Height, out double size, out double ox, out double oy);
            _sizeBox.SetSilently((int)Math.Round(size));
            _xBox.SetSilently((int)Math.Round(ox));
            _yBox.SetSilently((int)Math.Round(oy));
        }

        private void StylePresetButtons()
        {
            var mon = Selected;
            if (mon == null) return;
            string current = Draft(mon.Id).Preset;
            foreach (var b in _presetButtons) Ui.StyleButton(b, (string)b.Tag == current);
        }

        private void DraftChanged()
        {
            StylePresetButtons();
            _map?.Invalidate();
            UpdateApplyState();
            if (_screenStatus != null) _screenStatus.Text = ScreenStatus(Selected);
            _host.Thumbnails.RefreshIfStale(_drafts.Values.Where(c => c.Enabled).Select(c => c.SourceKey));
        }

        private bool Dirty => _drafts.Values.Any(d => _host.Settings.FindScreen(d.Id)?.Signature != d.Signature);

        private void UpdateApplyState()
        {
            if (_applyButton == null || _applyButton.IsDisposed) return;
            bool dirty = Dirty;
            _applyButton.Enabled = dirty;
            Ui.StyleButton(_applyButton, dirty);
            _undoButton.Enabled = dirty;
        }

        private void Apply()
        {
            foreach (var d in _drafts.Values) _host.Settings.PutScreen(d);
            _host.ApplyScreens();
            UpdateApplyState();
            if (_screenStatus != null) _screenStatus.Text = ScreenStatus(Selected);
        }

        private void UndoDrafts()
        {
            _drafts.Clear();
            BeginInvoke(new Action(() => ShowPage("Screens"))); // not from inside the button's own click
        }

        // ---------------- Updates ----------------

        private Control BuildUpdates()
        {
            var s = _host.Settings;
            var col = Page(UpdatesPage,
                "SolScape downloads only what your screens show, at their size, then disconnects until the next check.");

            // Reads as one phrase: "Check every [10 minutes]", "Check every [hour]".
            var interval = _ui.Combo(140);
            foreach (int m in Settings.Intervals)
                interval.Items.Add(m < 60 ? $"{m} minutes" : m == 60 ? "hour" : $"{m / 60} hours");
            interval.SelectedIndex = Math.Max(0, Array.IndexOf(Settings.Intervals, s.IntervalMinutes));
            interval.SelectedIndexChanged += (o, e) =>
            {
                s.IntervalMinutes = Settings.Intervals[interval.SelectedIndex];
                _host.SaveSettings();
                _host.IntervalChanged();
            };
            var every = _ui.Label("Check every", muted: true);
            every.Margin = _ui.P(0, 0, 10, 0);
            var check = _ui.Row(every, interval, _ui.Info(
                "Himawari and EUMETSAT take a new image every 10 minutes; it reaches their servers about 15 to 30 minutes " +
                "later. The Sun is refreshed at most hourly and the Moon every 2 hours, since they change slowly.", interval.Height));
            check.Margin = _ui.P(0, 0, 0, 18);
            col.Controls.Add(check);

            col.Controls.Add(_ui.Check("Also update while a game or another fullscreen app is running", s.UpdateInFullscreen,
                v => { s.UpdateInFullscreen = v; _host.SaveSettings(); }));
            col.Controls.Add(_ui.Check("Also update while battery saver is on", s.UpdateOnBatterySaver,
                v => { s.UpdateOnBatterySaver = v; _host.SaveSettings(); }));
            // Measured from view.eumetsat.int for a 3840 × 2160 screen (GeoColour, Nov 2026).
            col.Controls.Add(WithInfo(_ui.Check("Lossless downloads from EUMETSAT", s.LosslessDownloads,
                v => { s.LosslessDownloads = v; _host.SaveSettings(); }),
                "PNG instead of JPEG. On a 4K screen each new image is about 7 MB (Whole Earth) to 18 MB (Fill) " +
                "instead of 0.6 to 1.3 MB. With a new image every 10 minutes, that's roughly 1 to 2.6 GB a day " +
                "per screen instead of 80 to 190 MB. Smaller screens use proportionally less."));
            col.Controls.Add(WithInfo(_ui.Check("Keep wallpapers at full quality", !s.LetWindowsCompress,
                v => { s.LetWindowsCompress = !v; _host.SaveSettings(); _host.QualityChanged(); }),
                "Windows recompresses every wallpaper as a JPEG at quality 85, which shows as banding in the dark of space. " +
                "This raises it to 100 for your account."));

            col.Controls.Add(SectionWithInfo("Now", StatusHelp));
            _updatesStatus = _ui.Paragraph(_host.StatusText(), ContentWidth, 12);
            col.Controls.Add(_updatesStatus);
            _nowButton = _ui.Button("Update now", (o, e) => _host.UpdateNow(), accent: true);
            _pauseButton = _ui.Button("Pause for an hour", (o, e) =>
            {
                if (_host.Settings.IsPaused(DateTime.UtcNow)) _host.Resume();
                else _host.Pause(TimeSpan.FromHours(1));
            });
            col.Controls.Add(_ui.Row(_nowButton, _pauseButton));
            UpdateUpdatesControls();
            return col;
        }

        private const string StatusHelp =
            "What the status line means:\n" +
            "• \"Earth as of 13:50\" (or Sun, Moon, Images): when the picture now on your screens was taken, in your time.\n" +
            "• \"Next check 14:00\": when SolScape next asks for a newer picture.\n" +
            "• \"Paused\" or \"Waiting: …\": it isn't checking right now (paused by you, PC locked, displays off, a " +
            "fullscreen app, battery saver, or no network). It carries on by itself.\n" +
            "• \"… answered 503\" or another number: the image server replied with an error code. 404: the picture isn't " +
            "published yet. 500 to 504: the server is having trouble. 403 or 429: it refused, or asked to be asked less often. " +
            "These usually pass on their own; SolScape tries again within 2 to 10 minutes.\n" +
            "• \"Couldn't reach …\": no connection to that server (offline, a firewall, or the server is down).\n" +
            "Details of anything unexpected go to error.log in the settings folder.";

        /// <summary>Follows the status in place (rebuilding the page could dispose a control mid-event).</summary>
        private void UpdateUpdatesControls()
        {
            if (_updatesStatus != null && !_updatesStatus.IsDisposed) _updatesStatus.Text = _host.StatusText();
            if (_nowButton != null && !_nowButton.IsDisposed) _nowButton.Enabled = !_host.Busy;
            if (_pauseButton != null && !_pauseButton.IsDisposed)
                _pauseButton.Text = _host.Settings.IsPaused(DateTime.UtcNow) ? "Resume" : "Pause for an hour";
        }

        // ---------------- Theme ----------------

        private Control BuildTheme()
        {
            var s = _host.Settings;
            var col = Page("Theme", null);
            foreach (var p in Palette.All)
            {
                var palette = p;
                var card = new ThemeCard(_ui, palette, palette.Id == s.ThemeId)
                {
                    Size = _ui.S(280, 64),
                    Margin = _ui.P(0, 0, 0, 10),
                };
                card.Click += (o, e) =>
                {
                    if (s.ThemeId == palette.Id) return;
                    s.ThemeId = palette.Id;
                    _host.SaveSettings();
                    _host.ThemeChanged();
                };
                col.Controls.Add(card);
            }
            return col;
        }

        // ---------------- General ----------------

        private Control BuildGeneral()
        {
            var col = Page("General", null);
            var start = WithInfo(_ui.Check("Start SolScape when I sign in to Windows", Autostart.IsEnabled, Autostart.Set),
                "Closing this window keeps SolScape running in the tray: click the ^ arrow next to the clock to find it. " +
                "Use Quit in its menu to exit completely.");
            start.Margin = _ui.P(0, 0, 0, 16);
            col.Controls.Add(start);
            col.Controls.Add(_ui.Row(
                _ui.Button("Open wallpaper folder", (o, e) => OpenFolder(Paths.WallpaperDir)),
                _ui.Button("Open settings folder", (o, e) => OpenFolder(Paths.DataDir))));

            col.Controls.Add(SectionWithInfo("Version", VersionHelp));
            _appUpdateBox = _ui.Column();
            col.Controls.Add(_appUpdateBox);
            FillAppUpdateBox();

            col.Controls.Add(_ui.SectionTitle("Imagery"));
            col.Controls.Add(_ui.Bullet(
                "Himawari-9: Japan Meteorological Agency, distributed by NICT (himawari8.nict.go.jp).", ContentWidth));
            col.Controls.Add(_ui.Bullet(
                "Meteosat-12: © EUMETSAT, from EUMETView (view.eumetsat.int).", ContentWidth));
            col.Controls.Add(_ui.Bullet(
                "The Sun: NASA/SDO and the HMI science team (sdo.gsfc.nasa.gov).", ContentWidth));
            col.Controls.Add(_ui.Bullet(
                "The Moon: a render by NASA's Scientific Visualization Studio from Lunar Reconnaissance Orbiter data " +
                "(svs.gsfc.nasa.gov), not a live photograph.", ContentWidth));

            col.Controls.Add(_ui.SectionTitle("Privacy"));
            col.Controls.Add(_ui.Paragraph(
                "No telemetry, no accounts. SolScape only connects to the four servers above, over HTTPS with TLS 1.2 or " +
                "newer, and only while it fetches an image. Then it closes the connection. It goes to GitHub only when you " +
                "check for a new version or open the version list. It sends nothing about you or your PC. Errors, if any, " +
                "go to a local error.log.", ContentWidth, 0));
            return col;
        }

        private const string VersionHelp =
            "SolScape never looks for new versions by itself. \"Check for a new version\" asks its GitHub releases " +
            "(github.com/VictorGordan/sol-scape), and opening the version list fetches the list of published versions.\n" +
            "An update is installed only if it's signed with SolScape's release key and the download matches its " +
            "published checksum. Your settings and screens are kept.\n" +
            "Going back to an older version can back up your settings first, so that settings the older version doesn't " +
            "know come back when you update again.";

        /// <summary>The "Version" section: the check / install button, the version list and what's going on.</summary>
        private void FillAppUpdateBox()
        {
            var box = _appUpdateBox;
            if (box == null || box.IsDisposed) return;
            var u = _host.AppUpdates;
            box.SuspendLayout();
            foreach (Control c in box.Controls.Cast<Control>().ToList()) c.Dispose();

            Button action = u.Stage == AppUpdateStage.Available
                ? _ui.Button($"Install {u.OfferVersion}", (o, e) => u.Install(), accent: true)
                : _ui.Button("Check for a new version", (o, e) => u.Check());
            action.Enabled = !u.Busy;

            // The version in use; opening it lists older releases to go back to (fetched only then).
            _versionList = _ui.Combo(230);
            _versionList.Enabled = !u.Busy || u.Listing;
            _versionList.Opening += (o, e) =>
            {
                if (u.OlderVersions == null && !u.Busy && u.CanGoBack) u.ListOlderVersions();
            };
            _versionList.SelectedIndexChanged += (o, e) =>
            {
                if (_fillingVersions || _versionList.SelectedIndex <= 0) return;
                int i = _versionList.SelectedIndex - 1;
                var versions = u.OlderVersions;
                var list = _versionList;
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed || list.IsDisposed) return;
                    FillVersionList(); // the box always shows the version in use
                    if (versions != null && i < versions.Count) ConfirmRevert(versions[i]);
                }));
            };
            FillVersionList();

            var row = _ui.Row(action, _versionList);
            if (u.Stage == AppUpdateStage.Downloading)
                row.Controls.Add(_ui.Button("Cancel", (o, e) => u.Cancel()));
            box.Controls.Add(row);

            _appUpdateLabel = _ui.Paragraph(u.Stage == AppUpdateStage.Idle ? "" : u.Message, ContentWidth, 6);
            _appUpdateLabel.Visible = u.Stage != AppUpdateStage.Idle;
            box.Controls.Add(_appUpdateLabel);

            if (u.Stage == AppUpdateStage.Available && !string.IsNullOrWhiteSpace(u.Offer?.Notes))
                box.Controls.Add(_ui.Paragraph(u.Offer.Notes.Trim(), ContentWidth, 6));
            box.ResumeLayout(true);
        }

        /// <summary>"Version x.y.z" first, then the older versions (or what's going on with fetching them).</summary>
        private void FillVersionList()
        {
            var u = _host.AppUpdates;
            _fillingVersions = true;
            try
            {
                _versionList.Items.Clear();
                _versionList.Items.Add($"Version {u.Current}");
                if (!u.CanGoBack) _versionList.Items.Add("Can't go back in this build");
                else if (u.Listing) _versionList.Items.Add("Looking for older versions…");
                else if (u.ListFailed && u.OlderVersions == null) _versionList.Items.Add("Couldn't get the list of versions");
                else if (u.OlderVersions?.Count == 0) _versionList.Items.Add("No older versions");
                else if (u.OlderVersions != null)
                    foreach (var v in u.OlderVersions) _versionList.Items.Add($"Go back to {v}");
                _versionList.SelectedIndex = 0;
                _versionList.Invalidate();
            }
            finally { _fillingVersions = false; }
            _shownListing = u.Listing;
            _shownVersions = u.OlderVersions;
            _shownStage = u.Stage;
        }

        private void ConfirmRevert(Version version)
        {
            var u = _host.AppUpdates;
            if (IsDisposed || u.Busy) return;
            var answer = MessageBox.Show(this,
                $"Install SolScape {version} in place of {u.Current}? Your settings are kept.\r\n\r\n" +
                "Back up your current settings first? Then, when you update to " +
                $"{u.Current} or newer again, settings {version} doesn't know about come back. " +
                $"Changes you make in {version} carry over either way.\r\n\r\n" +
                "Yes: back up, then install\r\nNo: install without a backup",
                "Go back to an older version", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button1);
            if (answer == DialogResult.Cancel) return;
            u.Revert(version, backup: answer == DialogResult.Yes);
        }

        private void OnAppUpdateChanged()
        {
            if (IsDisposed || _appUpdateBox == null || _appUpdateBox.IsDisposed) return;
            var u = _host.AppUpdates;
            // Progress ticks only change the text; the version list fills in place (it may be open); anything else
            // rebuilds the section (its buttons change), after the click that may have caused it has finished.
            if (u.Stage == AppUpdateStage.Downloading && _appUpdateLabel != null && !_appUpdateLabel.IsDisposed &&
                _appUpdateLabel.Text.StartsWith("Downloading", StringComparison.Ordinal))
                _appUpdateLabel.Text = u.Message;
            else if (u.Stage == _shownStage && _versionList != null && !_versionList.IsDisposed &&
                     (u.Listing != _shownListing || !ReferenceEquals(u.OlderVersions, _shownVersions)))
            {
                FillVersionList();
                _versionList.Enabled = !u.Busy || u.Listing;
                _versionList.Reopen(); // so the open list fits its new items
            }
            else if (!_appUpdateRefreshQueued)
            {
                _appUpdateRefreshQueued = true;
                BeginInvoke(new Action(() =>
                {
                    _appUpdateRefreshQueued = false;
                    if (!IsDisposed) FillAppUpdateBox();
                }));
            }
        }

        /// <summary>A theme to pick: its tray icon, name and description. The one in use has an accent outline.</summary>
        private sealed class ThemeCard : Control
        {
            private const TextFormatFlags Flags = TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
                                                  TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            private readonly Ui _ui;
            private readonly Palette _p;
            private readonly bool _selected;
            private readonly Bitmap _icon;
            private bool _hover;

            public ThemeCard(Ui ui, Palette p, bool selected)
            {
                _ui = ui; _p = p; _selected = selected;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                Cursor = selected ? Cursors.Default : Cursors.Hand;
                _icon = TrayIcons.Render(p.Accent, p.Bg, ui.S(30));
                AccessibleName = p.Name + (selected ? " (in use)" : "");
                AccessibleRole = AccessibleRole.RadioButton;
            }

            private static int TextLeft(Ui ui) => ui.S(16) + ui.S(30) + ui.S(16);

            /// <summary>Pixels from the top of a line of text to its baseline (the app's fonts are pixel-sized).</summary>
            private static int Ascent(Font f) =>
                (int)Math.Round(f.Size * f.FontFamily.GetCellAscent(f.Style) / f.FontFamily.GetEmHeight(f.Style));

            protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(Theme.Bg);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                float bw = _selected ? Math.Max(2f, _ui.Scale * 2f) : 1f;
                var r = new RectangleF(bw / 2, bw / 2, Width - bw - 0.5f, Height - bw - 0.5f);
                using (var path = Theme.RoundedRect(r, _ui.S(Ui.Radius + 2)))
                {
                    using (var b = new SolidBrush(_hover && !_selected ? _p.Control : _p.Surface)) g.FillPath(b, path);
                    using (var pen = new Pen(_selected ? _p.Accent : _hover ? _p.ControlHover : _p.Border, bw)) g.DrawPath(pen, path);
                }
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;

                g.DrawImage(_icon, _ui.S(16), (Height - _icon.Height) / 2, _icon.Width, _icon.Height);

                int tx = TextLeft(_ui), right = Width - _ui.S(16);
                int nameH = _ui.Semibold.Height, subH = _ui.Small.Height, gap = _ui.S(3);
                int ty = (Height - nameH - gap - subH) / 2 + TextMetrics.CenterOffset(_ui.Semibold);
                TextRenderer.DrawText(g, _p.Name, _ui.Semibold, new Rectangle(tx, ty, Math.Max(0, right - tx), nameH), Theme.Text, Flags);
                // The Greek name right after it, on the same baseline, in the theme's colour.
                int gx = tx + TextRenderer.MeasureText(g, _p.Name, _ui.Semibold, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width + _ui.S(8);
                int gy = ty + Ascent(_ui.Semibold) - Ascent(_ui.Greek);
                TextRenderer.DrawText(g, _p.Greek, _ui.Greek, new Rectangle(gx, gy, Math.Max(0, right - gx), _ui.Greek.Height), _p.Accent, Flags);
                TextRenderer.DrawText(g, _p.Description, _ui.Small,
                    new Rectangle(tx, ty + nameH + gap, Math.Max(0, right - tx), subH), Theme.Muted, Flags);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) _icon.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
