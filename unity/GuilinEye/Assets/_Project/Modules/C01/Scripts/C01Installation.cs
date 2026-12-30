using System;
using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.C01
{
    /// <summary>C-01 灵象积分赛：110s（待机10+对局90+结算10）；粒子象沿墙游走，
    /// 挥手向花环方向驱赶：驱入花环 +30、追及触碰 +10、连击 3 次起翻倍；结算 Top5 存本机榜。</summary>
    public sealed class C01Installation : ModuleKit
    {
        const float MinX = 0.55f, MaxX = 3.95f, CenterY = 1.35f;
        const float WreathR = 0.5f;

        int _score, _combo, _best;
        float _lastScoreAt = -10f;

        GameObject _elephantGo;
        readonly List<SpriteRenderer> _dots = new List<SpriteRenderer>();
        readonly List<Vector3> _dotBase = new List<Vector3>();
        readonly List<float> _dotPhase = new List<float>();
        Vector2 _vel;
        float _wanderFlipAt;
        float _wanderDir = 1f;

        GameObject _wreathGo;
        TextMesh _boardText;

        protected override void BuildModule()
        {
            AddLayer("灵象", new Color(0.85f, 0.59f, 0.45f), 1, 0.9f);
            AddLayer("积分", new Color(1f, 0.87f, 0.55f), 2, 0.12f);
            BuildElephant();
            BuildWreath();
            _boardText = MakeBoardText();
            _elephantGo.transform.localPosition = new Vector3(0.9f, CenterY, 0.05f);
            if (Marker != null) Marker.Set(VenueStatus.Simulated);
        }

        TextMesh MakeBoardText()
        {
            var go = new GameObject("C01Board");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(2.1f, 1.95f, 0.06f);
            var tm = go.AddComponent<TextMesh>();
            tm.fontSize = 64;
            tm.characterSize = 0.022f;
            tm.lineSpacing = 1.3f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = new Color(0.97f, 0.92f, 0.78f, 1f);
            go.GetComponent<Renderer>().sortingOrder = 66;
            go.SetActive(false);
            return tm;
        }

        void BuildElephant()
        {
            _elephantGo = new GameObject("ElephantParticles");
            _elephantGo.transform.SetParent(transform, false);
            var tex = MakeDotTexture();
            var sprite = Sprite.Create(tex, new Rect(0, 0, 256, 256), new Vector2(0.5f, 0.5f), 100f);
            var outline = ElephantOutline();
            var rng = new System.Random(20261219);
            int guard = 0;
            while (_dots.Count < 90 && guard++ < 6000)
            {
                var px = (float)(rng.NextDouble() * 1.22 - 0.58);
                var py = (float)(rng.NextDouble() * 0.98 - 0.46);
                var inEar = (px - 0.30f) * (px - 0.30f) + (py - 0.18f) * (py - 0.18f) <= 0.16f * 0.16f;
                if (!inEar && !InPoly(px, py, outline)) continue;
                var dGo = new GameObject("Dot");
                dGo.transform.SetParent(_elephantGo.transform, false);
                dGo.transform.localPosition = new Vector3(px, py, 0f);
                var ds = 0.05f + (float)rng.NextDouble() * 0.045f;
                dGo.transform.localScale = new Vector3(ds, ds, 1f);
                var sr = dGo.AddComponent<SpriteRenderer>();
                sr.sprite = sprite;
                sr.color = new Color(0.30f, 0.42f, 0.52f, 0.9f);
                sr.sortingOrder = 50;
                _dots.Add(sr);
                _dotBase.Add(new Vector3(px, py, 0f));
                _dotPhase.Add((float)rng.NextDouble() * 6.28f);
            }
            _wanderFlipAt = Time.time + 3f;
        }

        Vector2[] ElephantOutline()
        {
            return new[]
            {
                new Vector2(0.54f, -0.30f), new Vector2(0.60f, 0.02f), new Vector2(0.50f, 0.28f),
                new Vector2(0.36f, 0.44f), new Vector2(0.10f, 0.48f), new Vector2(-0.30f, 0.44f),
                new Vector2(-0.50f, 0.30f), new Vector2(-0.54f, 0.02f), new Vector2(-0.54f, -0.44f),
                new Vector2(-0.38f, -0.44f), new Vector2(-0.36f, -0.18f), new Vector2(-0.10f, -0.16f),
                new Vector2(0.10f, -0.19f), new Vector2(0.16f, -0.44f), new Vector2(0.34f, -0.44f),
                new Vector2(0.36f, -0.10f), new Vector2(0.47f, -0.22f)
            };
        }

        static bool InPoly(float px, float py, Vector2[] pts)
        {
            var inside = false;
            for (int i = 0, j = pts.Length - 1; i < pts.Length; j = i++)
            {
                var xi = pts[i].x; var yi = pts[i].y;
                var xj = pts[j].x; var yj = pts[j].y;
                if ((yi > py) != (yj > py) && px < (xj - xi) * (py - yi) / (yj - yi) + xi) inside = !inside;
            }
            return inside;
        }

        static Texture2D MakeDotTexture()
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
                    var a = Mathf.Clamp01((1f - d) * 3f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                }
            }
            tex.Apply();
            return tex;
        }

        void BuildWreath()
        {
            _wreathGo = new GameObject("Wreath");
            _wreathGo.transform.SetParent(transform, false);
            _wreathGo.transform.localPosition = new Vector3(3.7f, CenterY, 0.02f);
            _wreathGo.transform.localScale = new Vector3(0.38f, 0.38f, 1f);
            var sr = _wreathGo.AddComponent<SpriteRenderer>();
            sr.sprite = Sprite.Create(MakeWreathTexture(), new Rect(0, 0, 256, 256), new Vector2(0.5f, 0.5f), 100f);
            sr.sortingOrder = 49;
        }

        static Texture2D MakeWreathTexture()
        {
            const int S = 256;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            var clear = new Color(0f, 0f, 0f, 0f);
            for (int y = 0; y < S; y++) for (int x = 0; x < S; x++) tex.SetPixel(x, y, clear);
            var cols = new[]
            {
                new Color(0.95f, 0.55f, 0.65f, 1f), new Color(0.98f, 0.92f, 0.75f, 1f),
                new Color(0.95f, 0.75f, 0.35f, 1f), new Color(0.45f, 0.65f, 0.45f, 1f)
            };
            for (int i = 0; i < 28; i++)
            {
                var a = i / 28f * Mathf.PI * 2f;
                var cx = 128 + Mathf.Cos(a) * 92;
                var cy = 128 + Mathf.Sin(a) * 92;
                var col = cols[i % cols.Length];
                for (int y = (int)cy - 13; y <= (int)cy + 13; y++)
                {
                    for (int x = (int)cx - 13; x <= (int)cx + 13; x++)
                    {
                        if (x < 0 || y < 0 || x >= S || y >= S) continue;
                        var dx = x - cx; var dy = y - cy;
                        if (dx * dx + dy * dy <= 150) tex.SetPixel(x, y, col);
                    }
                }
            }
            tex.Apply();
            return tex;
        }

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            if (e == null || it == null) return;
            if (it.type != "gesture") return;
            if (e.type != "gesture" && e.type != "mock") return;
            if (Clock == null || Clock.Current == null || Clock.Current.id != "对局") return;
            HandleAction("driveElephant", e);
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            if (action != "driveElephant" || _elephantGo == null) return;
            var ep = _elephantGo.transform.localPosition;
            if (e != null && e.hasPosition)
            {
                var hx = e.x * 0.001f;
                var hy = e.y * 0.001f;
                var dist = Vector2.Distance(new Vector2(hx, hy), new Vector2(ep.x, ep.y));
                if (dist < 0.42f)
                {
                    AddScore(10, "追及触碰");
                    _vel += new Vector2(ep.x >= hx ? 0.7f : -0.7f, 0.35f);
                    return;
                }
                var dir = ep.x >= hx ? 1f : -1f;
                _vel += new Vector2(dir * 0.85f, 0.25f);
            }
            else
            {
                var dir = _wreathGo.transform.localPosition.x >= ep.x ? 1f : -1f;
                _vel += new Vector2(dir * 0.85f, 0.2f);
            }
        }

        void AddScore(int basePoints, string why)
        {
            _combo++;
            _best = Mathf.Max(_best, _combo);
            var mult = _combo >= 3 ? 2 : 1;
            var pts = basePoints * mult;
            _score += pts;
            _lastScoreAt = Time.time;
            Pulse("积分", 0.5f);
            Log(why + " +" + pts + (mult > 1 ? "（连击翻倍）" : "") + "，得分 " + _score + "，连击 " + _combo);
            VenueBus.Publish("c01.score", Id, _score);
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment == null) return;
            if (segment.id == "待机")
            {
                _score = 0; _combo = 0;
                SetLayer("积分", false, 0f);
                if (_boardText != null) _boardText.gameObject.SetActive(false);
                if (_elephantGo != null) _elephantGo.transform.localPosition = new Vector3(0.9f, CenterY, 0.05f);
                _vel = new Vector2(0.25f, 0f);
            }
            if (segment.id == "结算")
            {
                SetLayer("积分", true, 1f);
                SaveScoreToBoard();
                if (_boardText != null)
                {
                    _boardText.text = BuildBoardText();
                    _boardText.gameObject.SetActive(true);
                }
                Log("结算：得分 " + _score + "，最高连击 " + _best + "，本机榜 Top5 已更新");
                VenueBus.Publish("c01.result", Id, _score);
            }
        }

        void SaveScoreToBoard()
        {
            var scores = LoadBoard();
            scores.Add(_score);
            scores.Sort((a, b) => b.CompareTo(a));
            if (scores.Count > 5) scores.RemoveRange(5, scores.Count - 5);
            PlayerPrefs.SetString("c01.top5", string.Join(",", scores));
            PlayerPrefs.Save();
        }

        List<int> LoadBoard()
        {
            var list = new List<int>();
            var s = PlayerPrefs.GetString("c01.top5", "");
            if (string.IsNullOrEmpty(s)) return list;
            foreach (var p in s.Split(',')) if (int.TryParse(p, out var v)) list.Add(v);
            return list;
        }

        string BuildBoardText()
        {
            var scores = LoadBoard();
            var sb = new System.Text.StringBuilder();
            sb.Append("灵象积分榜 · 本局 " + _score + " 分\n");
            for (int i = 0; i < scores.Count; i++)
                sb.Append((i + 1) + ". " + scores[i] + (i < scores.Count - 1 ? "    " : ""));
            return sb.ToString();
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            if (_elephantGo == null) return;
            var now = Time.time;
            if (_combo > 0 && now - _lastScoreAt > 12f) _combo = 0;
            if (now > _wanderFlipAt)
            {
                _wanderFlipAt = now + UnityEngine.Random.Range(2.5f, 5f);
                _wanderDir = UnityEngine.Random.value < 0.5f ? -1f : 1f;
            }
            var wander = new Vector2(_wanderDir * 0.30f, Mathf.Sin(now * 0.7f) * 0.05f);
            _vel = Vector2.Lerp(_vel, wander, Mathf.Clamp01(deltaSeconds * 0.6f));
            var p = _elephantGo.transform.localPosition;
            p.x += _vel.x * deltaSeconds;
            p.y = CenterY + Mathf.Sin(now * 0.9f) * 0.05f;
            if (p.x < MinX) { p.x = MinX; _vel.x = Mathf.Abs(_vel.x); }
            if (p.x > MaxX) { p.x = MaxX; _vel.x = -Mathf.Abs(_vel.x); }
            _elephantGo.transform.localPosition = p;
            var facing = _vel.x < -0.02f ? -1f : 1f;
            var ls = _elephantGo.transform.localScale;
            _elephantGo.transform.localScale = new Vector3(Mathf.Abs(ls.x) * facing, ls.y, 1f);
            for (int i = 0; i < _dots.Count; i++)
            {
                var b = _dotBase[i];
                var ph = _dotPhase[i];
                _dots[i].transform.localPosition = new Vector3(
                    b.x + Mathf.Sin(now * 2.1f + ph) * 0.018f,
                    b.y + Mathf.Cos(now * 1.7f + ph) * 0.014f, 0f);
            }
            if (_wreathGo != null)
            {
                var s = 0.38f * (1f + Mathf.Sin(now * 2f) * 0.04f);
                _wreathGo.transform.localScale = new Vector3(s, s, 1f);
                var inGame = Clock != null && Clock.Current != null && Clock.Current.id == "对局";
                if (inGame)
                {
                    var wp = _wreathGo.transform.localPosition;
                    var d = Vector2.Distance(new Vector2(p.x, p.y), new Vector2(wp.x, wp.y));
                    if (d < WreathR)
                    {
                        AddScore(30, "驱象入花环");
                        wp.x = UnityEngine.Random.Range(3.2f, 3.95f);
                        _wreathGo.transform.localPosition = wp;
                        _elephantGo.transform.localPosition = new Vector3(0.75f, CenterY, 0.05f);
                        _vel = new Vector2(0.3f, 0.2f);
                    }
                }
            }
        }
    }
}
