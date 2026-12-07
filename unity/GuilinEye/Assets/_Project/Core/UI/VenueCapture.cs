using System;
using System.Collections.Generic;
using System.IO;
using GuilinEye.Core;
using GuilinEye.Hardware;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GuilinEye.UI
{
    /// <summary>构建验收用：启动参数 -capture 时依次加载 22 个场景并截图，然后退出。</summary>
    public class VenueCapture : MonoBehaviour
    {
        static bool _started;
        readonly List<string> _order = new List<string>();

        void Awake()
        {
            if (_started) { Destroy(gameObject); return; }
            _started = true;
            DontDestroyOnLoad(gameObject);
        }

        void Start()
        {
            if (ConfigDatabase.Installations == null) ConfigDatabase.Load();
            if (HasArg("-suite"))
            {
                var suite = ArgValue("-suite", "matrix");
                var minutes = 30f;
                float.TryParse(ArgValue("-soakMinutes", "30"), out minutes);
                FullTestRunner.Attach().Begin(suite, CaptureDir(), minutes);
                return;
            }
            if (HasArg("-hwTest")) { HwCoverageRunner.Attach().Begin(CaptureDir()); return; }
            if (HasArg("-vrTest")) { StartCoroutine(VrTest()); return; }
            _order.Add("Entrance");
            _order.Add("Education");
            _order.Add("Family");
            _order.Add("Hall");
            if (ConfigDatabase.Installations != null)
                foreach (var m in ConfigDatabase.Installations.modules) _order.Add(m.id);
            StartCoroutine(CaptureAll());
        }

        /// <summary>
        /// 虚拟雷达实证：-vrTest "B01:b01,B03:b03,D01:floor"
        /// 逐项加载场景 → 启动 VirtualRadar 灌 TUIO → 等 N 秒 → 截图 → 停止 → 下一项。
        /// 真雷达接上后这套参数不用改，只是把 VirtualRadar 换掉。
        /// </summary>
        System.Collections.IEnumerator VrTest()
        {
            var spec = ArgValue("-vrTest", "B01:b01");
            var dir = CaptureDir();
            Directory.CreateDirectory(dir);
            yield return new WaitForSeconds(1.0f);

            var items = spec.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < items.Length; i++)
            {
                var pair = items[i].Split(':');
                var scene = pair[0].Trim();
                var scenario = pair.Length > 1 ? pair[1].Trim().ToLowerInvariant() : "b01";

                if (SceneManager.GetActiveScene().name != scene)
                {
                    SceneManager.LoadScene(scene);
                    yield return null;
                    yield return new WaitForSeconds(1.6f);
                }

                if (scenario == "synth")
                {
                    var feed = SyntheticCameraFeed.InstanceOrAttach("F5");
                    Debug.Log("[VrTest] " + scene + " ← 合成双人画面");
                    yield return new WaitForSeconds(8.0f);
                    yield return new WaitForEndOfFrame();
                    var shot = Path.Combine(dir, "vr_" + (i + 1).ToString("00") + "_" + scene + "_synth.png");
                    ScreenCapture.CaptureScreenshot(shot, 1);
                    Debug.Log("[VrTest] 截图 " + shot + "  帧=" + feed.Frames + "  目标=" + (feed.Provider != null ? feed.Provider.BlobCount : -1));
                    yield return new WaitForSeconds(0.4f);
                    Destroy(feed.gameObject);
                    yield return new WaitForSeconds(0.3f);
                    continue;
                }

                var vr = VirtualRadar.Instance;
                if (vr == null)
                {
                    Debug.LogWarning("[VrTest] VirtualRadar 未装配（不是测试版？）");
                    yield break;
                }
                VirtualRadar.Scenario s;
                if (!Enum.TryParse(scenario, true, out s)) s = VirtualRadar.Scenario.B01;
                vr.Play(s);
                Debug.Log("[VrTest] " + scene + " ← 虚拟雷达 " + s);

                yield return new WaitForSeconds(6.0f);

                yield return new WaitForEndOfFrame();
                var path = Path.Combine(dir, "vr_" + (i + 1).ToString("00") + "_" + scene + "_" + scenario + ".png");
                ScreenCapture.CaptureScreenshot(path, 1);
                Debug.Log("[VrTest] 截图 " + path + "  发包=" + vr.Packets);
                yield return new WaitForSeconds(0.4f);
                vr.Stop();
                yield return new WaitForSeconds(0.3f);
            }

            Debug.Log("[VrTest] 完成");
            yield return new WaitForSeconds(0.3f);
            Application.Quit();
        }

        static string ArgValue(string name, string fallback)
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length - 1; i++)
                if (args[i] == name) return args[i + 1];
            return fallback;
        }

        System.Collections.IEnumerator CaptureAll()
        {
            var dir = CaptureDir();
            var doCapture = HasArg("-capture");
            var doInject = HasArg("-autoInject");
            if (doCapture) Directory.CreateDirectory(dir);
            yield return new WaitForSeconds(1.0f);
            for (var i = 0; i < _order.Count; i++)
            {
                var scene = _order[i];
                if (SceneManager.GetActiveScene().name != scene)
                {
                    SceneManager.LoadScene(scene);
                    yield return null;
                    yield return new WaitForSeconds(1.4f);
                }
                else yield return new WaitForSeconds(0.8f);
                if (doInject)
                {
                    var modules = FindObjectsByType<InstallationBase>();
                    var count = 0;
                    foreach (var m in modules)
                        foreach (var z in m.Zones)
                        {
                            m.InjectSensor(z, "autotest");
                            count++;
                        }
                    Debug.Log("[AutoInject] " + scene + " modules=" + modules.Length + " zones=" + count);
                    yield return new WaitForSeconds(0.35f);
                }
                if (doCapture)
                {
                    yield return new WaitForEndOfFrame();
                    var path = Path.Combine(dir, (i + 1).ToString("00") + "_" + scene + ".png");
                    ScreenCapture.CaptureScreenshot(path, 1);
                    yield return new WaitForSeconds(0.25f);
                    Debug.Log("[Capture] " + path);
                }
            }
            yield return new WaitForSeconds(0.5f);
            Application.Quit();
        }

        static string CaptureDir()
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length - 1; i++)
                if (args[i] == "-captureDir") return args[i + 1];
            return Path.Combine(Application.persistentDataPath, "captures");
        }

        public static bool Requested()
        {
            return HasArg("-capture") || HasArg("-autoInject") || HasArg("-vrTest") || HasArg("-hwTest") || HasArg("-suite");
        }

        static bool HasArg(string name)
        {
            foreach (var a in Environment.GetCommandLineArgs())
                if (a == name) return true;
            return false;
        }
    }
}

