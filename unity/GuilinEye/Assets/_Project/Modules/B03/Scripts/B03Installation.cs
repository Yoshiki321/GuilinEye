using System.Collections.Generic;
using UnityEngine;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.B03
{
    /// <summary>
    /// B-03 摩崖石刻·笔墨官司（正式版）：
    /// - 待机 294s（3×90+3×8）；对局 127s（转场/选字/书写 90s/结算/结局/回落）；严格 1.2s 进出溶解
    /// - 东墙 1200—5000 独占，不覆盖北端 0—1200 B02 转角；对局中记录朝阳（朱砂）与水月（石青）两队书写分与题名石累计
    /// </summary>
    public sealed class B03Installation : ModuleKit
    {
        bool _dueling;
        float _duelEnd;
        double _standbySeconds;
        string _team;
        int _scoreA;
        int _scoreB;
        int _titleChars;
        readonly Dictionary<string, float> _holdStart = new Dictionary<string, float>();
        readonly Dictionary<string, float> _lastPoint = new Dictionary<string, float>();
        readonly HashSet<string> _triggered = new HashSet<string>();
        ParticleSystem _inkPs;

        protected override void BuildModule()
        {
            AddLayer("石刻", new Color(0.48f, 0.44f, 0.36f), 1, 0.90f, "B03-01");
            AddLayer("对局", new Color(0.88f, 0.56f, 0.34f), 2, 0.0f, "B03-02");
            AddLayer("题名", new Color(0.94f, 0.86f, 0.66f), 3, 0.14f, "B03-03");
            if (Marker != null) Marker.Set(VenueStatus.Simulated);

            // 粒子预算 2200 <= particlesMax(3000)
            _inkPs = CreateParticleEmitter("CalligraphyInk", 2200, new Color(0.92f, 0.42f, 0.30f, 0.75f), 0.045f, 0.20f, 2.0f);
            Debug.Log("[B03] 题名石 4450—4850；R2 覆盖至 4800，4800—4850 标现场待验证");
        }

        protected override void OnSegment(SegmentConfig segment, float local)
        {
            if (segment == null) return;
            if (!_dueling)
            {
                var isRubbing = segment.id.Contains("拓本");
                FadeLayer("石刻", true, isRubbing ? 0.96f : 0.86f, 1.2f);
                return;
            }

            if (segment.id == "结算" || segment.id == "结局")
            {
                var winner = _scoreA == _scoreB ? "平局" : (_scoreA > _scoreB ? "朝阳（朱砂）" : "水月（石青）");
                Publish("duel.result", winner + " " + _scoreA + ":" + _scoreB);
                Log("对局" + segment.id + "：朝阳 " + _scoreA + " vs 水月 " + _scoreB + "，胜方=" + winner);
            }
            else if (segment.id == "回落")
            {
                ExitDuel();
            }
        }

        protected override void OnSensorLeave(InteractionConfig it, SensorEvent e)
        {
            if (e == null || it == null) return;
            var tid = string.IsNullOrEmpty(e.trackingId) ? "" : e.trackingId;
            var zone = string.IsNullOrEmpty(it.zone) ? e.zoneId : it.zone;
            var key = zone + "|" + tid;
            _holdStart.Remove(key);
            _lastPoint.Remove(key);
            _triggered.Remove(key);
        }

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            if (e == null || it == null) return;
            var tid = string.IsNullOrEmpty(e.trackingId) ? "" : e.trackingId;
            var zone = string.IsNullOrEmpty(it.zone) ? e.zoneId : it.zone;
            var key = zone + "|" + tid;
            if (e.type != "point") return;
            if (it.hold <= 0f) { base.HandleSensor(it, e); return; }
            float last;
            if (_lastPoint.TryGetValue(key, out last) && Time.time - last > 0.45f)
            {
                _holdStart.Remove(key);
                _triggered.Remove(key);
            }
            _lastPoint[key] = Time.time;
            if (_triggered.Contains(key)) return;
            float start;
            if (!_holdStart.TryGetValue(key, out start)) { _holdStart[key] = Time.time; return; }
            if (Time.time - start < it.hold) return;
            _holdStart.Remove(key);
            _triggered.Add(key);
            HandleAction(it.action, e);
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            switch (action)
            {
                case "duel.teamA":
                    _team = "朝阳（朱砂）";
                    if (!_dueling) EnterDuel();
                    else RecordStroke(true);
                    break;
                case "duel.teamB":
                    _team = "水月（石青）";
                    if (!_dueling) EnterDuel();
                    else RecordStroke(false);
                    break;
                case "enterDuel":
                    EnterDuel();
                    break;
                case "titleStone":
                    _titleChars++;
                    Pulse("题名", 0.9f);
                    Publish("titleStone", _titleChars);
                    Log("T7 长按 1.5s：题名石逐字累积 #" + _titleChars + (_dueling ? "（对局中）" : "（需先开局）"));
                    break;
            }
        }

        void RecordStroke(bool isTeamA)
        {
            if (isTeamA) _scoreA++;
            else _scoreB++;
            if (_inkPs != null)
            {
                var main = _inkPs.main;
                main.startColor = isTeamA ? new Color(0.92f, 0.34f, 0.26f, 0.8f) : new Color(0.28f, 0.56f, 0.72f, 0.8f);
                _inkPs.Emit(24);
            }
            Pulse("对局", 0.35f);
        }

        void EnterDuel()
        {
            if (_dueling) return;
            _dueling = true;
            _scoreA = 0;
            _scoreB = 0;
            _standbySeconds = Clock.ShowSeconds;
            Clock.Configure(ConfigDatabase.GetShow("B03-DUEL"), 0);
            _duelEnd = Time.time + 127f;
            FadeLayer("石刻", true, 0.35f, 1.2f);
            FadeLayer("对局", true, 0.92f, 1.2f);
            if (Marker != null) Marker.Set(VenueStatus.FieldPending);
            Publish("duel.start", _team ?? "单人/范成大");
            Log("开局，1.2s 石刻文字淡出、肌理保留；队伍 " + (_team ?? "单人/范成大"));
        }

        void ExitDuel()
        {
            if (!_dueling) return;
            _dueling = false;
            Clock.Configure(ConfigDatabase.GetShow("B03-STANDBY"), _standbySeconds);
            FadeLayer("石刻", true, 0.90f, 1.2f);
            FadeLayer("对局", false, 0.0f, 1.2f);
            if (Marker != null) Marker.Set(VenueStatus.Simulated);
            Publish("duel.end", _scoreA + ":" + _scoreB);
            Log("对局结束，1.2s 复原，接当前幕下一相位（终盘 " + _scoreA + ":" + _scoreB + "）");
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            if (!_dueling) return;
            if (Time.time >= _duelEnd) ExitDuel();
        }
    }
}
