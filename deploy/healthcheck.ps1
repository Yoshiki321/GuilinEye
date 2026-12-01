<#
.SYNOPSIS
    桂林之眼开馆巡检脚本：校验 venue-api 健康、控幕状态与河灯队列接口。
#>
param(
    [string]$BaseUrl = "http://127.0.0.1:8080"
)

$ErrorActionPreference = "Stop"
$Failed = 0

function Check-Endpoint($Name, $Url) {
    try {
        $r = Invoke-RestMethod -Uri $Url -TimeoutSec 3
        Write-Host "[OK]   $Name -> $Url" -ForegroundColor Green
        return $r
    } catch {
        Write-Host "[FAIL] $Name -> $Url ($($_.Exception.Message))" -ForegroundColor Red
        $script:Failed++
        return $null
    }
}

$h = Check-Endpoint "Health" "$BaseUrl/api/v1/health"
$c = Check-Endpoint "ControlState" "$BaseUrl/api/v1/control/state"
$q = Check-Endpoint "C03State" "$BaseUrl/api/v1/c03/state"

if ($c) {
    Write-Host ("       控幕：paused={0} segment='{1}' volume={2} command='{3}'" -f $c.paused, $c.segment, $c.volume, $c.command)
}
if ($q -and $q.ok) {
    Write-Host ("       河灯：active={0} waiting={1}" -f $q.data.active, $q.data.waiting)
}

if ($Failed -gt 0) {
    Write-Error "巡检发现 $Failed 项异常"
    exit 1
}
Write-Host "开馆巡检全部通过。" -ForegroundColor Green
