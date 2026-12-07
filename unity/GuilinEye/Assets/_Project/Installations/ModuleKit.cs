using System;
using System.Collections;
using System.Collections.Generic;
using GuilinEye.Hardware;
using GuilinEye.Shared;
using UnityEngine;

namespace GuilinEye.Core
{
    /// <summary>
    /// 模块通用壳：状态机、冷却/防抖、层注册与平滑溶解、正式美术槽加载、粒子预算管控、事件发布。
    /// 子类只写 BuildModule / OnModuleTick / OnAction / OnSegment，不重复通用逻辑。
    /// </summary>
    public abstract class ModuleKit : InstallationBase
    {
        protected ModuleStateMachine Machine;
        protected CooldownGate Cooldown;
        protected DebounceGate Debounce;
        protected SurfaceSet Layers;
        protected float Seconds;
        protected int SegmentIndex = -1;
        protected bool Activated;

        readonly Dictionary<string, float> _cooldownWarnAt = new Dictionary<string, float>();
        readonly Dictionary<Renderer, Color> _baseColors = new Dictionary<Renderer, Color>();
        readonly Dictionary<Renderer, Vector3> _basePositions = new Dictionary<Renderer, Vector3>();
        readonly Dictionary<Renderer, Vector3> _baseScales = new Dictionary<Renderer, Vector3>();
        readonly Dictionary<Renderer, Coroutine> _fadeCoroutines = new Dictionary<Renderer, Coroutine>();
        readonly List<ParticleSystem> _particles = new List<ParticleSystem>();
        int _allocatedParticles;

        protected override void OnConfigured()
        {
            Machine = new ModuleStateMachine(Id);
            Machine.Changed += OnMachineChanged;
            Cooldown = new CooldownGate();
            Debounce = new DebounceGate();
            Layers = gameObject.AddComponent<SurfaceSet>();

            Machine.TryTransition(ModuleState.Initializing);
            BuildModule();
            RemovePlaceholderSurfaces();
            Machine.TryTransition(ModuleState.Standby);
            ReportHealth("模拟通过");
        }

        protected abstract void BuildModule();
        protected virtual void OnModuleTick(float showSeconds, float deltaSeconds) { }

        public override void SetVisible(bool visible)
        {
            base.SetVisible(visible);
            if (Layers != null) Layers.SetVisible(visible);
            for (var i = 0; i < _particles.Count; i++)
            {
                var ps = _particles[i];
                if (ps == null) continue;
                if (visible) { if (!ps.isPlaying) ps.Play(); }
                else { ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); }
            }
            if (visible && AudioBus.Instance != null)
            {
                var bgmId = ResolveBgmId(Id);
                if (!string.IsNullOrEmpty(bgmId))
                    AudioBus.Instance.Play(bgmId, AudioBusType.Bgm, 0.45f * Volume, 2.0f);
            }
        }

        protected virtual void OnAction(string action, SensorEvent e) { }
        protected virtual void OnSegment(SegmentConfig segment, float localSeconds) { }
        protected virtual void OnStateChanged(ModuleState from, ModuleState to) { }
        protected virtual float CooldownFor(string action) { return 0f; }

        protected override void OnTick(float showSeconds, float deltaSeconds)
        {
            Seconds = showSeconds;
            if (!Activated && Machine != null && Machine.State == ModuleState.Standby)
            {
                Activated = true;
                Machine.TryTransition(ModuleState.Active);
            }
            if (Machine != null && (Machine.State == ModuleState.Active || Machine.State == ModuleState.Interrupted))
                OnModuleTick(showSeconds, deltaSeconds);
        }

        protected override void OnSegmentChanged(SegmentConfig segment, float localSeconds)
        {
            if (segment == null) return;
            SegmentIndex = IndexOf(segment.id);
            OnSegment(segment, localSeconds);
        }

        protected override void HandleAction(string action, SensorEvent e)
        {
            if (string.IsNullOrEmpty(action)) return;
            var key = action + "|" + (e != null ? e.zoneId : "");
            if (!Debounce.TryPass(key, 0.1f, Time.time)) return;
            var cd = CooldownFor(action);
            if (cd <= 0f) cd = CooldownForAction(action);
            if (!Cooldown.TryPass(key, cd, Time.time))
            {
                var now = Time.time;
                float lastWarn;
                if (!_cooldownWarnAt.TryGetValue(key, out lastWarn) || now - lastWarn > 5f)
                {
                    _cooldownWarnAt[key] = now;
                    Log("冷却中 " + action + " " + cd + "s");
                }
                return;
            }
            PlayCue(action);
            ModuleProbe.Record(Id, action);
            OnAction(action, e);
        }

        protected void PlayCue(string action)
        {
            if (AudioBus.Instance == null) return;
            var cueId = ResolveSfxId(Id, action);
            AudioBus.Instance.PlaySfxWithFallback(cueId, ProceduralAudio.Get(ProceduralAudio.CueFor(action)), 0.72f * Volume);
        }

        protected static string ResolveBgmId(string moduleId)
        {
            if (string.IsNullOrEmpty(moduleId)) return null;
            switch (moduleId)
            {
                case "D01": return "bgm_d01_seasons";
                case "D02": return "bgm_d02_flowers";
                case "D03": return "bgm_d03_moon";
                case "D04": return "bgm_d04_mountain";
                case "D05": return "bgm_d05_butterflies";
            }
            if (moduleId.StartsWith("A")) return "bgm_area_a";
            if (moduleId.StartsWith("B")) return "bgm_area_b";
            if (moduleId.StartsWith("C")) return "bgm_area_c";
            return null;
        }

        protected static string ResolveSfxId(string moduleId, string action)
        {
            var act = action ?? "";
            switch (moduleId)
            {
                case "A01":
                case "A03": return "sfx_a01_greet";
                case "A04": return "sfx_a04_ink_fade";
                case "B01":
                    if (act.Contains("dissolve")) return "sfx_b01_dissolve";
                    if (act.Contains("moon")) return "sfx_b01_moon_glide";
                    if (act.Contains("easter")) return "sfx_b01_easter_egg";
                    return "sfx_b01_water_drip";
                case "B02":
                    return act.Contains("clip") ? "sfx_b02_steam_chime" : "sfx_b02_hover_card";
                case "B03":
                    return act.Contains("enter") || act.Contains("exit") ? "sfx_b03_duel_gong" : "sfx_b03_stone_chisel";
                case "B04": return "sfx_b04_poetry_drop";
                case "C01":
                    return act.Contains("combo") ? "sfx_c01_combo_fanfare" : "sfx_c01_score_pop";
                case "C02":
                    if (act.Contains("river")) return "sfx_c02_river_splash";
                    if (act.Contains("rain")) return "sfx_c02_rain_chime";
                    return "sfx_c02_cloud_whoosh";
                case "C03": return "sfx_c03_lantern_launch";
                case "C04": return "sfx_c04_brush_scroll";
                case "C05": return "sfx_c05_seal_stamp";
                case "D01": return "sfx_d01_water_ripple";
                case "D02": return "sfx_d02_flower_burst";
                case "D03": return "sfx_d03_moon_shimmer";
                case "D04": return "sfx_d04_mountain_line";
                case "D05": return "sfx_d05_butterfly_chime";
                default: return null;
            }
        }

        public string CurrentStateName { get { return Machine != null ? Machine.State.ToString() : "-"; } }

        protected float CooldownForAction(string action)
        {
            if (Cfg == null || Cfg.interactions == null) return 0f;
            for (var i = 0; i < Cfg.interactions.Length; i++)
            {
                var it = Cfg.interactions[i];
                if (it != null && it.action == action) return it.cooldown;
            }
            return 0f;
        }

        int IndexOf(string segmentId)
        {
            if (Clock == null || Clock.Show == null || Clock.Show.segments == null) return -1;
            for (var i = 0; i < Clock.Show.segments.Length; i++)
                if (Clock.Show.segments[i].id == segmentId) return i;
            return -1;
        }

        protected Renderer AddLayer(string id, Color color, int order, float alpha = 1f, string artElementId = null)
        {
            if (Cfg == null || Cfg.surfaces == null || Cfg.surfaces.Length == 0) return null;
            var shader = ShaderLibrary.UnlitTextured();
            if (shader == null) shader = Shader.Find("Sprites/Default");

            // 优先从 ArtSlotRegistry 加载正式美术纹理，缺失时无缝回退程序化占位纹理。
            Texture2D tex = null;
            if (Art != null)
            {
                if (!string.IsNullOrEmpty(artElementId)) tex = Art.LoadTexture(artElementId);
                if (tex == null) tex = Art.LoadTexture(id);
            }
            var hasProductionArt = tex != null;
            var seed = Mathf.Abs((Id + "_" + id).GetHashCode()) % 9973;
            if (!hasProductionArt)
            {
                var pattern = ProceduralArt.PatternFor(Id, id);
                tex = ProceduralArt.Create(pattern, seed, color, order <= 1);
            }
            var tint = hasProductionArt ? Color.white : color;

            Renderer first = null;
            var surfaceCount = previewSingleSurface ? 1 : Cfg.surfaces.Length;
            for (var i = 0; i < surfaceCount; i++)
            {
                var surface = Cfg.surfaces[i];
                var canvas = ConfigDatabase.GetCanvas(surface.canvas);
                if (canvas == null) continue;
                var canvasRoot = GameObject.Find("Canvas_" + surface.canvas);
                var parent = canvasRoot != null ? canvasRoot.transform : transform;
                var mat = new Material(shader);
                mat.name = (hasProductionArt ? "ART_" : "PH_") + Id + "_" + id + "_" + surface.canvas;
                mat.color = new Color(tint.r, tint.g, tint.b, Mathf.Clamp01(alpha));
                mat.mainTexture = tex;
                var go = CanvasMapper.CreateQuad(parent, Id + "_" + id + "_" + surface.canvas, canvas, surface.rect, mat, surface.z + order);
                var motion = go.AddComponent<LayerMotion>();
                motion.Init(order <= 1 ? 0.004f : 0.009f, order <= 1 ? 0.006f : 0.012f, 0.10f + order * 0.03f);
                motion.phase = seed * 0.37f + i * 1.1f;
                var r = go.GetComponent<Renderer>();
                if (r == null) continue;
                Layers.Register(id, r);
                _baseColors[r] = tint;
                _basePositions[r] = go.transform.localPosition;
                _baseScales[r] = go.transform.localScale;
                r.enabled = alpha > 0.001f;
                if (first == null) first = r;
            }
            return first;
        }

        protected void SetLayer(string id, bool visible, float alpha = 1f)
        {
            if (Layers == null) return;
            var list = Layers.FindAll(id);
            for (var i = 0; i < list.Count; i++)
            {
                var s = list[i];
                if (s == null || s.renderer == null) continue;
                StopFade(s.renderer);
                s.renderer.enabled = visible;
                var c = _baseColors.ContainsKey(s.renderer) ? _baseColors[s.renderer] : Color.white;
                c.a = visible ? Mathf.Clamp01(alpha) : 0f;
                s.renderer.material.color = c;
            }
        }

        /// <summary>平滑交叉溶解图层透明度与显隐（用于 3s 段间溶解、1.2s 对局切换等正式演出）。</summary>
        protected void FadeLayer(string id, bool targetVisible, float targetAlpha, float duration)
        {
            if (Layers == null) return;
            if (duration <= 0.01f) { SetLayer(id, targetVisible, targetAlpha); return; }
            var list = Layers.FindAll(id);
            for (var i = 0; i < list.Count; i++)
            {
                var s = list[i];
                if (s == null || s.renderer == null) continue;
                StopFade(s.renderer);
                _fadeCoroutines[s.renderer] = StartCoroutine(FadeRoutine(s.renderer, targetVisible, Mathf.Clamp01(targetAlpha), duration));
            }
        }

        void StopFade(Renderer r)
        {
            Coroutine co;
            if (_fadeCoroutines.TryGetValue(r, out co) && co != null) StopCoroutine(co);
            _fadeCoroutines.Remove(r);
        }

        IEnumerator FadeRoutine(Renderer r, bool targetVisible, float targetAlpha, float duration)
        {
            if (r == null) yield break;
            var mat = r.material;
            var startColor = mat.color;
            var baseColor = _baseColors.ContainsKey(r) ? _baseColors[r] : Color.white;
            var fromAlpha = r.enabled ? startColor.a : 0f;
            var toAlpha = targetVisible ? targetAlpha : 0f;
            if (targetVisible) r.enabled = true;
            var t = 0f;
            while (t < duration)
            {
                if (r == null) yield break;
                t += Time.deltaTime;
                var k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / duration));
                var c = baseColor;
                c.a = Mathf.Lerp(fromAlpha, toAlpha, k);
                mat.color = c;
                yield return null;
            }
            if (r == null) yield break;
            var finalColor = baseColor;
            finalColor.a = toAlpha;
            mat.color = finalColor;
            r.enabled = targetVisible && toAlpha > 0.001f;
            _fadeCoroutines.Remove(r);
        }

        protected void SetLayerTint(string id, Color tint, float alpha = -1f)
        {
            if (Layers == null) return;
            var list = Layers.FindAll(id);
            for (var i = 0; i < list.Count; i++)
            {
                var s = list[i];
                if (s == null || s.renderer == null) continue;
                var curA = alpha >= 0f ? Mathf.Clamp01(alpha) : s.renderer.material.color.a;
                _baseColors[s.renderer] = new Color(tint.r, tint.g, tint.b, 1f);
                s.renderer.material.color = new Color(tint.r, tint.g, tint.b, curA);
            }
        }

        protected void SetLayerOffset(string id, Vector3 localOffset)
        {
            if (Layers == null) return;
            var list = Layers.FindAll(id);
            for (var i = 0; i < list.Count; i++)
            {
                var s = list[i];
                if (s == null || s.renderer == null) continue;
                Vector3 basePos;
                if (_basePositions.TryGetValue(s.renderer, out basePos))
                    s.renderer.transform.localPosition = basePos + localOffset;
            }
        }

        protected void SetLayerScale(string id, float uniformScale)
        {
            if (Layers == null) return;
            var list = Layers.FindAll(id);
            for (var i = 0; i < list.Count; i++)
            {
                var s = list[i];
                if (s == null || s.renderer == null) continue;
                Vector3 baseScale;
                if (_baseScales.TryGetValue(s.renderer, out baseScale))
                    s.renderer.transform.localScale = baseScale * Mathf.Max(0.01f, uniformScale);
            }
        }

        /// <summary>
        /// 在当前模块主画布上创建一个受 particlesMax 严格约束的轻量粒子发射器。
        /// 超出画质档位粒子预算时自动裁剪，确保不超载。
        /// </summary>
        protected ParticleSystem CreateParticleEmitter(string name, int requestedMax, Color color, float size, float speed, float lifetime)
        {
            if (Cfg == null || Cfg.particlesMax <= 0 || Cfg.surfaces == null || Cfg.surfaces.Length == 0) return null;
            var remaining = Mathf.Max(0, Cfg.particlesMax - _allocatedParticles);
            if (remaining <= 0) return null;
            var cap = Mathf.Clamp(requestedMax, 1, remaining);
            _allocatedParticles += cap;

            var surface = Cfg.surfaces[0];
            var canvas = ConfigDatabase.GetCanvas(surface.canvas);
            if (canvas == null) return null;
            var canvasRoot = GameObject.Find("Canvas_" + surface.canvas);
            var parent = canvasRoot != null ? canvasRoot.transform : transform;

            var go = new GameObject(Id + "_PS_" + name);
            go.transform.SetParent(parent, false);
            var center = CanvasMapper.LocalCenter(canvas, surface.rect);
            go.transform.localPosition = new Vector3(center.x, center.y, -(surface.z + 8) * 0.002f);

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.maxParticles = cap;
            main.startColor = color;
            main.startSize = size;
            main.startSpeed = speed;
            main.startLifetime = lifetime;
            main.simulationSpace = ParticleSystemSimulationSpace.Local;
            main.playOnAwake = false;

            var emission = ps.emission;
            emission.rateOverTime = 0f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(surface.rect.w * CanvasMapper.MmToMeter, surface.rect.h * CanvasMapper.MmToMeter, 0.02f);

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                var shader = ShaderLibrary.UnlitTextured() ?? Shader.Find("Sprites/Default");
                if (shader != null)
                {
                    var mat = new Material(shader);
                    mat.color = color;
                    renderer.material = mat;
                }
            }

            _particles.Add(ps);
            return ps;
        }

        protected void Pulse(string id, float duration = 0.6f)
        {
            if (Layers == null) return;
            var list = Layers.FindAll(id);
            for (var i = 0; i < list.Count; i++)
                if (list[i] != null && list[i].renderer != null)
                    StartCoroutine(PulseRoutine(list[i].renderer, duration));
        }

        IEnumerator PulseRoutine(Renderer renderer, float duration)
        {
            if (renderer == null) yield break;
            var baseColor = _baseColors.ContainsKey(renderer) ? _baseColors[renderer] : Color.white;
            var t = 0f;
            while (t < duration)
            {
                if (renderer == null) yield break;
                t += Time.deltaTime;
                var k = Mathf.Clamp01(t / Mathf.Max(0.01f, duration));
                var a = 1f - Mathf.Abs(k * 2f - 1f);
                var c = baseColor;
                c.a = 0.35f + 0.65f * a;
                renderer.material.color = c;
                yield return null;
            }
            if (renderer != null) renderer.material.color = baseColor;
        }

        protected void SetState(ModuleState to)
        {
            if (Machine == null) return;
            if (!Machine.TryTransition(to)) Debug.LogWarning("[" + Id + "] 非法状态 " + Machine.State + "→" + to);
        }

        protected void Publish(string action, object payload = null)
        {
            VenueBus.Publish((Id ?? "module").ToLowerInvariant() + ".action", Id, new ModuleAction(action, payload));
        }

        protected void ReportHealth(string status, string note = null)
        {
            HealthRegistry.Report(new ModuleHealth
            {
                moduleId = Id,
                status = status,
                state = Machine != null ? Machine.State.ToString() : "Uninitialized",
                fps = 1f / Mathf.Max(0.0001f, Time.smoothDeltaTime),
                frameMs = Time.smoothDeltaTime * 1000f,
                note = note
            });
        }

        void OnMachineChanged(ModuleState from, ModuleState to)
        {
            OnStateChanged(from, to);
            ReportHealth("模拟通过");
            VenueBus.Publish("module.state", Id, new ModuleStateEvent(Id, from.ToString(), to.ToString()));
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            if (Machine != null) Machine.Changed -= OnMachineChanged;
            _fadeCoroutines.Clear();
            _particles.Clear();
        }
    }

    public class ModuleAction
    {
        public string moduleId;
        public string action;
        public object payload;
        public long atUnixMs;
        public ModuleAction(string action, object payload)
        {
            this.action = action;
            this.payload = payload;
            atUnixMs = DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond;
        }
    }

    public class ModuleStateEvent
    {
        public string moduleId;
        public string from;
        public string to;
        public ModuleStateEvent(string id, string f, string t) { moduleId = id; from = f; to = t; }
    }
}
