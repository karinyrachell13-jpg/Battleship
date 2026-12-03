// WebGPU backend for Battleship. C# (WebGpuRenderer) owns the game; this file owns every GPU object.
// Shaders are the Yotsuba WGSL files in /shaders; bind groups are derived from the declarations in each file.
let device, ctx, fmt, canvas, shaderText = {}, cfg = {};
const DEPTH = 'depth32float';
let uid = 1; const idOf = o => o.__id ?? (o.__id = uid++);

// ───────── WGSL preparation ─────────
const modCache = new Map();
function prepare(name) {
  let m = modCache.get(name); if (m) return m;
  let src = shaderText[name]; if (!src) throw new Error('missing shader ' + name);
  const hasVertex = src.includes('@vertex');
  if (hasVertex) src = src.replace(/var<storage, read_write>/g, 'var<storage, read>');   // WebGPU: no writable storage in the vertex stage
  const module = device.createShaderModule({ code: src, label: name });
  module.getCompilationInfo().then(i => { for (const x of i.messages) if (x.type === 'error') console.error(name + ':' + x.lineNum + ' ' + x.message); });
  const decls = [];
  for (const d of src.matchAll(/@group\((\d+)\)\s*@binding\((\d+)\)\s*var(<[^>]*>)?\s+(\w+)\s*:\s*([^;]+);/g)) {
    const [, g, b, mod, nm, ty] = d; let kind;
    if (mod && mod.includes('uniform')) kind = 'uniform';
    else if (mod && mod.includes('storage')) kind = mod.includes('read_write') ? 'storage' : 'read-only-storage';
    else if (ty.startsWith('texture_2d')) kind = 'texture';
    else if (ty.startsWith('sampler')) kind = 'sampler';
    else continue;
    decls.push({ group: +g, binding: +b, name: nm, kind });
  }
  m = { module, decls, hasVertex, name }; modCache.set(name, m); return m;
}
const layoutCache = new Map();
// Explicit layouts: every binding declared by the modules of a pipeline, visible to the stages that declare it.
function layoutFor(mods) {
  const entries = new Map();
  mods.forEach((m, i) => {
    const stage = m.stage;
    for (const d of m.decls) {
      const key = d.group + ':' + d.binding; let e = entries.get(key);
      if (!e) { e = { ...d, vis: 0 }; entries.set(key, e); }
      e.vis |= stage; if (d.kind === 'read-only-storage') e.kind = 'read-only-storage';
    }
  });
  const sig = [...entries.values()].sort((a, b) => a.group - b.group || a.binding - b.binding).map(e => `${e.group}.${e.binding}.${e.kind}.${e.vis}`).join('|');
  let L = layoutCache.get(sig); if (L) return L;
  const maxG = Math.max(-1, ...[...entries.values()].map(e => e.group));
  const groups = [];
  for (let g = 0; g <= maxG; g++) {
    const ent = [...entries.values()].filter(e => e.group === g).map(e => {
      const o = { binding: e.binding, visibility: e.vis };
      if (e.kind === 'uniform') o.buffer = { type: 'uniform' };
      else if (e.kind === 'storage') { o.buffer = { type: 'storage' }; o.visibility &= ~GPUShaderStage.VERTEX; }
      else if (e.kind === 'read-only-storage') o.buffer = { type: 'read-only-storage' };
      else if (e.kind === 'texture') o.texture = { sampleType: 'float' };
      else o.sampler = { type: 'filtering' };
      return o;
    });
    groups.push(device.createBindGroupLayout({ entries: ent }));
  }
  L = { groups, pl: device.createPipelineLayout({ bindGroupLayouts: groups }), decls: [...entries.values()], sig };
  layoutCache.set(sig, L); return L;
}

// ───────── resources by name ─────────
let res = {};                       // name → GPUBuffer | GPUTextureView  (set per pass)
let dummyBuf, dummyTex, samplers = {};
function sampler(kind) { return samplers[kind] ??= device.createSampler(kind === 'repeat' ? { magFilter: 'linear', minFilter: 'linear', mipmapFilter: 'linear', addressModeU: 'repeat', addressModeV: 'repeat', maxAnisotropy: 8 } : { magFilter: 'linear', minFilter: 'linear', addressModeU: 'clamp-to-edge', addressModeV: 'clamp-to-edge' }); }
const REPEAT = new Set(['Albedo', 'NormalMap', 'MetalRough']);
const bgCache = new Map();
function bindGroup(L, g, over) {
  const decls = L.decls.filter(d => d.group === g);
  let key = L.sig + '#' + g; const ents = [];
  for (const d of decls) {
    let r;
    if (d.kind === 'sampler') { const base = d.name.replace(/_sampler$/, ''); r = sampler(REPEAT.has(base) ? 'repeat' : 'clamp'); key += ':s' + (REPEAT.has(base) ? 'r' : 'c'); ents.push({ binding: d.binding, resource: r }); continue; }
    r = over?.[d.name] ?? res[d.name];
    if (!r) r = d.kind === 'texture' ? dummyTex : dummyBuf;
    key += ':' + idOf(r);
    ents.push({ binding: d.binding, resource: d.kind === 'texture' ? r : { buffer: r } });
  }
  let bg = bgCache.get(key);
  if (!bg) { bg = device.createBindGroup({ layout: L.groups[g], entries: ents }); bgCache.set(key, bg); }
  return bg;
}
function setGroups(pass, L, over) { for (let g = 0; g < L.groups.length; g++) pass.setBindGroup(g, bindGroup(L, g, over)); }

// ───────── pipelines ─────────
const BLEND_ALPHA = { color: { srcFactor: 'src-alpha', dstFactor: 'one-minus-src-alpha', operation: 'add' }, alpha: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' } };
const BLEND_PREMUL = { color: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' }, alpha: { srcFactor: 'one', dstFactor: 'one-minus-src-alpha', operation: 'add' } };
function makePipe({ vs, fs, depth = false, depthWrite = true, blend = null, target = fmt, withDepth = true, instanced = false }) {
  const v = prepare(vs); v.stage = GPUShaderStage.VERTEX;
  const f = fs === vs ? v : prepare(fs); const mods = [v]; if (f !== v) { f.stage = GPUShaderStage.FRAGMENT; mods.push(f); } else v.stage = GPUShaderStage.VERTEX | GPUShaderStage.FRAGMENT;
  const L = layoutFor(mods);
  const desc = {
    layout: L.pl, label: vs + '+' + fs,
    vertex: { module: v.module, entryPoint: 'Vertex' },
    fragment: { module: f.module, entryPoint: 'Fragment', targets: [{ format: target, blend: blend || undefined }] },
    primitive: { topology: 'triangle-list', cullMode: 'none' },
  };
  if (withDepth) desc.depthStencil = { format: DEPTH, depthWriteEnabled: depth && depthWrite, depthCompare: depth ? 'less' : 'always' };
  return { pipe: device.createRenderPipeline(desc), L };
}
function drawWith(pass, P, count, instances = 1, first = 0, firstInst = 0, over) { pass.setPipeline(P.pipe); setGroups(pass, P.L, over); pass.draw(count, instances, first, firstInst); }

// ───────── targets ─────────
let W = 1, H = 1, sceneTex, sceneView, depthTex, depthView, bloomA, bloomB, bloomAV, bloomBV, sw = 1, sh = 1, bw = 1, bh = 1;
function tex(w, h, format, usage, label) { return device.createTexture({ size: [w, h], format, usage, label }); }
function ensureTargets(scale) {
  // Texturas a tamaño completo; con escala dinámica solo se usa un viewport reducido (como Vulkan: el shader de composición multiplica el UV por Post.Y).
  const nw = Math.max(1, Math.floor(W * scale)), nh = Math.max(1, Math.floor(H * scale));
  sw = nw; sh = nh; bw = Math.max(1, sw >> 1); bh = Math.max(1, sh >> 1);
  if (sceneTex && sceneTex.width === W && sceneTex.height === H) return;
  sceneTex?.destroy(); depthTex?.destroy(); bloomA?.destroy(); bloomB?.destroy(); bgCache.clear();
  const hw = Math.max(1, W >> 1), hh = Math.max(1, H >> 1);
  const RT = GPUTextureUsage.RENDER_ATTACHMENT | GPUTextureUsage.TEXTURE_BINDING;
  sceneTex = tex(W, H, fmt, RT, 'scene'); sceneView = sceneTex.createView();
  depthTex = tex(W, H, DEPTH, GPUTextureUsage.RENDER_ATTACHMENT, 'depth'); depthView = depthTex.createView();
  bloomA = tex(hw, hh, fmt, RT, 'bloomA'); bloomB = tex(hw, hh, fmt, RT, 'bloomB'); bloomAV = bloomA.createView(); bloomBV = bloomB.createView();
}

// ───────── mip generation ─────────
let mipPipe;
function genMips(texture, w, h, format, levels) {
  if (levels < 2) return;
  if (!mipPipe) mipPipe = {};
  let p = mipPipe[format];
  if (!p) {
    const code = `@group(0) @binding(0) var t: texture_2d<f32>; @group(0) @binding(1) var s: sampler;
struct O { @builtin(position) p: vec4<f32>, @location(0) uv: vec2<f32> };
@vertex fn vs(@builtin(vertex_index) i: u32) -> O { var o: O; let x = f32((i << 1u) & 2u); let y = f32(i & 2u); o.p = vec4<f32>(x * 2.0 - 1.0, 1.0 - y * 2.0, 0.0, 1.0); o.uv = vec2<f32>(x, y); return o; }
@fragment fn fs(i: O) -> @location(0) vec4<f32> { return textureSample(t, s, i.uv); }`;
    const m = device.createShaderModule({ code });
    p = mipPipe[format] = { pipe: device.createRenderPipeline({ layout: 'auto', vertex: { module: m, entryPoint: 'vs' }, fragment: { module: m, entryPoint: 'fs', targets: [{ format }] } }), smp: device.createSampler({ minFilter: 'linear', magFilter: 'linear' }) };
  }
  const enc = device.createCommandEncoder();
  for (let l = 1; l < levels; l++) {
    const pass = enc.beginRenderPass({ colorAttachments: [{ view: texture.createView({ baseMipLevel: l, mipLevelCount: 1 }), loadOp: 'clear', storeOp: 'store' }] });
    pass.setPipeline(p.pipe);
    pass.setBindGroup(0, device.createBindGroup({ layout: p.pipe.getBindGroupLayout(0), entries: [{ binding: 0, resource: texture.createView({ baseMipLevel: l - 1, mipLevelCount: 1 }) }, { binding: 1, resource: p.smp }] }));
    pass.draw(3); pass.end();
  }
  device.queue.submit([enc.finish()]);
}
function uploadImage(w, h, rgba, srgb, maxSize) {
  const format = srgb ? 'rgba8unorm-srgb' : 'rgba8unorm';
  const levels = Math.floor(Math.log2(Math.max(w, h))) + 1;
  const t = device.createTexture({ size: [w, h], format, mipLevelCount: levels, usage: GPUTextureUsage.TEXTURE_BINDING | GPUTextureUsage.RENDER_ATTACHMENT | GPUTextureUsage.COPY_DST });
  device.queue.writeTexture({ texture: t }, rgba, { bytesPerRow: w * 4 }, [w, h]);
  genMips(t, w, h, format, levels);
  return t.createView();
}

// ───────── public API (called from C# through JSImport) ─────────
let ocean, ships, ui, modelsPipe, bloomBright, bloomBlur, bloomComp, partVs, partPipes = [], ultPipes = [], backdropPipes = [];
let uboBuf, vertBuf, uiBuf, instBuf, partBuf, models = [], partCounts = new Int32Array(10), haveBloom = false, uiAtlas = null, partAtlas = null;
const PART_ORDER = [9, 1, 7, 8, 6, 0, 2, 5, 4, 3];
const bufUsage = GPUBufferUsage.STORAGE | GPUBufferUsage.COPY_DST;

export function registerShaders(names, texts) { names.forEach((n, i) => { shaderText[n] = texts[i]; }); }
export async function init(canvasId) {
  canvas = document.getElementById(canvasId);
  if (!navigator.gpu) throw new Error('WebGPU no disponible en este navegador');
  const adapter = await navigator.gpu.requestAdapter({ powerPreference: 'high-performance' });
  if (!adapter) throw new Error('No hay adaptador WebGPU');
  const feats = ['float32-filterable'].filter(f => adapter.features.has(f));
  device = await adapter.requestDevice({ requiredFeatures: feats, requiredLimits: { maxStorageBufferBindingSize: Math.min(adapter.limits.maxStorageBufferBindingSize, 1 << 28), maxBufferSize: Math.min(adapter.limits.maxBufferSize, 1 << 28) } });
  device.lost.then(i => console.error('WebGPU device lost', i.message));
  device.addEventListener('uncapturederror', e => console.error('WebGPU:', e.error.message));
  ctx = canvas.getContext('webgpu'); fmt = navigator.gpu.getPreferredCanvasFormat();
  ctx.configure({ device, format: fmt, alphaMode: 'opaque', usage: GPUTextureUsage.RENDER_ATTACHMENT | GPUTextureUsage.COPY_SRC });
  dummyBuf = device.createBuffer({ size: 4096, usage: bufUsage | GPUBufferUsage.UNIFORM });
  dummyTex = device.createTexture({ size: [1, 1], format: fmt, usage: GPUTextureUsage.TEXTURE_BINDING }).createView();
  return true;
}
export function configure(uboSize, maxVerts, maxUi, maxInst, instFloats, maxParts, partFloats, oceanName, shipName, uiName, pbrName) {
  cfg = { uboSize, maxVerts, maxUi, maxInst, instFloats, maxParts, partFloats };
  uboBuf = device.createBuffer({ size: uboSize, usage: GPUBufferUsage.UNIFORM | GPUBufferUsage.COPY_DST });
  vertBuf = device.createBuffer({ size: maxVerts * 9 * 4, usage: bufUsage });
  uiBuf = device.createBuffer({ size: maxUi * 12 * 4, usage: bufUsage });
  instBuf = device.createBuffer({ size: maxInst * instFloats * 4, usage: bufUsage });
  partBuf = device.createBuffer({ size: maxParts * partFloats * 4, usage: bufUsage });
  res.G = uboBuf; res.Verts = vertBuf; res.Items = uiBuf; res.Inst = instBuf; res.Parts = partBuf;
  ocean = makePipe({ vs: oceanName, fs: oceanName });
  ships = makePipe({ vs: shipName, fs: shipName, depth: true });
  ui = makePipe({ vs: uiName, fs: uiName, blend: BLEND_ALPHA, withDepth: false });
  modelsPipe = makePipe({ vs: pbrName, fs: pbrName, depth: true });
}
export function setTitle(t) { document.title = t; }
export function pixelWidth() { return W; }
export function pixelHeight() { return H; }
export function fitCanvas() {
  const dpr = Math.min(window.devicePixelRatio || 1, 2);
  const cw = Math.max(1, Math.floor(canvas.clientWidth * dpr)), ch = Math.max(1, Math.floor(canvas.clientHeight * dpr));
  if (cw !== canvas.width || ch !== canvas.height) { canvas.width = cw; canvas.height = ch; }
  W = canvas.width; H = canvas.height; return W * 65536 + H;
}
export function addUltimate(vertexName, layerNames) {
  const set = layerNames.map(n => makePipe({ vs: vertexName, fs: n, blend: BLEND_PREMUL }));
  ultPipes.push(set); return ultPipes.length - 1;
}
export function ultimateLayerCount(id) { return ultPipes[id]?.length ?? 0; }
export function uploadModel(verts, indices, aw, ah, albedo, nw, nh, normal, mw, mh, mr) {
  verts = verts.slice(); indices = indices.slice(); albedo = albedo.slice(); normal = normal.slice(); mr = mr.slice();
  const vb = device.createBuffer({ size: Math.max(16, verts.byteLength), usage: bufUsage }); device.queue.writeBuffer(vb, 0, verts);
  const ib = device.createBuffer({ size: Math.max(16, indices.byteLength), usage: GPUBufferUsage.INDEX | GPUBufferUsage.COPY_DST }); device.queue.writeBuffer(ib, 0, indices);
  models.push({ vb, ib, count: indices.byteLength >> 2, Albedo: uploadImage(aw, ah, albedo, true), NormalMap: uploadImage(nw, nh, normal, false), MetalRough: uploadImage(mw, mh, mr, false) });
  return models.length - 1;
}
export function initBloom(vertexName, brightName, blurName, compName) {
  bloomBright = makePipe({ vs: vertexName, fs: brightName, withDepth: false });
  bloomBlur = makePipe({ vs: vertexName, fs: blurName, withDepth: false });
  bloomComp = makePipe({ vs: vertexName, fs: compName, withDepth: false });
  haveBloom = true;
}
export function initParticles(vertexName, fragNames, w, h, rgba) {
  rgba = rgba.slice();
  partPipes = fragNames.map(n => makePipe({ vs: vertexName, fs: n, depth: true, depthWrite: false, blend: BLEND_PREMUL }));
  partAtlas = uploadImage(w, h, rgba, false);
}
export function initUiAtlas(w, h, rgba) { rgba = rgba.slice(); uiAtlas = uploadImage(w, h, rgba, true); }
export function setParticles(data, counts) { data = data.slice(); counts = counts.slice(); if (data.byteLength) device.queue.writeBuffer(partBuf, 0, data); partCounts.set(counts); }

const RAW = new URLSearchParams(location.search).has('raw');
let rawPipe;
function blitRaw(pass, view) {
  if (!rawPipe) {
    const code = `@group(0) @binding(0) var t: texture_2d<f32>; @group(0) @binding(1) var s: sampler;
struct O { @builtin(position) p: vec4<f32>, @location(0) uv: vec2<f32> };
@vertex fn vs(@builtin(vertex_index) i: u32) -> O { var o: O; let x = f32((i << 1u) & 2u); let y = f32(i & 2u); o.p = vec4<f32>(x * 2.0 - 1.0, 1.0 - y * 2.0, 0.0, 1.0); o.uv = vec2<f32>(x, y); return o; }
@fragment fn fs(i: O) -> @location(0) vec4<f32> { return textureSample(t, s, i.uv); }`;
    const m = device.createShaderModule({ code });
    rawPipe = { pipe: device.createRenderPipeline({ layout: 'auto', vertex: { module: m, entryPoint: 'vs' }, fragment: { module: m, entryPoint: 'fs', targets: [{ format: fmt }] } }), smp: device.createSampler({ minFilter: 'linear', magFilter: 'linear' }) };
  }
  pass.setPipeline(rawPipe.pipe);
  pass.setBindGroup(0, device.createBindGroup({ layout: rawPipe.pipe.getBindGroupLayout(0), entries: [{ binding: 0, resource: view }, { binding: 1, resource: rawPipe.smp }] }));
  pass.draw(3);
}
let lastError = null;
export function draw(globals, verts, uiData, batches, instances, activeUlt, activeBackdrop, maskLo, maskHi, bloomOn, scale, iconMode) {
  fitCanvas(); if (!ocean) return;
  globals = globals.slice(); verts = verts.slice(); uiData = uiData.slice(); batches = batches.slice(); instances = instances.slice();
  scale = Math.min(1, Math.max(0.4, scale));
  ensureTargets(scale);
  device.queue.writeBuffer(uboBuf, 0, globals);
  const vcount = Math.min(verts.byteLength / 36 | 0, cfg.maxVerts); if (vcount) device.queue.writeBuffer(vertBuf, 0, verts, 0, vcount * 36);
  const ucount = Math.min(uiData.byteLength / 48 | 0, cfg.maxUi); if (ucount) device.queue.writeBuffer(uiBuf, 0, uiData, 0, ucount * 48);
  const icount = Math.min(instances.byteLength / (cfg.instFloats * 4) | 0, cfg.maxInst); if (icount) device.queue.writeBuffer(instBuf, 0, instances, 0, icount * cfg.instFloats * 4);

  const enc = device.createCommandEncoder();
  const clear = iconMode ? { r: 0, g: 1, b: 0, a: 1 } : { r: 0, g: 0, b: 0, a: 1 };
  const pass = enc.beginRenderPass({
    colorAttachments: [{ view: sceneView, clearValue: clear, loadOp: 'clear', storeOp: 'store' }],
    depthStencilAttachment: { view: depthView, depthClearValue: 1, depthLoadOp: 'clear', depthStoreOp: 'discard' },
  });
  pass.setViewport(0, 0, sw, sh, 0, 1);
  const haveBackdrop = activeBackdrop >= 0 && activeBackdrop < ultPipes.length;
  if (haveBackdrop) for (const P of ultPipes[activeBackdrop]) drawWith(pass, P, 3);
  else if (!iconMode) drawWith(pass, ocean, 3);
  if (vcount) drawWith(pass, ships, vcount);
  if (batches.length) {
    pass.setPipeline(modelsPipe.pipe);
    for (let i = 0; i < batches.length; i += 3) {
      const m = models[batches[i]], n = batches[i + 2]; if (!m || n <= 0) continue;
      setGroups(pass, modelsPipe.L, { Verts: m.vb, Albedo: m.Albedo, NormalMap: m.NormalMap, MetalRough: m.MetalRough });
      pass.setIndexBuffer(m.ib, 'uint32'); pass.drawIndexed(m.count, n, 0, 0, batches[i + 1]);
    }
  }
  if (partPipes.length) {
    let offs = [], o = 0; for (let k = 0; k < 10; k++) { offs[k] = o; o += partCounts[k]; }
    if (o) for (const k of PART_ORDER) if (partCounts[k]) drawWith(pass, partPipes[k], 6, partCounts[k], 0, offs[k], { Atlas: partAtlas });
  }
  if (activeUlt >= 0 && activeUlt < ultPipes.length) {
    const mask = [maskLo >>> 0, maskHi >>> 0]; let li = 0;
    for (const P of ultPipes[activeUlt]) { if ((mask[li >> 5] >>> (li & 31) & 1) !== 0) drawWith(pass, P, 3); li++; }
  }
  pass.end();

  const bloom = haveBloom && !iconMode && bloomOn;
  if (bloom) {
    for (const [P, target, src] of [[bloomBright, bloomAV, sceneView], [bloomBlur, bloomBV, bloomAV]]) {
      const bp = enc.beginRenderPass({ colorAttachments: [{ view: target, loadOp: 'clear', clearValue: { r: 0, g: 0, b: 0, a: 1 }, storeOp: 'store' }] });
      bp.setViewport(0, 0, bw, bh, 0, 1);
      drawWith(bp, P, 3, 1, 0, 0, { Src: src }); bp.end();
    }
  }
  const fp = enc.beginRenderPass({ colorAttachments: [{ view: ctx.getCurrentTexture().createView(), clearValue: { r: 0, g: 0, b: 0, a: 1 }, loadOp: 'clear', storeOp: 'store' }] });
  fp.setViewport(0, 0, W, H, 0, 1);
  if (RAW) blitRaw(fp, sceneView); else if (haveBloom) drawWith(fp, bloomComp, 3, 1, 0, 0, { Scene: sceneView, Bloom: bloom ? bloomBV : sceneView });
  if (ucount) drawWith(fp, ui, ucount * 6, 1, 0, 0, { Icons: uiAtlas ?? dummyTex });
  fp.end();
  device.queue.submit([enc.finish()]);
}
