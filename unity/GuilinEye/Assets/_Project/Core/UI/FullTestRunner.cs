using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using GuilinEye.Core;
using GuilinEye.Hardware;
using GuilinEye.Installations;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

namespace GuilinEye.UI
{
    /// <summary>
    /// 最高规格自动化测试：
    ///   -suite matrix  逐模块逐交互 + 阈值上下边界 + 冷却/心跳
    ///   -suite cross   分区整装（Entrance/Education/Hall）跨模块联动与并发
    ///   -suite h5      B04/C03/C04/C05 从 H5 写入到 Unity 回读
    ///   -suite fault   输入中断恢复、切场景时的事件乱序
    ///   -suite soak    30 分钟长稳，FPS/内存采样
    /// 全部走 SensorHub 正式入口（VT 虚拟传感器），不接任何真硬件。
    /// </summary>
    public class FullTestRunner : MonoBehaviour
    {
        class Row
        {
            public string suite;
            public string name;
            public string module;
            public string signal;
            public int actions;
            public int logs;
            public string expect;
            public string verdict;
            public string note;
        }

        readonly List<Row> _rows = new List<Row>();
        readonly List<string> _logs = new List<string>();
        string _dir;
        string _suite;
        string _watchId;
        int _exceptions;
        float _soakMinutes = 30f;

        public static FullTestRunner Attach()
        {
            var go = new GameObject("FullTestRunner");
            DontDestroyOnLoad(go);
            return go.AddComponent<FullTestRunner>();
        }

        void OnEnable() { Application.logMessageReceived += OnLog; }
        void OnDisable() { Application.logMessageReceived -= OnLog; }

        void OnLog(string msg, string stack, LogType type)
        {
            if (type == LogType.Exception) _exceptions++;
            if (type == LogType.Error && msg != null && msg.Contains("Exception")) _exceptions++;
            if (!string.IsNullOrEmpty(_watchId) && msg != null && msg.StartsWith("[" + _watchId + "]"))
                _logs.Add(msg);
        }

        public void Begin(string suite, string dir, float soakMinutes)
        {
            _suite = suite;
            _dir = dir;
            _soakMinutes = soakMinutes;
            StartCoroutine(Run());
        }

        IEnumerator Run()
        {
            Directory.CreateDirectory(_dir);
            // 测试版 venue-api 在本机 5099；H5FeedPoller 默认 8080 会永远离线，
            // 这里显式把测试入口对齐到实际 API（正式部署可用 VENUE_API_URL 覆盖）。
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VENUE_API_URL")))
                Environment.SetEnvironmentVariable("VENUE_API_URL", BaseUrl);
            if (ConfigDatabase.Installations == null) ConfigDatabase.Load();
            yield return new WaitForSeconds(1.0f);
            Debug.Log("[Suite] 开始 " + _suite + " → " + _dir);

            if (_suite == "matrix") yield return Matrix();
            else if (_suite == "cross") yield return Cross();
            else if (_suite == "h5") yield return H5();
            else if (_suite == "fault") yield return Fault();
            else if (_suite == "soak") yield return Soak();

            WriteReport();
            yield return new WaitForSeconds(0.4f);
            Application.Quit();
        }

        // ---------------- matrix ----------------
        class Signal
        {
            public string[] zones;
            public string kind = "point";
            public float sec = 2f;
            public int count = 1;
            public string prepare;
        }

        IEnumerator Matrix()
        {
            yield return Case("A01 迎客 presence", "A01", "A01", Sig("S3-ENTRY", "presence", 2.5f), "greet", 1, -1, null);
            yield return Case("A03 招手 presence", "A03", "A03", Sig("S3-ENTRY", "presence", 2.5f), "greet", 1, -1, null);
            yield return Case("A04 入卷 point", "A04", "A04", Sig("T1", "point", 2.5f), "a04.presence", 1, -1, null);
            yield return Case("B01 T1 长按 3s", "B01", "B01", Sig("T1", "point", 3.4f), "counter", 1, -1, null);
            yield return Case("B01 T2 掠过", "B01", "B01", Sig("T2", "point", 2.5f), "dissolve", 1, -1, null);
            yield return Case("B01 T3 悬停 0.8s", "B01", "B01", Sig("T3", "point", 1.2f), "moon", 1, -1, null);
            yield return Case("B01 三卡同时", "B01", "B01", Sig(new[] { "T1", "T2", "T3" }, "point", 2.4f), "easterEgg.future", 1, -1, null);
            yield return Case("B02 T4-MIFEN 热点", "B02", "B02", Sig("T4-MIFEN", "point", 1.4f), "b02.hotspot.mifen", 1, -1, null);
            yield return Case("B03 朝阳触水", "B03", "B03", Sig("T5", "point", 2.2f), "duel.teamA", 2, -1, null);
            yield return Case("B03 水月触水", "B03", "B03", Sig("T6", "point", 2.2f), "duel.teamB", 2, -1, null);
            yield return Case("B03 T7 长按 1.5s", "B03", "B03", Sig("T7", "point", 1.8f), "titleStone", 1, -1, null);
            yield return Case("B03 T8 划入开局", "B03", "B03", Sig("T8", "point", 1.8f), "enterDuel", 1, -1, null);
            yield return Case("C01 对局挥手", "C01", "C01", Sig("C01", "gesture", 5.0f), "driveElephant", 1, -1, null, "c01");
            yield return CaseC02();
            yield return Case("D01 三人踩点", "D01", "D01", Sig(new[] { "F1", "F5", "F9" }, "presence", 4.0f), "step", 3, -1, null);
            yield return Case("D02 花境三点", "D02", "D02", Sig(new[] { "F1", "F3", "F5" }, "presence", 4.0f), "", 3, -1, null);
            yield return Case("D03 中线三点", "D03", "D03", Sig(new[] { "F4", "F5", "F6" }, "presence", 4.0f), "", 3, -1, null);
            yield return Case("D04 水线三点", "D04", "D04", Sig(new[] { "F1", "F2", "F3" }, "count", 4.0f), "swipe", 3, -1, null);
            yield return Case("D05 群蝶三点", "D05", "D05", Sig(new[] { "F1", "F2", "F3" }, "presence", 4.0f), "", 3, -1, null);

            // 边界：阈值下方必须不触发
            yield return Case("边界 B01 T1 2.6s", "B01", "B01", Sig("T1", "point", 2.6f), "counter", 0, 0, null);
            yield return Case("边界 B01 T3 0.6s", "B01", "B01", Sig("T3", "point", 0.6f), "moon", 0, 0, null);
            yield return Case("边界 B01 T3 1.0s", "B01", "B01", Sig("T3", "point", 1.0f), "moon", 1, -1, null);
            yield return Case("边界 B02 0.5s", "B02", "B02", Sig("T4-MIFEN", "point", 0.5f), "b02.hotspot.", 0, 0, null);
            yield return Case("边界 B02 1.1s", "B02", "B02", Sig("T4-MIFEN", "point", 1.1f), "b02.hotspot.", 1, -1, null);
            yield return Case("边界 B03 T7 1.2s", "B03", "B03", Sig("T7", "point", 1.2f), "titleStone", 0, 0, null);
            yield return Case("边界 B03 T7 1.8s", "B03", "B03", Sig("T7", "point", 1.8f), "titleStone", 1, -1, null);
            yield return DwellCase();
            yield return CooldownA01();
            yield return CooldownB01Multi();
        }

        static Signal Sig(string zone, string kind, float sec)
        {
            return new Signal { zones = new[] { zone }, kind = kind, sec = sec };
        }

        static Signal Sig(string[] zones, string kind, float sec)
        {
            return new Signal { zones = zones, kind = kind, sec = sec };
        }

        IEnumerator Case(string name, string scene, string moduleId, Signal sig, string expectAction,
                         int min, int max, string expectLog, string prepare = null)
        {
            yield return LoadScene(scene);
            var inst = FindModule(moduleId);
            var row = NewRow(name, moduleId, Describe(sig), expectAction + "∈[" + min + "," + (max < 0 ? "∞" : max.ToString()) + "]");
            if (inst == null)
            {
                row.verdict = "FAIL";
                row.note = "场景无此模块";
                _rows.Add(row);
                yield break;
            }

            if (prepare == "c01") inst.SeekSegment("对局");
            yield return new WaitForSeconds(0.35f);

            ModuleProbe.Reset(moduleId);
            _logs.Clear();
            _watchId = moduleId;
            var vt = SensorHub.Instance != null ? SensorHub.Instance.Get("VT") as VirtualSensorProvider : null;
            if (vt == null)
            {
                row.verdict = "FAIL";
                row.note = "VT 虚拟传感器未注册";
                _rows.Add(row);
                _watchId = null;
                yield break;
            }

            if (sig.kind == "gesture") vt.PlayGestures(sig.zones[0], new[] { "swipe_left", "swipe_right" }, sig.sec, 0.7f);
            else vt.Play(sig.zones, sig.kind, sig.sec, sig.kind == "point" ? 10f : 5f, null, sig.count);

            yield return new WaitForSeconds(sig.sec + 0.4f);
            vt.Stop();
            yield return new WaitForSeconds(0.25f);

            var actions = ModuleProbe.CountPrefix(moduleId, expectAction);
            row.actions = actions;
            row.logs = _logs.Count;
            var logOk = string.IsNullOrEmpty(expectLog) || _logs.Exists(l => l.Contains(expectLog));
            var ok = actions >= min && (max < 0 || actions <= max) && logOk;
            row.verdict = ok ? "PASS" : "FAIL";
            if (!ok) row.note = "probe=" + ModuleProbe.Dump(moduleId);
            _rows.Add(row);
            _watchId = null;
            Debug.Log("[Suite] " + row.verdict + " " + name + " actions=" + actions + " logs=" + row.logs + " " + row.note);
        }

        IEnumerator CaseC02()
        {
            yield return LoadScene("C02");
            var inst = FindModule("C02");
            var row = NewRow("C02 三关手势", "C02", "gesture cycle × 3 stages", "gesture.1/2/3 each ≥1");
            if (inst == null) { row.verdict = "FAIL"; _rows.Add(row); yield break; }
            ModuleProbe.Reset("C02");
            _logs.Clear();
            _watchId = "C02";
            var vt = SensorHub.Instance.Get("VT") as VirtualSensorProvider;
            vt.PlayGestures("C02", new[] { "wave", "swipe_left", "raise_hands", "jump" }, 9f, 0.5f);
            foreach (var stage in new[] { "拨云", "划江", "唤雨" })
            {
                inst.SeekSegment(stage);
                yield return new WaitForSeconds(1.9f);
            }
            vt.Stop();
            yield return new WaitForSeconds(0.2f);
            var a1 = ModuleProbe.Count("C02", "gesture.1");
            var a2 = ModuleProbe.Count("C02", "gesture.2");
            var a3 = ModuleProbe.Count("C02", "gesture.3");
            row.actions = a1 + a2 + a3;
            row.logs = _logs.Count;
            row.verdict = (a1 >= 1 && a2 >= 1 && a3 >= 1) ? "PASS" : "FAIL";
            if (row.verdict == "FAIL") row.note = "gesture.1=" + a1 + " gesture.2=" + a2 + " gesture.3=" + a3;
            _rows.Add(row);
            _watchId = null;
        }

        IEnumerator DwellCase()
        {
            yield return LoadScene("D01");
            var inst = FindModule("D01");
            var row = NewRow("D01 站立心跳不重复计步", "D01", "presence F1 4s @5Hz", "step=1 且站立日志=1");
            if (inst == null) { row.verdict = "FAIL"; _rows.Add(row); yield break; }
            ModuleProbe.Reset("D01");
            _logs.Clear();
            _watchId = "D01";
            var vt = SensorHub.Instance.Get("VT") as VirtualSensorProvider;
            vt.Play(new[] { "F1" }, "presence", 4.2f, 5f);
            yield return new WaitForSeconds(4.6f);
            vt.Stop();
            yield return new WaitForSeconds(0.2f);
            var steps = ModuleProbe.Count("D01", "step");
            var dwellLogs = _logs.FindAll(l => l.Contains("站立")).Count;
            row.actions = steps;
            row.verdict = (steps == 1 && dwellLogs >= 1) ? "PASS" : "FAIL";
            if (row.verdict == "FAIL") row.note = "step=" + steps + " dwellLogs=" + dwellLogs;
            _rows.Add(row);
            _watchId = null;
        }

        IEnumerator CooldownA01()
        {
            yield return LoadScene("A01");
            var inst = FindModule("A01");
            var row = NewRow("A01 90s 冷却", "A01", "presence 0.8s ×2（间隔0.4s）", "greet=1");
            if (inst == null) { row.verdict = "FAIL"; _rows.Add(row); yield break; }
            ModuleProbe.Reset("A01");
            _logs.Clear();
            _watchId = "A01";
            var vt = SensorHub.Instance.Get("VT") as VirtualSensorProvider;
            vt.Play(new[] { "S3-ENTRY" }, "presence", 0.8f, 5f);
            yield return new WaitForSeconds(1.0f);
            vt.Play(new[] { "S3-ENTRY" }, "presence", 0.8f, 5f);
            yield return new WaitForSeconds(1.0f);
            vt.Stop();
            yield return new WaitForSeconds(0.2f);
            var greet = ModuleProbe.Count("A01", "greet");
            row.actions = greet;
            row.verdict = greet == 1 ? "PASS" : "FAIL";
            if (row.verdict == "FAIL") row.note = "greet=" + greet;
            _rows.Add(row);
            _watchId = null;
        }

        IEnumerator CooldownB01Multi()
        {
            yield return LoadScene("B01");
            var inst = FindModule("B01");
            var row = NewRow("B01 彩蛋 8s 冷却", "B01", "三卡同时 ×2（间隔1.5s）", "easterEgg=1");
            if (inst == null) { row.verdict = "FAIL"; _rows.Add(row); yield break; }
            ModuleProbe.Reset("B01");
            _logs.Clear();
            _watchId = "B01";
            var vt = SensorHub.Instance.Get("VT") as VirtualSensorProvider;
            vt.Play(new[] { "T1", "T2", "T3" }, "point", 2.0f, 10f);
            yield return new WaitForSeconds(2.2f);
            vt.Play(new[] { "T1", "T2", "T3" }, "point", 2.0f, 10f);
            yield return new WaitForSeconds(2.2f);
            vt.Stop();
            yield return new WaitForSeconds(0.2f);
            var n = ModuleProbe.Count("B01", "easterEgg.future");
            row.actions = n;
            row.verdict = n == 1 ? "PASS" : "FAIL";
            if (row.verdict == "FAIL") row.note = "easterEgg=" + n;
            _rows.Add(row);
            _watchId = null;
        }

        // ---------------- cross ----------------
        IEnumerator Cross()
        {
            yield return LoadScene("Entrance");
            var a01 = FindModule("A01");
            var a03 = FindModule("A03");
            ModuleProbe.Reset("A01"); ModuleProbe.Reset("A03"); _logs.Clear(); _watchId = "A01";
            var row = NewRow("A01→A03 迎客联动", "A01/A03", "presence S3-ENTRY 2.5s", "A01.greet≥1 且 A03.greet≥1");
            if (a01 == null || a03 == null) { row.verdict = "FAIL"; row.note = "分区内缺模块"; }
            else
            {
                var vt = SensorHub.Instance.Get("VT") as VirtualSensorProvider;
                vt.Play(new[] { "S3-ENTRY" }, "presence", 2.5f, 5f);
                yield return new WaitForSeconds(2.9f);
                vt.Stop();
                yield return new WaitForSeconds(0.3f);
                var g1 = ModuleProbe.Count("A01", "greet");
                var g3 = ModuleProbe.Count("A03", "greet");
                row.actions = g1 + g3;
                row.verdict = (g1 >= 1 && g3 >= 1) ? "PASS" : "FAIL";
                row.note = "A01=" + g1 + " A03=" + g3;
            }
            _watchId = null;
            _rows.Add(row);

            yield return LoadScene("Education");
            var b03 = FindModule("B03");
            _logs.Clear(); _watchId = "B03";
            row = NewRow("B03 双人对局计分", "B03", "T5+T6 各 2.2s", "duel.teamA≥2 且 duel.teamB≥2");
            ModuleProbe.Reset("B03");
            if (b03 == null) { row.verdict = "FAIL"; row.note = "分区内缺 B03"; }
            else
            {
                var vt = SensorHub.Instance.Get("VT") as VirtualSensorProvider;
                vt.Play(new[] { "T5", "T6" }, "point", 2.6f, 10f);
                yield return new WaitForSeconds(3.0f);
                vt.Stop();
                yield return new WaitForSeconds(0.3f);
                var a = ModuleProbe.Count("B03", "duel.teamA");
                var b = ModuleProbe.Count("B03", "duel.teamB");
                row.actions = a + b;
                row.verdict = (a >= 2 && b >= 2) ? "PASS" : "FAIL";
                row.note = "A=" + a + " B=" + b;
            }
            _watchId = null;
            _rows.Add(row);

            yield return LoadScene("Hall");
            var ids = new[] { "D01", "D02", "D03", "D04", "D05" };
            var zoneSets = new[]
            {
                new[] { "F1", "F5", "F9" },
                new[] { "F1", "F3", "F5" },
                new[] { "F4", "F5", "F6" },
                new[] { "F1", "F2", "F3" },
                new[] { "F1", "F2", "F3" }
            };
            row = NewRow("Hall 五分镜逐段踩踏", "D01–D05", "SeekAll 逐段 + 各模块自有分区 3.4s", "五个模块各自有动作");
            var venue = FindAnyObjectByType<VenueBootstrap>();
            _logs.Clear();
            var vt2 = SensorHub.Instance.Get("VT") as VirtualSensorProvider;
            var detail = new List<string>();
            var okCount = 0;
            for (var i = 0; i < ids.Length; i++)
            {
                var id = ids[i];
                ModuleProbe.Reset(id);
                if (venue != null) venue.SeekAll(id);
                yield return new WaitForSeconds(0.5f);
                vt2.Play(zoneSets[i], "presence", 3.4f, 5f);
                yield return new WaitForSeconds(3.8f);
                vt2.Stop();
                yield return new WaitForSeconds(0.3f);
                var n = ModuleProbe.CountPrefix(id, "step") + ModuleProbe.CountPrefix(id, "swipe");
                if (n > 0) okCount++;
                detail.Add(id + "=" + n);
            }
            row.actions = okCount;
            row.verdict = okCount == 5 ? "PASS" : "FAIL";
            row.note = string.Join(" ", detail.ToArray());
            _rows.Add(row);
        }

        // ---------------- h5 ----------------
        [Serializable] class QItem { public int id; public string title; }
        [Serializable] class QList { public QItem[] items; }
        [Serializable] class QEnv { public bool ok; public QList data; }
        [Serializable] class AnsRequest { public string sessionId; public int questionId; public int answer; public string age; }
        [Serializable] class AnsResult { public bool correct; public string dropChar; }
        [Serializable] class AnsEnv { public bool ok; public AnsResult data; }
        [Serializable] class TextReq { public string text; public string nickname; }
        [Serializable] class WorkReq { public string nickname; public string paper; public string image; }
        [Serializable] class OrderReq { public string skuId; public string pattern; public string color; public string size; }

        const string BaseUrl = "http://127.0.0.1:5099";

        IEnumerator H5()
        {
            yield return LoadScene("Education");
            // 等首轮轮询把历史墙事件回放完，再清日志，确保断言只认本次 POST 的新增。
            yield return new WaitForSeconds(3.2f);
            var row = NewRow("B04 答题落字上墙", "B04", "POST /b04/answers → H5FeedPoller", "模块日志含「落字」");
            _logs.Clear(); _watchId = "B04";
            var qid = 0;
            using (var req = UnityWebRequest.Get(BaseUrl + "/api/v1/b04/questions?age=成人"))
            {
                req.timeout = 5;
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    var env = JsonUtility.FromJson<QEnv>(req.downloadHandler.text);
                    if (env != null && env.data != null && env.data.items != null && env.data.items.Length > 0)
                        qid = env.data.items[0].id;
                }
            }
            var correct = false;
            var got = "";
            for (var a = 0; a < 4 && !correct; a++)
            {
                var body = new AnsRequest { sessionId = "suite-" + DateTime.Now.Ticks, questionId = qid, answer = a, age = "成人" };
                using (var req = UnityWebRequest.Post(BaseUrl + "/api/v1/b04/answers", JsonUtility.ToJson(body), "application/json"))
                {
                    req.timeout = 5;
                    yield return req.SendWebRequest();
                    if (req.result == UnityWebRequest.Result.Success)
                    {
                        var env = JsonUtility.FromJson<AnsEnv>(req.downloadHandler.text);
                        if (env != null && env.data != null && env.data.correct) { correct = true; got = env.data.dropChar; }
                    }
                    else got = "HTTP " + req.responseCode;
                }
            }
            var deadline = Time.time + 10f;
            while (Time.time < deadline && !_logs.Exists(l => l.Contains("落字")))
                yield return new WaitForSeconds(0.5f);
            row.actions = _logs.FindAll(l => l.Contains("落字")).Count;
            row.verdict = (correct && row.actions > 0) ? "PASS" : "FAIL";
            row.note = correct ? ("落字=" + got) : ("答题未命中 " + got);
            _rows.Add(row);
            _watchId = null;

            yield return LoadScene("Family");
            yield return new WaitForSeconds(3.2f);
            yield return H5One("C03 放灯", "C03", "/api/v1/c03/blessings", JsonUtility.ToJson(new TextReq { text = "平安", nickname = "测试" }), "放灯");
            yield return H5One("C04 共绘入格", "C04", "/api/v1/c04/works",
                JsonUtility.ToJson(new WorkReq { nickname = "测试", paper = "自由", image = TinyPng() }), "画作入");
            yield return H5One("C05 下单取件", "C05", "/api/v1/c05/orders",
                JsonUtility.ToJson(new OrderReq { skuId = "tuanshan", pattern = "stone", color = "shilv", size = "M" }), "下单成功");
        }

        IEnumerator H5One(string name, string moduleId, string path, string json, string expectLog)
        {
            var row = NewRow(name, moduleId, "POST " + path, "模块日志含「" + expectLog + "」");
            ModuleProbe.Reset(moduleId);
            _logs.Clear(); _watchId = moduleId;
            using (var req = UnityWebRequest.Post(BaseUrl + path, json, "application/json"))
            {
                req.timeout = 6;
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success) row.note = "HTTP " + req.responseCode;
            }
            var deadline = Time.time + 10f;
            while (Time.time < deadline && !_logs.Exists(l => l.Contains(expectLog)))
                yield return new WaitForSeconds(0.5f);
            row.actions = _logs.FindAll(l => l.Contains(expectLog)).Count;
            row.verdict = row.actions > 0 ? "PASS" : "FAIL";
            _rows.Add(row);
            _watchId = null;
        }

        static string TinyPng()
        {
            return "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";
        }

        // ---------------- fault ----------------
        IEnumerator Fault()
        {
            yield return LoadScene("B01");
            var b01 = FindModule("B01");
            var row = NewRow("输入中断后恢复", "B01", "point T1 1s → 断流 → 重新按 3.4s", "断流后仍能触发 counter");
            ModuleProbe.Reset("B01");
            _logs.Clear(); _watchId = "B01";
            var vt = SensorHub.Instance.Get("VT") as VirtualSensorProvider;
            vt.Play(new[] { "T1" }, "point", 6f, 10f);
            yield return new WaitForSeconds(1.0f);
            vt.Stop();                       // 模拟雷达断流，补 leave
            yield return new WaitForSeconds(0.6f);
            vt.Play(new[] { "T1" }, "point", 3.5f, 10f);
            yield return new WaitForSeconds(3.9f);
            vt.Stop();
            yield return new WaitForSeconds(0.3f);
            var n = ModuleProbe.Count("B01", "counter");
            row.actions = n;
            row.verdict = n >= 1 ? "PASS" : "FAIL";
            row.note = "counter=" + n + " exceptions=" + _exceptions;
            _rows.Add(row);
            _watchId = null;

            // 切场景时持续灌点，检查无异常、切后仍可用
            yield return LoadScene("B01");
            var row2 = NewRow("切场景时事件乱序", "B01→A01", "持续 point 中 LoadScene(A01)", "无异常且 A01 可再触发");
            _watchId = null;
            vt.Play(new[] { "T1", "T2", "T3" }, "point", 8f, 10f);
            yield return new WaitForSeconds(0.8f);
            SceneManager.LoadScene("A01");
            yield return null;
            yield return new WaitForSeconds(2.2f);
            ModuleProbe.Reset("A01");
            _logs.Clear(); _watchId = "A01";
            vt.Play(new[] { "S3-ENTRY" }, "presence", 2.2f, 5f);
            yield return new WaitForSeconds(2.6f);
            vt.Stop();
            yield return new WaitForSeconds(0.2f);
            var g = ModuleProbe.Count("A01", "greet");
            row2.actions = g;
            row2.verdict = (g >= 1 && _exceptions == 0) ? "PASS" : "FAIL";
            row2.note = "greet=" + g + " exceptions=" + _exceptions;
            _rows.Add(row2);
            _watchId = null;
        }

        // ---------------- soak ----------------
        IEnumerator Soak()
        {
            var csv = new StringBuilder("t_sec,scene,fps,mem_mb,exceptions,events\n");
            var scenes = new[] { "Entrance", "Education", "Family", "Hall" };
            var start = Time.realtimeSinceStartup;
            var total = _soakMinutes * 60f;
            var ev = SensorHub.Instance.Get("VT") as VirtualSensorProvider;
            var sampleAt = 0f;
            var frames = 0;
            var lastFrames = Time.frameCount;
            var lastSample = Time.realtimeSinceStartup;
            var minFps = float.MaxValue;
            var maxMem = 0f;
            var samples = 0;
            var sceneIndex = -1;
            // 压测必须锁 60fps：隐藏窗口下 Unity 会跑数千 fps，minFps 就失去意义。
            var prevTarget = Application.targetFrameRate;
            var prevVsync = QualitySettings.vSyncCount;
            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;

            while (Time.realtimeSinceStartup - start < total)
            {
                if (Time.realtimeSinceStartup - start >= (sceneIndex + 1) * 60f)
                {
                    sceneIndex++;
                    var scene = scenes[sceneIndex % scenes.Length];
                    SceneManager.LoadScene(scene);
                    yield return null;
                    yield return new WaitForSeconds(1.8f);
                    switch (sceneIndex % scenes.Length)
                    {
                        case 0: ev.Play(new[] { "S3-ENTRY" }, "presence", 55f, 5f); break;
                        case 1: ev.Play(new[] { "T1", "T5", "T6" }, "point", 55f, 10f); break;
                        case 2: ev.Play(new[] { "C01", "C02" }, "gesture", 55f, 0.8f); break;
                        default: ev.Play(new[] { "F1", "F5", "F9" }, "count", 55f, 5f, null, 3); break;
                    }
                }

                if (Time.realtimeSinceStartup - lastSample >= 5f)
                {
                    var now = Time.realtimeSinceStartup;
                    var fps = (Time.frameCount - lastFrames) / (now - lastSample);
                    lastFrames = Time.frameCount;
                    lastSample = now;
                    var mem = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() / (1024f * 1024f);
                    if (fps < minFps) minFps = fps;
                    if (mem > maxMem) maxMem = mem;
                    samples++;
                    csv.AppendLine(string.Format("{0:F0},{1},{2:F1},{3:F1},{4},{5}",
                        now - start, scenes[sceneIndex % scenes.Length], fps, mem, _exceptions, ev != null ? ev.Emitted : 0));
                }
                yield return null;
            }

            ev.Stop();
            Application.targetFrameRate = prevTarget;
            QualitySettings.vSyncCount = prevVsync;
            var path = Path.Combine(_dir, "soak.csv");
            File.WriteAllText(path, csv.ToString(), new UTF8Encoding(false));
            var row = NewRow("30 分钟长稳", "全部", "四分区轮转 + 持续事件", "0 异常 / 最低 FPS / 峰值内存");
            row.actions = _exceptions;
            row.verdict = _exceptions == 0 && samples > 0 && minFps > 20f ? "PASS" : "FAIL";
            row.note = "minFps=" + minFps.ToString("F1") + " maxMemMB=" + maxMem.ToString("F1") + " samples=" + samples + " exceptions=" + _exceptions;
            _rows.Add(row);
        }

        // ---------------- helpers ----------------
        Row NewRow(string name, string module, string signal, string expect)
        {
            return new Row { suite = _suite, name = name, module = module, signal = signal, expect = expect, verdict = "FAIL", note = "" };
        }

        static string Describe(Signal s)
        {
            return s.kind + " " + string.Join("+", s.zones) + " " + s.sec.ToString("F1") + "s";
        }

        IEnumerator LoadScene(string scene)
        {
            if (SceneManager.GetActiveScene().name != scene)
            {
                SceneManager.LoadScene(scene);
                yield return null;
                yield return new WaitForSeconds(1.7f);
            }
            else yield return new WaitForSeconds(0.4f);
        }

        static InstallationBase FindModule(string id)
        {
            var all = FindObjectsByType<InstallationBase>(FindObjectsSortMode.None);
            foreach (var m in all) if (m != null && m.Id == id) return m;
            return null;
        }

        void WriteReport()
        {
            var sb = new StringBuilder();
            sb.AppendLine("桂林之眼 最高规格自动化测试 · " + _suite);
            sb.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("入口：SensorHub ← VT 虚拟传感器（无任何真实硬件）");
            sb.AppendLine();
            sb.AppendLine("结论  用例                                 模块        动作  日志  期望");
            sb.AppendLine("--------------------------------------------------------------------------------------------");
            int pass = 0, fail = 0;
            foreach (var r in _rows)
            {
                if (r.verdict == "PASS") pass++; else fail++;
                sb.AppendLine(string.Format("{0,-5} {1,-34} {2,-10} {3,4} {4,5}  {5}{6}",
                    r.verdict, r.name, r.module, r.actions, r.logs, r.expect,
                    string.IsNullOrEmpty(r.note) ? "" : ("  [" + r.note + "]")));
            }
            sb.AppendLine("--------------------------------------------------------------------------------------------");
            sb.AppendLine("合计 " + _rows.Count + " 项：PASS " + pass + "，FAIL " + fail);
            var path = Path.Combine(_dir, "suite_" + _suite + ".txt");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            Debug.Log("[Suite] 报告 " + path + "\n" + sb);
        }
    }
}
