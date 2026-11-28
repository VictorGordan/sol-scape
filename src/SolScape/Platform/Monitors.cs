using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SolScape.Platform
{
    /// <summary>One connected screen.</summary>
    internal sealed class MonitorInfo
    {
        /// <summary>Device path, the ID used by Windows' per-monitor wallpaper API (stable across restarts).</summary>
        public string Id;
        /// <summary>Physical pixels, in virtual-screen coordinates.</summary>
        public Rectangle Bounds;
        /// <summary>The bounds minus the taskbar.</summary>
        public Rectangle WorkArea;
        public string FriendlyName;
        public bool Primary;
        /// <summary>1-based, left to right.</summary>
        public int Number;

        public int Width => Bounds.Width;
        public int Height => Bounds.Height;

        public string Describe() =>
            $"{FriendlyName}  ·  {Width} × {Height}";
    }

    internal static class Monitors
    {
        /// <summary>The connected screens, numbered left to right. Call on an STA thread.</summary>
        public static List<MonitorInfo> Enumerate(DesktopWallpaper wp)
        {
            var names = DisplayConfigNames();
            var screens = Screen.AllScreens;
            var list = new List<MonitorInfo>();
            uint count = wp.Com.GetMonitorDevicePathCount();
            for (uint i = 0; i < count; i++)
            {
                string id;
                Rectangle bounds;
                try
                {
                    id = wp.Com.GetMonitorDevicePathAt(i);
                    bounds = wp.Com.GetMonitorRECT(id).ToRectangle();
                }
                catch (COMException) { continue; } // listed but not attached
                if (string.IsNullOrEmpty(id) || bounds.Width <= 0 || bounds.Height <= 0) continue;

                names.TryGetValue(id, out var dc);
                var screen = screens.FirstOrDefault(s => dc.Gdi != null && string.Equals(s.DeviceName, dc.Gdi, StringComparison.OrdinalIgnoreCase))
                             ?? screens.FirstOrDefault(s => s.Bounds == bounds);
                list.Add(new MonitorInfo
                {
                    Id = id,
                    Bounds = bounds,
                    WorkArea = screen != null && screen.Bounds == bounds ? screen.WorkingArea : bounds,
                    FriendlyName = string.IsNullOrWhiteSpace(dc.Friendly) ? (dc.Internal ? "Built-in display" : "Display") : dc.Friendly,
                    Primary = screen?.Primary ?? (bounds.X == 0 && bounds.Y == 0),
                });
            }
            list.Sort((a, b) => a.Bounds.X != b.Bounds.X ? a.Bounds.X.CompareTo(b.Bounds.X) : a.Bounds.Y.CompareTo(b.Bounds.Y));
            for (int i = 0; i < list.Count; i++) list[i].Number = i + 1;
            return list;
        }

        public static List<MonitorInfo> Enumerate()
        {
            using (var wp = new DesktopWallpaper()) return Enumerate(wp);
        }

        // ---------------- friendly names (QueryDisplayConfig) ----------------

        private struct Names { public string Friendly, Gdi; public bool Internal; }

        /// <summary>Monitor device path → (EDID name like "DELL U2723QE", GDI name like \\.\DISPLAY1).</summary>
        private static Dictionary<string, Names> DisplayConfigNames()
        {
            var map = new Dictionary<string, Names>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint np, out uint nm) != 0) return map;
                var paths = new DISPLAYCONFIG_PATH_INFO[np];
                var modes = new DISPLAYCONFIG_MODE_INFO[nm];
                if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return map;

                for (int i = 0; i < np; i++)
                {
                    var target = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
                    target.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME;
                    target.header.size = Marshal.SizeOf(typeof(DISPLAYCONFIG_TARGET_DEVICE_NAME));
                    target.header.adapterId = paths[i].targetInfo.adapterId;
                    target.header.id = paths[i].targetInfo.id;
                    if (DisplayConfigGetDeviceInfo(ref target) != 0 || string.IsNullOrEmpty(target.monitorDevicePath)) continue;

                    var source = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                    source.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
                    source.header.size = Marshal.SizeOf(typeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME));
                    source.header.adapterId = paths[i].sourceInfo.adapterId;
                    source.header.id = paths[i].sourceInfo.id;
                    string gdi = DisplayConfigGetDeviceInfo(ref source) == 0 ? source.viewGdiDeviceName : null;

                    map[target.monitorDevicePath] = new Names
                    {
                        Friendly = target.monitorFriendlyDeviceName,
                        Gdi = gdi,
                        Internal = target.outputTechnology == DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL,
                    };
                }
            }
            catch (Exception) { /* names are cosmetic */ }
            return map;
        }

        private const uint QDC_ONLY_ACTIVE_PATHS = 0x2;
        private const int DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1;
        private const int DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME = 2;
        private const uint DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL = 0x80000000;

        [StructLayout(LayoutKind.Sequential)]
        private struct LUID { public uint LowPart; public int HighPart; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_SOURCE_INFO
        {
            public LUID adapterId;
            public uint id, modeInfoIdx, statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_RATIONAL { public uint Numerator, Denominator; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_TARGET_INFO
        {
            public LUID adapterId;
            public uint id, modeInfoIdx, outputTechnology, rotation, scaling;
            public DISPLAYCONFIG_RATIONAL refreshRate;
            public uint scanLineOrdering;
            public int targetAvailable;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_INFO
        {
            public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
            public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
            public uint flags;
        }

        /// <summary>Only the size matters here (a 64-byte union).</summary>
        [StructLayout(LayoutKind.Sequential, Size = 64)]
        private struct DISPLAYCONFIG_MODE_INFO { public uint infoType, id; public LUID adapterId; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_DEVICE_INFO_HEADER
        {
            public int type, size;
            public LUID adapterId;
            public uint id;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAYCONFIG_TARGET_DEVICE_NAME
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public uint flags, outputTechnology;
            public ushort edidManufactureId, edidProductCodeId;
            public uint connectorInstance;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string monitorFriendlyDeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string monitorDevicePath;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string viewGdiDeviceName;
        }

        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(uint flags, ref uint numPathArrayElements, [Out] DISPLAYCONFIG_PATH_INFO[] pathArray,
            ref uint numModeInfoArrayElements, [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray, IntPtr currentTopologyId);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME requestPacket);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME requestPacket);
    }
}
