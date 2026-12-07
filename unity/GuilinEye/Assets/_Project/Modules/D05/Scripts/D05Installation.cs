using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.D05
{
    /// <summary>
    /// D-05 群蝶（正式版）：
    /// - 60s（20/30/8/2s）；蝶道 3000；踩落花起蝶 3—5 只绕人成环，最多 3 环（单环 12s 自动消散回收）
    /// - 粒子严守 15,000 上限，最后 3s 平滑淡出无缝衔接回 D01
    /// </summary>
    public sealed class D05Installation : ModuleKit
    {
        const int MaxRings = 3;
        const float RingLifeSec = 12f;

        readonly List<float> _ringExpires = new List<float>();
        readonly Dictionary<string, float> _dwellAt = new Dictionary<string, float>();
        ParticleSystem _butterflyPs;
        bool _fadingOut;

        protected override void BuildModule()
        {
            AddLayer("蝶道", new Color(0.70f, 0.55f, 0.72f), 1, 0.90f, "D05-01");
            AddLayer("起蝶", new Color(0.98f, 0.90f, 0.64f), 2, 0.12f, "D05-02");

            // 粒子预算 12000 <= particlesMax(15000)
            _butterflyPs = CreateParticleEmitter("Butterflies", 12000, new Color(1.0f, 0.92f, 0.68f, 0.85f), 0.055f, 0.28f, 3.5f);
            if (_butterflyPs != null)
            {
                var em = _butterflyPs.emission;
                em.rateOverTime = 35f;
                _butterflyPs.Play();
            }
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment != null && segment.id == "D05" && local < 1f)
            {
                _ringExpires.Clear();
                _fadingOut = false;
            }
            FadeLayer("蝶道", true, 0.88f, 3.0f);
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            if (Clock == null || Clock.Current == null || Clock.Current.id != "D05") return;
            var now = Time.time;
            var changed = false;
            for (var i = _ringExpires.Count - 1; i >= 0; i--)
            {
                if (now >= _ringExpires[i]) { _ringExpires.RemoveAt(i); changed = true; }
            }
            if (changed) RefreshRingLayer();

            if (_ringExpires.Count > 0)
            {
                var orbit = new Vector3(Mathf.Cos(showSeconds * 1.8f) * 0.08f, Mathf.Sin(showSeconds * 1.8f) * 0.05f, 0f);
                SetLayerOffset("起蝶", orbit);
            }

            // 最后 3s 平滑溶解收束回 D01，不黑场
            if (!_fadingOut && Clock.SegmentLocal >= 57f)
            {
                _fadingOut = true;
                FadeLayer("起蝶", false, 0f, 2.8f);
                if (_butterflyPs != null)
                {
                    var em = _butterflyPs.emission;
                    em.rateOverTime = 5f;
                }
            }
        }

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            if (e == null) return;
            if (e.type != "presence" && e.type != "count") return;
            if (IsDwellHeartbeat(e)) return;
            HandleAction("step", e);
        }

        bool IsDwellHeartbeat(SensorEvent e)
        {
            if (e == null) return false;
            if (e.type != "presence" && e.type != "count") return false;
            var now = Time.time;
            var key = e.zoneId ?? "";
            float last;
            if (_dwellAt.TryGetValue(key, out last) && now - last < 1.2f) { _dwellAt[key] = now; return true; }
            _dwellAt[key] = now;
            return false;
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            if (action != "step") return;
            var now = Time.time;
            for (var i = _ringExpires.Count - 1; i >= 0; i--)
                if (now >= _ringExpires[i]) _ringExpires.RemoveAt(i);

            if (_ringExpires.Count >= MaxRings)
            {
                Log((e != null ? e.zoneId : "-") + " 蝶环已满 " + MaxRings + " 环，不再叠加");
                return;
            }
            _ringExpires.Add(now + RingLifeSec);
            RefreshRingLayer();
            Pulse("起蝶", 1.0f);
            if (_butterflyPs != null) _butterflyPs.Emit(60);
            Publish("butterflyRing", _ringExpires.Count);
            Log((e != null ? e.zoneId : "-") + " 踩到落花：3—5 只蝶自脚边升起，绕人成环（" + _ringExpires.Count + "/" + MaxRings + "）");
        }

        void RefreshRingLayer()
        {
            var alpha = _ringExpires.Count == 0 ? 0.12f : Mathf.Lerp(0.45f, 0.95f, (float)_ringExpires.Count / MaxRings);
            FadeLayer("起蝶", true, alpha, 0.5f);
        }
    }
}
