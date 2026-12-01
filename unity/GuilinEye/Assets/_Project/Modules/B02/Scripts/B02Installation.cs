using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.B02
{
    /// <summary>
    /// B-02 非遗·江岸市井（正式版）：
    /// - 240s 六段长卷平滑氛围过渡；T4 五热点悬停 0.8s 弹出对应名称牌（6s 自动收为小标）；
    /// - 同点位二次悬停进入 10s 动作特写演出（播毕 0.8s 平滑回落长卷），北墙 5800—8000 与东墙 0—1200 转角协同。
    /// </summary>
    public sealed class B02Installation : ModuleKit
    {
        struct HotspotInfo
        {
            public string title;
            public Color tint;
            public float clipSec;
        }

        static readonly Dictionary<string, HotspotInfo> Hotspots = new Dictionary<string, HotspotInfo>
        {
            { "b02.hotspot.mifen",    new HotspotInfo { title = "桂林米粉",   tint = new Color(0.98f, 0.85f, 0.54f), clipSec = 10f } },
            { "b02.hotspot.guiju",    new HotspotInfo { title = "桂剧/彩调",  tint = new Color(0.94f, 0.56f, 0.44f), clipSec = 12f } },
            { "b02.hotspot.tuanshan", new HotspotInfo { title = "桂林团扇",   tint = new Color(0.76f, 0.88f, 0.72f), clipSec = 10f } },
            { "b02.hotspot.youcha",   new HotspotInfo { title = "油茶",       tint = new Color(0.86f, 0.72f, 0.42f), clipSec = 12f } },
            { "b02.hotspot.tianqin",  new HotspotInfo { title = "天琴",       tint = new Color(0.72f, 0.82f, 0.94f), clipSec = 12f } }
        };

        readonly Dictionary<string, int> _hoverCount = new Dictionary<string, int>();
        readonly Dictionary<string, float> _hoverStart = new Dictionary<string, float>();
        readonly Dictionary<string, float> _lastPoint = new Dictionary<string, float>();
        readonly HashSet<string> _triggered = new HashSet<string>();

        float _cardHideAt = -1f;
        float _cardHold = 6f;
        float _clipEndAt = -1f;
        string _activeHotspot = "";
        ParticleSystem _ambientPs;

        protected override void BuildModule()
        {
            AddLayer("长卷", new Color(0.42f, 0.38f, 0.26f), 1, 0.90f, "B02-01");
            AddLayer("特写", new Color(0.92f, 0.78f, 0.56f), 2, 0.0f, "B02-02");
            AddLayer("名称牌", new Color(0.96f, 0.83f, 0.52f), 3, 0.15f, "B02-03");

            // 粒子预算 700 <= particlesMax(900)
            _ambientPs = CreateParticleEmitter("MarketGlow", 700, new Color(1.0f, 0.90f, 0.65f, 0.55f), 0.035f, 0.10f, 3.2f);
            if (_ambientPs != null)
            {
                var em = _ambientPs.emission;
                em.rateOverTime = 12f;
                _ambientPs.Play();
            }
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment == null) return;
            FadeLayer("长卷", true, 0.78f + 0.06f * (SegmentIndex % 4), 1.5f);
            Log("非遗段：" + segment.id);
        }

        protected override void OnSensorLeave(InteractionConfig it, SensorEvent e)
        {
            if (e == null || it == null || it.type != "hotspot") return;
            var zone = string.IsNullOrEmpty(e.zoneId) ? it.zone : e.zoneId;
            var tid = string.IsNullOrEmpty(e.trackingId) ? "" : e.trackingId;
            var key = zone + "|" + tid;
            _hoverStart.Remove(key);
            _lastPoint.Remove(key);
            _triggered.Remove(key);
        }

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            if (e == null || it == null) return;
            if (it.type != "hotspot") return;
            var zone = string.IsNullOrEmpty(e.zoneId) ? it.zone : e.zoneId;
            var tid = string.IsNullOrEmpty(e.trackingId) ? "" : e.trackingId;
            var key = zone + "|" + tid;
            var action = ActionForZone(zone);
            if (e.type != "point") return;
            if (string.IsNullOrEmpty(action)) return;

            var hold = it.hover > 0f ? it.hover : (it.hold > 0f ? it.hold : 0.8f);
            _cardHold = it.cardHold > 0f ? it.cardHold : 6f;
            float last;
            if (_lastPoint.TryGetValue(key, out last) && Time.time - last > 0.45f)
            {
                _hoverStart.Remove(key);
                _triggered.Remove(key);
            }
            _lastPoint[key] = Time.time;
            if (_triggered.Contains(key)) return;
            float start;
            if (!_hoverStart.TryGetValue(key, out start)) { _hoverStart[key] = Time.time; return; }
            if (Time.time - start < hold) return;
            _hoverStart.Remove(key);
            _triggered.Add(key);
            HandleAction(action, e);
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            if (_cardHideAt > 0f && Time.time >= _cardHideAt)
            {
                _cardHideAt = -1f;
                FadeLayer("名称牌", true, 0.16f, 0.6f);
                Log("名称牌停留 " + _cardHold + "s 后收为小标");
            }

            if (_clipEndAt > 0f && Time.time >= _clipEndAt)
            {
                _clipEndAt = -1f;
                FadeLayer("特写", false, 0.0f, 0.8f);
                FadeLayer("长卷", true, 0.90f, 0.8f);
                Log("非遗特写播毕，回落长卷：" + _activeHotspot);
            }
        }

        static string ActionForZone(string zone)
        {
            switch (zone)
            {
                case "T4-MIFEN": return "b02.hotspot.mifen";
                case "T4-GUIJU": return "b02.hotspot.guiju";
                case "T4-TUANSHAN": return "b02.hotspot.tuanshan";
                case "T4-YOUCHA": return "b02.hotspot.youcha";
                case "T4-TIANQIN": return "b02.hotspot.tianqin";
                default: return null;
            }
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            HotspotInfo info;
            if (!Hotspots.TryGetValue(action, out info)) return;

            int n;
            _hoverCount.TryGetValue(action, out n);
            _hoverCount[action] = ++n;
            _activeHotspot = info.title;

            if (n % 2 == 1)
            {
                SetLayerTint("名称牌", info.tint);
                FadeLayer("名称牌", true, 0.98f, 0.35f);
                _cardHideAt = Time.time + _cardHold;
                Publish("hotspot.card", info.title);
                Log("弹出名称牌：" + info.title + "（列入年份/级别/一句简介），停 " + _cardHold + "s 收为小标");
            }
            else
            {
                SetLayerTint("特写", info.tint);
                FadeLayer("长卷", true, 0.45f, 0.5f);
                FadeLayer("特写", true, 0.95f, 0.5f);
                _clipEndAt = Time.time + info.clipSec;
                if (_ambientPs != null) _ambientPs.Emit(40);
                Publish("hotspot.clip", info.title);
                Log("同点位再次悬停：" + info.title + " 播 " + info.clipSec + "s 动作特写，播毕回落长卷");
            }
        }
    }
}
