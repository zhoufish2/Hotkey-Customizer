using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace FKeyHub
{
    public sealed class HotkeyEngine : IDisposable
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;
        private const uint LLKHF_INJECTED = 0x10;

        private const int VK_SHIFT = 0x10;
        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12;
        private const int VK_LWIN = 0x5B;
        private const int VK_RWIN = 0x5C;

        private static readonly string[] ManagedKeys = new string[] { "F9", "F10", "F11", "F12" };

        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        // Keep delegate instance alive to prevent GC collection while hook is active.
        private static LowLevelKeyboardProc _hookProc;
        private static IntPtr _hookHandle = IntPtr.Zero;
        private static HotkeyEngine _activeInstance;

        private volatile AppConfig _config;
        private volatile bool _paused;
        private readonly Action<string> _log;
        private readonly Action<string, string> _notify;
        private readonly bool[] _keyDown = new bool[256];
        private readonly long[] _lastTriggerTick = new long[4];
        private readonly object _debounceLock = new object();
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        private readonly EventWaitHandle[] _events = new EventWaitHandle[4];
        private readonly RegisteredWaitHandle[] _waitRegs = new RegisteredWaitHandle[4];
        private bool _disposed;

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        public HotkeyEngine(AppConfig initialConfig, Action<string> log, Action<string, string> notify)
        {
            _config = initialConfig ?? new AppConfig();
            _log = log;
            _notify = notify;
            _paused = false;
            for (int i = 0; i < _lastTriggerTick.Length; i++)
            {
                _lastTriggerTick[i] = -100000;
            }
        }

        public bool Paused
        {
            get { return _paused; }
            set { _paused = value; }
        }

        public void UpdateConfig(AppConfig cfg)
        {
            if (cfg != null)
            {
                _config = cfg;
            }
        }

        public void Start()
        {
            _activeInstance = this;
            InstallHook();
            InstallNamedEvents();
        }

        private void InstallHook()
        {
            _hookProc = new LowLevelKeyboardProc(HookCallback);
            IntPtr hMod = GetModuleHandle(null);
            _hookHandle = SetWindowsHookEx(WH_KEYBOARD_LL, _hookProc, hMod, 0);
            if (_hookHandle == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                if (_log != null) _log("ERROR: SetWindowsHookEx failed, err=" + err);
            }
            else
            {
                if (_log != null) _log("WH_KEYBOARD_LL installed, handle=0x" + _hookHandle.ToInt64().ToString("X"));
            }
        }

        private void InstallNamedEvents()
        {
            EventWaitHandleSecurity sec = new EventWaitHandleSecurity();
            SecurityIdentifier everyone = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
            sec.AddAccessRule(new EventWaitHandleAccessRule(
                everyone,
                EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize,
                AccessControlType.Allow));

            for (int i = 0; i < ManagedKeys.Length; i++)
            {
                string keyName = ManagedKeys[i];
                string eventName = "Local\\FKeyHub_Trigger_" + keyName;
                bool createdNew;
                EventWaitHandle ev = new EventWaitHandle(
                    false,
                    EventResetMode.AutoReset,
                    eventName,
                    out createdNew,
                    sec);
                _events[i] = ev;

                string capturedKey = keyName;
                _waitRegs[i] = ThreadPool.RegisterWaitForSingleObject(
                    ev,
                    delegate(object state, bool timedOut)
                    {
                        if (!timedOut && !_disposed)
                        {
                            OnNamedEventTriggered(capturedKey);
                        }
                    },
                    null,
                    Timeout.Infinite,
                    false);
            }

            if (_log != null) _log("Named trigger events ready: F9, F10, F11, F12");
        }

        private void OnNamedEventTriggered(string keyName)
        {
            AppConfig cfg = _config;
            if (_paused || !cfg.Enabled)
            {
                if (_log != null && cfg.LogTriggers)
                {
                    _log(keyName + " [LENOVO_FN_OFF] ignored (paused/disabled)");
                }
                return;
            }

            KeyBinding b = cfg.GetBinding(keyName);
            if (b == null || string.IsNullOrEmpty(b.Action) ||
                b.Action == "passthrough" || b.Action == "none")
            {
                if (_log != null && cfg.LogTriggers)
                {
                    _log(keyName + " [LENOVO_FN_OFF] passthrough (no action)");
                }
                return;
            }

            DispatchTrigger(keyName, "LENOVO_FN_OFF");
        }

        private static bool IsAnyModifierDown()
        {
            if ((GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0) return true;
            if ((GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0) return true;
            if ((GetAsyncKeyState(VK_MENU) & 0x8000) != 0) return true;
            if ((GetAsyncKeyState(VK_LWIN) & 0x8000) != 0) return true;
            if ((GetAsyncKeyState(VK_RWIN) & 0x8000) != 0) return true;
            return false;
        }

        private static string VkToManagedKey(uint vk)
        {
            if (vk == 0x78) return "F9";
            if (vk == 0x79) return "F10";
            if (vk == 0x7A) return "F11";
            if (vk == 0x7B) return "F12";
            return null;
        }

        private static int KeyNameToIndex(string keyName)
        {
            if (keyName == "F9") return 0;
            if (keyName == "F10") return 1;
            if (keyName == "F11") return 2;
            if (keyName == "F12") return 3;
            return -1;
        }

        public static bool ShouldDebounce(long lastTickMs, long nowTickMs, int debounceMs)
        {
            if (debounceMs <= 0) return false;
            return (nowTickMs - lastTickMs) < debounceMs;
        }

        private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && _activeInstance != null)
            {
                HotkeyEngine self = _activeInstance;
                int msg = wParam.ToInt32();
                bool isDown = (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN);
                bool isUp = (msg == WM_KEYUP || msg == WM_SYSKEYUP);

                if (isDown || isUp)
                {
                    KBDLLHOOKSTRUCT kb = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));

                    // Never touch our own injected keys or any injected keystrokes
                    if (kb.dwExtraInfo == (UIntPtr)ActionRunner.OwnInjectedTag || (kb.flags & LLKHF_INJECTED) != 0)
                    {
                        return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
                    }

                    string keyName = VkToManagedKey(kb.vkCode);
                    if (keyName != null)
                    {
                        int vk = (int)kb.vkCode;

                        // If we previously swallowed the down event, ALWAYS swallow the matching up event
                        // (crucial for F10 WM_SYSKEYUP so the foreground window menu bar doesn't activate).
                        if (isUp && self._keyDown[vk])
                        {
                            self._keyDown[vk] = false;
                            return (IntPtr)1;
                        }

                        AppConfig cfg = self._config;
                        if (self._paused || !cfg.Enabled || !cfg.InterceptStandardFKeys)
                        {
                            return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
                        }

                        KeyBinding b = cfg.GetBinding(keyName);
                        if (b == null || string.IsNullOrEmpty(b.Action) ||
                            b.Action == "passthrough" || b.Action == "none")
                        {
                            return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
                        }

                        if (isDown)
                        {
                            // Auto-repeat while held down: swallow silently without re-firing
                            if (self._keyDown[vk])
                            {
                                return (IntPtr)1;
                            }

                            if (b.PassModifiers && IsAnyModifierDown())
                            {
                                return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
                            }

                            self._keyDown[vk] = true;
                            self.DispatchTrigger(keyName, "LL_HOOK");
                            return (IntPtr)1;
                        }
                    }
                }
            }
            return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        public void DispatchTrigger(string keyName, string source)
        {
            int idx = KeyNameToIndex(keyName);
            if (idx < 0) return;

            AppConfig cfg = _config;
            KeyBinding b = cfg.GetBinding(keyName);
            if (b == null) return;

            long now = _clock.ElapsedMilliseconds;
            lock (_debounceLock)
            {
                if (ShouldDebounce(_lastTriggerTick[idx], now, cfg.DebounceMs))
                {
                    if (_log != null && cfg.LogTriggers)
                    {
                        _log(string.Format("{0} [{1}] debounced ({2}ms < {3}ms)",
                            keyName, source, now - _lastTriggerTick[idx], cfg.DebounceMs));
                    }
                    return;
                }
                _lastTriggerTick[idx] = now;
            }

            if (_log != null && cfg.LogTriggers)
            {
                _log(string.Format("{0} [{1}] -> {2} ({3})", keyName, source, b.Action, b.Target ?? ""));
            }

            KeyBinding snapshot = b;
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                ActionRunner.Execute(snapshot, _log, _notify);
            });
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (_hookHandle != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookHandle);
                _hookHandle = IntPtr.Zero;
            }
            _activeInstance = null;

            for (int i = 0; i < _waitRegs.Length; i++)
            {
                if (_waitRegs[i] != null)
                {
                    _waitRegs[i].Unregister(null);
                    _waitRegs[i] = null;
                }
            }
            for (int i = 0; i < _events.Length; i++)
            {
                if (_events[i] != null)
                {
                    _events[i].Close();
                    _events[i] = null;
                }
            }
        }
    }
}
