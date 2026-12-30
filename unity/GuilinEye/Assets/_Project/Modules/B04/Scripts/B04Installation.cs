using System;
using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;

namespace GuilinEye.Modules.B04
{
    /// <summary>B-04 诗词飞花：底图为「江岸·收束」程序化长卷（石板路/江面/檐影，纹理无缝横移）。
    /// 二期落字：答对关键字以世界文字缓落定格，30s 风化淡出，残影上限 12（最旧先退场）。</summary>
    public sealed class B04Installation : ModuleKit
    {
        sealed class Drop
        {
            public TextMesh Tm;
            public float BornAt, RestY;
        }

        IDisposable _sub;
        readonly List<string> _residual = new List<string>();
        readonly List<Drop> _drops = new List<Drop>();
        Material _scrollMat;
        string _lastChar;

        protected override void OnConfigured()
        {
            base.OnConfigured();
            _sub = VenueBus.Subscribe("b04.dropChar", e =>
            {
                var payload = e.payload as string;
                if (string.IsNullOrEmpty(payload)) return;
                _lastChar = payload;
                SpawnDrop(payload);
                _residual.Add(payload);
                while (_residual.Count > 12) _residual.RemoveAt(0);
                Log("落字「" + payload + "」，30s 风化；残影 " + _drops.Count + "/12");
            });
        }

        protected override void BuildModule()
        {
            var wallR = AddLayer("诗壁", new Color(0.36f, 0.35f, 0.28f), 1, 0.9f);
            var dropR = AddLayer("落字", new Color(0.98f, 0.93f, 0.78f), 2, 0.10f);
            if (dropR != null) dropR.enabled = false; // 落字改世界文字，不用占位面
            if (wallR != null)
            {
                _scrollMat = wallR.material;
                var tex = MakeRiverbankTexture();
                tex.wrapMode = TextureWrapMode.Repeat;
                _scrollMat.mainTexture = tex;
                _scrollMat.color = Color.white;
            }
        }

        void SpawnDrop(string text)
        {
            if (_drops.Count >= 12)
            {
                var old = _drops[0];
                _drops.RemoveAt(0);
                if (old.Tm != null) Destroy(old.Tm.gameObject);
            }
            var x = UnityEngine.Random.Range(2.45f, 4.75f);
            var restY = UnityEngine.Random.Range(1.25f, 2.0f);
            var go = new GameObject("B04Drop");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(x, 2.75f, 0.06f);
            var tm = go.AddComponent<TextMesh>();
            tm.text = text;
            tm.fontSize = 96;
            tm.characterSize = text.Length > 1 ? 0.055f / text.Length : 0.055f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = new Color(0.10f, 0.10f, 0.10f, 0f);
            go.GetComponent<Renderer>().sortingOrder = 68;
            _drops.Add(new Drop { Tm = tm, BornAt = Time.time, RestY = restY });
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            if (_scrollMat != null && _scrollMat.mainTexture != null)
            {
                var off = _scrollMat.mainTextureOffset;
                off.x = (showSeconds * 0.004f) % 1f;
                _scrollMat.mainTextureOffset = off;
            }
            for (int i = _drops.Count - 1; i >= 0; i--)
            {
                var d = _drops[i];
                if (d.Tm == null) { _drops.RemoveAt(i); continue; }
                var age = Time.time - d.BornAt;
                if (age >= 30f)
                {
                    Destroy(d.Tm.gameObject);
                    _drops.RemoveAt(i);
                    if (_residual.Count > 0) _residual.RemoveAt(0);
                    continue;
                }
                var k = Mathf.Clamp01(age / 1.4f);
                var ease = 1f - Mathf.Pow(1f - k, 3f);
                var p = d.Tm.transform.localPosition;
                p.y = Mathf.Lerp(2.75f, d.RestY, ease);
                d.Tm.transform.localPosition = p;
                var a = age < 0.3f ? age / 0.3f : age > 25f ? (30f - age) / 5f : 1f;
                var c = d.Tm.color;
                c.a = Mathf.Clamp01(a) * 0.95f;
                d.Tm.color = c;
            }
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            SetLayer("诗壁", true, 0.95f);
            if (_scrollMat != null) _scrollMat.color = new Color(1f, 1f, 1f, 0.95f); // SetLayer 会回写占位色，恢复白色让纹理原色呈现
        }

        protected override void OnDestroy()
        {
            if (_sub != null) _sub.Dispose();
            base.OnDestroy();
        }

        // 江岸·收束长卷（1024x512，无缝横移）：晨空渐变 + 远近山脊 + 江面反光 +
        // 石板路条带 + 周期性檐影与暖灯。正式素材到位后替换本函数返回纹理。
        static Texture2D MakeRiverbankTexture()
        {
            const int W = 1024, H = 512;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Repeat;
            var px = new Color32[W * H];

            float Ridge(int layer, int x)
            {
                // 整数周期正弦 => 横向无缝
                var s = layer * 3.7f + 1.3f;
                var n = 0.55f * Mathf.Sin(x * 2f * Mathf.PI * 2f / W + s)
                    + 0.30f * Mathf.Sin(x * 2f * Mathf.PI * 5f / W + s * 1.7f)
                    + 0.15f * Mathf.Sin(x * 2f * Mathf.PI * 11f / W + s * 2.3f);
                var bases = new[] { 0.36f, 0.50f, 0.64f };
                var amps = new[] { 0.05f, 0.08f, 0.11f };
                return Mathf.Clamp01(bases[layer] + n * amps[layer] * 2f);
            }
            void Blend(int x, int y, Color c)
            {
                x = ((x % W) + W) % W;
                if (y < 0 || y >= H) return;
                var i = y * W + x;
                var dst = px[i];
                var a = c.a;
                px[i] = new Color32(
                    (byte)((c.r * a + dst.r / 255f * (1f - a)) * 255f),
                    (byte)((c.g * a + dst.g / 255f * (1f - a)) * 255f),
                    (byte)((c.b * a + dst.b / 255f * (1f - a)) * 255f),
                    255);
            }
            void Rect(int x0, int y0, int x1, int y1, Color c)
            {
                for (int yy = y0; yy < y1; yy++) for (int xx = x0; xx < x1; xx++) Blend(xx, yy, c);
            }
            void Disc(int cx, int cy, int r, Color c)
            {
                for (int yy = cy - r; yy <= cy + r; yy++)
                    for (int xx = cx - r; xx <= cx + r; xx++)
                    {
                        var dx = xx - cx; var dy = yy - cy;
                        if (dx * dx + dy * dy <= r * r) Blend(xx, yy, c);
                    }
            }
            void Tri(int x0, int y0, int x1, int y1, int x2, int y2, Color c)
            {
                var minx = Mathf.Min(x0, Mathf.Min(x1, x2)); var maxx = Mathf.Max(x0, Mathf.Max(x1, x2));
                var miny = Mathf.Min(y0, Mathf.Min(y1, y2)); var maxy = Mathf.Max(y0, Mathf.Max(y1, y2));
                float Sign(int ax, int ay, int bx, int by, int px2, int py2) => (ax - px2) * (by - py2) - (bx - px2) * (ay - py2);
                for (int yy = miny; yy <= maxy; yy++)
                    for (int xx = minx; xx <= maxx; xx++)
                    {
                        var d1 = Sign(xx, yy, x0, y0, x1, y1);
                        var d2 = Sign(xx, yy, x1, y1, x2, y2);
                        var d3 = Sign(xx, yy, x2, y2, x0, y0);
                        var neg = d1 < 0 || d2 < 0 || d3 < 0;
                        var pos = d1 > 0 || d2 > 0 || d3 > 0;
                        if (!(neg && pos)) Blend(xx, yy, c);
                    }
            }

            var skyTop = new Color(0.52f, 0.66f, 0.76f);
            var skyBot = new Color(0.84f, 0.85f, 0.78f);
            var cFar = new Color(0.48f, 0.64f, 0.68f);
            var cMid = new Color(0.29f, 0.48f, 0.50f);
            var cNear = new Color(0.17f, 0.32f, 0.34f);
            var cWater = new Color(0.34f, 0.56f, 0.58f);
            var cBank = new Color(0.45f, 0.41f, 0.33f);
            var mist = new Color(0.93f, 0.95f, 0.94f);

            for (int y = 0; y < H; y++)
            {
                var v = y / (float)(H - 1);
                for (int x = 0; x < W; x++)
                {
                    var h0 = Ridge(0, x);
                    var h1 = Ridge(1, x);
                    var h2 = Ridge(2, x);
                    Color c;
                    if (v >= h0) c = Color.Lerp(skyBot, skyTop, Mathf.Clamp01((v - h0) / Mathf.Max(0.05f, 1f - h0)));
                    else if (v >= h1) c = cFar;
                    else if (v >= h2) c = cMid;
                    else c = v < 0.26f ? cWater : cNear;
                    if (v >= 0.26f && v < 0.33f) c = Color.Lerp(c, cBank, 0.85f);
                    foreach (var hh in new[] { h0, h1 })
                    {
                        var d = (v - hh) * 9f;
                        c = Color.Lerp(c, mist, Mathf.Exp(-d * d) * 0.35f);
                    }
                    if (v < 0.26f)
                    {
                        var streak = 0.5f + 0.5f * Mathf.Sin(x * 2f * Mathf.PI * 23f / W + Mathf.Sin(y * 0.7f) * 2f);
                        if (streak > 0.90f) c = Color.Lerp(c, skyBot, 0.28f);
                    }
                    if (v < 0.08f)
                    {
                        // 石板路：周期竖缝 + 横缝
                        if (x % 64 < 3 || y % 42 < 2) c = Color.Lerp(c, new Color(0.16f, 0.15f, 0.12f), 0.55f);
                    }
                    px[y * W + x] = new Color32((byte)(c.r * 255f), (byte)(c.g * 255f), (byte)(c.b * 255f), 255);
                }
            }

            // 檐影（顶部周期屋檐剪影）+ 暖灯点
            var roof = new Color(0.30f, 0.34f, 0.36f, 1f);
            for (int i = 0; i < 4; i++)
            {
                var x0 = i * 256 - 30;
                Tri(x0, 468, x0 + 286, 468, x0 + 128, 512, roof);
                Rect(x0 + 18, 448, x0 + 238, 470, roof);
            }
            var lamp = new Color(1f, 0.78f, 0.42f, 0.95f);
            for (int i = 0; i < 4; i++) Disc(i * 256 + 128, 418, 7, lamp);

            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }
    }
}
