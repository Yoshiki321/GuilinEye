using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.D04
{
    /// <summary>D-04 山生（2026-12-19，按推荐实现）：180s（8—11min）。程序化小样：墙面为漓江山水+象鼻山
    /// 壁画（象绘于墙角）；地面为江面；脚步划开江纹留下发光水线（按 zoneId/坐标，绕点生成 1.4m 水线，
    /// 10s 内合拢淡出），花苞顺水线升到 400mm；九块同时有活水线（10s 内）则江面完整、象身光粒全亮。</summary>
    public sealed class D04Installation : ModuleKit
    {
        const float LineLife = 10f;
        const float BudHeight = 0.4f;

        sealed class LineFx
        {
            public GameObject Root;
            public SpriteRenderer Line;
            public SpriteRenderer Bud;
            public float Start;
        }
        readonly Dictionary<string, LineFx> _lines = new Dictionary<string, LineFx>();
        float _lastAll = -999f;
        float _allGlowUntil = -1f;

        Material _muralMat;
        Transform _floorRoot;
        Sprite _lineSprite, _budSprite;

        protected override void BuildModule()
        {
            var muralR = AddLayer("江面", new Color(0.13f, 0.35f, 0.45f), 1, 0.9f);
            var lineR = AddLayer("水线", new Color(0.72f, 0.90f, 0.92f), 2, 0.08f);
            if (lineR != null) lineR.enabled = false;
            if (muralR != null)
            {
                _muralMat = muralR.material;
                _muralMat.mainTexture = MakeMuralTexture();
                _muralMat.color = new Color(1f, 1f, 1f, 0.95f);
            }
            _lineSprite = MakeSprite(MakeLineTexture());
            _budSprite = MakeSprite(MakeBudTexture());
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
            var tex = MakeWaterTexture();
            var go = new GameObject("D04FloorWater");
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
            // 无定位时：presence 视为进入某一块地面；count>=3 视为多人同踩，走 allNine 近似。
            if (it.type != "floorSwipe" && e.type != "presence" && e.type != "count") return;
            HandleAction("swipe", e);
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            if (action != "swipe" || e == null || string.IsNullOrEmpty(e.zoneId)) return;
            var now = Time.time;
            var zone = e.zoneId;
            Vector2 pos = e.hasPosition ? new Vector2(e.x * 0.001f, e.y * 0.001f) : ZoneCenter(zone);
            LineFx fx;
            if (_lines.TryGetValue(zone, out fx) && fx.Root != null)
            {
                fx.Start = now;
                fx.Root.transform.localPosition = new Vector3(pos.x, pos.y, 0.04f);
            }
            else
            {
                fx = CreateLine(zone, pos, now);
                _lines[zone] = fx;
            }
            Pulse("水线", 0.7f);
            if (e.count >= 3)
            {
                Pulse("水线", 1.5f);
                Log("红外 " + e.count + " 人：" + zone + " 九块同踩近似触发，象身光粒全亮");
            }
            else
            {
                Log(zone + " 划开江纹：留发光水线，花苞顺水线升起至 400mm；10s 合拢");
            }
        }

        LineFx CreateLine(string zone, Vector2 pos, float now)
        {
            var root = new GameObject("D04Line_" + zone);
            root.transform.SetParent(_floorRoot, false);
            root.transform.localPosition = new Vector3(pos.x, pos.y, 0.04f);
            int zi = (string.IsNullOrEmpty(zone) || zone.Length < 2) ? 0 : Mathf.Max(0, zone[1] - '1');
            root.transform.localRotation = Quaternion.Euler(0f, 0f, (zi * 37f) % 180f - 60f);
            var lineGo = new GameObject("Line");
            lineGo.transform.SetParent(root.transform, false);
            lineGo.transform.localScale = new Vector3(1.4f / 2.56f, 0.16f / 0.64f, 1f);
            var lsr = lineGo.AddComponent<SpriteRenderer>();
            lsr.sprite = _lineSprite;
            lsr.sortingOrder = 21;
            lsr.color = new Color(0.78f, 0.95f, 1f, 1f);

            var budGo = new GameObject("Bud");
            budGo.transform.SetParent(root.transform, false);
            budGo.transform.localPosition = Vector3.zero;
            budGo.transform.localScale = new Vector3(0.22f / 0.64f, 0.22f / 0.64f, 1f);
            var bsr = budGo.AddComponent<SpriteRenderer>();
            bsr.sprite = _budSprite;
            bsr.sortingOrder = 23;
            bsr.color = new Color(1f, 0.82f, 0.86f, 0.95f);
            return new LineFx { Root = root, Line = lsr, Bud = bsr, Start = now };
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            var now = Time.time;
            var recent = 0;
            var dead = new List<string>();
            foreach (var kv in _lines)
            {
                var fx = kv.Value;
                if (fx.Root == null) { dead.Add(kv.Key); continue; }
                var age = now - fx.Start;
                if (age > LineLife) { Destroy(fx.Root); dead.Add(kv.Key); continue; }
                recent++;
                var fade = 1f - age / LineLife;
                var lc = fx.Line.color; lc.a = 0.35f + 0.65f * fade; fx.Line.color = lc;
                // 花苞顺水线升起至 400mm（2s 内升起，随水线合拢淡出）
                var k = Mathf.Clamp01(age / 2f);
                var ease = 1f - Mathf.Pow(1f - k, 2f);
                var bp = fx.Bud.transform.localPosition;
                bp.y = ease * BudHeight;
                fx.Bud.transform.localPosition = bp;
                var bc = fx.Bud.color; bc.a = 0.95f * fade; fx.Bud.color = bc;
            }
            for (int i = 0; i < dead.Count; i++) _lines.Remove(dead[i]);
            if (recent >= 9 && now - _lastAll > 5f)
            {
                _lastAll = now;
                _allGlowUntil = now + 4f;
                Log("九块同踩：江面完整、象身光粒全亮");
            }
            if (_muralMat != null)
            {
                var glow = now < _allGlowUntil ? 1f : 0f;
                _muralMat.color = Color.Lerp(new Color(1f, 1f, 1f, 0.95f), new Color(1.35f, 1.35f, 1.2f, 1f), glow);
            }
        }

        // ---------- 程序化纹理 ----------

        static Texture2D MakeMuralTexture()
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
                    Color c = Color.Lerp(new Color(0.70f, 0.82f, 0.82f), new Color(0.42f, 0.62f, 0.66f), v);
                    var h1 = 0.50f + 0.10f * Mathf.Sin(u * 9f + 0.7f) + 0.05f * Mathf.Sin(u * 23f);
                    var h2 = 0.34f + 0.08f * Mathf.Sin(u * 7f + 2.2f) + 0.04f * Mathf.Sin(u * 19f + 1f);
                    if (v < h1) c = Color.Lerp(c, new Color(0.52f, 0.68f, 0.66f), 0.8f);
                    if (v < h2) c = Color.Lerp(c, new Color(0.32f, 0.52f, 0.52f), 0.88f);
                    if (v < 0.14f) c = Color.Lerp(c, new Color(0.24f, 0.44f, 0.50f), 0.9f);
                    tex.SetPixel(x, y, c);
                }
            }
            // 象鼻山壁画（左侧墙角，圆+鼻形）
            var ink = new Color(0.16f, 0.28f, 0.30f, 0.95f);
            void Dot(int cx, int cy, int r, Color col)
            {
                for (int yy = cy - r; yy <= cy + r; yy++)
                    for (int xx = cx - r; xx <= cx + r; xx++)
                        if (xx >= 0 && yy >= 0 && xx < W && yy < H && (xx - cx) * (xx - cx) + (yy - cy) * (yy - cy) <= r * r)
                            tex.SetPixel(xx, yy, col);
            }
            Dot(120, 112, 52, ink);
            Dot(84, 98, 34, ink);
            Dot(58, 78, 16, ink);
            Dot(44, 50, 11, ink);
            Dot(38, 26, 8, ink);
            Dot(104, 92, 24, new Color(0.36f, 0.48f, 0.48f, 0.95f));
            tex.Apply();
            return tex;
        }

        static Texture2D MakeWaterTexture()
        {
            const int W = 1024, H = 630;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    var u = x / (float)W; var v = y / (float)H;
                    var ripple = 0.5f + 0.5f * Mathf.Sin(u * 36f + Mathf.Sin(v * 15f) * 3f + v * 20f);
                    Color c = Color.Lerp(new Color(0.08f, 0.26f, 0.34f), new Color(0.14f, 0.38f, 0.44f), v);
                    c = Color.Lerp(c, new Color(0.40f, 0.62f, 0.66f), Mathf.Clamp01(ripple - 0.76f) * 1.1f);
                    if ((x % (W / 3) < 2) || (y % (H / 3) < 2)) c = Color.Lerp(c, new Color(0.04f, 0.14f, 0.18f), 0.5f);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeLineTexture()
        {
            const int W = 256, H = 64;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    var u = x / (float)(W - 1);
                    var v = Mathf.Abs((y - H * 0.5f) / (H * 0.5f));
                    var endFade = Mathf.Clamp01(Mathf.Min(u, 1f - u) * 8f);
                    var a = Mathf.Clamp01((1f - v) * 2.2f) * endFade;
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeBudTexture()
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
                    var d = Mathf.Sqrt(dx * dx + dy * dy * 1.3f);
                    var a = Mathf.Clamp01((0.70f - d) * 10f);
                    var c = Color.Lerp(new Color(1f, 0.95f, 0.80f, 1f), new Color(0.98f, 0.72f, 0.78f, 1f), Mathf.Clamp01(d));
                    c.a = a;
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }
    }
}
