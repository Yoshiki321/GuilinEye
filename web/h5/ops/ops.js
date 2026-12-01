(function () {
  var SEGMENTS = ['D01', 'D02', 'D03', 'D04', 'D05', 'A01', 'B01', 'B03', 'C01', 'C03'];
  var tokenInput = document.getElementById('opsToken');
  var connStatus = document.getElementById('connStatus');
  var opsMsg = document.getElementById('opsMsg');
  var volSlider = document.getElementById('volSlider');
  var volText = document.getElementById('volText');
  var segBox = document.getElementById('segButtons');

  tokenInput.value = sessionStorage.getItem('ge_ops_token') || '';

  function getToken() {
    return (tokenInput.value || '').trim();
  }

  function showMsg(text, isErr) {
    opsMsg.textContent = text;
    opsMsg.style.color = isErr ? '#9b3b2e' : '#2d6a6a';
  }

  async function sendControl(cmd, body) {
    try {
      await GE.api('/control/' + cmd, {
        method: 'POST',
        body: body || {},
        token: getToken()
      });
      showMsg('指令已发送：' + cmd, false);
      refresh();
    } catch (e) {
      showMsg('指令失败：' + e.message, true);
    }
  }

  SEGMENTS.forEach(function (seg) {
    var b = document.createElement('button');
    b.className = 'ops-btn';
    b.textContent = '跳至 ' + seg;
    b.onclick = function () { sendControl('segment', { segment: seg }); };
    segBox.appendChild(b);
  });

  document.getElementById('saveToken').onclick = function () {
    sessionStorage.setItem('ge_ops_token', getToken());
    showMsg('令牌已保存到当前会话', false);
  };
  document.getElementById('refreshBtn').onclick = refresh;
  document.getElementById('btnPause').onclick = function () { sendControl('pause', {}); };
  document.getElementById('btnResume').onclick = function () { sendControl('resume', {}); };
  document.getElementById('btnReset').onclick = async function () {
    try {
      var r = await GE.api('/ops/daily-reset', { method: 'POST', body: {}, token: getToken() });
      showMsg('清理完成：河灯 ' + r.clearedDoneBlessings + ' 条，幂等键 ' + r.clearedOldIdem + ' 条', false);
      refresh();
    } catch (e) {
      showMsg('清理失败：' + e.message, true);
    }
  };

  var volTimer = null;
  volSlider.oninput = function () {
    volText.textContent = volSlider.value + '%';
    clearTimeout(volTimer);
    volTimer = setTimeout(function () {
      sendControl('volume', { volume: Number(volSlider.value) / 100 });
    }, 180);
  };

  async function refresh() {
    try {
      var st = await GE.api('/ops/status');
      connStatus.textContent = '在线 · ' + (st.time || '').slice(11, 19);
      connStatus.style.color = '#2d6a6a';

      var c = st.control || {};
      document.getElementById('stPaused').textContent = c.paused ? '已暂停' : '运行中';
      document.getElementById('stSegment').textContent = c.segment || '自动轮播';
      var pct = Math.round((typeof c.volume === 'number' ? c.volume : 1) * 100);
      document.getElementById('stVolume').textContent = pct + '%';
      volSlider.value = pct;
      volText.textContent = pct + '%';

      var hb = st.heartbeat;
      document.getElementById('stMaster').textContent = hb
        ? (hb.segment + ' · ' + Number(hb.masterSeconds || 0).toFixed(1) + 's')
        : '等待 Unity 心跳';
      document.getElementById('stSensors').textContent = hb
        ? (hb.sensors + ' / 异常 ' + hb.staleSensors)
        : '-';

      var m = st.metrics || {};
      document.getElementById('stC03').textContent = (m.c03Active || 0) + ' / ' + (m.c03Waiting || 0);
      document.getElementById('stC04').textContent = String(m.c04Today || 0);
      document.getElementById('stOther').textContent = (m.c05Orders || 0) + ' / ' + (m.b04WallEvents || 0);

      var log = document.getElementById('telemetryLog');
      var items = st.recentTelemetry || [];
      if (items.length === 0) {
        log.textContent = '暂无遥测事件';
      } else {
        log.textContent = items.map(function (it) {
          return '[' + (it.created_at || '').slice(11, 19) + '] ' + it.type + ' (' + it.source + ') ' + (it.payload || '');
        }).join('\n');
      }
    } catch (e) {
      connStatus.textContent = '离线：' + e.message;
      connStatus.style.color = '#9b3b2e';
    }
  }

  refresh();
  setInterval(refresh, 3000);
})();
