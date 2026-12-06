using System;
using System.Collections.Generic;
using System.IO;
using GuilinEye.Core;
using GuilinEye.Hardware;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GuilinEye.UI
{
    /// <summary>
    /// 测试台 HUD（仅 build/GuilinEye_Test 产物启用）：
    /// 右侧面板做模块/分区切换、摄像头预览与状态、鼠标操作说明、H5 二维码。
    /// 不改动正式版 HUD；F6 收起面板，F5 重新取景。
    /// </summary>
    public class TestRigHud : MonoBehaviour
    {
        public const float PanelWidth = 476f;
        public static bool GuiBlocking;

        bool _hidden;
        Vector2 _scroll;
        float _nextRefresh;
        string _fps = "-";

        readonly Dictionary<string, Texture2D> _qr = new Dictionary<string, Texture2D>();
        readonly string[] _qrKeys = { "qr_quiz", "qr_lantern", "qr_draw", "qr_pickup", "qr_ops" };
        readonly string[] _qrLabels = { "答题", "河灯", "共绘", "取件", "运维" };
        string _h5Base = "http://192.168.89.220:5099";

        GUIStyle _title, _small, _hint, _play;

        static readonly Dictionary<string, string> PlayHints = new Dictionary<string, string>
        {
            { "A01", "门口 S3-ENTRY：鼠标在墙上移动=有人靠近，左右移动=人影；接摄像头可挥手" },
            { "A02", "无输入项，水月洞门循环自演；点它不触发属正常" },
            { "A03", "与 A01 共用 S3-ENTRY：鼠标在墙上移动即“古人招手”候选，停留数秒触发" },
            { "A04", "鼠标点画面上半区 T1（3400-4100mm）：点一下=一人入卷，连点=多人" },
            { "B01", "鼠标悬停 T1/T2/T3 并停留：卡片浮起后消融（0.6-3s）" },
            { "B02", "两个热点之间悬停 0.8s：市井卡片展开；快速划过不触发" },
            { "B03", "点击 T5/T6/T7/T8：落笔计分；连点同一处累加对局进度" },
            { "B04", "手机扫码答题（右侧“答题”码），Unity 端只做提示与排行" },
            { "C01", "按住左键左右拖 = swipe_left/right，灵象左右移动" },
            { "C02", "三关：1 关挥手/左右划；2 关左右划；3 关向上快拖=raise_hands、右键=jump" },
            { "C03", "手机扫码放河灯（“河灯”码）" },
            { "C04", "手机扫码共绘（“共绘”码）" },
            { "C05", "手机扫码取件（“取件”码）" },
            { "D01", "点击地面 F1-F9 任一格：四季在该格踩出涟漪" },
            { "D02", "点击地面格：花境生长；连点同格=停留" },
            { "D03", "暗场：点击地面格，月升跟随；三格连成一线触发" },
            { "D04", "按住左键在地面横向划 = floorSwipe，山体起势" },
            { "D05", "点击地面格：群蝶惊起，多点几次叠加" }
        };

        void Awake()
        {
            DontDestroyOnLoad(gameObject);
            LoadConfig();
            LoadQr();
        }

        void LoadConfig()
        {
            try
            {
                var path = Path.Combine(Application.streamingAssetsPath, "test-mode.json");
                if (!File.Exists(path)) return;
                var text = File.ReadAllText(path);
                var idx = text.IndexOf("\"h5\"", StringComparison.Ordinal);
                if (idx < 0) return;
                var start = text.IndexOf('"', text.IndexOf(':', idx) + 1);
                var end = text.IndexOf('"', start + 1);
                if (start > 0 && end > start) _h5Base = text.Substring(start + 1, end - start - 1);
            }
            catch (Exception e) { Debug.LogWarning("[TestRig] 读取 test-mode.json 失败：" + e.Message); }
        }

        void LoadQr()
        {
            foreach (var k in _qrKeys)
            {
                try
                {
                    var p = Path.Combine(Application.streamingAssetsPath, "qr/" + k + ".png");
                    if (!File.Exists(p)) continue;
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (tex.LoadImage(File.ReadAllBytes(p))) _qr[k] = tex;
                }
                catch (Exception e) { Debug.LogWarning("[TestRig] 二维码 " + k + " 载入失败：" + e.Message); }
            }
        }

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.F6)) _hidden = !_hidden;
        }

        static void LoadScene(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            Debug.Log("[TestRig] 切换场景 → " + name);
            SceneManager.LoadScene(name);
        }

        void EnsureStyles()
        {
            if (_title != null) return;
            _title = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold };
            _small = new GUIStyle(GUI.skin.label) { fontSize = 11 };
            _hint = new GUIStyle(GUI.skin.label) { fontSize = 10, wordWrap = true };
            _play = new GUIStyle(GUI.skin.box) { fontSize = 11, wordWrap = true, alignment = TextAnchor.UpperLeft };
        }

        void OnGUI()
        {
            EnsureStyles();
            var router = TestInputRouter.Instance;
            var panel = new Rect(Screen.width - PanelWidth - 12f, 12f, PanelWidth, Mathf.Max(420f, Screen.height - 24f));
            GuiBlocking = panel.Contains(Event.current.mousePosition);

            if (_hidden)
            {
                GUI.Label(new Rect(Screen.width - 150f, 10f, 140f, 20f), "F6 打开测试台", _hint);
                return;
            }

            if (Time.unscaledTime > _nextRefresh)
            {
                _nextRefresh = Time.unscaledTime + 0.25f;
                _fps = (1f / Mathf.Max(0.0001f, Time.smoothDeltaTime)).ToString("0");
            }

            GUILayout.BeginArea(panel, GUI.skin.box);
            _scroll = GUILayout.BeginScrollView(_scroll, false, false);

            var scene = SceneManager.GetActiveScene().name;
            var module = router != null ? router.CurrentModule : "-";
            GUILayout.Label("GUILIN EYE · TEST RIG", _title);
            GUILayout.Label("场景 " + scene + "   模块 " + module + "   " + Screen.width + "×" + Screen.height + "   FPS " + _fps, _small);
            GUILayout.Label("摄像头 " + CamLine(router) + "   驱动 " + (router != null ? router.CameraSensor + "/" + router.CameraZone : "-"), _small);

            GUILayout.Space(4f);
            GUILayout.Label("分区总览", _title);
            GUILayout.BeginHorizontal();
            foreach (var area in new[] { "Entrance", "Education", "Family", "Hall" })
                if (GUILayout.Button(area, GUILayout.Height(22f))) LoadScene(area);
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.Label("18 项互动", _title);
            if (ConfigDatabase.Installations != null && ConfigDatabase.Installations.modules != null)
            {
                var mods = ConfigDatabase.Installations.modules;
                for (var i = 0; i < mods.Length; i += 3)
                {
                    GUILayout.BeginHorizontal();
                    DrawModuleButton(mods[i], router);
                    if (i + 1 < mods.Length) DrawModuleButton(mods[i + 1], router); else GUILayout.Space(144f);
                    if (i + 2 < mods.Length) DrawModuleButton(mods[i + 2], router); else GUILayout.Space(144f);
                    GUILayout.EndHorizontal();
                }
            }

            var hint = PlayHints.ContainsKey(module) ? PlayHints[module] : "选择上方模块后按提示操作";
            GUILayout.Label(hint, _play);

            GUILayout.Space(4f);
            GUILayout.Label("手机 H5（同一 Wi-Fi 扫码）", _title);
            GUILayout.BeginHorizontal();
            for (var i = 0; i < _qrKeys.Length; i++)
            {
                GUILayout.BeginVertical(GUILayout.Width(84f));
                var tex = _qr.TryGetValue(_qrKeys[i], out var t) ? t : null;
                if (tex != null) GUILayout.Label(tex, GUILayout.Width(80f), GUILayout.Height(80f));
                else GUILayout.Box("无", GUILayout.Width(80f), GUILayout.Height(80f));
                GUILayout.Label(_qrLabels[i], _hint);
                GUILayout.EndVertical();
            }
            GUILayout.EndHorizontal();
            GUILayout.Label(_h5Base, _hint);

            GUILayout.Space(4f);
            GUILayout.Label("输入状态", _title);
            if (router != null)
            {
                GUILayout.Label("鼠标 " + router.HoverZone + "  (" + router.HoverCanvas + "  " + router.HoverMm.x.ToString("0") + "," + router.HoverMm.y.ToString("0") + " mm)", _small);
                GUILayout.Label("最近事件 " + router.LastAction, _small);
            }
            else GUILayout.Label("输入路由未启动", _small);

            GUILayout.Space(4f);
            GUILayout.Label("虚拟雷达（TUIO/UDP 灌包，不需要真雷达）", _title);
            var vr = VirtualRadar.Instance;
            GUILayout.BeginHorizontal();
            DrawVrButton(vr, VirtualRadar.Scenario.B01, "B01 三卡同时");
            DrawVrButton(vr, VirtualRadar.Scenario.B03, "B03 双人对战");
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            DrawVrButton(vr, VirtualRadar.Scenario.Floor, "D 区三人");
            DrawVrButton(vr, VirtualRadar.Scenario.All, "全部同时");
            GUILayout.EndHorizontal();
            GUILayout.Label(vr == null
                ? "未挂载"
                : ("当前 " + vr.Current + "   发包 " + vr.Packets + (string.IsNullOrEmpty(vr.LastError) ? "" : "   错误 " + vr.LastError)), _small);
            GUILayout.Label("再点同一按钮即停；真雷达接上后关掉即可，RadarProvider 不改", _hint);

            var synth = SyntheticCameraFeed.Instance;
            if (GUILayout.Button(synth == null ? "合成双人画面（无摄像头验证多目标）" : "合成画面运行中 · 目标 " + (synth.Provider != null ? synth.Provider.BlobCount : 0), GUILayout.Height(22f)))
            {
                if (synth == null) SyntheticCameraFeed.InstanceOrAttach("F5");
                else Destroy(synth.gameObject);
            }

            DrawPreview(router);

            GUILayout.Space(4f);
            GUILayout.Label("鼠标 = 雷达/红外触点", _title);
            GUILayout.Label("左键点击：point+touch+presence 三连，模块按自己的类型取用", _hint);
            GUILayout.Label("悬停不点：持续 point/presence，走 B01 卡片、B02 0.8s 热点、D 区站立", _hint);
            GUILayout.Label("按住拖：左右=swipe_left/right，来回=wave，向上快拖=raise_hands", _hint);
            GUILayout.Label("右键=jump，中键=wave；F1–F4 分区，F5 重新取景，F6 收面板", _hint);

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        static string CamLine(TestInputRouter r)
        {
            if (r == null) return "-";
            if (r.CameraReady)
            {
                var n = r.Webcam != null ? r.Webcam.BlobCount : 0;
                return "在线" + (r.CameraPresent ? " · 目标 " + n : " · 无人");
            }
            return "未就绪（本机无摄像头/被占用）";
        }

        static void DrawVrButton(VirtualRadar vr, VirtualRadar.Scenario s, string label)
        {
            if (vr == null) { GUILayout.Label("虚拟雷达未挂载", GUILayout.Width(144f)); return; }
            var on = vr.Current == s;
            if (on) label = "■ " + label;
            if (GUILayout.Button(label, GUILayout.Width(216f), GUILayout.Height(22f)))
                vr.Toggle(s);
        }

        void DrawModuleButton(ModuleConfig m, TestInputRouter router)
        {
            if (m == null) return;
            var active = router != null && router.CurrentModule == m.id;
            var label = m.id + " " + Short(m.name, 5);
            if (active) label = "▶ " + label;
            if (GUILayout.Button(label, GUILayout.Width(144f), GUILayout.Height(22f)))
                LoadScene(m.id);
        }

        static string Short(string s, int n)
        {
            if (string.IsNullOrEmpty(s)) return "-";
            return s.Length <= n ? s : s.Substring(0, n);
        }

        void DrawPreview(TestInputRouter router)
        {
            Texture tex = null;
            if (router != null && router.Webcam != null) tex = router.Webcam.Preview;

            var rect = GUILayoutUtility.GetRect(200f, 150f);
            GUI.Box(rect, GUIContent.none);
            if (tex == null) { GUI.Label(rect, "   摄像头未就绪", _small); return; }

            var inner = new Rect(rect.x + 2f, rect.y + 2f, rect.width - 4f, rect.height - 4f);
            var center = new Vector2(inner.center.x, inner.center.y);
            GUIUtility.ScaleAroundPivot(new Vector2(1f, -1f), center);
            GUI.DrawTexture(inner, tex, ScaleMode.ScaleToFit, false);
            GUIUtility.ScaleAroundPivot(new Vector2(1f, -1f), center);
        }
    }
}
