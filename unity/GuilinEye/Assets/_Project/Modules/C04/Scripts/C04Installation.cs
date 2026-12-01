using System;
using UnityEngine;
using GuilinEye.Core;

namespace GuilinEye.Modules.C04
{
    /// <summary>
    /// C-04 千人共绘（正式版）：
    /// - 每 30min（1800s）内 0—12min（720s）接管东墙主体层，并广播 c04.window 通知 C03 协同
    /// - 18 格（6×3）长卷；每日上限 500 幅；每 5min（300s）执行一次 8s 收拢动画；结束前 120s 预警
    /// </summary>
    public sealed class C04Installation : ModuleKit
    {
        const int DailyMax = 500;
        const float PeriodSec = 1800f;
        const float WindowDurSec = 720f;
        const float CollapseEverySec = 300f;
        const float CollapseDurSec = 8f;
        const float WarnBeforeEndSec = 120f;

        IDisposable _sub;
        int _works;
        bool _window;
        bool _initialized;
        bool _warnedThisWindow;
        int _lastCollapseBucket = -1;
        ParticleSystem _brushPs;

        protected override void OnConfigured()
        {
            base.OnConfigured();
            _sub = VenueBus.Subscribe("c04.work", e =>
            {
                _works++;
                if (_works > DailyMax)
                {
                    Log("超出每日 " + DailyMax + " 幅，仅存本地不投墙");
                    return;
                }
                var slot = (_works - 1) % 18;
                Pulse("画格", 0.7f);
                if (_brushPs != null) _brushPs.Emit(45);
                Publish("work.placed", slot);
                Log("画作入 18 格（第 " + (slot + 1) + " 格），落款浮出；累计 " + _works + "/" + DailyMax);
            });
        }

        protected override void BuildModule()
        {
            AddLayer("长卷", new Color(0.45f, 0.37f, 0.28f), 1, 0.88f, "C04-01");
            AddLayer("画格", new Color(0.90f, 0.73f, 0.53f), 2, 0.12f, "C04-02");

            // 粒子预算 6000 <= particlesMax(12000)
            _brushPs = CreateParticleEmitter("PaintingSpark", 6000, new Color(0.98f, 0.86f, 0.62f, 0.75f), 0.045f, 0.18f, 2.4f);
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            var t = showSeconds % PeriodSec;
            var open = t < WindowDurSec;
            if (!_initialized)
            {
                _initialized = true;
                _window = open;
                FadeLayer("画格", true, open ? 0.92f : 0.10f, 0.6f);
                VenueBus.Publish("c04.window", Id, open);
                return;
            }

            if (open != _window)
            {
                _window = open;
                _warnedThisWindow = false;
                _lastCollapseBucket = -1;
                SetLayerScale("画格", 1f);
                FadeLayer("画格", true, open ? 0.92f : 0.10f, 1.5f);
                VenueBus.Publish("c04.window", Id, open);
                Log(open ? "窗口开始（0—12min）：长卷 18 格接管主体层" : "窗口结束：回落祈愿，河灯回升");
            }

            if (!open) return;

            // 结束前 120s 预警
            if (!_warnedThisWindow && t >= WindowDurSec - WarnBeforeEndSec)
            {
                _warnedThisWindow = true;
                Pulse("画格", 1.2f);
                Publish("window.warn", 120);
                Log("共绘窗口剩余 120s，准备收束回落河灯");
            }

            // 每 300s 触发一次 8s 平滑收拢缩放动画
            var bucket = (int)(t / CollapseEverySec);
            var localInBucket = t - bucket * CollapseEverySec;
            if (bucket > 0 && localInBucket < CollapseDurSec)
            {
                if (_lastCollapseBucket != bucket)
                {
                    _lastCollapseBucket = bucket;
                    if (_brushPs != null) _brushPs.Emit(90);
                    Log("第 " + bucket + " 次 5min 收拢动画（8s）");
                }
                var k = Mathf.Sin((localInBucket / CollapseDurSec) * Mathf.PI);
                SetLayerScale("画格", 1f - 0.12f * k);
            }
            else
            {
                SetLayerScale("画格", 1f);
            }
        }

        protected override void OnDestroy()
        {
            if (_sub != null) _sub.Dispose();
            base.OnDestroy();
        }
    }
}
