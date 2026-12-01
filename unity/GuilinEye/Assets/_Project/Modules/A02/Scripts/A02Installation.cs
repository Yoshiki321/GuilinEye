using UnityEngine;
using GuilinEye.Core;

namespace GuilinEye.Modules.A02
{
    /// <summary>
    /// A-02 水月洞门（正式版）：
    /// - 实体拱门（甲方）洞口 2200×2000，中心距北缘 3100，弧线误差 ≤15mm
    /// - 随 A01-STAR 720s 周期驱动穿门月平滑弧线落洞，秋月段（360—450s）高光显现，无硬切闪烁
    /// </summary>
    public sealed class A02Installation : ModuleKit
    {
        bool _inAutumn;
        bool _initialized;

        protected override void BuildModule()
        {
            AddLayer("拱", new Color(0.24f, 0.47f, 0.50f), 1, 0.90f, "A02-01");
            AddLayer("月", new Color(0.95f, 0.92f, 0.72f), 2, 0.22f, "A02-02");
            if (Marker != null) Marker.Set(VenueStatus.FieldPending);
            Debug.Log("[A02] 拱门弧线基准：弧顶 y2000、跨度 x2000—4200；误差 ≤15mm");
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment == null) return;
            var autumn = segment.id == "秋月";
            ApplyAutumnState(autumn);
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            var t = showSeconds % 720f;
            var autumn = t >= 360f && t < 450f;
            if (!_initialized || autumn != _inAutumn)
                ApplyAutumnState(autumn);

            // 穿门月在秋月 90s 内沿拱门内弧自然落洞（0->1 缓入居中再轻浮），其余时段停于拱顶上方微光
            if (autumn)
            {
                var p = Mathf.Clamp01((t - 360f) / 90f);
                var arcX = Mathf.Lerp(-0.22f, 0.22f, p);
                var arcY = Mathf.Sin(p * Mathf.PI) * 0.14f - 0.04f;
                SetLayerOffset("月", new Vector3(arcX, arcY, 0f));
                SetLayerScale("月", 1.0f + 0.06f * Mathf.Sin(p * Mathf.PI));
            }
            else
            {
                var idlePhase = (t / 720f) * Mathf.PI * 2f;
                SetLayerOffset("月", new Vector3(0f, 0.18f + 0.02f * Mathf.Sin(idlePhase), 0f));
                SetLayerScale("月", 0.92f);
            }
        }

        void ApplyAutumnState(bool autumn)
        {
            _initialized = true;
            _inAutumn = autumn;
            FadeLayer("月", true, autumn ? 0.88f : 0.20f, 3.0f);
            FadeLayer("拱", true, autumn ? 0.95f : 0.85f, 3.0f);
        }
    }
}
