using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

namespace FKeyHub
{
    public sealed class KeyBinding
    {
        public string KeyName;
        public string Action;
        public string Target;
        public string Args;
        public bool Hidden;
        public bool Elevated;
        public bool PassModifiers;

        public KeyBinding()
        {
            KeyName = "";
            Action = "passthrough";
            Target = "";
            Args = "";
            Hidden = false;
            Elevated = false;
            PassModifiers = true;
        }
    }

    public sealed class AppConfig
    {
        public bool Enabled;
        public int DebounceMs;
        public bool LogTriggers;
        public bool InterceptStandardFKeys;
        public bool AutoWiredCampus;
        public Dictionary<string, KeyBinding> Bindings;

        public AppConfig()
        {
            Enabled = true;
            DebounceMs = 250;
            LogTriggers = true;
            InterceptStandardFKeys = true;
            AutoWiredCampus = true;
            Bindings = new Dictionary<string, KeyBinding>(StringComparer.OrdinalIgnoreCase);
        }

        public KeyBinding GetBinding(string keyName)
        {
            if (string.IsNullOrEmpty(keyName)) return null;
            KeyBinding b;
            if (Bindings.TryGetValue(keyName, out b)) return b;
            return null;
        }

        public static AppConfig Load(string path)
        {
            string[] lines = null;
            Exception lastErr = null;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                try
                {
                    using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (StreamReader sr = new StreamReader(fs, Encoding.UTF8, true))
                    {
                        List<string> buf = new List<string>();
                        string line;
                        while ((line = sr.ReadLine()) != null)
                        {
                            buf.Add(line);
                        }
                        lines = buf.ToArray();
                    }
                    lastErr = null;
                    break;
                }
                catch (IOException ex)
                {
                    lastErr = ex;
                    Thread.Sleep(40);
                }
            }

            if (lines == null)
            {
                if (lastErr != null) throw lastErr;
                return new AppConfig();
            }

            return ParseLines(lines);
        }

        public static AppConfig ParseLines(string[] lines)
        {
            AppConfig cfg = new AppConfig();
            string section = "";

            for (int i = 0; i < lines.Length; i++)
            {
                string raw = lines[i];
                if (raw == null) continue;
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line[0] == ';' || line[0] == '#') continue;

                if (line[0] == '[')
                {
                    int end = line.IndexOf(']');
                    if (end > 1)
                    {
                        section = line.Substring(1, end - 1).Trim();
                        if (!section.Equals("General", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!cfg.Bindings.ContainsKey(section))
                            {
                                KeyBinding kb = new KeyBinding();
                                kb.KeyName = section.ToUpperInvariant();
                                cfg.Bindings[section] = kb;
                            }
                        }
                    }
                    else
                    {
                        section = "";
                    }
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq <= 0 || section.Length == 0) continue;

                string k = line.Substring(0, eq).Trim();
                string v = line.Substring(eq + 1).Trim();
                // Strip optional surrounding double quotes only when not part of a command argument line
                if (v.Length >= 2 && v[0] == '"' && v[v.Length - 1] == '"' && !k.Equals("args", StringComparison.OrdinalIgnoreCase))
                {
                    v = v.Substring(1, v.Length - 2);
                }

                if (section.Equals("General", StringComparison.OrdinalIgnoreCase))
                {
                    if (k.Equals("enabled", StringComparison.OrdinalIgnoreCase))
                    {
                        cfg.Enabled = ParseBool(v, true);
                    }
                    else if (k.Equals("debounce_ms", StringComparison.OrdinalIgnoreCase))
                    {
                        int ms;
                        if (int.TryParse(v, out ms) && ms >= 0 && ms <= 5000)
                        {
                            cfg.DebounceMs = ms;
                        }
                    }
                    else if (k.Equals("log_triggers", StringComparison.OrdinalIgnoreCase))
                    {
                        cfg.LogTriggers = ParseBool(v, true);
                    }
                    else if (k.Equals("intercept_standard_fkeys", StringComparison.OrdinalIgnoreCase))
                    {
                        cfg.InterceptStandardFKeys = ParseBool(v, true);
                    }
                    else if (k.Equals("auto_wired_campus", StringComparison.OrdinalIgnoreCase))
                    {
                        cfg.AutoWiredCampus = ParseBool(v, true);
                    }
                }
                else
                {
                    KeyBinding b;
                    if (!cfg.Bindings.TryGetValue(section, out b))
                    {
                        b = new KeyBinding();
                        b.KeyName = section.ToUpperInvariant();
                        cfg.Bindings[section] = b;
                    }

                    if (k.Equals("action", StringComparison.OrdinalIgnoreCase))
                    {
                        b.Action = v.ToLowerInvariant();
                    }
                    else if (k.Equals("target", StringComparison.OrdinalIgnoreCase))
                    {
                        b.Target = v;
                    }
                    else if (k.Equals("args", StringComparison.OrdinalIgnoreCase))
                    {
                        b.Args = v;
                    }
                    else if (k.Equals("hidden", StringComparison.OrdinalIgnoreCase))
                    {
                        b.Hidden = ParseBool(v, false);
                    }
                    else if (k.Equals("elevated", StringComparison.OrdinalIgnoreCase))
                    {
                        b.Elevated = ParseBool(v, false);
                    }
                    else if (k.Equals("pass_modifiers", StringComparison.OrdinalIgnoreCase))
                    {
                        b.PassModifiers = ParseBool(v, true);
                    }
                }
            }

            return cfg;
        }

        private static bool ParseBool(string s, bool def)
        {
            if (string.IsNullOrEmpty(s)) return def;
            string t = s.Trim().ToLowerInvariant();
            if (t == "1" || t == "true" || t == "yes" || t == "on") return true;
            if (t == "0" || t == "false" || t == "no" || t == "off") return false;
            return def;
        }
    }
}
