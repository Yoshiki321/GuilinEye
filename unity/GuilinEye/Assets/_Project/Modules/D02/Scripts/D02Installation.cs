using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.D02
{
    /// <summary>
    /// D-02 花境（正式版）：
    /// - 180s（40/80/40/20s）；每 20s 定时花爆；中央 F2/F5/F8 稀疏光点
    /// - 单人踩踏脚步生花扩散 600mm；跳跃或 3 人同踩触发花爆上升光点并于 2s 内重聚
    /// </summary>
    public sealed class D02Installation : ModuleKit
    {
        int _bursts;
        int _lastAutoBurstBucket = -1;
        float _reformAt = -1f;
        readonly Dictionary<string, float> _dwellAt = new Dictionary<string, float>();
        ParticleSystem _petalPs;

        protected override void BuildModule()
        {
            AddLayer("花境", new Color(0.68f, 0.42f, 0.52f), 1, 0.90f, "D02-01");
            AddLayer("生花", new Color(0.96f, 0.72f, 0.68f), 2, 0.10f, "D02-02");

            // 粒子预算 9000 <= particlesMax(12000)
            _petalPs = CreateParticleEmitter("FlowerBurst", 9000, new Color(1.0f, 0.78f, 0.76f, 0.80f), 0.055f, 0.30f, 2.2f);
            if (_petalPs != null)
            {
                var em = _petalPs.emission;
                em.rateOverTime = 18f;
                _petalPs.Play();
            }
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment != null && segment.id == "D02" && local < 1f)
            {
                _bursts = 0;
                _lastAutoBurstBucket = -1;
            }
            FadeLayer("花境", true, 0.86f, 3.0f);
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            if (Clock == null || Clock.Current == null || Clock.Current.id != "D02") return;
            var local = Clock.SegmentLocal;

            // 每 20s 定时花爆（避开 0s 刚切段瞬间）
            var bucket = (int)(local / 20f);
            if (bucket > 0 && bucket != _lastAutoBurstBucket)
            {
                _lastAutoBurstBucket = bucket;
                if (_petalPs != null) _petalPs.Emit(90);
                Pulse("生花", 1.2f);
            }

            if (_reformAt > 0f && Time.time >= _reformAt)
            {
                _reformAt = -1f;
                SetLayerScale("生花", 1.0f);
                FadeLayer("生花", true, 0.12f, 0.8f);
            }
        }

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            if (e == null) return;
            if (e.type != "presence" && e.type != "count" && e.type != "jump") return;
            var jump = (e.type == "jump" || (e.type == "presence" && e.count >= 3)) && it.jumpBurst;
            if (!jump && IsDwellHeartbeat(e)) return;
            HandleAction(jump ? "jump" : "step", e);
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
            if (action == "jump")
            {
                _bursts++;
                SetLayerScale("生花", 1.14f);
                FadeLayer("生花", true, 0.96f, 0.25f);
                _reformAt = Time.time + 2.0f;
                if (_petalPs != null) _petalPs.Emit(180);
                Publish("jumpBurst", _bursts);
                Log((e != null ? e.zoneId : "-") + " 跳跃/多人花爆：上升光点，2s 重聚（第 " + _bursts + " 次）");
            }
            else if (action == "step")
            {
                FadeLayer("生花", true, 0.72f, 0.25f);
                _reformAt = Time.time + 1.2f;
                if (_petalPs != null) _petalPs.Emit(45);
                Publish("step", e != null ? e.zoneId : "F5");
                Log((e != null ? e.zoneId : "-") + " 脚步生花：以踩点为中心扩散 600mm");
            }
        }
    }
}
