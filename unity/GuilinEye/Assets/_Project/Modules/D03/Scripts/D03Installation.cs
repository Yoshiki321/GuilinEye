using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.D03
{
    /// <summary>D-03 月升（2026-12-19，按推荐实现）：180s（5—8min）。程序化小样：南北墙夜空+满月
    /// （直径约 2m，亮度 60%），地面夜水+水中月影；踩踏月影碎为涟漪（抬脚又合）；三人同踩
    /// （count≥3 或 2.5s 内三块 zone 同时有人）月升加速：8s 内上升墙高 1/3（+1m）。</summary>
    public sealed class D03Installation : ModuleKit
    {
        readonly Dictionary<string, float> _feet = new Dictionary<string, float>();
        bool _boosted;
        float _boostStart = -1f;

        sealed class Ripple { public GameObject Go; public SpriteRenderer Sr; public float Start; }
        readonly List<Ripple> _ripples = new List<Ripple>();

        Sprite _ringSprite, _moonSprite;
        SpriteRenderer _moonN, _moonS, _reflection;
        Transform _floorRoot;
        bool _wasBroken;

        protected override void BuildModule()
        {
            var moonR = AddLayer("月", new Color(0.94f, 0.90f, 0.73f), 1, 0.62f);
            var reflR = AddLayer("月影", new Color(0.80f, 0.82f, 0.78f), 2, 0.08f);
            if (moonR != null) moonR.enabled = false;
            if (reflR != null) reflR.enabled = false;
            _ringSprite = MakeSprite(MakeRingTexture());
            _moonSprite = MakeSprite(MakeMoonTexture());
            BuildWalls();
            BuildFloor();
            if (Marker != null) Marker.Set(VenueStatus.Simulated);
        }

        static Sprite MakeSprite(Texture2D tex)
        {
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        }

        void BuildWalls()
        {
            var skyTex = MakeNightSkyTexture();
            foreach (var name in new[] { "Canvas_D-NORTH", "Canvas_D-SOUTH" })
            {
                var canvas = GameObject.Find(name);
                var root = canvas != null ? canvas.transform : transform;
                var sky = new GameObject("D03NightSky_" + name);
                sky.transform.SetParent(root, false);
                sky.transform.localPosition = new Vector3(6.5f, 1.5f, 0.01f);
                sky.transform.localScale = new Vector3(13f / (skyTex.width / 100f), 3f / (skyTex.height / 100f), 1f);
                var ssr = sky.AddComponent<SpriteRenderer>();
                ssr.sprite = Sprite.Create(skyTex, new Rect(0, 0, skyTex.width, skyTex.height), new Vector2(0.5f, 0.5f), 100f);
                ssr.sortingOrder = 4;
                ssr.color = new Color(1f, 1f, 1f, 0.95f);

                var mGo = new GameObject("D03Moon_" + name);
                mGo.transform.SetParent(root, false);
                mGo.transform.localPosition = new Vector3(6.5f, 0.95f, 0.05f);
                mGo.transform.localScale = new Vector3(2.0f / (256f / 100f), 2.0f / (256f / 100f), 1f);
                var msr = mGo.AddComponent<SpriteRenderer>();
                msr.sprite = _moonSprite;
                msr.sortingOrder = 8;
                msr.color = new Color(1f, 0.97f, 0.88f, 0.6f);
                if (name == "Canvas_D-NORTH") _moonN = msr; else _moonS = msr;
            }
        }

        void BuildFloor()
        {
            var canvas = GameObject.Find("Canvas_D-FLOOR");
            _floorRoot = canvas != null ? canvas.transform : transform;
            var waterTex = MakeNightWaterTexture();
            var wGo = new GameObject("D03FloorWater");
            wGo.transform.SetParent(_floorRoot, false);
            wGo.transform.localPosition = new Vector3(6.5f, 4.0f, 0.01f);
            wGo.transform.localScale = new Vector3(13f / (waterTex.width / 100f), 8f / (waterTex.height / 100f), 1f);
            var wsr = wGo.AddComponent<SpriteRenderer>();
            wsr.sprite = Sprite.Create(waterTex, new Rect(0, 0, waterTex.width, waterTex.height), new Vector2(0.5f, 0.5f), 100f);
            wsr.sortingOrder = 5;

            var rTex = MakeReflectionTexture();
            var rGo = new GameObject("D03MoonReflection");
            rGo.transform.SetParent(_floorRoot, false);
            rGo.transform.localPosition = new Vector3(6.5f, 4.0f, 0.02f);
            rGo.transform.localScale = new Vector3(4.2f / (rTex.width / 100f), 3.0f / (rTex.height / 100f), 1f);
            _reflection = rGo.AddComponent<SpriteRenderer>();
            _reflection.sprite = Sprite.Create(rTex, new Rect(0, 0, rTex.width, rTex.height), new Vector2(0.5f, 0.5f), 100f);
            _reflection.sortingOrder = 10;
            _reflection.color = new Color(0.95f, 0.95f, 0.88f, 1f);
        }

        Vector2 ZoneCenter(string zone)
        {
            int idx = 4;
            if (!string.IsNullOrEmpty(zone) && zone.Length >= 2 && zone[0] == 'F' && zone[1] >= '1' && zone[1] <= '9')
                idx = zone[1] - '1';
            int col = idx % 3, row = idx / 3;
            return new Vector2(2.166f + col * 4.333f, 1.333f + row * 2.667f);
        }

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            if (it.type != "floorStep" && e.type != "presence" && e.type != "count") return;
            HandleAction("step", e);
        }

        protected override void OnSensorLeave(InteractionConfig it, SensorEvent e)
        {
            if (e == null) return;
            var zone = string.IsNullOrEmpty(e.zoneId) ? (it != null ? it.zone : "") : e.zoneId;
            if (!string.IsNullOrEmpty(zone)) _feet.Remove(zone);
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            if (action != "step" || e == null || string.IsNullOrEmpty(e.zoneId)) return;
            var now = Time.time;
            _feet[e.zoneId] = now;
            Pulse("月影", 0.35f);
            // 涟漪
            Vector2 pos = e.hasPosition ? new Vector2(e.x * 0.001f, e.y * 0.001f) : ZoneCenter(e.zoneId);
            SpawnRipple(pos);
            Log(e.zoneId + " 踩下：月影碎为涟漪；抬脚又合");

            var together = 0;
            foreach (var z in _feet.Keys)
                if (now - _feet[z] < 2.5f) together++;
            if (!_boosted && e.count >= 3) together = Mathf.Max(together, 3);
            if (together >= 3 && !_boosted)
            {
                _boosted = true;
                _boostStart = now;
                Log("三人同踩：月升加速，8s 内上升 1/3");
            }
        }

        void SpawnRipple(Vector2 pos)
        {
            var go = new GameObject("D03Ripple");
            go.transform.SetParent(_floorRoot, false);
            go.transform.localPosition = new Vector3(pos.x, pos.y, 0.03f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = _ringSprite;
            sr.sortingOrder = 20;
            sr.color = new Color(0.85f, 0.95f, 1f, 0.9f);
            _ripples.Add(new Ripple { Go = go, Sr = sr, Start = Time.time });
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            _boosted = false;
            _boostStart = -1f;
            _feet.Clear();
            _wasBroken = false;
            for (int i = _ripples.Count - 1; i >= 0; i--)
                if (_ripples[i].Go != null) Destroy(_ripples[i].Go);
            _ripples.Clear();
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            var now = Time.time;
            // 清除超时脚位
            var stale = new List<string>();
            foreach (var kv in _feet) if (now - kv.Value > 2.5f) stale.Add(kv.Key);
            for (int i = 0; i < stale.Count; i++) _feet.Remove(stale[i]);
            var broken = _feet.Count > 0;
            if (broken != _wasBroken)
            {
                _wasBroken = broken;
                if (!broken) Log("抬脚：月影又合");
            }
            if (_reflection != null)
            {
                var target = broken ? 0.22f : 1f;
                var c = _reflection.color;
                c.a = Mathf.MoveTowards(c.a, target, deltaSeconds * 2.2f);
                if (broken)
                {
                    // 踩碎：轻微抖动
                    _reflection.transform.localPosition = new Vector3(
                        6.5f + Mathf.Sin(now * 23f) * 0.03f, 4.0f + Mathf.Cos(now * 19f) * 0.025f, 0.02f);
                }
                else
                {
                    _reflection.transform.localPosition = Vector3.Lerp(_reflection.transform.localPosition, new Vector3(6.5f, 4.0f, 0.02f), Mathf.Clamp01(deltaSeconds * 4f));
                }
                _reflection.color = c;
            }
            // 月升：8s 内上升 1/3（+1m）
            var rise = 0f;
            if (_boosted && _boostStart > 0f)
                rise = Mathf.Min(1f, (now - _boostStart) / 8f) * 1.0f;
            foreach (var m in new[] { _moonN, _moonS })
            {
                if (m == null) continue;
                var p = m.transform.localPosition;
                p.y = 0.95f + rise;
                m.transform.localPosition = p;
                var c = m.color;
                c.a = 0.6f + 0.4f * rise;
                m.color = c;
            }
            // 涟漪动画
            for (int i = _ripples.Count - 1; i >= 0; i--)
            {
                var r = _ripples[i];
                if (r.Go == null) { _ripples.RemoveAt(i); continue; }
                var age = now - r.Start;
                if (age > 1.8f) { Destroy(r.Go); _ripples.RemoveAt(i); continue; }
                var sc = 0.7f + age * 2.6f;
                r.Go.transform.localScale = new Vector3(sc, sc, 1f);
                var c = r.Sr.color; c.a = 0.9f * (1f - age / 1.8f); r.Sr.color = c;
            }
        }

        // ---------- 程序化纹理 ----------

        static Texture2D MakeNightSkyTexture()
        {
            const int W = 1024, H = 256;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < H; y++)
            {
                var v = y / (float)(H - 1);
                for (int x = 0; x < W; x++)
                {
                    Color c = Color.Lerp(new Color(0.06f, 0.10f, 0.18f), new Color(0.12f, 0.18f, 0.30f), v);
                    var seed = (uint)((x / 13) * 73856093 ^ (y / 11) * 19349663) % 1000u;
                    if (v > 0.45f && seed < 4) c = new Color(0.85f, 0.90f, 0.98f);
                    var h = 0.20f + 0.08f * Mathf.Sin(x * 0.011f + 1f) + 0.04f * Mathf.Sin(x * 0.031f);
                    if (v < h) c = Color.Lerp(c, new Color(0.03f, 0.06f, 0.10f), 0.9f);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeNightWaterTexture()
        {
            const int W = 1024, H = 630;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    var u = x / (float)W; var v = y / (float)H;
                    var ripple = 0.5f + 0.5f * Mathf.Sin(u * 34f + Mathf.Sin(v * 14f) * 3f + v * 18f);
                    Color c = Color.Lerp(new Color(0.04f, 0.09f, 0.16f), new Color(0.08f, 0.16f, 0.26f), v);
                    c = Color.Lerp(c, new Color(0.30f, 0.42f, 0.56f), Mathf.Clamp01(ripple - 0.78f) * 1.05f);
                    if ((x % (W / 3) < 2) || (y % (H / 3) < 2)) c = Color.Lerp(c, new Color(0.02f, 0.05f, 0.08f), 0.5f);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeMoonTexture()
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
                    var disc = Mathf.Clamp01((0.78f - d) * 18f);
                    var halo = Mathf.Clamp01((1f - d) * 1.4f) * 0.30f;
                    var cr = Mathf.Sin(dx * 14f + 1.2f) * Mathf.Sin(dy * 11f + 0.6f) * 0.06f;
                    Color c = new Color(1f + cr, 0.97f + cr, 0.86f + cr, Mathf.Clamp01(disc + halo));
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeReflectionTexture()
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
                    var d = Mathf.Sqrt(dx * dx * 1.2f + dy * dy * 2.6f);
                    var core = Mathf.Clamp01((0.62f - d) * 8f);
                    var glow = Mathf.Clamp01((1f - d) * 2f) * 0.35f;
                    tex.SetPixel(x, y, new Color(0.95f, 0.97f, 0.9f, Mathf.Clamp01(core * 0.9f + glow)));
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
                for (int x = 0; x < S; x++)
                {
                    var dx = (x - S * 0.5f) / (S * 0.5f);
                    var dy = (y - S * 0.5f) / (S * 0.5f);
                    var d = Mathf.Sqrt(dx * dx + dy * dy);
                    var ring = Mathf.Exp(-(d - 0.78f) * (d - 0.78f) / 0.004f);
                    var inner = Mathf.Exp(-(d - 0.55f) * (d - 0.55f) / 0.002f) * 0.5f;
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(ring + inner)));
                }
            tex.Apply();
            return tex;
        }
    }
}
