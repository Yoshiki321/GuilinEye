using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.B01
{
    /// <summary>B-01 喀斯特：5×36s；T1 长按 / T2 掠过 / T3 悬停；三人同按彩蛋。</summary>
    public sealed class B01Installation : ModuleKit
    {
        long _years;
        readonly Dictionary<string, TouchState> _touches = new Dictionary<string, TouchState>();
        readonly Dictionary<int, SpriteRenderer> _acts = new Dictionary<int, SpriteRenderer>();
        SpriteRenderer _moon;
        TextMesh _formula;
        float _formulaUntil = -1f;
        float _moonUntil = -1f;
        float _moonX = 4.6f;
        float _moonLastSeen = -10f;
        static Texture2D _dotTex;
        readonly Dictionary<string, SweepState> _sweeps = new Dictionary<string, SweepState>();
        float _lastSweepAt = -10f;

        sealed class SweepState
        {
            public float x, y, time;
        }
        readonly Dictionary<string, float> _holdStart = new Dictionary<string, float>();
        readonly Dictionary<string, float> _lastPoint = new Dictionary<string, float>();
        readonly HashSet<string> _triggered = new HashSet<string>();

        sealed class TouchState
        {
            public string trackingId;
            public float time;
        }

        protected override void BuildModule()
        {
            var r0 = AddLayer("海底", new Color(0.12f, 0.30f, 0.42f), 1, 0.9f);
            var r1 = AddLayer("抬升", new Color(0.25f, 0.50f, 0.43f), 2, 0.7f);
            var r2 = AddLayer("溶蚀", new Color(0.55f, 0.62f, 0.48f), 3, 0.45f);
            var r3 = AddLayer("天坑", new Color(0.70f, 0.66f, 0.45f), 4, 0.25f);
            var r4 = AddLayer("万年后", new Color(1f, 0.85f, 0.55f), 5, 0.10f);
            // 五幕背景：混合路线（业主确认）——2D 序列的程序化小样（同 A01/A03 路线，
            // 正式出图后替换对应纹理生成即可，段落/触摸逻辑不变）。
            var rend = new[] { r0, r1, r2, r3, r4 };
            for (int i = 0; i < rend.Length; i++)
            {
                if (rend[i] != null && rend[i].material != null)
                    rend[i].material.mainTexture = MakeActTexture(i);
            }
            BuildMoonAndFormula();
        }

        void BuildMoonAndFormula()
        {
            // 洞中月（T3）：512 圆形月面（中心亮、边缘晕），跟手水平移动。
            var moonTex = MakeDiscTexture(new Color(0.92f, 0.94f, 0.88f));
            var moonGo = new GameObject("B01Moon");
            moonGo.transform.SetParent(transform, false);
            moonGo.transform.localPosition = new Vector3(_moonX, 2.2f, 0.4f);
            moonGo.transform.localScale = new Vector3(0.28f, 0.28f, 1f);
            _moon = moonGo.AddComponent<SpriteRenderer>();
            _moon.sprite = Sprite.Create(moonTex, new Rect(0, 0, 256, 256), new Vector2(0.5f, 0.5f), 100f);
            _moon.sortingOrder = 60;
            _moon.enabled = false;

            var fGo = new GameObject("B01Formula");
            fGo.transform.SetParent(transform, false);
            fGo.transform.localPosition = new Vector3(4.5f, 1.9f, 0.4f);
            _formula = fGo.AddComponent<TextMesh>();
            _formula.text = "CaCO3+H2O+CO2=Ca(HCO3)2";
            _formula.fontSize = 64;
            _formula.characterSize = 0.024f;
            _formula.anchor = TextAnchor.MiddleCenter;
            _formula.alignment = TextAlignment.Center;
            _formula.color = new Color(0.95f, 0.97f, 0.9f, 0f);
            _formula.GetComponent<Renderer>().sortingOrder = 61;
        }

        // 五幕背景小样（1024x512 程序化水墨层叠）：天空渐变 + 三层山脊正弦轮廓 + 雾带 + 水面反光，
        // 每幕有专属母题（海底光线/隆起/洞内滴瀑/天坑月光/溶穿光洞）。正式出图替换本函数返回纹理。
        static Texture2D MakeActTexture(int act)
        {
            const int W = 1024, H = 512;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            var skyTop = new Color(0.30f, 0.50f, 0.62f);
            var skyBot = new Color(0.62f, 0.78f, 0.78f);
            var cFar = new Color(0.42f, 0.62f, 0.66f);
            var cMid = new Color(0.24f, 0.44f, 0.48f);
            var cNear = new Color(0.13f, 0.28f, 0.32f);
            var cGround = new Color(0.10f, 0.20f, 0.24f);
            var bases = new[] { 0.34f, 0.46f, 0.62f };
            var amps = new[] { 0.05f, 0.09f, 0.13f };
            switch (act)
            {
                case 1: // 抬升
                    skyTop = new Color(0.45f, 0.58f, 0.72f); skyBot = new Color(0.82f, 0.78f, 0.66f);
                    cFar = new Color(0.50f, 0.62f, 0.68f); cMid = new Color(0.32f, 0.46f, 0.48f);
                    cNear = new Color(0.18f, 0.30f, 0.32f); cGround = new Color(0.16f, 0.26f, 0.28f);
                    bases = new[] { 0.30f, 0.50f, 0.78f }; amps = new[] { 0.04f, 0.08f, 0.10f };
                    break;
                case 2: // 溶蚀·洞内
                    skyTop = new Color(0.05f, 0.07f, 0.08f); skyBot = new Color(0.10f, 0.13f, 0.13f);
                    cFar = new Color(0.10f, 0.13f, 0.13f); cMid = new Color(0.07f, 0.10f, 0.10f);
                    cNear = new Color(0.045f, 0.06f, 0.06f); cGround = new Color(0.05f, 0.09f, 0.09f);
                    bases = new[] { 0.28f, 0.40f, 0.55f }; amps = new[] { 0.03f, 0.05f, 0.07f };
                    break;
                case 3: // 天坑·洞中月
                    skyTop = new Color(0.16f, 0.30f, 0.44f); skyBot = new Color(0.45f, 0.65f, 0.68f);
                    cFar = new Color(0.30f, 0.50f, 0.56f); cMid = new Color(0.18f, 0.36f, 0.40f);
                    cNear = new Color(0.09f, 0.22f, 0.26f); cGround = new Color(0.08f, 0.18f, 0.20f);
                    bases = new[] { 0.36f, 0.48f, 0.60f }; amps = new[] { 0.05f, 0.09f, 0.12f };
                    break;
                case 4: // 万年后·溶穿
                    skyTop = new Color(0.55f, 0.66f, 0.78f); skyBot = new Color(0.92f, 0.82f, 0.62f);
                    cFar = new Color(0.55f, 0.66f, 0.70f); cMid = new Color(0.36f, 0.52f, 0.54f);
                    cNear = new Color(0.20f, 0.34f, 0.36f); cGround = new Color(0.18f, 0.30f, 0.32f);
                    bases = new[] { 0.34f, 0.48f, 0.66f }; amps = new[] { 0.05f, 0.09f, 0.12f };
                    break;
            }

            float Ridge(int layer, float x)
            {
                var s = act * 13.7f + layer * 7.3f;
                var n = 0.55f * Mathf.Sin(x * 0.011f + s) + 0.30f * Mathf.Sin(x * 0.027f + s * 1.7f)
                    + 0.15f * Mathf.Sin(x * 0.063f + s * 2.3f);
                return Mathf.Clamp01(bases[layer] + n * amps[layer] * 2f);
            }

            for (int y = 0; y < H; y++)
            {
                var v = y / (float)(H - 1);
                for (int x = 0; x < W; x++)
                {
                    var u = x / (float)(W - 1);
                    var h0 = Ridge(0, x);
                    var h1 = Ridge(1, x);
                    var h2 = Ridge(2, x);
                    Color c;
                    if (v >= h0) c = Color.Lerp(skyBot, skyTop, Mathf.Clamp01((v - h0) / Mathf.Max(0.05f, 1f - h0)));
                    else if (v >= h1) c = cFar;
                    else if (v >= h2) c = cMid;
                    else c = cNear;
                    if (v < h2 - 0.10f && act != 2)
                    {
                        // 地面/水面带：横向反光条纹
                        var streak = 0.5f + 0.5f * Mathf.Sin(x * 0.21f + Mathf.Sin(y * 0.9f) * 2f);
                        if (v < 0.16f && streak > 0.82f) c = Color.Lerp(c, skyBot, 0.35f);
                        c = Color.Lerp(c, cGround, Mathf.Clamp01((h2 - 0.10f - v) * 3f));
                    }
                    // 雾带（山脊边界处）
                    var mist = new Color(0.92f, 0.95f, 0.94f);
                    foreach (var hh in new[] { h0, h1, h2 })
                    {
                        var d = (v - hh) * 9f;
                        c = Color.Lerp(c, mist, Mathf.Exp(-d * d) * 0.38f);
                    }
                    if (act == 0)
                    {
                        // 海底光线 + 沉积层理
                        var ray = Mathf.Max(0f, Mathf.Sin(x * 0.045f + y * 0.012f));
                        if (v > 0.45f) c = Color.Lerp(c, new Color(0.85f, 0.95f, 0.9f), ray * ray * 0.18f);
                        if (v < 0.20f)
                        {
                            var band = 0.5f + 0.5f * Mathf.Sin(y * 0.55f + Mathf.Sin(x * 0.02f) * 3f);
                            c = Color.Lerp(c, new Color(0.55f, 0.48f, 0.30f), band * 0.35f * (0.20f - v) * 5f);
                        }
                    }
                    else if (act == 2)
                    {
                        // 洞内：顶部钟乳、滴瀑垂线、底部水面镜光
                        var fx = x % 149;
                        if (v > 0.72f && fx < 26 && (fx + (int)(v * 40f)) % 52 < 26) c = Color.Lerp(c, new Color(0.02f, 0.03f, 0.03f), 0.7f);
                        var drip = Mathf.Sin(x * 1.7f) > 0.995f ? 0.35f : 0f;
                        c = Color.Lerp(c, new Color(0.75f, 0.85f, 0.85f), drip * (1f - v));
                        if (v < 0.10f) c = Color.Lerp(c, new Color(0.35f, 0.5f, 0.5f), (0.10f - v) * 4f);
                    }
                    else if (act == 3)
                    {
                        // 天坑顶光柱 + 洞顶月
                        var dx = (u - 0.5f) / (0.10f + v * 0.35f);
                        if (v > 0.25f && Mathf.Abs(dx) < 1f) c = Color.Lerp(c, new Color(0.9f, 0.95f, 0.9f), 0.20f * (1f - Mathf.Abs(dx)));
                        var md = Mathf.Sqrt((u - 0.5f) * (u - 0.5f) * 4f + (v - 0.90f) * (v - 0.90f));
                        if (md < 0.085f) c = new Color(0.95f, 0.96f, 0.9f);
                    }
                    else if (act == 4)
                    {
                        // 溶穿孔洞：中心椭圆透光
                        var dx = (u - 0.5f) / 0.085f;
                        var dy = (v - 0.58f) / 0.13f;
                        var d2 = dx * dx + dy * dy;
                        if (d2 < 1f) c = Color.Lerp(new Color(0.98f, 0.90f, 0.70f), c, d2 * 0.35f);
                    }
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeDiscTexture(Color core)
        {
            const int S = 256;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    var dx = (x - S * 0.5f) / (S * 0.5f);
                    var dy = (y - S * 0.5f) / (S * 0.5f);
                    var d = Mathf.Sqrt(dx * dx + dy * dy);
                    var a = Mathf.Clamp01((1f - d) * 3f);
                    var c = core;
                    c.a = a * a;
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D DotTexture()
        {
            if (_dotTex != null) return _dotTex;
            _dotTex = MakeDiscTexture(Color.white);
            return _dotTex;
        }

        void SpawnBurst(Vector3 localPos, Color col, int count, float speed, float size, float gravity, float life)
        {
            var go = new GameObject("B01Burst");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 0.08f;
            main.loop = false;
            main.startLifetime = life;
            main.startSpeed = speed;
            main.startSize = size;
            main.startColor = col;
            main.gravityModifier = gravity;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.05f;
            var em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
            var rend = ps.GetComponent<ParticleSystemRenderer>();
            if (rend != null)
            {
                var sh = Shader.Find("Sprites/Default");
                if (sh != null)
                {
                    var m = new Material(sh) { mainTexture = DotTexture() };
                    rend.material = m;
                }
                rend.sortingOrder = 62;
            }
            ps.Play();
            Destroy(go, life + 1.5f);
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            if (_moon != null)
            {
                var seen = Time.time - _moonLastSeen < 0.5f;
                var active = Time.time < _moonUntil;
                var lp = _moon.transform.localPosition;
                var targetX = seen ? _moonX : lp.x;
                var targetY = seen ? 2.2f : 0.95f;
                var nx = Mathf.MoveTowards(lp.x, targetX, deltaSeconds * 2.2f);
                var ny = Mathf.MoveTowards(lp.y, targetY, deltaSeconds * (seen ? 1.4f : 0.18f));
                _moon.transform.localPosition = new Vector3(nx, ny, lp.z);
                var c = _moon.color;
                var targetA = active ? 1f : 0f;
                c.a = Mathf.MoveTowards(c.a, targetA, deltaSeconds * (targetA > c.a ? 1.2f : 0.5f));
                _moon.color = c;
                _moon.enabled = c.a > 0.02f;
            }
            if (_formula != null)
            {
                var rem = _formulaUntil - Time.time;
                var c = _formula.color;
                c.a = rem <= 0f ? 0f : Mathf.Clamp01(Mathf.Min(rem / 0.8f, (3f - rem) / 0.35f));
                _formula.color = c;
                _formula.GetComponent<Renderer>().enabled = c.a > 0.01f;
            }
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            var n = Mathf.Clamp(SegmentIndex, 0, 4);
            SetLayer("海底", n == 0, n == 0 ? 0.9f : 0.2f);
            SetLayer("抬升", n == 1, n == 1 ? 0.9f : 0.2f);
            SetLayer("溶蚀", n == 2, n == 2 ? 0.9f : 0.2f);
            SetLayer("天坑", n == 3, n == 3 ? 0.9f : 0.2f);
            SetLayer("万年后", n == 4, n == 4 ? 0.9f : 0.1f);
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            switch (action)
            {
                case "counter":
                    _years += 10000;
                    Pulse("抬升");
                    if (e != null && e.hasPosition)
                        SpawnBurst(new Vector3(e.x * 0.001f, e.y * 0.001f + 0.3f, 0.4f),
                            new Color(0.75f, 0.9f, 1f, 0.95f), 14, 1.4f, 0.045f, 1.6f, 0.7f);
                    Log("T1 长按 3s：每滴 1 万年，累计 " + _years + " 年");
                    break;
                case "dissolve":
                    Pulse("溶蚀");
                    if (e != null && e.hasPosition)
                    {
                        var p = new Vector3(e.x * 0.001f, e.y * 0.001f, 0.4f);
                        SpawnBurst(p, new Color(0.85f, 0.95f, 0.95f, 0.9f), 18, 0.55f, 0.07f, -0.7f, 1.3f);
                        if (_formula != null)
                        {
                            // 公式保持在模块画面可见范围内（B01 版面 0—5.8m，单场景镜头约 0.23—5.57m）
                            _formula.transform.localPosition = new Vector3(Mathf.Clamp(p.x, 2.2f, 4.25f), Mathf.Clamp(p.y + 0.35f, 1.8f, 2.6f), 0.4f);
                            _formulaUntil = Time.time + 3f;
                        }
                    }
                    Log("T2 掠过：CaCO3+H2O+CO2=Ca(HCO3)2，200mm，3s 淡出");
                    break;
                case "moon":
                    Pulse("天坑");
                    _moonUntil = Mathf.Max(_moonUntil, Time.time + 8f);
                    Log("T3 悬停 0.8s：月随手水平移动，8s 落回");
                    break;
                case "easterEgg.future":
                    Pulse("万年后", 1.5f);
                    SpawnBurst(new Vector3(2.9f, 1.6f, 0.4f),
                        new Color(1f, 0.85f, 0.4f, 0.95f), 70, 2.4f, 0.08f, 0.1f, 1.6f);
                    Log("三人同时长按：彩蛋「万年后」，象山被溶穿");
                    break;
            }
        }

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            if (e == null || it == null) return;
            var tid = string.IsNullOrEmpty(e.trackingId) ? "" : e.trackingId;
            var zone = string.IsNullOrEmpty(it.zone) ? e.zoneId : it.zone;
            if (e.type != "point") return;
            // 洞中月跟手：T3 持续点更新月亮横坐标（画布 mm → m），触发后 8s 内可见。
            if (zone == "T3" && e.hasPosition)
            {
                _moonX = Mathf.Clamp(e.x * 0.001f, 3.5f, 5.7f);
                _moonLastSeen = Time.time;
                if (_moonUntil < Time.time) _moonUntil = Time.time + 8f;
            }

            if (it.type == "multiTouch")
            {
                if (!string.IsNullOrEmpty(zone))
                    _touches[zone] = new TouchState { trackingId = tid, time = Time.time };
                var now = Time.time;
                var all = it.zones != null && it.zones.Length > 0;
                var ids = new HashSet<string>();
                if (it.zones != null)
                {
                    foreach (var z in it.zones)
                    {
                        var t = _touches.ContainsKey(z) ? _touches[z] : null;
                        if (t == null || now - t.time > 2f || string.IsNullOrEmpty(t.trackingId)) { all = false; break; }
                        ids.Add(t.trackingId);
                    }
                }
                // 必须是 3 个不同 trackingId，避免单人快速扫过三区误触“三人彩蛋”。
                if (all && ids.Count == it.zones.Length)
                {
                    _touches.Clear();
                    HandleAction(it.action, e);
                }
                return;
            }

            if (it.gesture == "longpress" || it.gesture == "hover")
            {
                var hold = it.gesture == "hover" && it.hover > 0f
                    ? it.hover
                    : (it.hold > 0f ? it.hold : (it.gesture == "longpress" ? 3f : 0.8f));
                var key = zone + "|" + tid; 
                float last;
                if (_lastPoint.TryGetValue(key, out last) && Time.time - last > 0.45f)
                {
                    _holdStart.Remove(key);
                    _triggered.Remove(key);
                }
                _lastPoint[key] = Time.time;

                if (_triggered.Contains(key)) return;
                float start;
                if (!_holdStart.TryGetValue(key, out start)) { _holdStart[key] = Time.time; return; }
                if (Time.time - start < hold) return;
                _holdStart.Remove(key);
                _triggered.Add(key);
                HandleAction(it.action, e);
                return;
            }

            // T2 掠过判定（DOCX 4.2.2 误触防护）：相邻两点时间差 0.03–0.6s、平均速度
            // >= 600mm/s（0.6 m/s）、方向以横/纵为主（主轴分量 >= 副轴 1.5 倍）才算一次
            // 有效掠过；连续触发间隔 >= 1.5s。坐标为画布 mm。无定位的事件保持旧行为
            // （进入即触发），保证无雷达时的单机验收可用。
            if (it.gesture == "sweep")
            {
                if (!e.hasPosition) { HandleAction(it.action, e); return; }
                var skey = zone + "|" + tid;
                SweepState prev;
                var hasPrev = _sweeps.TryGetValue(skey, out prev);
                _sweeps[skey] = new SweepState { x = e.x, y = e.y, time = Time.time };
                if (!hasPrev) return;
                var dt = Time.time - prev.time;
                if (dt < 0.03f || dt > 0.6f) return;
                var dx = e.x - prev.x;
                var dy = e.y - prev.y;
                var dist = Mathf.Sqrt(dx * dx + dy * dy);
                if (dist / dt < 600f) return;
                var adx = Mathf.Abs(dx);
                var ady = Mathf.Abs(dy);
                if (adx < ady * 1.5f && ady < adx * 1.5f) return;
                if (Time.time - _lastSweepAt < 1.5f) return;
                _lastSweepAt = Time.time;
                HandleAction(it.action, e);
                return;
            }
            base.HandleSensor(it, e);
        }

        protected override void OnSensorLeave(InteractionConfig it, SensorEvent e)
        {
            if (e == null) return;
            var zone = string.IsNullOrEmpty(e.zoneId) ? (it != null ? it.zone : "") : e.zoneId;
            if (string.IsNullOrEmpty(zone)) return;
            _touches.Remove(zone);
            ClearTracking(zone, string.IsNullOrEmpty(e.trackingId) ? "" : e.trackingId);
        }

        void ClearTracking(string zone, string tid)
        {
            var prefix = zone + "|" + tid;
            _holdStart.Remove(prefix);
            _lastPoint.Remove(prefix);
            _triggered.Remove(prefix);
            _sweeps.Remove(prefix);
        }
    }
}
