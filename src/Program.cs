using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace FKeyHub
{
    static class Program
    {
        private const string SingleInstanceMutexName = "Local\\FKeyHub_SingleInstance";

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        [STAThread]
        static int Main(string[] args)
        {
            // Fast trigger client mode: FKeyHub.exe --trigger F9
            if (args != null && args.Length >= 2 &&
                args[0].Equals("--trigger", StringComparison.OrdinalIgnoreCase))
            {
                return TriggerClient(args[1]);
            }

            // Built-in assertion self-test mode
            if (args != null && args.Length >= 1 &&
                args[0].Equals("--self-test", StringComparison.OrdinalIgnoreCase))
            {
                return RunSelfTest();
            }

            // Early boot guard mode: pre-suppress NCSI captive-portal browser popup (runs as SYSTEM AtStartup)
            if (args != null && args.Length >= 1 &&
                args[0].Equals("--boot-guard", StringComparison.OrdinalIgnoreCase))
            {
                SetCaptivePortalProbeSuppressed(true);
                return 0;
            }

            // Helper mode: launch a GUI app with explorer's unelevated token
            if (args != null && args.Length >= 2 &&
                args[0].Equals("--run-unelevated", StringComparison.OrdinalIgnoreCase))
            {
                string targetExe = args[1];
                StringBuilder sb = new StringBuilder();
                for (int i = 2; i < args.Length; i++)
                {
                    if (sb.Length > 0) sb.Append(' ');
                    string a = args[i] ?? "";
                    if (a.IndexOf(' ') >= 0 && !(a.StartsWith("\"") && a.EndsWith("\"")))
                    {
                        sb.Append('"').Append(a).Append('"');
                    }
                    else
                    {
                        sb.Append(a);
                    }
                }
                return ActionRunner.WaitAndLaunchUnelevated(targetExe, sb.ToString(), 5000, null) ? 0 : 1;
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, SingleInstanceMutexName, out createdNew))
            {
                if (!createdNew)
                {
                    return 0;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new HubContext());
            }
            return 0;
        }

        public static void SetCaptivePortalProbeSuppressed(bool suppress)
        {
            try
            {
                const string ncsiPolPath = @"SOFTWARE\Policies\Microsoft\Windows\NetworkConnectivityStatusIndicator";
                const string nlaIntPath = @"SYSTEM\CurrentControlSet\Services\NlaSvc\Parameters\Internet";

                if (suppress)
                {
                    using (RegistryKey pol = Registry.LocalMachine.CreateSubKey(ncsiPolPath))
                    {
                        if (pol != null)
                        {
                            pol.SetValue("FKeyHubTempSuppress", 1, RegistryValueKind.DWord);
                            pol.SetValue("NoActiveProbe", 1, RegistryValueKind.DWord);
                        }
                    }
                }
                else
                {
                    using (RegistryKey pol = Registry.LocalMachine.OpenSubKey(ncsiPolPath, true))
                    {
                        if (pol != null && pol.GetValue("FKeyHubTempSuppress") != null)
                        {
                            pol.DeleteValue("NoActiveProbe", false);
                            pol.DeleteValue("FKeyHubTempSuppress", false);
                        }
                    }
                }

                using (RegistryKey nla = Registry.LocalMachine.OpenSubKey(nlaIntPath, true))
                {
                    if (nla != null)
                    {
                        nla.SetValue("EnableActiveProbing", suppress ? 0 : 1, RegistryValueKind.DWord);
                    }
                }
            }
            catch { }
        }

        private static int TriggerClient(string rawKey)
        {
            string key = (rawKey ?? "").Trim().ToUpperInvariant();
            if (key != "F9" && key != "F10" && key != "F11" && key != "F12")
            {
                return 0;
            }
            try
            {
                using (EventWaitHandle ev = EventWaitHandle.OpenExisting("Local\\FKeyHub_Trigger_" + key))
                {
                    ev.Set();
                }
            }
            catch
            {
                // Daemon not running: exit silently without starting a background process.
            }
            return 0;
        }

        private static int RunSelfTest()
        {
            try { AttachConsole(-1); } catch { }

            try
            {
                int sz = ActionRunner.GetInputStructSize();
                if (sz != 40)
                {
                    WriteTestOut("FAIL: sizeof(INPUT)=" + sz + " (expected 40)");
                    return 1;
                }

                string[] sampleIni = new string[]
                {
                    "[General]",
                    "enabled = 1",
                    "debounce_ms = 250",
                    "[F9]",
                    "action = keys",
                    "target = Win+N",
                    "pass_modifiers = 1",
                    "[F10]",
                    "action = run",
                    "target = C:\\test\\run.bat",
                    "hidden = 1"
                };
                AppConfig cfg = AppConfig.ParseLines(sampleIni);
                if (!cfg.Enabled || cfg.DebounceMs != 250)
                {
                    WriteTestOut("FAIL: General config parse mismatch");
                    return 2;
                }
                KeyBinding f9 = cfg.GetBinding("F9");
                if (f9 == null || f9.Action != "keys" || f9.Target != "Win+N" || !f9.PassModifiers)
                {
                    WriteTestOut("FAIL: F9 binding parse mismatch");
                    return 3;
                }
                KeyBinding f10 = cfg.GetBinding("F10");
                if (f10 == null || f10.Action != "run" || !f10.Hidden)
                {
                    WriteTestOut("FAIL: F10 binding parse mismatch");
                    return 4;
                }

                List<ushort> mods;
                ushort mainVk;
                bool ext;
                if (!ActionRunner.TryParseKeyCombo("Win+N", out mods, out mainVk, out ext) ||
                    mods.Count != 1 || mods[0] != 0x5B || mainVk != 0x4E)
                {
                    WriteTestOut("FAIL: TryParseKeyCombo(Win+N) mismatch");
                    return 5;
                }

                if (!HotkeyEngine.ShouldDebounce(1000, 1050, 250) ||
                    HotkeyEngine.ShouldDebounce(1000, 1300, 250))
                {
                    WriteTestOut("FAIL: ShouldDebounce logic mismatch");
                    return 6;
                }

                if (!cfg.AutoWiredCampus)
                {
                    WriteTestOut("FAIL: AutoWiredCampus default should be true");
                    return 7;
                }
                AppConfig offCfg = AppConfig.ParseLines(new string[] { "[General]", "auto_wired_campus = 0" });
                if (offCfg.AutoWiredCampus)
                {
                    WriteTestOut("FAIL: auto_wired_campus=0 should parse false");
                    return 8;
                }

                if (!WiredWatcher.IsExcludedAdapter("Apple Mobile Device Ethernet", "以太网 2") ||
                    !WiredWatcher.IsExcludedAdapter("Bluetooth Device (Personal Area Network)", "蓝牙网络连接") ||
                    !WiredWatcher.IsExcludedAdapter("sing-tun Tunnel", "sing-tun") ||
                    WiredWatcher.IsExcludedAdapter("Surface Ethernet Adapter", "以太网 3") ||
                    WiredWatcher.IsExcludedAdapter("ASIX USB to Gigabit Ethernet Family Adapter", "以太网 4"))
                {
                    WriteTestOut("FAIL: WiredWatcher.IsExcludedAdapter mismatch");
                    return 9;
                }

                WriteTestOut("SELF_TEST_OK sizeof(INPUT)=40");
                return 0;
            }
            catch (Exception ex)
            {
                WriteTestOut("FAIL: " + ex.Message);
                return 9;
            }
        }

        private static void WriteTestOut(string msg)
        {
            string line = msg + Environment.NewLine;
            try
            {
                Console.Write(line);
            }
            catch { }
            try
            {
                string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "selftest.log");
                File.WriteAllText(logPath, line, new UTF8Encoding(false));
            }
            catch { }
        }
    }

    internal sealed class HubContext : ApplicationContext
    {
        private const string TaskName = "FKeyHub";
        private readonly string _baseDir;
        private readonly string _configPath;
        private readonly string _logPath;
        private readonly object _logLock = new object();

        private readonly NotifyIcon _trayIcon;
        private readonly Icon _iconHandle;
        private readonly ToolStripMenuItem _statusItem;
        private readonly ToolStripMenuItem _pauseItem;
        private readonly ToolStripMenuItem _autostartItem;

        private readonly HotkeyEngine _engine;
        private readonly WiredWatcher _wiredWatcher;
        private readonly FileSystemWatcher _watcher;
        private readonly System.Threading.Timer _reloadTimer;
        private bool _exiting;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public HubContext()
        {
            _baseDir = AppDomain.CurrentDomain.BaseDirectory;
            _configPath = Path.Combine(_baseDir, "config.ini");
            _logPath = Path.Combine(_baseDir, "fkeyhub.log");

            bool elevated = ActionRunner.IsProcessElevated();
            WriteLog(string.Format("FKeyHub started (x64, pid={0}, elevated={1}, config={2})",
                Process.GetCurrentProcess().Id, elevated, _configPath));

            AppConfig initialCfg = SafeLoadConfig();
            _engine = new HotkeyEngine(initialCfg, WriteLog, ShowBalloon);
            _engine.Start();
            _wiredWatcher = new WiredWatcher(initialCfg, WriteLog);
            _wiredWatcher.Start();

            SystemEvents.SessionEnding += OnSessionEnding;

            // Launch boot Wi-Fi watchdog directly with CREATE_NO_WINDOW (zero console flash)
            string watchdogPath = Path.Combine(_baseDir, "boot_wifi_watchdog.ps1");
            ThreadPool.QueueUserWorkItem(delegate(object unused)
            {
                try
                {
                    Thread.Sleep(1500);
                    if (_exiting || !File.Exists(watchdogPath)) return;
                    ProcessStartInfo psi = new ProcessStartInfo("powershell.exe",
                        "-NoProfile -ExecutionPolicy Bypass -File \"" + watchdogPath + "\"");
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                    psi.WorkingDirectory = _baseDir;
                    using (Process p = Process.Start(psi)) { }
                    WriteLog("Launched boot_wifi_watchdog.ps1 (CreateNoWindow)");
                }
                catch (Exception ex)
                {
                    WriteLog("ERROR launching boot_wifi_watchdog.ps1: " + ex.Message);
                }
            });

            // Build tray menu
            ContextMenuStrip menu = new ContextMenuStrip();

            _statusItem = new ToolStripMenuItem(
                elevated ? "FKeyHub 运行中 [管理员]" : "FKeyHub 运行中 [标准权限]");
            _statusItem.Enabled = false;
            menu.Items.Add(_statusItem);

            _pauseItem = new ToolStripMenuItem("暂停接管 F9–F12");
            _pauseItem.CheckOnClick = true;
            _pauseItem.Click += OnTogglePause;
            menu.Items.Add(_pauseItem);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem editCfgItem = new ToolStripMenuItem("编辑配置文件 (config.ini)");
            editCfgItem.Click += OnEditConfig;
            menu.Items.Add(editCfgItem);

            ToolStripMenuItem reloadItem = new ToolStripMenuItem("立即重载配置");
            reloadItem.Click += delegate(object s, EventArgs e) { ReloadConfig("manual"); };
            menu.Items.Add(reloadItem);

            ToolStripMenuItem logItem = new ToolStripMenuItem("查看运行日志 (fkeyhub.log)");
            logItem.Click += OnOpenLog;
            menu.Items.Add(logItem);

            menu.Items.Add(new ToolStripSeparator());

            _autostartItem = new ToolStripMenuItem("开机自动启动");
            _autostartItem.Click += OnToggleAutostart;
            menu.Items.Add(_autostartItem);

            ToolStripMenuItem exitItem = new ToolStripMenuItem("退出 FKeyHub");
            exitItem.Click += OnExit;
            menu.Items.Add(exitItem);

            menu.Opening += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                _autostartItem.Checked = IsAutostartEnabled();
                UpdateStatusLabel();
            };

            _iconHandle = BuildTrayIcon();
            _trayIcon = new NotifyIcon();
            _trayIcon.Icon = _iconHandle;
            _trayIcon.Text = elevated ? "FKeyHub (管理员)" : "FKeyHub";
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += OnEditConfig;

            // Watch config.ini for hot reload with 150ms debounce
            _reloadTimer = new System.Threading.Timer(
                delegate(object state) { ReloadConfig("hot-reload"); },
                null,
                Timeout.Infinite,
                Timeout.Infinite);

            _watcher = new FileSystemWatcher(_baseDir, "config.ini");
            _watcher.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName;
            FileSystemEventHandler onChanged = delegate(object s, FileSystemEventArgs e)
            {
                _reloadTimer.Change(150, Timeout.Infinite);
            };
            RenamedEventHandler onRenamed = delegate(object s, RenamedEventArgs e)
            {
                _reloadTimer.Change(150, Timeout.Infinite);
            };
            _watcher.Changed += onChanged;
            _watcher.Created += onChanged;
            _watcher.Renamed += onRenamed;
            _watcher.EnableRaisingEvents = true;

            _autostartItem.Checked = IsAutostartEnabled();
        }

        private Icon BuildTrayIcon()
        {
            using (Bitmap bmp = new Bitmap(16, 16))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (Brush bg = new SolidBrush(Color.FromArgb(34, 34, 38)))
                {
                    g.FillRectangle(bg, 1, 1, 14, 14);
                }
                using (Pen border = new Pen(Color.FromArgb(90, 90, 98), 1f))
                {
                    g.DrawRectangle(border, 1, 1, 13, 13);
                }
                using (Font f = new Font("Segoe UI", 8.5f, FontStyle.Bold))
                using (Brush fg = new SolidBrush(Color.White))
                {
                    g.DrawString("F", f, fg, 2.0f, 0.5f);
                }
                using (Brush redDot = new SolidBrush(Color.FromArgb(228, 36, 40)))
                {
                    g.FillEllipse(redDot, 10, 10, 4, 4);
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon tmp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)tmp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        private AppConfig SafeLoadConfig()
        {
            try
            {
                if (File.Exists(_configPath))
                {
                    return AppConfig.Load(_configPath);
                }
                WriteLog("WARN: config.ini not found at " + _configPath);
            }
            catch (Exception ex)
            {
                WriteLog("ERROR loading config.ini: " + ex.Message);
            }
            return new AppConfig();
        }

        private void ReloadConfig(string reason)
        {
            if (_exiting) return;
            try
            {
                AppConfig cfg = AppConfig.Load(_configPath);
                _engine.UpdateConfig(cfg);
                _wiredWatcher.UpdateConfig(cfg);
                WriteLog(string.Format("Config {0}: enabled={1} debounce={2}ms keys={3} autoWired={4}",
                    reason, cfg.Enabled, cfg.DebounceMs, cfg.Bindings.Count, cfg.AutoWiredCampus));
                if (reason == "manual")
                {
                    ShowBalloon("FKeyHub", "配置已重载（" + cfg.Bindings.Count + " 个键位）");
                }
            }
            catch (Exception ex)
            {
                WriteLog("ERROR reloading config (" + reason + "): " + ex.Message);
            }
        }

        private void UpdateStatusLabel()
        {
            bool elevated = ActionRunner.IsProcessElevated();
            string priv = elevated ? "管理员" : "标准权限";
            if (_engine.Paused)
            {
                _statusItem.Text = "FKeyHub 已暂停 [" + priv + "]";
                _trayIcon.Text = "FKeyHub (已暂停)";
            }
            else
            {
                _statusItem.Text = "FKeyHub 运行中 [" + priv + "]";
                _trayIcon.Text = elevated ? "FKeyHub (管理员)" : "FKeyHub";
            }
        }

        private void OnTogglePause(object sender, EventArgs e)
        {
            _engine.Paused = _pauseItem.Checked;
            _wiredWatcher.Paused = _pauseItem.Checked;
            UpdateStatusLabel();
            WriteLog("Paused = " + _engine.Paused);
        }

        private void OnEditConfig(object sender, EventArgs e)
        {
            KeyBinding kb = new KeyBinding();
            kb.KeyName = "TRAY";
            kb.Action = "run";
            kb.Target = "notepad.exe";
            kb.Args = "\"" + _configPath + "\"";
            ActionRunner.ExecuteRun(kb, WriteLog);
        }

        private void OnOpenLog(object sender, EventArgs e)
        {
            if (!File.Exists(_logPath))
            {
                WriteLog("Log file created.");
            }
            KeyBinding kb = new KeyBinding();
            kb.KeyName = "TRAY";
            kb.Action = "run";
            kb.Target = "notepad.exe";
            kb.Args = "\"" + _logPath + "\"";
            ActionRunner.ExecuteRun(kb, WriteLog);
        }

        private bool IsAutostartEnabled()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("schtasks.exe",
                    "/Query /TN \"" + TaskName + "\" /FO LIST /V");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    string outText = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(3000);
                    if (p.ExitCode == 0)
                    {
                        if (outText.IndexOf("Disabled", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            outText.IndexOf("已禁用", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return false;
                        }
                        return true;
                    }
                }
            }
            catch { }

            // Fallback check: HKCU Run key
            try
            {
                using (Microsoft.Win32.RegistryKey rk =
                    Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                        "Software\\Microsoft\\Windows\\CurrentVersion\\Run", false))
                {
                    if (rk != null && rk.GetValue("FKeyHub") != null) return true;
                }
            }
            catch { }
            return false;
        }

        private void OnToggleAutostart(object sender, EventArgs e)
        {
            bool targetEnable = !IsAutostartEnabled();
            string flag = targetEnable ? "/ENABLE" : "/DISABLE";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("schtasks.exe",
                    "/Change /TN \"" + TaskName + "\" " + flag);
                if (ActionRunner.IsProcessElevated())
                {
                    psi.UseShellExecute = false;
                    psi.CreateNoWindow = true;
                }
                else
                {
                    psi.UseShellExecute = true;
                    psi.Verb = "runas";
                    psi.WindowStyle = ProcessWindowStyle.Hidden;
                }
                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit(5000);
                    if (p.ExitCode == 0)
                    {
                        _autostartItem.Checked = targetEnable;
                        WriteLog("Autostart task set to " + (targetEnable ? "ENABLED" : "DISABLED"));
                        ShowBalloon("FKeyHub", targetEnable ? "已开启开机自启" : "已关闭开机自启");
                        return;
                    }
                    WriteLog("WARN: schtasks /Change exit=" + p.ExitCode);
                }
            }
            catch (Exception ex)
            {
                WriteLog("ERROR toggling autostart: " + ex.Message);
            }
            _autostartItem.Checked = IsAutostartEnabled();
            ShowBalloon("FKeyHub", "切换开机自启失败，请确认计划任务存在或允许管理员授权");
        }

        private void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            Program.SetCaptivePortalProbeSuppressed(true);
            WriteLog("SessionEnding (" + e.Reason + "): pre-suppressed NCSI active probing for next boot.");
        }

        private void OnExit(object sender, EventArgs e)
        {
            _exiting = true;
            WriteLog("FKeyHub exiting by user menu.");
            try { SystemEvents.SessionEnding -= OnSessionEnding; } catch { }
            try { _reloadTimer.Dispose(); } catch { }
            try { _watcher.Dispose(); } catch { }
            try { _wiredWatcher.Dispose(); } catch { }
            try { _engine.Dispose(); } catch { }
            try
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            catch { }
            try { _iconHandle.Dispose(); } catch { }
            Application.Exit();
        }

        private void ShowBalloon(string title, string text)
        {
            if (_exiting || _trayIcon == null) return;
            try
            {
                _trayIcon.ShowBalloonTip(2000, title, text, ToolTipIcon.Info);
            }
            catch { }
        }

        private void WriteLog(string msg)
        {
            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + msg + Environment.NewLine;
            lock (_logLock)
            {
                try
                {
                    File.AppendAllText(_logPath, line, new UTF8Encoding(false));
                }
                catch { }
            }
        }
    }
}
