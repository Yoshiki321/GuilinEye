using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using UnityEngine;

namespace GuilinEye.Hardware
{
    /// <summary>传感器统一入口：厂商适配器只向 Hub 发事件，模块只订阅 Hub。</summary>
    public class SensorHub : MonoBehaviour
    {
        public static SensorHub Instance { get; private set; }

        readonly Dictionary<string, ISensorProvider> _providers = new Dictionary<string, ISensorProvider>();
        readonly List<Action<SensorEvent>> _subscribers = new List<Action<SensorEvent>>();
        static readonly ConcurrentQueue<SensorEvent> Pending = new ConcurrentQueue<SensorEvent>();
        bool _queueLog;
        public bool MockMode = Application.isEditor || Debug.isDebugBuild;

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            BuildProviders();
        }

        void Update()
        {
            foreach (var p in _providers.Values)
            {
                var tickable = p as ITickableSensorProvider;
                if (tickable != null) tickable.Tick();
            }

            SensorEvent e;
            while (Pending.TryDequeue(out e))
            {
                if (!_queueLog)
                {
                    _queueLog = true;
                    Debug.Log("[SensorHub] 主线程收到首个硬件事件 " + e.sensorId + "/" + e.type + "@" + e.zoneId);
                }
                Emit(e);
            }
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            StopAll();
            SensorEvent ignored;
            while (Pending.TryDequeue(out ignored)) { }
        }

        void BuildProviders()
        {
            if (MockMode) Register(new MockSensorProvider());
            // 测试版：S1/S2/S3 由虚拟深度相机代替，走同一个 ISensorProvider 注册位。
            // 正式版（无 test-mode.json）仍然挂真 FemtoBoltProvider，软件层无感知。
            var testRig = System.IO.File.Exists(
                System.IO.Path.Combine(Application.streamingAssetsPath, "test-mode.json"));
            if (testRig)
            {
                Register(new VirtualFemtoProvider("S1", "C01"));
                Register(new VirtualFemtoProvider("S2", "C02"));
                Register(new VirtualFemtoProvider("S3", "S3-ENTRY"));
                Register(new VirtualSensorProvider());
                Debug.Log("[SensorHub] 测试版：S1/S2/S3 使用虚拟深度相机（接口与真 Femto 相同），另挂 VT 通用虚拟传感器");
            }
            else
            {
                Register(new FemtoBoltProvider("S1"));
                Register(new FemtoBoltProvider("S2"));
                Register(new FemtoBoltProvider("S3"));
            }
            Register(new RadarProvider("R1"));
            Register(new RadarProvider("R2"));
            Register(new InfraredProvider());
            var webcams = HardwareSettings.Webcam();
            if (webcams != null)
            {
                for (var i = 0; i < webcams.Length; i++)
                    if (webcams[i] != null && webcams[i].enabled)
                        Register(new WebcamMotionProvider(webcams[i]));
            }
            Register(new AiVisionUdpProvider());
        }

        public void Register(ISensorProvider provider)
        {
            if (provider == null) return;
            _providers[provider.SensorId] = provider;
        }

        bool _started;

        /// <summary>
        /// 每个场景 Build 都会调到这里；重复 Start 会让 UDP 适配器二次 Bind 同一端口，
        /// 两个线程同时 Receive 同一个 socket，事件会被吞掉（现场表现为传感器“离线”）。
        /// </summary>
        public void StartAll()
        {
            if (_started) return;
            _started = true;
            foreach (var p in _providers.Values)
                p.StartProvider(Enqueue);
        }

        public void StopAll()
        {
            _started = false;
            foreach (var p in _providers.Values) p.StopProvider();
        }

        /// <summary>供网络线程安全入队；真正的 Emit 统一在 Update() 主线程执行。</summary>
        public static void Enqueue(SensorEvent e)
        {
            if (e == null) return;
            Pending.Enqueue(e);
        }

        public ISensorProvider Get(string id)
        {
            ISensorProvider p = null;
            return _providers.TryGetValue(id, out p) ? p : null;
        }

        public IDisposable Subscribe(Action<SensorEvent> handler)
        {
            _subscribers.Add(handler);
            return new Token(_subscribers, handler);
        }

        public void Emit(SensorEvent e)
        {
            if (e == null) return;
            if (string.IsNullOrEmpty(e.kind)) e.kind = SensorKinds.Of(e.type);
            if (string.IsNullOrEmpty(e.trackingId)) e.trackingId = e.sensorId + "-" + e.zoneId;
            if (e.timestampMs == 0) e.timestampMs = (long)(Time.realtimeSinceStartup * 1000);
            for (var i = 0; i < _subscribers.Count; i++)
            {
                try { _subscribers[i](e); }
                catch (Exception ex) { Debug.LogError("[SensorHub] " + ex.Message); }
            }
        }

        class Token : IDisposable
        {
            readonly List<Action<SensorEvent>> _list;
            readonly Action<SensorEvent> _handler;
            public Token(List<Action<SensorEvent>> l, Action<SensorEvent> h) { _list = l; _handler = h; }
            public void Dispose() { _list.Remove(_handler); }
        }
    }
}
