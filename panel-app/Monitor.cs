// The refresh rate the main monitor runs at right now, as Windows has it set. It only asks Windows and changes nothing.
using System;
using System.Runtime.InteropServices;

namespace PanelApp
{
    public static class Games
    {
        public const string WallMutex = @"Global\FirePanelWall", WallReads = @"Global\FirePanelWallReads" /* held while it needs readings, so the two helpers end when nobody looks */, WallStop = @"Local\FirePanelWallStop";
        [StructLayout(LayoutKind.Sequential)] struct Box { public int L, T, R, B; }
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool SetPropW(IntPtr h, string name, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr RemovePropW(IntPtr h, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetPropW(IntPtr h, string name);
        // Our own large windows carry a mark. So nobody has to ask which program the window in front belongs to: that could be a game, and its protection may not like such questions (found by Antigravity).
        public static void Mark(IntPtr window) { SetPropW(window, "FirePanelOwn", new IntPtr(1)); }
    // Windows wants the mark taken off before the window is gone. Called with every message of our own windows, does something only for the last one (WM_NCDESTROY).
    public static void Unmark(ref System.Windows.Forms.Message m) { if (m.Msg == 0x82) RemovePropW(m.HWnd, "FirePanelOwn"); }
        // Windows reports 2 or 3 while something fills the screen, which is how a game looks to it.
        public static bool On() { int s; if (SHQueryUserNotificationState(out s) != 0 || s != 2 && s != 3) return false; return s == 3 || !OwnInFront(); }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out Box b);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, int how);
        [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr m, byte[] info);
        static bool Covers(IntPtr h) { Box b; var i = new byte[40]; i[0] = 40; if (!GetWindowRect(h, out b) || !GetMonitorInfoW(MonitorFromWindow(h, 2), i)) return true; return b.L <= BitConverter.ToInt32(i, 4) && b.T <= BitConverter.ToInt32(i, 8) && b.R >= BitConverter.ToInt32(i, 12) && b.B >= BitConverter.ToInt32(i, 16); }
        // While Fire Panel fills a monitor, only a window in front that fills its monitor too, and is not our own, can be the game.
        static bool OwnInFront()
        {
            System.Threading.Mutex m; try { if (!System.Threading.Mutex.TryOpenExisting(WallMutex, System.Security.AccessControl.MutexRights.Synchronize, out m)) return false; m.Dispose(); } catch (Exception) { return false; }
            return Ours(GetForegroundWindow());
        }
        internal static bool Ours(IntPtr h)
        {
            return h != IntPtr.Zero && (!Covers(h) || GetPropW(h, "FirePanelOwn") != IntPtr.Zero);
        }
    }

    public static class Monitor1
    {
        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags, ref uint paths, byte[] path, ref uint modes, byte[] mode, IntPtr topology);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string device, int mode, byte[] into);
        const int PathSize = 72, ModeSize = 64;

        public static double? Rate()
        {
            try
            {
                uint np, nm; if (GetDisplayConfigBufferSizes(2, out np, out nm) == 0 && np > 0 && np < 100 && nm < 400)      // 2: only monitors in use
                {
                    var p = new byte[np * PathSize]; var m = new byte[nm * ModeSize]; if (QueryDisplayConfig(2, ref np, p, ref nm, m, IntPtr.Zero) == 0) { var r = Pick(p, (int)np, m, (int)nm); if (r.HasValue) return r; }
                }
                var old = new byte[220]; BitConverter.GetBytes((short)220).CopyTo(old, 68); if (EnumDisplaySettingsW(null, -1, old)) return Sane(BitConverter.ToInt32(old, 184));      // whole numbers only, so 59.94 may read 59
            }
            catch (Exception) { }
            return null;
        }
        // The main monitor is the one whose picture starts at 0,0. The rate is exact, for example 143981 / 1000.
        public static double? Pick(byte[] p, int np, byte[] m, int nm)
        {
            for (int i = 0; i < np; i++)
            {
                int at = i * PathSize; uint k = BitConverter.ToUInt32(p, at + 12); if (k >= nm) continue; int s = (int)k * ModeSize;
                if (BitConverter.ToInt32(m, s) != 1 || BitConverter.ToInt32(m, s + 28) != 0 || BitConverter.ToInt32(m, s + 32) != 0) continue;
                uint num = BitConverter.ToUInt32(p, at + 48), den = BitConverter.ToUInt32(p, at + 52); if (den != 0) return Sane((double)num / den);
            }
            return null;
        }
        static double? Sane(double v) { return v >= 10 && v <= 1000 ? (double?)v : null; }
    }
}