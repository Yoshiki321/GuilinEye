using System;
using System.Collections.Generic;
using GuilinEye.Core;
using GuilinEye.Shared;
using UnityEngine;

namespace GuilinEye.Integration
{
    [Serializable]
    public class ApiEnvelope<T>
    {
        public bool ok;
        public T data;
    }

    [Serializable]
    public class C03QueuePayload
    {
        public int limit;
        public int waiting;
        public C03Item[] items;
    }

    [Serializable]
    public class C03Item
    {
        public string id;
        public string text;
        public string status;
        public string createdAt;
    }

    [Serializable]
    public class C03AckPayload
    {
        public string id;
        public string status;
    }

    [Serializable]
    public class C03AckRequest
    {
        public string status;
    }

    [Serializable]
    public class B04WallPayload
    {
        public B04WallItem[] items;
    }

    [Serializable]
    public class B04WallItem
    {
        public int id;
        public string @char;
        public string at;
    }

    [Serializable]
    public class C04WallPayload
    {
        public C04WallItem[] items;
    }

    [Serializable]
    public class C04WallItem
    {
        public string id;
        public string nickname;
    }

    [Serializable]
    public class C05OrdersPayload
    {
        public C05OrderItem[] items;
    }

    [Serializable]
    public class C05OrderItem
    {
        public string orderId;
        public string pickupCode;
        public string status;
    }

    /// <summary>
    /// H5 → Unity 的单向事件拉取器。展馆局域网内默认 2s 轮询，具备请求并发保护与离线指数退避；
    /// 所有事件统一走 VenueBus，模块不直接依赖 HTTP。
    /// </summary>
    public class H5FeedPoller : MonoBehaviour
    {
        public string baseUrl = "http://127.0.0.1:8080";
        public float pollInterval = 2f;
        public float maxBackoffSeconds = 10f;
        public bool pollC03 = true;
        public bool pollB04 = true;
        public bool pollC04 = true;
        public bool pollC05 = true;
        public bool logErrors;

        public bool IsOnline { get; private set; }
        public int ConsecutiveFailures { get; private set; }

        JsonHttpClient _client;
        float _nextPoll;
        bool _running;
        int _b04After;
        readonly HashSet<string> _seenWishes = new HashSet<string>();
        readonly HashSet<string> _ackedWishes = new HashSet<string>();
        readonly HashSet<string> _seenWorks = new HashSet<string>();
        readonly HashSet<string> _seenOrders = new HashSet<string>();
        bool _c03InFlight;
        bool _b04InFlight;
        bool _c04InFlight;
        bool _c05InFlight;

        public void StartPoller()
        {
            if (_running) return;
            var env = Environment.GetEnvironmentVariable("VENUE_API_URL");
            if (!string.IsNullOrEmpty(env)) baseUrl = env.TrimEnd('/');
            else
            {
                // 测试包在 StreamingAssets/test-mode.json 里写了 h5 地址（二维码同源），
                // 默认 8080 只适用于按 README 单机起服务的正式机。
                try
                {
                    var tm = System.IO.Path.Combine(Application.streamingAssetsPath, "test-mode.json");
                    if (System.IO.File.Exists(tm))
                    {
                        var m = System.Text.RegularExpressions.Regex.Match(
                            System.IO.File.ReadAllText(tm), "\"h5\"\\s*:\\s*\"([^\"]+)\"");
                        if (m.Success) baseUrl = m.Groups[1].Value.TrimEnd('/');
                    }
                }
                catch (Exception) { }
            }
            _client = JsonHttpClient.Instance;
            if (_client == null)
            {
                var go = new GameObject("JsonHttpClient");
                _client = go.AddComponent<JsonHttpClient>();
            }
            _client.baseUrl = baseUrl;
            var token = Environment.GetEnvironmentVariable("VENUE_OPS_TOKEN");
            if (!string.IsNullOrEmpty(token)) _client.opsToken = token.Trim();
            _running = true;
            _nextPoll = Time.unscaledTime;
            Debug.Log("[H5Feed] 启动 → " + baseUrl + "，轮询 " + pollInterval + "s");
        }

        void MarkSuccess()
        {
            IsOnline = true;
            ConsecutiveFailures = 0;
        }

        void MarkFailure(string tag, string err)
        {
            IsOnline = false;
            ConsecutiveFailures = Mathf.Min(10, ConsecutiveFailures + 1);
            if (logErrors) Debug.LogWarning("[H5Feed] " + tag + " 失败：" + err);
        }

        void Update()
        {
            if (!_running || Time.unscaledTime < _nextPoll) return;
            var baseWait = Mathf.Max(0.5f, pollInterval);
            var wait = ConsecutiveFailures == 0
                ? baseWait
                : Mathf.Min(maxBackoffSeconds, baseWait * Mathf.Pow(1.6f, Mathf.Min(4, ConsecutiveFailures)));
            _nextPoll = Time.unscaledTime + wait;
            if (pollC03) PollC03();
            if (pollB04) PollB04();
            if (pollC04) PollC04();
            if (pollC05) PollC05();
        }

        void PollC03()
        {
            if (_c03InFlight) return;
            _c03InFlight = true;
            _client.Get<ApiEnvelope<C03QueuePayload>>("api/v1/c03/queue",
                env =>
                {
                    _c03InFlight = false;
                    MarkSuccess();
                    if (env == null || !env.ok || env.data == null || env.data.items == null) return;
                    for (var i = 0; i < env.data.items.Length; i++)
                    {
                        var item = env.data.items[i];
                        if (item == null || string.IsNullOrEmpty(item.id)) continue;
                        if (item.status == "done" || item.status == "displaying")
                        {
                            _seenWishes.Add(item.id);
                            continue;
                        }
                        if (Remember(_seenWishes, item.id))
                            VenueBus.Publish("c03.wish", "h5", item.text ?? "");
                        if (!_ackedWishes.Contains(item.id))
                            AckWish(item);
                    }
                },
                err =>
                {
                    _c03InFlight = false;
                    MarkFailure("C03 队列", err);
                });
        }

        void AckWish(C03Item item)
        {
            _client.Post<ApiEnvelope<C03AckPayload>>("api/v1/c03/blessings/" + item.id + "/ack",
                new C03AckRequest { status = "displaying" },
                env =>
                {
                    if (env != null && env.ok) Remember(_ackedWishes, item.id);
                },
                err => { if (logErrors) Debug.LogWarning("[H5Feed] C03 ack 失败：" + err); },
                "ack-" + item.id);
        }

        void PollB04()
        {
            if (_b04InFlight) return;
            _b04InFlight = true;
            _client.Get<ApiEnvelope<B04WallPayload>>("api/v1/b04/wall-events?after=" + _b04After,
                env =>
                {
                    _b04InFlight = false;
                    MarkSuccess();
                    if (env == null || !env.ok || env.data == null || env.data.items == null) return;
                    for (var i = 0; i < env.data.items.Length; i++)
                    {
                        var item = env.data.items[i];
                        if (item == null) continue;
                        _b04After = Mathf.Max(_b04After, item.id);
                        if (!string.IsNullOrEmpty(item.@char))
                            VenueBus.Publish("b04.dropChar", "h5", item.@char);
                    }
                },
                err =>
                {
                    _b04InFlight = false;
                    MarkFailure("B04", err);
                });
        }

        void PollC04()
        {
            if (_c04InFlight) return;
            _c04InFlight = true;
            _client.Get<ApiEnvelope<C04WallPayload>>("api/v1/c04/wall",
                env =>
                {
                    _c04InFlight = false;
                    MarkSuccess();
                    if (env == null || !env.ok || env.data == null || env.data.items == null) return;
                    for (var i = 0; i < env.data.items.Length; i++)
                    {
                        var item = env.data.items[i];
                        if (item == null || string.IsNullOrEmpty(item.id)) continue;
                        if (Remember(_seenWorks, item.id))
                            VenueBus.Publish("c04.work", "h5", item.id);
                    }
                },
                err =>
                {
                    _c04InFlight = false;
                    MarkFailure("C04", err);
                });
        }

        void PollC05()
        {
            if (_c05InFlight) return;
            _c05InFlight = true;
            _client.Get<ApiEnvelope<C05OrdersPayload>>("api/v1/c05/orders",
                env =>
                {
                    _c05InFlight = false;
                    MarkSuccess();
                    if (env == null || !env.ok || env.data == null || env.data.items == null) return;
                    for (var i = 0; i < env.data.items.Length; i++)
                    {
                        var item = env.data.items[i];
                        if (item == null || string.IsNullOrEmpty(item.pickupCode)) continue;
                        if (Remember(_seenOrders, item.pickupCode))
                            VenueBus.Publish("c05.order", "h5", item.pickupCode);
                    }
                },
                err =>
                {
                    _c05InFlight = false;
                    MarkFailure("C05", err);
                });
        }

        static bool Remember(HashSet<string> seen, string id)
        {
            // 展馆全天运行，集合必须有上限；超过阈值后清空会重放少量旧事件，但不会泄漏内存。
            if (seen.Count > 2500) seen.Clear();
            return seen.Add(id);
        }
    }
}
