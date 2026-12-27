# =====================================================================
#  Hotkey Customizer Campus Connect (Portable Edition)
#    All machine/user settings are read from campus_config.json in $BaseDir.
#    Passwords are stored DPAPI-encrypted (LocalMachine scope) and never logged.
# =====================================================================

param(
    [switch]$ForceCampus,
    [switch]$WiredConnect,
    [string]$WiredIp = '',
    [int]$WiredIfIndex = 0,
    [switch]$WiredDisconnect
)

$ErrorActionPreference = 'Continue'
try {
    [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
    $OutputEncoding = [System.Text.Encoding]::UTF8
} catch {}

# ---------- 动态配置加载 ----------
$BaseDir         = Split-Path -Parent $MyInvocation.MyCommand.Path
$CampusCfgPath   = Join-Path $BaseDir 'campus_config.json'
$LogFile         = Join-Path $BaseDir 'campus_connect.log'
$StateFile       = Join-Path $BaseDir 'campus_state.json'
$NcsiPolKey      = 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\NetworkConnectivityStatusIndicator'
$NlaIntKey       = 'HKLM:\SYSTEM\CurrentControlSet\Services\NlaSvc\Parameters\Internet'

$TargetSsid           = ''
$DefaultHotspot       = ''
$PortalHost           = ''
$DefaultPortalIp      = ''
$DefaultAcName        = ''
$DefaultNasIp         = ''
$SuppressCaptivePopup = $true
$CfgUserId            = ''
$CfgPasswdB64         = ''

if (Test-Path $CampusCfgPath) {
    try {
        $cc = [System.IO.File]::ReadAllText($CampusCfgPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json
        if ($cc.CampusSsid) { $TargetSsid = [string]$cc.CampusSsid }
        if ($null -ne $cc.HotspotSsid) { $DefaultHotspot = [string]$cc.HotspotSsid }
        if ($cc.PortalHost) { $PortalHost = [string]$cc.PortalHost }
        if ($cc.PortalIp) { $DefaultPortalIp = [string]$cc.PortalIp }
        if ($cc.AcName) { $DefaultAcName = [string]$cc.AcName }
        if ($cc.NasIp) { $DefaultNasIp = [string]$cc.NasIp }
        if ($null -ne $cc.SuppressCaptivePopup) { $SuppressCaptivePopup = [bool]$cc.SuppressCaptivePopup }
        if ($cc.UserId) { $CfgUserId = [string]$cc.UserId }
        if ($cc.PasswordDpapiBase64) { $CfgPasswdB64 = [string]$cc.PasswordDpapiBase64 }
    } catch {}
}

function Write-Log {
    param([string]$Message)
    $line = '[{0}] {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff'), $Message
    try {
        Add-Content -Path $LogFile -Value $line -Encoding UTF8
        $fi = Get-Item -Path $LogFile -EA 0
        if ($fi -and $fi.Length -gt 131072) {
            $tail = Get-Content -Path $LogFile -Tail 200 -Encoding UTF8
            Set-Content -Path $LogFile -Value $tail -Encoding UTF8
        }
    } catch {}
}

function Suppress-CaptivePortalPopup {
    if (-not $SuppressCaptivePopup) { return }
    try {
        if (-not (Test-Path $NcsiPolKey)) {
            New-Item -Path $NcsiPolKey -Force -ErrorAction Stop | Out-Null
        }
        Set-ItemProperty -Path $NcsiPolKey -Name 'FKeyHubTempSuppress' -Value 1 -Type DWord -ErrorAction Stop
        Set-ItemProperty -Path $NcsiPolKey -Name 'NoActiveProbe' -Value 1 -Type DWord -ErrorAction Stop
        if (Test-Path $NlaIntKey) {
            Set-ItemProperty -Path $NlaIntKey -Name 'EnableActiveProbing' -Value 0 -Type DWord -ErrorAction Stop
        }
        Write-Log '已临时屏蔽 Windows 联网探测弹窗 (NoActiveProbe=1, EnableActiveProbing=0)'
    } catch {
        Write-Log "临时屏蔽弹窗失败（可能需要管理员权限）: $($_.Exception.Message)"
    }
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

function Get-CampusCredentials {
    $uid = $CfgUserId
    $pwdPlain = ''
    if ($CfgPasswdB64) {
        try {
            Add-Type -AssemblyName System.Security
            $enc = [Convert]::FromBase64String($CfgPasswdB64)
            $dec = [System.Security.Cryptography.ProtectedData]::Unprotect(
                $enc,
                $null,
                [System.Security.Cryptography.DataProtectionScope]::LocalMachine)
            $pwdPlain = [System.Text.Encoding]::UTF8.GetString($dec)
        } catch {
            Write-Log "解密 campus_config.json 中的 DPAPI 密码失败: $($_.Exception.Message)"
        }
    }
    if ($uid -and $pwdPlain) {
        return @{ UserId = $uid; Passwd = $pwdPlain }
    }
    return $null
}

function Show-Toast {
    param([string]$Title, [string]$Text, [string]$Kind = 'Info')
    try {
        Add-Type -AssemblyName System.Windows.Forms
        Add-Type -AssemblyName System.Drawing
        $ni = New-Object System.Windows.Forms.NotifyIcon
        if ($Kind -eq 'Warning') {
            $ni.Icon = [System.Drawing.SystemIcons]::Warning
            $tipIcon = [System.Windows.Forms.ToolTipIcon]::Warning
        } elseif ($Kind -eq 'Error') {
            $ni.Icon = [System.Drawing.SystemIcons]::Error
            $tipIcon = [System.Windows.Forms.ToolTipIcon]::Error
        } else {
            $ni.Icon = [System.Drawing.SystemIcons]::Information
            $tipIcon = [System.Windows.Forms.ToolTipIcon]::Info
        }
        $ni.Visible = $true
        $ni.ShowBalloonTip(2200, $Title, $Text, $tipIcon)
        Start-Sleep -Milliseconds 2200
        $ni.Visible = $false
        $ni.Dispose()
    } catch {}
}

function Load-State {
    if (Test-Path $StateFile) {
        try {
            $s = Get-Content -Path $StateFile -Raw -Encoding UTF8 | ConvertFrom-Json
            return @{
                HotspotSsid = if ($DefaultHotspot) { $DefaultHotspot } elseif ($s.HotspotSsid) { [string]$s.HotspotSsid } else { '' }
                LastMode    = if ($s.LastMode) { [string]$s.LastMode } else { 'hotspot' }
            }
        } catch {}
    }
    return @{
        HotspotSsid = $DefaultHotspot
        LastMode    = 'hotspot'
    }
}

function Save-State {
    param([hashtable]$State)
    try {
        $json = $State | ConvertTo-Json
        [System.IO.File]::WriteAllText($StateFile, $json, (New-Object System.Text.UTF8Encoding($false)))
    } catch {
        Write-Log "保存状态文件失败: $($_.Exception.Message)"
    }
}

function Get-CurrentSsid {
    $out = (& netsh.exe wlan show interfaces 2>$null | Out-String)
    if ($out -match '(?m)^\s*SSID\s*:\s*(.+?)\s*$') {
        return $Matches[1].Trim()
    }
    return ''
}

function Get-WlanIPv4List {
    $list = New-Object System.Collections.Generic.List[string]
    try {
        foreach ($nic in [System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
            if ($nic.Name -eq 'WLAN' -and $nic.OperationalStatus -eq [System.Net.NetworkInformation.OperationalStatus]::Up) {
                foreach ($ua in $nic.GetIPProperties().UnicastAddresses) {
                    if ($ua.Address.AddressFamily -eq [System.Net.Sockets.AddressFamily]::InterNetwork) {
                        $ip = $ua.Address.ToString()
                        if ($ip -notlike '127.*' -and $ip -notlike '169.254.*') {
                            $list.Add($ip)
                        }
                    }
                }
            }
        }
    } catch {}
    return $list
}

function Get-WlanCampusIPv4 {
    $ips = Get-WlanIPv4List
    foreach ($ip in $ips) { if ($ip -like '10.*') { return $ip } }
    foreach ($ip in $ips) { if ($ip -notlike '172.20.10.*') { return $ip } }
    return ''
}

function Get-WlanHotspotIPv4 {
    $ips = Get-WlanIPv4List
    foreach ($ip in $ips) { if ($ip -notlike '10.*') { return $ip } }
    return ''
}

function Test-DirectOnline {
    param([string]$InterfaceIp = '')
    $ifArgs = if ($InterfaceIp) { @('--interface', $InterfaceIp) } else { @() }
    $c1 = (& curl.exe @ifArgs -s --ipv4 --noproxy '*' --connect-timeout 2 --max-time 2 -o NUL -w '%{http_code}' http://connect.rom.miui.com/generate_204 2>$null | Select-Object -First 1)
    if ($c1 -eq '204') { return $true }
    $c2 = (& curl.exe @ifArgs -s --ipv4 --noproxy '*' --connect-timeout 2 --max-time 3 -o NUL -w '%{http_code}' https://www.baidu.com 2>$null | Select-Object -First 1)
    if ($c2 -eq '200') { return $true }
    return $false
}

function Capture-PortalFromIpProbe {
    param([string]$InterfaceIp = '')
    $ifArgs = if ($InterfaceIp) { @('--interface', $InterfaceIp) } else { @() }
    $hdr = Join-Path $env:TEMP ('fkc_h_' + [guid]::NewGuid().ToString('N') + '.txt')
    $body = Join-Path $env:TEMP ('fkc_b_' + [guid]::NewGuid().ToString('N') + '.txt')
    try {
        & curl.exe @ifArgs -s --ipv4 --noproxy '*' --connect-timeout 2 --max-time 3 -D $hdr -o $body http://1.1.1.1/ 2>$null | Out-Null
        $combined = ''
        if (Test-Path $hdr) { $combined += [System.IO.File]::ReadAllText($hdr) + "`n" }
        if (Test-Path $body) { $combined += [System.IO.File]::ReadAllText($body) }
        if ($combined -match '(https?://[^\s"''<>]+webauth\.do\?[^\s"''<>]+)') {
            return $Matches[1].Trim()
        }
        return ''
    } finally {
        Remove-Item $hdr, $body -Force -EA 0
    }
}

function Set-WiredRoutePriority {
    param([int]$IfIndex)
    if ($IfIndex -le 0) { return }
    try {
        Set-NetIPInterface -InterfaceIndex $IfIndex -AddressFamily IPv4 -InterfaceMetric 5 -ErrorAction SilentlyContinue
        Get-NetRoute -InterfaceIndex $IfIndex -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue |
            Where-Object { $_.RouteMetric -gt 5 } |
            ForEach-Object { Set-NetRoute -InputObject $_ -RouteMetric 0 -ErrorAction SilentlyContinue }
        $wRoute = Get-NetRoute -InterfaceIndex $IfIndex -DestinationPrefix '0.0.0.0/0' -EA 0 | Select-Object -First 1
        $wlanRoute = Get-NetRoute -InterfaceAlias 'WLAN' -DestinationPrefix '0.0.0.0/0' -EA 0 | Select-Object -First 1
        $wEff = if ($wRoute) { $wRoute.RouteMetric + $wRoute.InterfaceMetric } else { -1 }
        $wlanEff = if ($wlanRoute) { $wlanRoute.RouteMetric + $wlanRoute.InterfaceMetric } else { -1 }
        Write-Log "已设置插线优先走有线校园网线路 (WiredIfIndex=$IfIndex EffectiveMetric=$wEff, WLAN EffectiveMetric=$wlanEff，Wi-Fi 保持连接)"
    } catch {
        Write-Log "设置有线接口跃点数失败: $($_.Exception.Message)"
    }
}

function Test-IsCampusWiredNetwork {
    param([int]$IfIndex, [string]$Ip)
    $pName = ''
    if ($IfIndex -gt 0) {
        for ($i = 0; $i -lt 6; $i++) {
            $p = Get-NetConnectionProfile -InterfaceIndex $IfIndex -EA 0 | Select-Object -First 1
            if (-not $p) { break }
            $pName = [string]$p.Name
            if ($pName -and $pName -notmatch '正在识别|Identifying') { break }
            Start-Sleep -Milliseconds 500
        }
    }
    if ($TargetSsid -and $pName -like "*$TargetSsid*") {
        return @{ IsCampus = $true; ProfileName = $pName; PortalUrl = '' }
    }
    if ($Ip -like '10.*') {
        $pUrl = Capture-PortalFromIpProbe -InterfaceIp $Ip
        if ($pUrl) {
            return @{ IsCampus = $true; ProfileName = $pName; PortalUrl = $pUrl }
        }
        if ($DefaultPortalIp) {
            $code = (& curl.exe -sk --ipv4 --noproxy '*' --interface $Ip --connect-timeout 2 -m 3 -o NUL -w '%{http_code}' "https://$DefaultPortalIp/" 2>$null | Select-Object -First 1)
            if ($code -and $code -ne '000') {
                return @{ IsCampus = $true; ProfileName = $pName; PortalUrl = '' }
            }
        }
    }
    return @{ IsCampus = $false; ProfileName = $pName; PortalUrl = '' }
}

function Get-AdapterIPv4ByIfIndex {
    param([int]$IfIndex)
    if ($IfIndex -le 0) { return '' }
    try {
        foreach ($nic in [System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
            $props = $nic.GetIPProperties()
            $v4 = $null
            try { $v4 = $props.GetIPv4Properties() } catch {}
            if ($v4 -and $v4.Index -eq $IfIndex) {
                foreach ($ua in $props.UnicastAddresses) {
                    if ($ua.Address.AddressFamily -eq [System.Net.Sockets.AddressFamily]::InterNetwork) {
                        $ip = $ua.Address.ToString()
                        if ($ip -notlike '127.*' -and $ip -notlike '169.254.*') {
                            return $ip
                        }
                    }
                }
            }
        }
    } catch {}
    return ''
}

function Submit-PortalAuth {
    param([string]$HostName, [string]$PortalIp, [string]$UrlParam, [string]$UserId, [string]$Passwd, [string]$InterfaceIp = '')
    $authUrl = "https://$HostName/webauth.do?$UrlParam"
    $resolveArgs = @('--ipv4', '--noproxy', '*')
    if ($PortalIp) {
        $resolveArgs += @('--resolve', ("{0}:443:{1}" -f $HostName, $PortalIp))
    }
    if ($InterfaceIp) { $resolveArgs += @('--interface', $InterfaceIp) }
    $cookieFile = Join-Path $env:TEMP ('fkc_ck_' + [guid]::NewGuid().ToString('N') + '.txt')
    $respFile = Join-Path $env:TEMP ('fkc_rp_' + [guid]::NewGuid().ToString('N') + '.html')
    try {
        & curl.exe @resolveArgs -sk --connect-timeout 3 -m 5 -c $cookieFile -o NUL -A 'Mozilla/5.0' $authUrl 2>$null
        $fields = @(
            'scheme=https',
            "serverIp=$HostName`:443",
            'hostIp=http://127.0.0.1:8446/',
            'loginType=',
            'auth_type=0',
            'isBindMac1=0',
            'pageid=201',
            'listwxauth=0',
            'listtwiceauth=0',
            'templatetype=1',
            'listbindmac=0',
            'recordmac=0',
            'isRemind=1',
            "urlParameter=$UrlParam",
            "userId=$UserId",
            "passwd=$Passwd"
        )
        $curlArgs = @('-sk', '--connect-timeout', '3', '-m', '6', '-b', $cookieFile, '-c', $cookieFile, '-A', 'Mozilla/5.0',
                      '-o', $respFile, '-w', '%{http_code}') + $resolveArgs
        foreach ($f in $fields) { $curlArgs += @('--data-urlencode', $f) }
        $curlArgs += $authUrl

        $httpCode = (& curl.exe @curlArgs 2>$null | Select-Object -First 1)
        $snippet = ''
        $okFlag = $false
        if (Test-Path $respFile) {
            $bytes = [System.IO.File]::ReadAllBytes($respFile)
            $html = [System.Text.Encoding]::UTF8.GetString($bytes)
            if ($html -match '\uFFFD') { $html = [System.Text.Encoding]::GetEncoding('GB18030').GetString($bytes) }
            if ($html -match 'LOGINSUCC|认证成功|成功登录|已在线') { $okFlag = $true }
            $plain = ($html -replace '<script[\s\S]*?</script>', ' ' -replace '<style[\s\S]*?</style>', ' ' -replace '<[^>]+>', ' ' -replace '\s+', ' ').Trim()
            if ($plain.Length -gt 140) { $plain = $plain.Substring(0, 140) }
            $snippet = $plain.Replace($Passwd, '***')
        }
        return @{ Http = $httpCode; Ok = $okFlag; Snippet = $snippet }
    } finally {
        Remove-Item $cookieFile, $respFile -Force -EA 0
    }
}

# ---------- 主流程（Mutex 防止连按 F10 并发重入） ----------
$createdNew = $false
$mutex = New-Object System.Threading.Mutex($true, 'Local\FKeyHub_CampusConnect', [ref]$createdNew)
if (-not $createdNew) {
    Write-Log '已有切换任务在执行，本次触发忽略'
    exit 0
}

try {
    $swTotal = [System.Diagnostics.Stopwatch]::StartNew()
    $state = Load-State
    $curSsid = Get-CurrentSsid

    if ($WiredConnect) {
        if (-not $WiredIp -and $WiredIfIndex -gt 0) {
            $WiredIp = Get-AdapterIPv4ByIfIndex -IfIndex $WiredIfIndex
        }
        if (-not $WiredIp) {
            Write-Log "错误：未获取到有线网卡 IPv4 (IfIndex=$WiredIfIndex)"
            exit 1
        }
        $chk = Test-IsCampusWiredNetwork -IfIndex $WiredIfIndex -Ip $WiredIp
        if (-not $chk.IsCampus) {
            Write-Log "检测到有线网络但非校园网 (IfIndex=$WiredIfIndex, IP=$WiredIp, Profile='$($chk.ProfileName)')，跳过处理"
            exit 10
        }
        Write-Log "===== [有线校园网插入] IfIndex=$WiredIfIndex IP=$WiredIp Profile='$($chk.ProfileName)' 当前Wi-Fi='$curSsid' ====="
        if ($curSsid -and $curSsid -ne $TargetSsid) {
            $state.HotspotSsid = $curSsid
        }

        Set-WiredRoutePriority -IfIndex $WiredIfIndex
        Suppress-CaptivePortalPopup

        $state.LastMode = 'campus_wired'
        Save-State -State $state

        $online = Test-DirectOnline -InterfaceIp $WiredIp
        if ($online) {
            Write-Log "有线校园网当前已可直连外网 ($WiredIp)"
        } else {
            $cred = Get-CampusCredentials
            if (-not $cred) {
                Write-Log '错误：未配置校园网账号密码（请在配置器 F10 页填写）'
                Show-Toast -Title 'Hotkey Customizer' -Text '未配置校园网账号密码，可在配置器 F10 页填写' -Kind 'Error'
                exit 2
            }

            $portalUrl = if ($chk.PortalUrl) { $chk.PortalUrl } else { Capture-PortalFromIpProbe -InterfaceIp $WiredIp }
            $authHost = $PortalHost
            $authParam = "wlanuserip=$WiredIp&wlanacname=$DefaultAcName&nasip=$DefaultNasIp"
            if ($portalUrl -and $portalUrl -match '^https?://([^/\?]+)/webauth\.do\?(.+)$') {
                $authHost = $Matches[1]
                $authParam = $Matches[2]
                Write-Log "有线捕获跳转门户: https://$authHost/webauth.do?$authParam"
            }

            $res = Submit-PortalAuth -HostName $authHost -PortalIp $DefaultPortalIp -UrlParam $authParam -UserId $cred.UserId -Passwd $cred.Passwd -InterfaceIp $WiredIp
            Write-Log "有线直连认证 #1 ($DefaultPortalIp) HTTP=$($res.Http) OK=$($res.Ok) 响应=$($res.Snippet)"

            if ($res.Http -ne '200' -or -not $res.Ok) {
                Start-Sleep -Milliseconds 600
                $defaultParam = "wlanuserip=$WiredIp&wlanacname=$DefaultAcName&nasip=$DefaultNasIp"
                $res = Submit-PortalAuth -HostName $PortalHost -PortalIp $DefaultPortalIp -UrlParam $defaultParam -UserId $cred.UserId -Passwd $cred.Passwd -InterfaceIp $WiredIp
                Write-Log "有线直连认证 #2 ($DefaultPortalIp) HTTP=$($res.Http) OK=$($res.Ok) 响应=$($res.Snippet)"
            }

            & ipconfig.exe /flushdns | Out-Null
            for ($i = 1; $i -le 6; $i++) {
                if (Test-DirectOnline -InterfaceIp $WiredIp) {
                    $online = $true
                    Write-Log "有线外网已连通 (认证后 ${i}s)"
                    break
                }
                Start-Sleep -Seconds 1
            }
        }

        if ($online) {
            Restore-CaptivePortalPopup
            Write-Log "===== 完成 [有线校园网] (总耗时 $($swTotal.Elapsed.TotalSeconds.ToString('F1'))s，Wi-Fi 保持) ====="
            Show-Toast -Title 'Hotkey Customizer' -Text "有线校园网已认证 ($WiredIp)，走有线线路，Wi-Fi 保持连接" -Kind 'Info'
            exit 0
        } else {
            Write-Log '有线校园网尚未通过认证，保持屏蔽 Windows 强制门户浏览器弹窗'
            Write-Log "===== 完成 [有线校园网-待手动验证] (总耗时 $($swTotal.Elapsed.TotalSeconds.ToString('F1'))s，Wi-Fi 保持) ====="
            Show-Toast -Title 'Hotkey Customizer' -Text '有线校园网自动认证未通过，可打开浏览器验证' -Kind 'Warning'
            exit 3
        }
    }

    if ($WiredDisconnect) {
        $hs = if ($state.HotspotSsid) { $state.HotspotSsid } else { $DefaultHotspot }
        Write-Log "===== [有线校园网拔出] 当前Wi-Fi='$curSsid' -> 目标热点='$hs' ====="

        if ([string]::IsNullOrWhiteSpace($hs)) {
            $state.LastMode = 'hotspot'
            Save-State -State $state
            Write-Log '未配置手机热点名称'
            Show-Toast -Title 'Hotkey Customizer' -Text '未配置手机热点名称，请在配置器 F10 页填写热点名称' -Kind 'Warning'
            exit 4
        }

        $hsReady = $false
        if ($curSsid -eq $hs) {
            $hsReady = $true
            Write-Log "Wi-Fi 仍保持连接在手机热点 '$hs'，直接恢复走无线热点"
        } else {
            & netsh.exe wlan show networks 2>&1 | Out-Null
            & netsh.exe wlan connect name="$hs" 2>&1 | Out-Null

            $hsIp = ''
            $hsConnectedAt = -1.0
            $lastRetrySec = 0.0
            $swHs = [System.Diagnostics.Stopwatch]::StartNew()
            while ($swHs.Elapsed.TotalSeconds -lt 45) {
                $nowSsid = Get-CurrentSsid
                if ($nowSsid -eq $hs) {
                    if ($hsConnectedAt -lt 0) { $hsConnectedAt = $swHs.Elapsed.TotalSeconds }
                    $ip = Get-WlanHotspotIPv4
                    if ($ip) { $hsIp = $ip; break }
                    if (($swHs.Elapsed.TotalSeconds - $hsConnectedAt) -ge 3) {
                        $hsIp = '(关联已就绪)'
                        break
                    }
                } elseif (-not $nowSsid -and ($swHs.Elapsed.TotalSeconds - $lastRetrySec) -ge 8) {
                    $lastRetrySec = $swHs.Elapsed.TotalSeconds
                    Write-Log ("{0:F0}s 仍未关联到 '$hs'，刷新扫描并补发连接命令" -f $lastRetrySec)
                    & netsh.exe wlan show networks 2>&1 | Out-Null
                    & netsh.exe wlan connect name="$hs" 2>&1 | Out-Null
                }
                Start-Sleep -Milliseconds 400
            }
            $hsReady = [bool]$hsIp
            if ($hsReady) {
                Write-Log "已切回热点: SSID=$hs IP=$hsIp (耗时 $($swHs.Elapsed.TotalSeconds.ToString('F1'))s)"
            } else {
                Write-Log "警告：45s 内未连上热点 '$hs' (curSsid='$(Get-CurrentSsid)')"
            }
        }

        $state.LastMode = 'hotspot'
        Save-State -State $state

        if ($hsReady) {
            Restore-CaptivePortalPopup
            Write-Log "===== 完成 [有线拔出->热点] (总耗时 $($swTotal.Elapsed.TotalSeconds.ToString('F1'))s) ====="
            Show-Toast -Title 'Hotkey Customizer' -Text "网线已拔下，已使用手机热点 $hs" -Kind 'Info'
            exit 0
        } else {
            Show-Toast -Title 'Hotkey Customizer' -Text "网线已拔下，热点 $hs 暂未连上（请确认热点已开启）" -Kind 'Warning'
            exit 4
        }
    }

    $goHotspot = $false
    if (-not $ForceCampus -and $TargetSsid -and $curSsid -eq $TargetSsid) {
        if ($state.LastMode -in @('campus', 'campus_wired')) {
            $goHotspot = $true
        } elseif (Test-DirectOnline) {
            $goHotspot = $true
        }
    }

    if ($goHotspot) {
        $hs = if ($state.HotspotSsid) { $state.HotspotSsid } else { $DefaultHotspot }
        if ([string]::IsNullOrWhiteSpace($hs)) {
            Write-Log '未配置手机热点名称，无法自动切换热点'
            Show-Toast -Title 'Hotkey Customizer' -Text '未配置手机热点名称，请在配置器 F10 页填写热点名称' -Kind 'Warning'
            exit 4
        }

        Write-Log "===== [切回热点] '$TargetSsid' -> '$hs' ====="
        & netsh.exe wlan show networks 2>&1 | Out-Null
        & netsh.exe wlan connect name="$hs" 2>&1 | Out-Null

        $hsIp = ''
        $hsConnectedAt = -1.0
        $lastRetrySec = 0.0
        $swHs = [System.Diagnostics.Stopwatch]::StartNew()
        while ($swHs.Elapsed.TotalSeconds -lt 45) {
            $nowSsid = Get-CurrentSsid
            if ($nowSsid -eq $hs) {
                if ($hsConnectedAt -lt 0) { $hsConnectedAt = $swHs.Elapsed.TotalSeconds }
                $ip = Get-WlanHotspotIPv4
                if ($ip) { $hsIp = $ip; break }
                if (($swHs.Elapsed.TotalSeconds - $hsConnectedAt) -ge 3) {
                    $hsIp = '(关联已就绪)'
                    break
                }
            } elseif (-not $nowSsid -and ($swHs.Elapsed.TotalSeconds - $lastRetrySec) -ge 8) {
                $lastRetrySec = $swHs.Elapsed.TotalSeconds
                Write-Log ("{0:F0}s 仍未关联到 '$hs'，刷新扫描并补发连接命令" -f $lastRetrySec)
                & netsh.exe wlan show networks 2>&1 | Out-Null
                & netsh.exe wlan connect name="$hs" 2>&1 | Out-Null
            }
            Start-Sleep -Milliseconds 400
        }

        if (-not $hsIp) {
            $finalSsid = Get-CurrentSsid
            if ($finalSsid -ne $TargetSsid) {
                Write-Log "警告：45s 内未连上热点 '$hs' (curSsid='$finalSsid')，但已离开校园网"
                Restore-CaptivePortalPopup
                $state.LastMode = 'hotspot'
                Save-State -State $state
                Show-Toast -Title 'Hotkey Customizer' -Text "热点 $hs 暂未连上（请确认热点已开启）" -Kind 'Warning'
                exit 4
            }
            Write-Log "警告：45s 内未连上热点 '$hs' (仍在校园网 '$finalSsid')，保持当前状态"
            Show-Toast -Title 'Hotkey Customizer' -Text "未能连接热点 $hs（请确认热点已开启）" -Kind 'Warning'
            exit 4
        }
        Write-Log "已切回热点: SSID=$hs IP=$hsIp (耗时 $($swHs.Elapsed.TotalSeconds.ToString('F1'))s)"

        Restore-CaptivePortalPopup
        $state.LastMode = 'hotspot'
        Save-State -State $state
        Write-Log "===== 完成 [切回热点] (总耗时 $($swTotal.Elapsed.TotalSeconds.ToString('F1'))s) ====="
        Show-Toast -Title 'Hotkey Customizer' -Text "已切回热点 $hs" -Kind 'Info'
        exit 0
    } else {
        if ([string]::IsNullOrWhiteSpace($TargetSsid)) {
            Write-Log '错误：未配置校园网 Wi-Fi 名称（请在配置器 F10 页填写）'
            Show-Toast -Title 'Hotkey Customizer' -Text '未配置校园网 Wi-Fi 名称，请在配置器 F10 页填写' -Kind 'Warning'
            exit 2
        }
        Write-Log "===== [连接校园网] 当前='$curSsid' ====="

        if ($curSsid -ne $TargetSsid -and ($curSsid -or $state.LastMode -notin @('campus', 'campus_wired') -or $ForceCampus)) {
            if ($curSsid) {
                $state.HotspotSsid = $curSsid
            }
            Save-State -State $state
            Write-Log "已记忆切入前热点: Hotspot='$($state.HotspotSsid)'"
        }

        Suppress-CaptivePortalPopup

        if ($curSsid -ne $TargetSsid) {
            & netsh.exe wlan connect name="$TargetSsid" 2>&1 | Out-Null
        }

        $liveIp = ''
        $swConn = [System.Diagnostics.Stopwatch]::StartNew()
        while ($swConn.Elapsed.TotalSeconds -lt 35) {
            if ((Get-CurrentSsid) -eq $TargetSsid) {
                $ip = Get-WlanCampusIPv4
                if ($ip) { $liveIp = $ip; break }
            }
            Start-Sleep -Milliseconds 400
        }

        if (-not $liveIp) {
            Write-Log "错误：35s 内未获取到 $TargetSsid 的有效 IPv4 (curSsid=$(Get-CurrentSsid))"
            Show-Toast -Title 'Hotkey Customizer' -Text "未获取到 $TargetSsid 的 IP" -Kind 'Warning'
            exit 1
        }
        Write-Log "已就绪: SSID=$TargetSsid IP=$liveIp (耗时 $($swConn.Elapsed.TotalSeconds.ToString('F1'))s)"

        $state.LastMode = 'campus'
        Save-State -State $state

        $cred = Get-CampusCredentials
        if (-not $cred) {
            Write-Log '错误：未配置校园网账号密码（请在配置器 F10 页填写）'
            Show-Toast -Title 'Hotkey Customizer' -Text '未配置校园网账号密码，可在配置器 F10 页填写' -Kind 'Error'
            exit 2
        }

        $urlParam = "wlanuserip=$liveIp&wlanacname=$DefaultAcName&nasip=$DefaultNasIp"
        $res = Submit-PortalAuth -HostName $PortalHost -PortalIp $DefaultPortalIp -UrlParam $urlParam -UserId $cred.UserId -Passwd $cred.Passwd
        Write-Log "直连认证 #1 ($DefaultPortalIp) HTTP=$($res.Http) OK=$($res.Ok) 响应=$($res.Snippet)"

        if ($res.Http -ne '200') {
            $portalUrl = Capture-PortalFromIpProbe
            $retryHost = $PortalHost
            $retryParam = $urlParam
            if ($portalUrl -and $portalUrl -match '^https?://([^/\?]+)/webauth\.do\?(.+)$') {
                $retryHost = $Matches[1]
                $retryParam = $Matches[2]
                Write-Log "捕获跳转门户: https://$retryHost/webauth.do?$retryParam"
            }
            $retryIp = $DefaultPortalIp
            try {
                $dnsRec = Resolve-DnsName -Name $retryHost -Type A -ErrorAction Stop | Where-Object { $_.Type -eq 'A' -and $_.IPAddress } | Select-Object -First 1
                if ($dnsRec) { $retryIp = [string]$dnsRec.IPAddress }
            } catch {}
            Start-Sleep -Milliseconds 600
            $res = Submit-PortalAuth -HostName $retryHost -PortalIp $retryIp -UrlParam $retryParam -UserId $cred.UserId -Passwd $cred.Passwd
            Write-Log "直连认证 #2 ($retryIp) HTTP=$($res.Http) OK=$($res.Ok) 响应=$($res.Snippet)"
        }

        & ipconfig.exe /flushdns | Out-Null
        $online = $false
        for ($i = 1; $i -le 6; $i++) {
            if (Test-DirectOnline) {
                $online = $true
                Write-Log "外网已连通 (认证后 ${i}s)"
                break
            }
            Start-Sleep -Seconds 1
        }

        if ($online) {
            Restore-CaptivePortalPopup
            Write-Log "===== 完成 [连接校园网] (总耗时 $($swTotal.Elapsed.TotalSeconds.ToString('F1'))s) ====="
            Show-Toast -Title 'Hotkey Customizer' -Text "已连接 $TargetSsid 并通过认证" -Kind 'Info'
            exit 0
        } else {
            Write-Log '无线校园网尚未通过认证，保持屏蔽 Windows 强制门户浏览器弹窗'
            Write-Log "===== 完成 [连接校园网-待手动验证] (总耗时 $($swTotal.Elapsed.TotalSeconds.ToString('F1'))s) ====="
            Show-Toast -Title 'Hotkey Customizer' -Text '自动认证未通过，已屏蔽弹窗，可打开浏览器验证' -Kind 'Warning'
            exit 3
        }
    }
} catch {
    Write-Log "FATAL: $($_.Exception.Message) @ line $($_.InvocationInfo.ScriptLineNumber)"
    exit 9
} finally {
    try { $mutex.ReleaseMutex() } catch {}
    $mutex.Dispose()
}
