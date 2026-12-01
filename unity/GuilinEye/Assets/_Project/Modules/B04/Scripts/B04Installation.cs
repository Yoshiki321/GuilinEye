using System;
using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;

namespace GuilinEye.Modules.B04
{
    /// <summary>
    /// B-04 诗词飞花（正式版）：
    /// - 一期 120s 江岸·收束平滑过渡；二期接入 H5 答题落字（b04.dropChar），
    /// - 严格 30s 风化衰减，墙面残影上限 12 个，按残影数动态调节落字层透明度与飘落位移。
    /// </summary>
    public sealed class B04Installation : ModuleKit
    {
        struct DropEntry
        {
            public string text;
            public float spawnedAt;
            public float expireAt;
        }

        const float FallSeconds = 30f;
        const int MaxResidual = 12;

        IDisposable _sub;
        readonly List<DropEntry> _residual = new List<DropEntry>();
        string _lastChar;

        protected override void OnConfigured()
        {
            base.OnConfigured();
            _sub = VenueBus.Subscribe("b04.dropChar", e =>
            {
                var payload = e.payload as string;
                if (string.IsNullOrEmpty(payload)) return;
                _lastChar = payload;
                _residual.Add(new DropEntry
                {
                    text = payload,
                    spawnedAt = Time.time,
                    expireAt = Time.time + FallSeconds
                });
                while (_residual.Count > MaxResidual) _residual.RemoveAt(0);
                RefreshResidualVisual();
                Pulse("落字", 0.9f);
                Publish("dropChar", payload);
                Log("落字「" + payload + "」，30s 风化；残影 " + _residual.Count + "/" + MaxResidual);
            });
        }

        protected override void BuildModule()
        {
            AddLayer("诗壁", new Color(0.36f, 0.35f, 0.28f), 1, 0.88f, "B04-01");
            AddLayer("落字", new Color(0.98f, 0.93f, 0.78f), 2, 0.08f, "B04-02");
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            FadeLayer("诗壁", true, 0.86f, 1.2f);
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            // 一期 120s 江岸·收束平滑明暗呼吸
            var phase = (showSeconds % 120f) / 120f;
            SetLayerOffset("诗壁", new Vector3(0f, Mathf.Sin(phase * Mathf.PI * 2f) * 0.015f, 0f));

            // 清理超过 30s 风化周期的残影
            var removed = false;
            var now = Time.time;
            for (var i = _residual.Count - 1; i >= 0; i--)
            {
                if (now >= _residual[i].expireAt)
                {
                    _residual.RemoveAt(i);
                    removed = true;
                }
            }
            if (removed) RefreshResidualVisual();

            if (_residual.Count > 0)
            {
                var newest = _residual[_residual.Count - 1];
                var progress = Mathf.Clamp01((now - newest.spawnedAt) / FallSeconds);
                SetLayerOffset("落字", new Vector3(0f, Mathf.Lerp(0.18f, -0.18f, progress), 0f));
            }
        }

        void RefreshResidualVisual()
        {
            var alpha = _residual.Count == 0 ? 0.08f : Mathf.Lerp(0.35f, 0.95f, (float)_residual.Count / MaxResidual);
            FadeLayer("落字", true, alpha, 0.5f);
        }

        protected override void OnDestroy()
        {
            if (_sub != null) _sub.Dispose();
            base.OnDestroy();
        }
    }
}
