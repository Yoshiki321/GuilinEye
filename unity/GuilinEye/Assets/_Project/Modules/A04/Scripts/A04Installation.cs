using System;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.A04
{
    /// <summary>
    /// A-04 古人入卷（正式版）：
    /// - 每 3min（180s）一轮 20s 演出：行走 12s（3.2m）→ 招手 4s → 入壁 4s；中缝融合带不透明度上限 85%
    /// - R1 T1 进入点触发（180s 冷却）：定位至游客侧后方 1.5m 招手一次后伴随墨粒隐入石壁
    /// </summary>
    public sealed class A04Installation : ModuleKit
    {
        const float MaxBlendAlpha = 0.85f;

        int _runs;
        float _branchUntil = -1f;
        float _branchStart = -1f;
        float _branchTargetX;
        string _activePhase = "";
        ParticleSystem _inkPs;

        // A03 入洞事件接续：+4s 起本地 20s 时间轴（优先于 180s 循环行走相位）。
        IDisposable _enterCaveSub;
        int _lastEnterCaveRun = -1;
        float _eventStartAt = -1f;
        float _eventElapsed = -1f;
        int _eventPhase = -1;

        protected override void OnConfigured()
        {
            base.OnConfigured();
            _enterCaveSub = VenueBus.Subscribe("a03.enterCaveCompleted", OnEnterCaveCompleted);
        }

        void OnEnterCaveCompleted(VenueEvent e)
        {
            if (e == null || !(e.payload is int)) return;
            int run = (int)e.payload;
            if (run == _lastEnterCaveRun) return;
            _lastEnterCaveRun = run;
            _eventStartAt = Time.time + 4f;
            Log("收到 A03 入洞完成 run=" + run + "，4s 后北墙左端起卷");
        }

        void AdvanceEventTimeline(float deltaSeconds)
        {
            _eventElapsed += deltaSeconds;
            float t = _eventElapsed;
            if (t < 12f)
            {
                var x = Mathf.Lerp(-1.6f, 1.6f, Mathf.Clamp01(t / 12f));
                SetLayerOffset("卷", new Vector3(x * 0.15f, 0f, 0f));
            }
            int phase = t < 12f ? 0 : (t < 16f ? 1 : 2);
            if (phase != _eventPhase)
            {
                _eventPhase = phase;
                if (phase == 0)
                {
                    FadeLayer("卷", true, MaxBlendAlpha, 0.6f);
                    FadeLayer("入卷", false, 0f, 0.4f);
                }
                else if (phase == 1)
                {
                    FadeLayer("入卷", true, MaxBlendAlpha, 0.4f);
                }
                else
                {
                    FadeLayer("入卷", false, 0f, 1.8f);
                    if (_inkPs != null) _inkPs.Emit(45);
                    Log("入卷事件时间轴入壁：墨粒释放");
                }
            }
            if (t >= 20f)
            {
                _eventElapsed = -1f;
                _eventPhase = -1;
                SetLayerOffset("卷", Vector3.zero);
                Log("入卷事件时间轴结束（20s）");
            }
        }

        protected override void BuildModule()
        {
            AddLayer("卷", new Color(0.42f, 0.55f, 0.40f), 1, MaxBlendAlpha, "A04-01");
            AddLayer("入卷", new Color(1.00f, 0.95f, 0.75f), 2, 0.0f, "A04-02");

            // 粒子预算 600 <= particlesMax(800)
            _inkPs = CreateParticleEmitter("InkFade", 600, new Color(0.88f, 0.92f, 0.82f, 0.65f), 0.04f, 0.14f, 2.4f);
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment == null) return;
            if (segment.id == "行走") _runs++;
            _activePhase = segment.id;
            if (segment.id == "行走")
            {
                FadeLayer("卷", true, MaxBlendAlpha, 0.6f);
                FadeLayer("入卷", false, 0f, 0.4f);
            }
            else if (segment.id == "招手")
            {
                FadeLayer("入卷", true, MaxBlendAlpha, 0.4f);
            }
            else if (segment.id == "入壁")
            {
                FadeLayer("入卷", false, 0f, 1.8f);
                if (_inkPs != null) _inkPs.Emit(45);
            }
            Log("卷轴段：" + segment.id + "（第 " + _runs + " 轮）");
        }

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            // A04 由 T1 进入点触发；只接受 point/presence，不让 leave 再触发一次。
            if (e == null || (e.type != "point" && e.type != "presence")) return;
            base.HandleSensor(it, e);
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            if (action != "greetAt15m" && action != "a04.presence") return;
            _branchStart = Time.time;
            _branchUntil = Time.time + 8.0f; // 4s 侧后方招手 + 4s 隐入石壁

            // 根据触发点 X（mm）推算侧后方 1.5m 在 B-NORTH(0-4000mm) 中的局部偏移（米）
            var visitorMm = (e != null && e.hasPosition) ? Mathf.Clamp(e.x, 0f, 4000f) : 3500f;
            var greetMm = Mathf.Clamp(visitorMm - 1500f, 300f, 3700f);
            _branchTargetX = (greetMm - 2000f) * CanvasMapper.MmToMeter;

            SetLayerOffset("入卷", new Vector3(_branchTargetX, 0f, 0f));
            FadeLayer("入卷", true, MaxBlendAlpha, 0.45f);
            if (_inkPs != null) _inkPs.Emit(50);
            Publish("greetAt15m", greetMm);
            Log("R1 存在检测：行至侧后方 1.5m（x=" + Mathf.RoundToInt(greetMm) + "mm）招手一次后隐入石壁（第 " + _runs + " 轮）");
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            // A03 入洞 +4s 接续的 20s 事件时间轴优先于循环行走相位。
            if (_eventStartAt >= 0f && Time.time >= _eventStartAt && _eventElapsed < 0f)
            {
                _eventStartAt = -1f;
                _eventElapsed = 0f;
                _eventPhase = -1;
                Log("古人入卷事件时间轴开始（20s）");
            }
            if (_eventElapsed >= 0f)
            {
                AdvanceEventTimeline(deltaSeconds);
                return;
            }

            // 优先执行 R1 触发的 8s 迎客分支（4s 招手 + 4s 隐入石壁）
            if (_branchUntil > 0f)
            {
                var elapsed = Time.time - _branchStart;
                if (elapsed < 4f)
                {
                    var wave = Mathf.Sin(elapsed * 3.2f) * 0.03f;
                    SetLayerOffset("入卷", new Vector3(_branchTargetX + wave, 0f, 0f));
                    SetLayerScale("入卷", 1f + 0.02f * Mathf.Sin(elapsed * Mathf.PI * 0.5f));
                }
                else
                {
                    var k = Mathf.Clamp01((elapsed - 4f) / 4f);
                    SetLayerOffset("入卷", new Vector3(_branchTargetX, 0.08f * k, 0f));
                    SetLayerScale("入卷", Mathf.Lerp(1f, 0.88f, k));
                    if (k > 0.1f && k < 0.25f) FadeLayer("入卷", false, 0f, 2.5f);
                }

                if (Time.time >= _branchUntil)
                {
                    _branchUntil = -1f;
                    SetLayerOffset("入卷", Vector3.zero);
                    SetLayerScale("入卷", 1f);
                    FadeLayer("入卷", false, 0f, 0.6f);
                }
                return;
            }

            // 180s 循环内前 20s 定时行经 3.2m（-1.6m -> +1.6m），20-180s 隐入画卷
            var cycleT = showSeconds % 180f;
            if (cycleT < 12f)
            {
                var x = Mathf.Lerp(-1.6f, 1.6f, cycleT / 12f);
                SetLayerOffset("卷", new Vector3(x * 0.15f, 0f, 0f));
            }
            else if (cycleT < 20f)
            {
                SetLayerOffset("卷", new Vector3(0.24f, 0f, 0f));
            }
            else if (_activePhase != "隐壁")
            {
                _activePhase = "隐壁";
                SetLayerOffset("卷", Vector3.zero);
                FadeLayer("入卷", false, 0f, 1.0f);
            }
        }

        protected override void OnDestroy()
        {
            if (_enterCaveSub != null) _enterCaveSub.Dispose();
            base.OnDestroy();
        }
    }
}
