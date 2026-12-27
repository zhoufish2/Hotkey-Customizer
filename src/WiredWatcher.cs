using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;

namespace FKeyHub
{
    public sealed class WiredWatcher : IDisposable
    {
        private sealed class WiredCandidate
        {
            public string Name;
            public string Description;
            public string Ip;
            public int IfIndex;
        }

        private static readonly string[] ExcludedKeywords = new string[]
        {
            "bluetooth",
            "apple mobile",
            "remote ndis",
            "rndis",
            "virtual",
            "vpn",
            "tap",
            "tun",
            "wintun",
            "wi-fi",
            "wireless",
            "wlan",
            "vmware",
            "hyper-v",
            "loopback",
            "quectel",
            "cellular",
            "tailscale",
            "zerotier"
        };

        private readonly Action<string> _log;
        private readonly string _scriptPath;
        private readonly object _stateLock = new object();

        private System.Threading.Timer _debounceTimer;
        private volatile AppConfig _config;
        private volatile bool _paused;
        private volatile bool _disposed;

        private bool _workerRunning;
        private bool _recheckPending;
        private int _dhcpRetryCount;
        private bool _wiredEvaluated;
        private bool _wiredCampusActive;
        private string _evaluatedIp = "";
        private int _evaluatedIfIndex;

        public WiredWatcher(AppConfig initialConfig, Action<string> logger)
        {
            _config = initialConfig ?? new AppConfig();
            _log = logger ?? delegate(string m) { };
            _scriptPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "campus_connect.ps1");
            _debounceTimer = new System.Threading.Timer(OnDebounceTick, null, Timeout.Infinite, Timeout.Infinite);
        }

        public bool Paused
        {
            get { return _paused; }
            set
            {
                _paused = value;
                if (!value)
                {
                    ScheduleCheck(500);
                }
            }
        }

        public void UpdateConfig(AppConfig cfg)
        {
            _config = cfg ?? new AppConfig();
            if (_config.Enabled && _config.AutoWiredCampus)
            {
                ScheduleCheck(500);
            }
        }

        public void Start()
        {
            if (_disposed) return;
            NetworkChange.NetworkAddressChanged += OnNetChanged;
            NetworkChange.NetworkAvailabilityChanged += OnAvailChanged;
            _log("WiredWatcher started");
            ScheduleCheck(2500);
        }

        public static bool IsExcludedAdapter(string description, string name)
        {
            string combined = ((description ?? "") + " | " + (name ?? "")).ToLowerInvariant();
            for (int i = 0; i < ExcludedKeywords.Length; i++)
            {
                if (combined.IndexOf(ExcludedKeywords[i], StringComparison.Ordinal) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        private void OnNetChanged(object sender, EventArgs e)
        {
            ScheduleCheck(1500);
        }

        private void OnAvailChanged(object sender, NetworkAvailabilityEventArgs e)
        {
            ScheduleCheck(1500);
        }

        private void ScheduleCheck(int delayMs)
        {
            if (_disposed) return;
            try
            {
                _debounceTimer.Change(delayMs, Timeout.Infinite);
            }
            catch { }
        }

        private void OnDebounceTick(object state)
        {
            if (_disposed) return;
            lock (_stateLock)
            {
                if (_workerRunning)
                {
                    _recheckPending = true;
                    return;
                }
                _workerRunning = true;
            }
            ThreadPool.QueueUserWorkItem(WorkerLoop);
        }

        private void WorkerLoop(object state)
        {
            try
            {
                while (!_disposed)
                {
                    try
                    {
                        EvaluateState();
                    }
                    catch (Exception ex)
                    {
                        _log("WiredWatcher error: " + ex.Message);
                    }

                    lock (_stateLock)
                    {
                        if (_recheckPending && !_disposed)
                        {
                            _recheckPending = false;
                            continue;
                        }
                        _workerRunning = false;
                        break;
                    }
                }
            }
            catch
            {
                lock (_stateLock)
                {
                    _workerRunning = false;
                }
            }
        }

        private void EvaluateState()
        {
            AppConfig cfg = _config;
            if (_disposed || _paused || cfg == null || !cfg.Enabled || !cfg.AutoWiredCampus)
            {
                return;
            }

            bool sawLinkUpWithoutDhcp;
            WiredCandidate cand = FindCandidate(out sawLinkUpWithoutDhcp);

            if (cand == null)
            {
                if (sawLinkUpWithoutDhcp && _dhcpRetryCount < 6)
                {
                    _dhcpRetryCount++;
                    ScheduleCheck(2500);
                    return;
                }

                _dhcpRetryCount = 0;
                _wiredEvaluated = false;
                _evaluatedIp = "";
                _evaluatedIfIndex = 0;

                if (_wiredCampusActive)
                {
                    _wiredCampusActive = false;
                    _log("Wired campus unplugged -> running campus_connect.ps1 -WiredDisconnect");
                    RunCampusScript("-WiredDisconnect", 60000);
                }
                return;
            }

            _dhcpRetryCount = 0;
            if (!_wiredEvaluated || _evaluatedIp != cand.Ip || _evaluatedIfIndex != cand.IfIndex)
            {
                _wiredEvaluated = true;
                _evaluatedIp = cand.Ip;
                _evaluatedIfIndex = cand.IfIndex;

                _log(string.Format("Wired NIC up: name={0} desc={1} ifIndex={2} ip={3} -> probing campus",
                    cand.Name, cand.Description, cand.IfIndex, cand.Ip));

                string extraArgs = string.Format("-WiredConnect -WiredIp \"{0}\" -WiredIfIndex {1}",
                    cand.Ip, cand.IfIndex);
                int exitCode = RunCampusScript(extraArgs, 55000);
                if (exitCode == 10)
                {
                    _wiredCampusActive = false;
                    _log("Wired NIC is non-campus (exit=10), ignoring.");
                }
                else
                {
                    _wiredCampusActive = true;
                    _log("Wired campus active (exit=" + exitCode + ").");
                }
            }
        }

        private WiredCandidate FindCandidate(out bool sawLinkUpWithoutDhcp)
        {
            sawLinkUpWithoutDhcp = false;
            WiredCandidate fallback = null;

            NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
            for (int i = 0; i < nics.Length; i++)
            {
                NetworkInterface nic = nics[i];
                if (nic == null || nic.OperationalStatus != OperationalStatus.Up) continue;

                NetworkInterfaceType t = nic.NetworkInterfaceType;
                if (t != NetworkInterfaceType.Ethernet &&
                    t != NetworkInterfaceType.GigabitEthernet &&
                    t != NetworkInterfaceType.FastEthernetT &&
                    t != NetworkInterfaceType.FastEthernetFx)
                {
                    continue;
                }

                if (IsExcludedAdapter(nic.Description, nic.Name)) continue;

                IPInterfaceProperties props = null;
                try { props = nic.GetIPProperties(); } catch { continue; }
                if (props == null) continue;

                bool hasGateway = false;
                GatewayIPAddressInformationCollection gws = props.GatewayAddresses;
                for (int g = 0; g < gws.Count; g++)
                {
                    IPAddress addr = gws[g].Address;
                    if (addr != null &&
                        addr.AddressFamily == AddressFamily.InterNetwork &&
                        addr.ToString() != "0.0.0.0")
                    {
                        hasGateway = true;
                        break;
                    }
                }

                string validIp = "";
                UnicastIPAddressInformationCollection uas = props.UnicastAddresses;
                for (int u = 0; u < uas.Count; u++)
                {
                    IPAddress addr = uas[u].Address;
                    if (addr != null && addr.AddressFamily == AddressFamily.InterNetwork)
                    {
                        string s = addr.ToString();
                        if (!s.StartsWith("127.", StringComparison.Ordinal) &&
                            !s.StartsWith("169.254.", StringComparison.Ordinal))
                        {
                            validIp = s;
                            break;
                        }
                    }
                }

                if (!hasGateway || validIp.Length == 0)
                {
                    sawLinkUpWithoutDhcp = true;
                    continue;
                }

                int ifIndex = 0;
                try
                {
                    IPv4InterfaceProperties v4 = props.GetIPv4Properties();
                    if (v4 != null) ifIndex = v4.Index;
                }
                catch { }

                WiredCandidate cand = new WiredCandidate();
                cand.Name = nic.Name;
                cand.Description = nic.Description;
                cand.Ip = validIp;
                cand.IfIndex = ifIndex;

                if (validIp.StartsWith("10.", StringComparison.Ordinal))
                {
                    return cand;
                }
                if (fallback == null)
                {
                    fallback = cand;
                }
            }

            return fallback;
        }

        private int RunCampusScript(string extraArgs, int timeoutMs)
        {
            if (!File.Exists(_scriptPath))
            {
                _log("WARN: WiredWatcher cannot find " + _scriptPath);
                return -1;
            }
            try
            {
                string fullArgs = "-NoProfile -ExecutionPolicy Bypass -File \"" +
                    _scriptPath + "\" " + extraArgs;
                ProcessStartInfo psi = new ProcessStartInfo("powershell.exe", fullArgs);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    if (p == null)
                    {
                        _log("WARN: Failed to start powershell.exe for WiredWatcher");
                        return -1;
                    }
                    if (!p.WaitForExit(timeoutMs))
                    {
                        _log("WARN: WiredWatcher script timed out after " + timeoutMs + "ms");
                        return -2;
                    }
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                _log("ERROR: WiredWatcher failed to run script: " + ex.Message);
                return -1;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { NetworkChange.NetworkAddressChanged -= OnNetChanged; } catch { }
            try { NetworkChange.NetworkAvailabilityChanged -= OnAvailChanged; } catch { }
            try { _debounceTimer.Dispose(); } catch { }
        }
    }
}
