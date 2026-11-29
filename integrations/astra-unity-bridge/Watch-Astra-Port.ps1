# 实时显示每台 Astra 深度相机挂在哪个 USB 控制器上。
#
# 用途：插拔相机时盯着这个窗口，就能知道新插的口是不是真的换到了另一个
# 控制器（雷电），还是又插回了同一个 Intel USB 3.20 上。
#
# 用法：双击或 powershell -ExecutionPolicy Bypass -File Watch-Astra-Port.ps1
#       Ctrl+C 退出。

$ErrorActionPreference = 'SilentlyContinue'
$ProgressPreference = 'SilentlyContinue'

function Get-RootHub([string]$id) {
    $cur = $id
    for ($i = 0; $i -lt 8 -and $cur; $i++) {
        if ($cur -like 'USB\ROOT_HUB*') { return $cur }
        $cur = (Get-PnpDeviceProperty -InstanceId $cur -KeyName 'DEVPKEY_Device_Parent').Data
    }
    return ''
}

while ($true) {
    $lines = @()
    $depths = @(Get-CimInstance Win32_PnPEntity |
        Where-Object { $_.PNPDeviceID -like '*VID_2BC5&PID_060F&MI_00*' })

    if ($depths.Count -eq 0) {
        $lines += '没有检测到 Astra 深度相机（只有彩色不算，深度才是相机真的起来了）'
    }

    $i = 0
    $roots = @{}
    foreach ($d in $depths) {
        $i++
        $root = Get-RootHub $d.PNPDeviceID
        if ($root -like '*7&3BB613D*') { $label = '雷电控制器  ← 要的就是这个' }
        elseif ($root -like '*4&32051B5F*') { $label = 'Intel USB 3.20  ← 两台都在这里就会抢' }
        else { $label = $root }
        $roots[$root] = $true
        $lines += ('相机 ' + $i + '  ' + $label)
        $lines += ('         ' + $d.PNPDeviceID)
    }

    $lines += ''
    if ($depths.Count -ge 2 -and $roots.Count -ge 2) {
        $lines += '结论：两台在不同控制器上，带宽分开了。'
    }
    elseif ($depths.Count -ge 2) {
        $lines += '结论：两台还在同一个控制器上，插的口没换对。'
    }
    elseif ($depths.Count -eq 1) {
        $lines += '结论：只认到一台深度相机。另一台要么没插好，要么只有彩色。'
    }

    Clear-Host
    Write-Host 'Astra 接口监视（插拔相机看这里，Ctrl+C 退出）' -ForegroundColor Cyan
    Write-Host ('刷新时间 ' + (Get-Date -Format 'HH:mm:ss')) -ForegroundColor DarkGray
    Write-Host ''
    foreach ($line in $lines) {
        if ($line -like '*雷电控制器*') { Write-Host $line -ForegroundColor Green }
        elseif ($line -like '*抢*' -or $line -like '*没换对*' -or $line -like '*只认到一台*') { Write-Host $line -ForegroundColor Yellow }
        elseif ($line -like '*没有检测到*') { Write-Host $line -ForegroundColor Red }
        else { Write-Host $line }
    }
    Start-Sleep -Seconds 2
}
