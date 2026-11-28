using System;
using System.Collections.Generic;
using SolScape.Core;
using SolScape.Engine;
using SolScape.Platform;

namespace SolScape.UI
{
    /// <summary>What the settings window needs from the tray app.</summary>
    internal interface IAppHost
    {
        Settings Settings { get; }
        ThumbnailStore Thumbnails { get; }
        bool Busy { get; }

        /// <summary>One line: when the image is from, when the next check is, or why it's waiting.</summary>
        string StatusText();

        AppliedRecord AppliedFor(string monitorId);
        List<MonitorInfo> CurrentMonitors();

        /// <summary>Saves the settings (general options that need nothing else).</summary>
        void SaveSettings();

        /// <summary>Screen settings were changed: save, then update the wallpapers now.</summary>
        void ApplyScreens();

        void IntervalChanged();
        void ThemeChanged();
        void QualityChanged();
        void UpdateNow();
        void Pause(TimeSpan? duration);
        void Resume();

        /// <summary>Updating SolScape itself: shared so it survives the settings window being closed.</summary>
        AppUpdateController AppUpdates { get; }

        /// <summary>Status or wallpapers changed (UI thread).</summary>
        event Action StatusChanged;
    }
}
