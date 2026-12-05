using System;
using System.Collections.Generic;
using GuilinEye.Core;
using UnityEngine;

namespace GuilinEye.Hardware
{
    /// <summary>
    /// 普通 RGB USB/内置摄像头体感适配器（基于 Unity 内置 WebCamTexture，零第三方依赖）。
    /// 支持存在检测（presence/leave）、2D 质心（point）与基础体感手势：
    /// wave（左右挥手）、swipe_left / swipe_right（横向划动）、raise_hands（双手上举）、jump（跳跃）。
    /// 默认 fallbackOnly=true：对应 Femto Bolt 在线时自动让出；无 Femto 时自动接管。
    /// </summary>
    public class WebcamMotionProvider : ITickableSensorProvider
    {
        struct Sample
        {
            public long timeMs;
            public float x;
            public float y;
        }

        const int GridW = 64;
        const int GridH = 48;

        readonly WebcamEndpoint _endpoint;
        readonly List<Sample> _history = new List<Sample>(48);
        Action<SensorEvent> _emit;
        WebCamTexture _cam;
        Color32[] _pixels;
        float[] _bg;
        float[] _prev;
        bool _bgReady;

        bool _running;
        bool _present;
        long _lastValidMs;
        long _lastPointMs;
        long _lastGestureMs;
        long _raiseStartMs;
        long _lastProbeMs;
        bool _noCamWarned;
        float _lastX = 0.5f;
        float _lastY = 0.5f;

        public WebcamMotionProvider(WebcamEndpoint endpoint)
        {
            _endpoint = endpoint;
        }

        public string SensorId { get { return "WEBCAM-" + (_endpoint != null ? _endpoint.sensorId : "S1"); } }
        public string TargetSensorId { get { return _endpoint != null && !string.IsNullOrEmpty(_endpoint.sensorId) ? _endpoint.sensorId : "S1"; } }

        // ---- 测试台运行期改写（一台摄像头驱动任意模块） ----
        string _sensorOverride;
        string _zoneOverride;

        public string ResolvedSensorId { get { return string.IsNullOrEmpty(_sensorOverride) ? TargetSensorId : _sensorOverride; } }
        public string ResolvedZone { get { return string.IsNullOrEmpty(_zoneOverride) ? (_endpoint != null ? _endpoint.zone : null) : _zoneOverride; } }
        public Texture Preview { get { return _cam != null ? (Texture)_cam : null; } }
        public bool Running { get { return _running && _cam != null && _cam.isPlaying; } }
        public bool Present { get { return _present; } }
        public string DeviceName { get { return _cam != null ? _cam.deviceName : "-"; } }
        public int CamWidth { get { return _cam != null ? _cam.width : 0; } }
        public int CamHeight { get { return _cam != null ? _cam.height : 0; } }

        /// <summary>测试台：强制开手势识别（参数源里可能把 gesture 关掉了）。</summary>
        public void EnableGestures()
        {
            if (_endpoint != null) _endpoint.gesture = true;
        }

        /// <summary>测试台：把同一台摄像头切到另一个模块/感应区，切换前给旧区补一条 leave。</summary>
        public void SetTarget(string sensorId, string zone)
        {
            if (_present)
            {
                _present = false;
                var p0 = CanvasPoint(_lastX, _lastY);
                Emit("leave", ResolvedZone, p0.x, p0.y, true, 0.8f, ResolvedSensorId + "-cam-presence", null);
            }
            _sensorOverride = string.IsNullOrEmpty(sensorId) ? null : sensorId;
            _zoneOverride = string.IsNullOrEmpty(zone) ? null : zone;
            _history.Clear();
            _raiseStartMs = 0;
            _lastGestureMs = 0;
        }

        public SensorCapabilities Capabilities
        {
            get
            {
                return _endpoint != null && _endpoint.gesture
                    ? SensorCapabilityMap.FromStrings(new[] { "presence", "region", "point2d", "gesture" })
                    : SensorCapabilityMap.FromStrings(new[] { "presence", "region", "point2d" });
            }
        }

        public bool Online { get { return _running && _cam != null && _cam.isPlaying; } }

        public void StartProvider(Action<SensorEvent> emit)
        {
            _emit = emit;
            if (_endpoint == null || !_endpoint.enabled) return;
            if (ShouldYieldToFemto())
            {
                Debug.Log("[Webcam:" + TargetSensorId + "] 检测到对应 Femto 在线，普通摄像头保持待命");
                return;
            }
            TryOpenCamera();
        }

        public void Tick()
        {
            if (_endpoint == null || !_endpoint.enabled || _emit == null) return;

            if (ShouldYieldToFemto())
            {
                if (_running)
                {
                    Debug.Log("[Webcam:" + TargetSensorId + "] Femto 已恢复上线，普通摄像头自动让出");
                    CloseCamera();
                }
                return;
            }

            if (!_running)
            {
                var now = NowMs();
                if (now - _lastProbeMs >= 5000)
                {
                    _lastProbeMs = now;
                    TryOpenCamera();
                }
                return;
            }

            if (_cam == null || !_cam.isPlaying || !_cam.didUpdateThisFrame) return;
            if (_cam.width < 16 || _cam.height < 16) return;

            ProcessFrame();
        }

        bool ShouldYieldToFemto()
        {
            if (_endpoint == null || !_endpoint.fallbackOnly) return false;
            var hub = SensorHub.Instance;
            if (hub == null) return false;
            var primary = hub.Get(TargetSensorId);
            return primary != null && primary.Online;
        }

        void TryOpenCamera()
        {
            var devices = WebCamTexture.devices;
            if (devices == null || devices.Length == 0)
            {
                if (!_noCamWarned)
                {
                    _noCamWarned = true;
                    Debug.LogWarning("[Webcam:" + TargetSensorId + "] 未发现普通摄像头；插入 USB 摄像头后每 5s 自动重试");
                }
                return;
            }

            string chosen = null;
            if (!string.IsNullOrEmpty(_endpoint.deviceName))
            {
                for (var i = 0; i < devices.Length; i++)
                {
                    if (devices[i].name.IndexOf(_endpoint.deviceName, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        chosen = devices[i].name;
                        break;
                    }
                }
            }
            if (string.IsNullOrEmpty(chosen))
            {
                if (_endpoint.deviceIndex < 0 || _endpoint.deviceIndex >= devices.Length)
                {
                    if (!_noCamWarned)
                    {
                        _noCamWarned = true;
                        Debug.LogWarning("[Webcam:" + TargetSensorId + "] 摄像头数量=" + devices.Length + "，deviceIndex=" + _endpoint.deviceIndex + " 越界");
                    }
                    return;
                }
                chosen = devices[_endpoint.deviceIndex].name;
            }

            try
            {
                _cam = new WebCamTexture(chosen, Mathf.Max(64, _endpoint.width), Mathf.Max(48, _endpoint.height), Mathf.Clamp(_endpoint.fps, 5, 60));
                _cam.Play();
                _running = true;
                _bgReady = false;
                _noCamWarned = false;
                Debug.Log("[Webcam:" + TargetSensorId + "] 普通摄像头已启动：" + chosen +
                          " -> zone=" + _endpoint.zone + "（" + (_endpoint.fallbackOnly ? "Femto 降级接管" : "主模式") + "）");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[Webcam:" + TargetSensorId + "] 启动普通摄像头失败：" + e.Message);
                CloseCamera();
            }
        }

        void ProcessFrame()
        {
            var w = _cam.width;
            var h = _cam.height;
            if (_pixels == null || _pixels.Length != w * h) _pixels = new Color32[w * h];
            _cam.GetPixels32(_pixels);

            var gridCount = GridW * GridH;
            if (_bg == null || _bg.Length != gridCount)
            {
                _bg = new float[gridCount];
                _prev = new float[gridCount];
                _bgReady = false;
            }

            var diffThresh = Mathf.Clamp(_endpoint.motionThreshold, 0.02f, 0.4f);
            var bgThresh = diffThresh * 1.35f;
            var active = 0;
            var topActive = 0;
            var topTotal = 0;
            var sumX = 0f;
            var sumY = 0f;

            for (var gy = 0; gy < GridH; gy++)
            {
                var sy = Mathf.Clamp((gy * h) / GridH, 0, h - 1);
                var isTop = gy >= (int)(GridH * 0.65f); // WebCamTexture y=0 在底部，顶部 35% 为举手区
                for (var gx = 0; gx < GridW; gx++)
                {
                    var sx = Mathf.Clamp((gx * w) / GridW, 0, w - 1);
                    var c = _pixels[sy * w + sx];
                    var lum = (0.299f * c.r + 0.587f * c.g + 0.114f * c.b) / 255f;
                    var idx = gy * GridW + gx;

                    if (!_bgReady)
                    {
                        _bg[idx] = lum;
                        _prev[idx] = lum;
                        continue;
                    }

                    var frameDiff = Mathf.Abs(lum - _prev[idx]);
                    var bgDiff = Mathf.Abs(lum - _bg[idx]);
                    _prev[idx] = lum;

                    // 前景像素缓慢更新背景，避免站着不动几秒后被吸进背景；背景像素较快适应环境光漂移。
                    var isFg = frameDiff >= diffThresh || bgDiff >= bgThresh;
                    var alpha = isFg ? 0.004f : 0.04f;
                    _bg[idx] = _bg[idx] * (1f - alpha) + lum * alpha;

                    if (isTop) topTotal++;
                    if (isFg)
                    {
                        active++;
                        if (isTop) topActive++;
                        var nxCell = (gx + 0.5f) / GridW;
                        if (_endpoint.flipX) nxCell = 1f - nxCell;
                        var nyCell = 1f - (gy + 0.5f) / GridH; // 转为上方 0、下方 1，与 Femto 保持一致
                        sumX += nxCell;
                        sumY += nyCell;
                    }
                }
            }

            if (!_bgReady)
            {
                _bgReady = true;
                return;
            }

            var now = NowMs();
            var ratio = (float)active / gridCount;
            var topRatio = topTotal > 0 ? (float)topActive / topTotal : 0f;
            var enterRatio = Mathf.Clamp(_endpoint.presenceRatio, 0.005f, 0.25f);
            var leaveRatio = enterRatio * 0.45f;
            // 暗场展馆里投影画面整体变化会让“整幅都算前景”，单看占比会一直判为有人。
            // 前景占比超过该上限时视为环境光/投影跳变，不当作人体，避免普通摄像头在现场误触发。
            const float GlobalChangeRatio = 0.55f;
            var hasPerson = _present
                ? (ratio >= leaveRatio && ratio <= GlobalChangeRatio)
                : (ratio >= enterRatio && ratio <= GlobalChangeRatio);

            if (hasPerson && active > 0)
            {
                _lastValidMs = now;
                var nx = Mathf.Clamp01(sumX / active);
                var ny = Mathf.Clamp01(sumY / active);
                _lastX = nx;
                _lastY = ny;

                if (!_present)
                {
                    _present = true;
                    Emit("presence", ResolvedZone, 0f, 0f, false, 0.85f, ResolvedSensorId + "-cam-presence", null);
                    Debug.Log("[Webcam:" + TargetSensorId + "] 进入感应区（前景占比 " + (ratio * 100f).ToString("F1") + "%）");
                }

                if (now - _lastPointMs >= 100)
                {
                    _lastPointMs = now;
                    var p = CanvasPoint(nx, ny);
                    Emit("point", ResolvedZone, p.x, p.y, true, 0.8f, ResolvedSensorId + "-cam-0", null);
                }

                if (_endpoint.gesture)
                    AnalyzeGestures(nx, ny, topRatio, now);
            }
            else if (_present && now - _lastValidMs > 600)
            {
                _present = false;
                _history.Clear();
                _raiseStartMs = 0;
                var p = CanvasPoint(_lastX, _lastY);
                Emit("leave", ResolvedZone, p.x, p.y, true, 0.8f, ResolvedSensorId + "-cam-presence", null);
                Debug.Log("[Webcam:" + TargetSensorId + "] 离开感应区");
            }
        }

        void AnalyzeGestures(float nx, float ny, float topRatio, long now)
        {
            _history.Add(new Sample { timeMs = now, x = nx, y = ny });
            while (_history.Count > 0 && now - _history[0].timeMs > 1200) _history.RemoveAt(0);

            // 1. 双手上举（raise_hands）：画面顶部 35% 区域活动显著并持续 0.35s
            if (topRatio >= 0.045f)
            {
                if (_raiseStartMs == 0) _raiseStartMs = now;
                if (now - _raiseStartMs >= 350 && now - _lastGestureMs > 1200)
                {
                    _raiseStartMs = 0;
                    _lastGestureMs = now;
                    _history.Clear();
                    var p = CanvasPoint(nx, ny);
                    Emit("gesture", ResolvedZone, p.x, p.y, true, 0.78f, ResolvedSensorId + "-cam-gesture", "raise_hands");
                    Debug.Log("[Webcam:" + TargetSensorId + "] 手势：raise_hands（双手上举）");
                    return;
                }
            }
            else
            {
                _raiseStartMs = 0;
            }

            if (_history.Count < 5 || now - _lastGestureMs <= 1000) return;

            // 2. 跳跃（jump）：0.35s 内质心向上（ny 减小）突跳 >= 0.12 且顶部活跃
            for (var i = _history.Count - 1; i >= 0; i--)
            {
                var dt = now - _history[i].timeMs;
                if (dt > 350) break;
                if (_history[i].y - ny >= 0.12f && topRatio >= 0.03f)
                {
                    _lastGestureMs = now;
                    _history.Clear();
                    var p = CanvasPoint(nx, ny);
                    Emit("gesture", ResolvedZone, p.x, p.y, true, 0.75f, ResolvedSensorId + "-cam-gesture", "jump");
                    Debug.Log("[Webcam:" + TargetSensorId + "] 手势：jump（跳跃）");
                    return;
                }
            }

            // 3. 左右挥手（wave）：1.2s 内水平往复 >= 2 次且振幅 >= 0.08
            var minX = float.MaxValue;
            var maxX = float.MinValue;
            var reversals = 0;
            var lastDir = 0f;
            for (var i = 0; i < _history.Count; i++)
            {
                if (_history[i].x < minX) minX = _history[i].x;
                if (_history[i].x > maxX) maxX = _history[i].x;
                if (i == 0) continue;
                var dx = _history[i].x - _history[i - 1].x;
                if (Mathf.Abs(dx) < 0.015f) continue;
                var dir = Mathf.Sign(dx);
                if (lastDir != 0f && dir != lastDir) reversals++;
                lastDir = dir;
            }
            if (maxX - minX >= 0.08f && reversals >= 2)
            {
                _lastGestureMs = now;
                _history.Clear();
                var p = CanvasPoint(nx, ny);
                Emit("gesture", ResolvedZone, p.x, p.y, true, 0.78f, ResolvedSensorId + "-cam-gesture", "wave");
                Debug.Log("[Webcam:" + TargetSensorId + "] 手势：wave（左右挥手，往复 " + reversals + " 次）");
                return;
            }

            // 4. 横向划动（swipe_left / swipe_right）：0.45s 内单向净位移 >= 0.22
            for (var i = _history.Count - 1; i >= 0; i--)
            {
                var dt = now - _history[i].timeMs;
                if (dt > 450) break;
                var netDx = nx - _history[i].x;
                if (dt >= 120 && Mathf.Abs(netDx) >= 0.22f && reversals <= 1)
                {
                    var g = netDx > 0f ? "swipe_right" : "swipe_left";
                    _lastGestureMs = now;
                    _history.Clear();
                    var p = CanvasPoint(nx, ny);
                    Emit("gesture", ResolvedZone, p.x, p.y, true, 0.78f, ResolvedSensorId + "-cam-gesture", g);
                    Debug.Log("[Webcam:" + TargetSensorId + "] 手势：" + g + "（横向划动）");
                    return;
                }
            }
        }

        Vector2 CanvasPoint(float nx, float ny)
        {
            var zone = ConfigDatabase.GetZone(ResolvedZone);
            if (zone == null || zone.rect == null) return new Vector2(nx * 1000f, ny * 1000f);
            var x = zone.rect.x + nx * zone.rect.w;
            var y = zone.rect.y + (1f - ny) * zone.rect.h;
            return new Vector2(x, y);
        }

        void Emit(string type, string zone, float x, float y, bool hasPosition, float confidence, string trackingId, string gesture)
        {
            if (_emit == null) return;
            _emit(new SensorEvent
            {
                sensorId = ResolvedSensorId,
                type = type,
                zoneId = string.IsNullOrEmpty(zone) ? ResolvedSensorId : zone,
                x = x,
                y = y,
                hasPosition = hasPosition,
                confidence = confidence,
                trackingId = trackingId,
                gesture = gesture,
                timestampMs = NowMs()
            });
        }

        static long NowMs()
        {
            return DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond;
        }

        void CloseCamera()
        {
            // Femto 恢复上线或停止服务时，必须补一条 leave，否则下游模块（C01/C02）会残留“有人”状态。
            if (_present)
            {
                _present = false;
                var p = CanvasPoint(_lastX, _lastY);
                Emit("leave", ResolvedZone, p.x, p.y, true, 0.8f, ResolvedSensorId + "-cam-presence", null);
                Debug.Log("[Webcam:" + TargetSensorId + "] 关闭摄像头，补发离场");
            }
            _running = false;
            _bgReady = false;
            _history.Clear();
            _raiseStartMs = 0;
            if (_cam != null)
            {
                try { if (_cam.isPlaying) _cam.Stop(); } catch { }
                UnityEngine.Object.Destroy(_cam);
                _cam = null;
            }
        }

        public void StopProvider()
        {
            CloseCamera();
            _emit = null;
        }
    }
}
