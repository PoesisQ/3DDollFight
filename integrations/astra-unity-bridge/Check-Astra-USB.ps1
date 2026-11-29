# Tells you where each Astra camera is physically plugged in.
#
# Why this matters: an Astra streams depth + IR + colour over USB 2.0, roughly
# 25-40 MB/s and close to the 500 mA a single port supplies. Two cameras behind
# one hub share one upstream link and one power budget. When that is exceeded
# the SDK reports "Failed to send a USB control request" and the camera stays
# stuck until it is unplugged - the symptom this project kept hitting.
#
# The real fix is wiring: give each camera its own controller. The dual-camera
# game also works around it in software by taking colour from each camera's
# UVC interface (MJPG, ~3 MB/s) instead of the SDK's raw RGB (~16 MB/s), which
# is what stops the second preview from turning black.

$ErrorActionPreference = 'Continue'
$ProgressPreference = 'SilentlyContinue'

function Get-Chain([string]$id) {
    $chain = @()
    while ($id) {
        $device = Get-PnpDevice -InstanceId $id -ErrorAction SilentlyContinue
        if (-not $device) { break }
        $chain += [PSCustomObject]@{ Id = $id; Name = $device.FriendlyName }
        $id = (Get-PnpDeviceProperty -InstanceId $id -KeyName 'DEVPKEY_Device_Parent' -ErrorAction SilentlyContinue).Data
    }
    return $chain
}

# One entry per depth sensor; the colour interface rides on the same device.
$depths = @(Get-PnpDevice -PresentOnly | Where-Object { $_.InstanceId -like 'USB\VID_2BC5&PID_060F&MI_00*' })

if ($depths.Count -eq 0) {
    Write-Output '[X] 没有检测到 Astra 深度相机，检查 USB 线。'
    exit 0
}

$report = @()
$index = 0
foreach ($depth in $depths) {
    $index++
    $chain = Get-Chain $depth.InstanceId
    $hub = $chain | Where-Object { $_.Id -like 'USB\VID_*' -and $_.Id -notlike '*2BC5*' } | Select-Object -First 1
    $root = $chain | Where-Object { $_.Id -like 'USB\ROOT_HUB*' } | Select-Object -First 1
    $controller = $chain | Where-Object { $_.Id -like 'PCI\*' } | Select-Object -First 1
    $report += [PSCustomObject]@{
        Camera     = "相机 $index  ($($depth.InstanceId))"
        # Every Astra hides its own Genesys hub (VID_05E3&PID_0608), so the two
        # hubs being distinct is normal and says nothing about bandwidth. What
        # matters is whether both hubs hang off the *same* root hub: that is
        # one 480 Mbps USB 2.0 bus and one power budget for both cameras.
        # Group on the full hub id - trimming the port suffix (as this script
        # used to) collapses 5&274d72c6&0&2 and 5&274d72c6&0&6 into "one hub",
        # which reports the wrong problem.
        HubKey     = if ($hub) { $hub.Id } else { '' }
        Hub        = if ($hub) { $hub.Id } else { '(直连主机，无外接集线器)' }
        RootHub    = if ($root) { $root.Id } else { '未知' }
        Controller = if ($controller) { $controller.Name } else { '未知' }
    }
}

Write-Output ''
foreach ($row in $report) {
    Write-Output $row.Camera
    Write-Output ('   集线器  : ' + $row.Hub)
    Write-Output ('   根集线器: ' + $row.RootHub)
    Write-Output ('   控制器  : ' + $row.Controller)
    Write-Output ''
}

if ($report.Count -ge 2) {
    $hubGroups = $report | Group-Object HubKey | Where-Object { $_.Count -gt 1 }
    $rootGroups = $report | Group-Object RootHub | Where-Object { $_.Count -gt 1 }

    if ($hubGroups) {
        Write-Output '[X] 两台相机接在同一个 USB 集线器上。'
        Write-Output '    这个集线器只有一条 480 Mbps 上行链路和一份供电，两台 Astra 的深度流'
        Write-Output '    已经把它占满，再各开一路彩色就只会有先开的那台有画面，另一台整帧全黑。'
        Write-Output '    机箱前面板的两个 USB 口通常都挂在这同一个内建 hub 上，换前面板的另一个'
        Write-Output '    口没有用。-> 把其中一台插到机箱后面（主板直连）的口。'
    }
    elseif ($rootGroups) {
        Write-Output '[!] 两台相机各自带内部 hub，但都插在同一个根集线器上（同一条 USB 2.0 总线）。'
        Write-Output '    480 Mbps 和一份供电由两台共抢：先开流的那台正常，另一台可能连 USB'
        Write-Output '    控制请求都发不出去（set_joint_features failed, status 5），桥进程随即'
        Write-Output '    退出 —— 表现就是少一个摄像头窗口、那一侧的骨架和手部也没有。'
        Write-Output '    修法是物理的：把其中一台换到另一个 USB 控制器上。'
        $hosts = @(Get-PnpDevice -PresentOnly -Class USB -ErrorAction SilentlyContinue |
            Where-Object { $_.FriendlyName -like '*主机控制器*' })
        if ($hosts.Count -ge 2) {
            Write-Output ('    本机有 ' + $hosts.Count + ' 个控制器，把一台换到另一组口（通常是 USB-C / 雷电口）：')
            foreach ($h in $hosts) { Write-Output ('      - ' + $h.FriendlyName) }
        }
    }
    else {
        Write-Output '[OK] 两台相机在不同的 USB 控制器上，带宽和供电互不影响。'
    }
}
else {
    Write-Output '[!] 只检测到一台 Astra 相机，双人模式需要两台。'
}
