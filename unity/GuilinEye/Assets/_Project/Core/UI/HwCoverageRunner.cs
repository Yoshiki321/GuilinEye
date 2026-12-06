using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using GuilinEye.Core;
using GuilinEye.Hardware;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

namespace GuilinEye.UI
{
    /// <summary>
    /// 软件层全量覆盖：不接任何真实硬件，只用虚拟设备（VirtualRadar / VirtualFemto / 合成摄像头）
    /// 从 SensorHub 的正式入口灌数据，逐个加载 18 个模块，统计“事件送达”和“模块业务日志”，
    /// 输出 coverage.txt + 每个模块一张截图。用法：GuilinEye.exe -hwTest -captureDir &lt;dir&gt;
    /// </summary>
    public class HwCoverageRunner : MonoBehaviour
    {
        class Row
        {
            public string id;
            public string device;
            public int events;
            public int logs;
            public string result;
            public string note;
        }

        readonly List<Row> _rows = new List<Row>();
        string _dir;
        string _watchId;
        InstallationBase _watchInst;
        int _logs;
        int _events;
        string _device;
        string _note;
        IDisposable _sub;

        public static HwCoverageRunner Attach()
        {
            var go = new GameObject("HwCoverageRunner");
            DontDestroyOnLoad(go);
            return go.AddComponent<HwCoverageRunner>();
        }

        public void Begin(string dir)
        {
            _dir = dir;
            StartCoroutine(Run());
        }

        void OnEnable() { Application.logMessageReceived += OnLog; }
        void OnDisable() { Application.logMessageReceived -= OnLog; }

        void OnLog(string msg, string stack, LogType type)
        {
            if (!string.IsNullOrEmpty(_watchId) && msg != null && msg.StartsWith("[" + _watchId + "]"))
                _logs++;
        }

        IEnumerator Run()
        {
            Directory.CreateDirectory(_dir);
            if (ConfigDatabase.Installations == null) ConfigDatabase.Load();
            var hub = SensorHub.Instance;
            if (hub != null)
                _sub = hub.Subscribe(e =>
                {
                    if (_watchInst == null || e == null) return;
                    foreach (var z in _watchInst.Zones)
                        if (z == e.zoneId) { _events++; break; }
                });

            Debug.Log("[HwTest] 开始：18 模块 × 虚拟硬件，输出 " + _dir);
            yield return new WaitForSeconds(1.0f);

            var mods = ConfigDatabase.Installations != null ? ConfigDatabase.Installations.modules : null;
            if (mods == null) { Debug.LogError("[HwTest] 没有 installations.json"); yield break; }

            for (var i = 0; i < mods.Length; i++)
            {
                var m = mods[i];
                if (SceneManager.GetActiveScene().name != m.id)
                {
                    SceneManager.LoadScene(m.id);
                    yield return null;
                    yield return new WaitForSeconds(1.8f);
                }
                else yield return new WaitForSeconds(0.6f);

                var inst = FindModule(m.id);
                _watchId = m.id;
                _watchInst = inst;
                _logs = 0;
                _events = 0;
                _device = "-";
                _note = "";

                if (inst == null)
                {
                    _note = "场景里没找到 InstallationBase";
                }
                else if (m.id == "A02")
                {
                    _device = "无输入（常驻）";
                    yield return new WaitForSeconds(2.0f);
                }
                else if (m.id == "B04" || m.id == "C03" || m.id == "C04" || m.id == "C05")
                {
                    _device = "H5/venue-api";
                    yield return CheckH5(m.id);
                }
                else
                {
                    yield return Drive(m.id, inst);
                }

                yield return new WaitForEndOfFrame();
                var shot = Path.Combine(_dir, "hw_" + (i + 1).ToString("00") + "_" + m.id + ".png");
                ScreenCapture.CaptureScreenshot(shot, 1);
                yield return new WaitForSeconds(0.35f);

                var row = new Row
                {
                    id = m.id,
                    device = _device,
                    events = _events,
                    logs = _logs,
                    note = _note
                };
                if (m.id == "A02") { row.result = "PASS"; row.note = "常驻展项，无交互输入"; }
                else if (_device.StartsWith("H5")) row.result = _note.StartsWith("200") ? "PASS" : "FAIL";
                else if (_logs > 0) row.result = "PASS";
                else if (_events > 0) row.result = "WARN";
                else row.result = "FAIL";
                _rows.Add(row);
                Debug.Log("[HwTest] " + row.id + " " + row.result + " device=" + row.device +
                          " events=" + row.events + " logs=" + row.logs + " " + row.note);
                _watchId = null;
                _watchInst = null;
            }

            WriteReport();
            if (_sub != null) _sub.Dispose();
            yield return new WaitForSeconds(0.5f);
            Application.Quit();
        }

        static InstallationBase FindModule(string id)
        {
            var all = FindObjectsByType<InstallationBase>(FindObjectsSortMode.None);
            foreach (var m in all) if (m != null && m.Id == id) return m;
            return null;
        }

        IEnumerator Drive(string id, InstallationBase inst)
        {
            var hub = SensorHub.Instance;
            VirtualRadar vr = VirtualRadar.Instance;

            switch (id)
            {
                case "A01":
                case "A03":
                {
                    var vf = hub != null ? hub.Get("S3") as VirtualFemtoProvider : null;
                    _device = "S3 虚拟Femto(presence)";
                    if (vf == null) { _note = "S3 不是虚拟 Femto"; yield break; }
                    vf.Play("presence");
                    yield return new WaitForSeconds(4.5f);
                    vf.Stop();
                    break;
                }
                case "C01":
                {
                    var vf = hub != null ? hub.Get("S1") as VirtualFemtoProvider : null;
                    _device = "S1 虚拟Femto(c01)";
                    if (vf == null) { _note = "S1 不是虚拟 Femto"; yield break; }
                    inst.SeekSegment("对局");
                    yield return new WaitForSeconds(0.4f);
                    vf.Play("c01");
                    yield return new WaitForSeconds(5.0f);
                    vf.Stop();
                    break;
                }
                case "C02":
                {
                    var vf = hub != null ? hub.Get("S2") as VirtualFemtoProvider : null;
                    _device = "S2 虚拟Femto(c02)";
                    if (vf == null) { _note = "S2 不是虚拟 Femto"; yield break; }
                    vf.Play("c02");
                    var stages = new[] { "拨云", "划江", "唤雨" };
                    for (var i = 0; i < stages.Length; i++)
                    {
                        inst.SeekSegment(stages[i]);
                        yield return new WaitForSeconds(2.2f);
                    }
                    vf.Stop();
                    break;
                }
                default:
                {
                    VirtualRadar.Scenario s;
                    if (id == "A04") s = VirtualRadar.Scenario.A04;
                    else if (id == "B01") s = VirtualRadar.Scenario.B01;
                    else if (id == "B02") s = VirtualRadar.Scenario.B02;
                    else if (id == "B03") s = VirtualRadar.Scenario.B03;
                    else if (id == "D03") s = VirtualRadar.Scenario.D03;
                    else s = VirtualRadar.Scenario.Floor;

                    _device = "R1/R2/IR 虚拟雷达(" + s + ")";
                    if (vr == null) { _note = "VirtualRadar 未装配"; yield break; }
                    vr.Play(s);
                    yield return new WaitForSeconds(id == "B02" ? 4.0f : 6.0f);
                    vr.Stop();
                    break;
                }
            }
        }

        IEnumerator CheckH5(string id)
        {
            var path = "/api/v1/health";
            if (id == "B04") path = "/api/v1/b04/questions";
            else if (id == "C03") path = "/api/v1/c03/state";
            else if (id == "C04") path = "/api/v1/c04/wall";
            else if (id == "C05") path = "/api/v1/c05/catalog";
            var url = "http://127.0.0.1:5099" + path;
            using (var req = UnityWebRequest.Get(url))
            {
                req.timeout = 4;
                yield return req.SendWebRequest();
                var code = req.responseCode;
                _note = code + " " + path;
                if (req.result != UnityWebRequest.Result.Success)
                    _note += " " + (req.error ?? "error");
                Debug.Log("[HwTest] H5 " + url + " → " + _note);
            }
        }

        void WriteReport()
        {
            var sb = new StringBuilder();
            sb.AppendLine("桂林之眼 软件层无硬件覆盖报告");
            sb.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("方式：虚拟雷达(TUIO/UDP) + 虚拟 Femto(S1/S2/S3) + 合成摄像头，全部走 SensorHub 正式入口");
            sb.AppendLine();
            sb.AppendLine("模块   虚拟设备                    事件   日志   结论   备注");
            sb.AppendLine("-------------------------------------------------------------------------------");
            int pass = 0, warn = 0, fail = 0;
            foreach (var r in _rows)
            {
                if (r.result == "PASS") pass++;
                else if (r.result == "WARN") warn++;
                else fail++;
                sb.AppendLine(string.Format("{0,-5} {1,-26} {2,4} {3,5}   {4,-5} {5}",
                    r.id, r.device, r.events, r.logs, r.result, r.note));
            }
            sb.AppendLine("-------------------------------------------------------------------------------");
            sb.AppendLine("合计：" + _rows.Count + " 项，PASS " + pass + "，WARN " + warn + "，FAIL " + fail);
            var path = Path.Combine(_dir, "coverage.txt");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            Debug.Log("[HwTest] 报告 " + path + "\n" + sb);
        }
    }
}
