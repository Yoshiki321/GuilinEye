using System;
using System.Collections.Generic;
using System.IO;
using GuilinEye.Core;
using UnityEngine;
using UnityEngine.Video;

namespace GuilinEye.Modules.A02
{
    /// <summary>
    /// A02 拱洞内嵌媒体源（需求 #3 视频替换）：
    /// 能用摄像头代替的优先用实时摄像头（WebCamTexture，本机 ASUS FHD webcam 1920×1080）；
    /// 无摄像头或摄像头失败时回退合成视频 mp4（StreamingAssets/Videos/A02_stage.mp4，正式分辨率 RT）；
    /// 再无视频时回退原有四层帧序列（跟 A01-STAR 时钟）。运行期可通过 VenueBus：
    /// a02.source.camera / a02.source.video / a02.source.frames / a02.source.auto 切换（测试台 A02 按钮即走此总线）。
    /// 不修改原预制体层级，遮罩仍由 ArchFrame 完成。
    /// </summary>
    public class A02ArchMedia : MonoBehaviour
    {
        public enum SourceMode { Auto, Camera, Video, Frames }

        public SourceMode defaultMode = SourceMode.Auto;
        public string videoFile = "Videos/A02_stage.mp4";
        public int cameraWidth = 1920, cameraHeight = 1080, cameraFps = 30;

        ShowClock _clock;
        bool _configured;
        SourceMode _mode = SourceMode.Frames;
        readonly List<GameObject> _baseLayers = new List<GameObject>();
        Vector2 _targetCenter = Vector2.zero;
        Vector2 _targetSize = new Vector2(6.4f, 7.115f);
        float _targetZ = -2f;

        GameObject _camGo;
        MeshRenderer _camMr;
        Material _camMat;
        WebCamTexture _webcam;
        float _camStartedAt = -1f;
        bool _camFitDone;

        GameObject _videoGo;
        MeshRenderer _videoMr;
        Material _videoMat;
        VideoPlayer _vp;
        RenderTexture _vpRt;
        float _videoStartedAt = -1f;
        bool _videoPreparedLogged;
        bool _videoError;
        bool _seeking;
        float _seekStartedAt = -10f;
        double _lastClockSeconds = -1;

        IDisposable _subCam, _subVideo, _subFrames, _subAuto;

        public string CurrentModeName { get { return _mode.ToString(); } }
        public string StatusText { get; private set; }

        public void Configure(ShowClock clock)
        {
            if (_configured) return;
            _configured = true;
            _clock = clock;
            ParseArgs();
            CaptureLayout();
            CreateCameraLayer();
            CreateVideoLayer();
            _subCam = VenueBus.Subscribe("a02.source.camera", e => SetMode(SourceMode.Camera));
            _subVideo = VenueBus.Subscribe("a02.source.video", e => SetMode(SourceMode.Video));
            _subFrames = VenueBus.Subscribe("a02.source.frames", e => SetMode(SourceMode.Frames));
            _subAuto = VenueBus.Subscribe("a02.source.auto", e => SetMode(SourceMode.Auto));
            SetMode(defaultMode);
        }

        void ParseArgs()
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length; i++)
            {
                if (!string.Equals(args[i], "-a02source", StringComparison.OrdinalIgnoreCase)) continue;
                if (i + 1 >= args.Length) break;
                var v = args[i + 1].ToLowerInvariant();
                if (v == "camera" || v == "cam") defaultMode = SourceMode.Camera;
                else if (v == "video" || v == "mp4") defaultMode = SourceMode.Video;
                else if (v == "frames" || v == "frame") defaultMode = SourceMode.Frames;
                else defaultMode = SourceMode.Auto;
            }
        }

        void CaptureLayout()
        {
            for (var i = 0; i < transform.childCount; i++)
            {
                var ch = transform.GetChild(i);
                if (ch == null || ch.name.StartsWith("ArchMedia_")) continue;
                _baseLayers.Add(ch.gameObject);
            }
            var l0 = transform.Find("L0_Background");
            var sr = l0 != null ? l0.GetComponent<SpriteRenderer>() : null;
            if (sr != null && sr.sprite != null)
            {
                var b = sr.bounds;
                var ls = transform.lossyScale;
                _targetCenter = transform.InverseTransformPoint(b.center);
                _targetSize = new Vector2(
                    b.size.x / Mathf.Max(0.0001f, Mathf.Abs(ls.x)),
                    b.size.y / Mathf.Max(0.0001f, Mathf.Abs(ls.y)));
                _targetZ = l0.localPosition.z;
            }
            StatusText = "帧序列（原内嵌）";
        }

        void CreateCameraLayer()
        {
            _camGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _camGo.name = "ArchMedia_Camera";
            var col = _camGo.GetComponent<Collider>();
            if (col != null) Destroy(col);
            _camGo.transform.SetParent(transform, false);
            _camGo.transform.localPosition = new Vector3(_targetCenter.x, _targetCenter.y, _targetZ + 0.002f);
            _camGo.transform.localRotation = Quaternion.identity;
            _camMr = _camGo.GetComponent<MeshRenderer>();
            _camMat = new Material(ShaderLibrary.UnlitTextured()) { name = "ArchMedia_CameraMat", color = Color.white };
            if (_camMr != null)
            {
                _camMr.sharedMaterial = _camMat;
                _camMr.sortingOrder = 35; // ArchFrame=40 在其上做拱门遮罩
                _camMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _camMr.receiveShadows = false;
            }
            _camGo.SetActive(false);
        }

        void CreateVideoLayer()
        {
            _videoGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _videoGo.name = "ArchMedia_Video";
            var col = _videoGo.GetComponent<Collider>();
            if (col != null) Destroy(col);
            _videoGo.transform.SetParent(transform, false);
            _videoGo.transform.localPosition = new Vector3(_targetCenter.x, _targetCenter.y, _targetZ);
            _videoGo.transform.localRotation = Quaternion.identity;
            _videoMr = _videoGo.GetComponent<MeshRenderer>();
            _videoMat = new Material(ShaderLibrary.UnlitTextured()) { name = "ArchMedia_VideoMat", color = Color.white };
            if (_videoMr != null)
            {
                _videoMr.sharedMaterial = _videoMat;
                _videoMr.sortingOrder = 36;
                _videoMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _videoMr.receiveShadows = false;
            }
            _videoGo.SetActive(false);
        }

        // ---------- 模式切换 ----------

        public void SetMode(SourceMode mode)
        {
            if (!_configured) { defaultMode = mode; return; }
            if (mode == SourceMode.Auto)
            {
                if (EnsureCamera()) { Activate(SourceMode.Camera); return; }
                if (EnsureVideo()) { Activate(SourceMode.Video); return; }
                Activate(SourceMode.Frames);
                return;
            }
            if (mode == SourceMode.Camera)
            {
                if (!EnsureCamera())
                {
                    Debug.Log("[A02] 无可用摄像头，回退视频/帧序列");
                    FallbackAfterCamera();
                    return;
                }
                Activate(SourceMode.Camera);
                return;
            }
            if (mode == SourceMode.Video)
            {
                if (!EnsureVideo())
                {
                    Debug.Log("[A02] 合成视频不可用，回退帧序列");
                    Activate(SourceMode.Frames);
                    return;
                }
                Activate(SourceMode.Video);
                return;
            }
            Activate(SourceMode.Frames);
        }

        void FallbackAfterCamera()
        {
            StopCamera();
            if (EnsureVideo()) Activate(SourceMode.Video);
            else Activate(SourceMode.Frames);
        }

        void Activate(SourceMode mode)
        {
            _mode = mode;
            var frames = mode == SourceMode.Frames;
            for (var i = 0; i < _baseLayers.Count; i++)
                if (_baseLayers[i] != null) _baseLayers[i].SetActive(frames);
            if (_camGo != null) _camGo.SetActive(mode == SourceMode.Camera);
            if (_videoGo != null) _videoGo.SetActive(mode == SourceMode.Video);
            if (mode != SourceMode.Camera && _webcam != null && _webcam.isPlaying) _webcam.Pause();
            if (mode == SourceMode.Camera && _webcam != null && !_webcam.isPlaying) _webcam.Play();
            if (mode == SourceMode.Video && _vp != null)
            {
                if (!_vp.isPlaying) _vp.Play();
                _lastClockSeconds = -1;
                _seeking = false;
            }
            if (mode != SourceMode.Video && _vp != null && _vp.isPlaying) _vp.Pause();
            if (mode == SourceMode.Frames) StatusText = "帧序列（原内嵌 4 层）";
            else if (mode == SourceMode.Camera)
            {
                StatusText = _webcam != null
                    ? "摄像头 " + _webcam.deviceName + " " + cameraWidth + "×" + cameraHeight
                    : "摄像头";
                Debug.Log("[A02] 内嵌媒体源 → 摄像头（" + StatusText + "，实时画面替代视频）");
            }
            else if (mode == SourceMode.Video)
            {
                StatusText = "视频 " + videoFile + (_vpRt != null ? " → RT " + _vpRt.width + "×" + _vpRt.height : "");
                Debug.Log("[A02] 内嵌媒体源 → 合成视频（" + StatusText + "）");
            }
        }

        bool EnsureCamera()
        {
            if (_webcam != null) return true;
            WebCamDevice[] devs;
            try { devs = WebCamTexture.devices; }
            catch (Exception e) { Debug.Log("[A02] 枚举摄像头失败：" + e.Message); return false; }
            if (devs == null || devs.Length == 0) return false;
            try
            {
                _webcam = new WebCamTexture(devs[0].name, cameraWidth, cameraHeight, cameraFps);
                _webcam.Play();
                _camStartedAt = Time.time;
                _camFitDone = false;
                if (_camMat != null) _camMat.mainTexture = _webcam;
                Debug.Log("[A02] 摄像头启动：" + devs[0].name + " 请求 " + cameraWidth + "×" + cameraHeight + " @" + cameraFps + "fps");
                return true;
            }
            catch (Exception e)
            {
                Debug.Log("[A02] 摄像头启动失败：" + e.Message);
                _webcam = null;
                return false;
            }
        }

        void StopCamera()
        {
            if (_webcam != null)
            {
                try { if (_webcam.isPlaying) _webcam.Stop(); } catch { }
                if (_camMat != null) _camMat.mainTexture = null;
                Destroy(_webcam);
                _webcam = null;
            }
            _camFitDone = false;
            _camStartedAt = -1f;
        }

        bool EnsureVideo()
        {
            if (_vp != null) return true;
            if (string.IsNullOrEmpty(videoFile)) return false;
            var path = Path.Combine(Application.streamingAssetsPath, videoFile.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
            {
                Debug.Log("[A02] 未找到合成视频 " + path + "，保留帧序列");
                return false;
            }
            int w = 5333, h = 3000;
            OfficialResolution.TryGetForCanvas("A-WALL", out w, out h);
            _vpRt = new RenderTexture(Mathf.Max(2, w), Mathf.Max(2, h), 0, RenderTextureFormat.ARGB32);
            _vpRt.name = "RT_A02_ArchVideo_" + w + "x" + h;
            _vpRt.Create();
            _videoMat.mainTexture = _vpRt;
            var aspect = w / (float)Mathf.Max(1, h);
            var coverW = Mathf.Max(_targetSize.x, _targetSize.y * aspect);
            var coverH = coverW / aspect;
            if (_videoGo != null)
            {
                _videoGo.transform.localPosition = new Vector3(_targetCenter.x, _targetCenter.y, _targetZ);
                _videoGo.transform.localScale = new Vector3(coverW, coverH, 1f);
            }
            _vp = _videoGo.AddComponent<VideoPlayer>();
            _vp.playOnAwake = false;
            _vp.source = VideoSource.Url;
            _vp.url = new Uri(path).AbsoluteUri;
            _vp.renderMode = VideoRenderMode.RenderTexture;
            _vp.targetTexture = _vpRt;
            _vp.isLooping = true;
            _vp.waitForFirstFrame = true;
            _vp.skipOnDrop = true;
            _vp.audioOutputMode = VideoAudioOutputMode.None;
            _vp.aspectRatio = VideoAspectRatio.Stretch;
            _vp.errorReceived += (vp, msg) =>
            {
                if (!_videoError) { _videoError = true; Debug.Log("[A02] 视频播放错误，回退帧序列：" + msg); }
            };
            _vp.seekCompleted += vp => { _seeking = false; };
            _videoStartedAt = Time.time;
            _videoPreparedLogged = false;
            _vp.Prepare();
            _vp.Play();
            Debug.Log("[A02] 合成视频准备：" + _vp.url + " → RT " + w + "×" + h);
            return true;
        }

        void Update()
        {
            if (!_configured) return;
            if (_mode == SourceMode.Camera) UpdateCamera();
            else if (_mode == SourceMode.Video) UpdateVideo();
        }

        void UpdateCamera()
        {
            if (_webcam == null) return;
            if (!_camFitDone)
            {
                if (_webcam.width > 16 && _webcam.height > 16 && (_webcam.didUpdateThisFrame || Time.time - _camStartedAt > 0.35f))
                {
                    if (_camGo != null)
                    {
                        var aspect = _webcam.width / (float)_webcam.height;
                        var coverW = Mathf.Max(_targetSize.x, _targetSize.y * aspect);
                        var coverH = coverW / aspect;
                        _camGo.transform.localPosition = new Vector3(_targetCenter.x, _targetCenter.y, _targetZ + 0.002f);
                        _camGo.transform.localScale = new Vector3(coverW, coverH, 1f);
                    }
                    _camFitDone = true;
                    StatusText = "摄像头 " + _webcam.deviceName + " " + _webcam.width + "×" + _webcam.height;
                    Debug.Log("[A02] 摄像头画面就绪：" + StatusText + "（覆盖拱洞 " + _targetSize.x.ToString("F2") + "×" + _targetSize.y.ToString("F2") + " 局部单位）");
                }
                else if (Time.time - _camStartedAt > 3f && !_webcam.isPlaying)
                {
                    Debug.Log("[A02] 摄像头 3s 内未出画面，回退视频/帧序列");
                    FallbackAfterCamera();
                }
                return;
            }
            if (!_webcam.isPlaying && Time.time - _camStartedAt > 2f && _webcam.width <= 16)
            {
                Debug.Log("[A02] 摄像头中断，回退视频/帧序列");
                FallbackAfterCamera();
            }
        }

        void UpdateVideo()
        {
            if (_vp == null) return;
            if (_videoError) { Activate(SourceMode.Frames); return; }
            if (_vp.isPrepared)
            {
                if (!_videoPreparedLogged)
                {
                    _videoPreparedLogged = true;
                    Debug.Log("[A02] 合成视频就绪：" + _vp.width + "×" + _vp.height + " 时长 " + _vp.length.ToString("F1") + "s → RT " + _vpRt.width + "×" + _vpRt.height);
                }
                if (_clock != null)
                {
                    var len = (float)_vp.length;
                    double nowSec = _clock.ShowSeconds;
                    bool first = _lastClockSeconds < 0;
                    float clockDelta = first ? 0f : (float)(nowSec - _lastClockSeconds);
                    _lastClockSeconds = nowSec;
                    if (_clock.Paused)
                    {
                        if (_vp.isPlaying) _vp.Pause();
                        return;
                    }
                    if (!_vp.isPlaying) _vp.Play();
                    if (len > 0.05f)
                    {
                        if (_seeking && Time.time - _seekStartedAt > 0.8f) _seeking = false;
                        bool jumped = Mathf.Abs(clockDelta) > Mathf.Max(Time.deltaTime * 3f + 0.15f, 0.6f) || clockDelta < -0.2f;
                        var target = (float)(nowSec % len);
                        if (!_seeking)
                        {
                            if (first || jumped) SeekVideo(target);
                            else
                            {
                                var diff = Mathf.Abs((float)_vp.time - target);
                                // 只纠偏明显漂移，不干扰正常循环与播放
                                if (diff > 1.2f && diff < len * 0.5f && Time.time - _seekStartedAt > 1.5f) SeekVideo(target);
                            }
                        }
                    }
                }
            }
            else if (Time.time - _videoStartedAt > 6f)
            {
                Debug.Log("[A02] 合成视频 6s 内未就绪，回退帧序列");
                _videoError = true;
                Activate(SourceMode.Frames);
            }
        }

        void SeekVideo(float target)
        {
            if (_vp == null) return;
            var len = (float)_vp.length;
            if (len > 0.05f) target = Mathf.Clamp(target, 0f, len - 0.05f);
            _vp.time = target;
            _seeking = true;
            _seekStartedAt = Time.time;
        }

        void OnDestroy()
        {
            if (_subCam != null) _subCam.Dispose();
            if (_subVideo != null) _subVideo.Dispose();
            if (_subFrames != null) _subFrames.Dispose();
            if (_subAuto != null) _subAuto.Dispose();
            try { StopCamera(); } catch { }
            if (_vp != null) { _vp.Stop(); Destroy(_vp); _vp = null; }
            if (_vpRt != null) { _vpRt.Release(); Destroy(_vpRt); _vpRt = null; }
            if (_videoMat != null) { Destroy(_videoMat); _videoMat = null; }
            if (_camMat != null) { Destroy(_camMat); _camMat = null; }
        }
    }
}
