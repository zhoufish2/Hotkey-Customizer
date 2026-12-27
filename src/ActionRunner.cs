using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace FKeyHub
{
    public static class ActionRunner
    {
        // "FKHU" marker placed in dwExtraInfo so our WH_KEYBOARD_LL hook ignores self-sent keys.
        public const ulong OwnInjectedTag = 0x464B4855UL;

        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_UNICODE = 0x0004;

        private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        private const uint TOKEN_ASSIGN_PRIMARY = 0x0001;
        private const uint TOKEN_DUPLICATE = 0x0002;
        private const uint TOKEN_QUERY = 0x0008;
        private const uint TOKEN_ADJUST_DEFAULT = 0x0080;
        private const uint TOKEN_ADJUST_SESSIONID = 0x0100;
        private const uint DESIRED_TOKEN_ACCESS =
            TOKEN_ASSIGN_PRIMARY | TOKEN_DUPLICATE | TOKEN_QUERY | TOKEN_ADJUST_DEFAULT | TOKEN_ADJUST_SESSIONID;

        private const int SecurityImpersonation = 2;
        private const int TokenPrimary = 1;
        private const uint LOGON_WITH_PROFILE = 0x00000001;

        private const int DM_DISPLAYORIENTATION = 0x00000080;
        private const int DM_PELSWIDTH = 0x00080000;
        private const int DM_PELSHEIGHT = 0x00100000;
        private const uint CDS_UPDATEREGISTRY = 1;

        // Explicit x64 layout guarantees sizeof(INPUT) == 40 bytes.
        [StructLayout(LayoutKind.Explicit, Size = 40)]
        public struct INPUT
        {
            [FieldOffset(0)]
            public uint type;
            [FieldOffset(8)]
            public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmDeviceName;
            public short dmSpecVersion;
            public short dmDriverVersion;
            public short dmSize;
            public short dmDriverExtra;
            public int dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public int dmDisplayOrientation;
            public int dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmFormName;
            public short dmLogPixels;
            public int dmBitsPerPel;
            public int dmPelsWidth;
            public int dmPelsHeight;
            public int dmFlags;
            public int dmFrequency;
            public int dmICMMethod;
            public int dmICMIntent;
            public int dmMediaType;
            public int dmDitherType;
            public int dmReserved1;
            public int dmReserved2;
            public int dmPanningWidth;
            public int dmPanningHeight;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public uint cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public uint dwX;
            public uint dwY;
            public uint dwXSize;
            public uint dwYSize;
            public uint dwXCountChars;
            public uint dwYCountChars;
            public uint dwFillAttribute;
            public uint dwFlags;
            public short wShowWindow;
            public short cbReserved2;
            public IntPtr lpReserved2;
            public IntPtr hStdInput;
            public IntPtr hStdOutput;
            public IntPtr hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public uint dwProcessId;
            public uint dwThreadId;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        private static extern bool EnumDisplaySettings(string lpszDeviceName, int iModeNum, ref DEVMODE lpDevMode);

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        private static extern int ChangeDisplaySettingsEx(string lpszDeviceName, ref DEVMODE lpDevMode, IntPtr hwnd, uint dwFlags, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool DuplicateTokenEx(
            IntPtr hExistingToken,
            uint dwDesiredAccess,
            IntPtr lpTokenAttributes,
            int ImpersonationLevel,
            int TokenType,
            out IntPtr phNewToken);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CreateProcessWithTokenW(
            IntPtr hToken,
            uint dwLogonFlags,
            string lpApplicationName,
            string lpCommandLine,
            uint dwCreationFlags,
            IntPtr lpEnvironment,
            string lpCurrentDirectory,
            ref STARTUPINFO lpStartupInfo,
            out PROCESS_INFORMATION lpProcessInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        public static bool IsProcessElevated()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal p = new WindowsPrincipal(id);
                    return p.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }

        public static int GetInputStructSize()
        {
            return Marshal.SizeOf(typeof(INPUT));
        }

        public static void Execute(KeyBinding b, Action<string> log, Action<string, string> notify)
        {
            if (b == null) return;
            string act = (b.Action ?? "").Trim().ToLowerInvariant();
            try
            {
                if (act == "keys")
                {
                    ExecuteKeys(b.Target, log);
                }
                else if (act == "run")
                {
                    ExecuteRun(b, log);
                }
                else if (act == "text")
                {
                    ExecuteText(b.Target, log);
                }
                else if (act == "rotate_display")
                {
                    ExecuteRotateDisplay(b.Args, log);
                }
                else if (act == "notify")
                {
                    string msg = string.IsNullOrEmpty(b.Target) ? (b.KeyName + " triggered") : b.Target;
                    if (notify != null) notify("FKeyHub", msg);
                    if (log != null) log("notify: " + msg);
                }
                else if (act == "disable")
                {
                    if (log != null) log(b.KeyName + " disabled (swallowed)");
                }
                else if (act == "passthrough" || act == "none" || act.Length == 0)
                {
                    // No-op
                }
                else
                {
                    if (log != null) log("WARN: unknown action '" + act + "' for " + b.KeyName);
                }
            }
            catch (Exception ex)
            {
                if (log != null) log("ERROR executing " + b.KeyName + " (" + act + "): " + ex.Message);
            }
        }

        public static bool TryParseKeyCombo(string spec, out List<ushort> modifiers, out ushort mainVk, out bool mainExtended)
        {
            modifiers = new List<ushort>();
            mainVk = 0;
            mainExtended = false;
            if (string.IsNullOrEmpty(spec)) return false;

            string[] parts = spec.Split(new char[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return false;

            for (int i = 0; i < parts.Length; i++)
            {
                string tok = parts[i].Trim();
                string up = tok.ToUpperInvariant();
                if (up == "CTRL" || up == "CONTROL" || up == "LCTRL")
                {
                    modifiers.Add(0xA2); // VK_LCONTROL
                }
                else if (up == "RCTRL")
                {
                    modifiers.Add(0xA3);
                }
                else if (up == "ALT" || up == "LALT")
                {
                    modifiers.Add(0xA4); // VK_LMENU
                }
                else if (up == "RALT")
                {
                    modifiers.Add(0xA5);
                }
                else if (up == "SHIFT" || up == "LSHIFT")
                {
                    modifiers.Add(0xA0); // VK_LSHIFT
                }
                else if (up == "RSHIFT")
                {
                    modifiers.Add(0xA1);
                }
                else if (up == "WIN" || up == "LWIN" || up == "SUPER")
                {
                    modifiers.Add(0x5B); // VK_LWIN
                }
                else if (up == "RWIN")
                {
                    modifiers.Add(0x5C);
                }
                else
                {
                    ushort vk;
                    bool ext;
                    if (!TryParseSingleKey(up, out vk, out ext))
                    {
                        return false;
                    }
                    mainVk = vk;
                    mainExtended = ext;
                }
            }

            return mainVk != 0 || modifiers.Count > 0;
        }

        private static bool TryParseSingleKey(string up, out ushort vk, out bool ext)
        {
            vk = 0;
            ext = false;
            if (up.Length == 1)
            {
                char c = up[0];
                if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
                {
                    vk = (ushort)c;
                    return true;
                }
            }

            if (up.Length >= 2 && up[0] == 'F')
            {
                int fn;
                if (int.TryParse(up.Substring(1), out fn) && fn >= 1 && fn <= 24)
                {
                    vk = (ushort)(0x70 + fn - 1);
                    return true;
                }
            }

            if (up == "ENTER" || up == "RETURN") { vk = 0x0D; return true; }
            if (up == "ESC" || up == "ESCAPE") { vk = 0x1B; return true; }
            if (up == "TAB") { vk = 0x09; return true; }
            if (up == "SPACE") { vk = 0x20; return true; }
            if (up == "BACKSPACE" || up == "BS") { vk = 0x08; return true; }
            if (up == "DELETE" || up == "DEL") { vk = 0x2E; ext = true; return true; }
            if (up == "INSERT" || up == "INS") { vk = 0x2D; ext = true; return true; }
            if (up == "HOME") { vk = 0x24; ext = true; return true; }
            if (up == "END") { vk = 0x23; ext = true; return true; }
            if (up == "PGUP" || up == "PAGEUP") { vk = 0x21; ext = true; return true; }
            if (up == "PGDN" || up == "PAGEDOWN") { vk = 0x22; ext = true; return true; }
            if (up == "LEFT") { vk = 0x25; ext = true; return true; }
            if (up == "UP") { vk = 0x26; ext = true; return true; }
            if (up == "RIGHT") { vk = 0x27; ext = true; return true; }
            if (up == "DOWN") { vk = 0x28; ext = true; return true; }
            if (up == "PRTSCN" || up == "PRINTSCREEN") { vk = 0x2C; ext = true; return true; }
            if (up == "VOLUME_MUTE") { vk = 0xAD; ext = true; return true; }
            if (up == "VOLUME_DOWN") { vk = 0xAE; ext = true; return true; }
            if (up == "VOLUME_UP") { vk = 0xAF; ext = true; return true; }
            if (up == "MEDIA_NEXT") { vk = 0xB0; ext = true; return true; }
            if (up == "MEDIA_PREV") { vk = 0xB1; ext = true; return true; }
            if (up == "MEDIA_PLAY_PAUSE") { vk = 0xB3; ext = true; return true; }
            return false;
        }

        private static bool IsExtendedModifier(ushort vk)
        {
            return vk == 0x5B || vk == 0x5C || vk == 0xA3 || vk == 0xA5;
        }

        private static INPUT MakeKeyInput(ushort vk, ushort scan, uint flags)
        {
            INPUT inp = new INPUT();
            inp.type = INPUT_KEYBOARD;
            inp.ki.wVk = vk;
            inp.ki.wScan = scan;
            inp.ki.dwFlags = flags;
            inp.ki.time = 0;
            inp.ki.dwExtraInfo = (UIntPtr)OwnInjectedTag;
            return inp;
        }

        private static void ExecuteKeys(string spec, Action<string> log)
        {
            List<ushort> mods;
            ushort mainVk;
            bool mainExt;
            if (!TryParseKeyCombo(spec, out mods, out mainVk, out mainExt))
            {
                if (log != null) log("WARN: invalid key spec '" + spec + "'");
                return;
            }

            List<INPUT> inputs = new List<INPUT>();
            for (int i = 0; i < mods.Count; i++)
            {
                uint f = IsExtendedModifier(mods[i]) ? KEYEVENTF_EXTENDEDKEY : 0;
                inputs.Add(MakeKeyInput(mods[i], 0, f));
            }
            if (mainVk != 0)
            {
                uint fDown = mainExt ? KEYEVENTF_EXTENDEDKEY : 0;
                uint fUp = KEYEVENTF_KEYUP | (mainExt ? KEYEVENTF_EXTENDEDKEY : 0);
                inputs.Add(MakeKeyInput(mainVk, 0, fDown));
                inputs.Add(MakeKeyInput(mainVk, 0, fUp));
            }
            for (int i = mods.Count - 1; i >= 0; i--)
            {
                uint f = KEYEVENTF_KEYUP | (IsExtendedModifier(mods[i]) ? KEYEVENTF_EXTENDEDKEY : 0);
                inputs.Add(MakeKeyInput(mods[i], 0, f));
            }

            INPUT[] arr = inputs.ToArray();
            uint sent = SendInput((uint)arr.Length, arr, Marshal.SizeOf(typeof(INPUT)));
            if (sent != (uint)arr.Length && log != null)
            {
                log(string.Format("WARN: SendInput sent {0}/{1} for '{2}', err={3}",
                    sent, arr.Length, spec, Marshal.GetLastWin32Error()));
            }
        }

        private static void ExecuteText(string text, Action<string> log)
        {
            if (string.IsNullOrEmpty(text)) return;
            List<INPUT> inputs = new List<INPUT>(text.Length * 2);
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == '\r') continue;
                if (ch == '\n')
                {
                    inputs.Add(MakeKeyInput(0x0D, 0, 0));
                    inputs.Add(MakeKeyInput(0x0D, 0, KEYEVENTF_KEYUP));
                }
                else
                {
                    inputs.Add(MakeKeyInput(0, ch, KEYEVENTF_UNICODE));
                    inputs.Add(MakeKeyInput(0, ch, KEYEVENTF_UNICODE | KEYEVENTF_KEYUP));
                }
            }
            INPUT[] arr = inputs.ToArray();
            uint sent = SendInput((uint)arr.Length, arr, Marshal.SizeOf(typeof(INPUT)));
            if (sent != (uint)arr.Length && log != null)
            {
                log(string.Format("WARN: SendInput(text) sent {0}/{1}, err={2}",
                    sent, arr.Length, Marshal.GetLastWin32Error()));
            }
        }

        public static void ExecuteRun(KeyBinding b, Action<string> log)
        {
            string target = Environment.ExpandEnvironmentVariables(b.Target ?? "").Trim();
            string args = Environment.ExpandEnvironmentVariables(b.Args ?? "").Trim();
            if (target.Length == 0)
            {
                if (log != null) log("WARN: run target is empty for " + b.KeyName);
                return;
            }

            string ext = "";
            try { ext = Path.GetExtension(target).ToLowerInvariant(); } catch { }

            // Hidden batch/cmd execution without flashing a console window
            if (b.Hidden && (ext == ".bat" || ext == ".cmd"))
            {
                string cmdArgs = "/c \"\"" + target + "\"" + (args.Length > 0 ? (" " + args) : "") + "\"";
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", cmdArgs);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                string workDir = SafeDirectoryName(target);
                if (workDir != null) psi.WorkingDirectory = workDir;
                Process.Start(psi);
                if (log != null) log("run(hidden): " + target + (args.Length > 0 ? " " + args : ""));
                return;
            }

            if (b.Hidden)
            {
                ProcessStartInfo psi = new ProcessStartInfo(target, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                string workDir = SafeDirectoryName(target);
                if (workDir != null) psi.WorkingDirectory = workDir;
                Process.Start(psi);
                if (log != null) log("run(hidden): " + target);
                return;
            }

            // When FKeyHub runs elevated, launch non-elevated GUI apps via explorer's token
            // so drag-and-drop continues working under UIPI.
            if (IsProcessElevated() && !b.Elevated)
            {
                if (LaunchUnelevated(target, args, log))
                {
                    return;
                }
                if (log != null) log("WARN: unelevated launch failed, falling back to Process.Start for " + target);
            }

            ProcessStartInfo fallback = new ProcessStartInfo(target, args);
            fallback.UseShellExecute = true;
            string wd = SafeDirectoryName(target);
            if (wd != null) fallback.WorkingDirectory = wd;
            Process.Start(fallback);
            if (log != null) log("run: " + target + (args.Length > 0 ? " " + args : ""));
        }

        public static bool WaitAndLaunchUnelevated(string target, string args, int waitShellMs, Action<string> log)
        {
            if (!IsProcessElevated())
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo(target, args ?? "");
                    psi.UseShellExecute = false;
                    string wd = SafeDirectoryName(target);
                    if (wd != null) psi.WorkingDirectory = wd;
                    Process.Start(psi);
                    if (log != null) log("run(standard): " + target + (string.IsNullOrEmpty(args) ? "" : " " + args));
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            int waited = 0;
            while (GetShellWindow() == IntPtr.Zero && waited < waitShellMs)
            {
                System.Threading.Thread.Sleep(250);
                waited += 250;
            }
            return LaunchUnelevated(target, args, log);
        }

        public static bool LaunchUnelevated(string target, string args, Action<string> log)
        {
            IntPtr hShellProc = IntPtr.Zero;
            IntPtr hShellToken = IntPtr.Zero;
            IntPtr hPrimaryToken = IntPtr.Zero;
            try
            {
                IntPtr shellWnd = GetShellWindow();
                if (shellWnd == IntPtr.Zero) return false;

                uint shellPid = 0;
                GetWindowThreadProcessId(shellWnd, out shellPid);
                if (shellPid == 0) return false;

                hShellProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, shellPid);
                if (hShellProc == IntPtr.Zero) return false;

                if (!OpenProcessToken(hShellProc, TOKEN_DUPLICATE, out hShellToken)) return false;

                if (!DuplicateTokenEx(hShellToken, DESIRED_TOKEN_ACCESS, IntPtr.Zero,
                    SecurityImpersonation, TokenPrimary, out hPrimaryToken))
                {
                    return false;
                }

                string ext = "";
                try { ext = Path.GetExtension(target).ToLowerInvariant(); } catch { }

                bool isExe = ext == ".exe" && File.Exists(target);
                string appName;
                string cmdLine;
                string workDir;

                if (isExe)
                {
                    appName = target;
                    cmdLine = "\"" + target + "\"" + (string.IsNullOrEmpty(args) ? "" : (" " + args));
                    workDir = SafeDirectoryName(target);
                }
                else
                {
                    // URLs, folders, .lnk, .bat, etc. -> delegate to explorer.exe
                    appName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                    cmdLine = "\"" + appName + "\" \"" + target + "\"";
                    workDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                }

                STARTUPINFO si = new STARTUPINFO();
                si.cb = (uint)Marshal.SizeOf(typeof(STARTUPINFO));
                si.lpDesktop = "winsta0\\default";
                PROCESS_INFORMATION pi;

                bool ok = CreateProcessWithTokenW(
                    hPrimaryToken,
                    LOGON_WITH_PROFILE,
                    appName,
                    cmdLine,
                    0,
                    IntPtr.Zero,
                    workDir,
                    ref si,
                    out pi);

                if (!ok) return false;

                CloseHandle(pi.hThread);
                CloseHandle(pi.hProcess);
                if (log != null) log("run(unelevated): " + target + (string.IsNullOrEmpty(args) ? "" : " " + args));
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (hPrimaryToken != IntPtr.Zero) CloseHandle(hPrimaryToken);
                if (hShellToken != IntPtr.Zero) CloseHandle(hShellToken);
                if (hShellProc != IntPtr.Zero) CloseHandle(hShellProc);
            }
        }

        private static string SafeDirectoryName(string path)
        {
            try
            {
                if (File.Exists(path)) return Path.GetDirectoryName(path);
            }
            catch { }
            return null;
        }

        private static void ExecuteRotateDisplay(string cycleArgs, Action<string> log)
        {
            List<int> cycle = new List<int>();
            if (!string.IsNullOrEmpty(cycleArgs))
            {
                string[] parts = cycleArgs.Split(new char[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++)
                {
                    int deg;
                    if (int.TryParse(parts[i], out deg))
                    {
                        int norm = ((deg % 360) + 360) % 360;
                        if (norm == 0 || norm == 90 || norm == 180 || norm == 270)
                        {
                            cycle.Add(norm / 90);
                        }
                    }
                }
            }
            if (cycle.Count == 0)
            {
                cycle.Add(0);
                cycle.Add(1);
                cycle.Add(2);
                cycle.Add(3);
            }

            DEVMODE dm = new DEVMODE();
            dm.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
            if (!EnumDisplaySettings(null, -1, ref dm))
            {
                if (log != null) log("ERROR: EnumDisplaySettings failed");
                return;
            }

            int cur = dm.dmDisplayOrientation;
            int idx = cycle.IndexOf(cur);
            int next = (idx >= 0) ? cycle[(idx + 1) % cycle.Count] : cycle[0];
            int w = dm.dmPelsWidth;
            int h = dm.dmPelsHeight;

            if ((cur & 1) != (next & 1))
            {
                dm.dmPelsWidth = h;
                dm.dmPelsHeight = w;
            }
            dm.dmDisplayOrientation = next;
            dm.dmFields |= DM_DISPLAYORIENTATION | DM_PELSWIDTH | DM_PELSHEIGHT;

            int res = ChangeDisplaySettingsEx(null, ref dm, IntPtr.Zero, CDS_UPDATEREGISTRY, IntPtr.Zero);
            if (log != null)
            {
                log(string.Format("rotate_display: {0}deg ({1}x{2}) -> {3}deg ret={4}",
                    cur * 90, w, h, next * 90, res));
            }
        }
    }
}
