using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.A01
{
    /// <summary>A-01 石象·四时八候：8×90s 时间轴；S3 门口 3m 迎客，90s 不重复。</summary>
    public sealed class A01Installation : ModuleKit
    {
        int _greets;

        protected override void BuildModule()
        {
            // QingLan transplant: A01.unity now carries the real scene visuals
            // (raft/boatman/ocean layers), so the procedural placeholder quads
            // are no longer created - they would cover the QingLan camera view.
            // greet response is the boatman wave via QingLanSensorBridge (below).
            // The canvas-corner StatusMarker text also becomes a stray line in the
            // QingLan perspective view, so hide it when the raft is in this scene.
            if (GameObject.Find("QingLanRaft") != null)
            {
                var status = transform.Find("Status_" + Id);
                if (status != null) status.gameObject.SetActive(false);
            }
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            SetLayer("候", true, 0.35f + 0.15f * (SegmentIndex % 3));
            Log("候：" + segment.id + " local=" + local);
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            if (action != "greet") return;
            _greets++;
            Pulse("迎客");
            Log("迎客作揖 #" + _greets + "，0.5s 响应");
            VenueBus.Publish("a03.greet", "A01", null);
            // QingLan transplant: the raft/boatman wave replaces the old keyboard Space trigger.
            // QingLanSensorBridge (Assembly-CSharp) subscribes and sets sequencer.triggerWaveNow.
            VenueBus.Publish("a01.qinglan.wave", "A01", null);
        }

        protected override float CooldownFor(string action)
        {
            return action == "greet" ? 90f : 0f;
        }
    }
}
