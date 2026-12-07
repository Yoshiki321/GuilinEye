// H5 390px 视口探针：Chrome headless + CDP，输出 scrollWidth/clientWidth 与截图
// 用法: node tools/h5_probe.js <outDir>
const { spawn } = require('child_process');
const fs = require('fs');
const path = require('path');

const CHROME = 'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe';
const PORT = 9223;
const OUT = process.argv[2] || 'C:\\web\\AICamera\\桂林之眼\\仓库\\GuilinEye\\build\\Captures_h5';
const W = parseInt(process.argv[3] || '390', 10);
const H = parseInt(process.argv[4] || '844', 10);
const TAG = W + 'x' + H;
const PAGES = [
  ['quiz', 'http://127.0.0.1:5099/quiz/'],
  ['lantern', 'http://127.0.0.1:5099/lantern/'],
  ['draw', 'http://127.0.0.1:5099/draw/'],
  ['pickup', 'http://127.0.0.1:5099/pickup/'],
  ['ops', 'http://127.0.0.1:5099/ops/']
];

const sleep = (ms) => new Promise(r => setTimeout(r, ms));

async function main() {
  fs.mkdirSync(OUT, { recursive: true });
  const profile = path.join(process.env.TEMP || '.', 'h5probe_profile');
  const chrome = spawn(CHROME, [
    '--headless=new', '--disable-gpu', '--no-first-run', '--no-default-browser-check',
    '--remote-debugging-port=' + PORT, '--user-data-dir=' + profile, 'about:blank'
  ], { stdio: 'ignore' });

  let ok = false;
  for (let i = 0; i < 40; i++) {
    try { const r = await fetch(`http://127.0.0.1:${PORT}/json/version`); if (r.ok) { ok = true; break; } } catch (e) {}
    await sleep(250);
  }
  if (!ok) { console.error('chrome devtools not ready'); chrome.kill(); process.exit(2); }

  const lines = [];
  for (const [name, url] of PAGES) {
    const tab = await (await fetch(`http://127.0.0.1:${PORT}/json/new?${encodeURIComponent(url)}`, { method: 'PUT' })).json();
    const ws = new WebSocket(tab.webSocketDebuggerUrl);
    const pending = new Map();
    let id = 0;
    ws.onmessage = (ev) => {
      const msg = JSON.parse(ev.data);
      if (msg.id && pending.has(msg.id)) { pending.get(msg.id)(msg); pending.delete(msg.id); }
    };
    await new Promise(r => ws.onopen = r);
    const send = (method, params) => new Promise(resolve => {
      const mid = ++id; pending.set(mid, resolve);
      ws.send(JSON.stringify({ id: mid, method, params: params || {} }));
    });

    await send('Emulation.setDeviceMetricsOverride', { width: W, height: H, deviceScaleFactor: 2, mobile: W < 768 });
    await send('Page.enable');
    await send('Page.navigate', { url });
    await sleep(2500);
    const ev = await send('Runtime.evaluate', {
      expression: `JSON.stringify({sw:document.documentElement.scrollWidth,cw:document.documentElement.clientWidth,bw:document.body.scrollWidth,title:document.title})`,
      returnByValue: true
    });
    let m = { sw: -1, cw: -1, bw: -1, title: '' };
    try { m = JSON.parse(ev.result.result.value); } catch (e) {}
    const shot = await send('Page.captureScreenshot', { format: 'png', captureBeyondViewport: false });
    fs.writeFileSync(path.join(OUT, `h5_${TAG}_${name}.png`), Buffer.from(shot.result.data, 'base64'));
    const overflow = m.sw > m.cw;
    lines.push(`${name}\tsw=${m.sw}\tcw=${m.cw}\tbody=${m.bw}\toverflow=${overflow ? 'YES' : 'no'}\ttitle=${m.title}`);
    console.log(lines[lines.length - 1]);
    ws.close();
  }
  fs.writeFileSync(path.join(OUT, `h5_${TAG}.txt`), lines.join('\n') + '\n', 'utf8');
  chrome.kill();
}

main().catch(e => { console.error(e); process.exit(1); });
