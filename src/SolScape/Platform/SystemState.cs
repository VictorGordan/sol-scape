using System;
using Microsoft.Win32;

namespace SolScape.Platform
{
    internal static class SystemState
    {
        /// <summary>Windows' battery saver (energy saver) is on.</summary>
        public static bool BatterySaverOn()
        {
            try { return Native.GetSystemPowerStatus(out var s) && s.SystemStatusFlag == 1; }
            catch (Exception) { return false; }
        }
    }

    /// <summary>
    /// Windows re-encodes every wallpaper as a JPEG at quality 85 by default, which shows as blocky banding on the
    /// dark gradients of space. JPEGImportQuality = 100 (per user) makes that re-encoding near lossless.
    /// </summary>
    internal static class WallpaperQuality
    {
        private const string Key = @"Control Panel\Desktop";
        private const string Value = "JPEGImportQuality";

        public static void Apply(bool best)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(Key))
                {
                    if (best)
                    {
                        if (!(k.GetValue(Value) is int q) || q != 100) k.SetValue(Value, 100, RegistryValueKind.DWord);
                    }
                    else if (k.GetValue(Value) is int q && q == 100)
                    {
                        k.DeleteValue(Value, false); // back to Windows' default
                    }
                }
            }
            catch (Exception ex) { Program.LogError(ex); }
        }
    }
}
