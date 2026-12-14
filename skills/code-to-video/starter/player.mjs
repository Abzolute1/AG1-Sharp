// The film player (code-to-video skill). It is given with the workspace and must not be changed.
//
// Plays film/film.mjs in real time on a canvas scaled to the window, with play/pause (button or Space), a scrubber
// (or the arrow keys, one frame at a time), the current scene's name and the time.
// window.showFrame(N) pauses and draws frame N, and answers { frame, time, scene, frames } (or { error } when the
// film could not be loaded or drawn): that is how a tool looks at one frame.
// With ?frame=N in the address it renders exactly frame N once at 1280x720, sets window.__frameReady = true and does
// nothing else (the renderer uses this). A load or render error is shown on the page and kept in window.__frameError.
// For a 3D film (one drawn by the kit's stage3d) showFrame's answer also has look3d: { webgl, subject, problems },
// the checks only pixels can make (window.__look3d with ?frame=N).

// Until the film has loaded, showFrame says why it cannot show a frame instead of being missing.
window.showFrame = () => ({ error: window.__frameError || 'the film is still loading; try again in a moment' });

const canvas = document.getElementById('film');
const ctx = canvas.getContext('2d');
const playButton = document.getElementById('play');
const scrub = document.getElementById('scrub');
const sceneLabel = document.getElementById('scene');
const timeLabel = document.getElementById('time');
const errorBox = document.getElementById('error');
const params = new URLSearchParams(location.search);
const stillFrame = params.has('frame') ? Number(params.get('frame')) : null;

function showError(message) {
  window.__frameError = String(message);
  errorBox.textContent = String(message);
  errorBox.style.display = 'block';
}

function resetContext(width, height) {
  if (typeof ctx.reset === 'function') ctx.reset();
  else {
    ctx.setTransform(1, 0, 0, 1, 0, 0);
    ctx.globalAlpha = 1;
    ctx.globalCompositeOperation = 'source-over';
    ctx.filter = 'none';
    ctx.shadowBlur = 0;
    ctx.shadowColor = 'rgba(0, 0, 0, 0)';
    ctx.setLineDash([]);
  }
  ctx.fillStyle = '#000000';
  ctx.fillRect(0, 0, width, height);
}

async function main() {
  let film;
  try {
    film = await import('./film/film.mjs');
  } catch (error) {
    showError(`film/film.mjs could not be loaded:\n${error && error.stack ? error.stack : error}`);
    return;
  }
  const { meta, scenes, renderFrame } = film;
  if (!meta || !Array.isArray(scenes) || typeof renderFrame !== 'function') {
    showError('film/film.mjs must export meta, scenes and renderFrame (see CONTRACT.md).');
    return;
  }
  const width = meta.width || 1280;
  const height = meta.height || 720;
  const fps = meta.fps || 30;
  const total = Math.round(meta.duration * fps);
  canvas.width = width;
  canvas.height = height;
  window.__film = { meta, scenes: scenes.map((s) => ({ name: s.name, start: s.start, end: s.end })), total };

  function draw(frame) {
    resetContext(width, height);
    window.__film3d = undefined;
    try {
      renderFrame(ctx, frame / fps);
      return true;
    } catch (error) {
      showError(`renderFrame failed at frame ${frame} (t=${(frame / fps).toFixed(3)} s):\n${error && error.stack ? error.stack : error}`);
      return false;
    }
  }

  // For a 3D film (the kit's stage drew this frame and left window.__film3d): what only the pixels show. The frame
  // is not blank or all one colour, the subject is lit and shaded, and the frame does not cut it off.
  function look3d() {
    const info = window.__film3d;
    if (!info) return null;
    const problems = [];
    if (!info.webgl) problems.push(`WebGL is not available in this browser, so the frame shows the kit's flat stand-in, not the rendered 3D picture${window.__film3dError ? ` (${window.__film3dError.split('\n')[0]})` : ''}`);
    const data = ctx.getImageData(0, 0, width, height).data;
    const lum = (i) => {
      const lin = (v) => { const c = v / 255; return c <= 0.04045 ? c / 12.92 : Math.pow((c + 0.055) / 1.055, 2.4); };
      return 0.2126 * lin(data[i]) + 0.7152 * lin(data[i + 1]) + 0.0722 * lin(data[i + 2]);
    };
    // The whole frame, every 4th pixel each way.
    const colours = new Map();
    let n = 0, sum = 0, sum2 = 0;
    for (let y = 0; y < height; y += 4) {
      for (let x = 0; x < width; x += 4) {
        const i = (y * width + x) * 4;
        const key = (data[i] >> 3) << 10 | (data[i + 1] >> 3) << 5 | (data[i + 2] >> 3);
        colours.set(key, (colours.get(key) || 0) + 1);
        const l = lum(i); n += 1; sum += l; sum2 += l * l;
      }
    }
    const top = Math.max(...colours.values()) / n;
    const spread = Math.sqrt(Math.max(0, sum2 / n - (sum / n) ** 2));
    if (top > 0.97 || spread < 0.004) problems.push(`the frame is blank or nearly one colour (${Math.round(top * 100)} % of it is one colour)`);
    const s = info.subject;
    if (s) {
      if (s.behind) problems.push('part of the subject is behind the camera');
      const cutBy = [['left', -s.x0], ['top', -s.y0], ['right', s.x1 - width], ['bottom', s.y1 - height]].filter(([, d]) => d > 1);
      for (const [edge, d] of cutBy) problems.push(`the frame cuts the subject off at the ${edge} edge (${Math.round(d)} px of it outside)`);
      // Inside the subject's box, outside the labels: the brightest and darkest tenth.
      const x0 = Math.max(0, Math.floor(s.x0)), x1 = Math.min(width, Math.ceil(s.x1)), y0 = Math.max(0, Math.floor(s.y0)), y1 = Math.min(height, Math.ceil(s.y1));
      const inLabel = (x, y) => (info.labels || []).some((b) => x >= b.x0 && x <= b.x1 && y >= b.y0 && y <= b.y1);
      const ls = [];
      for (let y = y0; y < y1; y += 3) for (let x = x0; x < x1; x += 3) if (!inLabel(x, y)) ls.push(lum((y * width + x) * 4));
      if (ls.length > 50) {
        ls.sort((a, b) => a - b);
        const p10 = ls[Math.floor(ls.length * 0.1)], p90 = ls[Math.floor(ls.length * 0.9)];
        if (p90 < 0.06) problems.push(`the subject is dark: its brightest tenth is at ${(p90 * 100).toFixed(1)} % luminance (want 6 % or more); is it lit?`);
        else if (p90 - p10 < 0.02) problems.push(`the subject looks flat: its shading spans only ${((p90 - p10) * 100).toFixed(1)} % luminance`);
      }
    }
    return { webgl: !!info.webgl, subject: s || null, problems };
  }

  if (stillFrame !== null) {
    document.body.classList.add('still');
    if (!Number.isInteger(stillFrame) || stillFrame < 0 || stillFrame >= total) {
      showError(`?frame=${params.get('frame')} is not a frame of this film (0 to ${total - 1}).`);
      return;
    }
    if (document.fonts && document.fonts.ready) await document.fonts.ready;
    if (draw(stillFrame)) window.__look3d = look3d();
    window.__frameReady = true;
    return;
  }

  // Interactive player.
  scrub.max = String(total - 1);
  let frame = 0;
  let playing = false;
  let startedAt = 0;
  let startFrame = 0;

  function fit() {
    const stage = document.getElementById('stage');
    const scale = Math.min((stage.clientWidth - 32) / width, (stage.clientHeight - 32) / height);
    canvas.style.width = `${Math.max(1, Math.floor(width * scale))}px`;
    canvas.style.height = `${Math.max(1, Math.floor(height * scale))}px`;
  }

  function label() {
    const t = frame / fps;
    const scene = scenes.find((s) => t >= s.start && t < s.end) || scenes[scenes.length - 1];
    sceneLabel.textContent = scene ? scene.name : '';
    timeLabel.textContent = `${t.toFixed(2)} / ${meta.duration.toFixed(2)} s  ·  ${frame}`;
    scrub.value = String(frame);
  }

  function show(n) {
    frame = Math.max(0, Math.min(total - 1, n));
    draw(frame);
    label();
  }

  function tick(now) {
    if (!playing) return;
    const n = startFrame + Math.floor(((now - startedAt) / 1000) * fps);
    if (n >= total) {
      startedAt = now;
      startFrame = 0;
      show(0);
    } else if (n !== frame) {
      show(n);
    }
    requestAnimationFrame(tick);
  }

  function setPlaying(on) {
    playing = on;
    playButton.textContent = on ? 'Pause' : 'Play';
    if (on) {
      if (frame >= total - 1) frame = 0;
      startedAt = performance.now();
      startFrame = frame;
      requestAnimationFrame(tick);
    }
  }

  playButton.addEventListener('click', () => setPlaying(!playing));
  scrub.addEventListener('input', () => { setPlaying(false); show(Number(scrub.value)); });
  // For looking at one frame from a tool: pauses, draws frame n and says where that is in the film.
  window.showFrame = (n) => {
    setPlaying(false);
    window.__frameError = undefined;
    errorBox.style.display = 'none';
    show(Number(n) || 0);
    const t = frame / fps;
    const scene = scenes.find((s) => t >= s.start && t < s.end) || scenes[scenes.length - 1];
    const answer = { frame, time: Number(t.toFixed(3)), scene: scene ? scene.name : null, frames: total };
    if (window.__frameError) answer.error = window.__frameError;
    else {
      const look = look3d();
      if (look) answer.look3d = look;
    }
    return answer;
  };
  window.addEventListener('keydown', (event) => {
    if (event.code === 'Space') { event.preventDefault(); setPlaying(!playing); }
    else if (event.code === 'ArrowRight') { setPlaying(false); show(frame + (event.shiftKey ? fps : 1)); }
    else if (event.code === 'ArrowLeft') { setPlaying(false); show(frame - (event.shiftKey ? fps : 1)); }
  });
  window.addEventListener('resize', fit);
  fit();
  show(0);
}

main().catch((error) => showError(error && error.stack ? error.stack : error));
