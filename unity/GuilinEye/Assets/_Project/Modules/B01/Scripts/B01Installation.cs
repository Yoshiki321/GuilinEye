using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.B01
{
    /// <summary>
    /// B-01 喀斯特·时光消融（正式版）：
    /// - 5×36s 五幕平滑 2s 溶解；T1 长按 3s 滴水万年计数；T2 掠过溶蚀 3s 淡出；
    /// - T3 悬停 0.8s 洞中月随手 X 轴平移并在 8s 内落回；T1+T2+T3 三人不同 ID 同按触发 6s「万年后」彩蛋。
    /// </summary>
    public sealed class B01Installation : ModuleKit
    {
        long _years;
        readonly Dictionary<string, TouchState> _touches = new Dictionary<string, TouchState>();
        readonly Dictionary<string, float> _holdStart = new Dictionary<string, float>();
        readonly Dictionary<string, float> _lastPoint = new Dictionary<string, float>();
        readonly HashSet<string> _triggered = new HashSet<string>();

        float _moonOffsetX;
        float _moonTargetX;
        float _moonResetAt = -1f;
        float _easterEggUntil = -1f;
        float _lastMultiAt = -99f;
        float _lastSweepAt = -99f;
        ParticleSystem _dripPs;
        ParticleSystem _dissolvePs;

        sealed class TouchState
        {
            public string trackingId;
            public float time;
        }

        protected override void BuildModule()
        {
            AddLayer("海底", new Color(0.12f, 0.30f, 0.42f), 1, 0.90f, "B01-01");
            AddLayer("抬升", new Color(0.25f, 0.50f, 0.43f), 2, 0.20f, "B01-02");
            AddLayer("溶蚀", new Color(0.55f, 0.62f, 0.48f), 3, 0.20f, "B01-03");
            AddLayer("天坑", new Color(0.70f, 0.66f, 0.45f), 4, 0.20f, "B01-04");
            AddLayer("万年后", new Color(1.00f, 0.85f, 0.55f), 5, 0.0f);

            // 粒子总预算 5000 <= particlesMax(8000)
            _dripPs = CreateParticleEmitter("Drip", 2000, new Color(0.75f, 0.92f, 1.0f, 0.75f), 0.04f, 0.32f, 2.2f);
            _dissolvePs = CreateParticleEmitter("Dissolve", 3000, new Color(0.95f, 0.90f, 0.70f, 0.65f), 0.045f, 0.18f, 3.0f);
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            var n = Mathf.Clamp(SegmentIndex, 0, 4);
            FadeLayer("海底", true, n == 0 ? 0.92f : 0.16f, 2.0f);
            FadeLayer("抬升", true, n == 1 ? 0.92f : 0.16f, 2.0f);
            FadeLayer("溶蚀", true, n == 2 ? 0.92f : 0.16f, 2.0f);
            FadeLayer("天坑", true, n == 3 ? 0.92f : 0.18f, 2.0f);
            if (_easterEggUntil < 0f)
                FadeLayer("万年后", n == 4, n == 4 ? 0.88f : 0.0f, 2.0f);
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            switch (action)
            {
                case "counter":
                    _years += 10000;
                    Pulse("抬升", 0.9f);
                    if (_dripPs != null) _dripPs.Emit(45);
                    Publish("counter", _years);
                    Log("T1 长按 3s：每滴 1 万年，累计 " + _years + " 年");
                    break;
                case "dissolve":
                    Pulse("溶蚀", 3.0f);
                    if (_dissolvePs != null) _dissolvePs.Emit(70);
                    Publish("dissolve", e != null ? e.x : 0f);
                    Log("T2 掠过：CaCO₃+H₂O+CO₂⇌Ca(HCO₃)₂，200mm，3s 淡出");
                    break;
                case "moon":
                    // T3 区 x=4900-5800mm，映射为洞中月水平偏移（±0.45m），8s 内落回
                    var norm = (e != null && e.hasPosition) ? Mathf.Clamp01((e.x - 4900f) / 900f) : 0.5f;
                    _moonTargetX = (norm - 0.5f) * 0.9f;
                    _moonResetAt = Time.time + 8.0f;
                    Pulse("天坑", 0.8f);
                    Publish("moon", _moonTargetX);
                    Log("T3 悬停 0.8s：月随手水平移动（偏移 " + _moonTargetX.ToString("F2") + "m），8s 落回");
                    break;
                case "easterEgg.future":
                    _easterEggUntil = Time.time + 6.0f;
                    FadeLayer("万年后", true, 0.96f, 1.2f);
                    if (_dissolvePs != null) _dissolvePs.Emit(160);
                    Publish("easterEgg.future", _years);
                    Log("三人同时长按：彩蛋「万年后」，象山被溶穿（持续 6s）");
                    break;
            }
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            if (_moonResetAt > 0f && Time.time >= _moonResetAt)
            {
                _moonResetAt = -1f;
                _moonTargetX = 0f;
            }
            if (!Mathf.Approximately(_moonOffsetX, _moonTargetX))
            {
                var speed = _moonResetAt > 0f ? 4.0f : 0.9f;
                _moonOffsetX = Mathf.Lerp(_moonOffsetX, _moonTargetX, Mathf.Clamp01(deltaSeconds * speed));
                if (Mathf.Abs(_moonOffsetX - _moonTargetX) < 0.002f) _moonOffsetX = _moonTargetX;
                SetLayerOffset("天坑", new Vector3(_moonOffsetX, 0f, 0f));
            }

            if (_easterEggUntil > 0f && Time.time >= _easterEggUntil)
            {
                _easterEggUntil = -1f;
                var inLast = Mathf.Clamp(SegmentIndex, 0, 4) == 4;
                FadeLayer("万年后", inLast, inLast ? 0.88f : 0.0f, 1.5f);
            }
        }

        protected override void OnSensorLeave(InteractionConfig it, SensorEvent e)
        {
            if (e == null || it == null) return;
            var tid = string.IsNullOrEmpty(e.trackingId) ? "" : e.trackingId;
            var zone = string.IsNullOrEmpty(it.zone) ? e.zoneId : it.zone;
            if (!string.IsNullOrEmpty(zone)) _touches.Remove(zone);
            ClearTracking(zone, tid);
        }

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            if (e == null || it == null) return;
            var tid = string.IsNullOrEmpty(e.trackingId) ? "" : e.trackingId;
            var zone = string.IsNullOrEmpty(it.zone) ? e.zoneId : it.zone;
            if (e.type != "point") return;

            if (it.type == "multiTouch")
            {
                if (!string.IsNullOrEmpty(zone))
                    _touches[zone] = new TouchState { trackingId = tid, time = Time.time };
                var now = Time.time;
                var all = it.zones != null && it.zones.Length > 0;
                var ids = new HashSet<string>();
                if (it.zones != null)
                {
                    foreach (var z in it.zones)
                    {
                        var t = _touches.ContainsKey(z) ? _touches[z] : null;
                        if (t == null || now - t.time > 2f || string.IsNullOrEmpty(t.trackingId)) { all = false; break; }
                        ids.Add(t.trackingId);
                    }
                }
                if (all && ids.Count == it.zones.Length && Time.time - _lastMultiAt >= 8f)
                {
                    _lastMultiAt = Time.time;
                    _touches.Clear();
                    HandleAction(it.action, e);
                }
                return;
            }

            if (it.gesture == "longpress" || it.gesture == "hover")
            {
                var hold = it.gesture == "hover" && it.hover > 0f
                    ? it.hover
                    : (it.hold > 0f ? it.hold : (it.gesture == "longpress" ? 3f : 0.8f));
                var key = zone + "|" + tid;
                float last;
                if (_lastPoint.TryGetValue(key, out last) && Time.time - last > 0.45f)
                {
                    _holdStart.Remove(key);
                    _triggered.Remove(key);
                }
                _lastPoint[key] = Time.time;

                if (_triggered.Contains(key)) return;
                float start;
                if (!_holdStart.TryGetValue(key, out start)) { _holdStart[key] = Time.time; return; }
                if (Time.time - start < hold) return;
                _holdStart.Remove(key);
                _triggered.Add(key);
                HandleAction(it.action, e);
                return;
            }

            // 雷达持续按住时每隔几帧就有一点，掠过动作必须限频，否则一次经过会刷屏。
            if (it.gesture == "sweep")
            {
                if (Time.time - _lastSweepAt < 1.2f) return;
                _lastSweepAt = Time.time;
                HandleAction(it.action, e);
                return;
            }
            base.HandleSensor(it, e);
        }

        void ClearTracking(string zone, string tid)
        {
            var prefix = zone + "|" + tid;
            _holdStart.Remove(prefix);
            _lastPoint.Remove(prefix);
            _triggered.Remove(prefix);
        }
    }
}
