using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.C02
{
    /// <summary>
    /// C-02 山河体感三关（正式版）：
    /// - 120s 周期（提示 5s / 拨云 40s / 划江 40s / 唤雨 30s / 结算 5s）
    /// - 按三关细分手势累计进度并实时驱动云雾散开、江面涌动与降雨粒子流，结算记录今日最佳
    /// </summary>
    public sealed class C02Installation : ModuleKit
    {
        int _stage;
        readonly float[] _progress = new float[4]; // 索引 1..3 对应三关进度 [0, 1]
        float _dailyBest;
        ParticleSystem _weatherPs;

        protected override void BuildModule()
        {
            AddLayer("云", new Color(0.58f, 0.66f, 0.72f), 1, 0.85f, "C02-01");
            AddLayer("江", new Color(0.28f, 0.51f, 0.60f), 2, 0.25f, "C02-02");
            AddLayer("雨", new Color(0.72f, 0.78f, 0.86f), 3, 0.0f, "C02-03");

            // 粒子预算 8000 <= particlesMax(12000)
            _weatherPs = CreateParticleEmitter("ThreeStagesWeather", 8000, new Color(0.85f, 0.92f, 0.98f, 0.75f), 0.045f, 0.28f, 2.2f);
            if (_weatherPs != null) _weatherPs.Play();
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment == null) return;
            switch (segment.id)
            {
                case "提示":
                    _stage = 0;
                    _progress[1] = _progress[2] = _progress[3] = 0f;
                    SetLayerOffset("云", Vector3.zero);
                    SetLayerOffset("江", Vector3.zero);
                    break;
                case "拨云": _stage = 1; break;
                case "划江": _stage = 2; break;
                case "唤雨": _stage = 3; break;
                case "结算":
                    _stage = 0;
                    var totalPct = ((_progress[1] + _progress[2] + _progress[3]) / 3f) * 100f;
                    _dailyBest = Mathf.Max(_dailyBest, totalPct);
                    Publish("result", Mathf.RoundToInt(totalPct));
                    Log("三关结算：综合完成度 " + totalPct.ToString("F0") + "%，今日最佳 " + _dailyBest.ToString("F0") + "%");
                    break;
            }

            FadeLayer("云", true, _stage == 1 ? 0.92f : 0.22f, 1.0f);
            FadeLayer("江", true, _stage == 2 ? 0.92f : 0.22f, 1.0f);
            FadeLayer("雨", _stage == 3, _stage == 3 ? 0.90f : 0.0f, 1.0f);

            if (_weatherPs != null)
            {
                var em = _weatherPs.emission;
                var main = _weatherPs.main;
                if (_stage == 1) { main.startColor = new Color(0.92f, 0.95f, 0.98f, 0.55f); main.startSpeed = 0.14f; em.rateOverTime = 20f; }
                else if (_stage == 2) { main.startColor = new Color(0.45f, 0.78f, 0.88f, 0.65f); main.startSpeed = 0.22f; em.rateOverTime = 25f; }
                else if (_stage == 3) { main.startColor = new Color(0.76f, 0.86f, 0.98f, 0.78f); main.startSpeed = 0.55f; em.rateOverTime = 45f; }
                else { em.rateOverTime = 0f; }
            }
            Log("进入第 " + _stage + " 关（" + segment.id + "）");
        }

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            if (e == null || it == null) return;
            if (it.type != "gesture") return;
            if (e.type != "gesture" && e.type != "mock") return;
            if (_stage <= 0) return;

            if (!string.IsNullOrEmpty(e.gesture))
            {
                var g = e.gesture;
                if (_stage == 1 && g != "wave" && g != "swipe_left" && g != "swipe_right") return;
                if (_stage == 2 && g != "swipe_left" && g != "swipe_right" && g != "wave") return;
                if (_stage == 3 && g != "raise_hands" && g != "jump") return;
            }
            HandleAction("gesture." + _stage, e);
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            switch (action)
            {
                case "gesture.1":
                    _progress[1] = Mathf.Clamp01(_progress[1] + 0.20f);
                    SetLayerOffset("云", new Vector3(_progress[1] * 0.45f, _progress[1] * 0.12f, 0f));
                    FadeLayer("云", true, Mathf.Lerp(0.92f, 0.35f, _progress[1]), 0.4f);
                    if (_weatherPs != null) _weatherPs.Emit(40);
                    Publish("stage1", _progress[1]);
                    Log("第 1 关：挥臂拨云（进度 " + Mathf.RoundToInt(_progress[1] * 100f) + "%）");
                    break;
                case "gesture.2":
                    _progress[2] = Mathf.Clamp01(_progress[2] + 0.20f);
                    var dir = (e != null && e.gesture == "swipe_left") ? -1f : 1f;
                    SetLayerOffset("江", new Vector3(dir * 0.12f * _progress[2], 0f, 0f));
                    Pulse("江", 0.7f);
                    if (_weatherPs != null) _weatherPs.Emit(55);
                    Publish("stage2", _progress[2]);
                    Log("第 2 关：横向划江找石（进度 " + Mathf.RoundToInt(_progress[2] * 100f) + "%）");
                    break;
                case "gesture.3":
                    _progress[3] = Mathf.Clamp01(_progress[3] + 0.25f);
                    Pulse("雨", 0.8f);
                    if (_weatherPs != null)
                    {
                        var em = _weatherPs.emission;
                        em.rateOverTime = 45f + _progress[3] * 110f;
                        _weatherPs.Emit(80);
                    }
                    Publish("stage3", _progress[3]);
                    Log("第 3 关：双手上举唤雨（进度 " + Mathf.RoundToInt(_progress[3] * 100f) + "%）");
                    break;
            }
        }
    }
}
