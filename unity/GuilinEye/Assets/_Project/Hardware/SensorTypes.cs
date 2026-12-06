using System;
using System.Collections.Generic;
using UnityEngine;

namespace GuilinEye.Hardware
{
    [Serializable]
    public class SensorEvent
    {
        public string sensorId;
        public string type;      // 适配器原始类型：presence / leave / point / touch / count / gesture
        public string kind;      // 硬件层出口语义（由 SensorHub 统一归一，软件层只应依赖这个字段）
        public string zoneId;
        public float x, y;       // 画布 mm 坐标；无定位能力时为 0
        public float confidence = 1f;
        public string trackingId;
        public long timestampMs;
        public bool hasPosition;
        public int count;        // 仅 IR count 事件使用；其它事件为 0
        public string gesture;   // 可选手势细分：wave / swipe_left / swipe_right / raise_hands / jump
    }

    /// <summary>
    /// 硬件层出口契约：不管上游是雷达 TUIO、红外开关量、Femto 深度流、普通摄像头还是虚拟设备，
    /// 到 SensorHub 出口只允许这 5 种语义。适配器可以保留自己的原始 type，但必须能被 Of() 归一。
    /// 软件层（模块）只依赖 kind + zoneId + x/y(mm) + trackingId + count + gesture。
    /// </summary>
    public static class SensorKinds
    {
        public const string Presence = "presence";
        public const string Point = "point";
        public const string Gesture = "gesture";
        public const string Leave = "leave";
        public const string Count = "count";

        public static string Of(string rawType)
        {
            switch (rawType)
            {
                case null:
                case "":
                case "presence":
                case "enter":
                case "present":
                case "floorStep":
                case "step":
                    return Presence;
                case "point":
                case "touch":
                case "hotspot":
                case "cursor":
                    return Point;
                case "gesture":
                case "swipe":
                    return Gesture;
                case "leave":
                case "exit":
                    return Leave;
                case "count":
                    return Count;
                default:
                    return rawType;
            }
        }
    }

    [Serializable]
    public class SensorCapabilities
    {
        public bool presence, region, point2d, tracking, skeleton, gesture, count;
    }

    public interface ISensorProvider
    {
        string SensorId { get; }
        SensorCapabilities Capabilities { get; }
        bool Online { get; }
        void StartProvider(Action<SensorEvent> emit);
        void StopProvider();
    }

    /// <summary>需要在 Unity 主线程 Update 驱动轮询/重连/采帧的适配器（如 Femto 重连、普通摄像头 WebCamTexture）。</summary>
    public interface ITickableSensorProvider : ISensorProvider
    {
        void Tick();
    }

    public static class SensorCapabilityMap
    {
        public static SensorCapabilities FromStrings(string[] supports)
        {
            var c = new SensorCapabilities();
            if (supports == null) return c;
            foreach (var s in supports)
            {
                switch (s)
                {
                    case "presence": c.presence = true; break;
                    case "region": c.region = true; break;
                    case "point2d": c.point2d = true; break;
                    case "tracking": c.tracking = true; break;
                    case "skeleton": c.skeleton = true; break;
                    case "gesture": c.gesture = true; break;
                    case "count": c.count = true; break;
                }
            }
            return c;
        }
    }
}
