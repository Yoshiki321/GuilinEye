using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.B02
{
    /// <summary>B-02 非遗市井：4min 六段长卷；T4 五热点悬停 0.8s 弹名称牌（6s 收起），
    /// 再次悬停播 8—15s 动作特写（纹理推近），播毕回落。名称牌文案为公开资料起草，待终审。
    /// 长卷画面为程序化小样纹理，帧序列正式素材到位后替换 MakeScrollTexture 输出。</summary>
    public sealed class B02Installation : ModuleKit
    {
        static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            { "b02.hotspot.mifen", "桂林米粉制作技艺\n广西壮族自治区级非遗 · 年份待终审\n蒸汽、卤水、抓粉——一碗粉里装着桂林的清晨。" },
            { "b02.hotspot.guiju", "桂剧、彩调剧\n国家级非遗 · 年份待终审\n水袖翻飞、唱段叫好——村口戏台上的乡音。" },
            { "b02.hotspot.tuanshan", "桂林团扇制作技艺\n地方非遗代表性项目 · 级别与年份待终审\n剖竹、绘扇面——一把团扇里收着半幅山水。" },
            { "b02.hotspot.youcha", "瑶族油茶习俗\n地方非遗代表性项目 · 级别与年份待终审\n捶打、沸腾、端碗——火塘边的待客之道。" },
            { "b02.hotspot.tianqin", "壮族天琴艺术\n民族乐器代表性项目 · 级别与年份待终审\n弦振、萤火——竹林月光下，弹给山谷听。" }
        };
        static readonly Dictionary<string, float> ZoneCenterX = new Dictionary<string, float>
        {
            { "T4-MIFEN", 6.02f }, { "T4-GUIJU", 6.46f }, { "T4-TUANSHAN", 6.90f },
            { "T4-YOUCHA", 7.34f }, { "T4-TIANQIN", 7.77f }
        };
        static readonly Dictionary<string, int> SegItem = new Dictionary<string, int>
        {
            { "米粉", 0 }, { "桂剧", 1 }, { "团扇", 2 }, { "油茶", 3 }, { "天琴", 4 }, { "收束", 4 }
        };

        readonly Dictionary<string, int> _hoverCount = new Dictionary<string, int>();
        readonly Dictionary<string, float> _hoverStart = new Dictionary<string, float>();
        readonly Dictionary<string, float> _lastPoint = new Dictionary<string, float>();
        readonly HashSet<string> _triggered = new HashSet<string>();
        float _cardHideAt = -1f;
        float _cardHold = 6f;
        float _clipDur = 11f;

        Material _scrollMat;
        Texture2D[] _scrollTex;
        GameObject _cardGo;
        TextMesh _cardText;
        float _clipUntil = -1f;
        float _clipStart;
        float _clipFocusU = 0.5f;

        protected override void BuildModule()
        {
            if (GameObject.Find("Scene2Stage") != null)
            {
                var status = transform.Find("Status_" + Id);
                if (status != null) status.gameObject.SetActive(false);
                BuildNameplate();
                return;
            }
            var scrollR = AddLayer("长卷", new Color(0.42f, 0.38f, 0.26f), 1, 0.9f);
            var cardR = AddLayer("名称牌", new Color(0.96f, 0.83f, 0.52f), 2, 0.15f);
            if (cardR != null) cardR.enabled = false; // 世界名称牌取代占位层
            _scrollTex = new Texture2D[5];
            for (int i = 0; i < 5; i++) _scrollTex[i] = MakeScrollTexture(i);
            if (scrollR != null)
            {
                _scrollMat = scrollR.material;
                _scrollMat.mainTexture = _scrollTex[0];
            }
            BuildNameplate();
        }

        void BuildNameplate()
        {
            _cardGo = new GameObject("B02Nameplate");
            _cardGo.transform.SetParent(transform, false);
            _cardGo.transform.localPosition = new Vector3(6.9f, 2.05f, 0.06f);
            var bg = _cardGo.AddComponent<SpriteRenderer>();
            bg.sprite = Sprite.Create(MakeCardTexture(), new Rect(0, 0, 512, 288), new Vector2(0.5f, 0.5f), 100f);
            bg.sortingOrder = 65;
            _cardGo.transform.localScale = new Vector3(2.05f / 5.12f, 0.98f / 2.88f, 1f);
            var tGo = new GameObject("Text");
            tGo.transform.SetParent(_cardGo.transform, false);
            tGo.transform.localPosition = new Vector3(0f, 0f, 0.01f);
            tGo.transform.localScale = new Vector3(1f / 0.342f, 1f / 0.34f, 1f);
            _cardText = tGo.AddComponent<TextMesh>();
            _cardText.fontSize = 64;
            _cardText.characterSize = 0.018f;
            _cardText.lineSpacing = 1.25f;
            _cardText.anchor = TextAnchor.MiddleCenter;
            _cardText.alignment = TextAlignment.Center;
            _cardText.color = new Color(0.96f, 0.93f, 0.85f, 1f);
            _cardText.GetComponent<Renderer>().sortingOrder = 66;
            _cardGo.SetActive(false);
        }

        static Texture2D MakeCardTexture()
        {
            const int W = 512, H = 288;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    var border = x < 5 || y < 5 || x > W - 6 || y > H - 6;
                    var c = border ? new Color(0.72f, 0.62f, 0.38f, 0.92f) : new Color(0.09f, 0.10f, 0.09f, 0.88f);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            SetLayer("长卷", true, 0.75f + 0.08f * (SegmentIndex % 4));
            if (segment != null && SegItem.TryGetValue(segment.id, out var idx) && _scrollMat != null)
                _scrollMat.mainTexture = _scrollTex[idx];
        }

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            if (e == null || it == null) return;
            if (it.type != "hotspot") return;
            var zone = string.IsNullOrEmpty(e.zoneId) ? it.zone : e.zoneId;
            var tid = string.IsNullOrEmpty(e.trackingId) ? "" : e.trackingId;
            var key = zone + "|" + tid;
            var action = ActionForZone(zone);
            if (e.type != "point") return;
            if (string.IsNullOrEmpty(action)) return;

            var hold = it.hover > 0f ? it.hover : (it.hold > 0f ? it.hold : 0.8f);
            _cardHold = it.cardHold > 0f ? it.cardHold : 6f;
            if (it.clipSeconds != null && it.clipSeconds.Length >= 2)
                _clipDur = (it.clipSeconds[0] + it.clipSeconds[1]) * 0.5f;
            float last;
            if (_lastPoint.TryGetValue(key, out last) && Time.time - last > 0.45f)
            {
                _hoverStart.Remove(key);
                _triggered.Remove(key);
            }
            _lastPoint[key] = Time.time;
            if (_triggered.Contains(key)) return;
            float start;
            if (!_hoverStart.TryGetValue(key, out start)) { _hoverStart[key] = Time.time; return; }
            if (Time.time - start < hold) return;
            _hoverStart.Remove(key);
            _triggered.Add(key);
            HandleAction(action, e);
        }

        protected override void OnSensorLeave(InteractionConfig it, SensorEvent e)
        {
            if (e == null) return;
            var zone = string.IsNullOrEmpty(e.zoneId) ? (it != null ? it.zone : "") : e.zoneId;
            var key = zone + "|" + (string.IsNullOrEmpty(e.trackingId) ? "" : e.trackingId);
            _hoverStart.Remove(key);
            _lastPoint.Remove(key);
            _triggered.Remove(key);
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            if (_cardHideAt > 0f && Time.time >= _cardHideAt && _cardGo != null)
            {
                _cardHideAt = -1f;
                _cardGo.SetActive(false);
                Log("名称牌停留 " + _cardHold + "s 后收起");
            }
            if (_scrollMat != null)
            {
                if (_clipUntil > Time.time)
                {
                    var el = Time.time - _clipStart;
                    var kIn = Mathf.Clamp01(el / 1.0f);
                    var kOut = Mathf.Clamp01((_clipUntil - Time.time) / 1.0f);
                    var k = Mathf.Min(kIn, kOut);
                    var zoom = Mathf.Lerp(1f, 1.9f, k * k * (3f - 2f * k));
                    var s = 1f / zoom;
                    _scrollMat.mainTextureScale = new Vector2(s, s);
                    _scrollMat.mainTextureOffset = new Vector2(
                        Mathf.Clamp01(_clipFocusU - s * 0.5f), (1f - s) * 0.5f);
                }
                else if (_scrollMat.mainTextureScale.x != 1f)
                {
                    _scrollMat.mainTextureScale = Vector2.one;
                    _scrollMat.mainTextureOffset = Vector2.zero;
                }
            }
        }

        static string ActionForZone(string zone)
        {
            switch (zone)
            {
                case "T4-MIFEN": return "b02.hotspot.mifen";
                case "T4-GUIJU": return "b02.hotspot.guiju";
                case "T4-TUANSHAN": return "b02.hotspot.tuanshan";
                case "T4-YOUCHA": return "b02.hotspot.youcha";
                case "T4-TIANQIN": return "b02.hotspot.tianqin";
                default: return null;
            }
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            if (!Names.ContainsKey(action)) return;
            int n;
            _hoverCount.TryGetValue(action, out n);
            _hoverCount[action] = ++n;
            var hx = e != null && e.hasPosition ? e.x * 0.001f
                : (ZoneCenterX.TryGetValue(ActionZone(action), out var zx) ? zx : 6.9f);
            hx = Mathf.Clamp(hx, 6.0f, 7.8f);
            if (n % 2 == 1)
            {
                if (_cardGo != null)
                {
                    _cardText.text = Names[action];
                    _cardGo.transform.localPosition = new Vector3(hx, 2.05f, 0.06f);
                    _cardGo.SetActive(true);
                }
                _cardHideAt = Time.time + _cardHold;
                Log("名称牌：" + Names[action].Split('\n')[0] + "，停 " + _cardHold + "s");
            }
            else
            {
                _clipStart = Time.time;
                _clipUntil = Time.time + _clipDur;
                _clipFocusU = Mathf.Clamp01((hx - 5.8f) / 2.2f);
                Log("再次悬停：动作特写（纹理推近）" + _clipDur.ToString("0") + "s，播毕回落长卷");
            }
        }

        static string ActionZone(string action)
        {
            switch (action)
            {
                case "b02.hotspot.mifen": return "T4-MIFEN";
                case "b02.hotspot.guiju": return "T4-GUIJU";
                case "b02.hotspot.tuanshan": return "T4-TUANSHAN";
                case "b02.hotspot.youcha": return "T4-YOUCHA";
                default: return "T4-TIANQIN";
            }
        }

        // ---- 长卷小样纹理（1024x512）：山水底 + 江面 + 市井母题，五段各一幅 ----

        static Texture2D MakeScrollTexture(int item)
        {
            const int W = 1024, H = 512;
            var px = new Color32[W * H];
            var skyTop = new Color(0.58f, 0.70f, 0.78f);
            var skyBot = new Color(0.84f, 0.86f, 0.80f);
            var cFar = new Color(0.46f, 0.62f, 0.66f);
            var cMid = new Color(0.28f, 0.46f, 0.48f);
            var cNear = new Color(0.16f, 0.30f, 0.32f);
            var cWater = new Color(0.30f, 0.52f, 0.55f);
            var cBank = new Color(0.42f, 0.38f, 0.30f);

            float Ridge(int layer, float x)
            {
                var s = item * 9.1f + layer * 5.3f;
                var n = 0.55f * Mathf.Sin(x * 0.010f + s) + 0.30f * Mathf.Sin(x * 0.025f + s * 1.7f)
                    + 0.15f * Mathf.Sin(x * 0.057f + s * 2.9f);
                var bases = new[] { 0.36f, 0.48f, 0.63f };
                var amps = new[] { 0.05f, 0.09f, 0.12f };
                return Mathf.Clamp01(bases[layer] + n * amps[layer] * 2f);
            }

            void Blend(int x, int y, Color c)
            {
                if (x < 0 || y < 0 || x >= W || y >= H) return;
                var i = y * W + x;
                var dst = px[i];
                var a = c.a;
                px[i] = new Color32(
                    (byte)((c.r * a + dst.r / 255f * (1f - a)) * 255f),
                    (byte)((c.g * a + dst.g / 255f * (1f - a)) * 255f),
                    (byte)((c.b * a + dst.b / 255f * (1f - a)) * 255f),
                    (byte)Mathf.Clamp(dst.a + c.a * 255f * (1f - dst.a / 255f), 0f, 255f));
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
            void Ring(int cx, int cy, int r0, int r1, Color c)
            {
                for (int yy = cy - r1; yy <= cy + r1; yy++)
                    for (int xx = cx - r1; xx <= cx + r1; xx++)
                    {
                        var d2 = (xx - cx) * (xx - cx) + (yy - cy) * (yy - cy);
                        if (d2 >= r0 * r0 && d2 <= r1 * r1) Blend(xx, yy, c);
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
            void Figure(int cx, int baseY, int hgt, Color c)
            {
                Rect(cx - hgt / 9, baseY, cx + hgt / 9, baseY + hgt * 3 / 4, c);
                Disc(cx, baseY + hgt * 7 / 8, hgt / 10, c);
            }

            var ink = new Color(0.13f, 0.16f, 0.15f, 0.95f);
            var warmWood = new Color(0.45f, 0.34f, 0.24f, 1f);
            var red = new Color(0.72f, 0.30f, 0.20f, 1f);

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
                    else c = v < 0.24f ? cWater : cNear;
                    if (v >= 0.24f && v < 0.30f) c = Color.Lerp(c, cBank, 0.8f);
                    var mist = new Color(0.93f, 0.95f, 0.94f, 1f);
                    foreach (var hh in new[] { h0, h1 })
                    {
                        var d = (v - hh) * 9f;
                        c = Color.Lerp(c, mist, Mathf.Exp(-d * d) * 0.35f);
                    }
                    if (v < 0.24f)
                    {
                        var streak = 0.5f + 0.5f * Mathf.Sin(x * 0.17f + Mathf.Sin(y * 1.3f) * 2f);
                        if (streak > 0.8f) c = Color.Lerp(c, skyBot, 0.4f);
                    }
                    px[y * W + x] = new Color32((byte)(c.r * 255f), (byte)(c.g * 255f), (byte)(c.b * 255f), 255);
                }
            }

            switch (item)
            {
                case 0: // 米粉摊：棚布条纹、卤水锅、蒸汽
                    for (int i = 0; i < 8; i++)
                    {
                        var x0 = 330 + i * 46;
                        var col = i % 2 == 0 ? red : new Color(0.88f, 0.82f, 0.68f, 1f);
                        Tri(x0, 300, x0 + 46, 300, x0 + 30, 348, col);
                    }
                    Rect(342, 268, 352, 300, ink); Rect(674, 268, 684, 300, ink);
                    Rect(380, 248, 650, 272, warmWood);
                    Disc(515, 286, 26, new Color(0.20f, 0.17f, 0.15f, 1f));
                    for (int i = 0; i < 7; i++)
                    {
                        var sx = 470 + i * 16;
                        for (int j = 0; j < 4; j++)
                            Disc(sx + (j % 2) * 8 - 4, 300 + j * 22, 11 - j, new Color(0.95f, 0.96f, 0.95f, 0.35f));
                    }
                    Figure(720, 150, 110, ink);
                    break;
                case 1: // 桂剧戏台：瓦顶、立柱、红灯、水袖
                    Tri(250, 330, 774, 330, 512, 408, ink);
                    Rect(260, 318, 764, 336, ink);
                    Rect(300, 190, 322, 320, warmWood); Rect(702, 190, 724, 320, warmWood);
                    Rect(322, 190, 702, 210, warmWood);
                    Disc(360, 300, 17, red); Disc(664, 300, 17, red);
                    Figure(512, 190, 130, new Color(0.55f, 0.16f, 0.14f, 1f));
                    for (int i = 0; i < 9; i++) Disc(430 + i * 20, 292 + (i % 2) * 10, 7, red);
                    break;
                case 2: // 团扇铺：白墙、圆扇陈列、剖竹
                    Rect(300, 170, 724, 380, new Color(0.90f, 0.88f, 0.82f, 1f));
                    Tri(280, 380, 744, 380, 512, 440, ink);
                    foreach (var fc in new[] { (400, 300), (512, 320), (624, 300) })
                    {
                        Ring(fc.Item1, fc.Item2, 52, 62, warmWood);
                        Disc(fc.Item1, fc.Item2, 50, new Color(0.84f, 0.86f, 0.80f, 1f));
                        Tri(fc.Item1 - 30, fc.Item2 - 18, fc.Item1 + 26, fc.Item2 - 6, fc.Item1 - 10, fc.Item2 + 22,
                            new Color(0.45f, 0.58f, 0.55f, 0.9f));
                    }
                    Figure(660, 150, 105, ink);
                    Rect(350, 150, 360, 250, new Color(0.55f, 0.65f, 0.40f, 1f));
                    Rect(372, 150, 380, 228, new Color(0.55f, 0.65f, 0.40f, 1f));
                    break;
                case 3: // 油茶火塘：木楼轮廓、火光、茶汽
                    Rect(270, 180, 754, 400, new Color(0.30f, 0.24f, 0.18f, 1f));
                    Tri(240, 400, 784, 400, 512, 470, ink);
                    Rect(480, 180, 544, 230, warmWood);
                    Disc(512, 205, 30, new Color(0.95f, 0.62f, 0.22f, 0.95f));
                    Disc(512, 210, 16, new Color(1f, 0.85f, 0.45f, 1f));
                    for (int i = 0; i < 6; i++)
                        Disc(490 + i * 9, 250 + i * 16, 9, new Color(0.95f, 0.96f, 0.95f, 0.4f));
                    Figure(420, 150, 110, ink); Figure(610, 150, 110, ink);
                    break;
                default: // 天琴竹林：竹竿、月、萤火
                    for (int i = 0; i < 26; i++)
                    {
                        var bx = 60 + i * 37 + (i % 3) * 7;
                        var bh = 300 + (i % 5) * 18;
                        Rect(bx, 120, bx + 7, 120 + bh, new Color(0.30f, 0.52f, 0.34f, 1f));
                        Tri(bx - 14, 120 + bh, bx + 20, 120 + bh - 26, bx + 4, 120 + bh - 44,
                            new Color(0.36f, 0.60f, 0.38f, 0.95f));
                    }
                    Disc(820, 420, 34, new Color(0.93f, 0.95f, 0.88f, 1f));
                    Figure(512, 140, 120, ink);
                    for (int i = 0; i < 22; i++)
                    {
                        var fx = 180 + (i * 173) % 680;
                        var fy = 190 + (i * 97) % 190;
                        Disc(fx, fy, 3, new Color(1f, 0.95f, 0.55f, 0.9f));
                    }
                    break;
            }

            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }
    }
}
