using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SolScape.Platform
{
    /// <summary>
    /// A hidden window that hears about the session being locked, the displays turning off, waking from sleep and
    /// display layout changes. Pure notifications: nothing is polled. Events fire on the UI thread.
    /// </summary>
    internal sealed class SystemWatcher : NativeWindow, IDisposable
    {
        private IntPtr _powerNotify;
        private bool _sessionNotify;

        public bool Locked { get; private set; }
        public bool DisplayOff { get; private set; }

        public event Action Unlocked;
        public event Action DisplayOn;
        public event Action Resumed;
        public event Action DisplaysChanged;

        public SystemWatcher()
        {
            // A top-level (not message-only) window, so it also gets broadcasts like WM_DISPLAYCHANGE. Never shown.
            CreateHandle(new CreateParams { Caption = "SolScape.SystemWatcher" });
            try { _sessionNotify = Native.WTSRegisterSessionNotification(Handle, 0 /* this session */); } catch (Exception) { }
            try
            {
                var guid = Native.GUID_CONSOLE_DISPLAY_STATE;
                _powerNotify = Native.RegisterPowerSettingNotification(Handle, ref guid, 0 /* window handle */);
            }
            catch (Exception) { }
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case Native.WM_WTSSESSION_CHANGE:
                    int code = m.WParam.ToInt32();
                    if (code == Native.WTS_SESSION_LOCK) Locked = true;
                    else if (code == Native.WTS_SESSION_UNLOCK) { Locked = false; Unlocked?.Invoke(); }
                    break;

                case Native.WM_POWERBROADCAST:
                    int evt = m.WParam.ToInt32();
                    if (evt == Native.PBT_APMRESUMEAUTOMATIC)
                    {
                        Resumed?.Invoke();
                    }
                    else if (evt == Native.PBT_POWERSETTINGCHANGE && m.LParam != IntPtr.Zero)
                    {
                        var s = (Native.POWERBROADCAST_SETTING)Marshal.PtrToStructure(m.LParam, typeof(Native.POWERBROADCAST_SETTING));
                        if (s.PowerSetting == Native.GUID_CONSOLE_DISPLAY_STATE)
                        {
                            bool wasOff = DisplayOff;
                            DisplayOff = s.Data == 0; // 0 off, 1 on, 2 dimmed
                            if (wasOff && !DisplayOff) DisplayOn?.Invoke();
                        }
                    }
                    m.Result = (IntPtr)1;
                    return;

                case Native.WM_DISPLAYCHANGE:
                    DisplaysChanged?.Invoke();
                    break;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            try
            {
                if (_powerNotify != IntPtr.Zero) Native.UnregisterPowerSettingNotification(_powerNotify);
                if (_sessionNotify) Native.WTSUnRegisterSessionNotification(Handle);
            }
            catch (Exception) { }
            _powerNotify = IntPtr.Zero;
            _sessionNotify = false;
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }
}
