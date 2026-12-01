<#
.SYNOPSIS
    停止由 start_venue_stack.ps1 启动的桂林之眼展控进程。
#>
$PidFile = Join-Path $PSScriptRoot "logs\stack.pids.json"
if (-not (Test-Path $PidFile)) {
    Write-Host "未找到 PID 记录文件：$PidFile" -ForegroundColor Yellow
    exit 0
}

$Pids = Get-Content -Path $PidFile -Raw | ConvertFrom-Json
foreach ($prop in $Pids.PSObject.Properties) {
    $name = $prop.Name
    $procId = [int]$prop.Value
    try {
        $p = Get-Process -Id $procId -ErrorAction Stop
        Stop-Process -Id $procId -Force
        Write-Host "已停止 $name (PID=$procId)" -ForegroundColor Green
    } catch {
        Write-Host "$name (PID=$procId) 已不在运行" -ForegroundColor DarkGray
    }
}
Remove-Item -Path $PidFile -Force -ErrorAction SilentlyContinue
