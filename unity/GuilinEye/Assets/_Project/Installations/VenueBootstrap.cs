using System;
using System.Collections.Generic;
using System.IO;
using GuilinEye.Core;
using GuilinEye.Hardware;
using GuilinEye.UI;
using UnityEngine;

namespace GuilinEye.Installations
{
    /// <summary>组合场景启动器：建画布、相机、18 个模块。模块按 ID 反射装配，缺失时退回通用基类。</summary>
    public class VenueBootstrap : MonoBehaviour
    {
        public bool buildAll = true;
        public string onlyModule;
        public string onlyArea;
        public bool buildMirrors = true;
        public bool createCameras = true;
        public bool useOrigins = true;

        public readonly List<InstallationBase> Modules = new List<InstallationBase>();

        readonly Dictionary<string, Vector3> _origins = new Dictionary<string, Vector3>
        {
            { "A-WALL", new Vector3(0f, 0f, 0f) },
            { "B-NORTH", new Vector3(9f, 2f, 0f) },
            { "B-EAST", new Vector3(18f, 2f, 0f) },
            { "B-SOUTH", new Vector3(9f, 6.5f, 0f) },
            { "C-SOUTH", new Vector3(21f, 0f, 0f) },
            { "C-EAST", new Vector3(27f, 0f, 0f) },
            { "D-FLOOR", new Vector3(36f, 0f, 0f) },
            { "D-NORTH", new Vector3(36f, 8.5f, 0f) },
            { "D-SOUTH", new Vector3(36f, -3.5f, 0f) },
            { "D-MIRROR-W", new Vector3(27f, 0f, 0f) },
            { "D-MIRROR-E", new Vector3(45f, 0f, 0f) }
        };

        public void PauseAll()
        {
            foreach (var m in Modules) if (m != null) m.Pause();
        }

        public void ResumeAll()
        {
            foreach (var m in Modules) if (m != null) m.Resume();
        }

        public void SeekAll(string segmentId)
        {
            foreach (var m in Modules) if (m != null) m.SeekSegment(segmentId);
        }

        void Awake()
        {
            ApplyCommandLineOverrides();
            if (!ConfigDatabase.Loaded && !ConfigDatabase.Load())
            {
                Debug.LogError("[Boot] 参数源加载失败，进入安全模式");
                return;
            }
            // 模块 Configure 时会立即订阅 SensorHub，必须先于 Build 建立 Hub。
            if (SensorHub.Instance == null)
                new GameObject("SensorHub").AddComponent<SensorHub>();
            if (AudioBus.Instance == null)
                new GameObject("AudioBus").AddComponent<AudioBus>();
            if (HasCommandLineArg("-audiotest"))
            {
                StartCoroutine(AudioSelfTest());
                return;
            }
            Build();
        }

        static bool HasCommandLineArg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>
        /// 现场调音自检：不建展项，只按真实总线增益播 BGM 与一条 SFX，6 秒后自动退出。
        /// 用法：GuilinEye.exe -audiotest -logFile %TEMP%\audiotest.log
        /// </summary>
        System.Collections.IEnumerator AudioSelfTest()
        {
            Debug.Log("[AudioTest] 开始：BGM bgm_area_a gain=0.45");
            AudioBus.Instance.Play("bgm_area_a", AudioBusType.Bgm, 0.45f, 0f);
            yield return new WaitForSeconds(2.5f);
            Debug.Log("[AudioTest] BGM 段结束，SFX sfx_a01_greet gain=0.72");
            AudioBus.Instance.PlaySfxWithFallback("sfx_a01_greet", null, 0.72f);
            yield return new WaitForSeconds(3.5f);
            Debug.Log("[AudioTest] 完成，退出");
            Application.Quit();
        }

        /// <summary>
        /// 现场联调用：-onlyArea B,D；-onlyModule B01；-all 建全场。
        /// 不传时保持场景里序列化的分区，不改变正常展项启动。
        /// </summary>
        void ApplyCommandLineOverrides()
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length; i++)
            {
                var key = args[i].ToLowerInvariant();
                if (key == "-onlyarea")
                {
                    if (i + 1 >= args.Length) continue;
                    onlyArea = args[++i];
                    if (onlyArea == "all" || onlyArea == "*") onlyArea = "";
                }
                else if (key == "-onlymodule")
                {
                    if (i + 1 >= args.Length) continue;
                    onlyModule = args[++i];
                }
                else if (key == "-all")
                {
                    buildAll = true;
                    onlyArea = "";
                    onlyModule = "";
                }
            }
        }

        static bool TestModeEnabled()
        {
            try { return File.Exists(Path.Combine(Application.streamingAssetsPath, "test-mode.json")); }
            catch { return false; }
        }

        bool AreaMatches(string area)
        {
            if (string.IsNullOrEmpty(onlyArea)) return true;
            var parts = onlyArea.Split(',');
            for (var i = 0; i < parts.Length; i++)
                if (parts[i].Trim() == area) return true;
            return false;
        }

        static AudioListener _persistentListener;

        /// <summary>
        /// 监听器必须跨场景常驻：分区切换时旧场景相机被销毁，若监听器跟着相机走，
        /// 换场瞬间会出现“无监听器”的空档，BGM 被硬切出爆音。
        /// 场景里已有相机监听器（单模块场景用），这里统一关掉，只留常驻这一个。
        /// </summary>
        void EnsureAudioListener()
        {
            if (_persistentListener == null)
            {
                var host = new GameObject("AudioListenerHost");
                DontDestroyOnLoad(host);
                _persistentListener = host.AddComponent<AudioListener>();
                Debug.Log("[Audio] 常驻监听器已创建（跨场景）");
            }
            var all = UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None);
            var disabled = 0;
            foreach (var l in all)
            {
                if (l == _persistentListener || l == null) continue;
                if (l.enabled) { l.enabled = false; disabled++; }
            }
            Debug.Log("[Audio] 监听器就绪（常驻），关闭场景内重复监听器 " + disabled + " 个");
        }

        /// <summary>
        /// A/B/C 分区没有 D-MASTER 分幕，模块 SetVisible 不会触发，BGM 必须由分区启动时自己起。
        /// Hall 的 BGM 由 D01—D05 按分幕切换，这里不抢。
        /// </summary>
        void PlayAreaBgm()
        {
            if (AudioBus.Instance == null) return;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            string bgmId = null;
            switch (scene)
            {
                case "Entrance": bgmId = "bgm_area_a"; break;
                case "Education": bgmId = "bgm_area_b"; break;
                case "Family": bgmId = "bgm_area_c"; break;
            }
            if (bgmId == null) return;
            AudioBus.Instance.Play(bgmId, AudioBusType.Bgm, 0.45f, 2.0f);
            Debug.Log("[Audio] 分区 BGM 起播 " + bgmId + "（" + scene + "）");
        }

        public void Build()
        {
            EnsureAudioListener();
            PlayAreaBgm();
            var canvases = new List<CanvasConfig>();
            foreach (var c in ConfigDatabase.Canvas.canvases)
            {
                Vector3 origin;
                if (!useOrigins) origin = Vector3.zero;
                else if (!_origins.TryGetValue(c.id, out origin)) origin = Vector3.zero;
                var root = CanvasMapper.CreateCanvasRoot(c, transform, origin);
                if (createCameras && !c.isVirtual && c.channels != null && c.channels.Length > 0)
                    CanvasMapper.CreateAreaCamera(c, root.transform, Vector3.zero);
                canvases.Add(c);
            }

            foreach (var m in ConfigDatabase.Installations.modules)
            {
                if (!AreaMatches(m.area)) continue;
                if (!buildAll && onlyModule != m.id) continue;
                BuildModule(m);
            }
        }

        void BuildModule(ModuleConfig cfg)
        {
            var parent = GameObject.Find("Canvas_" + cfg.surfaces[0].canvas);
            var go = new GameObject(cfg.id);
            if (parent != null) go.transform.SetParent(parent.transform, false);

            InstallationBase comp;
            var type = TypeResolver.Find("GuilinEye.Modules." + cfg.id + "." + cfg.id + "Installation");
            if (type != null)
                comp = (InstallationBase)go.AddComponent(type);
            else
            {
                Debug.LogWarning("[Boot] " + cfg.id + " 专用控制器未找到，使用通用基类");
                comp = go.AddComponent<InstallationBase>();
            }
            comp.startAtOwnSegment = !buildAll && onlyModule == cfg.id;
            comp.previewSingleSurface = !buildAll;
            comp.Configure(cfg);
            Modules.Add(comp);
        }

        void Start()
        {
            if (SensorHub.Instance != null) SensorHub.Instance.StartAll();
            if (ControlApi.Instance == null)
                new GameObject("ControlApi").AddComponent<ControlApi>();
            if (ControlApi.Instance != null) ControlApi.Instance.StartPolling();
            var existingIntegration = GameObject.Find("Integration");
            var integrationType = TypeResolver.Find("GuilinEye.Integration.IntegrationBootstrap");
            if (existingIntegration != null)
            {
                // 只调用 IntegrationBootstrap.Build，不能用 SendMessage：SendMessage 会同时
                // 调到同物体上的 ShowDirector/SensorSupervisor/CalibrationTool.Build，导致 BP-02/03/05 重复装配。
                if (integrationType != null)
                {
                    var boot = existingIntegration.GetComponent(integrationType);
                    var build = integrationType.GetMethod("Build");
                    if (boot != null && build != null) build.Invoke(boot, null);
                    else Debug.LogWarning("[Boot] Integration 物体缺少 IntegrationBootstrap，跳过 BP 装配");
                }
                else
                {
                    Debug.LogWarning("[Boot] 未找到 GuilinEye.Integration.IntegrationBootstrap，跳过 BP 装配");
                }
            }
            else
            {
                var integration = new GameObject("Integration");
                // Runtime 程序集不能反向引用 Integration（否则循环）；这里按类型名反射装配。
                if (integrationType != null)
                {
                    var boot = integration.AddComponent(integrationType);
                    var opsField = integrationType.GetField("buildOpsBridge");
                    if (opsField != null) opsField.SetValue(boot, false);
                    var build = integrationType.GetMethod("Build");
                    if (build != null) build.Invoke(boot, null);
                }
                else
                {
                    Debug.LogWarning("[Boot] 未找到 GuilinEye.Integration.IntegrationBootstrap，跳过 BP 装配");
                }
            }
            if (Application.isEditor || Debug.isDebugBuild)
            {
                if (FindAnyObjectByType<MockInput>() == null)
                    new GameObject("MockInput").AddComponent<MockInput>();
            }
            Debug.Log("[Boot] 场景就绪：" + Modules.Count + " 模块，模式=" + (SensorHub.Instance != null && SensorHub.Instance.MockMode ? "联调(含Mock)" : "正式硬件"));
            if (VenueCapture.Requested() && FindAnyObjectByType<VenueCapture>() == null)
            {
                var capture = new GameObject("VenueCapture");
                capture.AddComponent<VenueCapture>();
            }
            if (buildAll)
            {
                if (FindAnyObjectByType<VenueHud>() == null)
                    new GameObject("VenueHUD").AddComponent<VenueHud>();
            }
            else if (!string.IsNullOrEmpty(onlyModule) && FindAnyObjectByType<ModuleHud>() == null)
            {
                var target = Modules.Count > 0 ? Modules[0] : null;
                if (target != null) target.gameObject.AddComponent<ModuleHud>();
            }

            // 测试版：产物里带 StreamingAssets/test-mode.json 才启用鼠标雷达 + 单摄像头，正式版不受影响。
            if (TestModeEnabled() && FindAnyObjectByType<TestRigHud>() == null)
            {
                var rig = new GameObject("TestRig");
                DontDestroyOnLoad(rig);
                rig.AddComponent<TestInputRouter>();
                rig.AddComponent<TestRigHud>();
                rig.AddComponent<VirtualRadar>();
                Debug.Log("[Boot] 测试台已启用：鼠标=雷达触点，单摄像头=S1/S2/S3");
            }
        }
    }
}

