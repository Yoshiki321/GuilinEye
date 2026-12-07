using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.D04
{
    /// <summary>
    /// D-04 山生（正式版）：
    /// - 180s（50/60/40/30s）；象高 2600、壁面 3600；脚步划开江纹留发光水线（10s 合拢），花苞升起 400mm
    /// - 九块同踩或红外 count>=3 近似触发 5s 象身光粒全亮演出
    /// </summary>
    public sealed class D04Installation : ModuleKit
    {
        const float WaterLineLifeSec = 10f;

        readonly Dictionary<string, float> _lines = new Dictionary<string, float>();
        readonly Dictionary<string, float> _dwellAt = new Dictionary<string, float>();
        float _lastAll = -999f;
        float _fullGlowUntil = -1f;
        ParticleSystem _waterPs;

        protected override void BuildModule()
        {
            AddLayer("江面", new Color(0.13f, 0.35f, 0.45f), 1, 0.90f, "D04-01");
            AddLayer("水线", new Color(0.72f, 0.90f, 0.92f), 2, 0.10f, "D04-02");

            // 粒子预算 7000 <= particlesMax(9000)
            _waterPs = CreateParticleEmitter("RiverGlowLine", 7000, new Color(0.76f, 0.95f, 0.98f, 0.80f), 0.05f, 0.22f, 2.5f);
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment != null && segment.id == "D04" && local < 1f)
            {
                _lines.Clear();
                _fullGlowUntil = -1f;
            }
            FadeLayer("江面", true, 0.90f, 3.0f);
        }

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            if (e == null) return;
            if (e.type != "presence" && e.type != "count") return;
            if (IsDwellHeartbeat(e))
            {
                if (e != null && !string.IsNullOrEmpty(e.zoneId)) _lines[e.zoneId] = Time.time;
                return;
            }
            HandleAction("swipe", e);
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
            if (action != "swipe" || e == null || string.IsNullOrEmpty(e.zoneId)) return;
            _lines[e.zoneId] = Time.time;
            Pulse("水线", 0.7f);
            if (_waterPs != null) _waterPs.Emit(45);

            if (e.count >= 3)
            {
                TriggerElephantFull("红外 " + e.count + " 人 @" + e.zoneId + " 近似触发");
            }
            else
            {
                Publish("waterLine", e.zoneId);
                Log(e.zoneId + " 划开江纹：留发光水线，花苞顺水线升起至 400mm；10s 合拢");
            }
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            var now = Time.time;
            var recent = 0;
            foreach (var kv in _lines)
                if (now - kv.Value <= WaterLineLifeSec) recent++;

            if (_fullGlowUntil > 0f && now >= _fullGlowUntil)
            {
                _fullGlowUntil = -1f;
                FadeLayer("水线", true, recent > 0 ? 0.45f : 0.10f, 1.2f);
            }
            else if (_fullGlowUntil < 0f)
            {
                var targetA = recent == 0 ? 0.10f : Mathf.Lerp(0.32f, 0.78f, recent / 9f);
                SetLayerOffset("水线", new Vector3(0f, recent > 0 ? 0.04f : 0f, 0f));
                if (recent == 0) FadeLayer("水线", true, targetA, 0.8f);
            }

            if (recent >= 9 && now - _lastAll > 5f)
                TriggerElephantFull("九块同踩");
        }

        void TriggerElephantFull(string reason)
        {
            _lastAll = Time.time;
            _fullGlowUntil = Time.time + 5.0f;
            FadeLayer("水线", true, 0.98f, 0.4f);
            if (_waterPs != null) _waterPs.Emit(200);
            Publish("elephantFull", reason);
            Log(reason + "：江面完整、象身光粒全亮（持续 5s）");
        }
    }
}
