// Hears from Windows when the PC shuts down, sleeps or wakes. The window is never shown and never takes the keyboard.
// A program that draws text does not get the simpler console notice of a shutdown, so a hidden window is needed.
using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PanelApp
{
    public sealed class PowerWatch : IDisposable
    {
        public const int QueryEnd = 0x11, End = 0x16, Power = 0x218, Suspend = 4, ResumeByUser = 7, Resume = 18;
        [DllImport("user32.dll", EntryPoint = "SendMessageW")] public static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        public Action Ending, Sleeping, Waking;      // each returns once the panel is safe, or after a few seconds at most
        public IntPtr Handle; readonly Thread thread; ApplicationContext context;

        sealed class Hidden : NativeWindow
        {
            readonly PowerWatch owner; bool ended;
            public Hidden(PowerWatch o) { owner = o; CreateHandle(new CreateParams { Caption = "Fire Panel power", ExStyle = 0x08000080 }); }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == QueryEnd) { m.Result = new IntPtr(1); return; }         // only a question, the shutdown can still be cancelled
                if (m.Msg == End)
                {
                    m.Result = IntPtr.Zero; if (m.WParam == IntPtr.Zero || ended || (m.LParam.ToInt64() & 1) != 0) return;
                    ended = true; Call(owner.Ending); return;
                }
                if (m.Msg == Power)
                {
                    int what = m.WParam.ToInt32(); m.Result = new IntPtr(1);
                    if (what == Suspend) Call(owner.Sleeping); else if (what == Resume || what == ResumeByUser) Call(owner.Waking); return;
                }
                base.WndProc(ref m);
            }
            static void Call(Action a) { try { if (a != null) a(); } catch (Exception) { } }
        }

        public PowerWatch(Action ending, Action sleeping, Action waking)
        {
            Ending = ending; Sleeping = sleeping; Waking = waking;
            using (var ready = new ManualResetEvent(false))
            {
                thread = new Thread(delegate () { Hidden w = null; try { w = new Hidden(this); Handle = w.Handle; context = new ApplicationContext(); } finally { ready.Set(); } Application.Run(context); w.DestroyHandle(); }) { IsBackground = true, Name = "power" };
                thread.SetApartmentState(ApartmentState.STA); thread.Start(); ready.WaitOne(5000);
            }
        }

        public void Dispose() { var c = context; if (c != null) c.ExitThread(); }
    }
}
