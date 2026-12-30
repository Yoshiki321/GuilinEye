using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.D01
{
    /// <summary>D-01 四季（业主确认 2026-12-19）：④大厅五段之首（120s：30s 春→60s 春转夏→30s 夏转秋）。
    /// 南北长墙四季长卷（程序化小样，段界 3s 交叉溶解）；地面九块为程序化江水（F1—F9，3×3）；
    /// 踩踏按 zoneId/坐标生成涟漪（最多 3 块同时高亮、约 2s 消散），同块连续 presence ≥3s 花叶聚于脚边
    /// （半径 800mm）。无坐标事件落到块中心（现场标定后再接定位）。</summary>
    public sealed class D01Installation : ModuleKit
    {
        sealed class ActiveBlock
        {
            public GameObject Root;
            public SpriteRenderer Ring;
            public GameObject PetalRoot;
            public SpriteRenderer[] Petals;
            public Vector2 Pos;
            public float StartAt;
            public float LastSeen;
            public float StandStart;
            public bool PetalsShown;
        }

        readonly Dictionary<string, ActiveBlock> _activeBlocks = new Dictionary<string, ActiveBlock>();
        static readonly string[] SeasonIds = { "春", "夏", "秋", "冬" };
        readonly Material[] _seasonMats = new Material[4];
        readonly List<Renderer>[] _seasonRends = { new List<Renderer>(), new List<Renderer>(), new List<Renderer>(), new List<Renderer>() };
        Sprite _ringSprite, _petalSprite;
        Transform _floorRoot;
        int _steps;
        int _season = -1;
        SpriteRenderer _floorWater;

        protected override void BuildModule()
        {
            for (int i = 0; i < 4; i++)
            {
                var r = AddLayer(SeasonIds[i], i == 0 ? new Color(0.36f, 0.55f, 0.42f) : i == 1 ? new Color(0.22f, 0.48f, 0.40f) : i == 2 ? new Color(0.72f, 0.53f, 0.28f) : new Color(0.62f, 0.68f, 0.70f), i + 1, i == 0 ? 0.9f : 0.2f);
            }
            var rippleR = AddLayer("涟漪", new Color(1f, 1f, 1f), 5, 0.08f);
            if (rippleR != null) rippleR.enabled = false;
            var seasonTex = new Texture2D[4];
            for (int i = 0; i < 4; i++) seasonTex[i] = MakeSeasonTexture(i);
            for (int i = 0; i < 4; i++)
            {
                var list = Layers != null ? Layers.FindAll(SeasonIds[i]) : null;
                if (list == null) continue;
                for (int j = 0; j < list.Count; j++)
                {
                    var rr = list[j] != null ? list[j].renderer : null;
                    if (rr == null) continue;
                    if (rr.name.Contains("D-FLOOR")) { rr.enabled = false; continue; } // 地面用独立江水底图
                    var m = rr.material;
                    m.mainTexture = seasonTex[i];
                    m.color = new Color(1f, 1f, 1f, 0f);
                    _seasonRends[i].Add(rr);
                }
            }
            BuildFloor();
            if (Marker != null) Marker.Set(VenueStatus.Simulated);
        }

        void BuildFloor()
        {
            _ringSprite = MakeSprite(MakeRingTexture());
            _petalSprite = MakeSprite(MakePetalTexture());
            var canvas = GameObject.Find("Canvas_D-FLOOR");
            _floorRoot = canvas != null ? canvas.transform : transform;
            // 地面江水底图（13×8m）
            var waterTex = MakeFloorWaterTexture();
            var go = new GameObject("D01FloorWater");
            go.transform.SetParent(_floorRoot, false);
            go.transform.localPosition = new Vector3(6.5f, 4.0f, 0.01f);
            var k = 13f / (waterTex.width / 100f);
            go.transform.localScale = new Vector3(k, 8f / (waterTex.height / 100f), 1f);
            _floorWater = go.AddComponent<SpriteRenderer>();
            _floorWater.sprite = Sprite.Create(waterTex, new Rect(0, 0, waterTex.width, waterTex.height), new Vector2(0.5f, 0.5f), 100f);
            _floorWater.sortingOrder = 5;
            _floorWater.color = new Color(1f, 1f, 1f, 0.95f);
        }

        static Sprite MakeSprite(Texture2D tex)
        {
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        }

        Vector2 ZoneCenter(string zone)
        {
            // F1..F9 三行三列（世界米，地面画布 13×8m）
            int idx = 4;
            if (!string.IsNullOrEmpty(zone) && zone.Length >= 2 && zone[0] == 'F' && zone[1] >= '1' && zone[1] <= '9')
                idx = zone[1] - '1';
            int col = idx % 3, row = idx / 3;
            return new Vector2(2.166f + col * 4.333f, 1.333f + row * 2.667f);
        }

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            if (e == null || it == null) return;
            if (it.type != "floorStep" && e.type != "presence" && e.type != "count") return;
            var zone = string.IsNullOrEmpty(e.zoneId) ? "F5" : e.zoneId;
            Vector2 pos = ZoneCenter(zone);
            if (e.hasPosition) pos = new Vector2(e.x * 0.001f, e.y * 0.001f);
            StepAt(zone, pos);
        }

        void StepAt(string zone, Vector2 pos)
        {
            var now = Time.time;
            _steps++;
            ActiveBlock ab;
            if (!_activeBlocks.TryGetValue(zone, out ab))
            {
                if (_activeBlocks.Count >= 3)
                {
                    Log("已有 3 块高亮，暂不响应 " + zone + "（最多 3 块同时高亮）");
                    return;
                }
                ab = CreateBlock(zone, pos, now);
                _activeBlocks[zone] = ab;
                Log("踩踏 " + zone + "：同心涟漪 ≤0.3s，2s 消散（累计 " + _steps + "）");
            }
            else
            {
                // 连续 presence（间隔 < 1.6s，覆盖 1Hz 红外刷新）累计站定；否则重新计时
                if (now - ab.LastSeen > 1.6f) { ab.StandStart = now; ab.PetalsShown = false; HidePetals(ab); }
                ab.LastSeen = now;
                ab.Pos = pos;
            }
            if (ab.StandStart <= 0f) ab.StandStart = now;
            ab.LastSeen = now;
            ab.Ring.transform.localPosition = new Vector3(pos.x, pos.y, 0.03f);
        }

        ActiveBlock CreateBlock(string zone, Vector2 pos, float now)
        {
            var root = new GameObject("D01Block_" + zone);
            root.transform.SetParent(_floorRoot, false);
            root.transform.localPosition = new Vector3(pos.x, pos.y, 0.03f);
            var ringGo = new GameObject("Ring");
            ringGo.transform.SetParent(root.transform, false);
            ringGo.transform.localPosition = new Vector3(0f, 0f, 0f);
            var ring = ringGo.AddComponent<SpriteRenderer>();
            ring.sprite = _ringSprite;
            ring.sortingOrder = 20;
            ring.color = new Color(0.85f, 0.95f, 1f, 0.9f);
            var ab = new ActiveBlock { Root = root, Ring = ring, Pos = pos, StartAt = now, LastSeen = now, StandStart = now };
            // 花叶（8 片，站定三秒后聚于脚边半径 800mm）
            var pRoot = new GameObject("Petals");
            pRoot.transform.SetParent(root.transform, false);
            var petals = new SpriteRenderer[8];
            for (int i = 0; i < 8; i++)
            {
                var pg = new GameObject("Petal" + i);
                pg.transform.SetParent(pRoot.transform, false);
                pg.transform.localScale = new Vector3(0.22f, 0.22f, 1f);
                var ps = pg.AddComponent<SpriteRenderer>();
                ps.sprite = _petalSprite;
                ps.sortingOrder = 22;
                ps.color = new Color(1f, 0.82f, 0.62f, 0f);
                petals[i] = ps;
            }
            pRoot.SetActive(false);
            ab.PetalRoot = pRoot;
            ab.Petals = petals;
            return ab;
        }

        void HidePetals(ActiveBlock ab)
        {
            if (ab.PetalRoot != null) ab.PetalRoot.SetActive(false);
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            if (action != "step") return;
            _steps++;
            Pulse("涟漪", 0.4f);
            Log("踩踏 " + (e != null ? e.zoneId : "-") + "：同心涟漪 ≤0.3s，2s 消散（累计 " + _steps + "）");
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment != null && segment.id == "D01" && local < 1f)
            {
                _season = -1;
                _steps = 0;
            }
            Log("四季段 " + (segment != null ? segment.id : "-") + " @" + local);
        }

        void ApplySeason(float local)
        {
            var t = Mathf.Max(0f, local);
            var idx = t < 30f ? 0 : (t < 90f ? 1 : 2);
            if (idx == _season && t > 32f && t < 88f || idx == _season && t >= 92f) { /* still animate crossfade */ }
            if (idx != _season)
            {
                _season = idx;
                Log("四季切换：春/夏/秋=" + (idx == 0) + "/" + (idx == 1) + "/" + (idx == 2));
            }
            float a0 = t < 28.5f ? 1f : Mathf.Clamp01(1f - (t - 28.5f) / 3f);
            float a1 = t < 28.5f ? 0f : t < 31.5f ? Mathf.Clamp01((t - 28.5f) / 3f)
                : t < 88.5f ? 1f : Mathf.Clamp01(1f - (t - 88.5f) / 3f);
            float a2 = t < 88.5f ? 0f : t < 91.5f ? Mathf.Clamp01((t - 88.5f) / 3f) : 1f;
            SetSeasonAlpha(0, a0);
            SetSeasonAlpha(1, a1);
            SetSeasonAlpha(2, a2);
            SetSeasonAlpha(3, 0f);
        }

        void SetSeasonAlpha(int idx, float a)
        {
            var list = _seasonRends[idx];
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (r == null) continue;
                r.enabled = a > 0.02f;
                var c = r.material.color;
                c.a = a;
                r.material.color = c;
            }
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            var now = Time.time;
            if (Clock != null && Clock.Current != null && Clock.Current.id == "D01")
            {
                ApplySeason(Clock.SegmentLocal);
            }
            // 地面活动块：维持/衰减/花叶聚拢
            var remove = new List<string>();
            foreach (var kv in _activeBlocks)
            {
                var ab = kv.Value;
                if (now - ab.LastSeen > 1.8f) { remove.Add(kv.Key); continue; }
                var age = now - ab.StartAt;
                if (ab.Ring != null)
                {
                    var sc = Mathf.Min(1.9f, 0.35f + age * 1.6f);
                    ab.Ring.transform.localScale = new Vector3(sc, sc, 1f);
                    var pulse = 0.55f + 0.35f * Mathf.Sin(now * 5f);
                    var c = ab.Ring.color; c.a = Mathf.Lerp(0.9f, pulse, Mathf.Clamp01(age / 1.5f)); ab.Ring.color = c;
                }
                var stand = now - ab.StandStart;
                if (stand >= 3f && !ab.PetalsShown)
                {
                    ab.PetalsShown = true;
                    ab.PetalRoot.SetActive(true);
                    Log(kv.Key + " 站定三秒：花叶聚于脚边（半径 800mm）");
                }
                if (ab.PetalsShown)
                {
                    var k = Mathf.Clamp01((stand - 3f) / 1.2f);
                    var ease = 1f - Mathf.Pow(1f - k, 2f);
                    var radius = Mathf.Lerp(1.6f, 0.8f, ease);
                    for (int i = 0; i < ab.Petals.Length; i++)
                    {
                        var ang = i / (float)ab.Petals.Length * Mathf.PI * 2f + now * 0.5f;
                        ab.Petals[i].transform.localPosition = new Vector3(Mathf.Cos(ang) * radius, Mathf.Sin(ang) * radius, 0.01f);
                        var pc = ab.Petals[i].color; pc.a = 0.85f * k; ab.Petals[i].color = pc;
                    }
                }
            }
            for (int i = 0; i < remove.Count; i++)
            {
                var ab = _activeBlocks[remove[i]];
                _activeBlocks.Remove(remove[i]);
                if (ab.Root != null) Destroy(ab.Root);
            }
        }

        // ---------- 程序化纹理 ----------

        static Texture2D MakeSeasonTexture(int season)
        {
            const int W = 1024, H = 256;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            Color top, bot, far, near;
            switch (season)
            {
                case 0: top = new Color(0.72f, 0.84f, 0.82f); bot = new Color(0.88f, 0.90f, 0.80f); far = new Color(0.56f, 0.72f, 0.62f); near = new Color(0.36f, 0.55f, 0.42f); break;
                case 1: top = new Color(0.46f, 0.68f, 0.80f); bot = new Color(0.62f, 0.82f, 0.74f); far = new Color(0.28f, 0.52f, 0.46f); near = new Color(0.16f, 0.38f, 0.34f); break;
                case 2: top = new Color(0.86f, 0.76f, 0.58f); bot = new Color(0.92f, 0.80f, 0.56f); far = new Color(0.76f, 0.52f, 0.30f); near = new Color(0.58f, 0.34f, 0.22f); break;
                default: top = new Color(0.72f, 0.78f, 0.84f); bot = new Color(0.88f, 0.90f, 0.92f); far = new Color(0.62f, 0.68f, 0.74f); near = new Color(0.48f, 0.54f, 0.60f); break;
            }
            for (int y = 0; y < H; y++)
            {
                var v = y / (float)(H - 1);
                for (int x = 0; x < W; x++)
                {
                    var u = x / (float)(W - 1);
                    Color c = Color.Lerp(bot, top, v);
                    var h1 = 0.45f + 0.12f * Mathf.Sin(u * 9f + season) + 0.06f * Mathf.Sin(u * 23f + season * 2f);
                    var h2 = 0.25f + 0.10f * Mathf.Sin(u * 7f + season * 1.7f) + 0.05f * Mathf.Sin(u * 19f + season);
                    if (v < h1) c = Color.Lerp(c, far, 0.88f);
                    if (v < h2) c = Color.Lerp(c, near, 0.92f);
                    // 季节母题：春樱点、夏荷点、秋红点、冬雪点（仅中部树带与天空上区，均匀撒布）
                    var seed = Mathf.Abs((x / 17 + season * 131) ^ (y / 13 + season * 57));
                    var r = (seed * 2654435761u) % 1000 / 1000f;
                    if (season == 0 && r < 0.008f) c = new Color(0.98f, 0.78f, 0.82f);
                    else if (season == 1 && r < 0.006f) c = new Color(0.96f, 0.70f, 0.76f);
                    else if (season == 2 && r < 0.010f) c = new Color(0.80f, 0.24f, 0.18f);
                    else if (season == 3 && r < 0.020f) c = new Color(0.97f, 0.98f, 1f);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeFloorWaterTexture()
        {
            const int W = 1024, H = 630;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    var u = x / (float)W;
                    var v = y / (float)H;
                    var ripple = 0.5f + 0.5f * Mathf.Sin(u * 40f + Mathf.Sin(v * 16f) * 3f + v * 22f);
                    Color c = Color.Lerp(new Color(0.10f, 0.30f, 0.38f), new Color(0.16f, 0.42f, 0.46f), v);
                    c = Color.Lerp(c, new Color(0.45f, 0.68f, 0.70f), Mathf.Clamp01(ripple - 0.75f) * 1.2f);
                    // 九块分界线（淡）
                    if ((x % (W / 3) < 2) || (y % (H / 3) < 2)) c = Color.Lerp(c, new Color(0.04f, 0.16f, 0.20f), 0.55f);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeRingTexture()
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
                    var ring = Mathf.Exp(-(d - 0.78f) * (d - 0.78f) / 0.004f);
                    var inner = Mathf.Exp(-(d - 0.55f) * (d - 0.55f) / 0.002f) * 0.5f;
                    var a = Mathf.Clamp01(ring + inner);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakePetalTexture()
        {
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    var dx = (x - S * 0.5f) / (S * 0.5f);
                    var dy = (y - S * 0.5f) / (S * 0.5f);
                    var d = Mathf.Sqrt(dx * dx + dy * dy * 1.7f);
                    var a = Mathf.Clamp01((0.72f - d) * 12f);
                    tex.SetPixel(x, y, new Color(1f, 0.86f, 0.70f, a));
                }
            }
            tex.Apply();
            return tex;
        }
    }
}
