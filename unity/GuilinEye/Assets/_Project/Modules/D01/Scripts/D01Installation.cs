using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.D01
{
    /// <summary>
    /// D-01 四季（正式版）：
    /// - 120s（0—30s 慢推春景 / 30—90s 春转夏 / 90—110s 夏转秋 / 110—120s 定格 10s）
    /// - 地面 F1—F9 踩踏 ≤0.3s 响应同心涟漪（2s 消散），连续站立 3s 触发 800mm 站立光环
    /// </summary>
    public sealed class D01Installation : ModuleKit
    {
        int _steps;
        int _season = -1;
        float _rippleHideAt = -1f;
        float _standStart = -1f;
        float _lastStepAt = -999f;
        readonly Dictionary<string, float> _dwellAt = new Dictionary<string, float>();
        float _lastStandRingAt = -99f;
        string _lastZone;
        ParticleSystem _ripplePs;

        protected override void BuildModule()
        {
            AddLayer("春", new Color(0.36f, 0.55f, 0.42f), 1, 0.90f, "D01-01");
            AddLayer("夏", new Color(0.22f, 0.48f, 0.40f), 2, 0.15f);
            AddLayer("秋", new Color(0.72f, 0.53f, 0.28f), 3, 0.15f);
            AddLayer("冬", new Color(0.62f, 0.68f, 0.70f), 4, 0.0f);
            AddLayer("涟漪", new Color(0.95f, 0.98f, 1.00f), 5, 0.08f, "D01-02");

            // 粒子预算 4500 <= particlesMax(6000)
            _ripplePs = CreateParticleEmitter("SeasonRipple", 4500, new Color(0.88f, 0.96f, 1.0f, 0.75f), 0.05f, 0.24f, 2.0f);
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment == null) return;
            if (segment.id == "D01")
            {
                if (local < 1f) { _season = -1; _steps = 0; _standStart = -1f; }
                ApplySeason(local);
            }
            Log("四季段 " + segment.id + " @" + local.ToString("F1") + "s");
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            if (Clock == null || Clock.Current == null || Clock.Current.id != "D01") return;
            var local = Clock.SegmentLocal;
            ApplySeason(local);

            // 连续站立 3s：由心跳维持 _lastStepAt，不依赖“下一脚”才结算。
            if (_standStart > 0f && Time.time - _lastStepAt < 0.8f &&
                Time.time - _standStart >= 3f && Time.time - _lastStandRingAt >= 5f)
            {
                _lastStandRingAt = Time.time;
                _standStart = Time.time;
                if (_ripplePs != null) _ripplePs.Emit(110);
                var zone = string.IsNullOrEmpty(_lastZone) ? "F5" : _lastZone;
                Publish("standRing", zone);
                Log("站立 3s 光环（800mm）@" + zone);
            }

            // 前 30s 慢推缩放，110—120s 定格 10s
            if (local < 30f)
                SetLayerScale("春", Mathf.Lerp(1.0f, 1.035f, local / 30f));
            else if (local >= 110f)
                SetLayerScale("秋", 1.02f);

            if (_rippleHideAt > 0f && Time.time >= _rippleHideAt)
            {
                _rippleHideAt = -1f;
                FadeLayer("涟漪", true, 0.08f, 1.2f);
            }
        }

        void ApplySeason(float local)
        {
            var t = Mathf.Max(0f, local);
            var idx = t < 30f ? 0 : (t < 90f ? 1 : 2);
            if (idx == _season) return;
            _season = idx;
            FadeLayer("春", true, idx == 0 ? 0.92f : 0.14f, 3.0f);
            FadeLayer("夏", true, idx == 1 ? 0.92f : 0.14f, 3.0f);
            FadeLayer("秋", true, idx == 2 ? 0.92f : 0.14f, 3.0f);
            FadeLayer("冬", false, 0.0f, 2.0f);
            Log("四季切换：春/夏/秋=" + (idx == 0) + "/" + (idx == 1) + "/" + (idx == 2));
        }

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            // 注意：以前写成 it.type != "floorStep" 再用 && 串联，floorStep 交互会把
            // 10Hz 的 point 也当踩踏；这里只认“进入/计数”这类电平事件。
            if (e == null) return;
            if (e.type != "presence" && e.type != "count" && e.type != "step") return;
            // IR/测试台每 0.5s 一次的 presence 是“站在这里”的持续信号，不是又踩了一脚。
            // 同一格 1.2s 内的重复只续站立计时，不重复计数/涟漪。
            if (IsDwellHeartbeat(e)) { _lastStepAt = Time.time; return; }
            HandleAction("step", e);
        }

        bool IsDwellHeartbeat(SensorEvent e)
        {
            if (e == null) return false;
            if (e.type != "presence" && e.type != "count") return false;
            var now = Time.time;
            var key = e.zoneId ?? "";
            float last;
            // 按格分别记心跳：F1/F5/F9 同时有人时，各格的重复 presence 都要被抑制；
            // 只记“最后一格”会让多人同时在場时每秒计十几脚。
            if (_dwellAt.TryGetValue(key, out last) && now - last < 1.2f) { _dwellAt[key] = now; return true; }
            _dwellAt[key] = now;
            return false;
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            if (action != "step") return;
            _steps++;
            var now = Time.time;
            if (now - _lastStepAt > 1.5f) _standStart = now;
            _lastStepAt = now;
            if (e != null && !string.IsNullOrEmpty(e.zoneId)) _lastZone = e.zoneId;

            FadeLayer("涟漪", true, 0.88f, 0.25f);
            _rippleHideAt = now + 2.0f;
            if (_ripplePs != null) _ripplePs.Emit(40);

            Publish("step", e != null ? e.zoneId : "F5");
            Log("踩踏 " + (e != null ? e.zoneId : "-") + "：同心涟漪 ≤0.3s，2s 消散（累计 " + _steps + "）");
        }
    }
}
