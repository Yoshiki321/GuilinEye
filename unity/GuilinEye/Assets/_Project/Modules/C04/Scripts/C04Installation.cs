using System;
using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;

namespace GuilinEye.Modules.C04
{
    /// <summary>C-04 千人共绘（二期，业主确认 2026-12-19）：东墙主体层（0.9—3.0m，5800×2100）；每 30 分钟
    /// 前 12 分钟窗口接管主体层（其余时段回落祈愿），18 格（6×3，每格 800×600mm）显示程序化画作小样
    /// +昵称落款（真画作后接）；每 5 分钟收拢 8 秒并轮换 18 格；每日 500 幅上限（超出仅日志不投墙）。</summary>
    public sealed class C04Installation : ModuleKit
    {
        const int Cols = 6, Rows = 3, Cells = 18;
        const float GridX0 = 0.5f, GridY0 = 1.05f;
        const float CellW = 0.8f, CellH = 0.6f;
        const float CollapseEvery = 300f, CollapseDur = 8f;
        const float WindowPeriod = 1800f, WindowOpen = 720f;

        IDisposable _sub;
        int _works;
        bool _window;
        bool _initialized;
        float _winAlpha;
        int _lastBucket = -1;
        float _collapseStart = -99f;

        Material _bgMat;

        sealed class Cell
        {
            public GameObject Go;
            public SpriteRenderer Art;
            public TextMesh Name;
            public Vector3 Home;
            public Texture2D Tex;
            public string Nick;
            public float LandAt = -10f;
            public bool Filled;
            public float BaseScale;
        }
        readonly Cell[] _cells = new Cell[Cells];
        static readonly string[] Nicknames = { "小象", "阿桂", "漓江客", "水月", "山风", "竹影", "烟雨", "晴岚", "象鼻山", "清风" };

        protected override void OnConfigured()
        {
            base.OnConfigured();
            _sub = VenueBus.Subscribe("c04.work", e =>
            {
                _works++;
                if (_works > 500) { Log("超出每日 500 幅，仅存本地不投墙"); return; }
                var id = e != null && e.payload is string s && s.Length > 0 ? s : ("w" + _works);
                int slot = (_works - 1) % Cells;
                var c = _cells[slot];
                if (c == null) return;
                if (c.Tex != null) Destroy(c.Tex);
                int seed = Mathf.Abs(id.GetHashCode()) + _works * 37;
                c.Tex = MakeArtworkTexture(seed, seed % 4);
                c.Art.sprite = Sprite.Create(c.Tex, new Rect(0, 0, c.Tex.width, c.Tex.height), new Vector2(0.5f, 0.5f), 100f);
                c.Art.enabled = true;
                c.Filled = true;
                c.LandAt = Time.time;
                c.Nick = Nicknames[seed % Nicknames.Length] + (10 + seed % 89);
                c.Name.text = c.Nick;
                Log("画作入第 " + (slot + 1) + " 格，落款「" + c.Nick + "」浮出；累计 " + _works + "/500");
            });
        }

        protected override void BuildModule()
        {
            var bgR = AddLayer("长卷", new Color(0.45f, 0.37f, 0.28f), 1, 0.9f);
            var cellR = AddLayer("画格", new Color(0.90f, 0.73f, 0.53f), 2, 0.15f);
            if (cellR != null) cellR.enabled = false;
            if (bgR != null)
            {
                _bgMat = bgR.material;
                _bgMat.mainTexture = MakeScrollBgTexture();
                _bgMat.color = new Color(1f, 1f, 1f, 0f);
                var motion = bgR.GetComponent<LayerMotion>();
                if (motion != null) motion.enabled = false;
            }
            BuildCells();
            if (Marker != null) Marker.Set(VenueStatus.Simulated);
        }

        void BuildCells()
        {
            for (int i = 0; i < Cells; i++)
            {
                int col = i % Cols;
                int row = i / Cols;
                var home = new Vector3(GridX0 + col * CellW + CellW * 0.5f, GridY0 + row * CellH + CellH * 0.5f, 0.04f + i * 0.0008f);
                var go = new GameObject("C04Cell_" + i);
                go.transform.SetParent(transform, false);
                go.transform.localPosition = home;
                var k = (CellW - 0.04f) / 3.2f; // 画作纹理 320x240 @100ppu -> 3.2x2.4m
                go.transform.localScale = new Vector3(k, k, 1f);
                var art = go.AddComponent<SpriteRenderer>();
                art.sortingOrder = 60;
                art.color = new Color(1f, 1f, 1f, 0f);
                art.enabled = false;

                var nGo = new GameObject("Name");
                nGo.transform.SetParent(go.transform, false);
                nGo.transform.localPosition = new Vector3(0f, -0.82f, -0.02f);
                nGo.transform.localScale = new Vector3(1f / k, 1f / k, 1f);
                var nm = nGo.AddComponent<TextMesh>();
                nm.fontSize = 56;
                nm.characterSize = 0.021f;
                nm.anchor = TextAnchor.MiddleCenter;
                nm.alignment = TextAlignment.Center;
                nm.color = new Color(0.95f, 0.90f, 0.78f, 0f);
                nGo.GetComponent<Renderer>().sortingOrder = 62;

                _cells[i] = new Cell { Go = go, Art = art, Name = nm, Home = home, BaseScale = k };
            }
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            var now = Time.time;
            var t = showSeconds % WindowPeriod;
            var open = t < WindowOpen;
            if (!_initialized)
            {
                _initialized = true;
                _window = open;
                _winAlpha = open ? 1f : 0f;
            }
            if (open != _window)
            {
                _window = open;
                Log(open ? "窗口开始：长卷格子接管主体层" : "窗口结束：回落祈愿，河灯回升");
            }
            _winAlpha = Mathf.MoveTowards(_winAlpha, _window ? 1f : 0f, deltaSeconds * 1.2f);

            // 每 5 分钟收拢 8s + 轮换
            int bucket = Mathf.FloorToInt(showSeconds / CollapseEvery);
            if (_lastBucket < 0) _lastBucket = bucket;
            else if (bucket != _lastBucket)
            {
                _lastBucket = bucket;
                _collapseStart = now;
                RotateWorks();
                Log("收拢 8s：长卷 18 格向中心收拢并轮换");
            }
            float c = 0f;
            if (now - _collapseStart < CollapseDur)
            {
                var kk = (now - _collapseStart) / CollapseDur;
                c = Mathf.Sin(kk * Mathf.PI);
            }

            if (_bgMat != null) _bgMat.color = new Color(1f, 1f, 1f, _winAlpha * 0.95f);
            var center = new Vector3(GridX0 + Cells / Cols * CellW * 0.5f, GridY0 + Rows * CellH * 0.5f, 0.05f);
            for (int i = 0; i < Cells; i++)
            {
                var cell = _cells[i];
                if (cell == null) continue;
                var pos = Vector3.Lerp(cell.Home, center, c * 0.82f);
                cell.Go.transform.localPosition = pos;
                var sc = cell.BaseScale * Mathf.Lerp(1f, 0.55f, c);
                cell.Go.transform.localScale = new Vector3(sc, sc, 1f);
                float artA = _winAlpha;
                if (cell.Filled)
                {
                    // 落幅：新画淡入 0.6s，落款上浮 1.2s
                    var age = now - cell.LandAt;
                    artA *= Mathf.Clamp01(age / 0.6f);
                    var nameK = Mathf.Clamp01((age - 0.5f) / 1.2f);
                    var ease = 1f - Mathf.Pow(1f - nameK, 2f);
                    var np = cell.Name.transform.localPosition;
                    np.y = Mathf.Lerp(-1.15f, -0.82f, ease);
                    cell.Name.transform.localPosition = np;
                    var nc = cell.Name.color;
                    nc.a = _winAlpha * nameK;
                    cell.Name.color = nc;
                }
                else
                {
                    var nc = cell.Name.color; nc.a = 0f; cell.Name.color = nc;
                }
                cell.Art.enabled = cell.Filled && artA > 0.01f;
                cell.Art.color = new Color(1f, 1f, 1f, artA);
            }
        }

        void RotateWorks()
        {
            // 把 18 格内容循环右移一格，实现收拢后的轮换
            var last = _cells[Cells - 1];
            var lastTex = last.Tex; var lastNick = last.Nick; var lastFilled = last.Filled; var lastLand = last.LandAt;
            for (int i = Cells - 1; i > 0; i--)
            {
                CopyVisual(_cells[i], _cells[i - 1]);
            }
            last.Tex = lastTex; last.Nick = lastNick; last.Filled = lastFilled; last.LandAt = lastLand;
            ApplyVisual(last);
        }

        void CopyVisual(Cell dst, Cell src)
        {
            dst.Tex = src.Tex; dst.Nick = src.Nick; dst.Filled = src.Filled; dst.LandAt = src.LandAt;
            ApplyVisual(dst);
        }

        void ApplyVisual(Cell c)
        {
            if (c.Filled && c.Tex != null)
            {
                c.Art.sprite = Sprite.Create(c.Tex, new Rect(0, 0, c.Tex.width, c.Tex.height), new Vector2(0.5f, 0.5f), 100f);
                c.Art.enabled = true;
                c.Name.text = c.Nick;
                c.LandAt = Time.time - 10f; // 轮换后直接显示不重播落幅
            }
            else
            {
                c.Art.enabled = false;
                c.Name.text = "";
            }
        }

        protected override void OnDestroy()
        {
            if (_sub != null) _sub.Dispose();
            base.OnDestroy();
        }

        // ---------- 程序化纹理 ----------

        static Texture2D MakeScrollBgTexture()
        {
            const int W = 1024, H = 384;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            for (int y = 0; y < H; y++)
            {
                var v = y / (float)(H - 1);
                for (int x = 0; x < W; x++)
                {
                    var u = x / (float)(W - 1);
                    Color c = Color.Lerp(new Color(0.78f, 0.74f, 0.62f), new Color(0.86f, 0.82f, 0.70f), v);
                    c = Color.Lerp(c, new Color(0.72f, 0.68f, 0.56f), Mathf.Sin(u * 31f + v * 9f) * 0.05f + 0.05f);
                    // 底部水线带 0—600mm 不切换（本层从 0.9m 起，仅作装饰底线）
                    if (v < 0.06f) c = Color.Lerp(c, new Color(0.30f, 0.48f, 0.52f), (0.06f - v) * 12f);
                    tex.SetPixel(x, y, c);
                }
            }
            // 18 格描边（世界坐标 x 0.5..5.3, y 1.05..2.85 → uv）
            void Line(int x0, int y0, int x1, int y1, Color c)
            {
                for (int y = Mathf.Min(y0, y1); y <= Mathf.Max(y0, y1); y++)
                    for (int x = Mathf.Min(x0, x1); x <= Mathf.Max(x0, x1); x++)
                        if (x >= 0 && y >= 0 && x < W && y < H) tex.SetPixel(x, y, c);
            }
            var edge = new Color(0.34f, 0.29f, 0.22f, 1f);
            for (int i = 0; i < Cells; i++)
            {
                int col = i % Cols, row = i / Cols;
                float wx0 = GridX0 + col * CellW, wx1 = wx0 + CellW;
                float wy0 = GridY0 + row * CellH, wy1 = wy0 + CellH;
                int px0 = Mathf.RoundToInt((wx0 / 5.8f) * W); int px1 = Mathf.RoundToInt((wx1 / 5.8f) * W);
                int py0 = Mathf.RoundToInt(((wy0 - 0.9f) / 2.1f) * H); int py1 = Mathf.RoundToInt(((wy1 - 0.9f) / 2.1f) * H);
                Line(px0, py0, px1, py0, edge); Line(px0, py1, px1, py1, edge);
                Line(px0, py0, px0, py1, edge); Line(px1, py0, px1, py1, edge);
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeArtworkTexture(int seed, int paper)
        {
            const int W = 320, H = 240;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            var rng = new System.Random(seed);
            Color bg;
            switch (paper)
            {
                case 0: bg = new Color(0.62f, 0.78f, 0.78f); break; // 水月洞
                case 1: bg = new Color(0.88f, 0.83f, 0.68f); break; // 卷轴
                case 2: bg = new Color(0.78f, 0.80f, 0.80f); break; // 小象
                default: bg = new Color(0.94f, 0.93f, 0.87f); break;
            }
            var px = new Color32[W * H];
            for (int i = 0; i < px.Length; i++)
            {
                var n = (float)(rng.NextDouble() * 0.06 - 0.03);
                px[i] = new Color32((byte)(Mathf.Clamp01(bg.r + n) * 255), (byte)(Mathf.Clamp01(bg.g + n) * 255), (byte)(Mathf.Clamp01(bg.b + n) * 255), 255);
            }
            void Dot(int cx, int cy, int r, Color c)
            {
                for (int yy = cy - r; yy <= cy + r; yy++)
                    for (int xx = cx - r; xx <= cx + r; xx++)
                    {
                        if (xx < 2 || yy < 2 || xx >= W - 2 || yy >= H - 2) continue;
                        if ((xx - cx) * (xx - cx) + (yy - cy) * (yy - cy) <= r * r)
                        {
                            var i = yy * W + xx; var a = c.a;
                            px[i] = new Color32((byte)((c.r * a + px[i].r / 255f * (1 - a)) * 255), (byte)((c.g * a + px[i].g / 255f * (1 - a)) * 255), (byte)((c.b * a + px[i].b / 255f * (1 - a)) * 255), 255);
                        }
                    }
            }
            // 随机笔触（3-5 条）
            var palette = new[] { new Color(0.10f, 0.13f, 0.12f, 0.85f), new Color(0.20f, 0.42f, 0.45f, 0.8f), new Color(0.70f, 0.26f, 0.20f, 0.8f), new Color(0.45f, 0.34f, 0.18f, 0.8f) };
            int strokes = 3 + rng.Next(3);
            for (int s = 0; s < strokes; s++)
            {
                float sx = 40 + (float)rng.NextDouble() * (W - 80);
                float sy = 40 + (float)rng.NextDouble() * (H - 80);
                float ang = (float)(rng.NextDouble() * Math.PI * 2);
                int len = 30 + rng.Next(70);
                int thick = 5 + rng.Next(8);
                var col = palette[rng.Next(palette.Length)];
                for (int d = 0; d < len; d++)
                {
                    float ang2 = ang + Mathf.Sin(d * 0.08f) * 0.7f;
                    int cx = (int)(sx + Mathf.Cos(ang2) * d);
                    int cy = (int)(sy + Mathf.Sin(ang2) * d);
                    int r = Mathf.Max(1, thick - d * thick / (len * 2));
                    Dot(cx, cy, r, col);
                }
            }
            // 画纸母题
            if (paper == 0)
            {
                // 水月洞拱
                for (int a = 190; a <= 350; a += 2)
                {
                    var rad = a * Mathf.Deg2Rad;
                    Dot((int)(160 + Mathf.Cos(rad) * 64), (int)(70 + Mathf.Sin(rad) * 64), 5, new Color(0.16f, 0.24f, 0.26f, 0.85f));
                }
            }
            else if (paper == 2)
            {
                // 小象剪影
                Dot(150, 105, 26, new Color(0.42f, 0.46f, 0.48f, 0.85f));
                Dot(176, 116, 14, new Color(0.42f, 0.46f, 0.48f, 0.85f));
                Dot(140, 84, 22, new Color(0.42f, 0.46f, 0.48f, 0.85f));
            }
            // 落款红印
            for (int yy = 14; yy < 30; yy++)
                for (int xx = W - 34; xx < W - 16; xx++)
                    if (yy == 14 || yy == 29 || xx == W - 34 || xx == W - 17 || (xx + yy) % 7 == 0)
                        px[yy * W + xx] = new Color32(168, 58, 46, 255);
            // 细框
            for (int x = 0; x < W; x++) { px[x] = new Color32(60, 50, 38, 255); px[(H - 1) * W + x] = new Color32(60, 50, 38, 255); }
            for (int y = 0; y < H; y++) { px[y * W] = new Color32(60, 50, 38, 255); px[y * W + W - 1] = new Color32(60, 50, 38, 255); }
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }
    }
}
