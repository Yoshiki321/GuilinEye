using System;
using System.Collections;
using System.Collections.Generic;
using GuilinEye.Core;
using GuilinEye.Hardware;
using GuilinEye.Installations;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GuilinEye.UI
{
    /// <summary>
    /// 全量测试台（控幕与软件分离）：所有触发都走真实事件链（SensorHub.Emit → InstallationBase.OnSensor
    /// 或 VenueBus.Publish → 模块订阅），不直接改模块私有状态。屏幕上提供按钮/快捷键，并支持用鼠标
    /// 在雷达选区小地图或游戏画面上按住/拖动，模拟雷达/TUIO/手势点（point/gesture/presence/leave）。
    /// F8 显示/隐藏，F9 雷达模拟开关，1-9 触发对应动作，F5 重载场景，Tab 切模块（组合场景），
    /// 空格 暂停/继续（A01 单场景仍为招手），←/→ 切段，R 归零，F1-F4 切组合场景。
    /// </summary>
    public class TestDeckHud : MonoBehaviour
    {
        public static TestDeckHud Instance { get; private set; }

        class DeckAction
        {
            public string label;
            public Action run;
        }

        class RadarZone
        {
            public string id, canvas, sensor, eventType;
            public RectMM rect;
            public float X { get { return rect.x + rect.w * 0.5f; } }
            public float Y { get { return rect.y + rect.h * 0.5f; } }
        }

        VenueBootstrap _venue;
        readonly List<InstallationBase> _modules = new List<InstallationBase>();
        int _selected;
        bool _showDeck;
        bool _initDone;
        bool _radarOn = true;
        float _nextRefresh;
        string _fps = "-";
        float _hintUntil;

        readonly List<DeckAction> _actions = new List<DeckAction>();
        InstallationBase _actionsFor;
        int _workSeq;
        int _tidSeq;
        int _pressSeq;

        // 雷达选区（按当前模块交互区所在画布生成）
        CanvasConfig _radarCanvas;
        readonly List<RadarZone> _radarZones = new List<RadarZone>();

        // 鼠标雷达按压状态
        bool _pressing;
        RadarZone _pressZone;
        float _px, _py;
        string _pTid;
        float _nextRepeat;
        string _lastRadar = "-";

        // 屏幕坐标记录（GUI 左上原点）
        Rect _panelRect;
        Rect _mapScreenRect;

        // 事件回显
        readonly List<string> _logs = new List<string>();
        IDisposable _busSub;
        GUIStyle _title, _small, _btn, _zoneStyle, _hintStyle;
        Texture2D _hintBg, _fillTex;

        void Awake()
        {
            Instance = this;
        }

        void Start()
        {
            _busSub = VenueBus.Subscribe("sensor.event", OnBusSensor);
        }

        void OnDestroy()
        {
            if (_busSub != null) { _busSub.Dispose(); _busSub = null; }
            if (Instance == this) Instance = null;
            if (_hintBg != null) Destroy(_hintBg);
            if (_fillTex != null) Destroy(_fillTex);
        }

        bool IsSingleA01()
        {
            return _venue != null && !_venue.buildAll && _modules.Count == 1 && _modules[0] != null && _modules[0].Id == "A01";
        }

        static bool HasArg(string arg)
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length; i++)
                if (string.Equals(args[i], arg, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        void EnsureInit()
        {
            if (_venue == null) _venue = FindAnyObjectByType<VenueBootstrap>();
            if (_modules.Count == 0)
            {
                if (_venue != null && _venue.Modules != null)
                {
                    for (var i = 0; i < _venue.Modules.Count; i++)
                        if (_venue.Modules[i] != null) _modules.Add(_venue.Modules[i]);
                }
                if (_modules.Count == 0)
                {
                    var found = FindObjectsByType<InstallationBase>(FindObjectsInactive.Exclude);
                    for (var i = 0; i < found.Length; i++) if (found[i] != null) _modules.Add(found[i]);
                }
            }
            if (_initDone) return;
            if (_modules.Count == 0) return;
            _initDone = true;
            var dev = Application.isEditor || Debug.isDebugBuild || HasArg("-testdeck");
            _showDeck = dev && !IsSingleA01();
            _selected = 0;
            SelectModule(0, false);
        }

        InstallationBase CurrentModule
        {
            get
            {
                if (_modules.Count == 0) return null;
                _selected = Mathf.Clamp(_selected, 0, _modules.Count - 1);
                return _modules[_selected];
            }
        }

        void SelectModule(int index, bool autoLocate = true)
        {
            if (_modules.Count == 0) return;
            index = Mathf.Clamp(index, 0, _modules.Count - 1);
            if (index != _selected) EndPress();
            _selected = index;
            var m = CurrentModule;
            if (m == null) return;
            if (autoLocate) LocateModuleSegment(m);
            RebuildRadar(m);
            RebuildActions(m);
        }

        void LocateModuleSegment(InstallationBase m)
        {
            if (m == null || m.Clock == null || m.Clock.Show == null) return;
            if (m.Cfg != null && m.Cfg.show == "D-MASTER")
            {
                if (m.Clock.Current == null || m.Clock.Current.id != m.Id)
                    m.SeekSegment(m.Id);
            }
        }

        void RebuildActions(InstallationBase m)
        {
            if (m == _actionsFor && _actions.Count > 0) return;
            _actionsFor = m;
            _actions.Clear();
            if (m == null) return;
            switch (m.Id)
            {
                case "A01":
                    AddAction("S3 迎客 presence（90s 冷却）", () => Emit("S3-ENTRY", "presence", 0, 0, false, 0, NewTid(m, "S3")));
                    AddAction("招手 wave（绕过冷却）", () => { VenueBus.Publish("a01.qinglan.wave", "testdeck", null); AddLog("→ a01.qinglan.wave"); });
                    break;
                case "A02":
                    // 常驻无互动；测试媒体源切换（摄像头优先 → 合成视频 → 原帧序列）
                    AddAction("媒体源：摄像头（实时，替代视频）", () => PublishBus("a02.source.camera", "camera"));
                    AddAction("媒体源：合成视频 mp4", () => PublishBus("a02.source.video", "video"));
                    AddAction("媒体源：原帧序列 4 层", () => PublishBus("a02.source.frames", "frames"));
                    AddAction("媒体源：自动（摄像头→视频→帧）", () => PublishBus("a02.source.auto", "auto"));
                    break;
                case "A03":
                    AddAction("S3-ENTRY 迎客 greet（presence）", () => Emit("S3-ENTRY", "presence", 0, 0, false, 0, NewTid(m, "S3")));
                    AddAction("T1 入卷 a04.presence（point）", () => EmitAtZone("T1", "point", true, 0, NewTid(m, "T1")));
                    break;
                case "B01":
                    AddAction("T1 长按 3s → counter", () => StartCoroutine(HoldRoutine(m.Id, "T1", 3.15f, "point")));
                    AddAction("T2 掠过 → sweep dissolve", () => StartCoroutine(SweepT2Routine(m.Id)));
                    AddAction("T3 悬停 0.8s → moon", () => StartCoroutine(HoldRoutine(m.Id, "T3", 1.05f, "point")));
                    AddAction("彩蛋：T1+T2+T3 三人同时", () => StartCoroutine(B01EasterEggRoutine(m.Id)));
                    break;
                case "B02":
                    foreach (var z in new[] { "T4-MIFEN", "T4-GUIJU", "T4-TUANSHAN", "T4-YOUCHA", "T4-TIANQIN" })
                    {
                        var zz = z;
                        AddAction(zz + " 悬停 0.8s（名称牌/特写交替）", () => StartCoroutine(HoldRoutine(m.Id, zz, 0.95f, "point")));
                    }
                    break;
                case "B03":
                    AddAction("T5 长按 3s 朝阳入场", () => StartCoroutine(HoldRoutine(m.Id, "T5", 3.15f, "point")));
                    AddAction("T6 长按 3s 水月入场", () => StartCoroutine(HoldRoutine(m.Id, "T6", 3.15f, "point")));
                    AddAction("双人同时入场 T5+T6（3s）", () => StartCoroutine(B03DoubleEnterRoutine(m.Id)));
                    AddAction("T7 长按 1.5s 题名石", () => StartCoroutine(HoldRoutine(m.Id, "T7", 1.65f, "point")));
                    AddAction("T8 长按 1.5s 入局", () => StartCoroutine(HoldRoutine(m.Id, "T8", 1.65f, "point")));
                    AddAction("双人选字 T5+T6（选字段）", () =>
                    {
                        EmitAtZone("T5", "point", true, 0, NewTid(m, "T5"));
                        EmitAtZone("T6", "point", true, 0, NewTid(m, "T6"));
                    });
                    AddAction("朝阳写一字 T5（划+抬）", () => StartCoroutine(StrokeRoutine("T5", 2050f, 1200f, 2650f, 1200f)));
                    AddAction("水月写一字 T6（划+抬）", () => StartCoroutine(StrokeRoutine("T6", 3450f, 1200f, 4050f, 1200f)));
                    AddAction("双人写满本局（各 5 字）", () => StartCoroutine(B03WriteFullRoutine()));
                    AddAction("拓片测试：预置 b03.rounds=49", () =>
                    {
                        PlayerPrefs.SetInt("b03.rounds", 49);
                        PlayerPrefs.Save();
                        AddLog("b03.rounds=49（下一局结算生成拓片）");
                    });
                    break;
                case "B04":
                    AddAction("落字「桂」b04.dropChar", () => PublishBus("b04.dropChar", "桂"));
                    AddAction("落字「月」b04.dropChar", () => PublishBus("b04.dropChar", "月"));
                    AddAction("连落 12 字（残影上限）", () => StartCoroutine(B04BatchRoutine()));
                    break;
                case "C01":
                    AddAction("驱动灵象 gesture（自动切「对局」）", () =>
                    {
                        EnsureSegment(m, "对局");
                        Emit("C01", "gesture", 0, 0, false, 0, NewTid(m, "C01"));
                    });
                    break;
                case "C02":
                    AddAction("拨云 ×1 gesture（自动切「拨云」）", () =>
                    {
                        EnsureSegment(m, "拨云");
                        Emit("C02", "gesture", 6360f, 1800f, true, 0, NewTid(m, "C02"));
                    });
                    AddAction("划江找石 ×1（自动切「划江」）", () =>
                    {
                        EnsureSegment(m, "划江");
                        Emit("C02", "gesture", 0, 0, false, 0, NewTid(m, "C02"));
                    });
                    AddAction("唤雨 count=3（自动切「唤雨」）", () =>
                    {
                        EnsureSegment(m, "唤雨");
                        Emit("C02", "gesture", 6360f, 1800f, false, 3, NewTid(m, "C02"));
                    });
                    break;
                case "C03":
                    AddAction("放灯「平安」c03.wish", () => PublishBus("c03.wish", "平安"));
                    AddAction("放灯「学业」c03.wish", () => PublishBus("c03.wish", "学业"));
                    AddAction("连放 13 盏（并发上限 12）", () => StartCoroutine(C03BatchRoutine()));
                    AddAction("整点齐放 show.hourly.breathe", PublishHourly);
                    break;
                case "C04":
                    AddAction("投画 c04.work ×1", () => PublishBus("c04.work", "w" + (++_workSeq)));
                    AddAction("批量投 18 幅 c04.work", () => StartCoroutine(C04BatchRoutine()));
                    AddAction("窗口内（跳到 0s）", () => { if (m.Clock != null) m.Clock.Seek(0); });
                    AddAction("窗口外（跳到 730s）", () => { if (m.Clock != null) m.Clock.Seek(730); });
                    AddAction("收拢轮换（跳到下一个 300s 边界）", () =>
                    {
                        if (m.Clock == null || m.Clock.Show == null) return;
                        var cur = (float)m.Clock.ShowSeconds;
                        var bucket = Mathf.FloorToInt(cur / 300f);
                        var target = Mathf.Min((bucket + 1) * 300f + 0.5f, m.Clock.Show.cycle - 1f);
                        m.Clock.Seek(target);
                    });
                    break;
                case "C05":
                    AddAction("下单成印 c05.order（805331）", () => PublishBus("c05.order", "805331"));
                    AddAction("下单成印 c05.order（593081）", () => PublishBus("c05.order", "593081"));
                    AddAction("确认纹样（切「确认」段）", () => EnsureSegment(m, "确认"));
                    AddAction("回待选（切「选纹样」段）", () => EnsureSegment(m, "选纹样"));
                    break;
                case "D01":
                    foreach (var z in FloorZones(m)) { var zz = z; AddAction(zz + " 踩踏 presence", () => StartCoroutine(TapPresenceRoutine(zz, 0.55f))); }
                    AddAction("F1 长按站定 3.5s（花叶聚拢）", () => StartCoroutine(StandRoutine("F1", 3.5f)));
                    AddAction("全部抬脚 leave", () => EmitLeaveAll(m));
                    break;
                case "D02":
                    foreach (var z in FloorZones(m)) { var zz = z; AddAction(zz + " 踩踏 → step 生花", () => StartCoroutine(TapPresenceRoutine(zz, 0.35f))); }
                    AddAction("F5 跳跃 count=3（jumpBurst）", () => EmitAtZone("F5", "presence", true, 3, NewTid(m, "F5")));
                    break;
                case "D03":
                    foreach (var z in FloorZones(m)) { var zz = z; AddAction(zz + " 踩下（月影碎→合）", () => StartCoroutine(TapPresenceRoutine(zz, 0.55f))); }
                    AddAction("三人同踩 count=3（F5）", () => EmitAtZone("F5", "presence", true, 3, NewTid(m, "F5")));
                    AddAction("全部抬脚 leave", () => EmitLeaveAll(m));
                    break;
                case "D04":
                    foreach (var z in FloorZones(m)) { var zz = z; AddAction(zz + " 划开江纹 presence", () => StartCoroutine(TapPresenceRoutine(zz, 0.45f))); }
                    AddAction("九块连踩 allNine（9 区 presence）", () => StartCoroutine(D04AllNineRoutine(m)));
                    break;
                case "D05":
                    foreach (var z in FloorZones(m)) { var zz = z; AddAction(zz + " 踩到落花 presence", () => StartCoroutine(TapPresenceRoutine(zz, 0.35f))); }
                    break;
            }
            if (_actions.Count == 0)
                AddAction("（本模块无物理/H5 互动，用段按钮或时钟滑块测试）", () => { });
        }

        void AddAction(string label, Action run)
        {
            _actions.Add(new DeckAction { label = label, run = run });
        }

        List<string> FloorZones(InstallationBase m)
        {
            var list = new List<string>();
            foreach (var z in m.Zones)
                if (z != null && z.Length >= 2 && z[0] == 'F' && char.IsDigit(z[1])) list.Add(z);
            list.Sort((a, b) => string.CompareOrdinal(a, b));
            return list;
        }

        void EnsureSegment(InstallationBase m, string segmentId)
        {
            if (m == null || m.Clock == null || m.Clock.Show == null || m.Clock.Show.segments == null) return;
            if (m.Clock.Current != null && m.Clock.Current.id == segmentId) return;
            m.SeekSegment(segmentId);
        }

        void RebuildRadar(InstallationBase m)
        {
            _radarCanvas = null;
            _radarZones.Clear();
            _mapScreenRect = new Rect(0, 0, 0, 0);
            if (m == null || ConfigDatabase.Sensors == null) return;
            // 按画布分组，取交互区最多的画布（并列时优先模块第一画面所在画布）
            var groups = new Dictionary<string, List<RadarZone>>();
            var order = new List<string>();
            foreach (var zid in m.Zones)
            {
                var zc = ConfigDatabase.GetZone(zid);
                if (zc == null || zc.rect == null || string.IsNullOrEmpty(zc.canvas)) continue;
                if (ConfigDatabase.GetCanvas(zc.canvas) == null) continue;
                var rz = new RadarZone
                {
                    id = zc.id, canvas = zc.canvas, sensor = zc.sensor, rect = zc.rect,
                    eventType = EventTypeForZone(m, zc.id)
                };
                List<RadarZone> g;
                if (!groups.TryGetValue(zc.canvas, out g)) { g = new List<RadarZone>(); groups[zc.canvas] = g; order.Add(zc.canvas); }
                g.Add(rz);
            }
            if (order.Count == 0) return;
            string prefer = m.Cfg != null && m.Cfg.surfaces != null && m.Cfg.surfaces.Length > 0 ? m.Cfg.surfaces[0].canvas : null;
            var best = order[0];
            for (var i = 1; i < order.Count; i++)
            {
                var c = order[i];
                if (groups[c].Count > groups[best].Count || (groups[c].Count == groups[best].Count && c == prefer)) best = c;
            }
            if (prefer != null && groups.ContainsKey(prefer))
            {
                // 并列时优先 prefer（模块主画面）
                if (groups[prefer].Count == groups[best].Count) best = prefer;
            }
            _radarCanvas = ConfigDatabase.GetCanvas(best);
            _radarZones.AddRange(groups[best]);
            _radarZones.Sort((a, b) => a.rect.x.CompareTo(b.rect.x));
            for (var i = 0; i < _radarZones.Count; i++)
                if (string.IsNullOrEmpty(_radarZones[i].eventType)) _radarZones[i].eventType = "point";
        }

        string EventTypeForZone(InstallationBase m, string zoneId)
        {
            string fallback = null;
            if (m.Cfg != null && m.Cfg.interactions != null)
            {
                foreach (var it in m.Cfg.interactions)
                {
                    if (it == null) continue;
                    var match = it.zone == zoneId || (it.zones != null && Array.IndexOf(it.zones, zoneId) >= 0);
                    if (!match) continue;
                    if (it.type == "gesture") return "gesture";
                    if (it.type == "floorStep" || it.type == "floorSwipe" || it.type == "presence") { if (fallback == null) fallback = "presence"; continue; }
                    if (it.type == "multiTouch") continue;
                    return "point";
                }
            }
            return fallback ?? "point";
        }

        // ---------- 事件注入 ----------

        string NewTid(InstallationBase m, string zone)
        {
            _tidSeq++;
            return "SIM-" + (m != null ? m.Id : "X") + "-" + zone + "-" + _tidSeq;
        }

        void Emit(string zone, string type, float x, float y, bool hasPos, int count, string tid, string sensorOverride = null)
        {
            var hub = SensorHub.Instance;
            if (hub == null)
            {
                AddLog("SensorHub 未就绪");
                return;
            }
            var zc = ConfigDatabase.GetZone(zone);
            var sensor = sensorOverride ?? (zc != null && !string.IsNullOrEmpty(zc.sensor) ? zc.sensor : "TEST");
            if (string.IsNullOrEmpty(tid)) tid = "SIM-" + (++_tidSeq);
            hub.Emit(new SensorEvent
            {
                sensorId = sensor,
                type = type,
                zoneId = zone,
                x = x,
                y = y,
                hasPosition = hasPos,
                count = count,
                confidence = 1f,
                trackingId = tid,
                timestampMs = 0
            });
            if (type != "leave")
                _lastRadar = string.Format("{0} {1} {2} ({3:0},{4:0}){5}", zone, type, sensor, x, y, count > 0 ? " count=" + count : "");
        }

        void EmitAtZone(string zone, string type, bool hasPos, int count, string tid)
        {
            float cx = 0f, cy = 0f;
            var zc = ConfigDatabase.GetZone(zone);
            if (zc != null && zc.rect != null) { cx = zc.rect.x + zc.rect.w * 0.5f; cy = zc.rect.y + zc.rect.h * 0.5f; }
            Emit(zone, type, cx, cy, hasPos, count, tid);
        }

        void EmitLeave(string zone, float x, float y, bool hasPos, string tid)
        {
            Emit(zone, "leave", x, y, hasPos, 0, tid);
        }

        void EmitLeaveAll(InstallationBase m)
        {
            if (m == null) return;
            foreach (var zid in m.Zones)
            {
                var zc = ConfigDatabase.GetZone(zid);
                if (zc == null || zc.rect == null) continue;
                EmitLeave(zid, zc.rect.x + zc.rect.w * 0.5f, zc.rect.y + zc.rect.h * 0.5f, true, "SIM-" + (++_tidSeq));
            }
            AddLog("→ 全部 leave");
        }

        void PublishBus(string type, string payload)
        {
            VenueBus.Publish(type, "testdeck", payload);
            AddLog("→ " + type + " " + payload);
        }

        void PublishHourly()
        {
            VenueBus.Publish("show.hourly.breathe", "testdeck", DateTime.Now.ToString("yyyy-MM-dd HH:00"));
            AddLog("→ show.hourly.breathe（整点收白 + C03 齐放）");
        }

        void OnBusSensor(VenueEvent e)
        {
            var se = e != null ? e.payload as SensorEvent : null;
            if (se == null) return;
            AddLog("✔ " + se.sensorId + "/" + se.type + "@" + se.zoneId
                + (se.hasPosition ? " (" + se.x.ToString("0") + "," + se.y.ToString("0") + ")" : "")
                + (se.count > 0 ? " count=" + se.count : ""));
        }

        void AddLog(string s)
        {
            _logs.Add(Time.time.ToString("0.0") + "s  " + s);
            while (_logs.Count > 4) _logs.RemoveAt(0);
        }

        // ---------- 自动/半自动手势协程 ----------

        float RepeatInterval(InstallationBase m, RadarZone z)
        {
            if (z != null && (z.eventType == "presence"))
            {
                if (m != null && m.Id == "D01") return 0.3f;
                if (m != null && m.Id == "D03") return 0.5f;
                return 999f; // 其它地面模块一次按下只触发一次动作
            }
            return 0.1f;
        }

        bool ZoneCenter(string zone, out float x, out float y)
        {
            x = y = 0f;
            var zc = ConfigDatabase.GetZone(zone);
            if (zc == null || zc.rect == null) return false;
            x = zc.rect.x + zc.rect.w * 0.5f;
            y = zc.rect.y + zc.rect.h * 0.5f;
            return true;
        }

        IEnumerator HoldRoutine(string moduleId, string zone, float seconds, string type)
        {
            float x, y;
            ZoneCenter(zone, out x, out y);
            var tid = "SIM-" + moduleId + "-" + zone + "-" + (++_tidSeq);
            Emit(zone, type, x, y, true, 0, tid);
            var end = Time.time + seconds;
            while (Time.time < end)
            {
                yield return new WaitForSeconds(0.1f);
                Emit(zone, type, x, y, true, 0, tid);
            }
            EmitLeave(zone, x, y, true, tid);
        }

        IEnumerator SweepT2Routine(string moduleId)
        {
            var tid = "SIM-" + moduleId + "-T2-" + (++_tidSeq);
            Emit("T2", "point", 4250f, 1500f, true, 0, tid);
            yield return new WaitForSeconds(0.1f);
            Emit("T2", "point", 4750f, 1500f, true, 0, tid);
            yield return new WaitForSeconds(0.08f);
            EmitLeave("T2", 4750f, 1500f, true, tid);
        }

        IEnumerator B01EasterEggRoutine(string moduleId)
        {
            var zones = new[] { "T1", "T2", "T3" };
            var tids = new string[zones.Length];
            for (var i = 0; i < zones.Length; i++)
            {
                float x, y;
                ZoneCenter(zones[i], out x, out y);
                tids[i] = "SIM-" + moduleId + "-" + zones[i] + "-" + (++_tidSeq);
                Emit(zones[i], "point", x, y, true, 0, tids[i]);
            }
            AddLog("→ 三人彩蛋：T1+T2+T3 不同 trackingId");
            yield return new WaitForSeconds(0.15f);
            for (var i = 0; i < zones.Length; i++)
            {
                float x, y;
                ZoneCenter(zones[i], out x, out y);
                EmitLeave(zones[i], x, y, true, tids[i]);
            }
        }

        IEnumerator B03DoubleEnterRoutine(string moduleId)
        {
            float x1, y1, x2, y2;
            ZoneCenter("T5", out x1, out y1);
            ZoneCenter("T6", out x2, out y2);
            var t1 = "SIM-" + moduleId + "-T5-" + (++_tidSeq);
            var t2 = "SIM-" + moduleId + "-T6-" + (++_tidSeq);
            Emit("T5", "point", x1, y1, true, 0, t1);
            Emit("T6", "point", x2, y2, true, 0, t2);
            var end = Time.time + 3.15f;
            while (Time.time < end)
            {
                yield return new WaitForSeconds(0.1f);
                Emit("T5", "point", x1, y1, true, 0, t1);
                Emit("T6", "point", x2, y2, true, 0, t2);
            }
            EmitLeave("T5", x1, y1, true, t1);
            EmitLeave("T6", x2, y2, true, t2);
        }

        IEnumerator StrokeSteps(string zone, float x1, float y1, float x2, float y2, string tid)
        {
            var xm = (x1 + x2) * 0.5f;
            var ym = (y1 + y2) * 0.5f;
            Emit(zone, "point", x1, y1, true, 0, tid);
            yield return new WaitForSeconds(0.06f);
            Emit(zone, "point", xm, ym, true, 0, tid);
            yield return new WaitForSeconds(0.06f);
            Emit(zone, "point", x2, y2, true, 0, tid);
            yield return new WaitForSeconds(0.05f);
            EmitLeave(zone, x2, y2, true, tid);
        }

        IEnumerator StrokeRoutine(string zone, float x1, float y1, float x2, float y2)
        {
            var tid = "SIM-STROKE-" + zone + "-" + (++_tidSeq);
            yield return StrokeSteps(zone, x1, y1, x2, y2, tid);
        }

        IEnumerator B03WriteFullRoutine()
        {
            for (var i = 0; i < 5; i++)
            {
                yield return StrokeSteps("T5", 2050f, 1200f + i * 20f, 2650f, 1200f + i * 20f, "SIM-WA-" + (++_tidSeq));
                yield return StrokeSteps("T6", 3450f, 1200f + i * 20f, 4050f, 1200f + i * 20f, "SIM-WB-" + (++_tidSeq));
            }
            AddLog("→ 双方各写 5 字");
        }

        IEnumerator B04BatchRoutine()
        {
            var chars = new[] { '桂', '林', '山', '水', '甲', '天', '下', '月', '象', '鼻', '烟', '雨' };
            for (var i = 0; i < chars.Length; i++)
            {
                VenueBus.Publish("b04.dropChar", "testdeck", chars[i].ToString());
                yield return new WaitForSeconds(0.08f);
            }
            AddLog("→ 连落 12 字");
        }

        IEnumerator C03BatchRoutine()
        {
            var wishes = new[] { "平安", "学业", "团圆", "顺遂" };
            for (var i = 0; i < 13; i++)
            {
                VenueBus.Publish("c03.wish", "testdeck", wishes[i % wishes.Length]);
                yield return new WaitForSeconds(0.1f);
            }
            AddLog("→ 连放 13 盏（超过并发 12 排队）");
        }

        IEnumerator C04BatchRoutine()
        {
            for (var i = 0; i < 18; i++)
            {
                _workSeq++;
                VenueBus.Publish("c04.work", "testdeck", "w" + _workSeq);
                yield return new WaitForSeconds(0.06f);
            }
            AddLog("→ 批量投 18 幅");
        }

        IEnumerator TapPresenceRoutine(string zone, float hold)
        {
            float x, y;
            ZoneCenter(zone, out x, out y);
            var tid = "SIM-TAP-" + zone + "-" + (++_tidSeq);
            Emit(zone, "presence", x, y, true, 0, tid);
            yield return new WaitForSeconds(hold);
            EmitLeave(zone, x, y, true, tid);
        }

        IEnumerator StandRoutine(string zone, float duration)
        {
            float x, y;
            ZoneCenter(zone, out x, out y);
            var tid = "SIM-STAND-" + zone + "-" + (++_tidSeq);
            Emit(zone, "presence", x, y, true, 0, tid);
            var end = Time.time + duration;
            while (Time.time < end)
            {
                yield return new WaitForSeconds(0.3f);
                Emit(zone, "presence", x, y, true, 0, tid);
            }
            EmitLeave(zone, x, y, true, tid);
        }

        IEnumerator D04AllNineRoutine(InstallationBase m)
        {
            var list = FloorZones(m);
            foreach (var z in list)
            {
                float x, y;
                ZoneCenter(z, out x, out y);
                Emit(z, "presence", x, y, true, 0, "SIM-NINE-" + z + "-" + (++_tidSeq));
            }
            yield return new WaitForSeconds(0.5f);
            foreach (var z in list)
            {
                float x, y;
                ZoneCenter(z, out x, out y);
                EmitLeave(z, x, y, true, "SIM-NINE-LV-" + (++_tidSeq));
            }
        }

        // ---------- 鼠标雷达模拟 ----------

        void BeginPress(RadarZone z, float x, float y)
        {
            var m = CurrentModule;
            if (m == null || z == null) return;
            _pressing = true;
            _pressZone = z;
            _px = x;
            _py = y;
            _pTid = "SIM-RADAR-" + m.Id + "-" + (++_pressSeq);
            Emit(z.id, z.eventType, x, y, true, 0, _pTid);
            _nextRepeat = Time.time + RepeatInterval(m, z);
            AddLog("雷达按下 " + z.id + " " + z.eventType);
        }

        void ContinuePress(RadarZone z, float x, float y)
        {
            if (!_pressing || z != _pressZone) return;
            _px = x;
            _py = y;
            var m = CurrentModule;
            if (m != null && Time.time >= _nextRepeat)
            {
                Emit(_pressZone.id, _pressZone.eventType, _px, _py, true, 0, _pTid);
                _nextRepeat = Time.time + RepeatInterval(m, _pressZone);
            }
        }

        void EndPress()
        {
            if (!_pressing) return;
            var z = _pressZone;
            _pressing = false;
            _pressZone = null;
            if (z != null)
                EmitLeave(z.id, _px, _py, true, _pTid);
            _lastRadar = "leave " + (z != null ? z.id : "-");
        }

        RadarZone FindRadarZoneAt(float mmX, float mmY)
        {
            for (var i = 0; i < _radarZones.Count; i++)
                if (_radarZones[i].rect.Contains(mmX, mmY)) return _radarZones[i];
            return null;
        }

        Vector2 MapToMm(Vector2 guiPt)
        {
            if (_radarCanvas == null || _mapScreenRect.width <= 0f) return Vector2.zero;
            var u = Mathf.Clamp01((guiPt.x - _mapScreenRect.x) / _mapScreenRect.width);
            var v = Mathf.Clamp01((guiPt.y - _mapScreenRect.y) / _mapScreenRect.height);
            return new Vector2(u * _radarCanvas.width, (1f - v) * _radarCanvas.height);
        }

        Camera FindScreenCamera()
        {
            Camera best = null;
            var cams = Camera.allCameras;
            for (var i = 0; i < cams.Length; i++)
            {
                var c = cams[i];
                if (c == null || !c.isActiveAndEnabled || c.targetTexture != null) continue;
                if (c.cameraType == CameraType.Preview || c.cameraType == CameraType.Reflection) continue;
                if (best == null || c.depth > best.depth) best = c;
            }
            if (best == null) best = Camera.main;
            return best;
        }

        bool TrySceneToCanvasMm(Vector2 guiPt, out Vector2 mm)
        {
            mm = Vector2.zero;
            if (_radarCanvas == null) return false;
            var cam = FindScreenCamera();
            if (cam == null) return false;
            var root = GameObject.Find("Canvas_" + _radarCanvas.id);
            if (root == null) return false;
            float sx = guiPt.x;
            float sy = Screen.height - guiPt.y;
            Vector3 world;
            if (cam.orthographic)
            {
                world = cam.ScreenToWorldPoint(new Vector3(sx, sy, 10f));
            }
            else
            {
                var ray = cam.ScreenPointToRay(new Vector3(sx, sy, 0f));
                if (Mathf.Abs(ray.direction.z) < 1e-5f) return false;
                float planeZ = root.transform.position.z;
                var t = (planeZ - ray.origin.z) / ray.direction.z;
                if (t <= 0f) return false;
                world = ray.origin + ray.direction * t;
            }
            world.z = root.transform.position.z;
            var local = root.transform.InverseTransformPoint(world);
            mm = new Vector2(local.x * 1000f, local.y * 1000f);
            return true;
        }

        void UpdateRadarPointer()
        {
            if (!_showDeck) { EndPress(); return; }
            if (_radarCanvas == null || _radarZones.Count == 0) { if (_pressing) EndPress(); return; }
            var gui = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            var m = CurrentModule;
            if (_pressing)
            {
                if (!Input.GetMouseButton(0)) { EndPress(); return; }
                bool overPanel = _panelRect.Contains(gui);
                bool overMap = _mapScreenRect.width > 0f && _mapScreenRect.Contains(gui);
                if (overMap)
                {
                    var mm = MapToMm(gui);
                    var z = FindRadarZoneAt(mm.x, mm.y);
                    if (z == _pressZone) ContinuePress(z, mm.x, mm.y);
                    else EndPress();
                }
                else if (!overPanel)
                {
                    Vector2 mm;
                    if (TrySceneToCanvasMm(gui, out mm))
                    {
                        var z = FindRadarZoneAt(mm.x, mm.y);
                        if (z == _pressZone) ContinuePress(z, mm.x, mm.y);
                        else EndPress();
                    }
                    else EndPress();
                }
                else EndPress();
                return;
            }
            if (!_radarOn || m == null) return;
            if (!Input.GetMouseButtonDown(0)) return;
            bool overPanel2 = _panelRect.Contains(gui);
            bool overMap2 = _mapScreenRect.width > 0f && _mapScreenRect.Contains(gui);
            if (overMap2)
            {
                var mm = MapToMm(gui);
                var z = FindRadarZoneAt(mm.x, mm.y);
                if (z != null) BeginPress(z, mm.x, mm.y);
            }
            else if (!overPanel2)
            {
                Vector2 mm;
                if (TrySceneToCanvasMm(gui, out mm))
                {
                    var z = FindRadarZoneAt(mm.x, mm.y);
                    if (z != null) BeginPress(z, mm.x, mm.y);
                }
            }
        }

        // ---------- 快捷键 ----------

        void Update()
        {
            EnsureInit();
            if (!_initDone) return;

            if (Input.GetKeyDown(KeyCode.F8) || Input.GetKeyDown(KeyCode.H))
                _showDeck = !_showDeck;
            if (!_showDeck)
            {
                EndPress();
                if (IsSingleA01())
                {
                    if (Input.GetKeyDown(KeyCode.Space))
                    {
                        VenueBus.Publish("a01.qinglan.wave", "A01", null);
                        _hintUntil = Time.time + 0.6f;
                    }
                    if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Alpha2))
                        Emit("S3-ENTRY", "presence", 0, 0, false, 0, "SIM-A01-KEY-" + (++_tidSeq));
                }
                return;
            }

            if (Input.GetKeyDown(KeyCode.F9)) _radarOn = !_radarOn;
            if (Input.GetKeyDown(KeyCode.F5)) { SceneManager.LoadScene(SceneManager.GetActiveScene().name); return; }
            var combo = _venue != null && (_venue.buildAll || _modules.Count > 1);
            if (combo)
            {
                if (Input.GetKeyDown(KeyCode.F1)) { SceneManager.LoadScene("Entrance"); return; }
                if (Input.GetKeyDown(KeyCode.F2)) { SceneManager.LoadScene("Education"); return; }
                if (Input.GetKeyDown(KeyCode.F3)) { SceneManager.LoadScene("Family"); return; }
                if (Input.GetKeyDown(KeyCode.F4)) { SceneManager.LoadScene("Hall"); return; }
            }
            if (Input.GetKeyDown(KeyCode.Tab) && _modules.Count > 1)
                SelectModule((_selected + 1) % _modules.Count);
            var m = CurrentModule;
            if (m == null || m.Clock == null) return;

            if (Input.GetKeyDown(KeyCode.Space))
            {
                if (IsSingleA01())
                {
                    VenueBus.Publish("a01.qinglan.wave", "A01", null);
                }
                else if (combo && _venue != null)
                {
                    if (m.Clock.Paused) _venue.ResumeAll(); else _venue.PauseAll();
                }
                else
                {
                    if (m.Clock.Paused) m.Resume(); else m.Pause();
                }
            }
            if (Input.GetKeyDown(KeyCode.LeftArrow)) StepSegment(m, -1);
            if (Input.GetKeyDown(KeyCode.RightArrow)) StepSegment(m, 1);
            if (Input.GetKeyDown(KeyCode.R)) m.Clock.Seek(0);
            for (var i = 0; i < 9 && i < _actions.Count; i++)
                if (Input.GetKeyDown((KeyCode)((int)KeyCode.Alpha1 + i)))
                {
                    _actions[i].run();
                    AddLog("触发 " + _actions[i].label);
                }

            UpdateRadarPointer();
        }

        void StepSegment(InstallationBase m, int dir)
        {
            if (m == null || m.Clock == null || m.Clock.Show == null || m.Clock.Show.segments == null) return;
            var segs = m.Clock.Show.segments;
            if (segs.Length == 0) return;
            var idx = 0;
            for (var i = 0; i < segs.Length; i++)
                if (m.Clock.Current != null && segs[i].id == m.Clock.Current.id) { idx = i; break; }
            idx = Mathf.Clamp(idx + dir, 0, segs.Length - 1);
            m.Clock.Seek(segs[idx].start);
        }

        // ---------- 绘制 ----------

        void EnsureStyles()
        {
            if (_title != null) return;
            _title = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold };
            _small = new GUIStyle(GUI.skin.label) { fontSize = 11 };
            _small.wordWrap = false;
            _btn = new GUIStyle(GUI.skin.button) { fontSize = 11, alignment = TextAnchor.MiddleLeft, wordWrap = false };
            _btn.padding = new RectOffset(6, 4, 2, 2);
            _zoneStyle = new GUIStyle(GUI.skin.label) { fontSize = 10, alignment = TextAnchor.UpperLeft };
            _zoneStyle.normal.textColor = new Color(0.85f, 1f, 1f, 0.95f);
            _hintStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            _hintStyle.normal.textColor = Color.white;
            _hintBg = new Texture2D(1, 1);
            _hintBg.SetPixel(0, 0, new Color(0f, 0f, 0f, 0.45f));
            _hintBg.Apply();
            _fillTex = new Texture2D(1, 1);
            _fillTex.SetPixel(0, 0, Color.white);
            _fillTex.Apply();
        }

        void DrawWaveHint()
        {
            EnsureStyles();
            var rect = new Rect(14f, 14f, 190f, 36f);
            GUI.DrawTexture(rect, _hintBg);
            GUI.Label(rect, "空格招手 · F8 测试台", _hintStyle);
        }

        void DrawSceneZoneOverlay()
        {
            if (!_radarOn || _radarCanvas == null || _radarZones.Count == 0) return;
            var cam = FindScreenCamera();
            if (cam == null) return;
            var root = GameObject.Find("Canvas_" + _radarCanvas.id);
            if (root == null) return;
            var oldColor = GUI.color;
            for (var i = 0; i < _radarZones.Count; i++)
            {
                var z = _radarZones[i];
                var r = z.rect;
                var p0 = cam.WorldToScreenPoint(root.transform.TransformPoint(new Vector3(r.x * 0.001f, r.y * 0.001f, 0f)));
                var p1 = cam.WorldToScreenPoint(root.transform.TransformPoint(new Vector3((r.x + r.w) * 0.001f, (r.y + r.h) * 0.001f, 0f)));
                if (p0.z <= 0f || p1.z <= 0f) continue;
                float x0 = p0.x, y0 = Screen.height - p1.y;
                float x1 = p1.x, y1 = Screen.height - p0.y;
                if (x1 < x0) { var t = x0; x0 = x1; x1 = t; }
                if (y1 < y0) { var t = y0; y0 = y1; y1 = t; }
                var rect = new Rect(x0, y0, Mathf.Max(1f, x1 - x0), Mathf.Max(1f, y1 - y0));
                if (rect.xMax < 0f || rect.x > Screen.width || rect.yMax < 0f || rect.y > Screen.height) continue;
                bool active = _pressing ? _pressZone == z : rect.Contains(new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y));
                GUI.color = active ? new Color(0.3f, 1f, 1f, 0.22f) : new Color(0.25f, 0.85f, 1f, 0.10f);
                GUI.DrawTexture(rect, _fillTex);
                GUI.color = active ? new Color(0.4f, 1f, 1f, 0.95f) : new Color(0.4f, 0.9f, 1f, 0.55f);
                GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, 1f), _fillTex);
                GUI.DrawTexture(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), _fillTex);
                GUI.DrawTexture(new Rect(rect.x, rect.y, 1f, rect.height), _fillTex);
                GUI.DrawTexture(new Rect(rect.xMax - 1f, rect.y, 1f, rect.height), _fillTex);
                GUI.color = Color.white;
                // 面板覆盖的区域不叠标注，避免半截文字从面板边缘露出
                if (rect.width > 42f && rect.height > 16f && rect.x >= _panelRect.xMax + 2f)
                    GUI.Label(new Rect(rect.x + 4f, rect.y + 2f, Mathf.Min(rect.width - 6f, 160f), 16f),
                        z.id + " · " + z.eventType + " · 按住/拖动", _zoneStyle);
            }
            GUI.color = oldColor;
        }

        void DrawRadarMap(Rect area, InstallationBase m)
        {
            if (_radarCanvas == null || _radarZones.Count == 0)
            {
                GUI.Label(area, "无物理雷达选区（H5/常驻模块）：请用上方按钮触发总线事件。", _small);
                return;
            }
            _mapScreenRect = area;
            // 画布底色
            var oldColor = GUI.color;
            GUI.color = new Color(0.05f, 0.08f, 0.11f, 0.92f);
            GUI.DrawTexture(area, _fillTex);
            GUI.color = new Color(0.35f, 0.55f, 0.65f, 0.9f);
            GUI.DrawTexture(new Rect(area.x, area.y, area.width, 1f), _fillTex);
            GUI.DrawTexture(new Rect(area.x, area.yMax - 1f, area.width, 1f), _fillTex);
            GUI.DrawTexture(new Rect(area.x, area.y, 1f, area.height), _fillTex);
            GUI.DrawTexture(new Rect(area.xMax - 1f, area.y, 1f, area.height), _fillTex);
            GUI.color = oldColor;
            var mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            for (var i = 0; i < _radarZones.Count; i++)
            {
                var z = _radarZones[i];
                var r = z.rect;
                float x0 = area.x + (r.x / _radarCanvas.width) * area.width;
                float x1 = area.x + ((r.x + r.w) / _radarCanvas.width) * area.width;
                float y0 = area.y + (1f - (r.y + r.h) / _radarCanvas.height) * area.height;
                float y1 = area.y + (1f - r.y / _radarCanvas.height) * area.height;
                var zr = new Rect(x0, y0, Mathf.Max(2f, x1 - x0), Mathf.Max(2f, y1 - y0));
                bool hot = _pressing ? _pressZone == z : zr.Contains(mouse);
                GUI.color = hot ? new Color(0.3f, 0.95f, 1f, 0.32f) : new Color(0.3f, 0.7f, 0.85f, 0.16f);
                GUI.DrawTexture(zr, _fillTex);
                GUI.color = hot ? new Color(0.5f, 1f, 1f, 0.95f) : new Color(0.55f, 0.85f, 0.95f, 0.65f);
                GUI.DrawTexture(new Rect(zr.x, zr.y, zr.width, 1f), _fillTex);
                GUI.DrawTexture(new Rect(zr.x, zr.yMax - 1f, zr.width, 1f), _fillTex);
                GUI.DrawTexture(new Rect(zr.x, zr.y, 1f, zr.height), _fillTex);
                GUI.DrawTexture(new Rect(zr.xMax - 1f, zr.y, 1f, zr.height), _fillTex);
                GUI.color = Color.white;
                if (zr.width > 30f && zr.height > 14f)
                    GUI.Label(new Rect(zr.x + 3f, zr.y + 1f, Mathf.Min(zr.width - 4f, 150f), 16f), z.id, _zoneStyle);
            }
            if (_pressing && _pressZone != null)
            {
                float px = area.x + (_px / _radarCanvas.width) * area.width;
                float py = area.y + (1f - _py / _radarCanvas.height) * area.height;
                GUI.color = new Color(1f, 0.85f, 0.3f, 1f);
                GUI.DrawTexture(new Rect(px - 3f, py - 3f, 6f, 6f), _fillTex);
                GUI.color = oldColor;
            }
            GUI.Label(new Rect(area.x + 4f, area.yMax - 18f, area.width - 8f, 16f),
                "雷达选区图（鼠标左键按住 = 持续点/长按/悬停；拖动 = 掠过/书写；松开 = leave）  " + _radarCanvas.id, _small);
        }

        void OnGUI()
        {
            HourlyBreathe.Draw();
            EnsureInit();
            if (!_initDone) return;
            EnsureStyles();
            if (!_showDeck)
            {
                if (IsSingleA01()) DrawWaveHint();
                _panelRect = new Rect(0, 0, 0, 0);
                _mapScreenRect = new Rect(0, 0, 0, 0);
                return;
            }
            var m = CurrentModule;
            if (m == null) return;

            DrawSceneZoneOverlay();

            float width = Mathf.Min(552f, Screen.width - 28f);
            float panelH = Mathf.Min(Screen.height - 28f, 860f);
            _panelRect = new Rect(14f, 14f, width, panelH);

            // 刷新 FPS
            if (Time.unscaledTime > _nextRefresh)
            {
                _nextRefresh = Time.unscaledTime + 0.25f;
                _fps = (1f / Mathf.Max(0.0001f, Time.smoothDeltaTime)).ToString("0");
            }

            var contentW = width - 24f;
            // 半透明面板底下不是不透明背景，先铺一层深色底，避免场景选区标注透上来
            GUI.color = new Color(0.055f, 0.065f, 0.08f, 0.97f);
            GUI.DrawTexture(_panelRect, _fillTex);
            GUI.color = Color.white;
            GUILayout.BeginArea(_panelRect, GUI.skin.box);

            // 标题 + 状态
            GUILayout.BeginHorizontal();
            GUILayout.Label("测试台 · " + m.Id + " " + (m.Cfg != null ? m.Cfg.name : "") + "（F8 隐藏）", _title);
            GUILayout.FlexibleSpace();
            GUILayout.Label("FPS " + _fps, _small);
            GUILayout.EndHorizontal();

            var seg = m.Clock != null ? m.Clock.Current : null;
            GUILayout.Label("STATE " + (m.GetComponent<ModuleKit>() != null ? m.GetComponent<ModuleKit>().CurrentStateName : "-")
                + "   |   TIME " + (m.Clock != null ? m.Clock.ShowSeconds.ToString("0.0") : "-")
                + " / " + (m.Clock != null && m.Clock.Show != null ? m.Clock.Show.cycle.ToString("0") : "-") + " s"
                + "   |   PAUSED " + (m.Clock != null && m.Clock.Paused ? "YES" : "no"), _small);
            GUILayout.Label("SHOW " + (m.Clock != null && m.Clock.Show != null ? m.Clock.Show.id : "-")
                + "   SEG " + (seg != null ? seg.id + " · 局部 " + m.Clock.SegmentLocal.ToString("0.0") + "s" : "-")
                + "   |   CANVAS " + (m.Cfg != null && m.Cfg.surfaces != null && m.Cfg.surfaces.Length > 0 ? m.Cfg.surfaces[0].canvas : "-")
                + "   ZONES " + (m.Zones != null ? CountZones(m) : 0), _small);
            if (m.Cfg != null && m.Cfg.show == "D-MASTER" && seg != null && seg.id != m.Id)
                GUILayout.Label("⚠ 当前 D-MASTER 段是 " + seg.id + "，本模块只在 " + m.Id + " 段激活；点「定位本段」或选模块自动跳转。", _small);

            // 模块切换（组合场景）
            var combo = _venue != null && (_venue.buildAll || _modules.Count > 1);
            if (_modules.Count > 1)
            {
                GUILayout.BeginHorizontal();
                for (var i = 0; i < _modules.Count; i++)
                {
                    var mod = _modules[i];
                    if (mod == null) continue;
                    var label = (i == _selected ? "● " : "") + mod.Id;
                    if (GUILayout.Button(label, GUILayout.Height(22f))) SelectModule(i);
                }
                GUILayout.EndHorizontal();
            }
            if (combo && _venue != null && _venue.buildAll)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Entrance F1", GUILayout.Height(20f))) { SceneManager.LoadScene("Entrance"); return; }
                if (GUILayout.Button("Education F2", GUILayout.Height(20f))) { SceneManager.LoadScene("Education"); return; }
                if (GUILayout.Button("Family F3", GUILayout.Height(20f))) { SceneManager.LoadScene("Family"); return; }
                if (GUILayout.Button("Hall F4", GUILayout.Height(20f))) { SceneManager.LoadScene("Hall"); return; }
                if (GUILayout.Button("重载 F5", GUILayout.Height(20f))) { SceneManager.LoadScene(SceneManager.GetActiveScene().name); return; }
                GUILayout.EndHorizontal();
            }

            // 时钟控制
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(m.Clock.Paused ? "继续" : "暂停", GUILayout.Height(22f)))
            {
                if (m.Clock.Paused) m.Resume(); else m.Pause();
            }
            if (GUILayout.Button("◀ 上段", GUILayout.Height(22f))) StepSegment(m, -1);
            if (GUILayout.Button("下段 ▶", GUILayout.Height(22f))) StepSegment(m, 1);
            if (GUILayout.Button("归零 R", GUILayout.Height(22f))) m.Clock.Seek(0);
            if (GUILayout.Button("定位本段", GUILayout.Height(22f)))
            {
                var target = m.Cfg != null && m.Cfg.show == "D-MASTER" ? m.Id : (m.Clock.Current != null ? m.Clock.Current.id : null);
                if (!string.IsNullOrEmpty(target)) EnsureSegment(m, target); else m.Clock.Seek(0);
                AddLog("定位段 " + target);
            }
            if (GUILayout.Button("整点收白", GUILayout.Height(22f))) PublishHourly();
            if (GUILayout.Button("雷达 " + (_radarOn ? "ON" : "OFF") + " F9", GUILayout.Height(22f))) _radarOn = !_radarOn;
            GUILayout.EndHorizontal();

            // 时钟滑块
            if (m.Clock != null && m.Clock.Show != null)
            {
                var show = m.Clock.Show;
                GUILayout.BeginHorizontal();
                GUILayout.Label("SEEK " + m.Clock.ShowSeconds.ToString("0.0") + "s", _small, GUILayout.Width(96f));
                var v = GUILayout.HorizontalSlider((float)m.Clock.ShowSeconds, 0f, Mathf.Max(0.1f, show.cycle - 0.01f), GUILayout.Height(18f));
                if (Mathf.Abs(v - (float)m.Clock.ShowSeconds) > 0.35f) m.Clock.Seek(v);
                GUILayout.EndHorizontal();

                // 段按钮（动态读取当前 Clock.Show，B03 入局会切到 B03-DUEL）
                if (show.segments != null && show.segments.Length > 0)
                {
                    GUILayout.BeginHorizontal();
                    var curId = seg != null ? seg.id : "";
                    for (var i = 0; i < show.segments.Length; i++)
                    {
                        var s = show.segments[i];
                        var style = s.id == curId ? GUI.skin.box : GUI.skin.button;
                        if (GUILayout.Button(s.id, style, GUILayout.Height(20f)))
                        {
                            m.Clock.Seek(s.start);
                            AddLog("→ 段 " + s.id);
                        }
                    }
                    GUILayout.EndHorizontal();
                }
            }

            // 触发按钮（2 列，可滚动）
            GUILayout.Space(2f);
            GUILayout.Label("触发（点击或按 1-9）：", _small);
            var colW = (contentW - 24f) * 0.5f;
            var rows = Mathf.CeilToInt(_actions.Count / 2f);
            var scrollH = Mathf.Min(rows * 25f + 6f, 132f);
            _scroll = GUILayout.BeginScrollView(_scroll, false, rows > 5, GUILayout.Height(scrollH));
            for (var i = 0; i < _actions.Count; i += 2)
            {
                GUILayout.BeginHorizontal();
                for (var j = 0; j < 2 && i + j < _actions.Count; j++)
                {
                    var idx = i + j;
                    var label = (idx < 9 ? "[" + (idx + 1) + "] " : "") + _actions[idx].label;
                    if (GUILayout.Button(label, _btn, GUILayout.Width(colW), GUILayout.Height(23f)))
                    {
                        _actions[idx].run();
                        AddLog("触发 " + _actions[idx].label);
                    }
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();

            // 雷达选区小地图
            _mapScreenRect = new Rect(0, 0, 0, 0);
            if (_radarCanvas != null && _radarZones.Count > 0)
            {
                var aspect = _radarCanvas.height / Mathf.Max(1f, _radarCanvas.width);
                var mapW = contentW;
                var mapH = Mathf.Clamp(mapW * aspect, 120f, Mathf.Max(120f, panelH - 505f));
                var rect = GUILayoutUtility.GetRect(mapW, mapH);
                DrawRadarMap(rect, m);
            }
            else
            {
                GUILayout.Label("无物理雷达选区（H5/常驻模块）：用上方按钮触发总线事件。", _small);
            }

            // 事件回显
            GUILayout.Label("雷达 " + (_radarOn ? "ON" : "OFF") + " · 最近: " + _lastRadar, _small);
            if (_logs.Count > 0)
            {
                var start = Mathf.Max(0, _logs.Count - 3);
                for (var i = start; i < _logs.Count; i++) GUILayout.Label(_logs[i], _small);
            }
            GUILayout.Label("F8/H 隐藏 · F9 雷达 · 1-9 触发 · Space 暂停 · ←/→ 段 · R 归零 · F5 重载" + (combo ? " · Tab 切模块 · F1-F4 场景" : ""), _small);
            GUILayout.EndArea();
        }

        Vector2 _scroll;

        static int CountZones(InstallationBase m)
        {
            var n = 0;
            if (m != null && m.Zones != null) foreach (var z in m.Zones) n++;
            return n;
        }

        // ---------- 自动化/回归测试入口（供测试脚本调用，与按钮走同一事件链） ----------

        public void SetDeckVisible(bool visible) { _showDeck = visible; }
        public bool DeckVisible { get { return _showDeck; } }
        public void SetRadarEnabled(bool on) { _radarOn = on; }
        public string SelectedModuleId { get { var m = CurrentModule; return m != null ? m.Id : ""; } }
        public int ActionCount { get { return _actions.Count; } }
        public string ActionLabel(int index)
        {
            return index >= 0 && index < _actions.Count ? _actions[index].label : "";
        }

        public void SelectModuleById(string id)
        {
            EnsureInit();
            for (var i = 0; i < _modules.Count; i++)
                if (_modules[i] != null && _modules[i].Id == id) { SelectModule(i, true); return; }
        }

        public bool RunAction(int index)
        {
            EnsureInit();
            if (index < 0 || index >= _actions.Count) return false;
            _actions[index].run();
            AddLog("触发 " + _actions[index].label);
            return true;
        }

        public bool RunActionByText(string contains)
        {
            EnsureInit();
            if (string.IsNullOrEmpty(contains)) return false;
            for (var i = 0; i < _actions.Count; i++)
                if (_actions[i].label.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _actions[i].run();
                    AddLog("触发 " + _actions[i].label);
                    return true;
                }
            return false;
        }
    }
}
