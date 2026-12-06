using System;
using UnityEngine;

namespace GuilinEye.Hardware
{
    /// <summary>
    /// 测试台：合成一段“两个人走进画面”的灰度视频，喂给 WebcamMotionProvider 的同一套
    /// 连通域 + 跟踪管线。没有摄像头的机器也能验证多目标是否真的输出两个 trackingId。
    /// 只用于测试版，不参与正式运行。
    /// </summary>
    public class SyntheticCameraFeed : MonoBehaviour
    {
        public static SyntheticCameraFeed Instance { get; private set; }

        const int W = 320;
        const int H = 240;

        WebcamMotionProvider _provider;
        Color32[] _buffer;
        float _next;
        float _t;
        int _frames;

        public WebcamMotionProvider Provider { get { return _provider; } }
        public int Frames { get { return _frames; } }

        public static SyntheticCameraFeed InstanceOrAttach(string zone)
        {
            if (Instance != null) return Instance;
            var go = new GameObject("SyntheticCamera");
            DontDestroyOnLoad(go);
            var feed = go.AddComponent<SyntheticCameraFeed>();
            feed.Build(zone);
            return feed;
        }

        void Build(string zone)
        {
            Instance = this;
            var ep = new WebcamEndpoint
            {
                enabled = true,
                sensorId = "S1",
                zone = string.IsNullOrEmpty(zone) ? "C01" : zone,
                width = W,
                height = H,
                fps = 20,
                flipX = false,
                gesture = true,
                fallbackOnly = false,
                motionThreshold = 0.08f,
                presenceRatio = 0.012f
            };
            _provider = new WebcamMotionProvider(ep);
            _provider.EnableSynthetic(W, H);
            _buffer = _provider.SyntheticBuffer;

            if (SensorHub.Instance != null) SensorHub.Instance.Register(_provider);
            _provider.StartProvider(SensorHub.Enqueue);
            Debug.Log("[SynthCam] 合成双人画面启动 → " + ep.zone + "（" + W + "×" + H + "）");
        }

        void Update()
        {
            if (_provider == null || _buffer == null) return;
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.05f;   // 20 fps
            _t += 0.05f;
            Draw();
            _provider.PumpSynthetic();
            _frames++;
        }

        void Draw()
        {
            // 深底 + 固定纹理（让背景建模有稳定的底噪，不会把纯色当变化）
            for (var i = 0; i < _buffer.Length; i++)
            {
                var v = (byte)(26 + ((i * 37) & 7));
                _buffer[i] = new Color32(v, v, (byte)(v + 2), 255);
            }

            var x1 = 0.30f + 0.05f * (float)Math.Sin(_t * 0.8);
            var x2 = 0.70f + 0.05f * (float)Math.Sin(_t * 1.1 + 2f);
            Blob(x1, 0.52f, 0.075f, 0.26f, 205);
            Blob(x2, 0.48f, 0.075f, 0.26f, 220);
        }

        void Blob(float cx, float cy, float rx, float ry, byte lum)
        {
            var x0 = Mathf.Clamp((int)((cx - rx) * W), 0, W - 1);
            var x1 = Mathf.Clamp((int)((cx + rx) * W), 0, W - 1);
            var y0 = Mathf.Clamp((int)((cy - ry) * H), 0, H - 1);
            var y1 = Mathf.Clamp((int)((cy + ry) * H), 0, H - 1);
            for (var y = y0; y <= y1; y++)
            {
                var ny = (y / (float)H - cy) / ry;
                for (var x = x0; x <= x1; x++)
                {
                    var nx = (x / (float)W - cx) / rx;
                    if (nx * nx + ny * ny > 1f) continue;
                    _buffer[y * W + x] = new Color32(lum, lum, lum, 255);
                }
            }
        }
    }
}
