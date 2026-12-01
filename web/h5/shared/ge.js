/* 桂林之眼 H5 公共：API 封装（超时 + 弱网重试 + 鉴权）+ 小工具 */
(function (global) {
  var API = (location.protocol === 'file:' || location.port === '5500')
    ? 'http://127.0.0.1:8080/api/v1'
    : location.origin + '/api/v1';

  function qs(name) {
    return new URLSearchParams(location.search).get(name);
  }

  function sleep(ms) {
    return new Promise(function (resolve) { setTimeout(resolve, ms); });
  }

  async function requestJson(path, opt) {
    opt = opt || {};
    var method = (opt.method || 'GET').toUpperCase();
    var timeoutMs = opt.timeoutMs || 8000;
    var maxRetries = typeof opt.retries === 'number'
      ? opt.retries
      : ((method === 'GET' || opt.key) ? 2 : 0);

    var headers = { 'Content-Type': 'application/json' };
    if (opt.key) headers['Idempotency-Key'] = opt.key;
    if (opt.token) headers['X-Ops-Token'] = opt.token;

    var lastErr = null;
    for (var attempt = 0; attempt <= maxRetries; attempt++) {
      var ctrl = typeof AbortController !== 'undefined' ? new AbortController() : null;
      var timer = ctrl ? setTimeout(function () { ctrl.abort(); }, timeoutMs) : null;
      try {
        var res = await fetch(API + path, {
          method: method,
          headers: headers,
          body: opt.body !== undefined ? JSON.stringify(opt.body) : undefined,
          signal: ctrl ? ctrl.signal : undefined
        });
        if (timer) clearTimeout(timer);
        if (res.status >= 500 && attempt < maxRetries) {
          await sleep(300 * (attempt + 1));
          continue;
        }
        return await res.json();
      } catch (e) {
        if (timer) clearTimeout(timer);
        lastErr = e;
        if (attempt < maxRetries) {
          await sleep(350 * (attempt + 1));
          continue;
        }
      }
    }
    throw lastErr || new Error('网络连接超时，请重试');
  }

  async function api(path, opt) {
    var json = await requestJson(path, opt);
    if (!json.ok) {
      var err = new Error((json.error && json.error.message) || '请求失败');
      err.code = json.error && json.error.code;
      throw err;
    }
    return json.data;
  }

  async function raw(path, opt) {
    return await requestJson(path, opt);
  }

  function sessionId() {
    var key = 'ge_sid';
    var v = localStorage.getItem(key);
    if (!v) {
      v = 'h5_' + Math.random().toString(36).slice(2, 10);
      localStorage.setItem(key, v);
    }
    return v;
  }

  function fmt(n) { return String(n).padStart(2, '0'); }

  global.GE = { api: api, raw: raw, qs: qs, sessionId: sessionId, fmt: fmt, API: API };
})(window);
