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
    /// T03 Play 全链路批处理测试（正式版适配）：开 Entrance 场景（全区）→ 进 Play →
    /// 注入 A01 的 S3-ENTRY → 断言 A03 迎客插播(暂停时钟)/冷却/精准恢复相位/A01 切幕/
    /// A04 入洞后 +4s 接续 20s/入壁粒子 → 自动退出。阶段状态落盘 Temp，域重载后续跑。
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

        static bool _asFailFlag;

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
                boot.onlyArea = "";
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
                int code = (_asFailFlag || AsFail()) ? 1 : 0;
                try { File.Delete(StagePath); } catch { }
                EditorApplication.Exit(code);
                return;
            }

            if (now - t0 > 240)
            {
                Log("FAIL 超时未完成，stage=" + stage);
                _asFailFlag = true;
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
                float until = GetFloat(a03, "_interruptUntil");
                bool paused = a03.Clock != null && a03.Clock.Paused;
                int run = GetInt(a03, "_greetRun");
                int greets = GetInt(a01, "_greets");
                Log("INJECT1+1.2s A03 _interruptUntil=" + until.ToString("F1") + " paused=" + paused + " run=" + run + " A01greets=" + greets);
                if (!(until > Time.time)) Fail("注入后 A03 未进入迎客插播");
                if (!paused) Fail("迎客期间 A03 时钟未暂停");
                File.AppendAllText(ResultPath, "RUN1=" + run + "\nGREETS1=" + greets + "\n");
                a01.InjectSensor("S3-ENTRY", "autotest");
                Log("INJECT2（冷却内重复注入）");
                WriteStage(2, t0, injectAt, enterAt);
                return;
            }

            if (stage == 2 && now >= injectAt + 3)
            {
                int run = GetInt(a03, "_greetRun");
                int greets = GetInt(a01, "_greets");
                Log("INJECT+3s run=" + run + " A01greets=" + greets);
                if (run != ReadInt("RUN1")) Fail("冷却内重复注入导致迎客重开");
                if (greets != ReadInt("GREETS1")) Fail("冷却内 A01 迎客重复计数");
                WriteStage(3, t0, injectAt, enterAt);
                return;
            }

            if (stage == 3)
            {
                float until = GetFloat(a03, "_interruptUntil");
                if (until > 0f)
                {
                    if (now < injectAt + 40) return;
                    Fail("迎客插播超时未结束");
                    WriteStage(99, t0, injectAt, enterAt);
                    return;
                }
                string seg1 = a01.Clock != null && a01.Clock.Current != null ? a01.Clock.Current.id : "-";
                double sec1 = a03.Clock != null ? a03.Clock.ShowSeconds : -1;
                double sec0 = ReadDouble("SEC0");
                double diff = Math.Abs(sec1 - sec0);
                Log("迎客结束 A01段=" + seg1 + " A03时钟=" + sec1.ToString("F1") + " 与注入前差=" + diff.ToString("F2"));
                if (seg1 == ReadStr("SEG0")) Fail("入洞完成未切下一幕");
                if (diff > 2.5 && diff < 87.5) Fail("相位未精准恢复（差 " + diff.ToString("F1") + "s）");
                WriteStage(4, t0, injectAt, now);
                return;
            }

            if (stage == 4)
            {
                float elapsed = GetFloat(a04, "_eventElapsed");
                if (elapsed < 0f)
                {
                    if (now < enterAt + 15) return;
                    Fail("A04 未在入洞后启动事件时间轴");
                    WriteStage(99, t0, injectAt, enterAt);
                    return;
                }
                Log("A04 事件时间轴已启动，距入洞完成 delta=" + (now - enterAt).ToString("F1") + "s");
                WriteStage(5, t0, injectAt, enterAt);
                return;
            }

            if (stage == 5)
            {
                float elapsed = GetFloat(a04, "_eventElapsed");
                int phase = GetInt(a04, "_eventPhase");
                if (elapsed > 3f && elapsed < 11f && phase == 0)
                {
                    Log("A04 事件行走中 _eventElapsed=" + elapsed.ToString("F1") + " phase=" + phase);
                    WriteStage(6, t0, injectAt, enterAt);
                }
                if (now > enterAt + 30) { Fail("未采样到 A04 事件行走阶段"); WriteStage(6, t0, injectAt, enterAt); }
                return;
            }

            if (stage == 6)
            {
                int phase = GetInt(a04, "_eventPhase");
                if (phase == 2)
                {
                    var ps = GetObj(a04, "_inkPs") as ParticleSystem;
                    int count = ps != null ? ps.particleCount : -1;
                    if (count <= 0) return; // 下一帧再采样
                    Log("A04 入壁 inkPs particleCount=" + count);
                    WriteStage(7, t0, injectAt, enterAt);
                }
                if (now > enterAt + 40) { Fail("未采样到入壁粒子释放"); WriteStage(7, t0, injectAt, enterAt); }
                return;
            }

            if (stage == 7)
            {
                if (GetFloat(a04, "_eventElapsed") >= 0f) return;
                Log("A04 事件时间轴结束（20s）");
                WriteStage(99, t0, injectAt, enterAt);
            }
        }

        static bool AsFail()
        {
            return File.Exists(ResultPath) && File.ReadAllText(ResultPath).Contains("FAIL");
        }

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

        static int GetInt(object obj, string field) { var v = GetObj(obj, field); return v is int ? (int)v : -999; }
        static float GetFloat(object obj, string field) { var v = GetObj(obj, field); return v is float ? (float)v : -999f; }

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
