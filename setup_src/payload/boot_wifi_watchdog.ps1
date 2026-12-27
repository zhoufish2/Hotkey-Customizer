# =====================================================================
#  FKeyHub Boot Wi-Fi Watchdog (Portable Edition)
#    All settings are loaded from campus_config.json in $BaseDir.
#    Works across Windows 11 Fast Startup and normal restarts.
# =====================================================================
param(
    [switch]$DryRun,
    [int]$WaitSeconds = 120,
    [switch]$IgnoreUptime
)

$ErrorActionPreference = 'Continue'
try {
    [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
    $OutputEncoding = [System.Text.Encoding]::UTF8
} catch {}

$BaseDir        = Split-Path -Parent $MyInvocation.MyCommand.Path
$LogFile        = Join-Path $BaseDir 'campus_connect.log'
$StateFile      = Join-Path $BaseDir 'campus_state.json'
$CampusCfgPath  = Join-Path $BaseDir 'campus_config.json'
$CampusScript   = Join-Path $BaseDir 'campus_connect.ps1'
$CampusSsid     = ''
$DefaultHotspot = ''
$EnableWatchdog = $true
$NcsiPolKey     = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\NetworkConnectivityStatusIndicator'
$NlaIntKey      = 'HKLM:\SYSTEM\CurrentControlSet\Services\NlaSvc\Parameters\Internet'

function Write-Log {
    param([string]$Message)
    $line = '[{0}] [BootWatchdog] {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff'), $Message
    try {
        Add-Content -Path $LogFile -Value $line -Encoding UTF8
        $fi = Get-Item -Path $LogFile -EA 0
        if ($fi -and $fi.Length -gt 131072) {
            $tail = Get-Content -Path $LogFile -Tail 200 -Encoding UTF8
            Set-Content -Path $LogFile -Value $tail -Encoding UTF8
        }
    } catch {}
}

function Restore-CaptivePortalPopup {
    try {
        $marker = (Get-ItemProperty -Path $NcsiPolKey -Name 'FKeyHubTempSuppress' -EA 0).FKeyHubTempSuppress
        if ($null -ne $marker) {
            Remove-ItemProperty -Path $NcsiPolKey -Name 'NoActiveProbe' -Force -EA 0
            Remove-ItemProperty -Path $NcsiPolKey -Name 'FKeyHubTempSuppress' -Force -EA 0
            if (Test-Path $NlaIntKey) {
                Set-ItemProperty -Path $NlaIntKey -Name 'EnableActiveProbing' -Value 1 -Type DWord -EA 0
            }
            Write-Log '已恢复 Windows 联网探测默认设置'
        }
    } catch {
        Write-Log "恢复联网探测默认设置失败: $($_.Exception.Message)"
    }
}

if (Test-Path $CampusCfgPath) {
    try {
        $cc = [System.IO.File]::ReadAllText($CampusCfgPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
        if ($null -ne $cc.EnableBootWatchdog) { $EnableWatchdog = [bool]$cc.EnableBootWatchdog }
        if ($cc.CampusSsid) { $CampusSsid = [string]$cc.CampusSsid }
        if ($null -ne $cc.HotspotSsid) { $DefaultHotspot = [string]$cc.HotspotSsid }
        if (-not $PSBoundParameters.ContainsKey('WaitSeconds') -and $cc.BootWaitSeconds -gt 0) {
            $WaitSeconds = [int]$cc.BootWaitSeconds
        }
    } catch {}
}

if (-not $EnableWatchdog -and -not $DryRun) {
    Restore-CaptivePortalPopup
    Write-Log '开机热点看门狗已在配置中关闭，退出'
    exit 0
}

function Test-DirectOnline {
    $c = (& curl.exe -s --ipv4 --noproxy '*' --connect-timeout 2 --max-time 2 -o NUL -w '%{http_code}' http://connect.rom.miui.com/generate_204 2>$null | Select-Object -First 1)
    return ($c -eq '204')
}

function Load-HotspotSsid {
    if ($DefaultHotspot) { return $DefaultHotspot }
    if (Test-Path $StateFile) {
        try {
            $s = Get-Content -Path $StateFile -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($s.HotspotSsid) { return [string]$s.HotspotSsid }
        } catch {}
    }
    return ''
}

function Set-LastModeHotspot {
    try {
        $data = [ordered]@{
            HotspotSsid = $HotspotSsid
            LastMode    = 'hotspot'
        }
        if (Test-Path $StateFile) {
            $old = Get-Content -Path $StateFile -Raw -Encoding UTF8 | ConvertFrom-Json
            if ($old.HotspotSsid) { $data.HotspotSsid = [string]$old.HotspotSsid }
        }
        $json = $data | ConvertTo-Json
        [System.IO.File]::WriteAllText($StateFile, $json, (New-Object System.Text.UTF8Encoding($false)))
    } catch {}
}

function Get-CurrentSsid {
    $out = (& netsh.exe wlan show interfaces 2>$null | Out-String)
    if ($out -match '(?m)^\s*SSID\s*:\s*(.+?)\s*$') {
        return $Matches[1].Trim()
    }
    return ''
}

function Test-SsidVisible {
    param([string]$NetworksText, [string]$Ssid)
    if (-not $NetworksText -or -not $Ssid) { return $false }
    $pattern = '(?m)^\s*SSID\s+\d+\s*:\s*' + [regex]::Escape($Ssid) + '\s*$'
    return ($NetworksText -match $pattern)
}

function Test-WiredCampusUp {
    try {
        $excludePattern = 'Bluetooth|Apple Mobile|Remote NDIS|RNDIS|Virtual|VPN|TAP|TUN|Wintun|Wi-Fi|Wireless|WLAN|VMware|Hyper-V|Loopback|Quectel|Cellular|Tailscale|ZeroTier'
        $validTypes = @(
            [System.Net.NetworkInformation.NetworkInterfaceType]::Ethernet,
            [System.Net.NetworkInformation.NetworkInterfaceType]::GigabitEthernet,
            [System.Net.NetworkInformation.NetworkInterfaceType]::FastEthernetT,
            [System.Net.NetworkInformation.NetworkInterfaceType]::FastEthernetFx
        )
        foreach ($nic in [System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
            if ($nic.OperationalStatus -ne [System.Net.NetworkInformation.OperationalStatus]::Up) { continue }
            if ($validTypes -notcontains $nic.NetworkInterfaceType) { continue }
            if (("$($nic.Description) | $($nic.Name)") -match $excludePattern) { continue }
            $props = $nic.GetIPProperties()
            $hasGw = $false
            foreach ($gw in $props.GatewayAddresses) {
                if ($gw.Address.AddressFamily -eq [System.Net.Sockets.AddressFamily]::InterNetwork -and $gw.Address.ToString() -ne '0.0.0.0') {
                    $hasGw = $true; break
                }
            }
            if (-not $hasGw) { continue }
            $ip = ''
            foreach ($ua in $props.UnicastAddresses) {
                if ($ua.Address.AddressFamily -eq [System.Net.Sockets.AddressFamily]::InterNetwork) {
                    $s = $ua.Address.ToString()
                    if ($s -notlike '127.*' -and $s -notlike '169.254.*') { $ip = $s; break }
                }
            }
            if (-not $ip) { continue }
            if ($ip -like '10.*') { return $true }
            $ifIdx = 0
            try { $ifIdx = $props.GetIPv4Properties().Index } catch {}
            if ($ifIdx -gt 0 -and $CampusSsid) {
                $prof = Get-NetConnectionProfile -InterfaceIndex $ifIdx -EA 0 | Select-Object -First 1
                if ($prof -and $prof.Name -like "*$CampusSsid*") { return $true }
            }
        }
    } catch {}
    return $false
}

$HotspotSsid = Load-HotspotSsid
Write-Log "启动：目标热点='$HotspotSsid'，等待窗口=${WaitSeconds}s，校园网='$CampusSsid'，DryRun=$DryRun"

# 未配置热点名称时无需空等 2 分钟
if ([string]::IsNullOrWhiteSpace($HotspotSsid) -and -not $DryRun) {
    if (Test-WiredCampusUp) {
        Write-Log '未配置热点，检测到已插有线校园网，交由 WiredWatcher 处理'
        exit 0
    }
    $cur = Get-CurrentSsid
    if ($cur -and $cur -ne $CampusSsid) {
        Restore-CaptivePortalPopup
        Write-Log "未配置热点，当前已连上 '$cur'，恢复联网探测并退出"
        exit 0
    }
    if ($cur -eq $CampusSsid -and (Test-DirectOnline)) {
        Restore-CaptivePortalPopup
        Write-Log "未配置热点，校园网 '$CampusSsid' 已在线，恢复联网探测并退出"
        exit 0
    }
    $netsNow = (& netsh.exe wlan show networks 2>$null | Out-String)
    if ($cur -eq $CampusSsid -or (Test-SsidVisible -NetworksText $netsNow -Ssid $CampusSsid)) {
        Write-Log "未配置热点且现场存在 '$CampusSsid'，直接调用 campus_connect.ps1 -ForceCampus"
        & $CampusScript -ForceCampus
        exit $LASTEXITCODE
    }
    Restore-CaptivePortalPopup
    Write-Log '未配置热点且现场未搜到校园网，恢复联网探测并退出'
    exit 0
}

$sw = [System.Diagnostics.Stopwatch]::StartNew()
$firstScanDone = $false

while ($sw.Elapsed.TotalSeconds -lt $WaitSeconds) {
    $curSsid = Get-CurrentSsid
    $nets = (& netsh.exe wlan show networks 2>$null | Out-String)
    $hotspotFound = Test-SsidVisible -NetworksText $nets -Ssid $HotspotSsid
    $campusFound  = Test-SsidVisible -NetworksText $nets -Ssid $CampusSsid
    $wiredCampus  = Test-WiredCampusUp

    if ($DryRun) {
        Write-Log "DryRun 快照：curSsid='$curSsid'，搜到热点($HotspotSsid)=$hotspotFound，搜到校园网($CampusSsid)=$campusFound，wiredCampus=$wiredCampus"
        exit 0
    }

    if ($wiredCampus) {
        Write-Log '检测到已连接有线校园网，跳过无线回退并保持当前 Wi-Fi'
        exit 0
    }

    if ($curSsid) {
        if ($curSsid -eq $HotspotSsid) {
            Set-LastModeHotspot
            Restore-CaptivePortalPopup
            Write-Log "已连接手机热点 '$HotspotSsid'，更新 LastMode=hotspot 并退出"
            exit 0
        } elseif ($curSsid -ne $CampusSsid) {
            Restore-CaptivePortalPopup
            Write-Log "检测到已连接其他 Wi-Fi '$curSsid'，恢复联网探测并退出（不干扰）"
            exit 0
        } else {
            if (Test-DirectOnline) {
                Restore-CaptivePortalPopup
                Write-Log "检测到已连接校园网 '$CampusSsid' 且已认证在线，恢复联网探测并退出"
                exit 0
            }
            if (-not $hotspotFound) {
                if (-not $firstScanDone) {
                    $firstScanDone = $true
                    Write-Log "首次扫描：当前在未认证校园网 '$CampusSsid'，暂未搜到热点='$HotspotSsid'，保持屏蔽弹窗并继续等待"
                }
                $remaining = $WaitSeconds - $sw.Elapsed.TotalSeconds
                if ($remaining -le 0) { break }
                Start-Sleep -Seconds ([Math]::Min(5, [Math]::Ceiling($remaining)))
                continue
            }
            Write-Log "当前在未认证校园网 '$CampusSsid'，但搜到手机热点 '$HotspotSsid'，优先切换至热点"
        }
    }

    if (-not $firstScanDone) {
        $firstScanDone = $true
        Write-Log "首次扫描：搜到热点=$hotspotFound，搜到校园网=$campusFound"
    }

    if ($hotspotFound) {
        Write-Log "搜到手机热点 '$HotspotSsid'，正在尝试连接..."
        & netsh.exe wlan connect name="$HotspotSsid" 2>&1 | Out-Null
        $swTry = [System.Diagnostics.Stopwatch]::StartNew()
        while ($swTry.Elapsed.TotalSeconds -lt 25) {
            Start-Sleep -Milliseconds 1000
            $checkSsid = Get-CurrentSsid
            if ($checkSsid -eq $HotspotSsid) {
                Set-LastModeHotspot
                Restore-CaptivePortalPopup
                Write-Log ("已成功连接手机热点 '$HotspotSsid' (耗时 {0:F1}s)，退出" -f $swTry.Elapsed.TotalSeconds)
                exit 0
            }
            if ($checkSsid -and $checkSsid -ne $HotspotSsid -and $checkSsid -ne $CampusSsid) {
                Restore-CaptivePortalPopup
                Write-Log "连接热点期间已连上 '$checkSsid'，恢复联网探测并退出"
                exit 0
            }
        }
        Write-Log "尝试连接 '$HotspotSsid' 25s 未成功，继续在剩余窗口内检测"
    }

    $remaining = $WaitSeconds - $sw.Elapsed.TotalSeconds
    if ($remaining -le 0) { break }
    Start-Sleep -Seconds ([Math]::Min(5, [Math]::Ceiling($remaining)))
}

if (Test-WiredCampusUp) {
    Write-Log '超时前检测到已连接有线校园网，跳过无线回退并保持当前 Wi-Fi'
    exit 0
}
$finalSsid = Get-CurrentSsid
if ($finalSsid -and $finalSsid -ne $CampusSsid) {
    if ($finalSsid -eq $HotspotSsid) { Set-LastModeHotspot }
    Restore-CaptivePortalPopup
    Write-Log "超时前已连上 '$finalSsid'，恢复联网探测并退出"
    exit 0
}
if ($finalSsid -eq $CampusSsid -and (Test-DirectOnline)) {
    Restore-CaptivePortalPopup
    Write-Log "超时前校园网 '$CampusSsid' 已认证在线，恢复联网探测并退出"
    exit 0
}

Write-Log "${WaitSeconds}s 内未搜到/未连上手机热点 '$HotspotSsid'，检查校园网..."
if ($finalSsid -ne $CampusSsid) {
    & netsh.exe wlan disconnect 2>&1 | Out-Null
    Start-Sleep -Milliseconds 800
}

$finalNets = (& netsh.exe wlan show networks 2>$null | Out-String)
if ($finalSsid -eq $CampusSsid -or (Test-SsidVisible -NetworksText $finalNets -Ssid $CampusSsid)) {
    Write-Log "现场存在 '$CampusSsid'，调用 campus_connect.ps1 -ForceCampus 自动连接与认证"
    & $CampusScript -ForceCampus
    exit $LASTEXITCODE
} else {
    Restore-CaptivePortalPopup
    Write-Log "现场未搜到 '$CampusSsid'（可能处于校外），跳过切换校园网并恢复联网探测"
    exit 0
}
