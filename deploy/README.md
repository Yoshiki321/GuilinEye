# 桂林之眼 Windows 展控机部署与开馆运维

本目录提供展控机（Windows 11 + Python 3.10+ + Unity `6000.6.10f1` 播放器）的一键启停与开馆巡检脚本。

## 1. 环境变量约定
- `VENUE_API_URL`：后端地址，默认 `http://127.0.0.1:8080`
- `VENUE_OPS_TOKEN`：控幕与河灯确认写接口鉴权令牌（跨机部署时必填；同机回环访问可留空）

## 2. 正式美术与音频资源放置
- 美术贴图：`StreamingAssets/art/<elementId>.png`（或 `.jpg`，由 `ArtSlotRegistry` 自动加载并缓存，缺失时自动回退程序化纹理）
- 音频资源：`StreamingAssets/audio/<audioId>.wav`（支持 `.wav` / `.ogg` / `.mp3`，由 `AudioBus` 自动加载并支持 BGM 双通道平滑交叉淡变与定时 Duck）

## 3. 日常开馆与闭馆命令
```powershell
# 启动 venue-api（可选叠加普通摄像头 AI 视觉桥与 Unity 播放器）
.\deploy\start_venue_stack.ps1
.\deploy\start_venue_stack.ps1 -WithAiCamera -CameraIndex 0 -ZoneId S1-A -PlayerExe "build\GuilinEye_Windows\GuilinEye.exe"

# 开馆巡检
.\deploy\healthcheck.ps1

# 闭馆一键停止
.\deploy\stop_venue_stack.ps1
```

## 4. 音频自检（现场调音用）
```powershell
# 只放 BGM + 一段 SFX，2.5 s / 3.5 s 后自动退出；用于确认监听器、总线、StreamingAssets 全链路
.\build\GuilinEye_Windows\GuilinEye.exe -audiotest -logFile "$env:TEMP\audiotest.log"
```
通过判据：日志出现 `[Audio] 常驻监听器已创建`、`[Audio] 监听器就绪（常驻）`、`[Audio] 分区 BGM 起播`，且日志内无 `[Audio] 缺少音频` / `[Audio] 加载失败`。
