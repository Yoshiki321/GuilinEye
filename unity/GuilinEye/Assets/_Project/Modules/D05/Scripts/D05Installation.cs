using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.D05
{
    /// <summary>D-05 群蝶（2026-12-19，按推荐实现）：60s（11—12min）。程序化小样：墙面为月夜蝶道
    /// （花丛+荧光路径+蝶点），地面为落花光斑；踩到落花时 3—5 只蝶自脚边升起、升至 1.2m 半径
    /// 绕人成环（反向/同向交替盘旋），最多 3 环（ringRadius 1200）。</summary>
    public sealed class D05Installation : ModuleKit
    {
        const float RingRadius = 1.2f;
        const int MaxRings = 3;
        const float RingLife = 24f;

        sealed class Ring
        {
            public GameObject Root;
            public SpriteRenderer[] Wings;
            public float[] Angle0;
            public float[] Dir;
            public float Start;
        }
        readonly List<Ring> _ringsList = new List<Ring>();
        int _rings;

        Sprite _butterflySprite;
        Transform _floorRoot;
        Material _pathMat;

        protected override void BuildModule()
        {
            var pathR = AddLayer("蝶道", new Color(0.70f, 0.55f, 0.72f), 1, 0.9f);
            var riseR = AddLayer("起蝶", new Color(0.98f, 0.90f, 0.64f), 2, 0.10f);
            if (riseR != null) riseR.enabled = false;
            if (pathR != null)
            {
                _pathMat = pathR.material;
                _pathMat.mainTexture = MakeButterflyPathTexture();
                _pathMat.color = new Color(1f, 1f, 1f, 0.95f);
            }
            _butterflySprite = MakeSprite(MakeButterflyTexture());
            BuildFloor();
            if (Marker != null) Marker.Set(VenueStatus.Simulated);
        }

        static Sprite MakeSprite(Texture2D tex)
        {
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        }

        void BuildFloor()
        {
            var canvas = GameObject.Find("Canvas_D-FLOOR");
            _floorRoot = canvas != null ? canvas.transform : transform;
            var tex = MakeFloorGardenTexture();
            var go = new GameObject("D05FloorGarden");
            go.transform.SetParent(_floorRoot, false);
            go.transform.localPosition = new Vector3(6.5f, 4.0f, 0.01f);
            go.transform.localScale = new Vector3(13f / (tex.width / 100f), 8f / (tex.height / 100f), 1f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            sr.sortingOrder = 5;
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

        protected override void OnAction(string action, SensorEvent e)
        {
            if (action != "step") return;
            if (_rings >= MaxRings)
            {
                Log((e != null ? e.zoneId : "-") + " 蝶环已满 3 环，不再叠加");
                return;
            }
            var zone = e != null ? e.zoneId : "F5";
            Vector2 pos = e != null && e.hasPosition ? new Vector2(e.x * 0.001f, e.y * 0.001f) : ZoneCenter(zone);
            int n = Random.Range(3, 6); // 3—5 只
            SpawnRing(pos, n);
            _rings++;
            Pulse("起蝶", 1.0f);
            Log(zone + " 踩到落花：" + n + " 只蝶自脚边升起，绕人成环（" + _rings + "/3）");
        }

        void SpawnRing(Vector2 pos, int count)
        {
            var root = new GameObject("D05Ring");
            root.transform.SetParent(_floorRoot, false);
            root.transform.localPosition = new Vector3(pos.x, pos.y, 0.05f);
            var wings = new SpriteRenderer[count];
            var a0 = new float[count];
            var dir = new float[count];
            var cols = new[]
            {
                new Color(1f, 0.86f, 0.5f, 0.95f), new Color(0.85f, 0.72f, 1f, 0.95f),
                new Color(1f, 0.72f, 0.85f, 0.95f), new Color(0.72f, 0.92f, 1f, 0.95f), new Color(1f, 0.95f, 0.75f, 0.95f)
            };
            for (int i = 0; i < count; i++)
            {
                var bGo = new GameObject("Butterfly" + i);
                bGo.transform.SetParent(root.transform, false);
                bGo.transform.localScale = new Vector3(0.30f / 0.64f, 0.30f / 0.64f, 1f);
                var sr = bGo.AddComponent<SpriteRenderer>();
                sr.sprite = _butterflySprite;
                sr.sortingOrder = 24;
                sr.color = cols[i % cols.Length];
                wings[i] = sr;
                a0[i] = i / (float)count * Mathf.PI * 2f;
                dir[i] = i % 2 == 0 ? 1f : -1f;
            }
            _ringsList.Add(new Ring { Root = root, Wings = wings, Angle0 = a0, Dir = dir, Start = Time.time });
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            _rings = 0;
            for (int i = _ringsList.Count - 1; i >= 0; i--)
                if (_ringsList[i].Root != null) Destroy(_ringsList[i].Root);
            _ringsList.Clear();
            if (_pathMat != null) _pathMat.color = new Color(1f, 1f, 1f, 0.95f);
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            var now = Time.time;
            for (int i = _ringsList.Count - 1; i >= 0; i--)
            {
                var r = _ringsList[i];
                if (r.Root == null) { _ringsList.RemoveAt(i); if (_rings > 0) _rings--; continue; }
                var age = now - r.Start;
                if (age > RingLife + 3f)
                {
                    Destroy(r.Root);
                    _ringsList.RemoveAt(i);
                    if (_rings > 0) _rings--;
                    continue;
                }
                var fade = age > RingLife ? Mathf.Clamp01(1f - (age - RingLife) / 3f) : 1f;
                var riseK = Mathf.Clamp01(age / 1.2f);
                var radius = Mathf.Lerp(0.15f, RingRadius, 1f - Mathf.Pow(1f - riseK, 2f));
                for (int j = 0; j < r.Wings.Length; j++)
                {
                    if (r.Wings[j] == null) continue;
                    var ang = r.Angle0[j] + dirOf(r.Dir[j]) * now * 0.65f;
                    var px = Mathf.Cos(ang) * radius;
                    var py = Mathf.Sin(ang) * radius;
                    var flutter = 1f + 0.18f * Mathf.Sin(now * 9f + j);
                    r.Wings[j].transform.localPosition = new Vector3(px, py, 0.01f);
                    var baseScale = 0.30f / 0.64f;
                    r.Wings[j].transform.localScale = new Vector3(baseScale * flutter, baseScale * (2f - flutter) * (Mathf.Sin(ang) >= 0f ? 1f : -1f), 1f);
                    var c = r.Wings[j].color; c.a = 0.95f * fade; r.Wings[j].color = c;
                }
            }
        }

        static float dirOf(float d) { return d; }

        // ---------- 程序化纹理 ----------

        static Texture2D MakeButterflyPathTexture()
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
                    Color c = Color.Lerp(new Color(0.08f, 0.16f, 0.20f), new Color(0.12f, 0.24f, 0.26f), v);
                    // 远山与花丛
                    var h = 0.40f + 0.10f * Mathf.Sin(u * 9f + 1.4f) + 0.05f * Mathf.Sin(u * 23f);
                    if (v < h) c = Color.Lerp(c, new Color(0.06f, 0.14f, 0.14f), 0.9f);
                    var fs = (uint)((x / 11) * 73856093 ^ (y / 13) * 19349663) % 1000u;
                    if (v < h && fs < 26) c = fs < 8 ? new Color(0.95f, 0.74f, 0.82f) : fs < 16 ? new Color(1f, 0.9f, 0.62f) : new Color(0.8f, 0.76f, 1f);
                    // 荧光蝶道：正弦发光带
                    var pathY = 0.5f + 0.18f * Mathf.Sin(u * 10f + 0.4f);
                    var d = Mathf.Abs(v - pathY);
                    var glow = Mathf.Exp(-d * d / 0.0025f);
                    c = Color.Lerp(c, new Color(0.88f, 0.94f, 0.78f), glow * 0.55f);
                    // 蝶点
                    var bs = (uint)((x / 17) * 2654435761u ^ (y / 15) * 40503) % 1000u;
                    if (glow > 0.15f && bs < 22) c = new Color(1f, 0.88f, 0.55f);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeFloorGardenTexture()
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
                    Color c = Color.Lerp(new Color(0.07f, 0.14f, 0.16f), new Color(0.10f, 0.20f, 0.22f), Mathf.Sin(u * 16f + v * 7f) * 0.5f + 0.5f);
                    // 落花光斑（散落花瓣）
                    var seed = (uint)((x / 13) * 73856093 ^ (y / 13) * 19349663) % 1000u;
                    if (seed < 24)
                    {
                        var r = seed / 24f;
                        c = r < 0.4f ? new Color(1f, 0.84f, 0.60f) : r < 0.75f ? new Color(0.95f, 0.74f, 0.84f) : new Color(0.85f, 0.82f, 1f);
                    }
                    if ((x % (W / 3) < 2) || (y % (H / 3) < 2)) c = Color.Lerp(c, new Color(0.03f, 0.07f, 0.08f), 0.55f);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeButterflyTexture()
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
                    var adx = Mathf.Abs(dx);
                    // 左右两翅：上大下小
                    var upper = (adx - 0.34f) * (adx - 0.34f) / 0.18f + (dy - 0.16f) * (dy - 0.16f) / 0.10f;
                    var lower = (adx - 0.26f) * (adx - 0.26f) / 0.09f + (dy + 0.20f) * (dy + 0.20f) / 0.07f;
                    var body = adx < 0.05f && Mathf.Abs(dy) < 0.34f;
                    var a = (upper < 1f || lower < 1f) ? Mathf.Clamp01((1f - Mathf.Min(upper, lower)) * 4f) : 0f;
                    if (body) a = 1f;
                    var c = new Color(1f, 1f, 1f, a);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }
    }
}
