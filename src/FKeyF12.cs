using System;
using System.Threading;

namespace FKeyF12
{
    // Minimal bridge invoked by Lenovo UserDefinedKey\0\LaunchAppFile (no arguments supported).
    // Signals the running FKeyHub daemon's named event and exits immediately.
    static class Program
    {
        [STAThread]
        static int Main()
        {
            try
            {
                using (EventWaitHandle ev = EventWaitHandle.OpenExisting("Local\\FKeyHub_Trigger_F12"))
                {
                    ev.Set();
                }
            }
            catch
            {
                // Daemon not running: exit silently.
            }
            return 0;
        }
    }
}
