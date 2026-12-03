import { dotnet } from './_framework/dotnet.js';
import * as gpu from './gpu.js';
import * as audio from './audio.js';

const q = new URLSearchParams(location.search);
// language: ?lang=, then the player's saved choice (shared with the promo site), then the browser's language
const lang = ((q.get('lang') || localStorage.getItem('bs-lang') || navigator.language || 'en').slice(0, 2).toLowerCase() === 'es') ? 'es' : 'en';
const TXT = { es: { gpu: 'Preparando WebGPU…', net: 'Cargando el motor .NET…', dl: 'Descargando el juego… ', sh: 'Compilando shaders…', fail: 'No se pudo iniciar: ', back: 'Volver', end: 'Fin' },
              en: { gpu: 'Preparing WebGPU…', net: 'Loading the .NET engine…', dl: 'Downloading the game… ', sh: 'Compiling shaders…', fail: 'Could not start: ', back: 'Back', end: 'End' } }[lang];
document.documentElement.lang = lang; document.getElementById('back').textContent = TXT.back;
const $ = id => document.getElementById(id);
const status = (t, p) => { $('msg').textContent = t; if (p != null) $('bar').style.width = (p * 100).toFixed(1) + '%'; };
const fail = e => { console.error(e); $('msg').textContent = TXT.fail + (e.message || e); $('load').classList.add('err'); };

try {
  status(TXT.gpu, 0.02);
  await gpu.init('canvas');

  status(TXT.net, 0.05);
  const runtime = await dotnet
    .withEnvironmentVariable('BATTLESHIP_QUALITY', q.get('quality') || 'Low')
    .withEnvironmentVariable('BATTLESHIP_DYNRES', '1')
    .withEnvironmentVariable('BATTLESHIP_LANG', lang)
    .withEnvironmentVariable('BATTLESHIP_ASSETS', '/assets')
    .create();
  const { setModuleImports, getAssemblyExports, getConfig, runMain } = runtime;
  setModuleImports('gpu', gpu); setModuleImports('audio', audio); setModuleImports('bs', { setTitle: gpu.setTitle, setLang: l => { try { localStorage.setItem('bs-lang', l); } catch {} } });
  const exports = (await getAssemblyExports(getConfig().mainAssemblyName)).Battleship.Web.WebEntry;
  await runMain();

  // game files go into the in-memory file system (the game reads them with plain File APIs)
  const FS = runtime.Module.FS;
  const manifest = await (await fetch('assets/manifest.json')).json();
  const total = manifest.reduce((a, f) => a + (f.size || 0), 0) || 1; let done = 0;
  const made = new Set();
  const mk = p => { const d = p.slice(0, p.lastIndexOf('/')); if (!made.has(d)) { FS.mkdirTree(d); made.add(d); } };
  for (const f of manifest) {
    const path = '/assets/' + f.path; mk(path);
    if (f.empty) { FS.writeFile(path, new Uint8Array(0)); continue; }
    const r = await fetch('assets/' + f.path); if (!r.ok) { console.warn('missing', f.path); continue; }
    const buf = new Uint8Array(await r.arrayBuffer());
    FS.writeFile(path, buf); done += f.size || buf.length;
    status(TXT.dl + Math.round(done / 1048576) + ' MB', 0.1 + 0.6 * done / total);
  }

  status(TXT.sh, 0.75);
  await new Promise(r => setTimeout(r, 30));
  exports.Start();
  $('load').style.display = 'none';

  // input
  const cv = $('canvas');
  const pos = e => { const r = cv.getBoundingClientRect(); return [(e.clientX - r.left) * cv.width / r.width, (e.clientY - r.top) * cv.height / r.height]; };
  const pid = e => e.pointerType === 'mouse' ? -1 : e.pointerId;
  cv.addEventListener('pointerdown', e => { if (e.pointerType === 'mouse' && e.button !== 0) return; cv.setPointerCapture(e.pointerId); const [x, y] = pos(e); exports.Pointer(0, pid(e), x, y); e.preventDefault(); });
  cv.addEventListener('pointermove', e => { if (e.pointerType === 'mouse' && !(e.buttons & 1)) return; const [x, y] = pos(e); exports.Pointer(1, pid(e), x, y); });
  const up = e => { const [x, y] = pos(e); exports.Pointer(2, pid(e), x, y); };
  cv.addEventListener('pointerup', up); cv.addEventListener('pointercancel', up);
  cv.addEventListener('wheel', e => { exports.Wheel(-Math.sign(e.deltaY)); e.preventDefault(); }, { passive: false });
  cv.addEventListener('contextmenu', e => e.preventDefault());
  const code = e => e.code.startsWith('Key') ? e.code.charCodeAt(3) + 32 : e.code === 'Escape' ? 27 : e.code === 'Enter' ? 13 : e.code === 'Space' ? 32 : e.code.startsWith('Digit') ? e.code.charCodeAt(5) : 0;
  addEventListener('keydown', e => { const c = code(e); if (c) { exports.Key(c, true); if (c !== 0) e.preventDefault(); } });
  addEventListener('keyup', e => { const c = code(e); if (c) exports.Key(c, false); });

  // 60 fps loop
  const tick = () => { try { if (exports.Frame()) requestAnimationFrame(tick); else $('msg').textContent = TXT.end; } catch (e) { fail(e); } };
  requestAnimationFrame(tick);
} catch (e) { fail(e); }
