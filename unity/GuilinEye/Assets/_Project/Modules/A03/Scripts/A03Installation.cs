using System;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;
using GuilinEye.Shared;

namespace GuilinEye.Modules.A03
{
    /// <summary>
    /// A-03 古人招手（正式版）：
    /// - 60s 循环（前 15s 四段动作：作揖 4s / 内指 4s / 让路 4s / 入洞 3s；15—60s 静候）
    /// - S3 触发或联动 a03.greet 时立即中断当前相位、插播 15s 迎客作揖演出，结束后精准恢复原 60s 循环相位
    /// </summary>
    public sealed class A03Installation : ModuleKit
    {
        IDisposable _greetSub;
        float _interruptStart = -1f;
        float _interruptUntil = -1f;
        double _savedCycleSeconds;
        string _currentPose = "";

        protected override void OnConfigured()
        {
            base.OnConfigured();
            _greetSub = VenueBus.Subscribe("a03.greet", e => HandleAction("greet", null));
        }

        protected override void BuildModule()
        {
            // 墨色基准 #23302C
            AddLayer("古人", new Color(0.14f, 0.19f, 0.17f), 1, 0.92f, "A03-01");
            AddLayer("作揖", new Color(1.00f, 0.92f, 0.72f), 2, 0.0f, "A03-02");
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment == null || _interruptUntil > 0f) return;
            _currentPose = segment.id;
            if (segment.id == "作揖") FadeLayer("作揖", true, 0.78f, 0.4f);
            else if (segment.id == "内指") FadeLayer("作揖", true, 0.45f, 0.4f);
            else if (segment.id == "让路") FadeLayer("作揖", true, 0.25f, 0.4f);
            else FadeLayer("作揖", false, 0f, 0.5f);
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            if (action != "greet") return;
            if (Time.time < _interruptUntil) return;

            _savedCycleSeconds = Clock != null ? Clock.ShowSeconds : 0.0;
            if (Clock != null) Clock.SetPaused(true);
            _interruptStart = Time.time;
            _interruptUntil = Time.time + 15f;
            SetState(ModuleState.Interrupted);
            FadeLayer("古人", true, 0.96f, 0.35f);
            FadeLayer("作揖", true, 0.88f, 0.35f);
            Publish("greet.interrupt", _savedCycleSeconds);
            Log("插播作揖迎客 15s（保存原相位 " + _savedCycleSeconds.ToString("F1") + "s），动作结束回 60s 循环");
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            if (_interruptUntil > 0f)
            {
                var elapsed = Time.time - _interruptStart;
                ApplyPoseCurve(elapsed);
                if (Time.time >= _interruptUntil)
                {
                    _interruptUntil = -1f;
                    _interruptStart = -1f;
                    SetLayerOffset("古人", Vector3.zero);
                    SetLayerScale("古人", 1f);
                    FadeLayer("作揖", false, 0f, 0.5f);
                    if (Clock != null)
                    {
                        Clock.Seek(_savedCycleSeconds);
                        Clock.SetPaused(false);
                    }
                    SetState(ModuleState.Active);
                    Log("插播结束，精准恢复 60s 循环相位 " + _savedCycleSeconds.ToString("F1") + "s");
                }
                return;
            }

            // 正常 60s 循环：前 15s 执行四段动作，15—60s 静候微呼吸
            var cycleT = showSeconds % 60f;
            if (cycleT < 15f)
            {
                ApplyPoseCurve(cycleT);
            }
            else
            {
                var breath = Mathf.Sin((cycleT - 15f) * 1.1f) * 0.012f;
                SetLayerOffset("古人", new Vector3(0f, breath, 0f));
                SetLayerScale("古人", 1f);
                if (_currentPose != "静候")
                {
                    _currentPose = "静候";
                    FadeLayer("古人", true, 0.72f, 1.0f);
                    FadeLayer("作揖", false, 0f, 0.6f);
                }
            }
        }

        void ApplyPoseCurve(float t)
        {
            if (t < 4f)
            {
                // 0-4s 作揖：柔和微俯
                var k = Mathf.Sin(Mathf.Clamp01(t / 4f) * Mathf.PI);
                SetLayerOffset("古人", new Vector3(0f, -0.04f * k, 0f));
                SetLayerScale("古人", 1f + 0.03f * k);
            }
            else if (t < 8f)
            {
                // 4-8s 内指：略向洞门右侧指引
                var k = Mathf.SmoothStep(0f, 1f, (t - 4f) / 4f);
                SetLayerOffset("古人", new Vector3(0.06f * k, 0f, 0f));
                SetLayerScale("古人", 1f);
            }
            else if (t < 12f)
            {
                // 8-12s 让路：侧移让出通行视线
                var k = Mathf.SmoothStep(0f, 1f, (t - 8f) / 4f);
                SetLayerOffset("古人", new Vector3(Mathf.Lerp(0.06f, -0.08f, k), 0f, 0f));
                SetLayerScale("古人", 1f);
            }
            else
            {
                // 12-15s 入洞：移向洞门并淡隐收势
                var k = Mathf.SmoothStep(0f, 1f, (t - 12f) / 3f);
                SetLayerOffset("古人", new Vector3(Mathf.Lerp(-0.08f, 0.16f, k), 0f, 0f));
                SetLayerScale("古人", Mathf.Lerp(1f, 0.90f, k));
            }
        }

        protected override void OnDestroy()
        {
            if (_greetSub != null) _greetSub.Dispose();
            base.OnDestroy();
        }
    }
}
