using System;
using GuilinEye.Core;
using UnityEngine;

namespace GuilinEye.UI
{
    /// <summary>整点收白：每小时整点全屏白闪 1.5s（PPT ②区 E）。状态由 ShowDirector 的
    /// "show.hourly.breathe" 事件驱动，HUD 每帧绘制。无信号时零成本。</summary>
    public static class HourlyBreathe
    {
        public const float Duration = 1.5f;
        static IDisposable _sub;
        static float _end = -1f;

        public static bool Active { get { return Time.realtimeSinceStartup < _end; } }

        public static float Alpha
        {
            get
            {
                var rem = _end - Time.realtimeSinceStartup;
                if (rem <= 0f) return 0f;
                var p = 1f - rem / Duration;
                return Mathf.Sin(Mathf.Clamp01(p) * Mathf.PI) * 0.9f;
            }
        }

        static void EnsureSubscribed()
        {
            if (_sub != null) return;
            _sub = VenueBus.Subscribe("show.hourly.breathe", e => { _end = Time.realtimeSinceStartup + Duration; });
        }

        public static void Draw()
        {
            EnsureSubscribed();
            var a = Alpha;
            if (a <= 0.001f) return;
            var prev = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, a);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
            GUI.color = prev;
        }
    }
}
