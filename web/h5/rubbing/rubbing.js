(function () {
  var $ = function (id) { return document.getElementById(id); };
  var current = '';

  async function load() {
    try {
      var r = await GE.api('/b03/rubbings/latest');
      if (!r || !r.text) {
        $('rubText').textContent = '暂无拓片\n累计满 50 局后自动生成';
        $('meta').textContent = '当前还没有生成过《观众题名拓片》。';
        return;
      }
      current = r.text;
      $('rubText').textContent = r.text;
      $('meta').textContent = '累计对局 ' + r.rounds + ' 局 · 生成于 ' + (r.createdAt || '').replace('T', ' ').slice(0, 16);
    } catch (err) {
      $('rubText').textContent = '暂时取不到拓片，请确认已连接馆内网络后刷新。';
      $('meta').textContent = err.message;
    }
  }

  $('copyBtn').addEventListener('click', async function () {
    if (!current) return;
    try {
      await navigator.clipboard.writeText(current);
      $('meta').textContent = '拓片文字已复制，可以粘贴保存了。';
    } catch (err) {
      $('meta').textContent = '复制失败，请长按上方文字手动选取保存。';
    }
  });

  load();
})();
