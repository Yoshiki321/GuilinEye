using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;
using GuilinEye.Core;
using GuilinEye.Hardware;

namespace GuilinEye.Modules.B03
{
    /// <summary>B-03 石刻·官司（业主定版 2026-12-19）：待机三幕各 90s，第 30s 起显字三级
    /// （凿痕阴影→填墨→金边，凿石声 3 下 + 落墨磬），幕末拉远回落。手贴书写区 3s 进局，
    /// 4s 切换；单人倒计时 10s 无人加入则范成大（NPC 三档随机）上场；双人各选本队 6 件石刻
    /// 题眼字，每局 90s 各写 5 字三局两胜：同字双钩 +10、异字篆>隶>行压制 +5、未完成半字 0 分。
    /// 胜方题眼字落题名石累积，累计每满 50 局生成《观众题名拓片》推送 venue-api；终局合成"水月"
    /// + 金粉 +「名字争了 800 年，月还是那个月」，1.2s 回石刻。书写识别只认落点+手势方向
    /// （八方向映射字形），不还原笔迹（雷达精度口径）。</summary>
    public sealed class B03Installation : ModuleKit
    {
        enum Phase { Standby, Transition, JoinWait, Pick, Write, RoundEnd, Finale }

        sealed class Inscription
        {
            public string Code, Name, Era;
            public char Eye;
            public int WeightClass; // 1 行 2 隶 3 篆（轻→重）
            public string Script;
        }
        static readonly Inscription[][] TeamPicks =
        {
            new[]
            {
                new Inscription { Code = "A1", Name = "张孝祥《朝阳亭诗并序》", Era = "1166", Eye = '朝', WeightClass = 1, Script = "行楷" },
                new Inscription { Code = "A2", Name = "陆游诗稿手札", Era = "南宋", Eye = '山', WeightClass = 1, Script = "行书" },
                new Inscription { Code = "A3", Name = "《皇清中兴圣德颂碑》", Era = "清", Eye = '颂', WeightClass = 2, Script = "楷书" },
                new Inscription { Code = "A4", Name = "宋人纪游题名（一）", Era = "宋", Eye = '游', WeightClass = 2, Script = "楷书" },
                new Inscription { Code = "A5", Name = "明人题诗（一）", Era = "明", Eye = '桂', WeightClass = 1, Script = "行书" },
                new Inscription { Code = "A6", Name = "清人题记", Era = "清", Eye = '江', WeightClass = 2, Script = "楷书" }
            },
            new[]
            {
                new Inscription { Code = "B1", Name = "范成大《复水月洞铭》", Era = "1173", Eye = '月', WeightClass = 2, Script = "隶楷" },
                new Inscription { Code = "B2", Name = "蓟北处士《水月洞》诗", Era = "宋", Eye = '水', WeightClass = 1, Script = "行书" },
                new Inscription { Code = "B3", Name = "宋人纪游题名（二）", Era = "宋", Eye = '记', WeightClass = 2, Script = "楷书" },
                new Inscription { Code = "B4", Name = "元人题记", Era = "元", Eye = '元', WeightClass = 2, Script = "楷书" },
                new Inscription { Code = "B5", Name = "明人题诗（二）", Era = "明", Eye = '洞', WeightClass = 1, Script = "行草" },
                new Inscription { Code = "B6", Name = "民国题刻", Era = "民国", Eye = '望', WeightClass = 2, Script = "楷书" }
            }
        };

        const float CenterX = 3.1f;
        const float WriteY0 = 2.35f, WriteLaneDy = 0.34f;

        Phase _phase = Phase.Standby;
        float _phaseEndAt;
        double _standbySeconds;
        bool _teamA, _teamB, _npcActive;
        int _npcTier;
        float _npcNextAt;
        Inscription _pickA, _pickB;
        int _roundNo, _winsA, _winsB, _scoreA, _scoreB, _writtenA, _writtenB;

        sealed class CharBlock
        {
            public TextMesh Tm;
            public int Team, Lane, WeightClass;
            public char Ch;
            public bool Half, Alive, Scored;
            public float Speed;
        }
        readonly List<CharBlock> _blocks = new List<CharBlock>();
        sealed class Gesture
        {
            public float StartX, StartY, LastX, LastY, LastT, PathLen;
            public bool Active;
        }
        readonly Gesture _gestA = new Gesture(), _gestB = new Gesture();

        readonly Dictionary<string, float> _holdStart = new Dictionary<string, float>();
        readonly Dictionary<string, float> _lastPoint = new Dictionary<string, float>();
        readonly HashSet<string> _triggered = new HashSet<string>();

        Material _wallMat, _duelMat;
        Renderer _titleR;
        GameObject _dividerGo;
        TextMesh _guideL, _guideR, _countText, _titleText, _roundText, _finaleText, _rubCard;
        GameObject _npcGo, _finaleGo, _rubGo;
        TextMesh _finalShui, _finalYue;
        readonly List<TextMesh> _pickLabels = new List<TextMesh>();
        readonly List<char> _titleChars = new List<char>();

        // 待机三幕文字（每幕：凿痕影/墨字/金边三层竖排字）
        sealed class ActText
        {
            public GameObject Root;
            public TextMesh[] Shadow, Ink, Gold;
            public TextMesh Sub;
            public SpriteRenderer Glow;
            public int LastStage = -1;
        }
        readonly Dictionary<string, ActText> _acts = new Dictionary<string, ActText>();
        readonly List<(TextMesh Tm, float A)> _fadeTargets = new List<(TextMesh, float)>();
        GameObject _fadeRoot;
        SpriteRenderer _fadeGlow;
        float _fadeGlowA;
        SpriteRenderer _boat;

        protected override void BuildModule()
        {
            var wallR = AddLayer("石刻", new Color(0.48f, 0.44f, 0.36f), 1, 0.9f);
            var duelR = AddLayer("对局", new Color(0.88f, 0.56f, 0.34f), 2, 0.0f);
            var titleR = AddLayer("题名", new Color(0.94f, 0.86f, 0.66f), 3, 0.12f);
            _titleR = titleR;
            if (wallR != null) { _wallMat = wallR.material; _wallMat.mainTexture = MakeWallTexture(false); _wallMat.color = Color.white; }
            if (duelR != null) { _duelMat = duelR.material; _duelMat.mainTexture = MakeWallTexture(true); _duelMat.color = new Color(1f, 1f, 1f, 0f); }
            BuildActTexts();
            BuildDuelProps();
            if (Marker != null) Marker.Set(VenueStatus.Simulated);
            Debug.Log("[B03] 题名石 4450—4850；R2 覆盖至 4800，4800—4850 标现场待验证");
        }

        // ---------- 待机文字与道具构建 ----------

        TextMesh MakeText(string text, float x, float y, float z, float charSize, Color col, int order, float fontSize = 96f)
        {
            var go = new GameObject("B03Text");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(x, y, z);
            var tm = go.AddComponent<TextMesh>();
            tm.text = text;
            tm.fontSize = (int)fontSize;
            tm.characterSize = charSize;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = col;
            go.GetComponent<Renderer>().sortingOrder = order;
            return tm;
        }

        void BuildActTexts()
        {
            BuildAct("洞名", "水月洞", new[] { "原称水月", "张孝祥改朝阳 · 一一六六", "范成大复名 · 一一七三" });
            BuildAct("诗与月", "水底有明月水上明月浮", new[] { "蓟北处士《水月洞》" });
            BuildAct("陆游", "人未至诗先到", new[] { "陆游诗稿手札（原文待核）" });
            // 陆游幕小舟剪影（底部缓移）
            var boatTex = MakeBoatTexture();
            var bGo = new GameObject("B03Boat");
            bGo.transform.SetParent(transform, false);
            bGo.transform.localPosition = new Vector3(1.6f, 0.55f, 0.05f);
            bGo.transform.localScale = new Vector3(0.16f, 0.16f, 1f);
            _boat = bGo.AddComponent<SpriteRenderer>();
            _boat.sprite = Sprite.Create(boatTex, new Rect(0, 0, 256, 128), new Vector2(0.5f, 0.5f), 100f);
            _boat.sortingOrder = 40;
            _boat.enabled = false;
        }

        void BuildAct(string segId, string main, string[] subs)
        {
            var root = new GameObject("Act_" + segId);
            root.transform.SetParent(transform, false);
            root.transform.localPosition = new Vector3(2.05f, 1.55f, 0.03f);
            var act = new ActText { Root = root };
            var chars = main.ToCharArray();
            act.Shadow = new TextMesh[chars.Length];
            act.Ink = new TextMesh[chars.Length];
            act.Gold = new TextMesh[chars.Length];
            var topY = 1.05f;
            for (int i = 0; i < chars.Length; i++)
            {
                var y = topY - i * 0.34f;
                act.Shadow[i] = MakeText(chars[i].ToString(), 0.02f, y - 0.018f, 0f, 0.055f, new Color(0.05f, 0.05f, 0.05f, 0f), 31);
                act.Gold[i] = MakeText(chars[i].ToString(), 0f, y, 0.001f, 0.058f, new Color(0.85f, 0.68f, 0.25f, 0f), 32);
                act.Ink[i] = MakeText(chars[i].ToString(), 0f, y, 0.002f, 0.055f, new Color(0.08f, 0.08f, 0.08f, 0f), 33);
                foreach (var tm in new[] { act.Shadow[i], act.Ink[i], act.Gold[i] })
                    tm.transform.SetParent(root.transform, false);
            }
            var subText = string.Join("\n", subs);
            act.Sub = MakeText(subText, 0.62f, 0.55f, 0.001f, 0.020f, new Color(0.10f, 0.10f, 0.10f, 0f), 32);
            act.Sub.transform.SetParent(root.transform, false);
            act.Sub.lineSpacing = 1.3f;
            if (segId == "诗与月")
            {
                var gGo = new GameObject("MoonGlow");
                gGo.transform.SetParent(root.transform, false);
                gGo.transform.localPosition = new Vector3(0.45f, 0.35f, -0.01f);
                gGo.transform.localScale = new Vector3(0.85f, 0.85f, 1f);
                act.Glow = gGo.AddComponent<SpriteRenderer>();
                act.Glow.sprite = Sprite.Create(MakeDiscTexture(), new Rect(0, 0, 256, 256), new Vector2(0.5f, 0.5f), 100f);
                act.Glow.color = new Color(0.9f, 0.95f, 0.95f, 0f);
                act.Glow.sortingOrder = 30;
            }
            root.SetActive(false);
            _acts[segId] = act;
        }

        void BuildDuelProps()
        {
            // 意向化分界线
            _dividerGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _dividerGo.name = "B03Divider";
            _dividerGo.transform.SetParent(transform, false);
            _dividerGo.transform.localPosition = new Vector3(CenterX, 1.55f, 0.045f);
            _dividerGo.transform.localScale = new Vector3(0.035f, 2.9f, 1f);
            var dcol = _dividerGo.GetComponent<Collider>();
            if (dcol != null) Destroy(dcol);
            var dmat = new Material(Shader.Find("Sprites/Default")) { color = new Color(0.95f, 0.93f, 0.85f, 0f) };
            _dividerGo.GetComponent<Renderer>().sharedMaterial = dmat;
            _dividerGo.SetActive(false);

            _guideL = MakeText("手贴墙面 · 笔墨官司", 1.65f, 2.78f, 0.04f, 0.020f, new Color(0.95f, 0.93f, 0.85f, 0.5f), 34);
            _guideR = MakeText("手贴墙面 · 笔墨官司", 4.55f, 2.78f, 0.04f, 0.020f, new Color(0.95f, 0.93f, 0.85f, 0.5f), 34);
            _countText = MakeText("", CenterX, 2.62f, 0.05f, 0.030f, new Color(0.98f, 0.92f, 0.75f, 0.95f), 66);
            _countText.gameObject.SetActive(false);
            _roundText = MakeText("", CenterX, 2.78f, 0.05f, 0.022f, new Color(0.95f, 0.93f, 0.85f, 0.9f), 66);
            _roundText.gameObject.SetActive(false);
            _titleText = MakeText("", 4.65f, 0.42f, 0.045f, 0.030f, new Color(0.20f, 0.17f, 0.12f, 0.95f), 36);
            _titleText.alignment = TextAlignment.Center;

            // 范成大虚影（NPC）：半透明古人剪影，位于对侧半幅
            _npcGo = new GameObject("FanChengda");
            _npcGo.transform.SetParent(transform, false);
            _npcGo.transform.localPosition = new Vector3(3.85f, 1.35f, 0.05f);
            _npcGo.transform.localScale = new Vector3(0.29f, 0.29f, 1f);
            var nsr = _npcGo.AddComponent<SpriteRenderer>();
            nsr.sprite = Sprite.Create(MakeFigureTexture(), new Rect(0, 0, 256, 512), new Vector2(0.5f, 0.5f), 100f);
            nsr.color = new Color(0.72f, 0.84f, 0.95f, 0.5f);
            nsr.sortingOrder = 35;
            _npcGo.SetActive(false);

            // 选字标签（每队 6 格，2 行 x 3 列）
            for (int team = 0; team < 2; team++)
            {
                for (int i = 0; i < 6; i++)
                {
                    var ins = TeamPicks[team][i];
                    var cx = team == 0 ? 2.05f + (i % 3) * 0.42f : 3.55f + (i % 3) * 0.42f;
                    var cy = i < 3 ? 2.05f : 1.62f;
                    var lab = MakeText(ins.Eye.ToString(), cx, cy, 0.05f, 0.045f, new Color(0.85f, 0.85f, 0.82f, 0.9f), 64);
                    lab.gameObject.name = "Pick_" + ins.Code;
                    lab.gameObject.SetActive(false);
                    _pickLabels.Add(lab);
                }
            }

            // 终局：水月双字 + 文案
            _finaleGo = new GameObject("B03Finale");
            _finaleGo.transform.SetParent(transform, false);
            _finalShui = MakeText("水", CenterX - 0.45f, 1.75f, 0.06f, 0.11f, new Color(0.92f, 0.78f, 0.35f, 1f), 70);
            _finalYue = MakeText("月", CenterX + 0.45f, 1.75f, 0.06f, 0.11f, new Color(0.92f, 0.78f, 0.35f, 1f), 70);
            _finaleText = MakeText("名字争了 800 年，月还是那个月", CenterX, 1.15f, 0.06f, 0.030f, new Color(0.97f, 0.93f, 0.82f, 1f), 70);
            foreach (var tm in new[] { _finalShui, _finalYue, _finaleText }) tm.transform.SetParent(_finaleGo.transform, false);
            _finaleGo.SetActive(false);

            // 拓片卡（每满 50 局生成）
            _rubGo = new GameObject("B03Rubbing");
            _rubGo.transform.SetParent(transform, false);
            _rubGo.transform.localPosition = new Vector3(CenterX, 1.55f, 0.06f);
            _rubCard = MakeText("", 0f, 0f, 0.01f, 0.022f, new Color(0.16f, 0.14f, 0.10f, 1f), 72);
            _rubCard.transform.SetParent(_rubGo.transform, false);
            _rubGo.SetActive(false);
        }

        // ---------- 交互与状态机 ----------

        protected override void HandleSensor(InteractionConfig it, SensorEvent e)
        {
            if (e == null || it == null) return;
            var tid = string.IsNullOrEmpty(e.trackingId) ? "" : e.trackingId;
            var zone = string.IsNullOrEmpty(it.zone) ? e.zoneId : it.zone;
            var key = zone + "|" + tid;
            if (e.type != "point") return;

            // 对局内点事件优先走本模块状态机（选字/书写/到场计数）
            if (_phase != Phase.Standby)
            {
                HandleDuelPoint(zone, e);
                return;
            }
            // hold 判定（T5/T6 配置 hold=3s 手贴进局；T7 长按题名石沿用原逻辑）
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

        protected override void OnSensorLeave(InteractionConfig it, SensorEvent e)
        {
            if (e == null) return;
            var zone = string.IsNullOrEmpty(e.zoneId) ? (it != null ? it.zone : "") : e.zoneId;
            if (string.IsNullOrEmpty(zone)) return;
            var key = zone + "|" + (string.IsNullOrEmpty(e.trackingId) ? "" : e.trackingId);
            _holdStart.Remove(key);
            _lastPoint.Remove(key);
            _triggered.Remove(key);
            // 书写手势离合 = 一字落定
            if (_phase == Phase.Write && e.hasPosition) FinalizeGesture(e);
        }

        protected override void OnAction(string action, SensorEvent e)
        {
            switch (action)
            {
                case "duel.teamA": _teamA = true; EnterDuel(); break;
                case "duel.teamB": _teamB = true; EnterDuel(); break;
                case "enterDuel": EnterDuel(); break;
                case "titleStone":
                    Pulse("题名");
                    Log("T7 长按 1.5s：题名石已累积 " + _titleChars.Count + " 字" + (_phase != Phase.Standby ? "（对局中）" : ""));
                    break;
            }
        }

        void EnterDuel()
        {
            if (_phase != Phase.Standby) return;
            // 记录当前幕文字透明度基准，供 4s 切换期淡出
            _fadeTargets.Clear();
            _fadeGlow = null;
            _fadeRoot = null;
            if (Clock.Current != null && _acts.TryGetValue(Clock.Current.id, out var curAct))
            {
                _fadeRoot = curAct.Root;
                foreach (var t in curAct.Shadow) _fadeTargets.Add((t, t.color.a));
                foreach (var t in curAct.Ink) _fadeTargets.Add((t, t.color.a));
                foreach (var t in curAct.Gold) _fadeTargets.Add((t, t.color.a));
                if (curAct.Sub != null) _fadeTargets.Add((curAct.Sub, curAct.Sub.color.a));
                _fadeGlow = curAct.Glow;
                _fadeGlowA = curAct.Glow != null ? curAct.Glow.color.a : 0f;
            }
            _standbySeconds = Clock.ShowSeconds;
            Clock.Configure(ConfigDatabase.GetShow("B03-DUEL"), 0);
            _winsA = 0; _winsB = 0; _roundNo = 0;
            _phase = Phase.Transition;
            _phaseEndAt = Time.time + 4f;
            _dividerGo.SetActive(true);
            if (Marker != null) Marker.Set(VenueStatus.FieldPending);
            Log("开局：4s 切入笔墨官司（文字淡出，石壁肌理保留）；已到场 朝阳=" + _teamA + " 水月=" + _teamB);
        }

        void HandleDuelPoint(string zone, SensorEvent e)
        {
            var team = zone == "T5" ? 0 : zone == "T6" ? 1 : -1;
            if (team < 0 || !e.hasPosition) return;
            var x = e.x * 0.001f;
            var y = e.y * 0.001f;
            if (_phase == Phase.Transition || _phase == Phase.JoinWait)
            {
                if (team == 0) _teamA = true; else _teamB = true;
                return;
            }
            if (_phase == Phase.Pick)
            {
                var idx = PickIndexFor(team, x, y);
                var ins = TeamPicks[team][idx];
                if (team == 0) _pickA = ins; else _pickB = ins;
                RefreshPickHighlights();
                Log("选字：" + (team == 0 ? "朝阳队" : "水月队") + " 选定 " + ins.Code + " 题眼「" + ins.Eye + "」(" + ins.Script + ")");
                if (_pickA != null && _pickB != null) StartWritePhase();
                return;
            }
            if (_phase == Phase.Write)
            {
                var g = team == 0 ? _gestA : _gestB;
                if (g.Active && Time.time - g.LastT > 0.8f) FinalizeGesture(e);
                if (!g.Active)
                {
                    g.Active = true;
                    g.StartX = x; g.StartY = y; g.PathLen = 0f;
                }
                else
                {
                    var dx = x - g.LastX; var dy = y - g.LastY;
                    g.PathLen += Mathf.Sqrt(dx * dx + dy * dy);
                }
                g.LastX = x; g.LastY = y; g.LastT = Time.time;
            }
        }

        int PickIndexFor(int team, float x, float y)
        {
            var x0 = team == 0 ? 1.8f : 3.2f;
            var col = Mathf.Clamp(Mathf.FloorToInt((x - x0) / 0.4f), 0, 2);
            var row = y > 1.5f ? 0 : 1;
            return row * 3 + col;
        }

        void RefreshPickHighlights()
        {
            for (int i = 0; i < _pickLabels.Count; i++)
            {
                var lab = _pickLabels[i];
                if (lab == null) continue;
                var team = i < 6 ? 0 : 1;
                var ins = TeamPicks[team][i % 6];
                var chosen = team == 0 ? _pickA : _pickB;
                lab.color = chosen == ins
                    ? new Color(0.98f, 0.82f, 0.35f, 1f)
                    : new Color(0.82f, 0.82f, 0.80f, 0.75f);
            }
        }

        void StartPickPhase()
        {
            _phase = Phase.Pick;
            _phaseEndAt = Time.time + 15f;
            _pickA = null; _pickB = null;
            if (_npcActive) _pickB = TeamPicks[1][0];
            foreach (var l in _pickLabels) if (l != null) l.gameObject.SetActive(true);
            RefreshPickHighlights();
            Clock.Seek(10f);
            Log("选字：每队从本队 6 件石刻中取 1 件题眼字，15s");
        }

        void StartWritePhase()
        {
            if (_pickA == null) _pickA = TeamPicks[0][0];
            if (_pickB == null) _pickB = TeamPicks[1][0];
            _phase = Phase.Write;
            _phaseEndAt = Time.time + 90f;
            _scoreA = 0; _scoreB = 0; _writtenA = 0; _writtenB = 0;
            _gestA.Active = false; _gestB.Active = false;
            foreach (var l in _pickLabels) if (l != null) l.gameObject.SetActive(false);
            foreach (var kv in _acts) kv.Value.Root.SetActive(false);
            Clock.Seek(25f);
            _npcNextAt = Time.time + NpcInterval();
            _roundText.gameObject.SetActive(true);
            _roundText.text = "第 " + (_roundNo + 1) + " 局 · 朝阳「" + _pickA.Eye + "」对 水月「" + _pickB.Eye + "」";
            Log("书写开始：90s，各写 5 字。朝阳题眼 " + _pickA.Eye + "(" + _pickA.Script + ")，水月题眼 " + _pickB.Eye + "(" + _pickB.Script + ")");
        }

        float NpcInterval()
        {
            var baseSec = _npcTier == 0 ? 17f : _npcTier == 1 ? 12f : 8f;
            return baseSec * UnityEngine.Random.Range(0.8f, 1.25f);
        }

        void FinalizeGesture(SensorEvent e)
        {
            var team = e != null && e.zoneId == "T6" ? 1 : 0;
            var g = team == 0 ? _gestA : _gestB;
            if (!g.Active) return;
            g.Active = false;
            if (_phase != Phase.Write) return;
            var written = team == 0 ? _writtenA : _writtenB;
            if (written >= 5) return;
            var dx = g.LastX - g.StartX;
            var dy = g.LastY - g.StartY;
            var half = g.PathLen < 0.25f;
            var ch = half ? '?' : CharForDirection(dx, dy);
            SpawnBlock(team, ch, half);
            if (!half) { if (team == 0) _writtenA++; else _writtenB++; }
            Log((team == 0 ? "朝阳" : "水月") + (half ? " 未写完，只出半字" : " 落字「" + ch + "」") + "（" + (team == 0 ? _writtenA : _writtenB) + "/5）");
            if (_writtenA >= 5 && _writtenB >= 5) EndWritePhase();
        }

        static char CharForDirection(float dx, float dy)
        {
            var ang = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
            if (ang < 0) ang += 360f;
            var dirs = new[] { '月', '日', '山', '雨', '水', '田', '川', '风' }; // E NE N NW W SW S SE
            var idx = Mathf.FloorToInt((ang + 22.5f) / 45f) % 8;
            return dirs[idx];
        }

        void SpawnBlock(int team, char ch, bool half)
        {
            var lane = team == 0 ? _writtenA : _writtenB;
            lane = Mathf.Clamp(lane, 0, 4);
            var pick = team == 0 ? _pickA : _pickB;
            var wc = pick != null ? pick.WeightClass : 1;
            var col = half ? new Color(0.75f, 0.75f, 0.75f, 0.45f)
                : team == 0 ? new Color(0.92f, 0.38f, 0.24f, 1f) : new Color(0.35f, 0.62f, 0.80f, 1f);
            var tm = MakeText(ch.ToString(), team == 0 ? 2.05f : 4.15f, WriteY0 - lane * WriteLaneDy, 0.05f, 0.055f, col, 68);
            var b = new CharBlock
            {
                Tm = tm, Team = team, Lane = lane, Ch = ch, Half = half, Alive = true,
                WeightClass = wc,
                Speed = half ? 0.25f : wc >= 3 ? 0.6f : wc == 2 ? 0.9f : 1.3f
            };
            _blocks.Add(b);
        }

        void EndWritePhase()
        {
            if (_phase != Phase.Write) return;
            _phase = Phase.RoundEnd;
            _phaseEndAt = Time.time + 5f;
            int winner = _scoreA > _scoreB ? 0 : _scoreB > _scoreA ? 1 : -1;
            if (winner == 0) _winsA++; else if (winner == 1) _winsB++;
            var winPick = winner == 0 ? _pickA : winner == 1 ? _pickB : null;
            if (winPick != null)
            {
                _titleChars.Add(winPick.Eye);
                RefreshTitleText();
                Log("第 " + (_roundNo + 1) + " 局结算：朝阳 " + _scoreA + " : 水月 " + _scoreB + "，胜方题眼「" + winPick.Eye + "」落题名石（累计 " + _titleChars.Count + " 字）");
            }
            else Log("第 " + (_roundNo + 1) + " 局结算：平局 " + _scoreA + " : " + _scoreB + "，不落字");
            _roundNo++;
            var total = PlayerPrefs.GetInt("b03.rounds", 0) + 1;
            PlayerPrefs.SetInt("b03.rounds", total);
            PlayerPrefs.Save();
            if (total % 50 == 0) GenerateRubbing(total);
        }

        void RefreshTitleText()
        {
            if (_titleText == null) return;
            var start = Mathf.Max(0, _titleChars.Count - 12);
            _titleText.text = string.Concat(_titleChars.GetRange(start, _titleChars.Count - start).ToArray());
        }

        void GenerateRubbing(int totalRounds)
        {
            var text = "《观众题名拓片》\n累计对局 " + totalRounds + " 局\n" + string.Concat(_titleChars.ToArray())
                + "\n名字争了 800 年，月还是那个月\n" + DateTime.Now.ToString("yyyy-MM-dd");
            if (_rubGo != null && _rubCard != null)
            {
                _rubCard.text = text;
                _rubGo.SetActive(true);
                Invoke("HideRubbing", 12f);
            }
            Log("拓片生成：累计 " + totalRounds + " 局《观众题名拓片》，推送保存");
            StartCoroutine(PostRubbing(text, totalRounds));
        }

        void HideRubbing() { if (_rubGo != null) _rubGo.SetActive(false); }

        System.Collections.IEnumerator PostRubbing(string text, int rounds)
        {
            var baseUrl = ControlApi.Instance != null && !string.IsNullOrEmpty(ControlApi.Instance.baseUrl)
                ? ControlApi.Instance.baseUrl.TrimEnd('/')
                : (Environment.GetEnvironmentVariable("VENUE_API_URL") ?? "http://127.0.0.1:8080").TrimEnd('/');
            var token = ControlApi.Instance != null && !string.IsNullOrEmpty(ControlApi.Instance.opsToken)
                ? ControlApi.Instance.opsToken
                : (Environment.GetEnvironmentVariable("VENUE_OPS_TOKEN") ?? "").Trim();

            using (var req = new UnityWebRequest(baseUrl + "/api/v1/b03/rubbings", "POST"))
            {
                var body = JsonUtility.ToJson(new RubbingBody { text = text, rounds = rounds });
                req.uploadHandler = new UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes(body));
                req.downloadHandler = new DownloadHandlerBuffer();
                req.timeout = 5;
                req.SetRequestHeader("Content-Type", "application/json");
                if (!string.IsNullOrEmpty(token)) req.SetRequestHeader("X-Ops-Token", token);
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                    Log("拓片推送 venue-api 失败（服务未运行？）：" + req.error);
            }
        }

        [Serializable]
        class RubbingBody { public string text; public int rounds; }

        void StartFinale()
        {
            _phase = Phase.Finale;
            _phaseEndAt = Time.time + 8f;
            _finaleGo.SetActive(true);
            SpawnGoldBurst(new Vector3(CenterX, 1.75f, 0.4f));
            Log("终局：水月合成，金粉散开——名字争了 800 年，月还是那个月");
        }

        void SpawnGoldBurst(Vector3 pos)
        {
            var go = new GameObject("B03GoldBurst");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = pos;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 0.1f; main.loop = false;
            main.startLifetime = 1.4f; main.startSpeed = 2.2f; main.startSize = 0.07f;
            main.startColor = new Color(0.98f, 0.82f, 0.35f, 0.95f);
            main.gravityModifier = 0.05f;
            var em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)90) });
            var rend = ps.GetComponent<ParticleSystemRenderer>();
            if (rend != null)
            {
                var sh = Shader.Find("Sprites/Default");
                if (sh != null) rend.material = new Material(sh) { mainTexture = MakeDiscTexture() };
                rend.sortingOrder = 69;
            }
            ps.Play();
            Destroy(go, 3.5f);
        }

        void ExitDuel()
        {
            _phase = Phase.Standby;
            foreach (var b in _blocks) if (b.Tm != null) Destroy(b.Tm.gameObject);
            _blocks.Clear();
            _dividerGo.SetActive(false);
            _npcGo.SetActive(false);
            _finaleGo.SetActive(false);
            _countText.gameObject.SetActive(false);
            _roundText.gameObject.SetActive(false);
            foreach (var l in _pickLabels) if (l != null) l.gameObject.SetActive(false);
            _teamA = false; _teamB = false; _npcActive = false;
            _fadeTargets.Clear();
            Clock.Configure(ConfigDatabase.GetShow("B03-STANDBY"), _standbySeconds);
            if (Marker != null) Marker.Set(VenueStatus.Simulated);
            Log("对局结束，1.2s 复原，接石刻当前幕");
        }

        protected override void OnModuleTick(float showSeconds, float deltaSeconds)
        {
            var now = Time.time;
            // 待机三幕显字
            if (_phase == Phase.Standby)
            {
                TickStandby(deltaSeconds);
                return;
            }
            // 对局阶段机（引导字仅待机可见）
            if (_guideL != null) _guideL.color = new Color(0.95f, 0.93f, 0.85f, 0f);
            if (_guideR != null) _guideR.color = new Color(0.95f, 0.93f, 0.85f, 0f);
            switch (_phase)
            {
                case Phase.Transition:
                {
                    var k = Mathf.Clamp01(1f - (_phaseEndAt - now) / 4f);
                    _wallMat.color = new Color(1f, 1f, 1f, 0.9f * (1f - k * 0.88f));
                    _duelMat.color = new Color(1f, 1f, 1f, k * 0.95f);
                    SetDividerAlpha(0.25f + 0.35f * Mathf.Abs(Mathf.Sin(now * 3f)) * k);
                    FadeActs(1f - k);
                    if (now >= _phaseEndAt)
                    {
                        if (_teamA && _teamB) StartPickPhase();
                        else
                        {
                            _phase = Phase.JoinWait;
                            _phaseEndAt = now + 10f;
                            _countText.gameObject.SetActive(true);
                            Log("单人到场：对侧" + (_teamA ? "水月" : "朝阳") + "位出现加入倒计时");
                        }
                    }
                    break;
                }
                case Phase.JoinWait:
                {
                    var left = Mathf.CeilToInt(_phaseEndAt - now);
                    _countText.text = "是否加入？ " + Mathf.Max(left, 0);
                    SetDividerAlpha(0.8f);
                    if (_teamA && _teamB)
                    {
                        _countText.gameObject.SetActive(false);
                        StartPickPhase();
                    }
                    else if (now >= _phaseEndAt)
                    {
                        _countText.gameObject.SetActive(false);
                        _npcActive = true;
                        _npcTier = UnityEngine.Random.Range(0, 3);
                        _npcGo.SetActive(true);
                        if (!_teamA) _teamA = true; else _teamB = true;
                        Log("倒计时结束无人加入，范成大上场（难度档 " + (_npcTier == 0 ? "慢" : _npcTier == 1 ? "中" : "快") + "）");
                        StartPickPhase();
                    }
                    break;
                }
                case Phase.Pick:
                    if (now >= _phaseEndAt)
                    {
                        if (_pickA == null) _pickA = TeamPicks[0][0];
                        if (_pickB == null) _pickB = TeamPicks[1][0];
                        Log("选字超时：默认朝阳 A1「朝」/ 水月 B1「月」");
                        StartWritePhase();
                    }
                    break;
                case Phase.Write:
                    foreach (var kv in _acts) kv.Value.Root.SetActive(false);
                    TickWrite(deltaSeconds);
                    if (now >= _phaseEndAt) EndWritePhase();
                    break;
                case Phase.RoundEnd:
                    if (now >= _phaseEndAt)
                    {
                        if (_winsA >= 2 || _winsB >= 2 || _roundNo >= 3) StartFinale();
                        else
                        {
                            Clock.Configure(ConfigDatabase.GetShow("B03-DUEL"), 0);
                            _phase = Phase.Transition;
                            _phaseEndAt = now + 4f;
                            // 后续局不再倒计时：保持双人/NPC 阵容直接选字在过渡后
                            _teamA = true; _teamB = true;
                        }
                    }
                    break;
                case Phase.Finale:
                    if (now >= _phaseEndAt)
                    {
                        _finaleGo.SetActive(false);
                        ExitDuel();
                    }
                    break;
            }
        }

        void SetDividerAlpha(float a)
        {
            var m = _dividerGo.GetComponent<Renderer>().material;
            m.color = new Color(0.95f, 0.93f, 0.85f, a);
        }

        void FadeActs(float k)
        {
            var mul = 1f - k;
            foreach (var (tm, baseA) in _fadeTargets)
            {
                if (tm == null) continue;
                var c = tm.color; c.a = baseA * mul; tm.color = c;
            }
            if (_fadeGlow != null)
            {
                var c = _fadeGlow.color; c.a = _fadeGlowA * mul; _fadeGlow.color = c;
            }
            if (_fadeRoot != null) _fadeRoot.SetActive(mul > 0.02f);
        }

        void TickWrite(float dt)
        {
            // 超时未落笔的手势收尾
            if (_gestA.Active && Time.time - _gestA.LastT > 0.8f) FinalizeGesture(null);
            if (_gestB.Active && Time.time - _gestB.LastT > 0.8f) FinalizeGesture(new SensorEvent { zoneId = "T6" });
            // NPC 范成大生产字块
            if (_npcActive && Time.time >= _npcNextAt)
            {
                _npcNextAt = Time.time + NpcInterval();
                _roundText.text = "第 " + (_roundNo + 1) + " 局 · 朝阳「" + (_pickA != null ? _pickA.Eye.ToString() : "?")
                    + "」对 范成大「月」 · " + Mathf.Max(0, Mathf.CeilToInt(_phaseEndAt - Time.time)) + "s";
                if (UnityEngine.Random.value < 0.25f)
                {
                    Log("范成大失误，本轮未落字");
                }
                else if (_writtenB < 5)
                {
                    var chars = new[] { '月', '水', '山', '日' };
                    var ch = chars[UnityEngine.Random.Range(0, chars.Length)];
                    SpawnBlock(1, ch, false);
                    _writtenB++;
                    Log("范成大落字「" + ch + "」(" + _writtenB + "/5)");
                    if (_writtenA >= 5 && _writtenB >= 5) EndWritePhase();
                }
            }
            // 字块移动与碰撞
            foreach (var b in _blocks)
            {
                if (!b.Alive || b.Tm == null) continue;
                var p = b.Tm.transform.localPosition;
                p.x += (b.Team == 0 ? b.Speed : -b.Speed) * dt;
                b.Tm.transform.localPosition = p;
            }
            for (int i = _blocks.Count - 1; i >= 0; i--)
            {
                var a = _blocks[i];
                if (!a.Alive || a.Half || a.Team != 0) continue;
                for (int j = _blocks.Count - 1; j >= 0; j--)
                {
                    var b = _blocks[j];
                    if (!b.Alive || b.Half || b.Team != 1 || b.Lane != a.Lane) continue;
                    if (a.Tm.transform.localPosition.x >= b.Tm.transform.localPosition.x - 0.05f)
                    {
                        ResolveCollision(a, b);
                        break;
                    }
                }
            }
            // 半字到中线自灭；全字抵达对方书写区边缘计压制分
            foreach (var b in _blocks)
            {
                if (!b.Alive || b.Tm == null) continue;
                var x = b.Tm.transform.localPosition.x;
                if (b.Half && ((b.Team == 0 && x >= CenterX) || (b.Team == 1 && x <= CenterX)))
                {
                    KillBlock(b, true);
                }
                else if (!b.Half && !b.Scored)
                {
                    if ((b.Team == 0 && x >= 4.4f) || (b.Team == 1 && x <= 1.8f))
                    {
                        b.Scored = true;
                        if (b.Team == 0) _scoreA += 5; else _scoreB += 5;
                        Log((b.Team == 0 ? "朝阳" : "水月") + "「" + b.Ch + "」压制推进得分 +5（" + _scoreA + ":" + _scoreB + "）");
                        KillBlock(b, true);
                    }
                }
            }
        }

        void ResolveCollision(CharBlock a, CharBlock b)
        {
            var mid = new Vector3(CenterX, a.Tm.transform.localPosition.y, 0.4f);
            if (a.Ch == b.Ch)
            {
                _scoreA += 10; _scoreB += 10;
                SpawnGoldBurst(mid);
                Log("双钩合体「" + a.Ch + "」！双方 +10（" + _scoreA + ":" + _scoreB + "）");
                KillBlock(a, true); KillBlock(b, true);
                return;
            }
            if (a.WeightClass == b.WeightClass)
            {
                var grey = new Color(0.7f, 0.7f, 0.7f, 0.8f);
                KillBlock(a, true); KillBlock(b, true);
                Log("异字等重相撞，两败俱碎（" + a.Ch + "×" + b.Ch + "）");
                return;
            }
            var winner = a.WeightClass > b.WeightClass ? a : b;
            var loser = winner == a ? b : a;
            SpawnGoldBurst(loser.Tm.transform.localPosition);
            Log("压制：「" + winner.Ch + "」(" + ScriptName(winner.WeightClass) + ")压碎「" + loser.Ch + "」("
                + ScriptName(loser.WeightClass) + ")，推进对方半幅");
            KillBlock(loser, true);
        }

        static string ScriptName(int wc) { return wc >= 3 ? "篆" : wc == 2 ? "隶" : "行"; }

        void KillBlock(CharBlock b, bool destroyGo)
        {
            b.Alive = false;
            if (b.Tm != null && destroyGo) Destroy(b.Tm.gameObject);
        }

        void TickStandby(float dt)
        {
            _wallMat.color = new Color(1f, 1f, 1f, 0.9f);
            _duelMat.color = new Color(1f, 1f, 1f, 0f);
            if (_titleR != null) _titleR.material.color = new Color(0.94f, 0.86f, 0.66f, 0.12f);
            var pulse = 0.38f + 0.16f * Mathf.Sin(Time.time * 1.6f);
            if (_guideL != null) _guideL.color = new Color(0.95f, 0.93f, 0.85f, pulse);
            if (_guideR != null) _guideR.color = new Color(0.95f, 0.93f, 0.85f, pulse);
            if (Clock == null || Clock.Current == null) return;
            var segId = Clock.Current.id;
            var local = Clock.SegmentLocal;
            var dur = Mathf.Max(Clock.Current.dur, 0.01f);
            foreach (var kv in _acts)
            {
                var act = kv.Value;
                var isThis = kv.Key == segId;
                act.Root.SetActive(isThis);
                if (!isThis) continue;
                var p = Mathf.Clamp01((local - 30f) / 50f); // 30s 起显字，80s 完成
                var shA = Mathf.Clamp01(p * 3f) * 0.85f;
                var inkA = Mathf.Clamp01((p - 0.30f) / 0.35f);
                var goldA = Mathf.Clamp01((p - 0.65f) / 0.30f);
                var endFade = local > dur - 6f ? Mathf.Clamp01((dur - local) / 6f) : 1f;
                var pull = local > dur - 6f ? Mathf.Lerp(0.92f, 1f, Mathf.Clamp01((dur - local) / 6f)) : 1f;
                act.Root.transform.localScale = new Vector3(pull, pull, 1f);
                foreach (var t in act.Shadow) t.color = new Color(0.05f, 0.05f, 0.05f, shA * endFade);
                foreach (var t in act.Ink) t.color = new Color(0.08f, 0.08f, 0.08f, inkA * endFade);
                foreach (var t in act.Gold) t.color = new Color(0.85f, 0.68f, 0.25f, goldA * endFade * 0.85f);
                if (act.Sub != null) act.Sub.color = new Color(0.10f, 0.10f, 0.10f, inkA * endFade);
                if (act.Glow != null)
                {
                    var gc = act.Glow.color;
                    gc.a = Mathf.Clamp01(p) * 0.5f * endFade;
                    act.Glow.color = gc;
                }
                // 凿石声 3 下（30/30.4/30.8s）+ 落墨磬（45s）
                var stage = local < 30f ? 0 : local < 45f ? 1 : local < 62f ? 2 : 3;
                if (stage > act.LastStage)
                {
                    if (stage == 1) { PlayCueStone(); Invoke("PlayCueStone", 0.4f); Invoke("PlayCueStone", 0.8f); }
                    if (stage == 2) PlayCueBell();
                    act.LastStage = stage;
                }
            }
            if (_boat != null)
            {
                var boatOn = segId == "陆游";
                _boat.enabled = boatOn;
                if (boatOn)
                {
                    var k = Mathf.Clamp01(local / dur);
                    _boat.transform.localPosition = new Vector3(Mathf.Lerp(1.5f, 4.4f, k), 0.55f, 0.05f);
                }
            }
        }

        void PlayCueStone()
        {
            if (AudioBus.Instance != null)
                AudioBus.Instance.PlayOneShot(ProceduralAudio.Get("stone"), AudioBusType.Sfx, 0.5f * Volume);
        }
        void PlayCueBell()
        {
            if (AudioBus.Instance != null)
                AudioBus.Instance.PlayOneShot(ProceduralAudio.Get("bell"), AudioBusType.Sfx, 0.5f * Volume);
        }

        // ---------- 程序化纹理（小样正式素材替换点） ----------

        static Texture2D MakeWallTexture(bool clean)
        {
            const int W = 1024, H = 512;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            var top = clean ? new Color(0.52f, 0.52f, 0.50f) : new Color(0.44f, 0.44f, 0.40f);
            var bot = clean ? new Color(0.40f, 0.41f, 0.39f) : new Color(0.30f, 0.31f, 0.29f);
            float H1(float x) { return (x * 48271 % 2147483647) / 2147483647f; }
            // 粗格哈希值噪声（双线性插值），避免正弦乘积形成棋盘格
            var grid = new float[33 * 17];
            for (int i = 0; i < grid.Length; i++) grid[i] = H1(i * 7919 + 13);
            float Noise(float u, float v)
            {
                var gx = Mathf.Clamp(u * 32f, 0f, 31.999f);
                var gy = Mathf.Clamp(v * 16f, 0f, 15.999f);
                var ix = (int)gx; var iy = (int)gy;
                var fx = gx - ix; var fy = gy - iy;
                fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
                var a = grid[iy * 33 + ix]; var b = grid[iy * 33 + ix + 1];
                var c2 = grid[(iy + 1) * 33 + ix]; var d = grid[(iy + 1) * 33 + ix + 1];
                return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c2, d, fx), fy);
            }
            for (int y = 0; y < H; y++)
            {
                var v = y / (float)(H - 1);
                for (int x = 0; x < W; x++)
                {
                    var u = x / (float)(W - 1);
                    var n = Noise(u, v) * 0.75f + H1(x * 31 + y * 57) * 0.25f;
                    var c = Color.Lerp(bot, top, v);
                    c = Color.Lerp(c, new Color(0.62f, 0.63f, 0.58f), n * (clean ? 0.10f : 0.20f));
                    // 横向凿痕层理
                    var strat = 0.5f + 0.5f * Mathf.Sin(y * 0.22f + Mathf.Sin(x * 0.01f) * 3f);
                    if (strat > 0.93f) c = Color.Lerp(c, new Color(0.18f, 0.18f, 0.16f), 0.18f);
                    if (!clean)
                    {
                        // 拓本印迹：12 块淡色方框错落
                        for (int i = 0; i < 12; i++)
                        {
                            var bx = 90 + (i * 173) % 820;
                            var by = 90 + (i * 211) % 300;
                            if (x >= bx && x < bx + 130 && y >= by && y < by + 90)
                            {
                                var edge = x < bx + 3 || y < by + 3 || x >= bx + 127 || y >= by + 87;
                                if (edge) c = Color.Lerp(c, new Color(0.66f, 0.64f, 0.58f), 0.45f);
                                else c = Color.Lerp(c, new Color(0.55f, 0.54f, 0.48f), 0.18f);
                            }
                        }
                        // 下部水痕
                        if (v < 0.16f)
                        {
                            var wet = Mathf.Sin(x * 0.03f + y * 0.4f) * 0.5f + 0.5f;
                            c = Color.Lerp(c, new Color(0.16f, 0.22f, 0.22f), (0.16f - v) * 3f * (0.4f + wet * 0.4f));
                        }
                    }
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeDiscTexture()
        {
            const int S = 256;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            for (int y = 0; y < S; y++)
            {
                for (int x = 0; x < S; x++)
                {
                    var dx = (x - S * 0.5f) / (S * 0.5f);
                    var dy = (y - S * 0.5f) / (S * 0.5f);
                    var d = Mathf.Sqrt(dx * dx + dy * dy);
                    var a = Mathf.Clamp01((1f - d) * 3f);
                    tex.SetPixel(x, y, new Color(0.92f, 0.95f, 0.95f, a * a));
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeBoatTexture()
        {
            const int W = 256, H = 128;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            var ink = new Color(0.08f, 0.09f, 0.08f, 0.95f);
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    var inside = false;
                    // 船身弧 + 篷顶
                    if (y >= 30 && y <= 52 && x >= 30 && x <= 226)
                    {
                        var belly = 52 - Mathf.Abs(x - 128) * 0.12f;
                        inside = y <= belly;
                    }
                    if (x >= 88 && x <= 168 && y >= 52 && y <= 84) inside = true;
                    if (x >= 70 && x < 88 && y >= 52 && y <= 76) inside = true;
                    if (x > 168 && x <= 186 && y >= 52 && y <= 76) inside = true;
                    tex.SetPixel(x, y, inside ? ink : new Color(0f, 0f, 0f, 0f));
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D MakeFigureTexture()
        {
            const int W = 256, H = 512;
            var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            var ink = new Color(0.10f, 0.13f, 0.12f, 0.95f);
            var robe = new[]
            {
                new Vector2(52, 22), new Vector2(204, 22),
                new Vector2(170, 388), new Vector2(86, 388)
            };
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    var inside = InPoly(x, y, robe)
                        || (x - 128) * (x - 128) + (y - 426) * (y - 426) <= 27 * 27
                        || (x - 130) * (x - 130) + (y - 460) * (y - 460) <= 11 * 11
                        || DistSeg(x, y, 98, 372, 124, 298) <= 15
                        || DistSeg(x, y, 160, 372, 142, 292) <= 15;
                    tex.SetPixel(x, y, inside ? ink : new Color(0f, 0f, 0f, 0f));
                }
            }
            tex.Apply();
            return tex;
        }

        static bool InPoly(float px, float py, Vector2[] pts)
        {
            var inside = false;
            for (int i = 0, j = pts.Length - 1; i < pts.Length; j = i++)
            {
                var xi = pts[i].x; var yi = pts[i].y;
                var xj = pts[j].x; var yj = pts[j].y;
                if ((yi > py) != (yj > py) && px < (xj - xi) * (py - yi) / (yj - yi) + xi) inside = !inside;
            }
            return inside;
        }

        static float DistSeg(float px, float py, float x1, float y1, float x2, float y2)
        {
            var dx = x2 - x1; var dy = y2 - y1;
            var len2 = dx * dx + dy * dy;
            var t = len2 > 0f ? Mathf.Clamp01(((px - x1) * dx + (py - y1) * dy) / len2) : 0f;
            var cx = x1 + dx * t; var cy = y1 + dy * t;
            return Mathf.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy));
        }
    }
}
