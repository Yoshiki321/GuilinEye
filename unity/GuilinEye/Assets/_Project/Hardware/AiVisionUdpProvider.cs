using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using GuilinEye.Core;
using UnityEngine;

namespace GuilinEye.Hardware
{
    /// <summary>
    /// 外部 AI 视觉桥接接收器（UDP JSON，默认 3335 端口）。
    /// 配合 tools/ai_webcam_bridge.py（MediaPipe / OpenCV）使用，普通摄像头即可向 Unity 推送
    /// presence / point / gesture（wave, swipe_left, swipe_right, raise_hands, jump）/ leave 事件。
    /// </summary>
    public class AiVisionUdpProvider : ISensorProvider
    {
        [Serializable]
        class VisionPacket
        {
            public string sensorId;
            public string type;
            public string zoneId;
            public string gesture;
            public string trackingId;
            public float x;
            public float y;
            public bool normalized = true;
            public bool hasPosition;
            public float confidence = 0.9f;
            public int count;
        }

        Action<SensorEvent> _emit;
        AiVisionEndpoint _endpoint;
        UdpClient _client;
        Thread _thread;
        volatile bool _running;

        public string SensorId { get { return "AI-VISION"; } }

        public SensorCapabilities Capabilities
        {
            get { return SensorCapabilityMap.FromStrings(new[] { "presence", "region", "point2d", "tracking", "skeleton", "gesture" }); }
        }

        public bool Online { get { return _running; } }

        public void StartProvider(Action<SensorEvent> emit)
        {
            _emit = emit;
            _endpoint = HardwareSettings.AiVision();
            if (_endpoint == null || !_endpoint.enabled) return;

            try
            {
                _client = new UdpClient();
                _client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _client.Client.Bind(new IPEndPoint(IPAddress.Any, _endpoint.port));
                _client.Client.ReceiveTimeout = 500;
                _running = true;
                _thread = new Thread(Loop);
                _thread.IsBackground = true;
                _thread.Name = "AiVisionUdp" + _endpoint.port;
                _thread.Start();
                Debug.Log("[AiVision] 监听 UDP :" + _endpoint.port + "（接收 MediaPipe/OpenCV 普通摄像头体感事件）");
            }
            catch (Exception e)
            {
                Debug.LogWarning("[AiVision] 绑定 UDP :" + _endpoint.port + " 失败：" + e.Message);
                Cleanup();
            }
        }

        void Loop()
        {
            while (_running)
            {
                try
                {
                    IPEndPoint remote = null;
                    var data = _client.Receive(ref remote);
                    if (data == null || data.Length == 0) continue;
                    var text = Encoding.UTF8.GetString(data).Trim();
                    if (string.IsNullOrEmpty(text)) continue;
                    var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    for (var i = 0; i < lines.Length; i++) HandleLine(lines[i].Trim());
                }
                catch (SocketException e)
                {
                    if (!_running) break;
                    if (e.SocketErrorCode == SocketError.TimedOut || e.SocketErrorCode == SocketError.WouldBlock) continue;
                    Thread.Sleep(50);
                }
                catch (ObjectDisposedException) { break; }
                catch (Exception e)
                {
                    if (_running) Debug.LogWarning("[AiVision] 解析异常：" + e.Message);
                }
            }
        }

        void HandleLine(string json)
        {
            if (string.IsNullOrEmpty(json) || json[0] != '{' || _emit == null) return;
            var pkt = JsonUtility.FromJson<VisionPacket>(json);
            if (pkt == null || string.IsNullOrEmpty(pkt.type)) return;

            var sid = string.IsNullOrEmpty(pkt.sensorId) ? "S1" : pkt.sensorId;
            var zid = string.IsNullOrEmpty(pkt.zoneId) ? DefaultZoneFor(sid) : pkt.zoneId;
            var px = pkt.x;
            var py = pkt.y;
            if (pkt.hasPosition && pkt.normalized)
            {
                var zone = ConfigDatabase.GetZone(zid);
                if (zone != null && zone.rect != null)
                {
                    px = zone.rect.x + Mathf.Clamp01(pkt.x) * zone.rect.w;
                    py = zone.rect.y + (1f - Mathf.Clamp01(pkt.y)) * zone.rect.h;
                }
            }

            _emit(new SensorEvent
            {
                sensorId = sid,
                type = pkt.type,
                zoneId = zid,
                gesture = pkt.gesture,
                trackingId = string.IsNullOrEmpty(pkt.trackingId) ? sid + "-ai" : pkt.trackingId,
                x = px,
                y = py,
                hasPosition = pkt.hasPosition,
                confidence = pkt.confidence > 0f ? pkt.confidence : 0.9f,
                count = pkt.count,
                timestampMs = DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond
            });
        }

        static string DefaultZoneFor(string sid)
        {
            switch (sid)
            {
                case "S1": return "C01";
                case "S2": return "C02";
                case "S3": return "S3-ENTRY";
                default: return "C01";
            }
        }

        void Cleanup()
        {
            _running = false;
            if (_client != null) { try { _client.Close(); } catch { } _client = null; }
            if (_thread != null) { try { if (_thread.IsAlive) _thread.Join(500); } catch { } _thread = null; }
        }

        public void StopProvider()
        {
            Cleanup();
            _emit = null;
        }
    }
}
