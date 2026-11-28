using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using System.Windows.Forms;
using SolScape.Core;
using SolScape.Engine;
using SolScape.Platform;
using SolScape.UI;
using Timer = System.Windows.Forms.Timer;

namespace SolScape
{
    /// <summary>
    /// The tray app. Idle almost all the time: one timer is set for the next check, and nothing runs in between.
    /// Checks are skipped while nobody could see the wallpaper (session locked, displays off), while paused, and
    /// (unless allowed) during fullscreen games and battery saver. Each check runs as a short session on a
    /// low-priority background thread (see <see cref="WallpaperEngine"/>).
    /// </summary>
    internal sealed class TrayApp : ApplicationContext, IAppHost
    {
        private static readonly TimeSpan[] Backoff = { TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10) };
        private static readonly TimeSpan RecheckBlocked = TimeSpan.FromMinutes(2);

        private readonly Settings _settings;
        private readonly WallpaperEngine _engine = new WallpaperEngine();
        private readonly Control _invoker;
        private readonly ThumbnailStore _thumbs;
        private readonly SystemWatcher _watcher;
        private readonly NotifyIcon _tray;
        private readonly ContextMenuStrip _menu;
        private readonly Timer _timer = new Timer();
        private readonly Timer _displayDebounce = new Timer { Interval = 3000 };
        private readonly Timer _trimTimer = new Timer { Interval = 4000 };
        private readonly RegisteredWaitHandle _showWait;
        private readonly AppUpdateController _appUpdates;
        private TrayIcons _icons;
        private SettingsForm _form;

        private bool _busy, _pending, _pendingForce;
        private DateTime _nextCheckUtc;
        private DateTime? _lastCheckUtc;
        private string _waitReason;   // why the last scheduled check didn't run
        private string _lastError;
        private int _failures;

        public event Action StatusChanged;

        public TrayApp(bool background, EventWaitHandle showSignal)
        {
            // Back from an older version: put back the settings it didn't keep (from the backup made when going back).
            bool restoredBackup = false;
            try { restoredBackup = SettingsBackup.RestoreDue(Paths.DataDir, AppUpdateClient.CurrentVersion).Count > 0; }
            catch (Exception ex) { Program.LogError(ex); }

            _settings = Settings.Load();
            Theme.Apply(_settings.ThemeId);
            WallpaperQuality.Apply(!_settings.LetWindowsCompress);

            _invoker = new Control();
            _invoker.CreateControl();
            var _ = _invoker.Handle; // marshalling target for background threads
            _thumbs = new ThumbnailStore(_invoker);

            _icons = new TrayIcons();
            _menu = new ContextMenuStrip { Renderer = new DarkMenuRenderer(), Font = Theme.MenuFont };
            _menu.Opening += (s, e) => BuildMenu();
            _tray = new NotifyIcon { ContextMenuStrip = _menu, Icon = _icons.Normal, Text = "SolScape", Visible = true };
            _tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowSettings(); };

            _watcher = new SystemWatcher();
            _watcher.Unlocked += () => WakeUp(TimeSpan.FromSeconds(3));
            _watcher.DisplayOn += () => WakeUp(TimeSpan.FromSeconds(3));
            _watcher.Resumed += () => WakeUp(TimeSpan.FromSeconds(20)); // give the network a moment
            _watcher.DisplaysChanged += () => { _displayDebounce.Stop(); _displayDebounce.Start(); };
            _displayDebounce.Tick += (s, e) => { _displayDebounce.Stop(); DisplaysChanged(); };
            NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;

            _timer.Tick += (s, e) => { _timer.Stop(); RunScheduled(); };
            _trimTimer.Tick += (s, e) => { _trimTimer.Stop(); TrimMemory(); };
            _showWait = ThreadPool.RegisterWaitForSingleObject(showSignal,
                (state, timedOut) => Post(() => ShowSettings()), null, Timeout.Infinite, false);

            RememberMonitors(SafeMonitors());
            if (_settings.IsNew) SaveSettings();

            // Right after an in-app update: say so, and reopen the settings window if it was open.
            _appUpdates = new AppUpdateController(Post, InstallUpdate);
            var handover = UpdateHandover.Take(DateTime.UtcNow);
            if (Core.AppUpdates.ParseVersion(handover?.FromVersion) is Version from && from != AppUpdateClient.CurrentVersion)
                _appUpdates.ShowJustUpdated(from.ToString());
            if (restoredBackup) _appUpdates.ShowBackupRestored();
            string reopenPage = handover?.SettingsPage;

            // At sign-in the network may still be coming up: wait a little before the first check.
            ScheduleIn(background ? TimeSpan.FromSeconds(15) : TimeSpan.FromSeconds(1));
            if (!background || _settings.IsNew || reopenPage != null) ShowSettings(reopenPage);
            else TrimSoon();
        }

        /// <summary>
        /// The verified installer is ready: save the settings (and back them up first if going back to an older version
        /// and the user asked for it), note what to show afterwards, run setup and exit.
        /// </summary>
        private void InstallUpdate(string installerPath, bool backupFirst)
        {
            SaveSettings();
            if (backupFirst)
            {
                try { SettingsBackup.Create(Paths.DataDir, AppUpdateClient.CurrentVersion); }
                catch (Exception ex)
                {
                    Program.LogError(ex);
                    try { System.IO.Directory.Delete(System.IO.Path.Combine(SettingsBackup.Root(Paths.DataDir), AppUpdateClient.CurrentVersion.ToString()), true); }
                    catch (Exception) { }
                    _appUpdates.InstallAborted("Your settings couldn't be backed up, so the older version wasn't installed.");
                    return;
                }
            }
            try
            {
                new UpdateHandover
                {
                    FromVersion = AppUpdateClient.CurrentVersion.ToString(),
                    SettingsPage = _form != null && !_form.IsDisposed ? _form.CurrentPage : null,
                    WrittenUtc = DateTime.UtcNow,
                }.Write();

                // Setup closes and relaunches SolScape itself; the trailing start brings it back even if setup
                // fails (a second --background launch just exits when setup already started it).
                string exe = Application.ExecutablePath;
                var psi = new ProcessStartInfo("cmd.exe",
                    $"/d /c \"\"{installerPath}\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOCANCEL & start \"\" \"{exe}\" --background\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                };
                Process.Start(psi)?.Dispose();
            }
            catch (Exception ex)
            {
                Program.LogError(ex);
                UpdateHandover.Discard();
                MessageBox.Show("The update couldn't be started. Try again, or install it manually from the download page.",
                    "SolScape", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _appUpdates.InstallAborted("The update couldn't be started.");
                return;
            }
            Quit();
        }

        // ---------------- scheduling ----------------

        private void ScheduleIn(TimeSpan delay)
        {
            if (delay < TimeSpan.FromSeconds(1)) delay = TimeSpan.FromSeconds(1);
            _nextCheckUtc = DateTime.UtcNow + delay;
            _timer.Stop();
            _timer.Interval = (int)Math.Min(delay.TotalMilliseconds, int.MaxValue);
            _timer.Start();
            RaiseStatus();
        }

        /// <summary>Something that may have kept a check from running is over: run it if one is due.</summary>
        private void WakeUp(TimeSpan delay)
        {
            if (_busy) return;
            if (_waitReason != null || DateTime.UtcNow >= _nextCheckUtc - TimeSpan.FromSeconds(1)) ScheduleIn(delay);
        }

        private void OnNetworkAvailabilityChanged(object sender, NetworkAvailabilityEventArgs e)
        {
            if (e.IsAvailable) Post(() => { if (_failures > 0 || _waitReason != null) WakeUp(TimeSpan.FromSeconds(5)); });
        }

        private void RunScheduled()
        {
            var now = DateTime.UtcNow;
            string reason = null;
            TimeSpan? retry = RecheckBlocked;
            if (_settings.IsPaused(now))
            {
                reason = _settings.PausedForever ? "Paused" : $"Paused until {_settings.PauseEndsUtc.Value.ToLocalTime():HH:mm}";
                retry = _settings.PauseEndsUtc - now;   // null: until resumed
            }
            else if (_watcher.Locked) { reason = "Waiting: PC locked"; retry = null; }
            else if (_watcher.DisplayOff) { reason = "Waiting: displays off"; retry = null; }
            else if (!_settings.UpdateInFullscreen && Fullscreen.IsActive()) reason = "Waiting for the fullscreen app";
            else if (!_settings.UpdateOnBatterySaver && SystemState.BatterySaverOn()) reason = "Waiting: battery saver is on";
            else if (!NetworkInterface.GetIsNetworkAvailable()) { reason = "Waiting for a network"; retry = TimeSpan.FromMinutes(10); }

            if (reason != null)
            {
                _waitReason = reason;
                if (retry != null) ScheduleIn(retry.Value);
                else { _timer.Stop(); RaiseStatus(); }
                return;
            }
            StartSession(force: false);
        }

        private void StartSession(bool force)
        {
            if (_busy)
            {
                _pending = true;
                _pendingForce |= force;
                return;
            }
            _busy = true;
            _waitReason = null;
            _timer.Stop();
            var snapshot = _settings.Clone();
            RaiseStatus();

            var thread = new Thread(() =>
            {
                SessionResult result;
                try { result = _engine.Run(snapshot, force); }
                catch (Exception ex)
                {
                    Program.LogError(ex);
                    result = SessionResult.FromException(ex);
                }
                Post(() => SessionDone(result));
            })
            {
                IsBackground = true,
                Name = "SolScape update",
                Priority = ThreadPriority.BelowNormal,
            };
            thread.SetApartmentState(ApartmentState.STA); // the wallpaper API is COM
            thread.Start();
        }

        private void SessionDone(SessionResult r)
        {
            _busy = false;
            _lastCheckUtc = DateTime.UtcNow;
            if (r.Monitors.Count > 0) _lastMonitors = r.Monitors;
            RememberMonitors(r.Monitors);

            if (r.Failed)
            {
                _failures++;
                _lastError = r.Errors.FirstOrDefault();
                var wait = Backoff[Math.Min(_failures, Backoff.Length) - 1];
                var interval = TimeSpan.FromMinutes(_settings.IntervalMinutes);
                ScheduleIn(wait < interval ? wait : interval);
            }
            else
            {
                _failures = 0;
                _lastError = r.Errors.FirstOrDefault(); // a partial problem (e.g. one source down) is still shown
                ScheduleIn(TimeSpan.FromMinutes(_settings.IntervalMinutes));
            }

            if (_pending)
            {
                bool force = _pendingForce;
                _pending = _pendingForce = false;
                StartSession(force);
            }
            RaiseStatus();
            TrimSoon();
        }

        private void DisplaysChanged()
        {
            RememberMonitors(SafeMonitors());
            // New sizes change the screens' signatures, so only the affected screens are rendered again.
            if (!_settings.IsPaused(DateTime.UtcNow)) StartSession(force: false);
            _form?.MonitorsChanged();
        }

        // ---------------- monitors ----------------

        private List<MonitorInfo> _lastMonitors = new List<MonitorInfo>();

        /// <summary>The connected screens; if Windows can't be asked right now, the last known ones.</summary>
        private List<MonitorInfo> SafeMonitors()
        {
            try { return _lastMonitors = Monitors.Enumerate(); }
            catch (Exception ex)
            {
                Program.LogError(ex);
                return new List<MonitorInfo>(_lastMonitors);
            }
        }

        /// <summary>New screens get default settings (shown in Settings and used from the next update).</summary>
        private void RememberMonitors(IEnumerable<MonitorInfo> monitors)
        {
            bool added = false;
            foreach (var m in monitors)
            {
                if (_settings.FindScreen(m.Id) == null) added = true;
                _settings.ScreenFor(m.Id, m.FriendlyName);
            }
            if (added) SaveSettings();
        }

        // ---------------- tray ----------------

        private void BuildMenu()
        {
            foreach (ToolStripItem item in _menu.Items.Cast<ToolStripItem>().ToList()) item.Dispose();
            _menu.Items.Clear();
            _menu.Items.Add(new ToolStripMenuItem(StatusText()) { Enabled = false });
            _menu.Items.Add(new ToolStripSeparator());
            var now = new ToolStripMenuItem("Update now", null, (s, e) => UpdateNow()) { Enabled = !_busy };
            _menu.Items.Add(now);
            if (_settings.IsPaused(DateTime.UtcNow))
            {
                _menu.Items.Add(new ToolStripMenuItem("Resume", null, (s, e) => Resume()));
            }
            else
            {
                var pause = new ToolStripMenuItem("Pause");
                pause.DropDown.Renderer = _menu.Renderer;
                pause.DropDownItems.Add(new ToolStripMenuItem("For an hour", null, (s, e) => Pause(TimeSpan.FromHours(1))));
                pause.DropDownItems.Add(new ToolStripMenuItem("For four hours", null, (s, e) => Pause(TimeSpan.FromHours(4))));
                pause.DropDownItems.Add(new ToolStripMenuItem("Until I resume", null, (s, e) => Pause(null)));
                _menu.Items.Add(pause);
            }
            _menu.Items.Add(new ToolStripSeparator());
            _menu.Items.Add(new ToolStripMenuItem("Settings…", null, (s, e) => ShowSettings()));
            _menu.Items.Add(new ToolStripMenuItem("Quit", null, (s, e) => Quit()));
        }

        private void RaiseStatus()
        {
            var icon = _settings.IsPaused(DateTime.UtcNow) ? _icons.Paused : _icons.Normal;
            if (_tray.Icon != icon) _tray.Icon = icon;
            string text = "SolScape  ·  " + StatusText();
            _tray.Text = text.Length > 63 ? text.Substring(0, 63) : text; // NotifyIcon limit
            StatusChanged?.Invoke();
        }

        public string StatusText()
        {
            if (_busy) return "Updating…";
            string image = NewestImageText();
            if (_waitReason != null) return _waitReason + (image != null ? "  ·  " + image : "");
            if (_failures > 0 && _lastError != null)
                return $"{_lastError}. Trying again at {_nextCheckUtc.ToLocalTime():HH:mm}.";
            string next = $"next check {_nextCheckUtc.ToLocalTime():HH:mm}";
            if (_lastError != null) return $"{_lastError}  ·  {next}";
            return image != null ? $"{image}  ·  {next}" : char.ToUpper(next[0]) + next.Substring(1);
        }

        /// <summary>
        /// "Earth as of 18:20" ("Sun", "Moon"; "Images" when screens show different bodies), from the newest image
        /// any screen shows.
        /// </summary>
        private string NewestImageText()
        {
            DateTime? newest = null;
            var bodies = new HashSet<string>();
            foreach (var c in _settings.Screens.Where(c => c.Enabled))
            {
                var rec = _engine.AppliedFor(c.Id);
                if (rec?.ImageTimeUtc is DateTime t)
                {
                    if (newest == null || t > newest) newest = t;
                    bodies.Add(Sources.ImageSource.ForKey(rec.SourceKey)?.Body ?? "Earth");
                }
            }
            if (newest == null) return null;
            string what = bodies.Count == 1 ? bodies.First() : "Images";
            return $"{what} as of {newest.Value.ToLocalTime():HH:mm}";
        }

        private void ShowSettings(string page = null)
        {
            if (_form != null && !_form.IsDisposed)
            {
                if (page != null) _form.ShowPage(page);
                if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
                _form.Activate();
                return;
            }
            _form = new SettingsForm(this, page);
            _form.FormClosed += (s, e) =>
            {
                _form = null;
                _thumbs.Release();
                TrimSoon();
            };
            _form.Show();
            _form.Activate();
        }

        private void Quit()
        {
            _form?.Close();
            _tray.Visible = false;
            ExitThread();
        }

        private void Post(Action a)
        {
            try { if (!_invoker.IsDisposed) _invoker.BeginInvoke(a); }
            catch (InvalidOperationException) { /* shutting down */ }
        }

        private void TrimSoon()
        {
            _trimTimer.Stop();
            _trimTimer.Start();
        }

        /// <summary>Hands memory used by the last session or the settings window back to Windows.</summary>
        private static void TrimMemory()
        {
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            try { Native.SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, (IntPtr)(-1), (IntPtr)(-1)); }
            catch (Exception) { }
        }

        // ---------------- IAppHost ----------------

        public Settings Settings => _settings;
        public ThumbnailStore Thumbnails => _thumbs;
        public bool Busy => _busy;
        public AppUpdateController AppUpdates => _appUpdates;
        public AppliedRecord AppliedFor(string monitorId) => _engine.AppliedFor(monitorId);
        /// <summary>
        /// The screens as last seen (at startup, after each update and on every display change), so the settings
        /// window never has to call into COM itself, which Windows refuses during input-synchronous messages.
        /// </summary>
        public List<MonitorInfo> CurrentMonitors() =>
            _lastMonitors.Count > 0 ? new List<MonitorInfo>(_lastMonitors) : SafeMonitors();

        public void SaveSettings()
        {
            try { _settings.Save(); }
            catch (Exception ex) { Program.LogError(ex); }
        }

        public void ApplyScreens()
        {
            SaveSettings();
            StartSession(force: false); // changed screens have new signatures; the others are left alone
        }

        public void IntervalChanged()
        {
            if (_busy) return;
            var next = (_lastCheckUtc ?? DateTime.UtcNow) + TimeSpan.FromMinutes(_settings.IntervalMinutes);
            ScheduleIn(next - DateTime.UtcNow);
        }

        public void ThemeChanged()
        {
            Theme.Apply(_settings.ThemeId);
            var old = _icons;
            _icons = new TrayIcons();
            _menu.Renderer = new DarkMenuRenderer();
            RaiseStatus();
            old.Dispose();
            _form?.ThemeChanged();
        }

        public void QualityChanged() => WallpaperQuality.Apply(!_settings.LetWindowsCompress);

        public void UpdateNow()
        {
            _failures = 0;
            _lastError = null;
            StartSession(force: true);
        }

        public void Pause(TimeSpan? duration)
        {
            _settings.Pause(duration, DateTime.UtcNow);
            SaveSettings();
            if (!_busy)
            {
                _waitReason = _settings.PausedForever ? "Paused" : $"Paused until {_settings.PauseEndsUtc.Value.ToLocalTime():HH:mm}";
                if (duration != null) ScheduleIn(duration.Value);
                else _timer.Stop();
            }
            RaiseStatus();
        }

        public void Resume()
        {
            _settings.Resume();
            SaveSettings();
            _waitReason = null;
            if (!_busy) ScheduleIn(TimeSpan.FromSeconds(1));
            RaiseStatus();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
                _showWait?.Unregister(null);
                _timer.Dispose();
                _displayDebounce.Dispose();
                _trimTimer.Dispose();
                _watcher.Dispose();
                _tray.Visible = false;
                _tray.Dispose();
                _menu.Dispose();
                _icons.Dispose();
                _invoker.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
