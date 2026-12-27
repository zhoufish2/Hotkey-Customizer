using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace FKeyHubSetup
{
    public static class SetupInstaller
    {
        public static readonly string[] EmbeddedResources = new string[]
        {
            "FKeyHub.exe",
            "FKeyF12.exe",
            "campus_connect.ps1",
            "boot_wifi_watchdog.ps1"
        };

        public static void ExtractEmbeddedResource(string resName, string destPath, bool ensureUtf8Bom)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(resName))
            {
                if (s == null)
                {
                    throw new InvalidOperationException("Missing embedded resource: " + resName);
                }

                using (MemoryStream ms = new MemoryStream())
                {
                    byte[] buf = new byte[16384];
                    int read;
                    while ((read = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        ms.Write(buf, 0, read);
                    }
                    byte[] data = ms.ToArray();

                    string parent = Path.GetDirectoryName(destPath);
                    if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                    {
                        Directory.CreateDirectory(parent);
                    }

                    if (ensureUtf8Bom && !(data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF))
                    {
                        byte[] withBom = new byte[data.Length + 3];
                        withBom[0] = 0xEF;
                        withBom[1] = 0xBB;
                        withBom[2] = 0xBF;
                        Buffer.BlockCopy(data, 0, withBom, 3, data.Length);
                        data = withBom;
                    }
                    File.WriteAllBytes(destPath, data);
                }
            }
        }

        public static void WriteConfigsOnly(SetupBundle bundle, Action<string> log)
        {
            if (!Directory.Exists(bundle.InstallDir))
            {
                Directory.CreateDirectory(bundle.InstallDir);
            }

            UTF8Encoding utf8NoBom = new UTF8Encoding(false);
            string iniPath = Path.Combine(bundle.InstallDir, "config.ini");
            string campusPath = Path.Combine(bundle.InstallDir, "campus_config.json");

            File.WriteAllText(iniPath, bundle.BuildConfigIniText(bundle.InstallDir), utf8NoBom);
            if (log != null) log("Wrote " + iniPath);

            CampusConfig cc = bundle.Campus ?? new CampusConfig();
            File.WriteAllText(campusPath, cc.ToJson(), utf8NoBom);
            if (log != null) log("Wrote " + campusPath);
        }

        public static void ConfigureCurrentUserF12Bridge(string installDir, Action<string> log)
        {
            string backupDir = Path.Combine(installDir, "backup");
            if (!Directory.Exists(backupDir)) Directory.CreateDirectory(backupDir);

            string udkBak = Path.Combine(backupDir, "UserDefinedKey_before_FKeyHub.reg");
            if (!File.Exists(udkBak))
            {
                RunProcessWait("reg.exe",
                    "export \"HKCU\\SOFTWARE\\Lenovo\\Lenovo Settings KBDMgr\\UserDefinedKey\" \"" + udkBak + "\" /y",
                    5000);
                if (log != null) log("Backed up HKCU UserDefinedKey -> " + udkBak);
            }

            string f12Exe = Path.Combine(installDir, "FKeyF12.exe");
            const string udk0Path = @"SOFTWARE\Lenovo\Lenovo Settings KBDMgr\UserDefinedKey\0";
            const string launchSub = @"LaunchAppFile\{f1200000-464b-4855-b000-000000000012}";

            using (RegistryKey k0 = Registry.CurrentUser.CreateSubKey(udk0Path))
            {
                if (k0 != null)
                {
                    k0.SetValue("Action", 0, RegistryValueKind.DWord);
                    k0.SetValue("Parameter", "", RegistryValueKind.String);
                    try { k0.DeleteSubKeyTree("LaunchAppFile", false); } catch { }
                }
            }

            long unixSec = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds - 10;
            byte[] plainBytes = Encoding.UTF8.GetBytes(unixSec.ToString() + f12Exe);
            byte[] dpapiBytes = ProtectedData.Protect(plainBytes, null, DataProtectionScope.LocalMachine);

            using (RegistryKey entry = Registry.CurrentUser.CreateSubKey(udk0Path + "\\" + launchSub))
            {
                if (entry != null)
                {
                    entry.SetValue("DisplayName", "FKeyHub F12 Bridge", RegistryValueKind.String);
                    entry.SetValue("FilePath", f12Exe, RegistryValueKind.String);
                    entry.SetValue("ValidationType", 5, RegistryValueKind.DWord);
                    entry.SetValue("SelectApplicationMethod", "Applications", RegistryValueKind.String);
                    entry.SetValue("ClientID", "Commercial", RegistryValueKind.String);
                    entry.SetValue("ValidationInfo", dpapiBytes, RegistryValueKind.Binary);
                }
            }
            if (log != null) log("Configured HKCU F12 UserDefinedKey\\0 -> " + f12Exe);
        }

        public static void RestoreCurrentUserF12Bridge(string installDir, Action<string> log)
        {
            string udkBak = Path.Combine(installDir, @"backup\UserDefinedKey_before_FKeyHub.reg");
            if (!File.Exists(udkBak))
            {
                if (log != null) log("No UserDefinedKey backup found; leaving HKCU UserDefinedKey untouched.");
                return;
            }
            RunProcessWait("reg.exe", "delete \"HKCU\\SOFTWARE\\Lenovo\\Lenovo Settings KBDMgr\\UserDefinedKey\" /f", 5000);
            RunProcessWait("reg.exe", "import \"" + udkBak + "\"", 5000);
            if (log != null) log("Restored HKCU UserDefinedKey from " + udkBak);
        }

        public static void InstallElevated(SetupBundle bundle, Action<string> log)
        {
            string dir = bundle.InstallDir;
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string backupDir = Path.Combine(dir, "backup");
            if (!Directory.Exists(backupDir)) Directory.CreateDirectory(backupDir);

            // 1. Stop existing FKeyHub task/process
            RunProcessWait("schtasks.exe", "/End /TN \"\\FKeyHub\"", 5000);
            KillProcessesByName("FKeyHub", 3000, log);

            // 2. Extract embedded payloads
            ExtractEmbeddedResource("FKeyHub.exe", Path.Combine(dir, "FKeyHub.exe"), false);
            ExtractEmbeddedResource("FKeyF12.exe", Path.Combine(dir, "FKeyF12.exe"), false);
            ExtractEmbeddedResource("campus_connect.ps1", Path.Combine(dir, "campus_connect.ps1"), true);
            ExtractEmbeddedResource("boot_wifi_watchdog.ps1", Path.Combine(dir, "boot_wifi_watchdog.ps1"), true);
            if (log != null) log("Extracted 4 payload files into " + dir);

            // 3. Write config.ini & campus_config.json
            WriteConfigsOnly(bundle, log);

            // 4. Configure OEM AppLaunch Ex_96..98 if vendor hotkey mode is enabled and Lenovo key exists
            string hubExe = Path.Combine(dir, "FKeyHub.exe");
            bool hasLenovoKey = false;
            try
            {
                using (RegistryKey rk = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Lenovo\ShortcutKey\AppLaunch", false))
                {
                    if (rk != null) hasLenovoKey = true;
                }
            }
            catch { }

            if (bundle.VendorHotkeyMode && (hasLenovoKey || SetupBundle.IsVendorHotkeyPresent()))
            {
                string appBak = Path.Combine(backupDir, "AppLaunch_before_FKeyHub.reg");
                if (!File.Exists(appBak))
                {
                    RunProcessWait("reg.exe", "export \"HKLM\\SOFTWARE\\Lenovo\\ShortcutKey\\AppLaunch\" \"" + appBak + "\" /y", 5000);
                    if (log != null) log("Backed up AppLaunch -> " + appBak);
                }

                string[] subs = new string[] { "Ex_96", "Ex_97", "Ex_98" };
                string[] triggers = new string[] { "--trigger F9", "--trigger F10", "--trigger F11" };
                for (int i = 0; i < subs.Length; i++)
                {
                    using (RegistryKey k = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Lenovo\ShortcutKey\AppLaunch\" + subs[i]))
                    {
                        if (k != null) k.SetValue("AppType", 1, RegistryValueKind.DWord);
                    }
                    using (RegistryKey kd = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Lenovo\ShortcutKey\AppLaunch\" + subs[i] + @"\Desktop"))
                    {
                        if (kd != null)
                        {
                            kd.SetValue("File", hubExe, RegistryValueKind.ExpandString);
                            kd.SetValue("Parameters", triggers[i], RegistryValueKind.String);
                        }
                    }
                }
                if (log != null) log("Configured HKLM AppLaunch Ex_96..98 -> FKeyHub.exe");
                RestartServiceIfExists("TPHKLOAD", log);
            }
            else if (log != null)
            {
                log("Standard PC mode (or no OEM hotkey service): skipped AppLaunch registry edits.");
            }

            // 5. Register / remove scheduled tasks
            string userId = string.IsNullOrEmpty(bundle.TargetUserDomainName)
                ? (Environment.UserDomainName + "\\" + Environment.UserName)
                : bundle.TargetUserDomainName;
            bool suppressPopup = (bundle.Campus != null && bundle.Campus.SuppressCaptivePopup);

            StringBuilder ps = new StringBuilder();
            ps.AppendLine("$ErrorActionPreference = 'Continue'");
            ps.AppendLine("if (Get-ScheduledTask -TaskName 'FKeyHub-BootWifi' -TaskPath '\\' -EA 0) { Unregister-ScheduledTask -TaskName 'FKeyHub-BootWifi' -TaskPath '\\' -Confirm:$false -EA 0 }");

            if (bundle.AutostartTask)
            {
                ps.AppendLine("$act = New-ScheduledTaskAction -Execute '" + EscapePsSingle(hubExe) + "' -WorkingDirectory '" + EscapePsSingle(dir) + "'");
                ps.AppendLine("$trg = New-ScheduledTaskTrigger -AtLogOn -User '" + EscapePsSingle(userId) + "'");
                ps.AppendLine("$pri = New-ScheduledTaskPrincipal -UserId '" + EscapePsSingle(userId) + "' -LogonType Interactive -RunLevel Highest");
                ps.AppendLine("$set = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew");
                ps.AppendLine("Register-ScheduledTask -TaskName 'FKeyHub' -Action $act -Trigger $trg -Principal $pri -Settings $set -Force | Out-Null");

                if (suppressPopup)
                {
                    ps.AppendLine("$bgAct = New-ScheduledTaskAction -Execute '" + EscapePsSingle(hubExe) + "' -Argument '--boot-guard' -WorkingDirectory '" + EscapePsSingle(dir) + "'");
                    ps.AppendLine("$bgTrg = New-ScheduledTaskTrigger -AtStartup");
                    ps.AppendLine("$bgPri = New-ScheduledTaskPrincipal -UserId 'NT AUTHORITY\\SYSTEM' -LogonType ServiceAccount -RunLevel Highest");
                    ps.AppendLine("$bgSet = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Minutes 2) -MultipleInstances IgnoreNew");
                    ps.AppendLine("Register-ScheduledTask -TaskName 'FKeyHub-BootGuard' -Action $bgAct -Trigger $bgTrg -Principal $bgPri -Settings $bgSet -Force | Out-Null");
                }
                else
                {
                    ps.AppendLine("if (Get-ScheduledTask -TaskName 'FKeyHub-BootGuard' -TaskPath '\\' -EA 0) { Unregister-ScheduledTask -TaskName 'FKeyHub-BootGuard' -TaskPath '\\' -Confirm:$false -EA 0 }");
                }
                ps.AppendLine("Start-ScheduledTask -TaskName 'FKeyHub' -TaskPath '\\'");
            }
            else
            {
                ps.AppendLine("if (Get-ScheduledTask -TaskName 'FKeyHub' -TaskPath '\\' -EA 0) { Unregister-ScheduledTask -TaskName 'FKeyHub' -TaskPath '\\' -Confirm:$false -EA 0 }");
                ps.AppendLine("if (Get-ScheduledTask -TaskName 'FKeyHub-BootGuard' -TaskPath '\\' -EA 0) { Unregister-ScheduledTask -TaskName 'FKeyHub-BootGuard' -TaskPath '\\' -Confirm:$false -EA 0 }");
            }

            string taskScript = Path.Combine(backupDir, "_setup_tasks.ps1");
            File.WriteAllText(taskScript, ps.ToString(), new UTF8Encoding(true));
            int rc = RunProcessWait("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + taskScript + "\"", 20000);
            try { File.Delete(taskScript); } catch { }
            if (log != null) log("Scheduled task setup exit=" + rc + " (autostart=" + bundle.AutostartTask + ", bootGuard=" + suppressPopup + ")");

            if (!bundle.AutostartTask)
            {
                ProcessStartInfo psi = new ProcessStartInfo(hubExe);
                psi.WorkingDirectory = dir;
                psi.UseShellExecute = true;
                Process.Start(psi);
                if (log != null) log("Started FKeyHub.exe directly (autostart disabled).");
            }
        }

        public static void UninstallElevated(string installDir, bool deleteFiles, Action<string> log)
        {
            RunProcessWait("schtasks.exe", "/End /TN \"\\FKeyHub\"", 5000);
            KillProcessesByName("FKeyHub", 3000, log);

            string psCode =
                "$ErrorActionPreference = 'Continue'\r\n" +
                "foreach ($tn in @('FKeyHub','FKeyHub-BootGuard','FKeyHub-BootWifi')) {\r\n" +
                "  if (Get-ScheduledTask -TaskName $tn -TaskPath '\\' -EA 0) { Unregister-ScheduledTask -TaskName $tn -TaskPath '\\' -Confirm:$false -EA 0 }\r\n" +
                "}\r\n";
            string tmpPs = Path.Combine(Path.GetTempPath(), "fkeyhub_uninst_" + Guid.NewGuid().ToString("N") + ".ps1");
            File.WriteAllText(tmpPs, psCode, new UTF8Encoding(true));
            RunProcessWait("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + tmpPs + "\"", 15000);
            try { File.Delete(tmpPs); } catch { }
            if (log != null) log("Unregistered FKeyHub scheduled tasks.");

            string[] subs = new string[] { "Ex_96", "Ex_97", "Ex_98" };
            for (int i = 0; i < subs.Length; i++)
            {
                RunProcessWait("reg.exe", "delete \"HKLM\\SOFTWARE\\Lenovo\\ShortcutKey\\AppLaunch\\" + subs[i] + "\" /f", 5000);
            }
            RestartServiceIfExists("TPHKLOAD", log);

            // Restore default Windows NCSI probing
            try
            {
                using (RegistryKey pol = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\NetworkConnectivityStatusIndicator", true))
                {
                    if (pol != null)
                    {
                        pol.DeleteValue("NoActiveProbe", false);
                        pol.DeleteValue("FKeyHubTempSuppress", false);
                    }
                }
                using (RegistryKey nla = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\NlaSvc\Parameters\Internet", true))
                {
                    if (nla != null) nla.SetValue("EnableActiveProbing", 1, RegistryValueKind.DWord);
                }
                if (log != null) log("Restored default Windows NCSI probing.");
            }
            catch { }

            if (deleteFiles && !string.IsNullOrEmpty(installDir) && Directory.Exists(installDir))
            {
                ProcessStartInfo psi = new ProcessStartInfo("cmd.exe",
                    "/c ping -n 2 127.0.0.1 >nul && rmdir /s /q \"" + installDir.TrimEnd('\\') + "\"");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                Process.Start(psi);
                if (log != null) log("Scheduled removal of " + installDir);
            }
        }

        private static string EscapePsSingle(string s)
        {
            return (s ?? "").Replace("'", "''");
        }

        private static void KillProcessesByName(string name, int waitMs, Action<string> log)
        {
            Process[] procs = Process.GetProcessesByName(name);
            for (int i = 0; i < procs.Length; i++)
            {
                try
                {
                    procs[i].Kill();
                    if (log != null) log("Stopped process " + name + " PID=" + procs[i].Id);
                }
                catch { }
                finally
                {
                    procs[i].Dispose();
                }
            }
            int elapsed = 0;
            while (elapsed < waitMs && Process.GetProcessesByName(name).Length > 0)
            {
                Thread.Sleep(200);
                elapsed += 200;
            }
        }

        private static void RestartServiceIfExists(string svcName, Action<string> log)
        {
            try
            {
                using (ServiceController sc = new ServiceController(svcName))
                {
                    ServiceControllerStatus st = sc.Status;
                    RunProcessWait("net.exe", "stop " + svcName, 10000);
                    RunProcessWait("net.exe", "start " + svcName, 10000);
                    if (log != null) log("Restarted service " + svcName + " (prev=" + st + ")");
                }
            }
            catch { }
        }

        public static int RunProcessWait(string exe, string args, int timeoutMs)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return -1;
                    if (!p.WaitForExit(timeoutMs)) return -2;
                    return p.ExitCode;
                }
            }
            catch
            {
                return -1;
            }
        }
    }
}
