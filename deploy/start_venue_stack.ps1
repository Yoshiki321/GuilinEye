<#
.SYNOPSIS
    桂林之眼展控机一键启动脚本（venue-api + 可选 AI 视觉桥 + 可选 Unity 播放器）。
.EXAMPLE
    .\deploy\start_venue_stack.ps1
    .\deploy\start_venue_stack.ps1 -WithAiCamera -CameraIndex 0 -ZoneId S1-A
    .\deploy\start_venue_stack.ps1 -PlayerExe "build\GuilinEye_Windows\GuilinEye.exe" -OnlyArea "A,B,C,D"
#>
param(
    [int]$ApiPort = 8080,
    [string]$OpsToken = $env:VENUE_OPS_TOKEN,
    [switch]$WithAiCamera,
    [int]$CameraIndex = 0,
    [string]$ZoneId = "S1-A",
    [int]$AiUdpPort = 3335,
    [string]$PlayerExe = "",
    [string]$OnlyArea = "",
    [string]$OnlyModule = ""
)

$ErrorActionPreference = "Stop"
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$LogDir = Join-Path $PSScriptRoot "logs"
New-Item -ItemType Directory -Force -Path $LogDir | Out-Null

$Python = if (Get-Command py -ErrorAction SilentlyContinue) { "py" } else { "python" }
$Pids = @{}

$env:VENUE_API_URL = "http://127.0.0.1:$ApiPort"
if ($OpsToken) { $env:VENUE_OPS_TOKEN = $OpsToken }

Write-Host "[1/3] 启动 venue-api (端口 $ApiPort)..." -ForegroundColor Cyan
$ApiLogOut = Join-Path $LogDir "venue-api.out.log"
$ApiLogErr = Join-Path $LogDir "venue-api.err.log"
$ApiProc = Start-Process -FilePath $Python `
    -ArgumentList @("services/venue-api/src/server.py", "--host", "0.0.0.0", "--port", "$ApiPort") `
    -WorkingDirectory $RepoRoot `
    -RedirectStandardOutput $ApiLogOut `
    -RedirectStandardError $ApiLogErr `
    -PassThru
$Pids["venue_api"] = $ApiProc.Id

$Ready = $false
for ($i = 0; $i -lt 20; $i++) {
    Start-Sleep -Milliseconds 300
    try {
        $resp = Invoke-RestMethod -Uri "http://127.0.0.1:$ApiPort/api/v1/health" -TimeoutSec 2
        if ($resp.ok) { $Ready = $true; break }
    } catch {}
}
if (-not $Ready) {
    Write-Error "venue-api 启动超时，请检查 $ApiLogErr"
}
Write-Host "      venue-api 就绪 (PID=$($ApiProc.Id))" -ForegroundColor Green

if ($WithAiCamera) {
    Write-Host "[2/3] 启动普通摄像头 AI 视觉桥 (Camera=$CameraIndex Zone=$ZoneId UDP=$AiUdpPort)..." -ForegroundColor Cyan
    $AiLogOut = Join-Path $LogDir "ai-webcam.out.log"
    $AiLogErr = Join-Path $LogDir "ai-webcam.err.log"
    $AiProc = Start-Process -FilePath $Python `
        -ArgumentList @("tools/ai_webcam_bridge.py", "--camera", "$CameraIndex", "--zone", $ZoneId, "--port", "$AiUdpPort") `
        -WorkingDirectory $RepoRoot `
        -RedirectStandardOutput $AiLogOut `
        -RedirectStandardError $AiLogErr `
        -PassThru
    $Pids["ai_webcam"] = $AiProc.Id
    Write-Host "      ai_webcam_bridge 已启动 (PID=$($AiProc.Id))" -ForegroundColor Green
} else {
    Write-Host "[2/3] 跳过外部 AI 视觉桥（如需启用请加 -WithAiCamera）" -ForegroundColor DarkGray
}

if ($PlayerExe) {
    $ResolvedExe = if ([System.IO.Path]::IsPathRooted($PlayerExe)) { $PlayerExe } else { Join-Path $RepoRoot $PlayerExe }
    if (-not (Test-Path $ResolvedExe)) { Write-Error "找不到 Unity 播放器：$ResolvedExe" }
    $PlayerArgs = @()
    if ($OnlyArea) { $PlayerArgs += @("-onlyArea", $OnlyArea) }
    if ($OnlyModule) { $PlayerArgs += @("-onlyModule", $OnlyModule) }
    Write-Host "[3/3] 启动 Unity 展项播放器：$ResolvedExe $($PlayerArgs -join ' ')" -ForegroundColor Cyan
    $PlayerProc = Start-Process -FilePath $ResolvedExe -ArgumentList $PlayerArgs -WorkingDirectory $RepoRoot -PassThru
    $Pids["unity_player"] = $PlayerProc.Id
    Write-Host "      Unity 播放器已启动 (PID=$($PlayerProc.Id))" -ForegroundColor Green
} else {
    Write-Host "[3/3] 未指定 -PlayerExe，仅启动后台服务" -ForegroundColor DarkGray
}

$PidFile = Join-Path $LogDir "stack.pids.json"
$Pids | ConvertTo-Json | Set-Content -Path $PidFile -Encoding UTF8
Write-Host "全部就绪。PID 已记录至 $PidFile" -ForegroundColor Green
