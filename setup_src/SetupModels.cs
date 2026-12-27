using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using Microsoft.Win32;
using FKeyHub;

namespace FKeyHubSetup
{
    [DataContract]
    public sealed class CampusConfig
    {
        [DataMember] public string CampusSsid;
        [DataMember] public string HotspotSsid;
        [DataMember] public string PortalHost;
        [DataMember] public string PortalIp;
        [DataMember] public string AcName;
        [DataMember] public string NasIp;
        [DataMember] public string UserId;
        [DataMember] public string PasswordDpapiBase64;
        [DataMember] public bool SuppressCaptivePopup;
        [DataMember] public bool EnableBootWatchdog;
        [DataMember] public int BootWaitSeconds;
        [DataMember] public string BackgroundImagePath;

        public CampusConfig()
        {
            CampusSsid = "";
            HotspotSsid = "";
            PortalHost = "";
            PortalIp = "";
            AcName = "";
            NasIp = "";
            UserId = "";
            PasswordDpapiBase64 = "";
            SuppressCaptivePopup = true;
            EnableBootWatchdog = true;
            BootWaitSeconds = 120;
            BackgroundImagePath = "";
        }

        public static string EncryptPasswordLocalMachine(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            byte[] data = Encoding.UTF8.GetBytes(plain);
            byte[] enc = ProtectedData.Protect(data, null, DataProtectionScope.LocalMachine);
            return Convert.ToBase64String(enc);
        }

        public static string TryDecryptPasswordLocalMachine(string b64)
        {
            if (string.IsNullOrEmpty(b64)) return "";
            try
            {
                byte[] enc = Convert.FromBase64String(b64);
                byte[] dec = ProtectedData.Unprotect(enc, null, DataProtectionScope.LocalMachine);
                return Encoding.UTF8.GetString(dec);
            }
            catch
            {
                return "";
            }
        }

        public string ToJson()
        {
            DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(CampusConfig));
            using (MemoryStream ms = new MemoryStream())
            {
                ser.WriteObject(ms, this);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static CampusConfig FromJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return new CampusConfig();
            DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(CampusConfig));
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            using (MemoryStream ms = new MemoryStream(bytes))
            {
                CampusConfig c = ser.ReadObject(ms) as CampusConfig;
                return c ?? new CampusConfig();
            }
        }
    }

    [DataContract]
    public sealed class KeyItemSpec
    {
        [DataMember] public string KeyName;
        [DataMember] public string Mode;
        [DataMember] public string Target;
        [DataMember] public string Args;
        [DataMember] public bool Hidden;
        [DataMember] public bool Elevated;
        [DataMember] public bool PassModifiers;

        public KeyItemSpec()
        {
            KeyName = "";
            Mode = "passthrough";
            Target = "";
            Args = "";
            Hidden = false;
            Elevated = false;
            PassModifiers = true;
        }
    }

    [DataContract]
    public sealed class SetupBundle
    {
        [DataMember] public string InstallDir;
        [DataMember] public string TargetUserDomainName;
        [DataMember] public bool AutostartTask;
        [DataMember] public bool VendorHotkeyMode;
        [DataMember] public bool AutoWiredCampus;
        [DataMember] public int DebounceMs;
        [DataMember] public bool LogTriggers;
        [DataMember] public KeyItemSpec[] Keys;
        [DataMember] public CampusConfig Campus;

        public SetupBundle()
        {
            InstallDir = "";
            TargetUserDomainName = "";
            AutostartTask = true;
            VendorHotkeyMode = true;
            AutoWiredCampus = true;
            DebounceMs = 250;
            LogTriggers = true;
            Keys = new KeyItemSpec[0];
            Campus = new CampusConfig();
        }

        public string ToJson()
        {
            DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(SetupBundle));
            using (MemoryStream ms = new MemoryStream())
            {
                ser.WriteObject(ms, this);
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public static SetupBundle FromJson(string json)
        {
            DataContractJsonSerializer ser = new DataContractJsonSerializer(typeof(SetupBundle));
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            using (MemoryStream ms = new MemoryStream(bytes))
            {
                return (SetupBundle)ser.ReadObject(ms);
            }
        }

        public static bool IsVendorHotkeyPresent()
        {
            try
            {
                using (ServiceController sc = new ServiceController("TPHKLOAD"))
                {
                    ServiceControllerStatus st = sc.Status;
                    if (st == ServiceControllerStatus.Running ||
                        st == ServiceControllerStatus.Stopped ||
                        st == ServiceControllerStatus.Paused)
                    {
                        return true;
                    }
                }
            }
            catch { }

            try
            {
                using (RegistryKey rk = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Lenovo\ShortcutKey\AppLaunch", false))
                {
                    if (rk != null) return true;
                }
            }
            catch { }

            return false;
        }

        public static SetupBundle DetectEnvironmentDefaults()
        {
            SetupBundle b = new SetupBundle();
            b.TargetUserDomainName = Environment.UserDomainName + "\\" + Environment.UserName;

            string baseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            string defaultUserDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                @"Tools\HotkeyCustomizer");
            if (File.Exists(Path.Combine(baseDir, "config.ini")))
            {
                b.InstallDir = baseDir;
            }
            else
            {
                b.InstallDir = defaultUserDir;
            }

            b.VendorHotkeyMode = IsVendorHotkeyPresent();
            b.AutostartTask = true;
            b.AutoWiredCampus = true;
            b.DebounceMs = 250;
            b.LogTriggers = true;

            b.Campus = new CampusConfig();

            b.Keys = new KeyItemSpec[]
            {
                MakeDefaultKey("F9", "win_a", "Win+A", "", false, false, true),
                MakeDefaultKey("F10", "campus_toggle", "", "", true, false, true),
                MakeDefaultKey("F11", "rotate_display", "", "0,90,180,270", false, false, true),
                MakeDefaultKey("F12", "passthrough", "", "", false, false, true)
            };

            if (File.Exists(Path.Combine(b.InstallDir, "config.ini")) ||
                File.Exists(Path.Combine(b.InstallDir, "campus_config.json")))
            {
                b.LoadExistingFromDir(b.InstallDir);
            }
            return b;
        }

        private static KeyItemSpec MakeDefaultKey(
            string keyName, string mode, string target, string args, bool hidden, bool elevated, bool passMod)
        {
            KeyItemSpec k = new KeyItemSpec();
            k.KeyName = keyName;
            k.Mode = mode;
            k.Target = target ?? "";
            k.Args = args ?? "";
            k.Hidden = hidden;
            k.Elevated = elevated;
            k.PassModifiers = passMod;
            return k;
        }

        public bool LoadExistingFromDir(string dir)
        {
            bool loadedAny = false;
            string iniPath = Path.Combine(dir, "config.ini");
            if (File.Exists(iniPath))
            {
                try
                {
                    AppConfig cfg = AppConfig.Load(iniPath);
                    this.DebounceMs = cfg.DebounceMs;
                    this.LogTriggers = cfg.LogTriggers;
                    this.VendorHotkeyMode = !cfg.InterceptStandardFKeys;
                    this.AutoWiredCampus = cfg.AutoWiredCampus;

                    string[] names = new string[] { "F9", "F10", "F11", "F12" };
                    KeyItemSpec[] list = new KeyItemSpec[4];
                    for (int i = 0; i < names.Length; i++)
                    {
                        KeyBinding kb = cfg.GetBinding(names[i]);
                        list[i] = BindingToSpec(names[i], kb);
                    }
                    this.Keys = list;
                    loadedAny = true;
                }
                catch { }
            }

            string campusPath = Path.Combine(dir, "campus_config.json");
            if (File.Exists(campusPath))
            {
                try
                {
                    string json = File.ReadAllText(campusPath, Encoding.UTF8);
                    CampusConfig loaded = CampusConfig.FromJson(json);
                    if (loaded != null)
                    {
                        if (loaded.CampusSsid == null) loaded.CampusSsid = "";
                        if (loaded.PortalHost == null) loaded.PortalHost = "";
                        if (loaded.PortalIp == null) loaded.PortalIp = "";
                        if (loaded.AcName == null) loaded.AcName = "";
                        if (loaded.NasIp == null) loaded.NasIp = "";
                        if (loaded.BootWaitSeconds < 15) loaded.BootWaitSeconds = 120;
                        this.Campus = loaded;
                        loadedAny = true;
                    }
                }
                catch { }
            }

            return loadedAny;
        }

        private static KeyItemSpec BindingToSpec(string keyName, KeyBinding kb)
        {
            if (kb == null) return MakeDefaultKey(keyName, "passthrough", "", "", false, false, true);

            string act = (kb.Action ?? "").Trim().ToLowerInvariant();
            string tgt = kb.Target ?? "";
            string args = kb.Args ?? "";

            if (act == "run" &&
                tgt.IndexOf("powershell", StringComparison.OrdinalIgnoreCase) >= 0 &&
                args.IndexOf("campus_connect.ps1", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return MakeDefaultKey(keyName, "campus_toggle", "", "", true, kb.Elevated, kb.PassModifiers);
            }
            if (act == "keys" && tgt.Equals("Win+A", StringComparison.OrdinalIgnoreCase))
            {
                return MakeDefaultKey(keyName, "win_a", "Win+A", "", false, false, kb.PassModifiers);
            }
            if (act == "keys" && tgt.Equals("Win+N", StringComparison.OrdinalIgnoreCase))
            {
                return MakeDefaultKey(keyName, "win_n", "Win+N", "", false, false, kb.PassModifiers);
            }
            if (act == "keys" || act == "run" || act == "rotate_display" || act == "text" || act == "disable")
            {
                return MakeDefaultKey(keyName, act, tgt, args, kb.Hidden, kb.Elevated, kb.PassModifiers);
            }
            return MakeDefaultKey(keyName, "passthrough", "", "", false, false, kb.PassModifiers);
        }

        public string BuildConfigIniText(string installDir)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("; =====================================================================");
            sb.AppendLine(";  Hotkey Customizer 配置文件 — 由 HotkeyCustomizer_Setup.exe 生成（保存后自动热更新）");
            sb.AppendLine("; =====================================================================");
            sb.AppendLine();
            sb.AppendLine("[General]");
            sb.AppendLine("enabled = 1");
            sb.AppendLine("debounce_ms = " + DebounceMs);
            sb.AppendLine("log_triggers = " + (LogTriggers ? "1" : "0"));
            sb.AppendLine("intercept_standard_fkeys = " + (VendorHotkeyMode ? "0" : "1"));
            sb.AppendLine("auto_wired_campus = " + (AutoWiredCampus ? "1" : "0"));
            sb.AppendLine();

            string campusScriptPath = Path.Combine(installDir, "campus_connect.ps1");
            for (int i = 0; i < Keys.Length; i++)
            {
                KeyItemSpec k = Keys[i];
                if (k == null || string.IsNullOrEmpty(k.KeyName)) continue;

                sb.AppendLine("[" + k.KeyName.ToUpperInvariant() + "]");
                string mode = (k.Mode ?? "passthrough").Trim().ToLowerInvariant();
                if (mode == "campus_toggle")
                {
                    sb.AppendLine("action = run");
                    sb.AppendLine("target = powershell.exe");
                    sb.AppendLine("args = -NoProfile -ExecutionPolicy Bypass -File \"" + campusScriptPath + "\"");
                    sb.AppendLine("hidden = 1");
                }
                else if (mode == "win_a")
                {
                    sb.AppendLine("action = keys");
                    sb.AppendLine("target = Win+A");
                }
                else if (mode == "win_n")
                {
                    sb.AppendLine("action = keys");
                    sb.AppendLine("target = Win+N");
                }
                else if (mode == "keys")
                {
                    sb.AppendLine("action = keys");
                    sb.AppendLine("target = " + (k.Target ?? "").Trim());
                }
                else if (mode == "run")
                {
                    sb.AppendLine("action = run");
                    sb.AppendLine("target = " + (k.Target ?? "").Trim());
                    if (!string.IsNullOrEmpty(k.Args))
                    {
                        sb.AppendLine("args = " + k.Args.Trim());
                    }
                    if (k.Hidden)
                    {
                        sb.AppendLine("hidden = 1");
                    }
                    sb.AppendLine("elevated = " + (k.Elevated ? "1" : "0"));
                }
                else if (mode == "rotate_display")
                {
                    sb.AppendLine("action = rotate_display");
                    sb.AppendLine("args = " + (string.IsNullOrEmpty(k.Args) ? "0,90,180,270" : k.Args.Trim()));
                }
                else if (mode == "text")
                {
                    sb.AppendLine("action = text");
                    sb.AppendLine("target = " + (k.Target ?? ""));
                }
                else if (mode == "disable")
                {
                    sb.AppendLine("action = disable");
                }
                else
                {
                    sb.AppendLine("action = passthrough");
                }
                sb.AppendLine("pass_modifiers = " + (k.PassModifiers ? "1" : "0"));
                sb.AppendLine();
            }

            return sb.ToString();
        }
    }
}
