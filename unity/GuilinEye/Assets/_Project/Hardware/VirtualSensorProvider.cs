using System;
using System.Collections.Generic;
using GuilinEye.Core;
using UnityEngine;

namespace GuilinEye.Hardware
{
    /// <summary>
    /// 虚拟通用传感器：按测试脚本向指定 zone 发 point / presence / count / gesture。
    /// 与真适配器同一个 ISensorProvider 与 SensorEvent 出口，用于逐交互、逐阈值的精确驱动。
    /// </summary>
    public class VirtualSensorProvider : ISensorProvider, ITickableSensorProvider
    {
        public const string VirtualId = "VT";

        Action<SensorEvent> _emit;
        string[] _zones = new string[0];
        string _kind = "point";
        string _gesture;
        string[] _gestureCycle;
        int _count = 1;
        float _duration;
        float _hz = 10f;
        float _swingMm;
        float _clock;
        float _nextPoint;
        float _nextPresence;
        float _nextGesture;
        int _gestureIndex;
        bool _present;
        int _emitted;
        int _gestureEmits;

        public string SensorId { get { return VirtualId; } }
        public SensorCapabilities Capabilities { get; private set; }
        public bool Online { get { return _emit != null && _duration > 0f; } }
        public int Emitted { get { return _emitted; } }
        public int GestureEmits { get { return _gestureEmits; } }

        public VirtualSensorProvider()
        {
            Capabilities = SensorCapabilityMap.FromStrings(
                new[] { "presence", "point2d", "tracking", "gesture", "count" });
        }

        public void StartProvider(Action<SensorEvent> emit) { _emit = emit; }
        public void StopProvider() { _emit = null; _duration = 0f; }

        public void Play(string[] zones, string kind, float seconds, float hz = 10f, string gesture = null,
                         int count = 1, float swingMm = 0f)
        {
            _zones = zones ?? new string[0];
            _kind = kind;
            _gesture = gesture;
            _gestureCycle = kind == "gesture" ? new[] { gesture ?? "wave" } : null;
            _count = Mathf.Max(1, count);
            _duration = seconds;
            _hz = Mathf.Max(1f, hz);
            _swingMm = swingMm;
            _clock = 0f;
            _nextPoint = 0f;
            _nextPresence = 0f;
            _nextGesture = 0.15f;
            _gestureIndex = 0;
            _present = false;
            _emitted = 0;
            _gestureEmits = 0;
        }

        public void PlayGestures(string zone, string[] cycle, float seconds, float gap = 0.6f)
        {
            _zones = new[] { zone };
            _kind = "gesture";
            _gestureCycle = cycle ?? new[] { "wave" };
            _duration = seconds;
            _hz = gap;
            _clock = 0f;
            _nextGesture = 0.15f;
            _gestureIndex = 0;
            _present = false;
            _emitted = 0;
            _gestureEmits = 0;
        }

        public void Stop()
        {
            if (_present && _emit != null)
            {
                foreach (var z in _zones)
                    Emit("leave", z, 0f, 0f, false, 1f, null, 0);
                _present = false;
            }
            _duration = 0f;
        }

        public void Tick()
        {
            if (_emit == null || _duration <= 0f) return;
            var dt = Time.deltaTime;
            _clock += dt;
            if (_clock >= _duration) { Stop(); return; }

            if (_kind == "gesture")
            {
                if (_clock >= _nextGesture)
                {
                    _nextGesture = _clock + Mathf.Max(0.2f, _hz);
                    var g = _gestureCycle[_gestureIndex % _gestureCycle.Length];
                    _gestureIndex++;
                    _gestureEmits++;
                    var zone = _zones.Length > 0 ? _zones[0] : null;
                    Emit("gesture", zone, ZoneCenter(zone, 0.5f), 1500f, true, 0.8f, g, 0);
                }
                return;
            }

            if (_clock >= _nextPresence)
            {
                _nextPresence = _clock + 0.30f;
                foreach (var z in _zones)
                {
                    var c = _kind == "count" ? _count : 1;
                    Emit("presence", z, 0f, 0f, false, 1f, null, c);
                }
                _present = true;
            }

            if (_kind == "point" && _clock >= _nextPoint)
            {
                _nextPoint = _clock + 1f / _hz;
                for (var i = 0; i < _zones.Length; i++)
                {
                    var z = _zones[i];
                    var cx = ZoneCenter(z, 0.5f);
                    var cy = ZoneCenterY(z, 0.5f);
                    var x = cx + Mathf.Sin(_clock * 2.2f + i) * _swingMm;
                    Emit("point", z, x, cy, true, 0.9f, VirtualId + "-" + z + "-" + i, 0);
                    _present = true;
                }
            }
        }

        void Emit(string type, string zone, float x, float y, bool hasPos, float confidence,
                  string gesture, int count)
        {
            if (_emit == null) return;
            _emitted++;
            _emit(new SensorEvent
            {
                sensorId = VirtualId,
                type = type,
                kind = SensorKinds.Of(type),
                zoneId = zone,
                x = x,
                y = y,
                hasPosition = hasPos,
                confidence = confidence,
                trackingId = VirtualId + "-" + zone,
                gesture = gesture,
                count = count,
                timestampMs = DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond
            });
        }

        static float ZoneCenter(string zoneId, float fallbackNorm)
        {
            var z = ConfigDatabase.GetZone(zoneId);
            if (z == null || z.rect == null) return fallbackNorm * 1000f;
            return z.rect.x + z.rect.w * 0.5f;
        }

        static float ZoneCenterY(string zoneId, float fallbackNorm)
        {
            var z = ConfigDatabase.GetZone(zoneId);
            if (z == null || z.rect == null) return fallbackNorm * 1000f;
            return z.rect.y + z.rect.h * 0.5f;
        }
    }
}
