using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.C01
{
    /// <summary>
    /// C-01 灵象积分赛（正式版）：
    /// - 110s 周期（待机 10s + 对局 90s + 结算 10s）；底边压至 0.95m；中缝中性带 300mm
    /// - S1 深度挥手或普通摄像头/AI 视觉手势驱动灵象左右奔跑并计分，维护连击与当日最高分
    /// </summary>
    public sealed class C01Installation : ModuleKit
    {
        int _score;
        int _combo;
        int _bestCombo;
        int _dailyBest;
        float _elephantX;
        float _elephantTargetX;
        float _lastHitAt = -999f;
        ParticleSystem _scorePs;

        protected override void BuildModule()
        {
            AddLayer("灵象", new Color(0.85f, 0.59f, 0.45f), 1, 0.92f, "C01-01");
            AddLayer("积分", new Color(1.00f, 0.87f, 0.55f), 2, 0.0f, "C01-02");

            // 粒子预算 6000 <= particlesMax(12000)
            _scorePs = CreateParticleEmitter("ScoreSpark", 6000, new Color(1.0f, 0.88f, 0.48f, 0.85f), 0.05f, 0.35f, 1.8f);
        }

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            if (e == null || it == null) return;
            if (it.type != "gesture") return;
            if (e.type != "gesture" && e.type != "mock") return;
            if (Clock == null || Clock.Current == null || Clock.Current.id != "对局") return;
            HandleAction("driveElephant", e);
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            if (action != "driveElephant") return;

            var now = Time.time;
            _combo = (now - _lastHitAt <= 4.0f) ? _combo + 1 : 1;
            _lastHitAt = now;
            var gain = _combo >= 5 ? 2 : 1;
            _score += gain;
            _bestCombo = Mathf.Max(_bestCombo, _combo);
            _dailyBest = Mathf.Max(_dailyBest, _score);

            // 根据手势方向或位置驱动灵象在 C01 画面内平滑横向移动（±0.7m）
            if (e != null && e.gesture == "swipe_left") _elephantTargetX = Mathf.Clamp(_elephantTargetX - 0.35f, -0.7f, 0.7f);
            else if (e != null && e.gesture == "swipe_right") _elephantTargetX = Mathf.Clamp(_elephantTargetX + 0.35f, -0.7f, 0.7f);
            else if (e != null && e.hasPosition) _elephantTargetX = Mathf.Clamp((e.x / 4250f - 0.5f) * 1.4f, -0.7f, 0.7f);
            else _elephantTargetX = _elephantTargetX >= 0f ? -0.35f : 0.35f;

            Pulse("积分", 0.45f);
            if (_scorePs != null) _scorePs.Emit(25 + Mathf.Min(35, _combo * 5));

            var g = e != null && !string.IsNullOrEmpty(e.gesture) ? "（" + e.gesture + "）" : "";
            Log("挥手赶象" + g + "，得分 " + _score + "（+" + gain + "），连击 " + _combo);
            Publish("score", _score);
            VenueBus.Publish("c01.score", Id, _score);
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            if (!Mathf.Approximately(_elephantX, _elephantTargetX))
            {
                _elephantX = Mathf.Lerp(_elephantX, _elephantTargetX, Mathf.Clamp01(deltaSeconds * 5f));
                var bounceY = Mathf.Abs(Mathf.Sin(showSeconds * 6f)) * 0.03f;
                SetLayerOffset("灵象", new Vector3(_elephantX, bounceY, 0f));
            }
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment == null) return;
            if (segment.id == "对局")
            {
                FadeLayer("积分", true, 0.30f, 0.5f);
            }
            else if (segment.id == "结算")
            {
                FadeLayer("积分", true, 0.96f, 0.5f);
                if (_scorePs != null) _scorePs.Emit(120);
                Log("结算：得分 " + _score + "，最高连击 " + _bestCombo + "，当日最佳 " + _dailyBest);
                Publish("result", _score);
                VenueBus.Publish("c01.result", Id, _score);
            }
            else if (segment.id == "待机")
            {
                _score = 0;
                _combo = 0;
                _bestCombo = 0;
                _elephantTargetX = 0f;
                FadeLayer("积分", false, 0f, 0.6f);
            }
        }
    }
}
