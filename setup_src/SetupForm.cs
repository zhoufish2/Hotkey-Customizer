using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

namespace FKeyHubSetup
{
    internal sealed class BackgroundCanvasPanel : Panel
    {
        private Image _bgImage;

        public BackgroundCanvasPanel()
        {
            this.DoubleBuffered = true;
            this.ResizeRedraw = true;
            this.SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
        }

        public void SetCustomImage(Image img)
        {
            Image old = _bgImage;
            _bgImage = img;
            if (old != null)
            {
                try { old.Dispose(); } catch { }
            }
            this.Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _bgImage != null)
            {
                try { _bgImage.Dispose(); } catch { }
                _bgImage = null;
            }
            base.Dispose(disposing);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            int w = this.ClientSize.Width;
            int h = this.ClientSize.Height;
            if (w <= 0 || h <= 0) return;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;

            if (_bgImage != null)
            {
                float scale = Math.Max((float)w / _bgImage.Width, (float)h / _bgImage.Height);
                float dw = _bgImage.Width * scale;
                float dh = _bgImage.Height * scale;
                float dx = (w - dw) * 0.5f;
                float dy = (h - dh) * 0.5f;
                g.DrawImage(_bgImage, dx, dy, dw, dh);

                // Soft dark scrim so foreground cards and white header text stay legible on any wallpaper
                using (LinearGradientBrush scrim = new LinearGradientBrush(
                    new Rectangle(0, 0, w, h),
                    Color.FromArgb(128, 12, 18, 32),
                    Color.FromArgb(148, 15, 23, 42),
                    LinearGradientMode.Vertical))
                {
                    g.FillRectangle(scrim, 0, 0, w, h);
                }
                return;
            }

            // Default built-in procedural backdrop (deep midnight -> slate -> indigo)
            using (LinearGradientBrush bg = new LinearGradientBrush(
                new Rectangle(0, 0, w, h),
                Color.FromArgb(15, 23, 42),
                Color.FromArgb(23, 37, 84),
                35f))
            {
                ColorBlend cb = new ColorBlend(3);
                cb.Colors = new Color[]
                {
                    Color.FromArgb(15, 23, 42),
                    Color.FromArgb(28, 41, 66),
                    Color.FromArgb(20, 32, 68)
                };
                cb.Positions = new float[] { 0f, 0.52f, 1f };
                bg.InterpolationColors = cb;
                g.FillRectangle(bg, 0, 0, w, h);
            }

            // Ambient cyan glow (top-left)
            DrawGlow(g, new RectangleF(-w * 0.12f, -h * 0.25f, w * 0.65f, h * 0.85f),
                Color.FromArgb(62, 56, 189, 248));

            // Ambient crimson glow (bottom-right)
            DrawGlow(g, new RectangleF(w * 0.52f, h * 0.42f, w * 0.62f, h * 0.78f),
                Color.FromArgb(46, 228, 36, 40));

            // Subtle architectural diagonal grid lines
            int step = Math.Max(48, Math.Min(96, w / 22));
            using (Pen gridPen = new Pen(Color.FromArgb(14, 255, 255, 255), 1f))
            {
                for (int x = -h; x < w + h; x += step)
                {
                    g.DrawLine(gridPen, x, 0, x + h * 0.55f, h);
                }
            }
        }

        private static void DrawGlow(Graphics g, RectangleF bounds, Color centerColor)
        {
            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddEllipse(bounds);
                using (PathGradientBrush pgb = new PathGradientBrush(path))
                {
                    pgb.CenterColor = centerColor;
                    pgb.SurroundColors = new Color[] { Color.FromArgb(0, centerColor.R, centerColor.G, centerColor.B) };
                    g.FillPath(pgb, path);
                }
            }
        }
    }

    internal sealed class TabPillButton : Button
    {
        public bool IsActive;

        public TabPillButton()
        {
            this.FlatStyle = FlatStyle.Flat;
            this.FlatAppearance.BorderSize = 0;
            this.Cursor = Cursors.Hand;
            this.DoubleBuffered = true;
            this.TabStop = true;
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            Graphics g = pevent.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = this.ClientRectangle;

            Color bg;
            Color fg;
            if (IsActive)
            {
                bg = Color.FromArgb(248, 250, 252);
                fg = Color.FromArgb(15, 23, 42);
            }
            else if (this.ClientRectangle.Contains(this.PointToClient(Cursor.Position)))
            {
                bg = Color.FromArgb(220, 44, 58, 86);
                fg = Color.White;
            }
            else
            {
                bg = Color.FromArgb(196, 26, 36, 56);
                fg = Color.FromArgb(226, 232, 240);
            }

            using (SolidBrush br = new SolidBrush(bg))
            {
                g.FillRectangle(br, r);
            }

            if (IsActive)
            {
                int barH = Math.Max(3, r.Height / 12);
                using (SolidBrush accent = new SolidBrush(Color.FromArgb(228, 36, 40)))
                {
                    g.FillRectangle(accent, 0, r.Height - barH, r.Width, barH);
                }
            }
            else
            {
                using (Pen sep = new Pen(Color.FromArgb(60, 255, 255, 255), 1f))
                {
                    g.DrawLine(sep, 0, r.Height - 1, r.Width, r.Height - 1);
                }
            }

            TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            Font f = IsActive
                ? new Font(this.Font, FontStyle.Bold)
                : this.Font;
            try
            {
                TextRenderer.DrawText(g, this.Text, f, r, fg, flags);
            }
            finally
            {
                if (IsActive) f.Dispose();
            }
        }
    }

    public sealed class SetupForm : Form
    {
        private sealed class ModeOption
        {
            public string Value;
            public string Label;
            public ModeOption(string v, string l) { Value = v; Label = l; }
            public override string ToString() { return Label; }
        }

        private sealed class KeyTabControls
        {
            public string KeyName;
            public Panel Page;
            public ComboBox ModeCombo;
            public Control KeysPanel;
            public TextBox KeysText;
            public Control RunPanel;
            public TextBox RunTargetText;
            public TextBox RunArgsText;
            public CheckBox RunHiddenCheck;
            public CheckBox RunElevatedCheck;
            public Control RotatePanel;
            public ComboBox RotateCombo;
            public Control TextPanel;
            public TextBox PlainText;
            public Control CampusHintPanel;
            public CheckBox PassModCheck;
        }

        private static readonly ModeOption[] AllModes = new ModeOption[]
        {
            new ModeOption("campus_toggle", "校园网 ⇄ 手机热点 双向切换与自动认证"),
            new ModeOption("win_a", "打开 Windows 11 快速设置面板 (Win+A)"),
            new ModeOption("win_n", "打开 Windows 通知中心 (Win+N)"),
            new ModeOption("rotate_display", "屏幕方向旋转循环 (rotate_display)"),
            new ModeOption("run", "启动程序 / 脚本 / 网址 (run)"),
            new ModeOption("keys", "发送自定义快捷键组合 (keys)"),
            new ModeOption("text", "输入固定文本 (text)"),
            new ModeOption("disable", "屏蔽该按键 (disable)"),
            new ModeOption("passthrough", "不接管 / 恢复系统默认 (passthrough)")
        };

        private float _dpiScale = 1.0f;
        private Icon _appIcon;

        private BackgroundCanvasPanel _canvas;
        private TableLayoutPanel _shell;
        private Panel _contentCard;

        private TextBox _installDirText;
        private Label _envLabel;
        private TabPillButton[] _tabButtons;
        private Panel[] _tabPages;
        private int _activeTabIndex;
        private KeyTabControls[] _keyTabs;

        private string _customBgSourcePath = "";

        // Shared campus/hotspot controls placed directly inside the F10 tab
        private GroupBox _campusGroup;
        private TextBox _campusSsidText;
        private TextBox _hotspotSsidText;
        private TextBox _userIdText;
        private TextBox _passwdText;
        private CheckBox _showPwdCheck;
        private TextBox _portalHostText;
        private TextBox _portalIpText;
        private TextBox _acNameText;
        private TextBox _nasIpText;
        private CheckBox _suppressPopupCheck;

        // General & network automation tab controls
        private CheckBox _autostartCheck;
        private CheckBox _vendorHotkeyModeCheck;
        private CheckBox _autoWiredCheck;
        private CheckBox _bootWatchdogCheck;
        private NumericUpDown _bootWaitNum;
        private NumericUpDown _debounceNum;
        private CheckBox _logTriggersCheck;

        private SetupBundle _bundle;

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        [STAThread]
        public static int Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }

            if (args != null && args.Length >= 1)
            {
                if (args[0].Equals("--self-test", StringComparison.OrdinalIgnoreCase))
                {
                    return RunSelfTest();
                }
                if (args[0].Equals("--render-preview", StringComparison.OrdinalIgnoreCase) && args.Length >= 2)
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    return RenderPreview(args[1]);
                }
                if (args[0].Equals("--apply-elevated", StringComparison.OrdinalIgnoreCase) && args.Length >= 2)
                {
                    return RunApplyElevated(args[1]);
                }
                if (args[0].Equals("--uninstall-elevated", StringComparison.OrdinalIgnoreCase) && args.Length >= 2)
                {
                    bool del = false;
                    for (int i = 2; i < args.Length; i++)
                    {
                        if (args[i].Equals("--delete-files", StringComparison.OrdinalIgnoreCase)) del = true;
                    }
                    return RunUninstallElevated(args[1], del);
                }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm(false));
            return 0;
        }

        private int S(int px)
        {
            return (int)Math.Round(px * _dpiScale);
        }

        private static float DetectDpiScale()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    float s = g.DpiX / 96f;
                    if (s < 1.0f) return 1.0f;
                    if (s > 3.0f) return 3.0f;
                    return s;
                }
            }
            catch
            {
                return 1.0f;
            }
        }

        private static bool IsAdmin()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch { return false; }
        }

        private static int RunApplyElevated(string bundlePath)
        {
            string logPath = bundlePath + ".log";
            StringBuilder sb = new StringBuilder();
            Action<string> log = delegate(string m)
            {
                sb.AppendLine("[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + m);
            };
            try
            {
                string json = File.ReadAllText(bundlePath, Encoding.UTF8);
                SetupBundle b = SetupBundle.FromJson(json);
                SetupInstaller.InstallElevated(b, log);
                CopyCustomBackgroundIfNeeded(b, log);
                File.WriteAllText(logPath, sb.ToString(), new UTF8Encoding(false));
                return 0;
            }
            catch (Exception ex)
            {
                log("FATAL: " + ex.ToString());
                try { File.WriteAllText(logPath, sb.ToString(), new UTF8Encoding(false)); } catch { }
                return 1;
            }
        }

        private static void CopyCustomBackgroundIfNeeded(SetupBundle b, Action<string> log)
        {
            if (b == null || b.Campus == null || string.IsNullOrEmpty(b.Campus.BackgroundImagePath)) return;
            string src = b.Campus.BackgroundImagePath;
            if (!File.Exists(src)) return;
            try
            {
                string ext = Path.GetExtension(src);
                if (string.IsNullOrEmpty(ext)) ext = ".png";
                string dst = Path.Combine(b.InstallDir, "background_custom" + ext.ToLowerInvariant());
                if (!Path.GetFullPath(src).Equals(Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(src, dst, true);
                    b.Campus.BackgroundImagePath = dst;
                    File.WriteAllText(
                        Path.Combine(b.InstallDir, "campus_config.json"),
                        b.Campus.ToJson(),
                        new UTF8Encoding(false));
                    if (log != null) log("Copied custom background -> " + dst);
                }
            }
            catch (Exception ex)
            {
                if (log != null) log("WARN copying custom background: " + ex.Message);
            }
        }

        private static int RunUninstallElevated(string installDir, bool deleteFiles)
        {
            try
            {
                SetupInstaller.UninstallElevated(installDir, deleteFiles, null);
                return 0;
            }
            catch
            {
                return 1;
            }
        }

        private static int RenderPreview(string outDir)
        {
            try
            {
                if (!Directory.Exists(outDir)) Directory.CreateDirectory(outDir);
                using (SetupForm form = new SetupForm(true))
                {
                    form.StartPosition = FormStartPosition.Manual;
                    form.Location = new Point(-10000, -10000);
                    form.Show();
                    Application.DoEvents();

                    // 1. Standard DPI-scaled size: F9, F10, General
                    form.Size = new Size(form.S(960), form.S(780));
                    form.LayoutShell();
                    form.SelectTab(0);
                    SaveFormSnapshot(form, Path.Combine(outDir, "std_f9.png"));
                    form.SelectTab(1);
                    SaveFormSnapshot(form, Path.Combine(outDir, "std_f10.png"));
                    form.SelectTab(4);
                    SaveFormSnapshot(form, Path.Combine(outDir, "std_general.png"));

                    // 2. Maximized 2240x1400 high-DPI screenshot emulation
                    form.Size = new Size(2240, 1400);
                    form.LayoutShell();
                    form.SelectTab(0);
                    SaveFormSnapshot(form, Path.Combine(outDir, "wide_f9.png"));
                    form.SelectTab(1);
                    SaveFormSnapshot(form, Path.Combine(outDir, "wide_f10.png"));

                    form.Close();
                }
                return 0;
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(Path.Combine(outDir, "preview_err.txt"), ex.ToString(), new UTF8Encoding(false)); } catch { }
                return 1;
            }
        }

        private static void SaveFormSnapshot(SetupForm f, string path)
        {
            f.PerformLayout();
            Application.DoEvents();
            f.Refresh();
            using (Bitmap bmp = new Bitmap(f.ClientSize.Width, f.ClientSize.Height))
            {
                f._canvasDrawTo(bmp);
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        private void _canvasDrawTo(Bitmap bmp)
        {
            _canvas.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
        }

        private static int RunSelfTest()
        {
            try { AttachConsole(-1); } catch { }
            string tmpDir = Path.Combine(Path.GetTempPath(), "fkeyhub_setup_test_" + Guid.NewGuid().ToString("N"));
            StringBuilder report = new StringBuilder();
            int exitCode = 0;
            try
            {
                Directory.CreateDirectory(tmpDir);

                for (int i = 0; i < SetupInstaller.EmbeddedResources.Length; i++)
                {
                    string name = SetupInstaller.EmbeddedResources[i];
                    bool isPs1 = name.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase);
                    string dest = Path.Combine(tmpDir, name);
                    SetupInstaller.ExtractEmbeddedResource(name, dest, isPs1);
                    FileInfo fi = new FileInfo(dest);
                    if (!fi.Exists || fi.Length < 100)
                    {
                        throw new Exception("Extracted resource invalid: " + name);
                    }
                    if (isPs1)
                    {
                        byte[] head = File.ReadAllBytes(dest);
                        if (head.Length < 3 || head[0] != 0xEF || head[1] != 0xBB || head[2] != 0xBF)
                        {
                            throw new Exception("Missing UTF-8 BOM in " + name);
                        }
                    }
                }

                string psCheck =
                    "$errs = 0\r\n" +
                    "foreach ($f in @('" + tmpDir.Replace("'", "''") + "\\campus_connect.ps1','" + tmpDir.Replace("'", "''") + "\\boot_wifi_watchdog.ps1')) {\r\n" +
                    "  $t=$null; $e=$null; [void][System.Management.Automation.Language.Parser]::ParseFile($f,[ref]$t,[ref]$e); $errs += $e.Count\r\n" +
                    "}\r\n" +
                    "exit $errs\r\n";
                string psFile = Path.Combine(tmpDir, "ast.ps1");
                File.WriteAllText(psFile, psCheck, new UTF8Encoding(true));
                int parseErrs = SetupInstaller.RunProcessWait("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + psFile + "\"", 15000);
                if (parseErrs != 0)
                {
                    throw new Exception("PowerShell AST check failed, errors=" + parseErrs);
                }

                string sampleSecret = "Test_Pw#123";
                string enc = CampusConfig.EncryptPasswordLocalMachine(sampleSecret);
                string dec = CampusConfig.TryDecryptPasswordLocalMachine(enc);
                if (dec != sampleSecret)
                {
                    throw new Exception("DPAPI password round-trip mismatch");
                }

                SetupBundle b = SetupBundle.DetectEnvironmentDefaults();
                b.Campus.UserId = "demo_user";
                b.Campus.PasswordDpapiBase64 = enc;
                b.Campus.BackgroundImagePath = @"C:\test\bg.png";
                string ini = b.BuildConfigIniText(tmpDir);
                if (ini.IndexOf("[F9]") < 0 || ini.IndexOf("[F10]") < 0 || ini.IndexOf("[F11]") < 0 ||
                    ini.IndexOf("[F12]") < 0 || ini.IndexOf("campus_connect.ps1") < 0 ||
                    ini.IndexOf("auto_wired_campus = 1") < 0)
                {
                    throw new Exception("Generated config.ini missing expected sections/keys");
                }
                SetupBundle round = SetupBundle.FromJson(b.ToJson());
                if (round.Campus.UserId != "demo_user" || round.Campus.BackgroundImagePath != @"C:\test\bg.png" || round.Keys.Length != 4)
                {
                    throw new Exception("SetupBundle JSON round-trip mismatch");
                }

                using (SetupForm form = new SetupForm(true))
                {
                    if (form._tabButtons.Length != 5 || form._tabPages.Length != 5)
                    {
                        throw new Exception("Expected 5 tabs, got " + form._tabButtons.Length);
                    }
                    string[] expectTitles = new string[] { "F9 键", "F10 键", "F11 键", "F12 键", "通用与网络自动化" };
                    for (int i = 0; i < expectTitles.Length; i++)
                    {
                        if (form._tabButtons[i].Text != expectTitles[i])
                        {
                            throw new Exception("Tab " + i + " title mismatch: " + form._tabButtons[i].Text);
                        }
                    }
                }

                report.AppendLine("SETUP_SELF_TEST_OK resources=4 ps_parse_errors=0 tabs=5");
            }
            catch (Exception ex)
            {
                report.AppendLine("SETUP_SELF_TEST_FAIL: " + ex.Message);
                exitCode = 1;
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }

            string outText = report.ToString();
            try { Console.Write(outText); } catch { }
            try
            {
                string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "setup_selftest.log");
                File.WriteAllText(logPath, outText, new UTF8Encoding(false));
            }
            catch { }
            return exitCode;
        }

        public SetupForm(bool selfTestMode)
        {
            _dpiScale = DetectDpiScale();
            _bundle = SetupBundle.DetectEnvironmentDefaults();
            InitializeUi();
            ApplyBundleToUi(_bundle);
            TryLoadStartupBackground(_bundle);
            SelectTab(0);
            LayoutShell();
            if (selfTestMode)
            {
                this.Opacity = 0;
                this.ShowInTaskbar = false;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _appIcon != null)
            {
                try { _appIcon.Dispose(); } catch { }
                _appIcon = null;
            }
            base.Dispose(disposing);
        }

        private Icon BuildWindowIcon()
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(24, 30, 44)))
                {
                    g.FillRectangle(bg, 2, 2, 28, 28);
                }
                using (Pen border = new Pen(Color.FromArgb(100, 116, 139), 2f))
                {
                    g.DrawRectangle(border, 2, 2, 27, 27);
                }
                using (Font f = new Font("Segoe UI", 16f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (SolidBrush fg = new SolidBrush(Color.White))
                {
                    g.DrawString("F", f, fg, 6f, 4f);
                }
                using (SolidBrush red = new SolidBrush(Color.FromArgb(228, 36, 40)))
                {
                    g.FillEllipse(red, 19, 19, 8, 8);
                }
                IntPtr h = bmp.GetHicon();
                try
                {
                    using (Icon tmp = Icon.FromHandle(h))
                    {
                        return (Icon)tmp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(h);
                }
            }
        }

        private void InitializeUi()
        {
            // Explicit pixel scaling via S() avoids WinForms double-scaling overlap at 150%/200% DPI
            this.AutoScaleMode = AutoScaleMode.None;
            this.Text = "Hotkey Customizer — 热键与网络自动化配置器";
            this.Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Size = new Size(S(960), S(780));
            this.MinimumSize = new Size(S(840), S(680));
            this.FormBorderStyle = FormBorderStyle.Sizable;
            _appIcon = BuildWindowIcon();
            this.Icon = _appIcon;

            _canvas = new BackgroundCanvasPanel();
            _canvas.Dock = DockStyle.Fill;
            _canvas.Resize += delegate(object s, EventArgs e) { LayoutShell(); };
            this.Controls.Add(_canvas);

            _shell = new TableLayoutPanel();
            _shell.ColumnCount = 1;
            _shell.RowCount = 4;
            _shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // Header card
            _shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // Tab pill bar
            _shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));// Content card
            _shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // Bottom action bar
            _shell.BackColor = Color.Transparent;
            _shell.Padding = Padding.Empty;
            _shell.Margin = Padding.Empty;
            _canvas.Controls.Add(_shell);

            // Row 0: Header card
            Control headerCard = BuildHeaderCard();
            _shell.Controls.Add(headerCard, 0, 0);

            // Row 1: 5-Tab Pill Switcher Bar
            Control tabBar = BuildTabBar();
            _shell.Controls.Add(tabBar, 0, 1);

            // Row 2: Frosted light content card hosting 5 separate pages
            _contentCard = new Panel();
            _contentCard.Dock = DockStyle.Fill;
            _contentCard.BackColor = Color.FromArgb(242, 248, 250, 252);
            _contentCard.Padding = new Padding(S(20), S(16), S(20), S(16));
            _contentCard.Margin = new Padding(0, 0, 0, S(10));

            string[] keyNames = new string[] { "F9", "F10", "F11", "F12" };
            string[] keyBadges = new string[] { "F9", "F10", "F11", "F12" };
            string[] keyHints = new string[]
            {
                "F9：可自定义为打开 Windows 快速设置、快捷键或启动程序",
                "F10（通话 / 网络键）：推荐设为校园网 ⇄ 手机热点双向切换与自动认证",
                "F11（应用 / 多窗口键）：推荐设为屏幕方向 90° 循环旋转",
                "F12：可自定义为启动常用软件、快捷键或保持系统默认"
            };

            _keyTabs = new KeyTabControls[4];
            _tabPages = new Panel[5];
            for (int i = 0; i < 4; i++)
            {
                bool isF10 = (keyNames[i] == "F10");
                _keyTabs[i] = BuildKeyTab(keyNames[i], keyBadges[i], keyHints[i], isF10);
                _tabPages[i] = _keyTabs[i].Page;
                _tabPages[i].Visible = false;
                _contentCard.Controls.Add(_tabPages[i]);
            }

            _tabPages[4] = BuildGeneralTab();
            _tabPages[4].Visible = false;
            _contentCard.Controls.Add(_tabPages[4]);

            _shell.Controls.Add(_contentCard, 0, 2);

            // Row 3: Bottom action bar
            Control bottomBar = BuildBottomBar();
            _shell.Controls.Add(bottomBar, 0, 3);
        }

        private void LayoutShell()
        {
            if (_canvas == null || _shell == null) return;
            int cw = _canvas.ClientSize.Width;
            int ch = _canvas.ClientSize.Height;
            if (cw <= 0 || ch <= 0) return;

            int padX = S(24);
            int padY = S(18);
            int maxW = S(1040);
            int maxH = S(840);
            int w = Math.Max(Math.Min(cw - padX * 2, maxW), Math.Min(cw - S(16), S(760)));
            int h = Math.Max(Math.Min(ch - padY * 2, maxH), Math.Min(ch - S(16), S(560)));
            if (w > cw) w = cw;
            if (h > ch) h = ch;
            int x = Math.Max(0, (cw - w) / 2);
            int y = Math.Max(0, (ch - h) / 2);
            _shell.Bounds = new Rectangle(x, y, w, h);
        }

        private Control BuildHeaderCard()
        {
            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.AutoSize = true;
            card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            card.BackColor = Color.FromArgb(215, 15, 23, 42);
            card.Padding = new Padding(S(18), S(14), S(18), S(14));
            card.Margin = new Padding(0, 0, 0, S(10));

            TableLayoutPanel grid = new TableLayoutPanel();
            grid.Dock = DockStyle.Top;
            grid.AutoSize = true;
            grid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            grid.ColumnCount = 1;
            grid.RowCount = 2;
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.BackColor = Color.Transparent;

            // Top sub-row: Title/Env + Background buttons
            TableLayoutPanel topRow = new TableLayoutPanel();
            topRow.Dock = DockStyle.Top;
            topRow.AutoSize = true;
            topRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            topRow.ColumnCount = 2;
            topRow.RowCount = 1;
            topRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            topRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            topRow.BackColor = Color.Transparent;
            topRow.Margin = new Padding(0, 0, 0, S(10));

            TableLayoutPanel titleStack = new TableLayoutPanel();
            titleStack.Dock = DockStyle.Fill;
            titleStack.AutoSize = true;
            titleStack.ColumnCount = 1;
            titleStack.RowCount = 2;
            titleStack.BackColor = Color.Transparent;

            Label titleLbl = new Label();
            titleLbl.Text = "Hotkey Customizer 便携配置与安装工具";
            titleLbl.Font = new Font("Microsoft YaHei UI", 12.5F, FontStyle.Bold);
            titleLbl.ForeColor = Color.White;
            titleLbl.AutoSize = true;
            titleLbl.Margin = new Padding(0, 0, 0, S(3));
            titleStack.Controls.Add(titleLbl, 0, 0);

            bool isOem = SetupBundle.IsVendorHotkeyPresent();
            _envLabel = new Label();
            _envLabel.Text = string.Format("环境探测：{0}",
                isOem ? "检测到 OEM 热键驱动" : "标准 Windows 电脑（拦截标准 F9–F12）");
            _envLabel.ForeColor = Color.FromArgb(147, 197, 253);
            _envLabel.AutoSize = true;
            _envLabel.Margin = Padding.Empty;
            titleStack.Controls.Add(_envLabel, 0, 1);
            topRow.Controls.Add(titleStack, 0, 0);

            FlowLayoutPanel bgBtns = new FlowLayoutPanel();
            bgBtns.AutoSize = true;
            bgBtns.WrapContents = false;
            bgBtns.FlowDirection = FlowDirection.LeftToRight;
            bgBtns.Anchor = AnchorStyles.Right | AnchorStyles.Top;
            bgBtns.BackColor = Color.Transparent;
            bgBtns.Margin = new Padding(S(12), S(2), 0, 0);

            Button changeBgBtn = MakeDarkGhostButton("更换背景...");
            changeBgBtn.Click += OnChooseBackground;
            bgBtns.Controls.Add(changeBgBtn);

            Button resetBgBtn = MakeDarkGhostButton("默认背景");
            resetBgBtn.Margin = new Padding(S(6), 0, 0, 0);
            resetBgBtn.Click += OnResetBackground;
            bgBtns.Controls.Add(resetBgBtn);

            topRow.Controls.Add(bgBtns, 1, 0);
            grid.Controls.Add(topRow, 0, 0);

            // Second sub-row: Install dir label + expanding textbox + browse + load existing
            TableLayoutPanel dirRow = new TableLayoutPanel();
            dirRow.Dock = DockStyle.Top;
            dirRow.AutoSize = true;
            dirRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            dirRow.ColumnCount = 4;
            dirRow.RowCount = 1;
            dirRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            dirRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            dirRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            dirRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            dirRow.BackColor = Color.Transparent;

            Label dirLbl = new Label();
            dirLbl.Text = "安装目录：";
            dirLbl.ForeColor = Color.FromArgb(226, 232, 240);
            dirLbl.AutoSize = true;
            dirLbl.Anchor = AnchorStyles.Left;
            dirLbl.Margin = new Padding(0, 0, S(8), 0);
            dirRow.Controls.Add(dirLbl, 0, 0);

            _installDirText = new TextBox();
            _installDirText.Dock = DockStyle.Fill;
            _installDirText.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            _installDirText.BackColor = Color.FromArgb(248, 250, 252);
            _installDirText.Margin = new Padding(0, S(3), S(8), S(3));
            dirRow.Controls.Add(_installDirText, 1, 0);

            Button browseDirBtn = MakeDarkGhostButton("浏览...");
            browseDirBtn.Anchor = AnchorStyles.Left;
            browseDirBtn.Margin = new Padding(0, 0, S(6), 0);
            browseDirBtn.Click += OnBrowseInstallDir;
            dirRow.Controls.Add(browseDirBtn, 2, 0);

            Button loadExistingBtn = MakeDarkGhostButton("读取现有配置");
            loadExistingBtn.Anchor = AnchorStyles.Left;
            loadExistingBtn.Margin = Padding.Empty;
            loadExistingBtn.Click += OnLoadExisting;
            dirRow.Controls.Add(loadExistingBtn, 3, 0);

            grid.Controls.Add(dirRow, 0, 1);
            card.Controls.Add(grid);
            return card;
        }

        private Button MakeDarkGhostButton(string text)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.MinimumSize = new Size(S(84), S(30));
            b.Padding = new Padding(S(10), S(3), S(10), S(3));
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Color.FromArgb(100, 116, 139);
            b.BackColor = Color.FromArgb(30, 41, 59);
            b.ForeColor = Color.FromArgb(241, 245, 249);
            b.Cursor = Cursors.Hand;
            return b;
        }

        private Button MakeLightButton(string text)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            b.MinimumSize = new Size(S(86), S(30));
            b.Padding = new Padding(S(10), S(3), S(10), S(3));
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = Color.FromArgb(148, 163, 184);
            b.BackColor = Color.White;
            b.ForeColor = Color.FromArgb(30, 41, 59);
            b.Cursor = Cursors.Hand;
            return b;
        }

        private Control BuildTabBar()
        {
            TableLayoutPanel bar = new TableLayoutPanel();
            bar.Dock = DockStyle.Top;
            bar.Height = S(42);
            bar.ColumnCount = 5;
            bar.RowCount = 1;
            bar.BackColor = Color.Transparent;
            bar.Margin = Padding.Empty;
            bar.Padding = Padding.Empty;

            string[] titles = new string[] { "F9 键", "F10 键", "F11 键", "F12 键", "通用与网络自动化" };
            _tabButtons = new TabPillButton[5];
            for (int i = 0; i < 5; i++)
            {
                bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20f));
                TabPillButton tb = new TabPillButton();
                tb.Text = titles[i];
                tb.Dock = DockStyle.Fill;
                tb.Margin = new Padding(i == 0 ? 0 : S(2), 0, 0, 0);
                int idx = i;
                tb.Click += delegate(object s, EventArgs e) { SelectTab(idx); };
                _tabButtons[i] = tb;
                bar.Controls.Add(tb, i, 0);
            }
            return bar;
        }

        private void SelectTab(int index)
        {
            if (index < 0 || index >= _tabPages.Length) return;
            _activeTabIndex = index;
            for (int i = 0; i < _tabPages.Length; i++)
            {
                _tabPages[i].Visible = (i == index);
                _tabButtons[i].IsActive = (i == index);
                _tabButtons[i].Invalidate();
            }
        }

        private KeyTabControls BuildKeyTab(string keyName, string badgeText, string hintText, bool hostCampusGroup)
        {
            KeyTabControls kc = new KeyTabControls();
            kc.KeyName = keyName;

            Panel page = new Panel();
            page.Dock = DockStyle.Fill;
            page.AutoScroll = true;
            page.BackColor = Color.FromArgb(248, 250, 252);
            page.Padding = new Padding(S(4), S(4), S(4), S(4));
            kc.Page = page;

            TableLayoutPanel stack = new TableLayoutPanel();
            stack.Dock = DockStyle.Top;
            stack.AutoSize = true;
            stack.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            stack.ColumnCount = 1;
            stack.RowCount = 4;
            stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Banner
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Mode selector
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Dynamic detail area
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // pass_modifiers
            stack.BackColor = Color.Transparent;
            stack.Padding = new Padding(S(2), S(2), S(4), S(2));

            // Row 0: Keycap badge + description banner
            TableLayoutPanel banner = new TableLayoutPanel();
            banner.Dock = DockStyle.Top;
            banner.AutoSize = true;
            banner.ColumnCount = 2;
            banner.RowCount = 1;
            banner.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            banner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            banner.BackColor = Color.FromArgb(239, 246, 255);
            banner.Padding = new Padding(S(12), S(8), S(12), S(8));
            banner.Margin = new Padding(S(2), 0, S(2), S(10));

            Label badge = new Label();
            badge.Text = badgeText;
            badge.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            badge.ForeColor = Color.White;
            badge.BackColor = Color.FromArgb(30, 41, 59);
            badge.Padding = new Padding(S(10), S(4), S(10), S(4));
            badge.AutoSize = true;
            badge.Anchor = AnchorStyles.Left;
            badge.Margin = new Padding(0, 0, S(12), 0);
            banner.Controls.Add(badge, 0, 0);

            Label hintLbl = new Label();
            hintLbl.Text = hintText;
            hintLbl.ForeColor = Color.FromArgb(30, 58, 138);
            hintLbl.AutoSize = true;
            hintLbl.Anchor = AnchorStyles.Left;
            hintLbl.Margin = Padding.Empty;
            banner.Controls.Add(hintLbl, 1, 0);
            stack.Controls.Add(banner, 0, 0);

            // Row 1: Action mode selector
            TableLayoutPanel modeRow = new TableLayoutPanel();
            modeRow.Dock = DockStyle.Top;
            modeRow.AutoSize = true;
            modeRow.ColumnCount = 2;
            modeRow.RowCount = 1;
            modeRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            modeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            modeRow.Padding = Padding.Empty;
            modeRow.Margin = new Padding(S(2), 0, S(2), S(10));

            Label modeLbl = new Label();
            modeLbl.Text = "按键功能模式：";
            modeLbl.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
            modeLbl.ForeColor = Color.FromArgb(15, 23, 42);
            modeLbl.AutoSize = true;
            modeLbl.Anchor = AnchorStyles.Left;
            modeLbl.Margin = new Padding(0, 0, S(12), 0);
            modeRow.Controls.Add(modeLbl, 0, 0);

            ComboBox modeCombo = new ComboBox();
            modeCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            modeCombo.Dock = DockStyle.Fill;
            modeCombo.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            for (int m = 0; m < AllModes.Length; m++)
            {
                modeCombo.Items.Add(AllModes[m]);
            }
            modeCombo.Margin = new Padding(0, 0, S(2), 0);
            modeRow.Controls.Add(modeCombo, 1, 0);
            kc.ModeCombo = modeCombo;
            stack.Controls.Add(modeRow, 0, 1);

            // Row 2: Detail container holding mutually-exclusive mode panels
            TableLayoutPanel detailHost = new TableLayoutPanel();
            detailHost.Dock = DockStyle.Top;
            detailHost.AutoSize = true;
            detailHost.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            detailHost.ColumnCount = 1;
            detailHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            detailHost.Padding = Padding.Empty;
            detailHost.Margin = new Padding(S(2), 0, S(2), S(8));

            // keys panel
            GroupBox keysGrp = MakeSectionGroup("自定义快捷键组合");
            TableLayoutPanel keysGrid = MakeFormGrid(2);
            AddGridLabel(keysGrid, "快捷键（示例：Win+A、Ctrl+Shift+S、Alt+F4、F5）：", 0, 0);
            TextBox kt = new TextBox();
            kt.Dock = DockStyle.Fill;
            kt.Margin = new Padding(0, S(2), 0, S(2));
            keysGrid.Controls.Add(kt, 1, 0);
            keysGrp.Controls.Add(keysGrid);
            kc.KeysText = kt;
            kc.KeysPanel = keysGrp;
            detailHost.Controls.Add(keysGrp);

            // run panel
            GroupBox runGrp = MakeSectionGroup("启动程序 / 脚本 / 网址");
            TableLayoutPanel runGrid = new TableLayoutPanel();
            runGrid.Dock = DockStyle.Top;
            runGrid.AutoSize = true;
            runGrid.ColumnCount = 3;
            runGrid.RowCount = 4;
            runGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            runGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            runGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            AddGridLabel(runGrid, "目标路径：", 0, 0);
            TextBox rt = new TextBox();
            rt.Dock = DockStyle.Fill;
            rt.Margin = new Padding(0, S(3), S(8), S(8));
            runGrid.Controls.Add(rt, 1, 0);
            kc.RunTargetText = rt;

            Button rb = MakeLightButton("浏览...");
            rb.Margin = new Padding(0, 0, 0, S(8));
            rb.Click += delegate(object s, EventArgs e)
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Filter = "程序与脚本 (*.exe;*.cmd;*.bat;*.ps1;*.lnk)|*.exe;*.cmd;*.bat;*.ps1;*.lnk|所有文件 (*.*)|*.*";
                    if (ofd.ShowDialog(this) == DialogResult.OK) rt.Text = ofd.FileName;
                }
            };
            runGrid.Controls.Add(rb, 2, 0);

            AddGridLabel(runGrid, "启动参数（可选）：", 0, 1);
            TextBox ra = new TextBox();
            ra.Dock = DockStyle.Fill;
            ra.Margin = new Padding(0, S(3), 0, S(10));
            runGrid.SetColumnSpan(ra, 2);
            runGrid.Controls.Add(ra, 1, 1);
            kc.RunArgsText = ra;

            CheckBox rh = new CheckBox();
            rh.Text = "后台静默无窗口运行 (hidden，适合脚本 / 批处理)";
            rh.AutoSize = true;
            rh.Margin = new Padding(0, 0, 0, S(6));
            runGrid.SetColumnSpan(rh, 3);
            runGrid.Controls.Add(rh, 0, 2);
            kc.RunHiddenCheck = rh;

            CheckBox re = new CheckBox();
            re.Text = "以管理员权限运行（取消勾选可保留资源管理器拖拽文件到 GUI 软件）";
            re.AutoSize = true;
            runGrid.SetColumnSpan(re, 3);
            runGrid.Controls.Add(re, 0, 3);
            kc.RunElevatedCheck = re;

            runGrp.Controls.Add(runGrid);
            kc.RunPanel = runGrp;
            detailHost.Controls.Add(runGrp);

            // rotate_display panel
            GroupBox rotGrp = MakeSectionGroup("屏幕旋转设置");
            TableLayoutPanel rotGrid = MakeFormGrid(2);
            AddGridLabel(rotGrid, "旋转角度循环（逗号分隔）：", 0, 0);
            ComboBox rotCombo = new ComboBox();
            rotCombo.Dock = DockStyle.Fill;
            rotCombo.Items.Add("0,90,180,270");
            rotCombo.Items.Add("0,90");
            rotCombo.Items.Add("0,180");
            rotCombo.Text = "0,90,180,270";
            rotGrid.Controls.Add(rotCombo, 1, 0);
            rotGrp.Controls.Add(rotGrid);
            kc.RotateCombo = rotCombo;
            kc.RotatePanel = rotGrp;
            detailHost.Controls.Add(rotGrp);

            // text panel
            GroupBox textGrp = MakeSectionGroup("输入固定文本");
            TableLayoutPanel textGrid = MakeFormGrid(2);
            AddGridLabel(textGrid, "要输入的文本：", 0, 0);
            TextBox tt = new TextBox();
            tt.Dock = DockStyle.Fill;
            textGrid.Controls.Add(tt, 1, 0);
            textGrp.Controls.Add(textGrid);
            kc.PlainText = tt;
            kc.TextPanel = textGrp;
            detailHost.Controls.Add(textGrp);

            // campus group / jump hint
            if (hostCampusGroup)
            {
                _campusGroup = BuildCampusSettingsGroup();
                detailHost.Controls.Add(_campusGroup);
            }
            else
            {
                GroupBox hintGrp = MakeSectionGroup("校园网参数位置");
                FlowLayoutPanel hp = new FlowLayoutPanel();
                hp.Dock = DockStyle.Top;
                hp.AutoSize = true;
                hp.FlowDirection = FlowDirection.TopDown;
                hp.WrapContents = false;
                Label cl = new Label();
                cl.Text = "校园网 / 手机热点参数在 “F10 键” 分页中统一配置。";
                cl.AutoSize = true;
                cl.Margin = new Padding(0, 0, 0, S(8));
                hp.Controls.Add(cl);
                Button goBtn = MakeLightButton("前往 F10 页设置校园网参数");
                goBtn.Click += delegate(object s, EventArgs e) { SelectTab(1); };
                hp.Controls.Add(goBtn);
                hintGrp.Controls.Add(hp);
                kc.CampusHintPanel = hintGrp;
                detailHost.Controls.Add(hintGrp);
            }

            stack.Controls.Add(detailHost, 0, 2);

            // Row 3: common pass_modifiers checkbox
            CheckBox passMod = new CheckBox();
            passMod.Text = "按住 Ctrl / Alt / Shift / Win 时放行原组合键 (pass_modifiers)";
            passMod.ForeColor = Color.FromArgb(30, 41, 59);
            passMod.AutoSize = true;
            passMod.Margin = new Padding(S(2), S(6), 0, S(4));
            stack.Controls.Add(passMod, 0, 3);
            kc.PassModCheck = passMod;

            modeCombo.SelectedIndexChanged += delegate(object s, EventArgs e)
            {
                UpdateKeyTabVisibility(kc, hostCampusGroup);
            };

            page.Controls.Add(stack);
            return kc;
        }

        private GroupBox MakeSectionGroup(string title)
        {
            GroupBox grp = new GroupBox();
            grp.Text = title;
            grp.ForeColor = Color.FromArgb(15, 23, 42);
            grp.BackColor = Color.White;
            grp.Dock = DockStyle.Top;
            grp.AutoSize = true;
            grp.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            grp.Padding = new Padding(S(14), S(10), S(14), S(10));
            grp.Margin = new Padding(S(2), S(2), S(2), S(6));
            return grp;
        }

        private TableLayoutPanel MakeFormGrid(int cols)
        {
            TableLayoutPanel grid = new TableLayoutPanel();
            grid.Dock = DockStyle.Top;
            grid.AutoSize = true;
            grid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            grid.ColumnCount = cols;
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            if (cols == 2)
            {
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            }
            return grid;
        }

        private void AddGridLabel(TableLayoutPanel grid, string text, int col, int row)
        {
            Label l = new Label();
            l.Text = text;
            l.ForeColor = Color.FromArgb(51, 65, 85);
            l.AutoSize = true;
            l.Anchor = AnchorStyles.Left;
            l.Margin = new Padding(0, S(3), S(10), S(5));
            grid.Controls.Add(l, col, row);
        }

        private GroupBox BuildCampusSettingsGroup()
        {
            GroupBox grp = MakeSectionGroup("校园网 / 手机热点参数（仅存本机 campus_config.json，密码 DPAPI 加密）");

            TableLayoutPanel outer = new TableLayoutPanel();
            outer.Dock = DockStyle.Top;
            outer.AutoSize = true;
            outer.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            outer.ColumnCount = 1;
            outer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            // 4-column paired fields grid
            TableLayoutPanel g = new TableLayoutPanel();
            g.Dock = DockStyle.Top;
            g.AutoSize = true;
            g.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            g.ColumnCount = 4;
            g.RowCount = 4;
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));

            AddGridLabel(g, "校园网 Wi-Fi：", 0, 0);
            _campusSsidText = MakeFillTextBox(S(14));
            g.Controls.Add(_campusSsidText, 1, 0);
            AddGridLabel(g, "手机热点 Wi-Fi：", 2, 0);
            _hotspotSsidText = MakeFillTextBox(0);
            g.Controls.Add(_hotspotSsidText, 3, 0);

            AddGridLabel(g, "校园网账号：", 0, 1);
            _userIdText = MakeFillTextBox(S(14));
            g.Controls.Add(_userIdText, 1, 1);
            AddGridLabel(g, "校园网密码：", 2, 1);

            TableLayoutPanel pwdBox = new TableLayoutPanel();
            pwdBox.Dock = DockStyle.Fill;
            pwdBox.AutoSize = true;
            pwdBox.ColumnCount = 2;
            pwdBox.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            pwdBox.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pwdBox.Margin = new Padding(0, 0, 0, S(6));
            _passwdText = new TextBox();
            _passwdText.Dock = DockStyle.Fill;
            _passwdText.UseSystemPasswordChar = true;
            _passwdText.Margin = new Padding(0, S(2), S(6), 0);
            pwdBox.Controls.Add(_passwdText, 0, 0);
            _showPwdCheck = new CheckBox();
            _showPwdCheck.Text = "显示";
            _showPwdCheck.AutoSize = true;
            _showPwdCheck.Anchor = AnchorStyles.Left;
            _showPwdCheck.CheckedChanged += delegate(object s, EventArgs e)
            {
                _passwdText.UseSystemPasswordChar = !_showPwdCheck.Checked;
            };
            pwdBox.Controls.Add(_showPwdCheck, 1, 0);
            g.Controls.Add(pwdBox, 3, 1);

            AddGridLabel(g, "门户域名：", 0, 2);
            _portalHostText = MakeFillTextBox(S(14));
            g.Controls.Add(_portalHostText, 1, 2);
            AddGridLabel(g, "门户内网 IP：", 2, 2);
            _portalIpText = MakeFillTextBox(0);
            g.Controls.Add(_portalIpText, 3, 2);

            AddGridLabel(g, "AC 名称：", 0, 3);
            _acNameText = MakeFillTextBox(S(14));
            g.Controls.Add(_acNameText, 1, 3);
            AddGridLabel(g, "NAS IP：", 2, 3);
            _nasIpText = MakeFillTextBox(0);
            g.Controls.Add(_nasIpText, 3, 3);

            outer.Controls.Add(g);

            _suppressPopupCheck = new CheckBox();
            _suppressPopupCheck.Text = "开机及连接校园网未通过认证前，自动屏蔽 Windows 浏览器强制门户弹窗（联网后自动恢复）";
            _suppressPopupCheck.AutoSize = true;
            _suppressPopupCheck.Margin = new Padding(0, S(6), 0, S(4));
            outer.Controls.Add(_suppressPopupCheck);

            Label tip = new Label();
            tip.Text = "提示：导出的安装包本身不包含任何个人学号、密码或热点名，供任意电脑自行填写。";
            tip.ForeColor = Color.FromArgb(100, 116, 139);
            tip.AutoSize = true;
            tip.Margin = new Padding(0, S(2), 0, 0);
            outer.Controls.Add(tip);

            grp.Controls.Add(outer);
            return grp;
        }

        private TextBox MakeFillTextBox(int rightMargin)
        {
            TextBox t = new TextBox();
            t.Dock = DockStyle.Fill;
            t.Margin = new Padding(0, S(2), rightMargin, S(5));
            return t;
        }

        private Panel BuildGeneralTab()
        {
            Panel page = new Panel();
            page.Dock = DockStyle.Fill;
            page.AutoScroll = true;
            page.BackColor = Color.FromArgb(248, 250, 252);
            page.Padding = new Padding(S(6), S(6), S(6), S(6));

            GroupBox grp = MakeSectionGroup("启动、机型适配与网络自动化");
            TableLayoutPanel g = new TableLayoutPanel();
            g.Dock = DockStyle.Top;
            g.AutoSize = true;
            g.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            g.ColumnCount = 1;
            g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            _autostartCheck = MakeSectionCheck("开机自动启动 FKeyHub（最高权限计划任务，无 UAC 弹窗、无控制台黑框）");
            g.Controls.Add(_autostartCheck);

            _vendorHotkeyModeCheck = MakeSectionCheck("OEM 热键层模式（勾选 = 保留标准 F1–F12；取消勾选 = 拦截标准 F9–F12）");
            g.Controls.Add(_vendorHotkeyModeCheck);

            _autoWiredCheck = MakeSectionCheck("插拔校园网网线自动切换（插线优先走有线并认证且保持 Wi-Fi；拔线自动连热点）");
            g.Controls.Add(_autoWiredCheck);

            FlowLayoutPanel wdRow = new FlowLayoutPanel();
            wdRow.AutoSize = true;
            wdRow.WrapContents = true;
            wdRow.Margin = new Padding(0, S(4), 0, S(10));
            _bootWatchdogCheck = new CheckBox();
            _bootWatchdogCheck.Text = "开机自动寻找手机热点，超时未搜到则自动切换并认证校园网";
            _bootWatchdogCheck.AutoSize = true;
            _bootWatchdogCheck.Margin = new Padding(0, S(4), S(16), 0);
            wdRow.Controls.Add(_bootWatchdogCheck);

            Label waitLbl = new Label();
            waitLbl.Text = "等待秒数：";
            waitLbl.AutoSize = true;
            waitLbl.Margin = new Padding(0, S(6), S(6), 0);
            wdRow.Controls.Add(waitLbl);

            _bootWaitNum = new NumericUpDown();
            _bootWaitNum.Width = S(84);
            _bootWaitNum.Minimum = 15;
            _bootWaitNum.Maximum = 600;
            _bootWaitNum.Value = 120;
            _bootWaitNum.Margin = Padding.Empty;
            wdRow.Controls.Add(_bootWaitNum);
            g.Controls.Add(wdRow);

            FlowLayoutPanel dbRow = new FlowLayoutPanel();
            dbRow.AutoSize = true;
            dbRow.Margin = new Padding(0, 0, 0, S(10));
            Label dbLbl = new Label();
            dbLbl.Text = "按键防抖间隔（毫秒）：";
            dbLbl.AutoSize = true;
            dbLbl.Margin = new Padding(0, S(5), S(8), 0);
            dbRow.Controls.Add(dbLbl);
            _debounceNum = new NumericUpDown();
            _debounceNum.Width = S(92);
            _debounceNum.Minimum = 0;
            _debounceNum.Maximum = 2000;
            _debounceNum.Value = 250;
            _debounceNum.Margin = Padding.Empty;
            dbRow.Controls.Add(_debounceNum);
            g.Controls.Add(dbRow);

            _logTriggersCheck = MakeSectionCheck("记录按键触发与运行日志 (fkeyhub.log)");
            g.Controls.Add(_logTriggersCheck);

            grp.Controls.Add(g);
            page.Controls.Add(grp);
            return page;
        }

        private CheckBox MakeSectionCheck(string text)
        {
            CheckBox cb = new CheckBox();
            cb.Text = text;
            cb.AutoSize = true;
            cb.Margin = new Padding(0, S(2), 0, S(10));
            return cb;
        }

        private Control BuildBottomBar()
        {
            Panel bar = new Panel();
            bar.Dock = DockStyle.Fill;
            bar.AutoSize = true;
            bar.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            bar.BackColor = Color.FromArgb(220, 15, 23, 42);
            bar.Padding = new Padding(S(16), S(12), S(16), S(12));
            bar.Margin = Padding.Empty;

            TableLayoutPanel row = new TableLayoutPanel();
            row.Dock = DockStyle.Top;
            row.AutoSize = true;
            row.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            row.ColumnCount = 3;
            row.RowCount = 1;
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.BackColor = Color.Transparent;

            FlowLayoutPanel leftBtns = new FlowLayoutPanel();
            leftBtns.AutoSize = true;
            leftBtns.WrapContents = false;
            leftBtns.BackColor = Color.Transparent;
            leftBtns.Margin = Padding.Empty;

            Button installBtn = new Button();
            installBtn.Text = "一键安装 / 应用配置";
            installBtn.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
            installBtn.AutoSize = true;
            installBtn.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            installBtn.MinimumSize = new Size(S(178), S(38));
            installBtn.Padding = new Padding(S(16), S(6), S(16), S(6));
            installBtn.FlatStyle = FlatStyle.Flat;
            installBtn.FlatAppearance.BorderSize = 0;
            installBtn.BackColor = Color.FromArgb(37, 99, 235);
            installBtn.ForeColor = Color.White;
            installBtn.Cursor = Cursors.Hand;
            installBtn.Margin = new Padding(0, 0, S(10), 0);
            installBtn.Click += OnInstallClick;
            leftBtns.Controls.Add(installBtn);

            Button exportBtn = MakeDarkGhostButton("仅导出配置文件");
            exportBtn.MinimumSize = new Size(S(138), S(38));
            exportBtn.Padding = new Padding(S(14), S(6), S(14), S(6));
            exportBtn.Margin = Padding.Empty;
            exportBtn.Click += OnExportOnlyClick;
            leftBtns.Controls.Add(exportBtn);

            row.Controls.Add(leftBtns, 0, 0);

            Label footNote = new Label();
            footNote.Text = "零外部依赖 · 单文件便携部署";
            footNote.ForeColor = Color.FromArgb(148, 163, 184);
            footNote.AutoSize = true;
            footNote.Anchor = AnchorStyles.None;
            row.Controls.Add(footNote, 1, 0);

            Button uninstallBtn = new Button();
            uninstallBtn.Text = "一键卸载恢复默认";
            uninstallBtn.AutoSize = true;
            uninstallBtn.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            uninstallBtn.MinimumSize = new Size(S(152), S(38));
            uninstallBtn.Padding = new Padding(S(14), S(6), S(14), S(6));
            uninstallBtn.FlatStyle = FlatStyle.Flat;
            uninstallBtn.FlatAppearance.BorderSize = 1;
            uninstallBtn.FlatAppearance.BorderColor = Color.FromArgb(220, 38, 38);
            uninstallBtn.BackColor = Color.FromArgb(69, 10, 10);
            uninstallBtn.ForeColor = Color.FromArgb(254, 202, 202);
            uninstallBtn.Cursor = Cursors.Hand;
            uninstallBtn.Anchor = AnchorStyles.Right;
            uninstallBtn.Margin = Padding.Empty;
            uninstallBtn.Click += OnUninstallClick;
            row.Controls.Add(uninstallBtn, 2, 0);

            bar.Controls.Add(row);
            return bar;
        }

        private void TryLoadStartupBackground(SetupBundle b)
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] cands = new string[]
            {
                (b.Campus != null) ? b.Campus.BackgroundImagePath : "",
                Path.Combine(b.InstallDir ?? "", "background_custom.png"),
                Path.Combine(b.InstallDir ?? "", "background_custom.jpg"),
                Path.Combine(exeDir, "background.png"),
                Path.Combine(exeDir, "background.jpg")
            };
            for (int i = 0; i < cands.Length; i++)
            {
                if (!string.IsNullOrEmpty(cands[i]) && File.Exists(cands[i]))
                {
                    if (LoadBackgroundFile(cands[i])) return;
                }
            }
        }

        private bool LoadBackgroundFile(string path)
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                using (MemoryStream ms = new MemoryStream(bytes))
                using (Image raw = Image.FromStream(ms))
                {
                    Bitmap copy = new Bitmap(raw);
                    _canvas.SetCustomImage(copy);
                    _customBgSourcePath = path;
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private void OnChooseBackground(object sender, EventArgs e)
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = "选择背景图片";
                ofd.Filter = "图片文件 (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp|所有文件 (*.*)|*.*";
                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    if (!LoadBackgroundFile(ofd.FileName))
                    {
                        MessageBox.Show(this, "无法加载所选图片文件。", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        private void OnResetBackground(object sender, EventArgs e)
        {
            _customBgSourcePath = "";
            _canvas.SetCustomImage(null);
        }

        private void UpdateKeyTabVisibility(KeyTabControls kc, bool hostCampusGroup)
        {
            ModeOption opt = kc.ModeCombo.SelectedItem as ModeOption;
            string mode = (opt != null) ? opt.Value : "passthrough";
            kc.KeysPanel.Visible = (mode == "keys");
            kc.RunPanel.Visible = (mode == "run");
            kc.RotatePanel.Visible = (mode == "rotate_display");
            kc.TextPanel.Visible = (mode == "text");
            if (hostCampusGroup && _campusGroup != null)
            {
                _campusGroup.Visible = (mode == "campus_toggle");
            }
            if (!hostCampusGroup && kc.CampusHintPanel != null)
            {
                kc.CampusHintPanel.Visible = (mode == "campus_toggle");
            }
        }

        private void SelectMode(ComboBox combo, string val)
        {
            for (int i = 0; i < combo.Items.Count; i++)
            {
                ModeOption opt = combo.Items[i] as ModeOption;
                if (opt != null && opt.Value.Equals(val, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        }

        private void ApplyBundleToUi(SetupBundle b)
        {
            _installDirText.Text = b.InstallDir ?? "";
            _autostartCheck.Checked = b.AutostartTask;
            _vendorHotkeyModeCheck.Checked = b.VendorHotkeyMode;
            _autoWiredCheck.Checked = b.AutoWiredCampus;
            _debounceNum.Value = ClampInt(b.DebounceMs, 0, 2000);
            _logTriggersCheck.Checked = b.LogTriggers;

            CampusConfig cc = b.Campus ?? new CampusConfig();
            _campusSsidText.Text = cc.CampusSsid ?? "";
            _hotspotSsidText.Text = cc.HotspotSsid ?? "";
            _userIdText.Text = cc.UserId ?? "";
            _passwdText.Text = CampusConfig.TryDecryptPasswordLocalMachine(cc.PasswordDpapiBase64);
            _portalHostText.Text = cc.PortalHost ?? "";
            _portalIpText.Text = cc.PortalIp ?? "";
            _acNameText.Text = cc.AcName ?? "";
            _nasIpText.Text = cc.NasIp ?? "";
            _suppressPopupCheck.Checked = cc.SuppressCaptivePopup;
            _bootWatchdogCheck.Checked = cc.EnableBootWatchdog;
            _bootWaitNum.Value = ClampInt(cc.BootWaitSeconds, 15, 600);

            for (int i = 0; i < _keyTabs.Length; i++)
            {
                KeyTabControls kc = _keyTabs[i];
                KeyItemSpec spec = FindKeySpec(b.Keys, kc.KeyName);
                SelectMode(kc.ModeCombo, spec.Mode);
                kc.KeysText.Text = (spec.Mode == "keys") ? (spec.Target ?? "") : "Win+A";
                kc.RunTargetText.Text = (spec.Mode == "run") ? (spec.Target ?? "") : "";
                kc.RunArgsText.Text = (spec.Mode == "run") ? (spec.Args ?? "") : "";
                kc.RunHiddenCheck.Checked = spec.Hidden;
                kc.RunElevatedCheck.Checked = spec.Elevated;
                kc.RotateCombo.Text = (spec.Mode == "rotate_display" && !string.IsNullOrEmpty(spec.Args)) ? spec.Args : "0,90,180,270";
                kc.PlainText.Text = (spec.Mode == "text") ? (spec.Target ?? "") : "";
                kc.PassModCheck.Checked = spec.PassModifiers;
                UpdateKeyTabVisibility(kc, kc.KeyName == "F10");
            }
        }

        private static KeyItemSpec FindKeySpec(KeyItemSpec[] arr, string keyName)
        {
            if (arr != null)
            {
                for (int i = 0; i < arr.Length; i++)
                {
                    if (arr[i] != null && keyName.Equals(arr[i].KeyName, StringComparison.OrdinalIgnoreCase))
                    {
                        return arr[i];
                    }
                }
            }
            KeyItemSpec k = new KeyItemSpec();
            k.KeyName = keyName;
            k.Mode = "passthrough";
            return k;
        }

        private static int ClampInt(int val, int min, int max)
        {
            if (val < min) return min;
            if (val > max) return max;
            return val;
        }

        private SetupBundle CollectBundleFromUi()
        {
            SetupBundle b = new SetupBundle();
            b.InstallDir = _installDirText.Text.Trim();
            b.TargetUserDomainName = Environment.UserDomainName + "\\" + Environment.UserName;
            b.AutostartTask = _autostartCheck.Checked;
            b.VendorHotkeyMode = _vendorHotkeyModeCheck.Checked;
            b.AutoWiredCampus = _autoWiredCheck.Checked;
            b.DebounceMs = (int)_debounceNum.Value;
            b.LogTriggers = _logTriggersCheck.Checked;

            CampusConfig cc = new CampusConfig();
            cc.CampusSsid = _campusSsidText.Text.Trim();
            cc.HotspotSsid = _hotspotSsidText.Text.Trim();
            cc.UserId = _userIdText.Text.Trim();
            cc.PasswordDpapiBase64 = CampusConfig.EncryptPasswordLocalMachine(_passwdText.Text);
            cc.PortalHost = _portalHostText.Text.Trim();
            cc.PortalIp = _portalIpText.Text.Trim();
            cc.AcName = _acNameText.Text.Trim();
            cc.NasIp = _nasIpText.Text.Trim();
            cc.SuppressCaptivePopup = _suppressPopupCheck.Checked;
            cc.EnableBootWatchdog = _bootWatchdogCheck.Checked;
            cc.BootWaitSeconds = (int)_bootWaitNum.Value;
            cc.BackgroundImagePath = _customBgSourcePath ?? "";
            b.Campus = cc;

            KeyItemSpec[] specs = new KeyItemSpec[4];
            for (int i = 0; i < _keyTabs.Length; i++)
            {
                KeyTabControls kc = _keyTabs[i];
                ModeOption opt = kc.ModeCombo.SelectedItem as ModeOption;
                string mode = (opt != null) ? opt.Value : "passthrough";
                KeyItemSpec k = new KeyItemSpec();
                k.KeyName = kc.KeyName;
                k.Mode = mode;
                k.PassModifiers = kc.PassModCheck.Checked;
                if (mode == "keys")
                {
                    k.Target = kc.KeysText.Text.Trim();
                }
                else if (mode == "run")
                {
                    k.Target = kc.RunTargetText.Text.Trim();
                    k.Args = kc.RunArgsText.Text.Trim();
                    k.Hidden = kc.RunHiddenCheck.Checked;
                    k.Elevated = kc.RunElevatedCheck.Checked;
                }
                else if (mode == "rotate_display")
                {
                    k.Args = string.IsNullOrEmpty(kc.RotateCombo.Text.Trim()) ? "0,90,180,270" : kc.RotateCombo.Text.Trim();
                }
                else if (mode == "text")
                {
                    k.Target = kc.PlainText.Text;
                }
                specs[i] = k;
            }
            b.Keys = specs;
            return b;
        }

        private void OnBrowseInstallDir(object sender, EventArgs e)
        {
            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
            {
                fbd.Description = "选择 FKeyHub 安装目录";
                if (Directory.Exists(_installDirText.Text)) fbd.SelectedPath = _installDirText.Text;
                if (fbd.ShowDialog(this) == DialogResult.OK)
                {
                    _installDirText.Text = fbd.SelectedPath;
                }
            }
        }

        private void OnLoadExisting(object sender, EventArgs e)
        {
            string dir = _installDirText.Text.Trim();
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                MessageBox.Show(this, "安装目录不存在。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            SetupBundle b = SetupBundle.DetectEnvironmentDefaults();
            b.InstallDir = dir;
            if (b.LoadExistingFromDir(dir))
            {
                ApplyBundleToUi(b);
                TryLoadStartupBackground(b);
                MessageBox.Show(this, "已从该目录读取现有配置。", "成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show(this, "该目录下未找到 config.ini 或 campus_config.json。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void OnExportOnlyClick(object sender, EventArgs e)
        {
            SetupBundle b = CollectBundleFromUi();
            if (string.IsNullOrEmpty(b.InstallDir))
            {
                MessageBox.Show(this, "请先指定安装/导出目录。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            try
            {
                SetupInstaller.WriteConfigsOnly(b, null);
                CopyCustomBackgroundIfNeeded(b, null);
                MessageBox.Show(this,
                    "已导出 config.ini 与 campus_config.json 到：\n" + b.InstallDir + "\n（未修改系统计划任务或注册表）",
                    "导出完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "导出失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnInstallClick(object sender, EventArgs e)
        {
            SetupBundle b = CollectBundleFromUi();
            if (string.IsNullOrEmpty(b.InstallDir))
            {
                MessageBox.Show(this, "请先指定安装目录。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                if (b.VendorHotkeyMode && SetupBundle.IsVendorHotkeyPresent())
                {
                    if (!Directory.Exists(b.InstallDir)) Directory.CreateDirectory(b.InstallDir);
                    SetupInstaller.ConfigureCurrentUserF12Bridge(b.InstallDir, null);
                }

                string tmpJson = Path.Combine(Path.GetTempPath(), "fkeyhub_bundle_" + Guid.NewGuid().ToString("N") + ".json");
                File.WriteAllText(tmpJson, b.ToJson(), new UTF8Encoding(false));

                if (IsAdmin())
                {
                    SetupInstaller.InstallElevated(b, null);
                    CopyCustomBackgroundIfNeeded(b, null);
                    try { File.Delete(tmpJson); } catch { }
                    MessageBox.Show(this, "安装与配置已完成，FKeyHub 已在后台启动。", "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath,
                    "--apply-elevated \"" + tmpJson + "\"");
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                using (Process p = Process.Start(psi))
                {
                    if (p != null)
                    {
                        p.WaitForExit();
                        string logText = File.Exists(tmpJson + ".log") ? File.ReadAllText(tmpJson + ".log", Encoding.UTF8) : "";
                        try { File.Delete(tmpJson); } catch { }
                        try { File.Delete(tmpJson + ".log"); } catch { }
                        if (p.ExitCode == 0)
                        {
                            MessageBox.Show(this, "安装与配置已完成，FKeyHub 已在后台启动。", "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                        else
                        {
                            MessageBox.Show(this, "安装过程中发生错误（退出码 " + p.ExitCode + "）：\n" + logText, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    }
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                MessageBox.Show(this, "已取消管理员授权，未更改系统计划任务。", "已取消", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "安装失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnUninstallClick(object sender, EventArgs e)
        {
            string dir = _installDirText.Text.Trim();
            DialogResult dr = MessageBox.Show(this,
                "确定要卸载 FKeyHub 并恢复默认热键设置吗？\n\n点击“是”仅卸载并保留目录文件；\n点击“否”卸载并删除安装目录；\n点击“取消”中止操作。",
                "确认卸载", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (dr == DialogResult.Cancel) return;
            bool deleteFiles = (dr == DialogResult.No);

            try
            {
                if (!string.IsNullOrEmpty(dir))
                {
                    SetupInstaller.RestoreCurrentUserF12Bridge(dir, null);
                }

                if (IsAdmin())
                {
                    SetupInstaller.UninstallElevated(dir, deleteFiles, null);
                    MessageBox.Show(this, "已卸载 FKeyHub 并恢复默认设置。", "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                string args = "--uninstall-elevated \"" + dir + "\"" + (deleteFiles ? " --delete-files" : "");
                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath, args);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                using (Process p = Process.Start(psi))
                {
                    if (p != null)
                    {
                        p.WaitForExit();
                        if (p.ExitCode == 0)
                        {
                            MessageBox.Show(this, "已卸载 FKeyHub 并恢复默认设置。", "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                        else
                        {
                            MessageBox.Show(this, "卸载失败，退出码：" + p.ExitCode, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    }
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                MessageBox.Show(this, "已取消管理员授权，未执行卸载。", "已取消", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "卸载失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
