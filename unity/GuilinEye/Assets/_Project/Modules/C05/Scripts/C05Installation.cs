using System;
using UnityEngine;
using GuilinEye.Core;

namespace GuilinEye.Modules.C05
{
    /// <summary>C-05 文创取件（二期，业主确认 2026-12-19）：两块常驻画面（程序化小样）——
    /// 纹样凸版区 1200×900（2.3—3.5m × 1.8—2.7m，四类纹样 2×2 阵列：团扇纹/石刻题眼字/灵象/江纹）；
    /// 印章位 900×900（4.9—5.8m × 0—0.9m）三态常驻：待选（扫码提示）/ 确认（选中纹样放大，石绿/朱砂）/
    /// 成印（印纹缩为印章 + 取货码停留 60s 后回待选）。c05.order 事件触发成印；不参与 C03/C04 窗口切换。</summary>
    public sealed class C05Installation : ModuleKit
    {
        const float PadX = 5.35f, PadY = 0.45f;
        const float PlateX = 2.9f, PlateY = 2.25f;
        const float StampHold = 60f;

        IDisposable _sub;
        string _lastCode;
        float _stampedUntil = -1f;
        int _pendingPattern;
        int _pendingColor;
        int _pendingSize;
        bool _hasPending;
        string _stateName = "idle";

        SpriteRenderer _padBg, _padPattern, _padQr, _plateBg;
        readonly SpriteRenderer[] _plateIcons = new SpriteRenderer[4];
        TextMesh _padTitle, _padCode, _padSub, _plateTitle;
        readonly TextMesh[] _plateLabels = new TextMesh[4];
        readonly Sprite[] _patterns = new Sprite[4];
        static readonly string[] PatternNames = { "团扇纹", "石刻题眼字", "灵象", "江纹" };
        static readonly string[] ProductNames = { "团扇", "丝巾", "明信片", "摆件" };
        static readonly string[] ColorNames = { "石绿", "朱砂" };
        static readonly string[] SizeNames = { "S", "M", "L" };

        protected override void OnConfigured()
        {
            base.OnConfigured();
            _sub = VenueBus.Subscribe("c05.order", e =>
            {
                var code = e.payload as string;
                if (string.IsNullOrEmpty(code)) code = "000000";
                _lastCode = code;
                int seed = Mathf.Abs(code.GetHashCode());
                _pendingPattern = seed % 4;
                _pendingColor = (seed / 7) % 2;
                _pendingSize = (seed / 13) % 3;
                _stampedUntil = Time.time + StampHold;
                Log("下单成功：" + PatternNames[_pendingPattern] + " · " + ColorNames[_pendingColor] + " · " + SizeNames[_pendingSize]
                    + " → 纹样缩为印章停留 60s，取货码 " + code);
            });
        }

        protected override void BuildModule()
        {
            var plateR = AddLayer("纹样", new Color(0.62f, 0.34f, 0.30f), 1, 0.9f);
            var padR = AddLayer("印章", new Color(0.96f, 0.82f, 0.55f), 2, 0.15f);
            if (plateR != null) { plateR.enabled = false; }
            if (padR != null) { padR.enabled = false; }
            for (int i = 0; i < 4; i++) _patterns[i] = MakeSprite(MakePatternTexture(i));
            BuildPlate();
            BuildPad();
            if (Marker != null) Marker.Set(VenueStatus.FieldPending);
        }

        static Sprite MakeSprite(Texture2D tex)
        {
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        }

        SpriteRenderer NewSprite(string name, Texture2D tex, Vector3 pos, float widthM, int order)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = pos;
            var worldW = tex.width / 100f;
            var k = widthM / worldW;
            go.transform.localScale = new Vector3(k, k, 1f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            sr.sortingOrder = order;
            return sr;
        }

        TextMesh NewText(string name, string text, Vector3 pos, float charSize, Color col, int order, int fontSize = 64)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = pos;
            var tm = go.AddComponent<TextMesh>();
            tm.text = text;
            tm.fontSize = fontSize;
            tm.characterSize = charSize;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = col;
            go.GetComponent<Renderer>().sortingOrder = order;
            return tm;
        }

        void BuildPlate()
        {
            _plateBg = NewSprite("C05PlateBg", MakePlateBgTexture(), new Vector3(PlateX, PlateY, 0.03f), 1.2f, 56);
            _plateTitle = NewText("C05PlateTitle", "纹样凸版 · 选一件", new Vector3(PlateX, 2.66f, 0.06f), 0.011f, new Color(0.95f, 0.90f, 0.78f, 0.95f), 62);
            for (int i = 0; i < 4; i++)
            {
                int col = i % 2, row = i / 2;
                float px = PlateX - 0.28f + col * 0.56f;
                float py = PlateY + 0.16f - row * 0.40f;
                _plateIcons[i] = NewSprite("C05PlateIcon" + i, _patterns[i].texture, new Vector3(px, py, 0.05f), 0.30f, 59);
                _plateLabels[i] = NewText("C05PlateLabel" + i, PatternNames[i], new Vector3(px, py - 0.19f, 0.06f), 0.008f, new Color(0.92f, 0.88f, 0.78f, 0.95f), 61);
            }
        }

        void BuildPad()
        {
            _padBg = NewSprite("C05PadBg", MakePadBgTexture(), new Vector3(PadX, PadY, 0.03f), 0.9f, 57);
            _padQr = NewSprite("C05PadQr", MakeQrTexture(), new Vector3(PadX, PadY - 0.02f, 0.05f), 0.42f, 60);
            _padPattern = NewSprite("C05PadPattern", _patterns[0].texture, new Vector3(PadX, PadY + 0.02f, 0.06f), 0.46f, 60);
            _padPattern.color = new Color(1, 1, 1, 0f);
            _padTitle = NewText("C05PadTitle", "扫码取一件", new Vector3(PadX, PadY + 0.35f, 0.07f), 0.012f, new Color(0.95f, 0.90f, 0.78f, 0.95f), 63);
            _padSub = NewText("C05PadSub", "团扇 · 丝巾 · 明信片 · 摆件", new Vector3(PadX, PadY - 0.36f, 0.07f), 0.0075f, new Color(0.92f, 0.87f, 0.74f, 0.9f), 63);
            _padCode = NewText("C05PadCode", "", new Vector3(PadX, PadY - 0.27f, 0.07f), 0.013f, new Color(0.98f, 0.86f, 0.52f, 1f), 64);
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment != null && segment.id == "确认")
            {
                // 确认态：演示样张轮换选一件（真实场景由 H5 提交选中款，此处按段内次数轮换 4 类）
                var show = (float)(Clock != null ? Clock.ShowSeconds : 0.0);
                _pendingPattern = Mathf.FloorToInt(show / 60f) % 4;
                _pendingColor = Mathf.FloorToInt(show / 120f) % 2;
                _pendingSize = _pendingPattern % 3;
                _hasPending = true;
                _stateName = "confirm";
                Log("确认态：选中 " + PatternNames[_pendingPattern] + " · " + ColorNames[_pendingColor] + " · " + SizeNames[_pendingSize] + "，待扫码确认");
            }
            else if (segment != null && segment.id != "确认")
            {
                if (_stateName == "confirm") _stateName = "idle";
            }
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            var now = Time.time;
            var stamped = now < _stampedUntil;
            var confirm = !stamped && (_stateName == "confirm" || (Clock != null && Clock.Current != null && Clock.Current.id == "确认" && _hasPending));
            // 待选/确认/成印 三态
            if (_padQr != null)
            {
                var want = !stamped && !confirm;
                var c = _padQr.color; c.a = Mathf.MoveTowards(c.a, want ? 0.95f : 0f, deltaSeconds * 4f); _padQr.color = c;
                _padQr.enabled = c.a > 0.02f;
            }
            if (_padPattern != null)
            {
                var want = stamped || confirm;
                var c = _padPattern.color;
                c.a = Mathf.MoveTowards(c.a, want ? 1f : 0f, deltaSeconds * 4f);
                if (stamped)
                {
                    var k = 0.46f / 2.56f * 0.62f; // 缩为印章大小
                    _padPattern.transform.localScale = new Vector3(k, k, 1f);
                    c.r = 0.95f; c.g = 0.55f; c.b = 0.38f; // 成印朱红
                }
                else
                {
                    var k = 0.46f / 2.56f;
                    _padPattern.transform.localScale = new Vector3(k, k, 1f);
                    if (_pendingColor == 1) { c.r = 0.95f; c.g = 0.62f; c.b = 0.5f; }
                    else { c.r = 0.72f; c.g = 0.95f; c.b = 0.86f; }
                }
                _padPattern.color = c;
                _padPattern.enabled = c.a > 0.02f;
                if (_padPattern.sprite != null && _patterns[_pendingPattern] != null)
                    _padPattern.sprite = _patterns[_pendingPattern];
            }
            if (_padTitle != null)
                _padTitle.text = stamped ? "成印" : confirm ? "确认纹样" : "扫码取一件";
            if (_padCode != null)
            {
                if (stamped) _padCode.text = "取货码 " + _lastCode;
                else if (confirm) _padCode.text = PatternNames[_pendingPattern] + " · " + ColorNames[_pendingColor] + " · " + SizeNames[_pendingSize];
                else _padCode.text = "";
            }
            if (_padSub != null)
                _padSub.text = stamped ? ProductNames[0] + " · 馆外打印点凭码取件" : "团扇 · 丝巾 · 明信片 · 摆件";
            // 纹样凸版区：按段/选中高亮
            for (int i = 0; i < 4; i++)
            {
                if (_plateIcons[i] != null)
                {
                    var hi = confirm && i == _pendingPattern;
                    _plateIcons[i].color = hi ? new Color(1f, 0.85f, 0.5f, 1f) : new Color(1f, 1f, 1f, 0.92f);
                }
            }
            if (_plateBg != null) _plateBg.color = new Color(1f, 1f, 1f, 0.95f);
            // 待选状态：四纹样轮播闪烁提示
            if (!stamped && !confirm && _padPattern != null && _padPattern.color.a <= 0.02f)
            {
                // 待选只显示 QR，不显示纹样
            }
        }

        protected override void OnDestroy()
        {
            if (_sub != null) _sub.Dispose();
            base.OnDestroy();
        }

        // ---------- 程序化纹理 ----------

        static Texture2D MakePadBgTexture()
        {
            const int S = 256;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    Color c = Color.Lerp(new Color(0.22f, 0.20f, 0.16f), new Color(0.30f, 0.27f, 0.21f), y / (float)S);
                    var m = Mathf.Min(Mathf.Min(x, y), Mathf.Min(S - 1 - x, S - 1 - y));
                    if (m < 6) c = new Color(0.72f, 0.60f, 0.36f);
                    else if (m < 10) c = new Color(0.42f, 0.36f, 0.24f);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeQrTexture()
        {
            const int S = 128;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Point;
            var rng = new System.Random(2026);
            var paper = new Color(0.94f, 0.92f, 0.84f);
            var dark = new Color(0.08f, 0.08f, 0.07f);
            void Block(int x0, int y0, int x1, int y1, Color c)
            {
                for (int y = Mathf.Max(0, y0); y <= Mathf.Min(S - 1, y1); y++)
                    for (int x = Mathf.Max(0, x0); x <= Mathf.Min(S - 1, x1); x++)
                        tex.SetPixel(x, y, c);
            }
            Block(0, 0, S - 1, S - 1, paper);
            // 三个定位角
            void Finder(int bx, int by)
            {
                Block(bx, by, bx + 27, by + 27, dark);
                Block(bx + 5, by + 5, bx + 22, by + 22, paper);
                Block(bx + 10, by + 10, bx + 17, by + 17, dark);
            }
            Finder(4, 4); Finder(S - 32, 4); Finder(4, S - 32);
            for (int gy = 0; gy < 9; gy++)
                for (int gx = 0; gx < 9; gx++)
                {
                    if (gx < 3 && gy < 3) continue;
                    if (gx > 5 && gy < 3) continue;
                    if (gx < 3 && gy > 5) continue;
                    if (rng.NextDouble() < 0.45) Block(36 + gx * 7, 36 + gy * 7, 40 + gx * 7, 40 + gy * 7, dark);
                }
            tex.Apply();
            return tex;
        }

        static Texture2D MakePlateBgTexture()
        {
            const int W = 512, H = 384;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    var n = Mathf.Sin(x * 0.03f + Mathf.Sin(y * 0.07f) * 2f) * 0.04f;
                    Color c = new Color(0.34f + n, 0.30f + n, 0.24f + n);
                    // 2x2 recessed cells
                    for (int i = 0; i < 4; i++)
                    {
                        int col = i % 2, row = i / 2;
                        int cx = col == 0 ? 40 : 272, cy = row == 0 ? 160 : 12;
                        if (x >= cx && x <= cx + 200 && y >= cy && y <= cy + 150)
                        {
                            var edge = x < cx + 5 || x > cx + 195 || y < cy + 5 || y > cy + 145;
                            c = edge ? new Color(0.20f, 0.18f, 0.14f) : new Color(0.46f, 0.42f, 0.34f);
                        }
                    }
                    var m = Mathf.Min(Mathf.Min(x, y), Mathf.Min(W - 1 - x, H - 1 - y));
                    if (m < 6) c = new Color(0.66f, 0.55f, 0.34f);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakePatternTexture(int idx)
        {
            const int S = 256;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < S; y++) for (int x = 0; x < S; x++) tex.SetPixel(x, y, new Color(0, 0, 0, 0));
            var ink = new Color(0.10f, 0.12f, 0.11f, 0.95f);
            var accent = new Color(0.70f, 0.26f, 0.20f, 0.9f);
            void Dot(int cx, int cy, int r, Color c)
            {
                for (int yy = cy - r; yy <= cy + r; yy++)
                    for (int xx = cx - r; xx <= cx + r; xx++)
                    {
                        if (xx < 0 || yy < 0 || xx >= S || yy >= S) continue;
                        if ((xx - cx) * (xx - cx) + (yy - cy) * (yy - cy) <= r * r) tex.SetPixel(xx, yy, c);
                    }
            }
            void Rect(int x0, int y0, int x1, int y1, Color c)
            {
                for (int yy = y0; yy <= y1; yy++) for (int xx = x0; xx <= x1; xx++)
                        if (xx >= 0 && yy >= 0 && xx < S && yy < S) tex.SetPixel(xx, yy, c);
            }
            void Ring(int cx, int cy, int r0, int r1, Color c)
            {
                for (int yy = cy - r1; yy <= cy + r1; yy++)
                    for (int xx = cx - r1; xx <= cx + r1; xx++)
                    {
                        if (xx < 0 || yy < 0 || xx >= S || yy >= S) continue;
                        var d2 = (xx - cx) * (xx - cx) + (yy - cy) * (yy - cy);
                        if (d2 >= r0 * r0 && d2 <= r1 * r1) tex.SetPixel(xx, yy, c);
                    }
            }
            switch (idx)
            {
                case 0: // 团扇纹
                    Ring(128, 128, 78, 88, ink);
                    for (int i = 0; i < 12; i++)
                    {
                        var a = i / 12f * Mathf.PI * 2f;
                        for (int d = 0; d <= 80; d += 2)
                            Dot((int)(128 + Mathf.Cos(a) * d), (int)(128 + Mathf.Sin(a) * d), 1, ink);
                    }
                    Dot(128, 128, 18, accent);
                    for (int i = 0; i < 5; i++)
                    {
                        var a = i / 5f * Mathf.PI * 2f;
                        Dot((int)(128 + Mathf.Cos(a) * 28), (int)(128 + Mathf.Sin(a) * 28), 9, new Color(0.9f, 0.55f, 0.45f, 0.9f));
                    }
                    Rect(118, 10, 138, 50, ink);
                    break;
                case 1: // 石刻题眼字（碑形 + 月字笔画意象）
                    Rect(40, 50, 216, 210, new Color(0.30f, 0.28f, 0.24f, 0.95f));
                    Rect(48, 58, 208, 202, new Color(0.55f, 0.52f, 0.45f, 0.95f));
                    // 月：左竖 + 横折钩 + 两横
                    Rect(78, 78, 90, 182, ink);
                    Rect(100, 78, 180, 90, ink);
                    Rect(168, 78, 180, 182, ink);
                    Rect(170, 164, 186, 176, ink);
                    Rect(100, 118, 168, 128, ink);
                    Rect(100, 148, 168, 158, ink);
                    break;
                case 2: // 灵象
                    Dot(128, 128, 58, ink);           // 身
                    Dot(88, 110, 34, ink);            // 头
                    Dot(58, 100, 12, ink);            // 鼻根
                    Dot(48, 78, 10, ink);
                    Dot(46, 58, 8, ink);
                    Dot(104, 110, 26, new Color(0.30f, 0.36f, 0.40f, 0.95f)); // 耳
                    Rect(92, 60, 116, 100, ink); Rect(144, 60, 168, 100, ink);
                    Dot(78, 118, 4, new Color(0.95f, 0.95f, 0.9f, 1f));
                    break;
                default: // 江纹
                    for (int row = 0; row < 5; row++)
                    {
                        int yy0 = 60 + row * 34;
                        for (int xx = 20; xx < 236; xx++)
                        {
                            var yy = yy0 + (int)(Mathf.Sin(xx * 0.06f + row * 1.3f) * 12);
                            Dot(xx, yy, 3, ink);
                        }
                    }
                    Dot(196, 196, 16, accent);
                    break;
            }
            tex.Apply();
            return tex;
        }
    }
}
