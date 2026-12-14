using System;
using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.A01
{
    /// <summary>
    /// A-01 石象·四时八候（正式版）：
    /// - 8×90s（720s）八候气候平滑过渡（3s 溶解）与对应气候粒子表现（严守 particlesMax=2000）
    /// - S3 门口 3m 迎客：0.5s 内响应迎客光晕、石象微幅作揖缩放与迎客粒子，90s 冷却，并联动 A03 招手
    /// </summary>
    public sealed class A01Installation : ModuleKit
    {
        struct ClimatePreset
        {
            public Color tint;
            public float alpha;
            public float particleRate;
            public Color particleColor;
            public float particleSpeed;
        }

        static readonly Dictionary<string, ClimatePreset> Climates = new Dictionary<string, ClimatePreset>
        {
            { "晴岚", new ClimatePreset { tint = new Color(0.76f, 0.88f, 0.86f), alpha = 0.42f, particleRate = 8f,  particleColor = new Color(0.92f, 0.98f, 0.96f, 0.45f), particleSpeed = 0.08f } },
            { "烟雨", new ClimatePreset { tint = new Color(0.45f, 0.62f, 0.68f), alpha = 0.62f, particleRate = 65f, particleColor = new Color(0.78f, 0.88f, 0.94f, 0.60f), particleSpeed = 0.45f } },
            { "夕照", new ClimatePreset { tint = new Color(0.95f, 0.62f, 0.36f), alpha = 0.58f, particleRate = 12f, particleColor = new Color(1.00f, 0.82f, 0.52f, 0.55f), particleSpeed = 0.06f } },
            { "薰风", new ClimatePreset { tint = new Color(0.68f, 0.85f, 0.62f), alpha = 0.48f, particleRate = 24f, particleColor = new Color(0.88f, 0.96f, 0.72f, 0.50f), particleSpeed = 0.16f } },
            { "秋月", new ClimatePreset { tint = new Color(0.92f, 0.88f, 0.66f), alpha = 0.54f, particleRate = 14f, particleColor = new Color(0.98f, 0.95f, 0.78f, 0.55f), particleSpeed = 0.05f } },
            { "云开", new ClimatePreset { tint = new Color(0.82f, 0.90f, 0.96f), alpha = 0.45f, particleRate = 18f, particleColor = new Color(0.95f, 0.98f, 1.00f, 0.45f), particleSpeed = 0.12f } },
            { "冬雪", new ClimatePreset { tint = new Color(0.80f, 0.88f, 0.95f), alpha = 0.65f, particleRate = 75f, particleColor = new Color(1.00f, 1.00f, 1.00f, 0.75f), particleSpeed = 0.22f } },
            { "晨雾", new ClimatePreset { tint = new Color(0.74f, 0.82f, 0.82f), alpha = 0.55f, particleRate = 30f, particleColor = new Color(0.90f, 0.95f, 0.95f, 0.40f), particleSpeed = 0.05f } }
        };

        int _greets;
        IDisposable _enterCaveSub;
        int _lastEnterCaveRun = -1;
        float _greetAnimUntil = -1f;
        float _greetAnimStart = -1f;
        ParticleSystem _climatePs;
        ParticleSystem _greetPs;

        protected override void OnConfigured()
        {
            base.OnConfigured();
            _enterCaveSub = VenueBus.Subscribe("a03.enterCaveCompleted", OnEnterCaveCompleted);
        }

        // A03 入洞迎客结束：端墙顺其方向切下一幕（按 run 号去重，单次迎客只切一次，不双切）。
        void OnEnterCaveCompleted(VenueEvent e)
        {
            if (e == null || !(e.payload is int)) return;
            int run = (int)e.payload;
            if (run == _lastEnterCaveRun) return;
            _lastEnterCaveRun = run;
            if (Clock == null || Clock.Show == null || Clock.Show.segments == null || Clock.Show.segments.Length == 0) return;
            int next = ((SegmentIndex < 0 ? 0 : SegmentIndex) + 1) % Clock.Show.segments.Length;
            string nextId = Clock.Show.segments[next].id;
            SeekSegment(nextId);
            Log("A03 入洞完成 run=" + run + "，端墙切下一幕 " + nextId);
        }

        protected override void BuildModule()
        {
            AddLayer("象", new Color(0.20f, 0.55f, 0.56f), 1, 0.95f, "A01-01");
            AddLayer("候", new Color(0.82f, 0.74f, 0.48f), 2, 0.45f, "A01-02");
            AddLayer("迎客", new Color(1.00f, 0.96f, 0.84f), 4, 0.0f, "A01-03");

            // 粒子总预算 <= 2000（气候 1200 + 迎客 400）
            _climatePs = CreateParticleEmitter("Climate", 1200, new Color(0.9f, 0.95f, 0.95f, 0.5f), 0.035f, 0.12f, 5.0f);
            if (_climatePs != null) _climatePs.Play();

            _greetPs = CreateParticleEmitter("Greet", 400, new Color(1f, 0.94f, 0.74f, 0.85f), 0.05f, 0.28f, 2.2f);
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment == null) return;
            ClimatePreset preset;
            if (!Climates.TryGetValue(segment.id, out preset))
                preset = Climates["晴岚"];

            SetLayerTint("候", preset.tint);
            FadeLayer("候", true, preset.alpha, 3.0f);

            if (_climatePs != null)
            {
                var main = _climatePs.main;
                main.startColor = preset.particleColor;
                main.startSpeed = preset.particleSpeed;
                var emission = _climatePs.emission;
                emission.rateOverTime = preset.particleRate;
            }
            Log("候：" + segment.id + " local=" + local.ToString("F1") + "s（3s 气候平滑过渡）");
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            if (action != "greet") return;
            _greets++;
            _greetAnimStart = Time.time;
            _greetAnimUntil = Time.time + 3.5f;
            FadeLayer("迎客", true, 0.85f, 0.4f);
            if (_greetPs != null) _greetPs.Emit(60);
            Log("迎客作揖 #" + _greets + "，0.5s 响应（90s 冷却）");
            Publish("greet", _greets);
            VenueBus.Publish("a03.greet", "A01", null);
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            // 迎客动作曲线：前 0.5s 柔和放大微鞠躬，随后 3s 缓缓复原并淡出迎客光晕
            if (_greetAnimUntil > 0f)
            {
                var elapsed = Time.time - _greetAnimStart;
                var norm = Mathf.Clamp01(elapsed / 3.5f);
                var bow = Mathf.Sin(norm * Mathf.PI);
                SetLayerScale("象", 1f + 0.025f * bow);
                SetLayerOffset("象", new Vector3(0f, -0.04f * bow, 0f));

                if (Time.time >= _greetAnimUntil)
                {
                    _greetAnimUntil = -1f;
                    SetLayerScale("象", 1f);
                    SetLayerOffset("象", Vector3.zero);
                    FadeLayer("迎客", false, 0f, 0.8f);
                }
            }
        }

        protected override float CooldownFor(string action)
        {
            return action == "greet" ? 90f : 0f;
        }

        protected override void OnDestroy()
        {
            if (_enterCaveSub != null) _enterCaveSub.Dispose();
            base.OnDestroy();
        }
    }
}
