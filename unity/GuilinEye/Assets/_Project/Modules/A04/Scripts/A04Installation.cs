using System;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.A04
{
    /// <summary>
    /// A-04 古人入卷：A03 入洞完成后 +4s 于北墙左端启动同一剪影，本地 20s 时间轴
    /// （行走 3.2m/12s → 停步招手 2 次 → 入壁：石屑粒子 800、2s 消散）。
    /// 中心进入 x∈[2200,5800] 融合带时透明度降至 0.85；整体降饱和 10%（材质色实现）。
    /// R1/T1 存在触发走同一本地时间轴立即起动（180s 冷却由配置门控）。
    /// </summary>
    public sealed class A04Installation : ModuleKit
    {
        IDisposable _enterCaveSub;
        int _lastEnterCaveRun = -1;
        float _pendingStartAt = -1f;

        bool _playing;
        float _elapsed;
        int _phase = -1;
        bool _secondWaveDone;
        float _lastAlpha = -1f;
        int _runs;

        Renderer _walkRenderer;
        Vector3 _walkBasePos;
        float _baseCenterMm = 2000f;

        // 石屑消散：单网格 800 粒（避免 ParticleSystem 运行时渲染崩溃，一次绘制、2s 淡出）。
        const int DustCount = 800;
        Mesh _dustMesh;
        MeshRenderer _dustRenderer;
        Vector3[] _dustPos;
        Vector3[] _dustVel;
        float[] _dustSize;
        Vector3[] _dustVerts;
        Color[] _dustColors;
        bool _dustActive;
        float _dustT;

        protected override void OnConfigured()
        {
            base.OnConfigured();
            _enterCaveSub = VenueBus.Subscribe("a03.enterCaveCompleted", OnEnterCaveCompleted);
        }

        protected override void BuildModule()
        {
            var baseColor = new Color(0.42f, 0.55f, 0.40f);
            float h, s, v;
            Color.RGBToHSV(baseColor, out h, out s, out v);
            var desat = Color.HSVToRGB(h, Mathf.Clamp01(s * 0.9f), v); // 复用 A03 资产，降饱和 10%
            _walkRenderer = AddLayer("卷", desat, 1, 1f);
            AddLayer("入卷", new Color(1f, 0.95f, 0.75f), 2, 0.12f);

            if (Cfg != null && Cfg.surfaces != null && Cfg.surfaces.Length > 0)
            {
                var r = Cfg.surfaces[0].rect;
                _baseCenterMm = r.x + r.w * 0.5f;
            }
            if (_walkRenderer != null)
            {
                _walkBasePos = _walkRenderer.transform.localPosition;
                CreateDustMesh();
            }
        }

        void CreateDustMesh()
        {
            var go = new GameObject("A04_StoneDust");
            go.transform.SetParent(transform, false);
            var mf = go.AddComponent<MeshFilter>();
            _dustRenderer = go.AddComponent<MeshRenderer>();
            _dustRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _dustRenderer.receiveShadows = false;
            var sh = Shader.Find("Sprites/Default");
            if (sh != null) _dustRenderer.material = new Material(sh);
            _dustMesh = new Mesh();
            _dustMesh.MarkDynamic();
            mf.mesh = _dustMesh;

            _dustPos = new Vector3[DustCount];
            _dustVel = new Vector3[DustCount];
            _dustSize = new float[DustCount];
            _dustVerts = new Vector3[DustCount * 4];
            _dustColors = new Color[DustCount * 4];
            var tris = new int[DustCount * 6];
            for (int i = 0; i < DustCount; i++)
            {
                int v = i * 4, t = i * 6;
                tris[t] = v; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
                tris[t + 3] = v; tris[t + 4] = v + 2; tris[t + 5] = v + 3;
            }
            _dustMesh.vertices = _dustVerts;
            _dustMesh.colors = _dustColors;
            _dustMesh.triangles = tris;
            _dustRenderer.enabled = false;
        }

        void FireDust()
        {
            if (_dustMesh == null || _walkRenderer == null) return;
            var go = _dustRenderer.gameObject;
            go.transform.position = _walkRenderer.transform.position;
            var rng = new System.Random(20261214);
            for (int i = 0; i < DustCount; i++)
            {
                _dustPos[i] = new Vector3((float)(rng.NextDouble() - 0.5) * 0.5f, (float)(rng.NextDouble() - 0.5) * 1.5f, 0f);
                _dustVel[i] = new Vector3((float)(rng.NextDouble() - 0.5) * 0.3f, (float)(rng.NextDouble() - 0.5) * 0.3f - 0.05f, 0f);
                _dustSize[i] = 0.02f + (float)rng.NextDouble() * 0.05f;
            }
            _dustT = 0f;
            _dustActive = true;
            _dustRenderer.enabled = true;
            UpdateDustMesh(1f);
        }

        void UpdateDust(float dt)
        {
            _dustT += dt;
            if (_dustT >= 2f)
            {
                _dustActive = false;
                if (_dustRenderer != null) _dustRenderer.enabled = false;
                return;
            }
            for (int i = 0; i < DustCount; i++)
            {
                _dustVel[i].y -= 0.05f * dt;
                _dustPos[i] += _dustVel[i] * dt;
            }
            UpdateDustMesh(1f - _dustT / 2f);
        }

        void UpdateDustMesh(float alpha01)
        {
            var c = new Color(0.78f, 0.73f, 0.62f, Mathf.Clamp01(alpha01) * 0.9f);
            for (int i = 0; i < DustCount; i++)
            {
                float s = _dustSize[i] * 0.5f;
                var p = _dustPos[i];
                int v = i * 4;
                _dustVerts[v] = new Vector3(p.x - s, p.y - s, 0f);
                _dustVerts[v + 1] = new Vector3(p.x + s, p.y - s, 0f);
                _dustVerts[v + 2] = new Vector3(p.x + s, p.y + s, 0f);
                _dustVerts[v + 3] = new Vector3(p.x - s, p.y + s, 0f);
                _dustColors[v] = c; _dustColors[v + 1] = c; _dustColors[v + 2] = c; _dustColors[v + 3] = c;
            }
            _dustMesh.vertices = _dustVerts;
            _dustMesh.colors = _dustColors;
            _dustMesh.RecalculateBounds();
        }

        void OnEnterCaveCompleted(VenueEvent e)
        {
            if (e == null || !(e.payload is int)) return;
            int run = (int)e.payload;
            if (run == _lastEnterCaveRun) return;
            _lastEnterCaveRun = run;
            _pendingStartAt = Time.time + 4f;
            Log("收到 A03 入洞完成 run=" + run + "，4s 后北墙左端起卷");
        }

        void StartTimeline(string why)
        {
            _playing = true;
            _elapsed = 0f;
            _phase = -1;
            _secondWaveDone = false;
            _lastAlpha = -1f;
            ResetWalk();
            SetLayer("卷", true, 1f);
            Log("古人入卷 20s 开始（" + why + "）");
        }

        void ResetWalk()
        {
            if (_walkRenderer != null) _walkRenderer.transform.localPosition = _walkBasePos;
        }

        void ApplyAlpha(float alpha)
        {
            if (Mathf.Abs(alpha - _lastAlpha) < 0.001f) return;
            _lastAlpha = alpha;
            SetLayer("卷", alpha > 0.001f, alpha);
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            if (_dustActive) UpdateDust(deltaSeconds);
            if (_pendingStartAt >= 0f && Time.time >= _pendingStartAt)
            {
                _pendingStartAt = -1f;
                StartTimeline("A03 入洞后 +4s 接续");
            }
            if (!_playing) return;

            _elapsed += deltaSeconds;
            int phase = _elapsed < 12f ? 0 : (_elapsed < 16f ? 1 : 2);

            if (phase == 0 && _walkRenderer != null)
            {
                float offsetMm = Mathf.Clamp01(_elapsed / 12f) * 3200f; // 行经 3.2m
                _walkRenderer.transform.localPosition = _walkBasePos + new Vector3(offsetMm * CanvasMapper.MmToMeter, 0f, 0f);
                float centerMm = _baseCenterMm + offsetMm;
                ApplyAlpha(centerMm >= 2200f && centerMm <= 5800f ? 0.85f : 1f); // 融合带
            }
            if (phase == 1 && !_secondWaveDone && _elapsed >= 14f)
            {
                _secondWaveDone = true;
                Pulse("入卷", 1.2f); // 招手第 2 次
            }
            if (phase == 2)
            {
                float fade = Mathf.Clamp01((_elapsed - 16f) / 4f);
                ApplyAlpha(Mathf.Lerp(0.85f, 0f, fade));
            }
            if (phase != _phase)
            {
                _phase = phase;
                if (phase == 1) Pulse("入卷", 1.2f); // 招手第 1 次
                if (phase == 2)
                {
                    FireDust();
                    Log("入壁：石屑粒子 800 释放，2s 消散");
                }
            }

            if (_elapsed >= 20f)
            {
                _playing = false;
                ApplyAlpha(0f);
                Log("入卷完成，剪影隐入石壁");
            }
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment != null && segment.id == "行走")
            {
                _runs++;
                if (!_playing)
                {
                    ResetWalk();
                    _lastAlpha = -1f;
                    SetLayer("卷", true, 1f);
                }
            }
            Log("卷轴段：" + (segment != null ? segment.id : "-"));
        }

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            // A04 由 T1 进入点触发；只接受 point/presence，不让 leave 再触发一次。
            if (e.type != "point" && e.type != "presence") return;
            base.HandleSensor(it, e);
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            if (action != "greetAt15m" && action != "a04.presence") return;
            Log("R1 存在检测：行至侧后方 1.5m 招手一次后隐入石壁（第 " + _runs + " 轮）");
            if (!_playing) StartTimeline("R1 存在触发");
        }

        protected override void OnDestroy()
        {
            if (_enterCaveSub != null) _enterCaveSub.Dispose();
            base.OnDestroy();
        }
    }
}
