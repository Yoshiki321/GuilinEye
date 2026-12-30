using System;
using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.C02
{
    /// <summary>C-02 山河三关（业主确认 2026-12-19）：程序化小样画面——拨云（云雾向两侧分开显露
    /// 象鼻山剪影，4 次拨开，10s 内 100 分）→ 划江找石（江面 3 块奇石，近点或顺次揭示，3 块集齐
    /// 30s 内 100 分）→ 唤雨（3 个不同 trackingId 抬手或 count≥3 协作触发，雨幕落成漓江 100 分），
    /// 三关全过给“山水行者”称号，今日最短通关用时存本机 PlayerPrefs。</summary>
    public sealed class C02Installation : ModuleKit
    {
        const float Cx = 6.375f;
        const float AreaY = 1.35f;

        int _stage;
        float _cloudOpen, _cloudDoneAt = -1f;
        int _stonesFound;
        bool _rainDone;
        float _rainProgress;
        readonly HashSet<string> _rainIds = new HashSet<string>();
        readonly List<SpriteRenderer> _stones = new List<SpriteRenderer>();
        readonly Vector3[] _stonePos =
        {
            new Vector3(5.15f, 0.92f, 0.05f), new Vector3(6.38f, 0.78f, 0.05f), new Vector3(7.62f, 0.98f, 0.05f)
        };

        Material _cloudMat, _riverMat, _rainMat;
        SpriteRenderer _cloudL, _cloudR, _mountain;
        ParticleSystem _rainPs;
        TextMesh _banner, _board;

        int _scoreCloud, _scoreRiver, _scoreRain;
        bool _cloudCleared, _riverCleared, _rainCleared;
        float _stageStartTime;
        float _roundStartTime;
        float _totalTime;

        protected override void BuildModule()
        {
            var cloudR = AddLayer("云", new Color(0.58f, 0.66f, 0.72f), 1, 0.8f);
            var riverR = AddLayer("江", new Color(0.28f, 0.51f, 0.60f), 2, 0.8f);
            var rainR = AddLayer("雨", new Color(0.72f, 0.78f, 0.86f), 3, 0.2f);
            if (cloudR != null)
            {
                _cloudMat = cloudR.material;
                _cloudMat.mainTexture = MakeBackdropSkyTexture();
                _cloudMat.color = new Color(1f, 1f, 1f, 0.95f);
            }
            if (riverR != null)
            {
                _riverMat = riverR.material;
                _riverMat.mainTexture = MakeRiverTexture();
                _riverMat.color = new Color(1f, 1f, 1f, 0f);
            }
            if (rainR != null)
            {
                _rainMat = rainR.material;
                _rainMat.mainTexture = MakeSkyTexture();
                _rainMat.color = new Color(0.25f, 0.30f, 0.36f, 0f);
            }
            BuildScene();
            BuildBanner();
            if (Marker != null) Marker.Set(VenueStatus.Simulated);
            Debug.Log("[C02] 山河三关：拨云/划江/唤雨；今日最佳 5s 本机存");
        }

        void BuildScene()
        {
            // 象鼻山剪影（云散后显露）
            _mountain = MakeSprite("C02Mountain", MakeMountainTexture(), new Vector3(Cx, 1.25f, 0.03f), 3.0f, 40);
            _mountain.color = new Color(0.22f, 0.36f, 0.38f, 0f);

            // 两片云（左右分开）
            var cloudTex = MakeCloudTexture(11);
            var cloudTex2 = MakeCloudTexture(29);
            _cloudL = MakeSprite("C02CloudL", cloudTex, new Vector3(Cx - 0.1f, 1.75f, 0.08f), 3.4f, 60);
            _cloudR = MakeSprite("C02CloudR", cloudTex2, new Vector3(Cx + 0.1f, 1.75f, 0.08f), 3.4f, 60);

            // 三块奇石
            var stoneTex = MakeStoneTexture();
            for (int i = 0; i < 3; i++)
            {
                var s = MakeSprite("C02Stone" + i, stoneTex, _stonePos[i], 0.62f, 52);
                s.color = new Color(0.22f, 0.30f, 0.32f, 0.18f);
                _stones.Add(s);
            }

            // 雨幕粒子
            var psGo = new GameObject("C02Rain");
            psGo.transform.SetParent(transform, false);
            psGo.transform.localPosition = new Vector3(Cx, 2.9f, 0.3f);
            _rainPs = psGo.AddComponent<ParticleSystem>();
            var main = _rainPs.main;
            main.loop = true;
            main.startLifetime = 1.1f;
            main.startSpeed = 0f;
            main.startSize = 0.035f;
            main.startColor = new Color(0.82f, 0.9f, 0.96f, 0.75f);
            main.gravityModifier = 0.55f;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            var shape = _rainPs.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(4.0f, 0.05f, 0.05f);
            var vel = _rainPs.velocityOverLifetime;
            vel.enabled = true;
            vel.x = 0f; vel.y = -2.6f; vel.z = 0f;
            var em = _rainPs.emission;
            em.rateOverTime = 0f;
            var rend = _rainPs.GetComponent<ParticleSystemRenderer>();
            if (rend != null)
            {
                var sh = Shader.Find("Sprites/Default");
                if (sh != null) rend.material = new Material(sh) { mainTexture = DotTexture() };
                rend.sortingOrder = 62;
            }
            _rainPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        SpriteRenderer MakeSprite(string name, Texture2D tex, Vector3 pos, float widthMeters, int order)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = pos;
            const float ppu = 100f;
            var worldW = tex.width / ppu;
            var worldH = tex.height / ppu;
            var k = widthMeters / worldW;
            go.transform.localScale = new Vector3(k, k * (worldH / worldH), 1f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), ppu);
            sr.sortingOrder = order;
            return sr;
        }

        void BuildBanner()
        {
            var bGo = new GameObject("C02Banner");
            bGo.transform.SetParent(transform, false);
            _banner = bGo.AddComponent<TextMesh>();
            _banner.fontSize = 64;
            _banner.characterSize = 0.022f;
            _banner.anchor = TextAnchor.MiddleCenter;
            _banner.alignment = TextAlignment.Center;
            _banner.color = new Color(0.97f, 0.94f, 0.85f, 0.95f);
            bGo.GetComponent<Renderer>().sortingOrder = 66;

            var boardGo = new GameObject("C02Board");
            boardGo.transform.SetParent(transform, false);
            boardGo.transform.localPosition = new Vector3(Cx, 1.55f, 0.16f);
            _board = boardGo.AddComponent<TextMesh>();
            _board.fontSize = 64;
            _board.characterSize = 0.020f;
            _board.lineSpacing = 1.25f;
            _board.anchor = TextAnchor.MiddleCenter;
            _board.alignment = TextAlignment.Center;
            _board.color = new Color(0.98f, 0.93f, 0.78f, 1f);
            boardGo.GetComponent<Renderer>().sortingOrder = 67;
            boardGo.SetActive(false);
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment == null) return;
            _stageStartTime = Time.time;
            _stage = 0;
            switch (segment.id)
            {
                case "拨云":
                    _stage = 1;
                    _cloudOpen = 0f; _cloudDoneAt = -1f; _cloudCleared = false; _scoreCloud = 0;
                    _roundStartTime = Time.time; _totalTime = 0f;
                    break;
                case "划江":
                    _stage = 2;
                    _stonesFound = 0; _riverCleared = false; _scoreRiver = 0;
                    for (int i = 0; i < _stones.Count; i++)
                        if (_stones[i] != null) _stones[i].color = new Color(0.22f, 0.30f, 0.32f, 0.18f);
                    break;
                case "唤雨":
                    _stage = 3;
                    _rainDone = false; _rainProgress = 0f; _rainIds.Clear();
                    _rainCleared = false; _scoreRain = 0;
                    break;
                case "结算":
                    Settle();
                    break;
            }
            if (_banner != null) _banner.gameObject.SetActive(_stage != 0);
            if (_board != null) _board.gameObject.SetActive(_stage == 0 && segment.id == "结算");
        }

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            if (e == null || it == null) return;
            if (it.type != "gesture") return;
            if (e.type != "gesture" && e.type != "mock") return;
            if (_stage <= 0) return;
            if (_stage == 1 && _cloudCleared) return;
            if (_stage == 2 && _stonesFound >= 3) return;
            if (_stage == 3 && _rainDone) return;
            HandleAction("gesture." + _stage, e);
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            switch (action)
            {
                case "gesture.1":
                {
                    _cloudOpen = Mathf.Clamp01(_cloudOpen + 0.25f);
                    Pulse("云", 0.5f);
                    if (_cloudOpen >= 1f && !_cloudCleared)
                    {
                        _cloudCleared = true;
                        _cloudDoneAt = Clock != null ? Clock.SegmentLocal : 0f;
                        _scoreCloud = _cloudDoneAt <= 10f ? 100 : _cloudDoneAt <= 20f ? 80 : _cloudDoneAt <= 30f ? 60 : 40;
                        Log("第 1 关拨云见山完成，用时 " + _cloudDoneAt.ToString("F1") + "s，得 " + _scoreCloud);
                    }
                    break;
                }
                case "gesture.2":
                {
                    int idx = -1;
                    if (e != null && e.hasPosition)
                    {
                        var hx = e.x * 0.001f; var hy = e.y * 0.001f;
                        float best = 0.8f;
                        for (int i = 0; i < 3; i++)
                        {
                            if (_stones[i].color.a > 0.6f) continue;
                            var d = Vector2.Distance(new Vector2(hx, hy), new Vector2(_stonePos[i].x, _stonePos[i].y));
                            if (d < best) { best = d; idx = i; }
                        }
                    }
                    if (idx < 0)
                        for (int i = 0; i < 3; i++)
                            if (_stones[i].color.a <= 0.6f) { idx = i; break; }
                    if (idx >= 0)
                    {
                        _stonesFound++;
                        _stones[idx].color = new Color(0.88f, 0.78f, 0.52f, 1f);
                        Pulse("江", 0.5f);
                        Log("划江找石：第 " + _stonesFound + " 块奇石（" + (idx + 1) + " 号位）");
                        if (_stonesFound >= 3 && !_riverCleared)
                        {
                            _riverCleared = true;
                            var t = Clock != null ? Clock.SegmentLocal : 0f;
                            _scoreRiver = t <= 30f ? 100 : 60;
                            Log("第 2 关集齐三石，用时 " + t.ToString("F1") + "s，得 " + _scoreRiver);
                        }
                    }
                    break;
                }
                case "gesture.3":
                {
                    var tid = e != null ? e.trackingId : null;
                    if (!string.IsNullOrEmpty(tid)) _rainIds.Add(tid);
                    var satisfied = _rainIds.Count >= 3 || (e != null && e.count >= 3);
                    _rainProgress = Mathf.Clamp01(Mathf.Max(_rainProgress + 0.12f, satisfied ? 1f : _rainIds.Count / 3f));
                    Pulse("雨", 0.5f);
                    Log("抬手唤雨：协作人数 " + Mathf.Max(_rainIds.Count, e != null ? e.count : 0) + "/3，雨幕 " + (_rainProgress * 100f).ToString("0") + "%");
                    if (satisfied && !_rainDone)
                    {
                        _rainDone = true;
                        _rainProgress = 1f;
                        if (!_rainCleared) { _rainCleared = true; _scoreRain = 100; }
                        _totalTime = Mathf.Max(1f, Time.time - _roundStartTime);
                        Log("第 3 关抬手唤雨完成，雨落成漓江，得 " + _scoreRain + "，三关用时 " + _totalTime.ToString("F1") + "s");
                    }
                    break;
                }
            }
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            var t = Clock != null ? Clock.SegmentLocal : 0f;
            // 拨云：云层分向两侧 + 象鼻山显现
            var open = _stage == 1 ? _cloudOpen : (_cloudCleared || _stage == 2 || _stage == 3 ? 1f : _cloudOpen);
            if (_cloudL != null)
            {
                var dist = open * 2.15f;
                _cloudL.transform.localPosition = new Vector3(Cx - 0.25f - dist, 1.72f + Mathf.Sin(Time.time * 0.6f) * 0.04f, 0.08f);
                _cloudR.transform.localPosition = new Vector3(Cx + 0.25f + dist, 1.78f + Mathf.Cos(Time.time * 0.5f) * 0.04f, 0.08f);
                var a = Mathf.Lerp(0.92f, 0f, open);
                _cloudL.color = new Color(1f, 1f, 1f, a);
                _cloudR.color = new Color(1f, 1f, 1f, a);
            }
            if (_mountain != null)
            {
                var isCloudStage = _stage == 1;
                _mountain.color = new Color(0.22f, 0.36f, 0.38f, isCloudStage ? Mathf.Clamp01(open * 1.2f) : 0f);
            }
            if (_cloudMat != null)
                _cloudMat.color = new Color(1f, 1f, 1f, _stage == 1 ? 0.96f : 0f);
            if (_riverMat != null)
                _riverMat.color = new Color(1f, 1f, 1f, _stage == 2 || _stage == 3 ? 0.95f : (_stage == 0 ? 0.82f : 0f));
            // 唤雨：雨幕强度
            if (_rainPs != null)
            {
                var em = _rainPs.emission;
                var rate = _stage == 3 ? _rainProgress * 260f : 0f;
                em.rateOverTime = rate;
                if (rate > 1f && !_rainPs.isPlaying) _rainPs.Play();
                if (rate <= 1f && _rainPs.isPlaying) _rainPs.Stop(false, ParticleSystemStopBehavior.StopEmitting);
            }
            if (_rainMat != null)
                _rainMat.color = new Color(0.25f, 0.30f, 0.36f, _stage == 3 ? 0.10f + 0.28f * _rainProgress : 0f);
            // 顶部提示行
            if (_banner != null)
            {
                _banner.transform.localPosition = new Vector3(Cx, 2.72f, 0.1f);
                if (_stage == 1)
                {
                    _banner.text = "第一关 · 拨云见山  " + Mathf.RoundToInt(_cloudOpen * 100) + "%  " + Mathf.Max(0, Mathf.FloorToInt(40f - t)) + "s";
                    if (_cloudCleared) _banner.text = "拨云见山完成 · 得 " + _scoreCloud + " 分";
                }
                else if (_stage == 2)
                {
                    _banner.text = "第二关 · 划江找石  " + _stonesFound + "/3  " + Mathf.Max(0, Mathf.FloorToInt(40f - t)) + "s";
                    if (_riverCleared) _banner.text = "三石集齐 · 得 " + _scoreRiver + " 分";
                }
                else if (_stage == 3)
                {
                    _banner.text = "第三关 · 抬手唤雨  " + Mathf.Max(_rainIds.Count, 0) + "/3 人  " + Mathf.Max(0, Mathf.FloorToInt(30f - t)) + "s";
                    if (_rainDone) _banner.text = "雨落成漓江 · 得 " + _scoreRain + " 分";
                }
            }
        }

        void Settle()
        {
            if (!_cloudCleared && _stage == 1) _scoreCloud = 0;
            var total = _scoreCloud + _scoreRiver + _scoreRain;
            var allClear = _cloudCleared && _riverCleared && _rainCleared;
            string bestKey = "c02.best." + DateTime.Now.ToString("yyyyMMdd");
            float prevBest = PlayerPrefs.GetFloat(bestKey, 0f);
            string bestLine = prevBest > 0f ? "今日最佳 " + prevBest.ToString("F1") + "s" : "今日最佳 5s 待挑战";
            if (allClear)
            {
                var totalTime = _totalTime > 0f ? _totalTime : Mathf.Max(1f, Time.time - _roundStartTime);
                if (prevBest <= 0f || totalTime < prevBest)
                {
                    PlayerPrefs.SetFloat(bestKey, totalTime);
                    PlayerPrefs.Save();
                    bestLine = "今日最佳 " + totalTime.ToString("F1") + "s（新纪录）";
                }
            }
            if (_board != null)
            {
                _board.text = (allClear ? "山水行者！" : "再接再厉") + "\n"
                    + "拨云 " + _scoreCloud + "  划江 " + _scoreRiver + "  唤雨 " + _scoreRain + "\n"
                    + "总分 " + total + " 分\n" + bestLine;
            }
            Log("结算：" + (allClear ? "山水行者" : "未全通") + "，总分 " + total + "；" + bestLine);
            VenueBus.Publish("c02.result", Id, total);
        }

        // ---------- 程序化纹理 ----------

        static Texture2D MakeBackdropSkyTexture()
        {
            const int W = 512, H = 384;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < H; y++)
            {
                var v = y / (float)(H - 1);
                for (int x = 0; x < W; x++)
                {
                    var u = x / (float)(W - 1);
                    Color c = Color.Lerp(new Color(0.72f, 0.80f, 0.84f), new Color(0.42f, 0.58f, 0.70f), v);
                    // 远山剪影（两层）
                    var h1 = 0.34f + 0.10f * Mathf.Sin(u * 9f + 1.3f) + 0.05f * Mathf.Sin(u * 21f + 0.4f);
                    var h2 = 0.24f + 0.09f * Mathf.Sin(u * 7f + 3.2f) + 0.04f * Mathf.Sin(u * 17f + 1.1f);
                    if (v < h1) c = Color.Lerp(c, new Color(0.55f, 0.68f, 0.72f), 0.85f);
                    if (v < h2) c = Color.Lerp(c, new Color(0.40f, 0.56f, 0.60f), 0.9f);
                    if (v < 0.10f) c = Color.Lerp(c, new Color(0.34f, 0.52f, 0.56f), 0.9f);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeCloudTexture(int seed)
        {
            const int W = 512, H = 512;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            var rng = new System.Random(seed);
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    var u = x / (float)(W - 1);
                    var v = y / (float)(H - 1);
                    var n = 0.5f + 0.28f * Mathf.Sin(u * 9f + v * 5f + seed) + 0.22f * Mathf.Sin(u * 17f - v * 11f + seed * 1.7f);
                    var fall = Mathf.Clamp01(1f - Mathf.Abs(v - 0.55f) * 1.6f) * Mathf.Clamp01(1f - Mathf.Abs(u - 0.5f) * 1.3f);
                    var a = Mathf.Clamp01((n - 0.35f) * 1.8f) * fall;
                    var c = new Color(0.86f, 0.90f, 0.92f, a * 0.95f);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeMountainTexture()
        {
            const int W = 512, H = 400;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            var ink = new Color(1f, 1f, 1f, 1f);
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    var u = x / (float)(W - 1);
                    var v = y / (float)(H - 1);
                    // 象鼻山：左低右高的山体 + 左侧弧形象鼻 + 鼻下水月洞（透空）
                    bool inside = false;
                    var top = 0.18f + 0.55f * Mathf.Clamp01((u - 0.25f) / 0.55f) - 0.12f * Mathf.Max(0f, 1f - Mathf.Abs(u - 0.55f) * 4f);
                    var hill = v < top && u > 0.22f && u < 0.93f;
                    var trunk = u > 0.14f && u < 0.30f && v > 0.02f && v < 0.48f && (v > 0.30f || u < 0.24f + (0.48f - v) * 0.5f);
                    var archCut = (u - 0.40f) * (u - 0.40f) * 4f + (v - 0.12f) * (v - 0.12f) * 1.5f < 0.014f;
                    inside = (hill || trunk) && !archCut && v < 0.995f;
                    var edge = 0f;
                    if (inside)
                    {
                        // 暗边描轮廓感
                        var d = Mathf.Min(Mathf.Abs(v - top), Mathf.Min(Mathf.Abs(u - 0.22f), Mathf.Abs(u - 0.93f)));
                        edge = Mathf.Clamp01(1f - d * 18f);
                    }
                    var c = inside ? Color.Lerp(new Color(0.80f, 0.84f, 0.80f, 0.92f), new Color(0.62f, 0.70f, 0.68f, 0.95f), edge) : new Color(0f, 0f, 0f, 0f);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeStoneTexture()
        {
            const int S = 128;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            var core = new Color(1f, 1f, 1f, 1f);
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    var dx = (x - S * 0.5f) / (S * 0.5f);
                    var dy = (y - S * 0.5f) / (S * 0.5f);
                    var ang = Mathf.Atan2(dy, dx);
                    var r = 0.72f + 0.16f * Mathf.Sin(ang * 3f + 1f) + 0.08f * Mathf.Sin(ang * 7f);
                    var d = Mathf.Sqrt(dx * dx + dy * dy);
                    var a = Mathf.Clamp01((r - d) * 12f);
                    tex.SetPixel(x, y, new Color(core.r, core.g, core.b, a));
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeSkyTexture()
        {
            const int W = 256, H = 256;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    var v = y / (float)(H - 1);
                    var a = Mathf.Lerp(0.25f, 0f, v);
                    tex.SetPixel(x, y, new Color(0.18f, 0.24f, 0.30f, a));
                }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeRiverTexture()
        {
            const int W = 512, H = 384;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Repeat;
            for (int y = 0; y < H; y++)
            {
                var v = y / (float)(H - 1);
                for (int x = 0; x < W; x++)
                {
                    var u = x / (float)(W - 1);
                    Color c;
                    if (v > 0.55f)
                    {
                        var t = (v - 0.55f) / 0.45f;
                        c = Color.Lerp(new Color(0.62f, 0.76f, 0.80f), new Color(0.40f, 0.58f, 0.66f), t);
                    }
                    else
                    {
                        var t = v / 0.55f;
                        var ripple = 0.5f + 0.5f * Mathf.Sin(u * 40f + v * 14f);
                        c = Color.Lerp(new Color(0.18f, 0.42f, 0.48f), new Color(0.30f, 0.56f, 0.60f), t);
                        c = Color.Lerp(c, new Color(0.55f, 0.74f, 0.76f), ripple * 0.18f);
                    }
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D _dotTex2;
        static Texture2D DotTexture()
        {
            if (_dotTex2 != null) return _dotTex2;
            const int S = 64;
            _dotTex2 = new Texture2D(S, S, TextureFormat.RGBA32, false);
            _dotTex2.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    var dx = (x - S * 0.5f) / (S * 0.5f);
                    var dy = (y - S * 0.5f) / (S * 0.5f);
                    var a = Mathf.Clamp01((1f - Mathf.Sqrt(dx * dx + dy * dy)) * 3f);
                    _dotTex2.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                }
            _dotTex2.Apply();
            return _dotTex2;
        }
    }
}
