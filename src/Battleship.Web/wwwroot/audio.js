// WebAudio output for the game mixer: C# pushes interleaved stereo float32 at 44.1 kHz, a ScriptProcessor drains the queue.
let ctx = null, node = null, queue = [], head = 0, queuedFrames = 0;
export function audioOpen() {
  if (ctx) return true;
  ctx = new AudioContext({ sampleRate: 44100, latencyHint: 'interactive' });
  node = ctx.createScriptProcessor(2048, 0, 2);
  node.onaudioprocess = e => {
    const l = e.outputBuffer.getChannelData(0), r = e.outputBuffer.getChannelData(1);
    let i = 0;
    while (i < l.length) {
      if (!queue.length) { l.fill(0, i); r.fill(0, i); break; }
      const c = queue[0]; const frames = (c.length >> 1) - head; const n = Math.min(frames, l.length - i);
      for (let k = 0; k < n; k++) { l[i + k] = c[(head + k) * 2]; r[i + k] = c[(head + k) * 2 + 1]; }
      i += n; head += n; queuedFrames -= n;
      if (head >= (c.length >> 1)) { queue.shift(); head = 0; }
    }
  };
  node.connect(ctx.destination);
  const resume = () => { if (ctx.state !== 'running') ctx.resume(); };
  for (const ev of ['pointerdown', 'keydown', 'touchend']) addEventListener(ev, resume, { passive: true });
  return true;
}
export function audioPut(bytes) {
  const f = new Float32Array(bytes.slice().buffer);   // copy: the view is only valid during the call
  queue.push(f); queuedFrames += f.length >> 1;
  if (queuedFrames > 44100) { queue = []; head = 0; queuedFrames = 0; }   // never let latency grow
}
export function audioQueued() { return queuedFrames * 8; }
