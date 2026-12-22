using System;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;
using GuilinEye.Shared;

namespace GuilinEye.Modules.A03
{
    /// <summary>A-03 古人招手（合并原 A04 入卷）：60s 四段循环（作揖/内指/让路/入洞），
    /// S3 迎客触发作揖插播 15s；T1 触发后行至来人侧后方 1.5m 招手一次并没入石壁（入卷一程）。
    /// 角色为水墨剪影帧序列小样（运行时生成三姿态 + 行走两帧），正式素材替换生成函数即可。</summary>
    public sealed class A03Installation : ModuleKit
    {
        const float GroundY = 0.6f;   // A03-ROLE 区下缘（画布 mm 600）
        const float HomeX = 1.7f;     // 洞口西侧起点
        const float GateX = 3.0f;     // 水月洞前停步点（2600—3400 区）
        const float FigureH = 1.5f;

        IDisposable _greetSub;
        float _interruptUntil = -1f;
        float _scrollUntil = -1f;
        float _scrollStartAt;
        float _scrollFromX, _scrollTargetX;

        SpriteRenderer _figure;
        Sprite _bow, _wave, _sideA, _sideB;
        float _figScale = 1f;

        protected override void OnConfigured()
        {
            base.OnConfigured();
            _greetSub = VenueBus.Subscribe("a03.greet", e => HandleAction("greet", null));
        }

        protected override void BuildModule()
        {
            AddLayer("古人", new Color(0.34f, 0.56f, 0.43f), 1, 0.9f);
            AddLayer("作揖", new Color(1f, 0.92f, 0.72f), 2, 0.18f);
            BuildFigure();
            if (Marker != null) Marker.Set(VenueStatus.Simulated);
        }

        void BuildFigure()
        {
            _bow = MakePose(0);
            _wave = MakePose(1);
            _sideA = MakePose(2);
            _sideB = MakePose(3);
            var go = new GameObject("AncientFigure");
            go.transform.SetParent(transform, false);
            _figure = go.AddComponent<SpriteRenderer>();
            _figure.sprite = _bow;
            _figure.sortingOrder = 10;
            _figScale = FigureH / 5.12f;
            go.transform.localScale = new Vector3(_figScale, _figScale, 1f);
            PlaceX(HomeX);
        }

        void PlaceX(float x)
        {
            if (_figure == null) return;
            var p = _figure.transform.localPosition;
            _figure.transform.localPosition = new Vector3(x, GroundY + FigureH * 0.5f, 0.05f);
        }

        void SetPose(Sprite s, bool flip, float alpha)
        {
            if (_figure == null || s == null) return;
            _figure.sprite = s;
            _figure.enabled = alpha > 0.01f;
            var c = _figure.color;
            c.a = Mathf.Clamp01(alpha);
            _figure.color = c;
            var sc = _figure.transform.localScale;
            _figure.transform.localScale = new Vector3(flip ? -_figScale : _figScale, sc.y, 1f);
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            if (action == "greet")
            {
                if (Time.time < _interruptUntil) return;
                _interruptUntil = Time.time + 15f;
                SetState(ModuleState.Interrupted);
                Pulse("作揖", 1.2f);
                Log("插播作揖迎客 15s，动作结束回 60s 循环相位");
                return;
            }
            if (action == "a04.presence")
            {
                if (_scrollUntil > Time.time) return;
                _scrollStartAt = Time.time;
                _scrollUntil = Time.time + 20f;
                _scrollFromX = _figure != null ? _figure.transform.localPosition.x : HomeX;
                _scrollTargetX = e != null && e.hasPosition
                    ? Mathf.Clamp(e.x * 0.001f - 1.5f, 2.0f, 4.6f)
                    : 3.4f;
                Log("入卷一程：行至来人侧后方 1.5m（x=" + _scrollTargetX.ToString("F1") + "）招手后没入石壁");
            }
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            if (_interruptUntil > 0f && Time.time > _interruptUntil)
            {
                _interruptUntil = -1f;
                SetState(ModuleState.Active);
                Log("插播结束，回到循环相位");
            }
            if (_figure == null) return;
            if (_scrollUntil > Time.time) { TickScroll(); return; }
            if (_interruptUntil > Time.time) { SetPose(_bow, false, 1f); return; }
            if (Clock == null || Clock.Current == null) return;
            var seg = Clock.Current;
            var local = Clock.SegmentLocal;
            var k = seg.dur > 0.01f ? Mathf.Clamp01(local / seg.dur) : 1f;
            switch (seg.id)
            {
                case "作揖":
                    SetPose(_bow, false, 1f); PlaceX(HomeX); break;
                case "内指":
                    SetPose(_wave, false, 1f); PlaceX(HomeX); break;
                case "让路":
                    SetPose(Time.time * 6f % 2f < 1f ? _sideA : _sideB, false, 1f);
                    PlaceX(Mathf.Lerp(HomeX, GateX, k)); break;
                case "入洞":
                    SetPose(_sideA, true, 1f - k); PlaceX(GateX); break;
            }
        }

        void TickScroll()
        {
            var el = Time.time - _scrollStartAt;
            if (el < 12f)
            {
                SetPose(Time.time * 6f % 2f < 1f ? _sideA : _sideB, false, 1f);
                PlaceX(Mathf.Lerp(_scrollFromX, _scrollTargetX, el / 12f));
            }
            else if (el < 16f)
            {
                PlaceX(_scrollTargetX);
                SetPose(_wave, false, 1f);
            }
            else
            {
                var k = Mathf.Clamp01((el - 16f) / 4f);
                PlaceX(_scrollTargetX);
                SetPose(_sideA, true, 1f - k);
            }
            if (Time.time >= _scrollUntil)
            {
                _scrollUntil = -1f;
                Log("入卷毕，回到 60s 引导循环");
            }
        }

        protected override void OnDestroy()
        {
            if (_greetSub != null) _greetSub.Dispose();
            base.OnDestroy();
        }

        // ---- 水墨剪影小样生成（256x512，墨色实心 + 软边邻近采样由 Bilinear 过滤完成）----

        static Sprite MakePose(int pose)
        {
            const int W = 256, H = 512;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            var ink = new Color(0.015f, 0.025f, 0.02f, 0.97f);
            var clear = new Color(0f, 0f, 0f, 0f);
            var lean = pose == 0 ? 0.22f : 0f;

            Vector2[] robe;
            Vector2 headC;
            float headR;
            var armSegs = new System.Collections.Generic.List<float[]>(); // [x1,y1,x2,y2,width]

            if (pose == 2 || pose == 3)
            {
                var sway = pose == 2 ? 1f : -1f;
                robe = new[]
                {
                    new Vector2(78 - sway * 10, 26), new Vector2(178 + sway * 10, 26),
                    new Vector2(154, 385), new Vector2(104, 385)
                };
                headC = new Vector2(140, 425); headR = 25f;
                armSegs.Add(new float[] { 138, 368, 164, 272, 24 });
                armSegs.Add(new float[] { 116, 366, 102, 284, 19 });
            }
            else
            {
                robe = new[]
                {
                    new Vector2(52, 22), new Vector2(204, 22),
                    new Vector2(170, 388), new Vector2(86, 388)
                };
                headC = new Vector2(128, 426); headR = 27f;
                if (pose == 0)
                {
                    armSegs.Add(new float[] { 98, 372, 124, 298, 30 });
                    armSegs.Add(new float[] { 160, 372, 142, 292, 30 });
                }
                else
                {
                    armSegs.Add(new float[] { 164, 370, 208, 430, 26 });
                    armSegs.Add(new float[] { 200, 428, 194, 490, 24 });
                    armSegs.Add(new float[] { 94, 370, 84, 266, 28 });
                }
            }

            for (int y = 0; y < H; y++)
            {
                var shift = lean * Mathf.Max(0f, y - 160) ;
                for (int x = 0; x < W; x++)
                {
                    var sx = x - shift;
                    var sy = (float)y;
                    var inside = InPoly(sx, sy, robe)
                        || (sx - headC.x) * (sx - headC.x) + (sy - headC.y) * (sy - headC.y) <= headR * headR
                        || (sx - (headC.x + 2)) * (sx - (headC.x + 2)) + (sy - (headC.y + 34)) * (sy - (headC.y + 34)) <= 11f * 11f;
                    if (!inside)
                    {
                        foreach (var a in armSegs)
                        {
                            if (DistSeg(sx, sy, a[0], a[1], a[2], a[3]) <= a[4] * 0.5f) { inside = true; break; }
                        }
                    }
                    tex.SetPixel(x, y, inside ? ink : clear);
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), 100f);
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

        static float DistSeg(float px, float py, float x1, float y1, float x2, float y2)
        {
            var dx = x2 - x1; var dy = y2 - y1;
            var len2 = dx * dx + dy * dy;
            var t = len2 > 0f ? Mathf.Clamp01(((px - x1) * dx + (py - y1) * dy) / len2) : 0f;
            var cx = x1 + dx * t; var cy = y1 + dy * t;
            return Mathf.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy));
        }
    }
}
