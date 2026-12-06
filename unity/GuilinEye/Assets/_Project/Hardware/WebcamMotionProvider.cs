using System;
using System.Collections.Generic;
using GuilinEye.Core;
using UnityEngine;

namespace GuilinEye.Hardware
{
    /// <summary>
    /// 普通 RGB USB/内置摄像头体感适配器（基于 Unity 内置 WebCamTexture，零第三方依赖）。
    /// v2：在 64×48 灰度网格上做连通域分割 + 最近邻跟踪，最多同时输出 3 个带 trackingId 的目标，
    /// 因此多人在场（B01 多人、D 区多人踩点）不再退化成“一个平均点”。
    /// 仍然给 presence/leave、2D 质心（point）与体感手势：wave / swipe_left / swipe_right / raise_hands / jump。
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

        struct Blob
        {
            public float nx;
            public float ny;
            public int area;
            public float topRatio;
        }

        sealed class Track
        {
            public int id;
            public float nx;
            public float ny;
            public long lastMs;
        }

        const int GridW = 64;
        const int GridH = 48;
        const int MaxTargets = 3;
        // 缓慢移动的人会被背景模型“啃”成左右两片月牙，两片相距约 2×半宽；
        // 合并半径必须大于这个距离，否则一个人会出两个 trackingId。
        const float MergeDistance = 0.16f;

        readonly WebcamEndpoint _endpoint;
        readonly List<Sample> _history = new List<Sample>(48);
        readonly List<Blob> _blobs = new List<Blob>(8);
        readonly List<Track> _tracks = new List<Track>(4);
        Action<SensorEvent> _emit;
        WebCamTexture _cam;
        Color32[] _pixels;
        float[] _bg;
        float[] _prev;
        byte[] _mask;
        byte[] _label;
        int[] _stack;
        bool _bgReady;

        bool _running;
        bool _present;
        int _blobCount;
        int _nextTrackId = 1;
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
        public bool Running { get { return _synthetic || (_running && _cam != null && _cam.isPlaying); } }
        public bool Present { get { return _present; } }
        /// <summary>当前帧检出的目标数（0—3），HUD 直接显示，用来判断“是不是真的多人”。</summary>
        public int BlobCount { get { return _blobCount; } }
        public string DeviceName { get { return _synthetic ? "合成画面" : (_cam != null ? _cam.deviceName : "-"); } }
        public int CamWidth { get { return _synthetic ? _synthW : (_cam != null ? _cam.width : 0); } }
        public int CamHeight { get { return _synthetic ? _synthH : (_cam != null ? _cam.height : 0); } }

        // ---- 测试台：合成画面走同一套检测，用来在没有摄像头的机器上验证多目标 ----
        bool _synthetic;
        Color32[] _synth;
        int _synthW = 320;
        int _synthH = 240;

        public bool Synthetic { get { return _synthetic; } }
        public Color32[] SyntheticBuffer { get { return _synth; } }

        public void EnableSynthetic(int w, int h)
        {
            _synthW = Mathf.Max(64, w);
            _synthH = Mathf.Max(48, h);
            _synth = new Color32[_synthW * _synthH];
            for (var i = 0; i < _synth.Length; i++) _synth[i] = new Color32(24, 24, 26, 255);
            _synthetic = true;
            _running = true;
            _bgReady = false;
        }

        /// <summary>由合成源每帧调用；与真实摄像头共用 ProcessFrameFrom。</summary>
        public void PumpSynthetic()
        {
            if (!_synthetic || _synth == null) return;
            ProcessFrameFrom(_synth, _synthW, _synthH);
        }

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
                ReleaseTracks(float.NaN, float.NaN);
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
                    ? SensorCapabilityMap.FromStrings(new[] { "presence", "region", "point2d", "gesture", "tracking" })
                    : SensorCapabilityMap.FromStrings(new[] { "presence", "region", "point2d", "tracking" });
            }
        }

        public bool Online { get { return _synthetic || (_running && _cam != null && _cam.isPlaying); } }

        public void StartProvider(Action<SensorEvent> emit)
        {
            _emit = emit;
            if (_endpoint == null || !_endpoint.enabled) return;
            if (_synthetic)
            {
                Debug.Log("[Webcam:" + TargetSensorId + "] 合成画面模式（不打开真实摄像头），zone=" + ResolvedZone);
                return;
            }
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
            if (_synthetic) return;   // 合成画面由 SyntheticCameraFeed 主动喂帧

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
            // 测试版的 S1/S2/S3 是虚拟深度相机，不是真硬件，普通摄像头不该为它让路。
            if (primary is VirtualFemtoProvider) return false;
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
                          " -> zone=" + _endpoint.zone + "（" + (_endpoint.fallbackOnly ? "Femto 降级接管" : "主模式") + "，最多 " + MaxTargets + " 目标）");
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
            ProcessFrameFrom(_pixels, w, h);
        }

        void ProcessFrameFrom(Color32[] pixels, int w, int h)
        {

            var gridCount = GridW * GridH;
            if (_bg == null || _bg.Length != gridCount)
            {
                _bg = new float[gridCount];
                _prev = new float[gridCount];
                _mask = new byte[gridCount];
                _label = new byte[gridCount];
                _stack = new int[gridCount];
                _bgReady = false;
            }

            var diffThresh = Mathf.Clamp(_endpoint.motionThreshold, 0.02f, 0.4f);
            var bgThresh = diffThresh * 1.35f;
            var topTotal = 0;
            var topActive = 0;

            for (var gy = 0; gy < GridH; gy++)
            {
                var sy = Mathf.Clamp((gy * h) / GridH, 0, h - 1);
                var isTop = gy >= (int)(GridH * 0.65f);
                for (var gx = 0; gx < GridW; gx++)
                {
                    var sx = Mathf.Clamp((gx * w) / GridW, 0, w - 1);
                    var c = pixels[sy * w + sx];
                    var lum = (0.299f * c.r + 0.587f * c.g + 0.114f * c.b) / 255f;
                    var idx = gy * GridW + gx;

                    if (!_bgReady)
                    {
                        _bg[idx] = lum;
                        _prev[idx] = lum;
                        _mask[idx] = 0;
                        continue;
                    }

                    var frameDiff = Mathf.Abs(lum - _prev[idx]);
                    var bgDiff = Mathf.Abs(lum - _bg[idx]);
                    _prev[idx] = lum;

                    // 前景像素缓慢更新背景，避免站着不动几秒后被吸进背景；背景像素较快适应环境光漂移。
                    var isFg = frameDiff >= diffThresh || bgDiff >= bgThresh;
                    var alpha = isFg ? 0.004f : 0.04f;
                    _bg[idx] = _bg[idx] * (1f - alpha) + lum * alpha;
                    _mask[idx] = isFg ? (byte)1 : (byte)0;
                    if (isTop)
                    {
                        topTotal++;
                        if (isFg) topActive++;
                    }
                }
            }

            if (!_bgReady)
            {
                _bgReady = true;
                return;
            }

            var now = NowMs();
            ExtractBlobs(gridCount);
            _blobCount = _blobs.Count;

            var enterCells = Mathf.Clamp(_endpoint.presenceRatio, 0.005f, 0.25f) * gridCount;
            var needCells = _present ? enterCells * 0.45f : enterCells;
            var hasPerson = _blobs.Count > 0 && _blobs[0].area >= needCells;

            if (hasPerson)
            {
                _lastValidMs = now;
                var lead = _blobs[0];
                _lastX = lead.nx;
                _lastY = lead.ny;

                if (!_present)
                {
                    _present = true;
                    Emit("presence", ResolvedZone, 0f, 0f, false, 0.85f, ResolvedSensorId + "-cam-presence", null);
                    Debug.Log("[Webcam:" + TargetSensorId + "] 进入感应区（目标 " + _blobs.Count + " 个，最大 " + lead.area + " 格）");
                }

                var tracks = UpdateTracks(now);
                if (now - _lastPointMs >= 100)
                {
                    _lastPointMs = now;
                    for (var i = 0; i < tracks.Count; i++)
                    {
                        var t = tracks[i];
                        var p = CanvasPoint(t.nx, t.ny);
                        Emit("point", ResolvedZone, p.x, p.y, true, t.id == 0 ? 0.8f : 0.75f,
                            ResolvedSensorId + "-cam-" + t.id, null);
                    }
                }

                if (_endpoint.gesture)
                    AnalyzeGestures(lead.nx, lead.ny, topTotal > 0 ? (float)topActive / topTotal : 0f, now);
            }
            else if (_present && now - _lastValidMs > 600)
            {
                _present = false;
                _history.Clear();
                _raiseStartMs = 0;
                var p = CanvasPoint(_lastX, _lastY);
                Emit("leave", ResolvedZone, p.x, p.y, true, 0.8f, ResolvedSensorId + "-cam-presence", null);
                ReleaseTracks(float.NaN, float.NaN);
                Debug.Log("[Webcam:" + TargetSensorId + "] 离开感应区");
            }
        }

        /// <summary>
        /// 连通域：4 邻域洪水填充，按面积排序，近距离碎片合并，最多保留 MaxTargets 个。
        /// 全局亮度跳变（投影换画）会形成一个占满画面的巨大连通域，被 maxCells 直接丢掉，
        /// 这是普通摄像头在暗场里最容易被误判成“有人”的场景。
        /// </summary>
        void ExtractBlobs(int gridCount)
        {
            _blobs.Clear();
            for (var i = 0; i < gridCount; i++) _label[i] = 0;

            var minCells = Mathf.Max(10, (int)(gridCount * 0.006f));
            var maxCells = (int)(gridCount * 0.55f);
            byte lid = 0;

            for (var seed = 0; seed < gridCount; seed++)
            {
                if (_mask[seed] == 0 || _label[seed] != 0) continue;
                if (lid == 255) break;
                lid++;
                var sp = 0;
                _stack[sp++] = seed;
                _label[seed] = lid;
                int area = 0, topCells = 0;
                float sumX = 0f, sumY = 0f;

                while (sp > 0)
                {
                    var c = _stack[--sp];
                    var cx = c % GridW;
                    var cy = c / GridW;
                    area++;
                    sumX += cx;
                    sumY += cy;
                    if (cy >= (int)(GridH * 0.65f)) topCells++;

                    if (cx > 0) PushCell(c - 1, lid, ref sp);
                    if (cx < GridW - 1) PushCell(c + 1, lid, ref sp);
                    if (cy > 0) PushCell(c - GridW, lid, ref sp);
                    if (cy < GridH - 1) PushCell(c + GridW, lid, ref sp);
                }

                if (area < minCells || area > maxCells) continue;
                var nxCell = (sumX / area + 0.5f) / GridW;
                if (_endpoint.flipX) nxCell = 1f - nxCell;
                _blobs.Add(new Blob
                {
                    nx = nxCell,
                    ny = 1f - (sumY / area + 0.5f) / GridH,
                    area = area,
                    topRatio = (float)topCells / area
                });
            }

            _blobs.Sort((a, b) => b.area.CompareTo(a.area));

            // 一个人的头/手/躯干可能被切成两三块，先按距离合并，避免同一个目标出多个 trackingId。
            for (var i = 0; i < _blobs.Count && i < MaxTargets * 3; i++)
            {
                for (var j = i + 1; j < _blobs.Count; j++)
                {
                    var dx = _blobs[i].nx - _blobs[j].nx;
                    var dy = _blobs[i].ny - _blobs[j].ny;
                    if (dx * dx + dy * dy > MergeDistance * MergeDistance) continue;
                    var a = _blobs[i];
                    var b = _blobs[j];
                    var total = a.area + b.area;
                    a.nx = (a.nx * a.area + b.nx * b.area) / total;
                    a.ny = (a.ny * a.area + b.ny * b.area) / total;
                    a.area = total;
                    a.topRatio = (a.topRatio * (total - b.area) + b.topRatio * b.area) / total;
                    _blobs[i] = a;
                    _blobs.RemoveAt(j);
                    j--;
                }
            }

            if (_blobs.Count > MaxTargets) _blobs.RemoveRange(MaxTargets, _blobs.Count - MaxTargets);
        }

        void PushCell(int cell, byte lid, ref int sp)
        {
            if (_mask[cell] == 0 || _label[cell] != 0) return;
            _label[cell] = lid;
            _stack[sp++] = cell;
        }

        /// <summary>最近邻跟踪：0.28 归一化距离内继承 ID，超时 600ms 的目标补 leave。</summary>
        List<Track> UpdateTracks(long now)
        {
            for (var i = _tracks.Count - 1; i >= 0; i--)
            {
                if (now - _tracks[i].lastMs <= 600) continue;
                var dead = _tracks[i];
                _tracks.RemoveAt(i);
                var p = CanvasPoint(dead.nx, dead.ny);
                Emit("leave", ResolvedZone, p.x, p.y, true, 0.6f, ResolvedSensorId + "-cam-" + dead.id, null);
            }

            var used = new bool[_tracks.Count];
            var result = new List<Track>(_blobs.Count);
            for (var b = 0; b < _blobs.Count; b++)
            {
                var best = -1;
                var bestD = 0.28f * 0.28f;
                for (var t = 0; t < _tracks.Count; t++)
                {
                    if (used[t]) continue;
                    var dx = _tracks[t].nx - _blobs[b].nx;
                    var dy = _tracks[t].ny - _blobs[b].ny;
                    var d = dx * dx + dy * dy;
                    if (d >= bestD) continue;
                    bestD = d;
                    best = t;
                }

                Track tr;
                if (best >= 0)
                {
                    used[best] = true;
                    tr = _tracks[best];
                    tr.nx = _blobs[b].nx;
                    tr.ny = _blobs[b].ny;
                    tr.lastMs = now;
                }
                else
                {
                    tr = new Track { id = _nextTrackId++, nx = _blobs[b].nx, ny = _blobs[b].ny, lastMs = now };
                    _tracks.Add(tr);
                    used = new bool[_tracks.Count];
                    used[_tracks.Count - 1] = true;
                    Debug.Log("[Webcam:" + TargetSensorId + "] 新目标 #" + tr.id + "（目标数 " + _blobs.Count + "）");
                }
                result.Add(tr);
            }

            // 本帧没配上的旧目标不立即判死，留给 400ms 的超时窗口，避免闪烁时 ID 乱跳。
            return result;
        }

        void ReleaseTracks(float nx, float ny)
        {
            for (var i = 0; i < _tracks.Count; i++)
            {
                var t = _tracks[i];
                var x = float.IsNaN(nx) ? t.nx : nx;
                var y = float.IsNaN(ny) ? t.ny : ny;
                var p = CanvasPoint(x, y);
                Emit("leave", ResolvedZone, p.x, p.y, true, 0.6f, ResolvedSensorId + "-cam-" + t.id, null);
            }
            _tracks.Clear();
            _nextTrackId = 1;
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
                count = _blobs.Count,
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
                ReleaseTracks(float.NaN, float.NaN);
                Debug.Log("[Webcam:" + TargetSensorId + "] 关闭摄像头，补发离场");
            }
            _running = false;
            _bgReady = false;
            _blobCount = 0;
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
