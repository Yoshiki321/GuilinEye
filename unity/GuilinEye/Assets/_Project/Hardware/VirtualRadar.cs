using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;

namespace GuilinEye.Hardware
{
    /// <summary>
    /// 虚拟雷达/红外：不碰任何模块代码，只按现场同一套 TUIO 1.1 文本协议，
    /// 往 127.0.0.1:3333（R1/R2）与 :3334（IR）灌光标。
    /// 用途：没有真雷达时验证 B01 三卡同时、B03 双人对战、D 区三人踩点。
    /// 真雷达接上后关掉本组件即可，RadarProvider / InfraredProvider 一行都不用改。
    /// </summary>
    public class VirtualRadar : MonoBehaviour
    {
        public static VirtualRadar Instance { get; private set; }

        public enum Scenario { Off, B01, B03, Floor, All }

        struct Cursor
        {
            public int id;
            public float nx;
            public float ny;
            public Cursor(int id, float nx, float ny) { this.id = id; this.nx = nx; this.ny = ny; }
        }

        const int RadarPort = 3333;
        const int IrPort = 3334;

        Scenario _scenario = Scenario.Off;
        Thread _thread;
        volatile bool _running;
        UdpClient _udp;
        long _packets;
        string _lastError = "";

        public Scenario Current { get { return _scenario; } }
        public long Packets { get { return Interlocked.Read(ref _packets); } }
        public string LastError { get { return _lastError; } }
        public bool Running { get { return _running; } }

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        void OnDestroy()
        {
            Stop();
            if (Instance == this) Instance = null;
        }

        public void Toggle(Scenario s)
        {
            if (_scenario == s) Stop();
            else Play(s);
        }

        public void Play(Scenario s)
        {
            Stop();
            if (s == Scenario.Off) return;
            try
            {
                _udp = new UdpClient();
                _running = true;
                _scenario = s;
                _thread = new Thread(Loop) { IsBackground = true, Name = "VirtualRadar" };
                _thread.Start();
                Debug.Log("[VirtualRadar] 启动 " + s + " → TUIO/UDP 127.0.0.1:" + RadarPort + "/" + IrPort);
            }
            catch (Exception e)
            {
                _lastError = e.Message;
                _running = false;
                _scenario = Scenario.Off;
                Debug.LogWarning("[VirtualRadar] 启动失败：" + e.Message);
            }
        }

        public void Stop()
        {
            _running = false;
            if (_thread != null)
            {
                try { if (_thread.IsAlive) _thread.Join(300); } catch { }
                _thread = null;
            }
            if (_udp != null)
            {
                try { _udp.Close(); } catch { }
                _udp = null;
            }
            if (_scenario != Scenario.Off)
                Debug.Log("[VirtualRadar] 停止 " + _scenario + "，累计 " + Packets + " 包");
            _scenario = Scenario.Off;
        }

        void Loop()
        {
            var t0 = DateTime.UtcNow;
            while (_running)
            {
                var t = (float)(DateTime.UtcNow - t0).TotalSeconds;
                try
                {
                    if (_scenario == Scenario.B01 || _scenario == Scenario.All)
                        Send(RadarPort, "R1", B01Cursors(t));
                    if (_scenario == Scenario.B03 || _scenario == Scenario.All)
                        Send(RadarPort, "R2", B03Cursors(t));
                    if (_scenario == Scenario.Floor || _scenario == Scenario.All)
                        Send(IrPort, "IR", FloorCursors(t));
                }
                catch (Exception e)
                {
                    _lastError = e.Message;
                }
                Thread.Sleep(33);
            }
        }

        /// <summary>B01：T1/T2/T3 三个不同 ID 同时按住，可触发“三人同按”彩蛋；单人也做 3s 长按。</summary>
        static List<Cursor> B01Cursors(float t)
        {
            var wob = (float)Math.Sin(t * 1.6) * 0.026f;          // ±120mm
            var bob = (float)Math.Sin(t * 0.9) * 0.03f;           // ±90mm
            // R1 画布 x 3400—8000mm、y 0—3000mm，flipY=true
            return new List<Cursor>
            {
                new Cursor(41, 0.076f + wob, 0.50f + bob),        // T1 3400-4100
                new Cursor(42, 0.239f - wob, 0.50f - bob),        // T2 4100-4900
                new Cursor(43, 0.424f + wob, 0.50f + bob)         // T3 4900-5800
            };
        }

        /// <summary>B03：T5（水月）/T6（朝阳）两个 ID 一进一退，用来打双人对战计分。</summary>
        static List<Cursor> B03Cursors(float t)
        {
            var swing = (float)Math.Sin(t * 1.1) * 0.14f;         // ±500mm
            // R2 画布 x 1200—4800mm
            return new List<Cursor>
            {
                new Cursor(51, 0.333f - swing, 0.50f),            // T5 1800-3000
                new Cursor(52, 0.722f + swing, 0.50f)             // T6 3200-4400
            };
        }

        /// <summary>D 区：F1/F5/F9 三人各踩一格，3×3 网格映射后应分别落到三格。</summary>
        static List<Cursor> FloorCursors(float t)
        {
            var wob = (float)Math.Sin(t * 1.3) * 0.05f;
            return new List<Cursor>
            {
                new Cursor(61, 0.17f + wob, 0.17f + wob),         // F1
                new Cursor(62, 0.50f, 0.50f),                     // F5
                new Cursor(63, 0.83f - wob, 0.83f - wob)          // F9
            };
        }

        void Send(int port, string source, List<Cursor> cursors)
        {
            if (_udp == null || cursors == null || cursors.Count == 0) return;
            var sb = new StringBuilder(160);
            sb.Append("/tuio/2Dcur source ").Append(source).Append('\n');
            sb.Append("/tuio/2Dcur alive");
            for (var i = 0; i < cursors.Count; i++) sb.Append(' ').Append(cursors[i].id);
            sb.Append('\n');
            for (var i = 0; i < cursors.Count; i++)
            {
                sb.Append("/tuio/2Dcur set ").Append(cursors[i].id).Append(' ')
                  .Append(cursors[i].nx.ToString("F4", CultureInfo.InvariantCulture)).Append(' ')
                  .Append(cursors[i].ny.ToString("F4", CultureInfo.InvariantCulture))
                  .Append(" 0.0 0.0\n");
            }
            var bytes = Encoding.UTF8.GetBytes(sb.ToString());
            _udp.Send(bytes, bytes.Length, new IPEndPoint(IPAddress.Loopback, port));
            Interlocked.Increment(ref _packets);
        }
    }
}
