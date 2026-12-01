using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

namespace GuilinEye.Core
{
    [Serializable]
    public class ControlState
    {
        public bool paused;
        public string segment;
        public float volume = 1f;
        public string command;
    }

    /// <summary>
    /// 控幕接口。EHE 控制播放器 → venue-api /api/v1/control → 本机轮询 → VenueBus。
    /// 讲解员可 pause/resume/segment/volume，模块必须支持相位连续。
    /// 内置断线指数退避与在线状态跟踪，避免服务端重启时高频刷错。
    /// </summary>
    public class ControlApi : MonoBehaviour
    {
        public static ControlApi Instance { get; private set; }
        public string baseUrl = "http://127.0.0.1:8080";
        public string opsToken = "";
        public float pollInterval = 0.5f;
        public float maxBackoffSeconds = 4f;

        public bool IsOnline { get; private set; }
        public int ConsecutiveFailures { get; private set; }
        public string LastError { get; private set; }

        ControlState _last;
        Coroutine _loop;
        bool _loggedOffline;

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            ApplyEnvironment();
        }

        void ApplyEnvironment()
        {
            var api = Environment.GetEnvironmentVariable("VENUE_API_URL");
            if (!string.IsNullOrEmpty(api)) baseUrl = api.TrimEnd('/');
            var token = Environment.GetEnvironmentVariable("VENUE_OPS_TOKEN");
            if (!string.IsNullOrEmpty(token)) opsToken = token.Trim();
        }

        public void StartPolling()
        {
            ApplyEnvironment();
            if (_loop == null)
            {
                _loop = StartCoroutine(Poll());
                Debug.Log("[Control] 轮询控幕状态 → " + baseUrl + (string.IsNullOrEmpty(opsToken) ? "" : "（带 X-Ops-Token）"));
            }
        }

        public void StopPolling()
        {
            if (_loop != null) { StopCoroutine(_loop); _loop = null; }
        }

        IEnumerator Poll()
        {
            while (true)
            {
                var ok = false;
                using (var req = UnityWebRequest.Get(baseUrl + "/api/v1/control/state"))
                {
                    req.timeout = 2;
                    if (!string.IsNullOrEmpty(opsToken)) req.SetRequestHeader("X-Ops-Token", opsToken);
                    yield return req.SendWebRequest();
                    if (req.result == UnityWebRequest.Result.Success)
                    {
                        try
                        {
                            var s = JsonUtility.FromJson<ControlState>(req.downloadHandler.text);
                            if (s != null)
                            {
                                ok = true;
                                if (!IsOnline && _loggedOffline)
                                    Debug.Log("[Control] venue-api 控幕通道已恢复在线");
                                IsOnline = true;
                                ConsecutiveFailures = 0;
                                LastError = null;
                                _loggedOffline = false;
                                Apply(s);
                            }
                        }
                        catch (Exception e)
                        {
                            LastError = e.Message;
                            Debug.LogWarning("[Control] 控幕解析异常：" + e.Message);
                        }
                    }
                    else
                    {
                        LastError = req.error;
                    }
                }

                if (!ok)
                {
                    IsOnline = false;
                    ConsecutiveFailures++;
                    if (!_loggedOffline && ConsecutiveFailures >= 3)
                    {
                        _loggedOffline = true;
                        Debug.LogWarning("[Control] venue-api 暂不可达（" + LastError + "），进入退避重连");
                    }
                }

                var baseWait = Mathf.Max(0.25f, pollInterval);
                var wait = ok
                    ? baseWait
                    : Mathf.Min(maxBackoffSeconds, baseWait * Mathf.Pow(2f, Mathf.Min(4, ConsecutiveFailures - 1)));
                yield return new WaitForSecondsRealtime(wait);
            }
        }

        void Apply(ControlState s)
        {
            if (_last != null && _last.command == s.command && _last.segment == s.segment
                && _last.paused == s.paused && Mathf.Approximately(_last.volume, s.volume)) return;
            _last = s;
            VenueBus.Publish("control.state", "venue-api", s);
        }

        public void Simulate(string command, string segment = null, float volume = 1f)
        {
            var s = new ControlState { command = command, segment = segment, volume = volume, paused = command == "pause" };
            Apply(s);
        }
    }
}
