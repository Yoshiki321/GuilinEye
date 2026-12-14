using System;
using System.IO;
using System.Reflection;
using GuilinEye.Core;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace GuilinEye.Editor
{
    /// <summary>
    /// T03 Play 全链路批处理测试：开 Entrance 场景（只建 A 区）→ 进 Play →
    /// 注入 S3-ENTRY → 断言迎客起手/冷却/回相位/A01 切幕/A04 接续/融合带/粒子 → 自动退出。
    /// 阶段状态落盘 Temp/a03playtest_stage.txt，域重载后由 InitializeOnLoad 续跑。
    /// </summary>
    public static class A03A04PlayTest
    {
        static string StagePath
        {
            get { return Path.Combine(Path.GetDirectoryName(Application.dataPath), "Temp", "a03playtest_stage.txt"); }
        }

        static string ResultPath
        {
            get { return Path.Combine(Path.GetDirectoryName(Application.dataPath), "Temp", "a03playtest_results.txt"); }
        }

        static bool _failed;

        [InitializeOnLoadMethod]
        static void OnLoad()
        {
            if (File.Exists(StagePath))
                EditorApplication.update += Tick;
        }

        public static void RunBatch()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StagePath));
            File.WriteAllText(ResultPath, "");
            File.WriteAllText(StagePath, "0|" + EditorApplication.timeSinceStartup.ToString("F1") + "|0|0");
            EditorSceneManager.OpenScene("Assets/_Project/Installations/Entrance.unity");
            var boot = UnityEngine.Object.FindAnyObjectByType<GuilinEye.Installations.VenueBootstrap>();
            if (boot != null)
            {
                boot.onlyArea = ""; // A04 的 area 为 B，全区构建才能测跨区接续
                boot.buildAll = true;
                boot.onlyModule = "";
            }
            else
            {
                Log("FAIL Entrance 场景未找到 VenueBootstrap");
                Finish(1);
                return;
            }
            EditorApplication.update += Tick;
            EditorApplication.isPlaying = true;
            Log("PlayTest 启动，已进 Play");
        }

        static void Tick()
        {
            if (!File.Exists(StagePath)) return;
            var parts = File.ReadAllText(StagePath).Split('|');
            int stage = parts.Length > 0 ? int.Parse(parts[0]) : 0;
            double t0 = parts.Length > 1 ? double.Parse(parts[1]) : 0;
            double injectAt = parts.Length > 2 ? double.Parse(parts[2]) : 0;
            double enterAt = parts.Length > 3 ? double.Parse(parts[3]) : 0;
            double now = EditorApplication.timeSinceStartup;

            if (stage == 99)
            {
                if (EditorApplication.isPlaying) { EditorApplication.isPlaying = false; return; }
                EditorApplication.update -= Tick;
                int code = (_asFailFlag || _asFail()) ? 1 : 0;
                try { File.Delete(StagePath); } catch { }
                EditorApplication.Exit(code);
                return;
            }

            if (now - t0 > 240)
            {
                Log("FAIL 超时未完成，stage=" + stage);
                _failed = true;
                WriteStage(99, t0, injectAt, enterAt);
                return;
            }

            if (!EditorApplication.isPlaying) return;

            var modules = UnityEngine.Object.FindObjectsByType<InstallationBase>(FindObjectsSortMode.None);
            InstallationBase a01 = null, a03 = null, a04 = null;
            foreach (var m in modules)
            {
                if (m.Id == "A01") a01 = m;
                else if (m.Id == "A03") a03 = m;
                else if (m.Id == "A04") a04 = m;
            }
            if (a01 == null || a03 == null || a04 == null || Time.time < 1f) return;

            if (stage == 0)
            {
                string seg0 = a01.Clock != null && a01.Clock.Current != null ? a01.Clock.Current.id : "-";
                double sec0 = a03.Clock != null ? a03.Clock.ShowSeconds : -1;
                Log("INJECT1 前 A01段=" + seg0 + " A03时钟=" + sec0.ToString("F1"));
                File.AppendAllText(ResultPath, "SEG0=" + seg0 + "\nSEC0=" + sec0.ToString("F1") + "\n");
                a01.InjectSensor("S3-ENTRY", "autotest");
                Log("INJECT1 S3-ENTRY 已注入");
                WriteStage(1, t0, now, enterAt);
                return;
            }

            if (stage == 1 && now >= injectAt + 1.2)
            {
                bool greeting = GetBool(a03, "_greeting");
                int run = GetInt(a03, "_runId");
                Log("INJECT1+1.2s A03 _greeting=" + greeting + " run=" + run + " 状态=" + StateOf(a03));
                if (!greeting) Fail("注入后未进入迎客");
                File.AppendAllText(ResultPath, "RUN1=" + run + "\n");
                a01.InjectSensor("S3-ENTRY", "autotest");
                Log("INJECT2（冷却内重复注入）");
                WriteStage(2, t0, injectAt, enterAt);
                return;
            }

            if (stage == 2 && now >= injectAt + 3)
            {
                int run = GetInt(a03, "_runId");
                float elapsed = GetFloat(a03, "_greetElapsed");
                Log("INJECT+3s run=" + run + " _greetElapsed=" + elapsed.ToString("F1"));
                if (run != ReadInt("RUN1")) Fail("冷却内重复注入导致 run 变化");
                WriteStage(3, t0, injectAt, enterAt);
                return;
            }

            if (stage == 3)
            {
                bool greeting = GetBool(a03, "_greeting");
                bool sent = GetBool(a03, "_enterSent");
                if (greeting || !sent)
                {
                    if (now < injectAt + 40) return;
                    Fail("迎客超时未结束 greeting=" + greeting + " sent=" + sent);
                    WriteStage(99, t0, injectAt, enterAt);
                    return;
                }
                string seg1 = a01.Clock != null && a01.Clock.Current != null ? a01.Clock.Current.id : "-";
                double sec1 = a03.Clock != null ? a03.Clock.ShowSeconds : -1;
                Log("迎客结束 A01段=" + seg1 + " A03时钟=" + sec1.ToString("F1"));
                if (seg1 == ReadStr("SEG0")) Fail("入洞完成未切下一幕");
                WriteStage(4, t0, injectAt, now);
                return;
            }

            if (stage == 4)
            {
                bool playing = GetBool(a04, "_playing");
                if (!playing)
                {
                    if (now < enterAt + 15) return;
                    Fail("A04 未在入洞后启动");
                    WriteStage(99, t0, injectAt, enterAt);
                    return;
                }
                Log("A04 已启动，距入洞完成 delta=" + (now - enterAt).ToString("F1") + "s");
                WriteStage(5, t0, injectAt, enterAt);
                return;
            }

            if (stage == 5)
            {
                float elapsed = GetFloat(a04, "_elapsed");
                float alpha = GetFloat(a04, "_lastAlpha");
                int phase = GetInt(a04, "_phase");
                if (elapsed > 3f && elapsed < 11f && phase == 0)
                {
                    Log("A04 行走中 _elapsed=" + elapsed.ToString("F1") + " alpha=" + alpha.ToString("F2"));
                    if (Mathf.Abs(alpha - 0.85f) > 0.02f) Fail("融合带 alpha 不是 0.85");
                    WriteStage(6, t0, injectAt, enterAt);
                }
                if (now > enterAt + 30) { Fail("未采样到 A04 行走融合带"); WriteStage(6, t0, injectAt, enterAt); }
                return;
            }

            if (stage == 6)
            {
                int phase = GetInt(a04, "_phase");
                if (phase == 2)
                {
                    bool active = GetBool(a04, "_dustActive");
                    var arr = GetObj(a04, "_dustPos") as Array;
                    int count = arr != null ? arr.Length : -1;
                    if (!active) return; // 下一帧再采样，避免同帧竞态
                    Log("A04 入壁 dustActive=true count=" + count);
                    if (count != 800) Fail("石屑数不是 800");
                    WriteStage(7, t0, injectAt, enterAt);
                }
                if (now > enterAt + 40) { Fail("未到入壁阶段"); WriteStage(7, t0, injectAt, enterAt); }
                return;
            }

            if (stage == 7)
            {
                if (GetBool(a04, "_playing")) return;
                Log("A04 时间轴结束 _playing=false");
                double sec0 = ReadDouble("SEC0");
                double sec1 = a03.Clock != null ? a03.Clock.ShowSeconds : -1;
                Log("相位检查 SEC0=" + sec0.ToString("F1") + " 结束时钟(A01)=" +
                    (a01.Clock != null ? a01.Clock.ShowSeconds.ToString("F1") : "-"));
                WriteStage(99, t0, injectAt, enterAt);
            }
        }

        static bool _asFailFlag;
        static bool _asFail() { return _asFailFlag || File.Exists(ResultPath) && File.ReadAllText(ResultPath).Contains("FAIL"); }

        static void Finish(int code)
        {
            _asFailFlag = code != 0;
            WriteStage(99, EditorApplication.timeSinceStartup, 0, 0);
            EditorApplication.isPlaying = false;
        }

        static void WriteStage(int stage, double t0, double injectAt, double enterAt)
        {
            File.WriteAllText(StagePath, stage + "|" + t0.ToString("F1") + "|" + injectAt.ToString("F1") + "|" + enterAt.ToString("F1"));
        }

        static void Log(string msg)
        {
            Debug.Log("[PlayTest] " + msg);
            try { File.AppendAllText(ResultPath, "[PlayTest] " + msg + "\n"); } catch { }
        }

        static void Fail(string msg)
        {
            _asFailFlag = true;
            Log("FAIL " + msg);
        }

        static object GetObj(object obj, string field)
        {
            if (obj == null) return null;
            var f = obj.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance);
            return f != null ? f.GetValue(obj) : null;
        }

        static bool GetBool(object obj, string field) { var v = GetObj(obj, field); return v is bool && (bool)v; }
        static int GetInt(object obj, string field) { var v = GetObj(obj, field); return v is int ? (int)v : -999; }
        static float GetFloat(object obj, string field) { var v = GetObj(obj, field); return v is float ? (float)v : -999f; }

        static string StateOf(InstallationBase m)
        {
            var kit = m as ModuleKit;
            return kit != null ? kit.CurrentStateName : "-";
        }

        static string ReadStr(string key)
        {
            if (!File.Exists(ResultPath)) return "";
            foreach (var line in File.ReadAllLines(ResultPath))
                if (line.StartsWith(key + "=")) return line.Substring(key.Length + 1);
            return "";
        }

        static int ReadInt(string key) { int v; return int.TryParse(ReadStr(key), out v) ? v : -1; }
        static double ReadDouble(string key) { double v; return double.TryParse(ReadStr(key), out v) ? v : -1; }
    }
}
