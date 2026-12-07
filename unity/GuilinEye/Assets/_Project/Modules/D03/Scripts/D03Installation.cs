using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.D03
{
    /// <summary>
    /// D-03 月升（正式版）：
    /// - 180s（160s 升月 + 最后 20s 静止定格）；满月 4200mm；全场严格 60% 亮度（镜面再降 30—40%）
    /// - 踩踏 F4/F5/F6 碎裂月影；三人同踩（3 区或 count>=3）触发 8s 内加速上升 1/3
    /// </summary>
    public sealed class D03Installation : ModuleKit
    {
        const float MaxHallBrightness = 0.60f;
        const float RiseDurationSec = 160f;
        const float BoostDurationSec = 8f;

        readonly Dictionary<string, float> _feet = new Dictionary<string, float>();
        readonly Dictionary<string, float> _dwellAt = new Dictionary<string, float>();
        bool _boosted;
        float _boostStart = -1f;
        float _extraRise;
        ParticleSystem _moonPs;

        protected override void BuildModule()
        {
            AddLayer("月", new Color(0.94f, 0.90f, 0.73f), 1, MaxHallBrightness, "D03-01");
            AddLayer("月影", new Color(0.80f, 0.82f, 0.78f), 2, 0.12f, "D03-02");

            // 粒子预算 3000 <= particlesMax(4000)
            _moonPs = CreateParticleEmitter("MoonShimmer", 3000, new Color(0.96f, 0.94f, 0.80f, 0.55f), 0.045f, 0.12f, 2.8f);
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment != null && segment.id == "D03" && local < 1f)
            {
                _boosted = false;
                _boostStart = -1f;
                _extraRise = 0f;
                _feet.Clear();
            }
            FadeLayer("月", true, MaxHallBrightness, 3.0f);
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            if (Clock == null || Clock.Current == null || Clock.Current.id != "D03") return;
            var local = Clock.SegmentLocal;

            if (_boosted && _boostStart > 0f)
            {
                var bk = Mathf.Clamp01((Time.time - _boostStart) / BoostDurationSec);
                _extraRise = Mathf.SmoothStep(0f, 0.3333f, bk);
            }

            // 0—160s 升月，160—180s 静止定格 20s；叠加三人同踩额外 +1/3 高度，封顶 1.0
            var baseRise = Mathf.Clamp01(local / RiseDurationSec);
            var totalRise = Mathf.Clamp01(baseRise + _extraRise);
            SetLayerOffset("月", new Vector3(0f, Mathf.Lerp(-0.45f, 0.35f, totalRise), 0f));
        }

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            if (e == null) return;
            if (e.type != "presence" && e.type != "count") return;
            // 站立心跳只续“这只脚还在这里”的时间戳，不重复计一次踩踏。
            if (IsDwellHeartbeat(e))
            {
                if (e != null && !string.IsNullOrEmpty(e.zoneId)) _feet[e.zoneId] = Time.time;
                return;
            }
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
            if (action != "step" || e == null || string.IsNullOrEmpty(e.zoneId)) return;
            _feet[e.zoneId] = Time.time;
            Pulse("月影", 0.45f);
            if (_moonPs != null) _moonPs.Emit(35);
            Log(e.zoneId + " 踩下：月影碎为涟漪；抬脚又合");

            var together = 0;
            foreach (var z in _feet.Keys)
                if (Time.time - _feet[z] < 2f) together++;
            if (!_boosted && e.count >= 3) together = Mathf.Max(together, 3);
            if (together >= 3 && !_boosted)
            {
                _boosted = true;
                _boostStart = Time.time;
                if (_moonPs != null) _moonPs.Emit(120);
                Publish("threeTogether", 0.3333f);
                Log("三人同踩：月升加速，8s 内上升 1/3");
            }
        }
    }
}
