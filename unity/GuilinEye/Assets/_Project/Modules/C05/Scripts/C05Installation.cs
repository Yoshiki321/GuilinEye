using System;
using UnityEngine;
using GuilinEye.Core;

namespace GuilinEye.Modules.C05
{
    /// <summary>
    /// C-05 文创取件（正式版）：
    /// - 60s 四步（选纹样 15s / 选色号 20s / 确认 10s / 成印 15s）；印章位 900×900 三态常驻
    /// - 收到 c05.order 下单事件后执行纹样收缩成印动画并精准停留 60s 展示取货码，到期平滑回落
    /// </summary>
    public sealed class C05Installation : ModuleKit
    {
        const float SealHoldSec = 60f;

        IDisposable _sub;
        string _lastCode;
        float _sealStart = -1f;
        float _sealUntil = -1f;

        protected override void OnConfigured()
        {
            base.OnConfigured();
            _sub = VenueBus.Subscribe("c05.order", e =>
            {
                var code = (e.payload as string) ?? "";
                _lastCode = code;
                _sealStart = Time.time;
                _sealUntil = Time.time + SealHoldSec;
                FadeLayer("印章", true, 0.98f, 0.4f);
                Pulse("印章", 1.2f);
                Publish("order.seal", code);
                Log("下单成功：纹样缩为印章停留 60s，取货码 " + code);
            });
        }

        protected override void BuildModule()
        {
            AddLayer("纹样", new Color(0.62f, 0.34f, 0.30f), 1, 0.88f, "C05-01");
            AddLayer("印章", new Color(0.96f, 0.82f, 0.55f), 2, 0.22f, "C05-02");
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (_sealUntil > 0f) return;
            var isSeal = segment != null && segment.id == "成印";
            FadeLayer("印章", true, isSeal ? 0.92f : 0.22f, 0.8f);
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            if (_sealUntil < 0f) return;

            var elapsed = Time.time - _sealStart;
            if (elapsed < 0.8f)
            {
                // 前 0.8s 纹样由大收缩定格成印章
                var k = Mathf.SmoothStep(0f, 1f, elapsed / 0.8f);
                SetLayerScale("印章", Mathf.Lerp(1.35f, 1.0f, k));
            }
            else
            {
                SetLayerScale("印章", 1.0f);
            }

            if (Time.time >= _sealUntil)
            {
                _sealUntil = -1f;
                _sealStart = -1f;
                var inSealSeg = Clock != null && Clock.Current != null && Clock.Current.id == "成印";
                FadeLayer("印章", true, inSealSeg ? 0.92f : 0.22f, 0.8f);
                Log("取货码 " + _lastCode + " 印章 60s 展示结束，恢复常驻态");
            }
        }

        protected override void OnDestroy()
        {
            if (_sub != null) _sub.Dispose();
            base.OnDestroy();
        }
    }
}
