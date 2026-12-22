using UnityEngine;
using GuilinEye.Core;

namespace GuilinEye.Modules.A02
{
    /// <summary>A-02 水月洞门：实体拱门（甲方）。洞口 2200×2000，中心距北缘 3100，弧线误差 ≤15mm。</summary>
    public sealed class A02Installation : ModuleKit
    {
        protected override void BuildModule()
        {
            var archR = AddLayer("拱", new Color(0.24f, 0.47f, 0.50f), 1, 0.9f);
            var moonR = AddLayer("月", new Color(0.95f, 0.92f, 0.72f), 2, 0.35f);
            // 拱门+内嵌视频（业主确认）：场景内的 ArchVideoInset（四层帧序列缩进拱洞）接入
            // 本模块的 A01-STAR 时钟；"拱"占位面让位给石框面（前方 ArchFrame），"月"面缩到
            // 拱顶中央做月光晕，秋月段亮起逻辑不变。组合场景无内嵌组时保持占位面兜底。
            var inset = GameObject.Find("ArchVideoInset");
            if (inset != null)
            {
                var clock = Clock != null ? Clock : GetComponent<ShowClock>();
                foreach (var seq in inset.GetComponentsInChildren<A02FrameSequencer>(true))
                    seq.timeSource = clock;
                // 需求 #3：视频替换——优先实时摄像头，回退合成视频 mp4 / 原四层帧序列。
                var media = inset.GetComponent<A02ArchMedia>();
                if (media == null) media = inset.AddComponent<A02ArchMedia>();
                media.Configure(clock);
                if (archR != null) archR.enabled = false;
                if (moonR != null)
                {
                    moonR.transform.localPosition = new Vector3(3.1f, 1.62f, 0.5f);
                    moonR.transform.localScale = new Vector3(0.85f, 0.85f, 1f);
                    // LayerMotion 在 AddLayer 时已记录旧基准位置，须按新位重录基准，否则会被拉回。
                    var motion = moonR.GetComponent<LayerMotion>();
                    if (motion != null) motion.Init(motion.drift, motion.breathe, motion.speed);
                }
                Debug.Log("[A02] 内嵌视频组已接入 A01-STAR 时钟（拱洞 2200×2000 内嵌播放）");
            }
            if (Marker != null) Marker.Set(VenueStatus.FieldPending);
            Debug.Log("[A02] 拱门弧线基准：弧顶 y2000、跨度 x2000—4200；误差 ≤15mm");
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            var autumn = segment != null && segment.id == "秋月";
            SetLayer("月", autumn, autumn ? 0.8f : 0.25f);
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            var t = showSeconds % 720f;
            var inAutumn = t >= 360f && t < 450f;
            SetLayer("月", inAutumn, inAutumn ? 0.85f : 0.22f);
        }
    }
}
