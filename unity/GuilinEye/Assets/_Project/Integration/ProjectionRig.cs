using System;
using System.Collections.Generic;
using System.Text;
using GuilinEye.Core;
using GuilinEye.Shared;
using UnityEngine;

namespace GuilinEye.Integration
{
    /// <summary>
    /// BP-01 投影台架：把 11 画布 / 24 通道转成运行时通道描述、预览相机与校准入口。
    /// 真实融合/同步仍由 EHE 负责；本组件只做 Unity 侧逻辑通道与预览，不替代 EHE。
    /// </summary>
    public class ProjectionRig : MonoBehaviour
    {
        [Serializable]
        public class ChannelRuntime
        {
            public string id;
            public string canvasId;
            public string projector;
            public string model;
            public string tier;
            public RectMM rect;
            public int outputWidth;
            public int outputHeight;
            public float baseOrthographicSize;
            public Vector3 baseLocalPosition;
            public Camera camera;
            public RenderTexture target;
            public ChannelCalibration calibration;
        }

        public static ProjectionRig Instance { get; private set; }

        [Tooltip("Editor/预览时创建通道 RT；关闭后只保留通道描述，真实输出交给 EHE。")]
        public bool previewEnabled = true;
        [Tooltip("每帧最多手动渲染的通道数；RT 一律按 canvas.json#channels[].output 正式上屏分辨率创建，轮流刷新避免 24 路同时渲染拖慢编辑器。")]
        public int previewRendersPerFrame = 1;

        readonly Dictionary<string, ChannelRuntime> _channels = new Dictionary<string, ChannelRuntime>();
        readonly List<ChannelRuntime> _order = new List<ChannelRuntime>();
        int _renderCursor;

        public int ChannelCount { get { return _order.Count; } }
        public int CanvasCount { get; private set; }
        public bool Built { get; private set; }

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            // 正式 Player 构建默认由 EHE 负责通道融合，关闭 24 路全尺寸预览 RT（约 3.62 GB 显存）；
            // 如需在 Player 中启用预览 RT，传命令行 -previewrig 或运行时调用 SetPreviewEnabled(true)。
            if (!Application.isEditor && !HasArg("-previewrig"))
                previewEnabled = false;
        }

        static bool HasArg(string arg)
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length; i++)
                if (string.Equals(args[i], arg, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public void Build()
        {
            if (Built) return;
            if (!ConfigDatabase.Loaded && !ConfigDatabase.Load())
            {
                Debug.LogError("[BP-01] 参数源未加载，ProjectionRig 不构建");
                return;
            }

            ReleaseAll();
            CanvasCount = ConfigDatabase.Canvas.canvases.Length;
            foreach (var canvas in ConfigDatabase.Canvas.canvases)
            {
                if (canvas.channels == null) continue;
                foreach (var ch in canvas.channels)
                {
                    if (ch == null || string.IsNullOrEmpty(ch.id)) continue;
                    var runtime = new ChannelRuntime
                    {
                        id = ch.id,
                        canvasId = canvas.id,
                        projector = ch.projector,
                        model = ch.model,
                        tier = ch.tier,
                        rect = ch.rect,
                        outputWidth = ch.output != null && ch.output.Length > 0 ? ch.output[0] : (int)canvas.width,
                        outputHeight = ch.output != null && ch.output.Length > 1 ? ch.output[1] : (int)canvas.height
                    };
                    runtime.baseOrthographicSize = Mathf.Max(0.001f, ch.rect.h * CanvasMapper.MmToMeter * 0.5f);
                    runtime.baseLocalPosition = CanvasMapper.LocalCenter(canvas, ch.rect) + new Vector3(0f, 0f, -0.5f);
                    if (previewEnabled) CreatePreview(runtime, canvas);
                    else CreateCameraOnly(runtime, canvas, false);
                    _channels[runtime.id] = runtime;
                    _order.Add(runtime);
                }
            }

            Built = true;
            _renderCursor = 0;
            VenueBus.Publish("bp01.rig.built", "ProjectionRig", ReportJson());
            Debug.Log("[BP-01] 通道 " + _order.Count + " / 画布 " + CanvasCount + "，预览=" + previewEnabled
                + "，正式分辨率 RT（canvas.json output），每帧手动刷新 " + Mathf.Max(1, previewRendersPerFrame) + " 路");
        }

        void Update()
        {
            if (!previewEnabled || _order.Count == 0) return;
            var budget = Mathf.Max(1, previewRendersPerFrame);
            var guard = 0;
            while (budget > 0 && guard < _order.Count)
            {
                guard++;
                var c = _order[_renderCursor % _order.Count];
                _renderCursor = (_renderCursor + 1) % Mathf.Max(1, _order.Count);
                if (c == null || c.camera == null || c.target == null) continue;
                // 手动渲染正式分辨率 RT（相机常驻关闭，避免 24 路全尺寸 RT 每帧同时渲染）
                c.camera.enabled = true;
                c.camera.Render();
                c.camera.enabled = false;
                budget--;
            }
        }

        void CreatePreview(ChannelRuntime runtime, CanvasConfig canvas)
        {
            // 所有分辨率统一使用正式版上屏分辨率（config/canvas.json 通道 output；quality.json 分档上屏一致）。
            var w = Mathf.Max(2, runtime.outputWidth);
            var h = Mathf.Max(2, runtime.outputHeight);
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
            rt.name = "RT_" + runtime.id + "_" + w + "x" + h;
            rt.Create();
            runtime.target = rt;
            CreateCameraOnly(runtime, canvas, true);
        }

        void CreateCameraOnly(ChannelRuntime runtime, CanvasConfig canvas, bool enabled)
        {
            var root = GameObject.Find("Canvas_" + canvas.id);
            var parent = root != null ? root.transform : transform;
            var go = new GameObject("Channel_" + runtime.id);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = runtime.baseLocalPosition;
            var cam = go.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = runtime.baseOrthographicSize;
            cam.aspect = runtime.rect.w / Mathf.Max(1f, runtime.rect.h);
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 10f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.01f, 0.01f, 0.02f, 1f);
            cam.enabled = false; // 预览 RT 由 Update 手动轮流渲染（一次性全尺寸不降采样）
            if (runtime.target != null) cam.targetTexture = runtime.target;
            runtime.camera = cam;
        }

        public ChannelRuntime Get(string channelId)
        {
            ChannelRuntime c = null;
            return channelId != null && _channels.TryGetValue(channelId, out c) ? c : null;
        }

        public string[] GetChannelIds()
        {
            var ids = new string[_order.Count];
            for (var i = 0; i < _order.Count; i++) ids[i] = _order[i].id;
            return ids;
        }

        public IReadOnlyList<ChannelRuntime> Channels { get { return _order; } }

        public bool ApplyCalibration(ChannelCalibration cal)
        {
            if (cal == null || string.IsNullOrEmpty(cal.channelId)) return false;
            var runtime = Get(cal.channelId);
            if (runtime == null) return false;
            runtime.calibration = cal;
            if (runtime.camera != null)
            {
                runtime.camera.transform.localPosition = runtime.baseLocalPosition +
                    new Vector3(cal.offsetX * CanvasMapper.MmToMeter, cal.offsetY * CanvasMapper.MmToMeter, 0f);
                runtime.camera.orthographicSize = runtime.baseOrthographicSize * (cal.scaleY <= 0f ? 1f : cal.scaleY);
                runtime.camera.transform.localRotation = Quaternion.Euler(0f, 0f, cal.rotationDeg);
                runtime.camera.enabled = false;
            }
            return true;
        }

        public ChannelCalibration CaptureCalibration(string channelId)
        {
            var runtime = Get(channelId);
            if (runtime == null) return null;
            if (runtime.calibration != null) return runtime.calibration;
            return new ChannelCalibration { channelId = channelId, scaleX = 1f, scaleY = 1f, brightness = 1f };
        }

        public void SetPreviewEnabled(bool enabled)
        {
            previewEnabled = enabled;
            for (var i = 0; i < _order.Count; i++)
            {
                var c = _order[i];
                if (c.camera != null) c.camera.enabled = false;
                if (!enabled && c.target != null) { if (c.camera != null) c.camera.targetTexture = null; c.target.Release(); Destroy(c.target); c.target = null; }
                else if (enabled && c.target == null)
                {
                    var w = Mathf.Max(2, c.outputWidth);
                    var h = Mathf.Max(2, c.outputHeight);
                    var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
                    rt.name = "RT_" + c.id + "_" + w + "x" + h;
                    rt.Create();
                    c.target = rt;
                    if (c.camera != null) c.camera.targetTexture = rt;
                }
            }
        }

        public string ReportJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\"channels\":").Append(_order.Count)
              .Append(",\"canvases\":").Append(CanvasCount)
              .Append(",\"preview\":").Append(previewEnabled ? "true" : "false")
              .Append(",\"officialResolution\":true")
              .Append(",\"pixels\":").Append(TotalPixels())
              .Append(",\"items\":[");
            for (var i = 0; i < _order.Count; i++)
            {
                var c = _order[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"id\":\"").Append(c.id).Append("\",\"canvas\":\"").Append(c.canvasId)
                  .Append("\",\"w\":").Append(c.outputWidth).Append(",\"h\":").Append(c.outputHeight).Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        long TotalPixels()
        {
            long total = 0;
            for (var i = 0; i < _order.Count; i++)
                total += (long)_order[i].outputWidth * _order[i].outputHeight;
            return total;
        }

        void ReleaseAll()
        {
            for (var i = 0; i < _order.Count; i++)
            {
                var c = _order[i];
                if (c.target != null) { if (c.camera != null) c.camera.targetTexture = null; c.target.Release(); Destroy(c.target); c.target = null; }
                if (c.camera != null) Destroy(c.camera.gameObject);
            }
            _order.Clear();
            _channels.Clear();
        }

        void OnDestroy()
        {
            ReleaseAll();
            if (Instance == this) Instance = null;
        }
    }
}
