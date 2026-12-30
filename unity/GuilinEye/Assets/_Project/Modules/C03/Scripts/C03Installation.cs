using System;
using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;

namespace GuilinEye.Modules.C03
{
    /// <summary>C-03 祈愿河灯（业主确认 2026-12-19）：程序化三层画面——上层活字壁（2.2—3.0m 石壁凿刻字，
    /// 停 30s 风化为淡痕）、中层江面（0.9—2.2m）、下层码头（0.6—0.9m；0—0.6m 为安全带不放元素）。
    /// 40s 四步中放灯：河灯精灵自码头升起（20—28s）后顺江漂流；并发上限 12 盏（河灯精灵数），
    /// 第 13 人手机端排队；每 30 分钟全部河灯汇向江心成一轮“水中月”，整点齐放时升空为天灯并清空。</summary>
    public sealed class C03Installation : ModuleKit
    {
        const float Cx = 2.9f;
        const float DockY = 0.75f;
        const float MoonY = 1.0f;

        IDisposable _sub;
        IDisposable _hourlySub;
        int _active;
        int _total;
        int _lastGatherSlot = -1;

        sealed class Lantern
        {
            public GameObject Go;
            public SpriteRenderer Sr;
            public float BornAt;
            public float RiverY;
            public float Phase;
            public float DriftSpeed;
            public float BaseX;
            public int State; // 0 normal, 1 gather, 2 release
            public float StateStart;
        }
        readonly List<Lantern> _lanterns = new List<Lantern>();

        sealed class Chisel
        {
            public TextMesh Tm;
            public float BornAt;
            public Vector3 BasePos;
        }
        readonly List<Chisel> _chisels = new List<Chisel>();

        Material _wallMat;
        SpriteRenderer _moon;
        float _moonAlpha;
        float _moonTarget;
        Sprite _lanternSprite;

        protected override void OnConfigured()
        {
            base.OnConfigured();
            _sub = VenueBus.Subscribe("c03.wish", e =>
            {
                var text = e.payload as string;
                _total++;
                if (_active >= 12)
                {
                    Log("第 " + _total + " 盏排队（并发 12 已满）：" + text);
                    return;
                }
                _active++;
                SpawnLantern(text);
                SpawnChisel(text);
                Log("放灯：" + text + "；河灯自码头升起、漂向东侧，并发 " + _active + "/12");
            });
            _hourlySub = VenueBus.Subscribe("show.hourly.breathe", e => StartHourlyRelease());
        }

        protected override void BuildModule()
        {
            var wallR = AddLayer("河", new Color(0.18f, 0.34f, 0.45f), 1, 0.9f);
            var lampR = AddLayer("河灯", new Color(0.98f, 0.78f, 0.42f), 2, 0.12f);
            var moonR = AddLayer("月", new Color(0.92f, 0.90f, 0.72f), 3, 0.35f);
            if (lampR != null) lampR.enabled = false;
            if (moonR != null) moonR.enabled = false;
            if (wallR != null)
            {
                _wallMat = wallR.material;
                _wallMat.mainTexture = MakeThreeLayerTexture();
                _wallMat.color = Color.white;
                var motion = wallR.GetComponent<LayerMotion>();
                if (motion != null) motion.enabled = false;
            }
            _lanternSprite = MakeSprite(MakeLanternTexture());
            var moonGo = new GameObject("C03Moon");
            moonGo.transform.SetParent(transform, false);
            moonGo.transform.localPosition = new Vector3(Cx, MoonY, 0.08f);
            moonGo.transform.localScale = new Vector3(0.30f, 0.30f, 1f);
            _moon = moonGo.AddComponent<SpriteRenderer>();
            _moon.sprite = MakeSprite(MakeMoonTexture());
            _moon.color = new Color(0.95f, 0.95f, 0.85f, 0f);
            _moon.sortingOrder = 52;
            _moon.enabled = false;
            if (Marker != null) Marker.Set(VenueStatus.Simulated);
        }

        static Sprite MakeSprite(Texture2D tex)
        {
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        }

        void SpawnLantern(string wish)
        {
            var go = new GameObject("C03Lantern");
            go.transform.SetParent(transform, false);
            float x = UnityEngine.Random.Range(1.8f, 3.8f);
            go.transform.localPosition = new Vector3(x, DockY, 0.06f);
            var k = 0.30f / (96f / 100f);
            go.transform.localScale = new Vector3(k, k, 1f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = _lanternSprite;
            sr.sortingOrder = 55;
            sr.color = new Color(1f, 1f, 1f, 0f);
            var l = new Lantern
            {
                Go = go, Sr = sr, BornAt = Time.time, BaseX = x,
                RiverY = UnityEngine.Random.Range(1.15f, 1.75f),
                Phase = UnityEngine.Random.Range(0f, 6.28f),
                DriftSpeed = UnityEngine.Random.Range(0.04f, 0.075f)
            };
            _lanterns.Add(l);
        }

        void SpawnChisel(string wish)
        {
            if (string.IsNullOrEmpty(wish)) return;
            var ch = wish.Trim()[0].ToString();
            var go = new GameObject("C03Chisel");
            go.transform.SetParent(transform, false);
            float x = UnityEngine.Random.Range(0.7f, 5.1f);
            float y = UnityEngine.Random.Range(2.36f, 2.82f);
            go.transform.localPosition = new Vector3(x, y, 0.05f);
            var tm = go.AddComponent<TextMesh>();
            tm.text = ch;
            tm.fontSize = 72;
            tm.characterSize = 0.05f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = new Color(0.10f, 0.10f, 0.09f, 0f);
            go.GetComponent<Renderer>().sortingOrder = 58;
            _chisels.Add(new Chisel { Tm = tm, BornAt = Time.time, BasePos = go.transform.localPosition });
        }

        void RemoveLantern(Lantern l)
        {
            _lanterns.Remove(l);
            if (l.Go != null) Destroy(l.Go);
            if (_active > 0) _active--;
        }

        void StartGather()
        {
            if (_lanterns.Count == 0)
            {
                Log("集月：当前无在放河灯，水中月不显");
                return;
            }
            var now = Time.time;
            foreach (var l in _lanterns)
            {
                if (l.State == 0) { l.State = 1; l.StateStart = now; }
            }
            _moonTarget = 1f;
            Log("集月：在放 " + _lanterns.Count + " 盏河灯汇向江心，成一轮水中月");
        }

        void StartHourlyRelease()
        {
            var now = Time.time;
            if (_lanterns.Count == 0)
            {
                // 无在放河灯时也放 3 盏天灯示意齐放
                for (int i = 0; i < 3; i++)
                {
                    SpawnLantern("天灯");
                    var l = _lanterns[_lanterns.Count - 1];
                    l.Go.transform.localPosition = new Vector3(1.8f + i * 0.9f, 1.2f, 0.1f);
                    l.State = 2; l.StateStart = now;
                }
                _moonTarget = 0f;
                Log("整点齐放：3 盏天灯升空");
                if (_active > 0) _active = 0;
                return;
            }
            foreach (var l in _lanterns)
            {
                l.State = 2;
                l.StateStart = now;
            }
            _moonTarget = 0f;
            Log("整点齐放：在放 " + _lanterns.Count + " 盏升空为天灯");
            _active = 0;
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (_wallMat != null) _wallMat.color = Color.white; // 占位色不参与，保持纹理原色
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            var now = Time.time;
            // 每 30 分钟集月（按系统时钟 30 分钟槽位切换触发，便于演示/测试时用反射强制调用 StartGather）
            var dtNow = DateTime.Now;
            var slot = (dtNow.Hour * 60 + dtNow.Minute) / 30;
            if (_lastGatherSlot < 0) _lastGatherSlot = slot;
            else if (slot != _lastGatherSlot)
            {
                _lastGatherSlot = slot;
                StartGather();
            }
            // 活字壁凿刻字
            for (int i = _chisels.Count - 1; i >= 0; i--)
            {
                var c = _chisels[i];
                if (c.Tm == null) { _chisels.RemoveAt(i); continue; }
                var age = now - c.BornAt;
                if (age > 58f) { Destroy(c.Tm.gameObject); _chisels.RemoveAt(i); continue; }
                var a = age < 30f ? 0.92f : Mathf.Lerp(0.92f, 0.12f, Mathf.Clamp01((age - 30f) / 20f));
                var col = c.Tm.color; col.a = age < 0.5f ? a * (age / 0.5f) : a; c.Tm.color = col;
            }
            // 河灯状态机
            for (int i = _lanterns.Count - 1; i >= 0; i--)
            {
                var l = _lanterns[i];
                if (l.Go == null) { _lanterns.RemoveAt(i); continue; }
                var age = now - l.BornAt;
                var col = l.Sr.color;
                if (l.State == 0)
                {
                    if (age < 20f)
                    {
                        // 灯现/写愿：停在码头，微晃 + 呼吸光
                        var p = l.Go.transform.localPosition;
                        p.x = l.BaseX + Mathf.Sin(now * 0.8f + l.Phase) * 0.03f;
                        p.y = DockY + Mathf.Sin(now * 1.6f + l.Phase) * 0.012f;
                        l.Go.transform.localPosition = p;
                        col.a = Mathf.Clamp01(age / 2f) * (0.82f + 0.18f * Mathf.Sin(now * 3f + l.Phase));
                    }
                    else if (age < 28f)
                    {
                        var k = Mathf.Clamp01((age - 20f) / 8f);
                        var easy = 1f - Mathf.Pow(1f - k, 2f);
                        var p = l.Go.transform.localPosition;
                        p.y = Mathf.Lerp(DockY, l.RiverY, easy);
                        p.x = l.BaseX + Mathf.Sin(now * 1.2f + l.Phase) * 0.05f;
                        l.Go.transform.localPosition = p;
                        col.a = 1f;
                    }
                    else if (age < 95f)
                    {
                        // 顺江漂流：缓慢向下游（右）漂并随波起伏
                        var p = l.Go.transform.localPosition;
                        p.x += l.DriftSpeed * deltaSeconds;
                        if (p.x > 5.3f) p.x = 0.5f;
                        p.y = l.RiverY + Mathf.Sin(now * 1.4f + l.Phase) * 0.035f;
                        l.Go.transform.localPosition = p;
                        col.a = 1f;
                    }
                    else
                    {
                        RemoveLantern(l);
                        continue;
                    }
                }
                else if (l.State == 1)
                {
                    // 汇入水中月：2.5s 向江心月位收拢淡出
                    var k = Mathf.Clamp01((now - l.StateStart) / 2.5f);
                    var p = l.Go.transform.localPosition;
                    p.x = Mathf.Lerp(p.x, Cx, k);
                    p.y = Mathf.Lerp(p.y, MoonY, k);
                    l.Go.transform.localPosition = p;
                    var sc = Mathf.Lerp(0.30f / 0.96f, 0.12f, k);
                    l.Go.transform.localScale = new Vector3(sc, sc, 1f);
                    col.a = 1f - k;
                    if (k >= 1f) { RemoveLantern(l); continue; }
                }
                else
                {
                    // 整点齐放：升空为天灯，3.5s 内上升到顶并淡出
                    var k = Mathf.Clamp01((now - l.StateStart) / 3.5f);
                    var p = l.Go.transform.localPosition;
                    p.y = Mathf.Lerp(p.y, 3.05f, k * k);
                    p.x += Mathf.Sin(now * 1.2f + l.Phase) * 0.15f * deltaSeconds;
                    l.Go.transform.localPosition = p;
                    col.a = k < 0.55f ? 1f : Mathf.Clamp01((1f - k) / 0.45f);
                    if (k >= 1f) { RemoveLantern(l); continue; }
                }
                l.Sr.color = col;
            }
            // 水中月
            if (_moon != null)
            {
                _moonAlpha = Mathf.MoveTowards(_moonAlpha, _moonTarget, deltaSeconds * 0.7f);
                var c = _moon.color; c.a = _moonAlpha; _moon.color = c;
                _moon.enabled = _moonAlpha > 0.02f;
                var s = 0.30f * (1f + Mathf.Sin(now * 1.1f) * 0.04f);
                _moon.transform.localScale = new Vector3(s, s, 1f);
            }
        }

        protected override void OnDestroy()
        {
            if (_sub != null) _sub.Dispose();
            if (_hourlySub != null) _hourlySub.Dispose();
            base.OnDestroy();
        }

        // ---------- 程序化纹理 ----------

        // 三层画面（1024x512 映射 5.8x3.0m）：v>=0.733 活字壁、0.3..0.733 江面、0.2..0.3 码头、
        // v<0.2（0—0.6m 安全带）仅深色底不放元素。
        static Texture2D MakeThreeLayerTexture()
        {
            const int W = 1024, H = 512;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            float H1(int x, int y)
            {
                int h = (x * 374761393 + y * 668265263) ^ 0x5bf03635;
                h = (h ^ (h >> 13)) * 1274126177;
                return ((h ^ (h >> 16)) & 0xFFFF) / 65535f;
            }
            for (int y = 0; y < H; y++)
            {
                var v = y / (float)(H - 1);
                for (int x = 0; x < W; x++)
                {
                    var u = x / (float)(W - 1);
                    var n = H1(x / 4, y / 4) * 0.6f + H1(x, y) * 0.4f;
                    Color c;
                    if (v < 0.2f)
                    {
                        // 安全带：深色江底，仅微弱渐变，无元素
                        c = Color.Lerp(new Color(0.05f, 0.12f, 0.16f), new Color(0.08f, 0.16f, 0.20f), v / 0.2f);
                    }
                    else if (v < 0.3f)
                    {
                        // 码头：石阶条带 + 竹筏剪影 + 水线
                        var t = (v - 0.2f) / 0.1f;
                        c = Color.Lerp(new Color(0.36f, 0.34f, 0.28f), new Color(0.50f, 0.47f, 0.38f), t);
                        if (t < 0.25f) c = Color.Lerp(c, new Color(0.18f, 0.32f, 0.36f), (0.25f - t) * 3f);
                        if (y % 14 < 2) c = Color.Lerp(c, new Color(0.20f, 0.19f, 0.15f), 0.45f);
                        // 竹筏两根
                        if (v > 0.235f && v < 0.262f && u > 0.42f && u < 0.70f)
                            c = Color.Lerp(c, new Color(0.62f, 0.52f, 0.30f), 0.85f);
                    }
                    else if (v < 0.733f)
                    {
                        // 江面：青绿渐变 + 横向水纹
                        var t = (v - 0.3f) / 0.433f;
                        var ripple = 0.5f + 0.5f * Mathf.Sin(x * 0.045f + Mathf.Sin(y * 0.12f) * 2.5f + y * 0.08f);
                        c = Color.Lerp(new Color(0.16f, 0.38f, 0.44f), new Color(0.30f, 0.55f, 0.58f), t);
                        c = Color.Lerp(c, new Color(0.62f, 0.80f, 0.80f), Mathf.Clamp01(ripple - 0.72f) * 1.4f);
                    }
                    else
                    {
                        // 活字壁：灰石壁 + 凿刻方格纹
                        var t = (v - 0.733f) / 0.267f;
                        c = Color.Lerp(new Color(0.45f, 0.43f, 0.38f), new Color(0.56f, 0.54f, 0.48f), t);
                        c = Color.Lerp(c, new Color(0.30f, 0.29f, 0.26f), (n - 0.5f) * 0.35f);
                        var gx = x % 72; var gy = y % 64;
                        if (gx < 2 || gy < 2) c = Color.Lerp(c, new Color(0.24f, 0.23f, 0.20f), 0.55f);
                    }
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
                    var disc = Mathf.Clamp01((0.82f - d) * 10f);
                    var halo = Mathf.Clamp01((1f - d) * 1.6f) * 0.35f;
                    var c = Color.Lerp(new Color(0.98f, 0.97f, 0.86f, 1f), new Color(0.85f, 0.92f, 0.88f, 1f), Mathf.Clamp01(d));
                    c.a = Mathf.Clamp01(disc + halo);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeLanternTexture()
        {
            const int W = 96, H = 96;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            var clear = new Color(0f, 0f, 0f, 0f);
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    var dx = (x - W * 0.5f) / (W * 0.5f);
                    var dy = (y - H * 0.42f) / (H * 0.42f);
                    // 莲花灯：上尖下圆的水滴形纸灯
                    var body = dy > -0.15f ? (dx * dx * 1.4f + (dy - 0.1f) * (dy - 0.1f)) : (dx * dx * 2.2f + (dy + 0.25f) * (dy + 0.25f) * 1.2f);
                    Color c;
                    if (body < 0.62f)
                    {
                        var glow = Mathf.Clamp01(1f - body / 0.62f);
                        c = Color.Lerp(new Color(1f, 0.62f, 0.26f, 1f), new Color(1f, 0.95f, 0.72f, 1f), glow);
                        c.a = Mathf.Clamp01((0.62f - body) * 14f);
                    }
                    else if (body < 0.8f)
                    {
                        c = new Color(1f, 0.75f, 0.40f, Mathf.Clamp01((0.8f - body) * 5f) * 0.45f);
                    }
                    else c = clear;
                    // 底座小红边
                    if (y < 14 && Mathf.Abs(dx) < 0.35f && c.a > 0.1f) c = new Color(0.62f, 0.22f, 0.16f, 0.95f);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }
    }
}
