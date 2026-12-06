using System;
using UnityEngine;

namespace GuilinEye.Hardware
{
    /// <summary>
    /// 虚拟深度相机（S1/S2/S3）。它和 FemtoBoltProvider 实现同一个 ISensorProvider，
    /// 注册在 SensorHub 的同一个位上，输出同一套 SensorEvent（presence/point/gesture/leave）。
    /// 用途：没有 Orbbec 硬件时，把 A01/A03 的迎客、C01 的挥手、C02 的三关手势全部跑通。
    /// 真 Femto 接上后，SensorHub 换成真适配器即可，模块一行不改。
    /// </summary>
    public class VirtualFemtoProvider : ISensorProvider, ITickableSensorProvider
    {
        public string Id { get; private set; }
        public string Zone { get; private set; }

        /// <summary>idle / presence / c01 / c02</summary>
        public string Scenario { get; private set; }

        public bool Virtual { get { return true; } }

        readonly SensorCapabilities _caps = SensorCapabilityMap.FromStrings(
            new[] { "presence", "point2d", "tracking", "gesture" });

        Action<SensorEvent> _emit;
        float _clock;
        float _nextPoint;
        float _nextPresence;
        float _nextGesture;
        int _gestureStep;
        int _emitted;
        long _lastMs;

        public VirtualFemtoProvider(string id, string zone)
        {
            Id = id;
            Zone = zone;
            Scenario = "idle";
        }

        public string SensorId { get { return Id; } }
        public SensorCapabilities Capabilities { get { return _caps; } }
        public bool Online { get { return _emit != null && Scenario != "idle"; } }
        public int Emitted { get { return _emitted; } }

        public void StartProvider(Action<SensorEvent> emit)
        {
            _emit = emit;
        }

        public void StopProvider()
        {
            _emit = null;
            Scenario = "idle";
        }

        public void Play(string scenario)
        {
            Scenario = scenario;
            _clock = 0f;
            _nextPoint = 0f;
            _nextPresence = 0f;
            _nextGesture = 0.2f;
            _gestureStep = 0;
            _emitted = 0;
            Debug.Log("[VirtualFemto:" + Id + "] 开始场景 " + scenario + " → zone=" + Zone);
        }

        public void Stop()
        {
            if (Scenario != "idle")
                Debug.Log("[VirtualFemto:" + Id + "] 停止 " + Scenario + "，累计 " + _emitted + " 事件");
            Scenario = "idle";
        }

        public void Tick()
        {
            if (_emit == null || Scenario == "idle") return;
            var dt = Time.deltaTime;
            _clock += dt;
            if (_clock > 12f) { Stop(); return; }

            // 所有场景都持续发 presence + point：深度相机本来就同时具备“有人/在哪”两种数据。
            if (_clock >= _nextPresence)
            {
                _nextPresence = _clock + 0.30f;
                Emit(SensorKinds.Presence, 0f, 0f, false, 1f, null);
            }
            if (_clock >= _nextPoint)
            {
                _nextPoint = _clock + 0.10f;
                // 在 zone 内做小幅左右移动，模拟人在展项前的手部位置。
                var nx = 0.5f + Mathf.Sin(_clock * 1.2f) * 0.18f;
                Emit(SensorKinds.Point, nx * 1000f, 1400f, true, 0.85f, null);
            }

            if (Scenario == "presence") return;

            if (_clock >= _nextGesture)
            {
                string g;
                if (Scenario == "c01")
                {
                    g = (_gestureStep % 2 == 0) ? "swipe_left" : "swipe_right";
                    _nextGesture = _clock + 0.80f;
                }
                else // c02：四个手势快速轮转，三个关卡各自能筛到自己要的那一种
                {
                    var seq = new[] { "wave", "swipe_left", "raise_hands", "jump" };
                    g = seq[_gestureStep % seq.Length];
                    _nextGesture = _clock + 0.55f;
                }
                _gestureStep++;
                Emit(SensorKinds.Gesture, 500f, 1500f, true, 0.8f, g);
            }
        }

        void Emit(string kind, float x, float y, bool hasPosition, float confidence, string gesture)
        {
            if (_emit == null) return;
            _emitted++;
            _emit(new SensorEvent
            {
                sensorId = Id,
                type = kind,
                kind = kind,
                zoneId = Zone,
                x = x,
                y = y,
                hasPosition = hasPosition,
                confidence = confidence,
                trackingId = Id + "-v1",
                gesture = gesture,
                timestampMs = NowMs()
            });
        }

        static long NowMs()
        {
            var ms = DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond;
            return ms;
        }
    }
}
