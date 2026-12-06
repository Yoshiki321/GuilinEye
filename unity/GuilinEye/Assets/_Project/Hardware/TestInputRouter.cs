using System;
using System.Collections.Generic;
using System.IO;
using GuilinEye.Core;
using GuilinEye.Installations;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GuilinEye.Hardware
{
    /// <summary>
    /// 测试台输入装置（仅 build/GuilinEye_Test 产物启用，靠 StreamingAssets/test-mode.json 开关）。
    /// 鼠标 = 雷达 / 红外触点：射线打到 Canvas_* 的 z=0 平面，换算成画布 mm，命中最小的感应区矩形；
    /// 单摄像头 = S1/S2/S3 体感：同一台 WebCamTexture 按当前模块切换感应区。
    /// 触摸类模块收 point+touch+presence 三连，ModuleKit 的 0.1s 去重会把重复触发吃掉。
    /// </summary>
    public class TestInputRouter : MonoBehaviour
    {
        public static TestInputRouter Instance { get; private set; }

        public string CurrentModule = "-";
        public string CurrentScene = "-";
        public string CameraSensor = "-";
        public string CameraZone = "-";
        public string HoverZone = "-";
        public string HoverCanvas = "-";
        public Vector2 HoverMm;
        public string LastAction = "等待输入";
        public WebcamMotionProvider Webcam { get { return _webcam; } }
        public bool CameraReady;
        public bool CameraPresent;

        class CanvasHit
        {
            public CanvasConfig cfg;
            public Transform tr;
        }

        readonly List<CanvasHit> _hits = new List<CanvasHit>();

        Camera _cam;
        WebcamMotionProvider _webcam;
        float _nextCamKick;
        bool _fitPending;
        // 单模块场景里 11 块画布都叠在原点，只认本模块相关的画布，避免命中别区的感应区。
        readonly HashSet<string> _allowed = new HashSet<string>();
        string _onlyArea;

        // 悬停 / 拖拽状态
        string _hoverZone;
        float _nextHoverPoint;
        float _nextHoverPresence;
        bool _dragging;
        string _dragZone;
        string _dragSensor;
        Vector2 _dragStart;
        Vector2 _dragLast;
        float _dragStartTime;
        readonly List<Vector3> _path = new List<Vector3>(); // x=mm, y=mm, z=time

        void Awake()
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (Instance == this) Instance = null;
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            CurrentScene = scene.name;
            _cam = null;
            _hoverZone = null;
            _dragging = false;
            RebuildCanvasIndex();
            _fitPending = true;
            ResolveModuleForScene(scene.name);
        }

        void Start()
        {
            RebuildCanvasIndex();
            _fitPending = true;
            ResolveModuleForScene(SceneManager.GetActiveScene().name);
            EnsureCamera();
        }

        // ---------------- 画布索引 ----------------

        void RebuildCanvasIndex()
        {
            _hits.Clear();
            if (ConfigDatabase.Canvas == null || ConfigDatabase.Canvas.canvases == null) return;
            foreach (var c in ConfigDatabase.Canvas.canvases)
            {
                var go = GameObject.Find("Canvas_" + c.id);
                if (go != null) _hits.Add(new CanvasHit { cfg = c, tr = go.transform });
            }
        }

        Camera FindCamera()
        {
            if (_cam != null && _cam.isActiveAndEnabled) return _cam;
            var cams = UnityEngine.Object.FindObjectsByType<Camera>(FindObjectsSortMode.None);
            Camera best = null;
            foreach (var c in cams)
            {
                if (c == null || !c.isActiveAndEnabled || c.targetTexture != null) continue;
                if (best == null || c.depth >= best.depth) best = c;
            }
            _cam = best;
            return _cam;
        }

        /// <summary>单模块场景按运行期屏幕比例重新取景：把本模块的画面和感应区一并框进来。</summary>
        void FitSingleModuleCamera()
        {
            var cam = FindCamera();
            if (cam == null) return;
            var boot = UnityEngine.Object.FindAnyObjectByType<VenueBootstrap>();
            if (boot == null || boot.buildAll || boot.Modules.Count == 0) return;
            var m = boot.Modules[0].Cfg;
            if (m == null) return;

            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            var any = false;

            if (m.surfaces != null)
                foreach (var s in m.surfaces)
                {
                    if (s == null || s.rect == null) continue;
                    var go = GameObject.Find("Canvas_" + s.canvas);
                    if (go == null) continue;
                    AddBounds(go.transform.position, s.rect, ref min, ref max);
                    any = true;
                }

            if (m.interactions != null)
                foreach (var it in m.interactions)
                {
                    if (it == null) continue;
                    if (!string.IsNullOrEmpty(it.zone)) AddZoneBounds(it.zone, ref min, ref max, ref any);
                    if (it.zones == null) continue;
                    foreach (var zid in it.zones) AddZoneBounds(zid, ref min, ref max, ref any);
                }

            if (!any) return;
            var halfW = (max.x - min.x) * 0.5f;
            var halfH = (max.y - min.y) * 0.5f;
            var aspect = Mathf.Max(0.2f, (float)Screen.width / Mathf.Max(1, Screen.height));
            cam.orthographic = true;
            cam.orthographicSize = Mathf.Max(halfH, halfW / aspect) * 1.04f;
            cam.transform.position = new Vector3((min.x + max.x) * 0.5f, (min.y + max.y) * 0.5f, -0.5f);
            cam.transform.rotation = Quaternion.identity;
        }

        void AddZoneBounds(string zoneId, ref Vector2 min, ref Vector2 max, ref bool any)
        {
            var z = ConfigDatabase.GetZone(zoneId);
            if (z == null || z.rect == null) return;
            var go = GameObject.Find("Canvas_" + z.canvas);
            if (go == null) return;
            AddBounds(go.transform.position, z.rect, ref min, ref max);
            any = true;
        }

        static void AddBounds(Vector3 origin, RectMM rect, ref Vector2 min, ref Vector2 max)
        {
            min = Vector2.Min(min, new Vector2(origin.x + rect.x * 0.001f, origin.y + rect.y * 0.001f));
            max = Vector2.Max(max, new Vector2(origin.x + (rect.x + rect.w) * 0.001f, origin.y + (rect.y + rect.h) * 0.001f));
        }

        void Update()
        {
            if (_fitPending)
            {
                _fitPending = false;
                FitSingleModuleCamera();
            }

            EnsureCamera();
            if (_webcam != null)
            {
                CameraReady = _webcam.Running;
                CameraPresent = _webcam.Present;
            }

            if (Input.GetKeyDown(KeyCode.F5)) { _fitPending = true; }

            // 拖拽一旦开始就必须走完，否则从画布拖到右侧面板上会丢手势。
            if (_dragging)
            {
                if (Input.GetMouseButton(0)) DragSample();
                if (Input.GetMouseButtonUp(0)) EndDrag();
                return;
            }

            if (GuilinEye.UI.TestRigHud.GuiBlocking) return;

            // 窗口失焦时 Input.mousePosition 会退化到 (0,0)，射线照样能打到画布角落，
            // 结果就是“人没碰，D 区却在每 0.5s 踩一脚”。失焦一律不发虚拟触点。
            if (!Application.isFocused) return;

            UpdateHover();

            if (Input.GetMouseButtonDown(0)) BeginDrag(0);
            else if (Input.GetMouseButtonDown(1)) ClickGesture("jump", 3);
            else if (Input.GetMouseButtonDown(2)) ClickGesture("wave", 1);
        }

        // ---------------- 鼠标 → 触点 ----------------

        bool Pick(out CanvasConfig canvas, out string zoneId, out float mmx, out float mmy)
        {
            canvas = null;
            zoneId = null;
            mmx = 0f;
            mmy = 0f;
            var cam = FindCamera();
            if (cam == null || _hits.Count == 0) return false;

            var mp = Input.mousePosition;
            var ray = cam.ScreenPointToRay(new Vector3(mp.x, mp.y, 0f));
            if (Mathf.Abs(ray.direction.z) < 1e-6f) return false;
            var t = (0f - ray.origin.z) / ray.direction.z;
            if (t < 0f) return false;
            var wp = ray.origin + ray.direction * t;

            ZoneConfig best = null;
            CanvasConfig bestCanvas = null;
            float bx = 0f, by = 0f;

            for (var i = 0; i < _hits.Count; i++)
            {
                var h = _hits[i];
                if (_allowed.Count > 0 && !_allowed.Contains(h.cfg.id)) continue;
                if (!string.IsNullOrEmpty(_onlyArea) && h.cfg.area != _onlyArea) continue;
                var local = wp - h.tr.position;
                var x = local.x * 1000f;
                var y = local.y * 1000f;
                if (x < 0f || y < 0f || x > h.cfg.width || y > h.cfg.height) continue;

                var z = SmallestZoneAt(h.cfg.id, x, y);
                if (z == null) continue;
                var area = z.rect.w * z.rect.h;
                if (best == null || area < best.rect.w * best.rect.h)
                {
                    best = z;
                    bestCanvas = h.cfg;
                    bx = x;
                    by = y;
                }
            }

            if (best == null) return false;
            canvas = bestCanvas;
            zoneId = best.id;
            mmx = bx;
            mmy = by;
            return true;
        }

        static ZoneConfig SmallestZoneAt(string canvasId, float x, float y)
        {
            if (ConfigDatabase.Sensors == null || ConfigDatabase.Sensors.zones == null) return null;
            ZoneConfig best = null;
            foreach (var z in ConfigDatabase.Sensors.zones)
            {
                if (z == null || z.rect == null || z.canvas != canvasId) continue;
                if (!z.rect.Contains(x, y)) continue;
                if (best == null || z.rect.w * z.rect.h < best.rect.w * best.rect.h) best = z;
            }
            return best;
        }

        static string SensorOf(string zoneId)
        {
            var z = ConfigDatabase.GetZone(zoneId);
            return z != null && !string.IsNullOrEmpty(z.sensor) ? z.sensor : "MOUSE";
        }

        void UpdateHover()
        {
            CanvasConfig canvas;
            string zone;
            float x, y;
            if (!Pick(out canvas, out zone, out x, out y))
            {
                if (!string.IsNullOrEmpty(_hoverZone)) LeaveZone(_hoverZone, HoverMm.x, HoverMm.y);
                _hoverZone = null;
                HoverZone = "-";
                HoverCanvas = "-";
                return;
            }

            HoverZone = zone;
            HoverCanvas = canvas != null ? canvas.id : "-";
            HoverMm = new Vector2(x, y);

            var now = Time.realtimeSinceStartup;
            if (zone != _hoverZone)
            {
                if (!string.IsNullOrEmpty(_hoverZone)) LeaveZone(_hoverZone, x, y);
                _hoverZone = zone;
                var sensor = SensorOf(zone);
                Send(sensor, "presence", zone, x, y, 1, null, 0.95f);
                Send(sensor, "point", zone, x, y, 0, null, 0.95f);
                _nextHoverPoint = now + 0.1f;
                _nextHoverPresence = now + 0.5f;
            }

            if (now >= _nextHoverPoint)
            {
                _nextHoverPoint = now + 0.1f;
                Send(SensorOf(zone), "point", zone, x, y, 0, null, 0.9f);
            }
            if (now >= _nextHoverPresence)
            {
                _nextHoverPresence = now + 0.5f;
                Send(SensorOf(zone), "presence", zone, x, y, 1, null, 0.9f);
            }
        }

        void LeaveZone(string zone, float x, float y)
        {
            Send(SensorOf(zone), "leave", zone, x, y, 0, null, 0.9f);
        }

        void BeginDrag(int button)
        {
            CanvasConfig canvas;
            string zone;
            float x, y;
            if (!Pick(out canvas, out zone, out x, out y))
            {
                LastAction = "点击空白处（无感应区）";
                return;
            }
            _dragging = true;
            _dragZone = zone;
            _dragSensor = SensorOf(zone);
            _dragStart = new Vector2(x, y);
            _dragLast = _dragStart;
            _dragStartTime = Time.realtimeSinceStartup;
            _path.Clear();
            _path.Add(new Vector3(x, y, _dragStartTime));

            Send(_dragSensor, "point", zone, x, y, 0, null, 1f);
            Send(_dragSensor, "touch", zone, x, y, 0, null, 1f);
            Send(_dragSensor, "presence", zone, x, y, 1, null, 1f);
            LastAction = "下行 " + zone;
        }

        void DragSample()
        {
            CanvasConfig canvas;
            string zone;
            float x, y;
            if (!Pick(out canvas, out zone, out x, out y)) return;
            var now = Time.realtimeSinceStartup;
            if (_path.Count > 0 && now - _path[_path.Count - 1].z < 0.05f) return;
            _dragLast = new Vector2(x, y);
            _path.Add(new Vector3(x, y, now));
            if (_path.Count > 90) _path.RemoveAt(0);
            Send(_dragSensor, "point", _dragZone, x, y, 0, null, 1f);
        }

        void EndDrag()
        {
            _dragging = false;
            if (string.IsNullOrEmpty(_dragZone)) return;
            CanvasConfig canvas;
            string zone;
            float x, y;
            if (!Pick(out canvas, out zone, out x, out y)) { x = _dragLast.x; y = _dragLast.y; }

            var dur = Mathf.Max(0.02f, Time.realtimeSinceStartup - _dragStartTime);
            var dx = x - _dragStart.x;
            var dy = y - _dragStart.y;
            var zc = ConfigDatabase.GetZone(_dragZone);
            var w = zc != null && zc.rect != null ? Mathf.Max(1f, zc.rect.w) : 1000f;
            var h = zc != null && zc.rect != null ? Mathf.Max(1f, zc.rect.h) : 1000f;

            var reversals = CountReversals(w * 0.06f);
            var move = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy));
            string gesture = null;
            if (reversals >= 2 && dur <= 2.0f && move >= 60f) gesture = "wave";
            else if (Mathf.Abs(dx) >= w * 0.10f && Mathf.Abs(dx) > Mathf.Abs(dy) * 0.6f && dur <= 2.0f) gesture = dx > 0 ? "swipe_right" : "swipe_left";
            else if (dy >= h * 0.15f && dur <= 1.2f) gesture = "jump";
            else if (-dy >= h * 0.15f && dur <= 1.6f) gesture = "raise_hands";
            else if (move < 90f && dur <= 0.4f) gesture = "wave"; // 单击：手势类模块（C01/C02）用 wave 兜底

            if (!string.IsNullOrEmpty(gesture))
            {
                Send(_dragSensor, "gesture", _dragZone, x, y, 0, gesture, 1f);
                Send(_dragSensor, "point", _dragZone, x, y, 0, null, 1f);
            }
            LastAction = (string.IsNullOrEmpty(gesture) ? "拖拽未成手势" : "手势 " + gesture)
                         + " @ " + _dragZone + "  dx=" + dx.ToString("0") + "mm  " + dur.ToString("0.00") + "s";

            Send(_dragSensor, "touch", _dragZone, x, y, 0, null, 1f);
            Send(_dragSensor, "leave", _dragZone, x, y, 0, null, 1f);
            _dragZone = null;
        }

        int CountReversals(float minAmp)
        {
            var reversals = 0;
            var lastDir = 0;
            float lastX = 0f;
            var haveLast = false;
            for (var i = 0; i < _path.Count; i++)
            {
                var px = _path[i].x;
                if (!haveLast) { lastX = px; haveLast = true; continue; }
                var d = px - lastX;
                if (Mathf.Abs(d) < minAmp) continue;
                var dir = d > 0 ? 1 : -1;
                if (lastDir != 0 && dir != lastDir) reversals++;
                lastDir = dir;
                lastX = px;
            }
            return reversals;
        }

        void ClickGesture(string gesture, int count)
        {
            CanvasConfig canvas;
            string zone;
            float x, y;
            if (!Pick(out canvas, out zone, out x, out y)) return;
            var sensor = SensorOf(zone);
            Send(sensor, "gesture", zone, x, y, 0, gesture, 1f);
            Send(sensor, "jump", zone, x, y, count, null, 1f);
            Send(sensor, "count", zone, x, y, count, null, 1f);
            LastAction = "手势 " + gesture + " @ " + zone;
        }

        void Send(string sensor, string type, string zone, float x, float y, int count, string gesture, float conf)
        {
            var e = new SensorEvent
            {
                sensorId = string.IsNullOrEmpty(sensor) ? "MOUSE" : sensor,
                type = type,
                zoneId = zone,
                x = x,
                y = y,
                hasPosition = true,
                confidence = conf,
                count = count,
                gesture = gesture,
                trackingId = "TEST-" + sensor + "-" + zone,
                timestampMs = (long)(Time.realtimeSinceStartup * 1000f)
            };
            var hub = SensorHub.Instance;
            if (hub != null) hub.Emit(e);
            else SensorHub.Enqueue(e);
        }

        // ---------------- 摄像头 → S1/S2/S3 ----------------

        void EnsureCamera()
        {
            var now = Time.realtimeSinceStartup;
            if (_webcam != null) return;
            if (now < _nextCamKick) return;
            _nextCamKick = now + 3f;

            var hub = SensorHub.Instance;
            if (hub == null) return;

            // 参数源里可能已经注册了一台 WEBCAM-S1（固定在 C01）；测试台接管它，改由当前模块驱动。
            var existing = hub.Get("WEBCAM-S1") as WebcamMotionProvider;
            if (existing != null)
            {
                try { existing.StopProvider(); } catch { }
                _webcam = existing;
                _webcam.EnableGestures();
                _webcam.SetTarget(CameraZone == "-" ? "S1" : CameraSensor, CameraZone == "-" ? "C01" : CameraZone);
                _webcam.StartProvider(SensorHub.Enqueue);
                Debug.Log("[TestRig] 接管参数源摄像头 WEBCAM-S1 → " + CameraSensor + "/" + CameraZone);
                return;
            }

            var ep = new WebcamEndpoint
            {
                enabled = true,
                fallbackOnly = false,
                deviceIndex = 0,
                width = 640,
                height = 480,
                fps = 30,
                gesture = true,
                flipX = true,
                motionThreshold = 0.06f,
                presenceRatio = 0.012f,
                sensorId = string.IsNullOrEmpty(CameraSensor) || CameraSensor == "-" ? "S1" : CameraSensor,
                zone = string.IsNullOrEmpty(CameraZone) || CameraZone == "-" ? "C01" : CameraZone
            };
            _webcam = new WebcamMotionProvider(ep);
            hub.Register(_webcam);
            _webcam.StartProvider(SensorHub.Enqueue);
            Debug.Log("[TestRig] 新建测试摄像头 → " + ep.sensorId + "/" + ep.zone);
        }

        // ---------------- 模块 ↔ 场景 ----------------

        void ResolveModuleForScene(string sceneName)
        {
            string moduleId = null;
            var isModuleScene = false;
            if (ConfigDatabase.Installations != null && ConfigDatabase.Installations.modules != null)
            {
                foreach (var m in ConfigDatabase.Installations.modules)
                    if (m.id == sceneName) { moduleId = m.id; isModuleScene = true; break; }
            }
            if (moduleId == null)
            {
                var boot = UnityEngine.Object.FindAnyObjectByType<VenueBootstrap>();
                if (boot != null && boot.Modules.Count > 0) moduleId = boot.Modules[0].Id;
            }

            _allowed.Clear();
            _onlyArea = null;
            switch (sceneName)
            {
                case "Entrance": _onlyArea = "A"; break;
                case "Education": _onlyArea = "B"; break;
                case "Family": _onlyArea = "C"; break;
                case "Hall": _onlyArea = "D"; break;
            }
            if (isModuleScene) CollectAllowedCanvases(moduleId);
            SetModule(moduleId);
        }

        /// <summary>本模块涉及的画布：自身画面 + 所有感应区所在画布（D 区画面在墙、踩点在 D-FLOOR）。</summary>
        void CollectAllowedCanvases(string moduleId)
        {
            var m = ConfigDatabase.GetModule(moduleId);
            if (m == null) return;
            if (m.surfaces != null)
                foreach (var s in m.surfaces)
                    if (s != null && !string.IsNullOrEmpty(s.canvas)) _allowed.Add(s.canvas);
            if (m.interactions == null) return;
            foreach (var it in m.interactions)
            {
                if (it == null) continue;
                if (!string.IsNullOrEmpty(it.zone))
                {
                    var z = ConfigDatabase.GetZone(it.zone);
                    if (z != null) _allowed.Add(z.canvas);
                }
                if (it.zones == null) continue;
                foreach (var zid in it.zones)
                {
                    var z = ConfigDatabase.GetZone(zid);
                    if (z != null) _allowed.Add(z.canvas);
                }
            }
        }

        public void SetModule(string moduleId)
        {
            CurrentModule = string.IsNullOrEmpty(moduleId) ? "-" : moduleId;
            var m = ConfigDatabase.GetModule(moduleId);
            var zone = PrimaryZoneOf(m);
            if (zone == null) return;
            var sensor = string.IsNullOrEmpty(zone.sensor) ? "S1" : zone.sensor;
            CameraSensor = sensor;
            CameraZone = zone.id;
            if (_webcam != null) _webcam.SetTarget(sensor, zone.id);
        }

        public static ZoneConfig PrimaryZoneOf(ModuleConfig m)
        {
            if (m == null) return null;
            if (m.interactions != null)
            {
                // 优先取体感/传感器驱动的感应区，其次退回第一个带坐标的区
                foreach (var it in m.interactions)
                {
                    if (it == null || string.IsNullOrEmpty(it.zone)) continue;
                    return ConfigDatabase.GetZone(it.zone);
                }
                foreach (var it in m.interactions)
                {
                    if (it == null || it.zones == null) continue;
                    foreach (var z in it.zones) { var zc = ConfigDatabase.GetZone(z); if (zc != null) return zc; }
                }
            }
            return null;
        }
    }
}
