using System;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;
using GuilinEye.Shared;

namespace GuilinEye.Modules.A03
{
    /// <summary>
    /// A-03 古人招手：90s 主循环（75s 待机 + 15s 四段动作）；S3 经 A01 转发 a03.greet，
    /// 立即跳到作揖起手并本地播满 15s，结束后回原循环相位（不重置时钟）。
    /// 迎客冷却 90s（代码 + 配置双保险）；动作结束仅派发一次 a03.enterCaveCompleted（payload = run 号），
    /// 供 A01 切下一幕、A04 在 +4s 后接续。角色层为占位图层，真实剪影接入 ArtSlots 后替换图层内容。
    /// </summary>
    public sealed class A03Installation : ModuleKit
    {
        static readonly string[] PhaseIds = { "作揖", "内指", "让路", "入洞" };

        IDisposable _greetSub;
        bool _greeting;
        float _greetElapsed;
        int _runId;
        int _appliedPhase = -99;
        bool _enterSent;

        protected override void OnConfigured()
        {
            base.OnConfigured();
            _greetSub = VenueBus.Subscribe("a03.greet", e => HandleAction("greet", null));
        }

        protected override void BuildModule()
        {
            // 墨色 23302C 的占位色；正式剪影由 ArtSlots 接入后按四季服色换色。
            var ink = new Color(0.137f, 0.188f, 0.173f);
            AddLayer("古人", ink, 1, 0.92f);
            AddLayer("作揖", new Color(0.45f, 0.52f, 0.48f), 2, 0f);
            AddLayer("内指", new Color(0.55f, 0.50f, 0.42f), 3, 0f);
            AddLayer("让路", new Color(0.42f, 0.48f, 0.55f), 4, 0f);
            AddLayer("入洞", new Color(0.30f, 0.34f, 0.32f), 5, 0f);
        }

        /// <summary>一次迎客后 90s 内不再触发（与 installations.json A03 cooldown 一致）。</summary>
        protected override float CooldownFor(string action)
        {
            return action == "greet" ? 90f : 0f;
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            if (action != "greet") return;
            if (_greeting) return; // 15s 动作中不重启、不延长（冷却门也会先行拦截）
            _greeting = true;
            _greetElapsed = 0f;
            _runId++;
            _enterSent = false;
            _appliedPhase = -99;
            SetState(ModuleState.Interrupted);
            Log("插播迎客开始（跳作揖起手）15s run=" + _runId);
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            if (_greeting)
            {
                _greetElapsed += deltaSeconds;
                int phase = PhaseAt(_greetElapsed);
                if (phase != _appliedPhase) ApplyPhase(phase);
                if (_greetElapsed >= 15f && !_enterSent)
                {
                    _enterSent = true;
                    _greeting = false;
                    VenueBus.Publish("a03.enterCaveCompleted", Id, _runId);
                    Log("迎客结束，派发入洞完成 run=" + _runId + "，回到循环相位");
                    SetState(ModuleState.Active);
                    _appliedPhase = -99;
                    ApplyFromShowSeconds(showSeconds);
                }
                return;
            }

            ApplyFromShowSeconds(showSeconds);
        }

        static int PhaseAt(float t)
        {
            if (t < 4f) return 0;   // 作揖 0-4s
            if (t < 8f) return 1;   // 内指 4-8s
            if (t < 12f) return 2;  // 让路 8-12s
            return 3;               // 入洞 12-15s
        }

        void ApplyFromShowSeconds(float showSeconds)
        {
            float cycle = Clock != null && Clock.Show != null && Clock.Show.cycle > 0f ? Clock.Show.cycle : 90f;
            float t = Mathf.Repeat(showSeconds, cycle);
            int phase = t >= 15f ? -1 : PhaseAt(t); // 15-90s 为静立待机相位
            if (phase == _appliedPhase) return;
            ApplyPhase(phase);
        }

        void ApplyPhase(int phase)
        {
            _appliedPhase = phase;
            SetLayer("古人", true, 0.92f);
            for (int i = 0; i < PhaseIds.Length; i++)
            {
                bool on = i == phase;
                SetLayer(PhaseIds[i], on, on ? 1f : 0f);
            }
            if (phase >= 0)
                VenueBus.Publish("a03.cue", Id, PhaseIds[phase]);
        }

        protected override void OnDestroy()
        {
            if (_greetSub != null) _greetSub.Dispose();
            base.OnDestroy();
        }
    }
}
