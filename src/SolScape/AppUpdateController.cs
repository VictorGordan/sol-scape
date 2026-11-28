using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SolScape.Core;
using SolScape.Platform;

namespace SolScape
{
    internal enum AppUpdateStage { Idle, Checking, UpToDate, Available, Downloading, Installing, Failed }

    /// <summary>
    /// Updating SolScape itself (the wallpapers are the tray app's own business): "Check for a new version" /
    /// "Install", and going back to an older version from the version list. Network work runs on a background task;
    /// every state change is posted back to the UI thread and announced through <see cref="Changed"/>. Lives as long
    /// as the app, so reopening Settings shows where things are.
    /// </summary>
    internal sealed class AppUpdateController
    {
        private readonly Action<Action> _post;
        private readonly Action<string, bool> _install;
        private CancellationTokenSource _cts;

        /// <param name="post">Runs an action on the UI thread.</param>
        /// <param name="install">
        /// Hands the verified installer to the app, which runs it and exits. The flag asks it to back up the settings
        /// first (going back to an older version).
        /// </param>
        public AppUpdateController(Action<Action> post, Action<string, bool> install)
        {
            _post = post;
            _install = install;
        }

        public event Action Changed;

        public AppUpdateStage Stage { get; private set; }
        public string Message { get; private set; }
        public UpdateManifest Offer { get; private set; }
        public int Progress { get; private set; }

        /// <summary>Published versions older than this one, newest first; null until the version list was opened.</summary>
        public List<Version> OlderVersions { get; private set; }

        /// <summary>The version list is being fetched.</summary>
        public bool Listing { get; private set; }

        /// <summary>The last attempt to fetch the version list failed (the list says so; opening it again retries).</summary>
        public bool ListFailed { get; private set; }

        public Version Current => AppUpdateClient.CurrentVersion;
        public Version OfferVersion => AppUpdates.ParseVersion(Offer?.Version);
        public bool CanGoBack => AppUpdateClient.CanGoBack;
        public bool Busy => Listing || Stage == AppUpdateStage.Checking || Stage == AppUpdateStage.Downloading || Stage == AppUpdateStage.Installing;

        /// <summary>Set after an in-place update or going back.</summary>
        public void ShowJustUpdated(string fromVersion)
        {
            Stage = AppUpdateStage.UpToDate;
            Message = $"Updated from {fromVersion} to {Current}.";
        }

        /// <summary>Set when a backup from before going back to an older version was merged in at startup.</summary>
        public void ShowBackupRestored()
        {
            const string note = "Settings the older version didn't keep were restored from your backup.";
            if (Stage == AppUpdateStage.Idle) Stage = AppUpdateStage.UpToDate;
            Message = string.IsNullOrEmpty(Message) ? note : Message + " " + note;
        }

        /// <summary>Fetches the published versions for the version list (only when it's opened).</summary>
        public void ListOlderVersions()
        {
            if (Busy) return;
            if (!AppUpdateClient.CanGoBack)
            {
                Set(AppUpdateStage.Failed, "Going back to older versions isn't available in this build.");
                return;
            }
            Listing = true;
            ListFailed = false;
            Changed?.Invoke();
            Task.Run(() =>
            {
                try
                {
                    var releases = AppUpdateClient.ListReleases(CancellationToken.None);
                    _post(() =>
                    {
                        Listing = false;
                        OlderVersions = AppUpdates.OlderVersions(releases, Current);
                        Changed?.Invoke();
                    });
                }
                catch (Exception ex)
                {
                    _post(() => { Listing = false; ListFailed = true; }); // Fail's message follows, with Changed
                    Fail(ex);
                }
            });
        }

        /// <summary>Installs <paramref name="version"/>, verified like an update; <paramref name="backup"/> keeps a copy of the settings first.</summary>
        public void Revert(Version version, bool backup)
        {
            if (Busy || version == null) return;
            Offer = null;
            Set(AppUpdateStage.Checking, $"Getting version {version}…");
            var ct = NewToken();
            Task.Run(() =>
            {
                try
                {
                    var m = AppUpdateClient.FetchManifest(version, ct);
                    _post(() => Download(m, backup));
                }
                catch (Exception ex) { Fail(ex); }
            });
        }

        public void Check()
        {
            if (Busy) return;
            if (!AppUpdateClient.IsConfigured)
            {
                Set(AppUpdateStage.Failed, "Updates aren't set up in this build.");
                return;
            }
            Offer = null;
            Set(AppUpdateStage.Checking, "Checking…");
            var ct = NewToken();
            Task.Run(() =>
            {
                try
                {
                    var m = AppUpdateClient.FetchManifest(ct);
                    _post(() =>
                    {
                        if (AppUpdates.IsNewer(Current, AppUpdates.ParseVersion(m.Version)))
                        {
                            Offer = m;
                            Set(AppUpdateStage.Available, $"Version {OfferVersion} is available.");
                        }
                        else Set(AppUpdateStage.UpToDate, $"You have the latest version ({Current}).");
                    });
                }
                catch (Exception ex) { Fail(ex); }
            });
        }

        public void Install()
        {
            if (Busy || Offer == null) return;
            Download(Offer, backup: false);
        }

        private void Download(UpdateManifest offer, bool backup)
        {
            Progress = 0;
            Set(AppUpdateStage.Downloading, "Downloading… 0 %");
            var ct = NewToken();
            Task.Run(() =>
            {
                try
                {
                    string path = AppUpdateClient.DownloadInstaller(offer, pct => _post(() =>
                    {
                        if (Stage != AppUpdateStage.Downloading || pct == Progress) return;
                        Progress = pct;
                        Set(AppUpdateStage.Downloading, $"Downloading… {pct} %");
                    }), ct);
                    _post(() =>
                    {
                        Set(AppUpdateStage.Installing, "Installing… SolScape will be back in a moment.");
                        _install(path, backup);
                    });
                }
                catch (Exception ex) { Fail(ex); }
            });
        }

        public void Cancel() => _cts?.Cancel();

        /// <summary>The app couldn't start the installer (or back up first): nothing was installed.</summary>
        public void InstallAborted(string message) => Set(AppUpdateStage.Failed, message);

        private CancellationToken NewToken()
        {
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            return _cts.Token;
        }

        private void Fail(Exception ex)
        {
            string msg = ex is UpdateException ? ex.Message
                : ex is OperationCanceledException ? "Cancelled."
                : "Something went wrong while updating. Try again later.";
            if (!(ex is UpdateException) && !(ex is OperationCanceledException)) Program.LogError(ex);
            _post(() => Set(AppUpdateStage.Failed, msg));
        }

        private void Set(AppUpdateStage stage, string message)
        {
            Stage = stage;
            Message = message;
            Changed?.Invoke();
        }
    }
}
