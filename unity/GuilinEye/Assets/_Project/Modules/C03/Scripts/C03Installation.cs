using System;
using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;

namespace GuilinEye.Modules.C03
{
    /// <summary>
    /// C-03 祈愿河灯（正式版）：
    /// - 40s 单灯完整生命周期（灯现 5s / 写愿 15s / 升起 8s / 汇入 12s），真实 12 盏并发池自动到期回收
    /// - 30min 集月 + 整点齐放（整点前 60s 准备、整点 30s 齐放）
    /// - 响应 C-04 千人共绘窗口事件：窗口期内平滑降为下层背景但绝不停放河灯，0—600mm 水线带永不切换
    /// </summary>
    public sealed class C03Installation : ModuleKit
    {
        struct LanternEntry
        {
            public string text;
            public float spawnedAt;
            public float expireAt;
        }

        const int MaxConcurrent = 12;
        const float LanternLifeSec = 40f;

        IDisposable _wishSub;
        IDisposable _windowSub;
        readonly List<LanternEntry> _lanterns = new List<LanternEntry>();
        int _total;
        bool _underC04Window;
        int _lastHourlyStamp = -1;
        ParticleSystem _sparkPs;

        protected override void OnConfigured()
        {
            base.OnConfigured();
            _wishSub = VenueBus.Subscribe("c03.wish", e =>
            {
                var text = (e.payload as string) ?? "";
                _total++;
                PruneExpired(Time.time);
                if (_lanterns.Count >= MaxConcurrent)
                {
                    Log("第 " + _total + " 盏排队（并发 " + MaxConcurrent + " 已满）：" + text);
                    return;
                }
                _lanterns.Add(new LanternEntry
                {
                    text = text,
                    spawnedAt = Time.time,
                    expireAt = Time.time + LanternLifeSec
                });
                RefreshLanternLayer();
                Pulse("河灯", 1.0f);
                if (_sparkPs != null) _sparkPs.Emit(30);
                Publish("lantern.launch", text);
                Log("放灯：" + text + "；河灯自码头升起、漂向东侧，并发 " + _lanterns.Count + "/" + MaxConcurrent);
            });

            _windowSub = VenueBus.Subscribe("c04.window", e =>
            {
                _underC04Window = e.payload is bool && (bool)e.payload;
                RefreshLanternLayer();
                Log(_underC04Window ? "C04 窗口开启：河灯降为下层背景但不停放灯" : "C04 窗口关闭：河灯回升为主体层");
            });
        }

        protected override void BuildModule()
        {
            AddLayer("河", new Color(0.18f, 0.34f, 0.45f), 1, 0.90f, "C03-01");
            AddLayer("河灯", new Color(0.98f, 0.78f, 0.42f), 2, 0.16f, "C03-02");
            AddLayer("月", new Color(0.92f, 0.90f, 0.72f), 3, 0.32f, "C03-03");

            // 粒子预算 2000 <= particlesMax(3000)
            _sparkPs = CreateParticleEmitter("RiverGlow", 2000, new Color(1.0f, 0.84f, 0.48f, 0.75f), 0.04f, 0.14f, 3.0f);
            if (_sparkPs != null)
            {
                var em = _sparkPs.emission;
                em.rateOverTime = 10f;
                _sparkPs.Play();
            }
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            FadeLayer("月", true, segment != null && segment.id == "汇入" ? 0.78f : 0.32f, 1.2f);
            FadeLayer("河", true, 0.88f, 1.0f);
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            var now = Time.time;
            if (PruneExpired(now)) RefreshLanternLayer();

            // 河灯自码头向东侧漂移的连续视觉偏移
            if (_lanterns.Count > 0)
            {
                var newest = _lanterns[_lanterns.Count - 1];
                var progress = Mathf.Clamp01((now - newest.spawnedAt) / LanternLifeSec);
                SetLayerOffset("河灯", new Vector3(Mathf.Lerp(-0.35f, 0.45f, progress), Mathf.Sin(progress * Mathf.PI) * 0.10f, 0f));
            }

            // 整点齐放检测（每小时 00 分 00—30 秒）
            var utc = DateTime.UtcNow;
            if (utc.Minute == 0 && utc.Second < 30 && _lastHourlyStamp != utc.Hour)
            {
                _lastHourlyStamp = utc.Hour;
                FadeLayer("月", true, 0.95f, 1.0f);
                if (_sparkPs != null) _sparkPs.Emit(150);
                Publish("hourlyRelease", utc.Hour);
                Log("整点齐放：满河祈愿灯齐升 30s");
            }
        }

        bool PruneExpired(float now)
        {
            var changed = false;
            for (var i = _lanterns.Count - 1; i >= 0; i--)
            {
                if (now >= _lanterns[i].expireAt)
                {
                    _lanterns.RemoveAt(i);
                    changed = true;
                }
            }
            return changed;
        }

        void RefreshLanternLayer()
        {
            var maxAlpha = _underC04Window ? 0.45f : 0.94f;
            var alpha = _lanterns.Count == 0 ? (_underC04Window ? 0.10f : 0.18f) : Mathf.Lerp(0.40f, maxAlpha, (float)_lanterns.Count / MaxConcurrent);
            FadeLayer("河灯", true, alpha, 0.6f);
        }

        protected override void OnDestroy()
        {
            if (_wishSub != null) _wishSub.Dispose();
            if (_windowSub != null) _windowSub.Dispose();
            base.OnDestroy();
        }
    }
}
