using UnityEngine;
using GuilinEye.Core;

namespace GuilinEye.Modules.A02
{
    /// <summary>
    /// RGBA 帧序列播放(A01 船夫同款路线): 按全局时钟换帧, 所有层共用 Time.time 天然同步.
    /// ExecuteAlways: 编辑模式默认停在第 0 帧(可见可拖), 勾选 previewInEdit 可在 Scene 视图审帧.
    /// timeSource(A01-STAR ShowClock) 由 A02Installation 在装配时接线: 播放时以模块
    /// 时钟秒数换帧, 暂停/跳转/八候段落切换与端墙一致; 未接线时回退 Time.time.
    /// </summary>
    [ExecuteAlways]
    public class A02FrameSequencer : MonoBehaviour
    {
        public Sprite[] frames;
        public float framesPerSecond = 12f;
        public float startOffset = 0f;
        public bool previewInEdit = false;
        public ShowClock timeSource;

        SpriteRenderer _renderer;

        void OnEnable()
        {
            _renderer = GetComponent<SpriteRenderer>();
            ApplyFrame(0);
        }

        void Update()
        {
            if (frames == null || frames.Length == 0) return;
            float t;
            if (Application.isPlaying)
            {
                t = (timeSource != null ? (float)timeSource.ShowSeconds : Time.time) + startOffset;
            }
            else
            {
                if (!previewInEdit)
                {
                    ApplyFrame(0);
                    return;
                }
#if UNITY_EDITOR
                t = (float)UnityEditor.EditorApplication.timeSinceStartup + startOffset;
#else
                t = startOffset;
#endif
            }
            int idx = Mathf.FloorToInt(t * framesPerSecond) % frames.Length;
            if (idx < 0) idx += frames.Length;
            ApplyFrame(idx);
        }

        void ApplyFrame(int idx)
        {
            if (_renderer == null) _renderer = GetComponent<SpriteRenderer>();
            if (_renderer == null || frames == null || frames.Length == 0) return;
            idx = ((idx % frames.Length) + frames.Length) % frames.Length;
            if (_renderer.sprite != frames[idx])
                _renderer.sprite = frames[idx];
        }
    }
}
