using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.D02
{
    /// <summary>D-02 花境（2026-12-19，按推荐实现）：180s（40/80/40/20）。程序化小样：
    /// 南北墙花海长卷；地面为花田（中央留通行带，两侧花海）；踩踏生花以触发点为圆心扩散 600mm
    /// （最多保留 12 丛，约 6s 淡出）；跳跃（presence count≥3）花爆为光点，2s 后在周围重聚开花。</summary>
    public sealed class D02Installation : ModuleKit
    {
        const float Spread = 0.6f;
        const int MaxClusters = 12;

        sealed class Bloom
        {
            public GameObject Root;
            public SpriteRenderer[] Flowers;
            public float StartAt;
            public float BaseRadius;
        }
        readonly List<Bloom> _blooms = new List<Bloom>();
        sealed class PendingRegrow { public Vector2 Pos; public float At; }
        readonly List<PendingRegrow> _regrows = new List<PendingRegrow>();

        Sprite _flowerSprite, _particleSprite;
        Transform _floorRoot;
        Material _wallMat;
        int _bursts;

        protected override void BuildModule()
        {
            var wallR = AddLayer("花境", new Color(0.68f, 0.42f, 0.52f), 1, 0.9f);
            var bloomR = AddLayer("生花", new Color(0.96f, 0.72f, 0.68f), 2, 0.08f);
            if (bloomR != null) bloomR.enabled = false;
            if (wallR != null)
            {
                _wallMat = wallR.material;
                _wallMat.mainTexture = MakeFlowerFieldTexture();
                _wallMat.color = new Color(1f, 1f, 1f, 0.95f);
            }
            BuildFloor();
            if (Marker != null) Marker.Set(VenueStatus.Simulated);
        }

        void BuildFloor()
        {
            _flowerSprite = MakeSprite(MakeFlowerTexture());
            _particleSprite = MakeSprite(MakePetalDotTexture());
            var canvas = GameObject.Find("Canvas_D-FLOOR");
            _floorRoot = canvas != null ? canvas.transform : transform;
            var tex = MakeFloorFieldTexture();
            var go = new GameObject("D02FloorField");
            go.transform.SetParent(_floorRoot, false);
            go.transform.localPosition = new Vector3(6.5f, 4.0f, 0.01f);
            go.transform.localScale = new Vector3(13f / (tex.width / 100f), 8f / (tex.height / 100f), 1f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            sr.sortingOrder = 5;
            sr.color = new Color(1f, 1f, 1f, 0.95f);
        }

        static Sprite MakeSprite(Texture2D tex)
        {
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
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
            if (e == null || it == null) return;
            if (it.type != "floorStep" && e.type != "presence" && e.type != "count") return;
            var jump = e.type == "presence" && e.count >= 3 && it.jumpBurst;
            HandleAction(jump ? "jump" : "step", e);
        }

        Vector2 EventPos(SensorEvent e)
        {
            if (e != null && e.hasPosition) return new Vector2(e.x * 0.001f, e.y * 0.001f);
            return ZoneCenter(e != null ? e.zoneId : null);
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            if (action == "jump")
            {
                _bursts++;
                var pos = EventPos(e);
                SpawnBurst(pos);
                _regrows.Add(new PendingRegrow { Pos = pos, At = Time.time + 2f });
                Log((e != null ? e.zoneId : "-") + " 跳跃：花爆为上升光点，2s 重聚（第 " + _bursts + " 次）");
            }
            else if (action == "step")
            {
                var pos = EventPos(e);
                SpawnBloom(pos, 0.15f + Random.Range(0f, 0.15f));
                Log((e != null ? e.zoneId : "-") + " 脚步生花：以踩点为中心扩散 600mm");
            }
        }

        void SpawnBloom(Vector2 pos, float radiusFrac)
        {
            if (_blooms.Count >= MaxClusters)
            {
                var old = _blooms[0];
                _blooms.RemoveAt(0);
                if (old.Root != null) Destroy(old.Root);
            }
            var root = new GameObject("D02Bloom");
            root.transform.SetParent(_floorRoot, false);
            root.transform.localPosition = new Vector3(pos.x, pos.y, 0.03f);
            var flowers = new SpriteRenderer[7];
            for (int i = 0; i < 7; i++)
            {
                var fg = new GameObject("F" + i);
                fg.transform.SetParent(root.transform, false);
                float ang = i == 0 ? 0f : (i - 1) / 6f * Mathf.PI * 2f + Random.Range(-0.2f, 0.2f);
                float r = i == 0 ? 0f : Spread * radiusFrac * Random.Range(0.75f, 1.15f);
                fg.transform.localPosition = new Vector3(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r, 0f);
                fg.transform.localScale = Vector3.zero;
                var sr = fg.AddComponent<SpriteRenderer>();
                sr.sprite = _flowerSprite;
                sr.sortingOrder = 21;
                var col = i % 3 == 0 ? new Color(1f, 0.86f, 0.62f, 0.95f) : i % 3 == 1 ? new Color(0.98f, 0.74f, 0.80f, 0.95f) : new Color(0.99f, 0.92f, 0.96f, 0.95f);
                sr.color = col;
                flowers[i] = sr;
            }
            _blooms.Add(new Bloom { Root = root, Flowers = flowers, StartAt = Time.time, BaseRadius = radiusFrac });
        }

        void SpawnBurst(Vector2 pos)
        {
            var go = new GameObject("D02Burst");
            go.transform.SetParent(_floorRoot, false);
            go.transform.localPosition = new Vector3(pos.x, pos.y, 0.05f);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 0.1f; main.loop = false;
            main.startLifetime = 1.1f; main.startSpeed = 1.5f; main.startSize = 0.12f;
            main.startColor = new Color(1f, 0.78f, 0.72f, 0.95f);
            main.gravityModifier = -0.15f;
            var em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)26) });
            var rend = ps.GetComponent<ParticleSystemRenderer>();
            if (rend != null)
            {
                var sh = Shader.Find("Sprites/Default");
                if (sh != null) rend.material = new Material(sh) { mainTexture = _particleSprite.texture };
                rend.sortingOrder = 23;
            }
            ps.Play();
            Destroy(go, 3f);
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment != null && segment.id == "D02" && local < 1f)
            {
                _bursts = 0;
                for (int i = _blooms.Count - 1; i >= 0; i--)
                    if (_blooms[i].Root != null) Destroy(_blooms[i].Root);
                _blooms.Clear();
            }
            if (_wallMat != null) _wallMat.color = new Color(1f, 1f, 1f, 0.78f + 0.12f * (SegmentIndex % 3));
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            var now = Time.time;
            for (int i = _blooms.Count - 1; i >= 0; i--)
            {
                var b = _blooms[i];
                if (b.Root == null) { _blooms.RemoveAt(i); continue; }
                var age = now - b.StartAt;
                if (age > 7f)
                {
                    Destroy(b.Root);
                    _blooms.RemoveAt(i);
                    continue;
                }
                var k = Mathf.Clamp01(age / 0.6f);
                var pop = k * k * (3f - 2f * k);
                var fade = age > 5.5f ? Mathf.Clamp01((7f - age) / 1.5f) : 1f;
                for (int j = 0; j < b.Flowers.Length; j++)
                {
                    if (b.Flowers[j] == null) continue;
                    var s = 0.26f * pop * (j == 0 ? 1.15f : 1f);
                    b.Flowers[j].transform.localScale = new Vector3(s, s, 1f);
                    var c = b.Flowers[j].color; c.a = 0.95f * fade; b.Flowers[j].color = c;
                }
            }
            for (int i = _regrows.Count - 1; i >= 0; i--)
            {
                if (now >= _regrows[i].At)
                {
                    var p = _regrows[i].Pos;
                    _regrows.RemoveAt(i);
                    SpawnBloom(p, 0.9f);
                    Log("花爆 2s 重聚：光点回聚成花丛");
                }
            }
        }

        // ---------- 程序化纹理 ----------

        static Texture2D MakeFlowerFieldTexture()
        {
            const int W = 1024, H = 256;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < H; y++)
            {
                var v = y / (float)(H - 1);
                for (int x = 0; x < W; x++)
                {
                    var u = x / (float)(W - 1);
                    Color c = Color.Lerp(new Color(0.92f, 0.86f, 0.80f), new Color(0.66f, 0.80f, 0.86f), v);
                    var h1 = 0.52f + 0.08f * Mathf.Sin(u * 8f + 1.2f) + 0.04f * Mathf.Sin(u * 21f);
                    var h2 = 0.32f + 0.07f * Mathf.Sin(u * 6f + 2.8f) + 0.04f * Mathf.Sin(u * 17f + 0.5f);
                    if (v < h1) c = Color.Lerp(c, new Color(0.62f, 0.78f, 0.58f), 0.85f);
                    if (v < h2) c = Color.Lerp(c, new Color(0.42f, 0.62f, 0.42f), 0.9f);
                    // 花点
                    var seed = (uint)((x / 9) * 73856093 ^ (y / 7) * 19349663) % 1000u;
                    var r = seed / 1000f;
                    if (v < h1 && r < 0.11f)
                    {
                        c = r < 0.04f ? new Color(0.98f, 0.74f, 0.80f) : r < 0.075f ? new Color(1f, 0.90f, 0.66f) : new Color(0.98f, 0.95f, 0.95f);
                    }
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeFloorFieldTexture()
        {
            const int W = 1024, H = 630;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < H; y++)
            {
                var v = y / (float)(H - 1);
                for (int x = 0; x < W; x++)
                {
                    var u = x / (float)W;
                    Color c;
                    var inPath = v > 0.34f && v < 0.66f;
                    if (inPath)
                    {
                        // 中央通行带：淡石色小路
                        c = Color.Lerp(new Color(0.56f, 0.52f, 0.44f), new Color(0.66f, 0.62f, 0.52f), Mathf.Sin(u * 30f + v * 8f) * 0.08f + 0.5f);
                    }
                    else
                    {
                        // 两侧花海
                        var side = v <= 0.34f ? 0f : 1f;
                        c = Color.Lerp(new Color(0.34f, 0.50f, 0.34f), new Color(0.46f, 0.64f, 0.42f), Mathf.Sin(u * 12f + side * 3f) * 0.1f + 0.5f);
                        var seed = (uint)((x / 7) * 73856093 ^ (y / 7) * 19349663) % 1000u;
                        var r = seed / 1000f;
                        if (r < 0.16f) c = r < 0.055f ? new Color(0.98f, 0.74f, 0.80f) : r < 0.11f ? new Color(1f, 0.88f, 0.62f) : new Color(0.97f, 0.94f, 0.96f);
                    }
                    // 九块分界淡线
                    if ((x % (W / 3) < 2) || (y % (H / 3) < 2)) c = Color.Lerp(c, new Color(0.18f, 0.24f, 0.18f), 0.35f);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeFlowerTexture()
        {
            const int S = 128;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    var dx = (x - S * 0.5f) / (S * 0.5f);
                    var dy = (y - S * 0.5f) / (S * 0.5f);
                    var d = Mathf.Sqrt(dx * dx + dy * dy);
                    var ang = Mathf.Atan2(dy, dx);
                    // 5 瓣花
                    var petal = 0.62f + 0.20f * Mathf.Cos(ang * 5f);
                    var a = Mathf.Clamp01((petal - d) * 16f) * Mathf.Clamp01((d - 0.08f) * 30f + 1f);
                    Color c = new Color(1f, 1f, 1f, a);
                    if (d < 0.20f) c = new Color(1f, 0.86f, 0.42f, 1f);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakePetalDotTexture()
        {
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    var dx = (x - S * 0.5f) / (S * 0.5f);
                    var dy = (y - S * 0.5f) / (S * 0.5f);
                    var a = Mathf.Clamp01((0.8f - Mathf.Sqrt(dx * dx + dy * dy)) * 4f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                }
            tex.Apply();
            return tex;
        }
    }
}
