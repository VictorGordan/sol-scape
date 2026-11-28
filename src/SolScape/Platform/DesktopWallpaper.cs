using System;
using System.Runtime.InteropServices;

namespace SolScape.Platform
{
    internal enum WallpaperPosition
    {
        Center = 0, Tile = 1, Stretch = 2, Fit = 3, Fill = 4, Span = 5,
    }

    /// <summary>Windows' per-monitor wallpaper API (IDesktopWallpaper, Windows 8+).</summary>
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorId);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint monitorIndex);
        uint GetMonitorDevicePathCount();
        Native.RECT GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorId);
        void SetBackgroundColor(uint color);
        uint GetBackgroundColor();
        void SetPosition(WallpaperPosition position);
        WallpaperPosition GetPosition();
        void SetSlideshow(IntPtr items);
        IntPtr GetSlideshow();
        void SetSlideshowOptions(uint options, uint slideshowTick);
        void GetSlideshowOptions(out uint options, out uint slideshowTick);
        void AdvanceSlideshow([MarshalAs(UnmanagedType.LPWStr)] string monitorId, uint direction);
        uint GetStatus();
        void Enable([MarshalAs(UnmanagedType.Bool)] bool enable);
    }

    [ComImport, Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")]
    internal class DesktopWallpaperCoClass { }

    /// <summary>Owns one IDesktopWallpaper COM object; use on an STA thread and dispose when done.</summary>
    internal sealed class DesktopWallpaper : IDisposable
    {
        private IDesktopWallpaper _com;

        public DesktopWallpaper()
        {
            _com = (IDesktopWallpaper)new DesktopWallpaperCoClass();
        }

        public IDesktopWallpaper Com => _com ?? throw new ObjectDisposedException(nameof(DesktopWallpaper));

        public void Set(string monitorId, string path) => Com.SetWallpaper(monitorId, path);

        public string Get(string monitorId)
        {
            try { return Com.GetWallpaper(monitorId); }
            catch (COMException) { return null; }
        }

        /// <summary>
        /// "Span" stretches one picture across all screens, which rules out a wallpaper per screen: switch to "Fill".
        /// Every other position shows SolScape's exactly-sized pictures 1:1, so it's left as the user chose it.
        /// </summary>
        public void EnsurePerMonitor()
        {
            try { if (Com.GetPosition() == WallpaperPosition.Span) Com.SetPosition(WallpaperPosition.Fill); }
            catch (COMException) { }
        }

        public void Dispose()
        {
            if (_com != null) Marshal.ReleaseComObject(_com);
            _com = null;
        }
    }
}
