"use strict";

(() => {
  const bgCanvas = document.getElementById("bg-canvas");
  const bgCtx = bgCanvas.getContext("2d", { alpha: false });
  const glCanvas = document.getElementById("gl-canvas");
  const textOverlay = document.getElementById("text-overlay");
  const bgmEl = document.getElementById("bgm");

  const RAW_BINS = 128;
  const RING_BARS = 64;
  const rawAudio = new Float32Array(RAW_BINS);
  const smoothAudio = new Float32Array(RAW_BINS);
  const ringBins = new Float32Array(RING_BARS);

  const state = {
    playSound: true,
    soundVolume: 0.35,
    audioSensitivity: 1.0,
    isPaused: false,
    userProps: {}
  };

  let config = null;
  let audioBass = 0;
  let audioMid = 0;
  let hasLiveAudio = false;
  let lastAudioTime = 0;
  let accentOverride = null;

  // Web Audio API (AnalyserNode before GainNode so attenuation preserves FFT reactivity)
  let audioCtx = null;
  let analyser = null;
  let gainNode = null;
  let bgmSourceConnected = false;
  const bgmFreqBytes = new Uint8Array(RAW_BINS);

  const urlParams = new URLSearchParams(window.location.search);
  const demoMode = urlParams.get("demo") === "1";

  function computeOutputGain(volNorm) {
    const v = Math.max(0, Math.min(1, volNorm));
    return v <= 0 ? 0 : Math.pow(v, 1.35) * 0.85;
  }

  function applyBgmVolume() {
    if (!bgmEl) return;
    const g = computeOutputGain(state.soundVolume);
    if (bgmSourceConnected && gainNode) {
      bgmEl.volume = 1.0;
      gainNode.gain.value = g;
    } else {
      bgmEl.volume = g;
    }
  }

  function ensureWebAudioAnalyser() {
    if (bgmSourceConnected || !bgmEl || !bgmEl.src) return;
    const AC = window.AudioContext || window.webkitAudioContext;
    if (!AC) return;
    if (!audioCtx) {
      audioCtx = new AC();
      analyser = audioCtx.createAnalyser();
      analyser.fftSize = RAW_BINS * 2;
      analyser.smoothingTimeConstant = 0.65;
      gainNode = audioCtx.createGain();
      gainNode.gain.value = computeOutputGain(state.soundVolume);
    }
    const connectSource = () => {
      if (bgmSourceConnected || audioCtx.state !== "running") return;
      try {
        const src = audioCtx.createMediaElementSource(bgmEl);
        src.connect(analyser);
        analyser.connect(gainNode);
        gainNode.connect(audioCtx.destination);
        bgmSourceConnected = true;
        applyBgmVolume();
      } catch (_) {}
    };
    if (audioCtx.state === "running") {
      connectSource();
    } else {
      audioCtx.resume().then(connectSource).catch(() => {});
    }
  }

  function syncBgmPlayback() {
    if (!bgmEl || !bgmEl.src) return;
    applyBgmVolume();
    if (state.playSound && !state.isPaused) {
      ensureWebAudioAnalyser();
      if (bgmEl.paused) bgmEl.play().catch(() => {});
    } else if (!bgmEl.paused) {
      bgmEl.pause();
    }
  }

  if (bgmEl) {
    bgmEl.addEventListener("play", () => {
      if (!state.playSound || state.isPaused) bgmEl.pause();
      else ensureWebAudioAnalyser();
    });
    window.addEventListener("pointerdown", syncBgmPlayback, { passive: true });
  }

  function hexToRgbNorm(hex) {
    const clean = String(hex || "").replace("#", "").trim();
    if (clean.length === 6) {
      const r = parseInt(clean.slice(0, 2), 16) / 255;
      const g = parseInt(clean.slice(2, 4), 16) / 255;
      const b = parseInt(clean.slice(4, 6), 16) / 255;
      if (!Number.isNaN(r) && !Number.isNaN(g) && !Number.isNaN(b)) return [r, g, b];
    }
    return null;
  }

  function isVisible(visibleProp, defaultVal) {
    if (!visibleProp) return defaultVal !== false;
    if (Object.prototype.hasOwnProperty.call(state.userProps, visibleProp)) {
      return Boolean(state.userProps[visibleProp]);
    }
    return defaultVal !== false;
  }

  // === Lively Wallpaper Listeners ===
  window.livelyPropertyListener = function (name, val) {
    if (name === "playSound") {
      state.playSound = Boolean(val);
      syncBgmPlayback();
      return;
    }
    if (name === "soundVolume") {
      state.soundVolume = Math.max(0, Math.min(1, Number(val) / 100));
      applyBgmVolume();
      return;
    }
    if (name === "audioSensitivity") {
      state.audioSensitivity = Math.max(0.1, Number(val) / 100);
      return;
    }
    if (name === "accentColor") {
      accentOverride = hexToRgbNorm(val);
      refreshTexts();
      rebuildTintedNoteSheets();
      return;
    }
    state.userProps[name] = val;
    refreshTexts();
  };

  window.livelyAudioListener = function (audioArray) {
    if (!Array.isArray(audioArray) && !(audioArray instanceof Float32Array)) return;
    const len = audioArray.length;
    if (len === 0) return;
    let energy = 0;
    for (let i = 0; i < RAW_BINS; i++) {
      const idx = Math.min(len - 1, Math.floor((i / RAW_BINS) * len));
      const v = Math.max(0, Math.min(1.5, Number(audioArray[idx]) || 0));
      rawAudio[i] = v;
      energy += v;
    }
    if (energy > 0.0005) {
      hasLiveAudio = true;
      lastAudioTime = performance.now();
    }
  };

  window.livelyWallpaperPlaybackChanged = function (data) {
    try {
      const obj = typeof data === "string" ? JSON.parse(data) : data;
      state.isPaused = Boolean(obj && obj.IsPaused);
      syncBgmPlayback();
    } catch (_) {}
  };

  // === Viewport & Metrics ===
  let viewW = window.innerWidth || 1920;
  let viewH = window.innerHeight || 1080;
  let dpr = Math.min(window.devicePixelRatio || 1, 2);

  function getMetrics() {
    const refW = config ? config.orthoWidth : 1920;
    const refH = config ? config.orthoHeight : 1080;
    const scale = Math.max(viewW / refW, viewH / refH);
    const offsetX = (viewW - refW * scale) * 0.5;
    const offsetY = (viewH - refH * scale) * 0.5;
    return { refW, refH, scale, offsetX, offsetY };
  }

  function weToScreen(weX, weY, m) {
    return {
      x: m.offsetX + weX * m.scale,
      y: m.offsetY + (m.refH - weY) * m.scale
    };
  }

  function resizeCanvases() {
    viewW = window.innerWidth || 1920;
    viewH = window.innerHeight || 1080;
    dpr = Math.min(window.devicePixelRatio || 1, 2);

    bgCanvas.width = Math.max(1, Math.floor(viewW * dpr));
    bgCanvas.height = Math.max(1, Math.floor(viewH * dpr));
    bgCtx.setTransform(dpr, 0, 0, dpr, 0, 0);

    glCanvas.width = Math.max(1, Math.floor(viewW * dpr));
    glCanvas.height = Math.max(1, Math.floor(viewH * dpr));
    layoutTexts();
  }

  // === Text / Clock / Date Overlay ===
  const textEls = [];
  const DAYS_FULL = ["S U N D A Y", "M O N D A Y", "T U E S D A Y", "W E D N E S D A Y", "T H U R S D A Y", "F R I D A Y", "S A T U R D A Y"];
  const DAYS_ABBR = ["S U N", "M O N", "T U E", "W E D", "T H U", "F R I", "S A T"];
  const MONTHS_ABBR = ["JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC"];
  const MONTHS_FULL = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];

  function pad2(n) { return n < 10 ? "0" + n : String(n); }

  function buildTextNodes() {
    textOverlay.innerHTML = "";
    textEls.length = 0;
    if (!config || !Array.isArray(config.texts)) return;

    for (const t of config.texts) {
      const el = document.createElement("div");
      el.className = "scene-text";
      if (t.fontFamily) el.style.fontFamily = `"${t.fontFamily}", sans-serif`;
      textOverlay.appendChild(el);
      textEls.push({ spec: t, el });
    }
    layoutTexts();
    refreshTexts();
  }

  function layoutTexts() {
    if (!config) return;
    const m = getMetrics();
    for (const item of textEls) {
      const pos = weToScreen(item.spec.origin[0], item.spec.origin[1], m);
      item.el.style.left = `${pos.x}px`;
      item.el.style.top = `${pos.y}px`;
      const pxSize = Math.max(11, item.spec.fontSizePx * m.scale);
      item.el.style.fontSize = `${pxSize}px`;
      if (item.spec.mode === "day") {
        item.el.style.letterSpacing = "0.16em";
      } else if (item.spec.mode === "date") {
        item.el.style.letterSpacing = "0.2em";
      } else if (item.spec.mode === "clock") {
        item.el.style.letterSpacing = "0.14em";
      }
    }
  }

  function refreshTexts() {
    if (!config) return;
    const now = new Date();
    const use24hProp = Object.prototype.hasOwnProperty.call(state.userProps, "use24hFormat")
      ? Boolean(state.userProps.use24hFormat) : null;
    const showSecProp = Object.prototype.hasOwnProperty.call(state.userProps, "showSeconds")
      ? Boolean(state.userProps.showSeconds) : null;

    for (const item of textEls) {
      const s = item.spec;
      const vis = isVisible(s.visibleProp, s.visibleDefault);
      item.el.classList.toggle("hidden", !vis);

      const rgb = accentOverride || s.color || [0.243, 0.961, 0.945];
      const r = Math.round(rgb[0] * 255);
      const g = Math.round(rgb[1] * 255);
      const b = Math.round(rgb[2] * 255);
      item.el.style.color = `rgb(${r},${g},${b})`;
      item.el.style.textShadow = `0 0 10px rgba(${r},${g},${b},0.72), 0 0 26px rgba(${r},${g},${b},0.35)`;

      if (s.mode === "clock") {
        const use24 = use24hProp !== null ? use24hProp : Boolean(s.use24h);
        const showSec = showSecProp !== null ? showSecProp : Boolean(s.showSeconds);
        let h = now.getHours();
        if (!use24) {
          h %= 12;
          if (h === 0) h = 12;
        }
        const delim = s.delimiter || ":";
        let txt = `-${pad2(h)}${delim}${pad2(now.getMinutes())}-`;
        if (showSec) txt = `-${pad2(h)}${delim}${pad2(now.getMinutes())}${delim}${pad2(now.getSeconds())}-`;
        item.el.textContent = txt;
      } else if (s.mode === "day") {
        if (s.showDay === false) {
          item.el.textContent = `${now.getDate()}/${now.getMonth() + 1}/${now.getFullYear()}`;
        } else {
          item.el.textContent = s.dayFormat === "abbr" ? DAYS_ABBR[now.getDay()] : DAYS_FULL[now.getDay()];
        }
      } else if (s.mode === "date") {
        const mon = s.monthFormat === "full"
          ? MONTHS_FULL[now.getMonth()]
          : s.monthFormat === "numeric"
            ? String(now.getMonth() + 1)
            : MONTHS_ABBR[now.getMonth()];
        item.el.textContent = `${now.getDate()} ${mon} ${now.getFullYear()}`;
      } else {
        item.el.textContent = s.text || "";
      }
    }
  }

  // === Particles ===
  const particleSystems = [];
  const tintedSheets = new Map();

  function rebuildTintedNoteSheets() {
    for (const sys of particleSystems) {
      if (sys.spec.preset === "notes" && sys.rawImg && sys.rawImg.complete) {
        tintedSheets.set(sys.spec.texture, tintImage(sys.rawImg, accentOverride || sys.spec.color));
      }
    }
  }

  function tintImage(img, rgb) {
    const c = document.createElement("canvas");
    c.width = img.naturalWidth;
    c.height = img.naturalHeight;
    const ctx = c.getContext("2d");
    ctx.drawImage(img, 0, 0);
    ctx.globalCompositeOperation = "source-in";
    ctx.fillStyle = `rgb(${Math.round(rgb[0] * 255)}, ${Math.round(rgb[1] * 255)}, ${Math.round(rgb[2] * 255)})`;
    ctx.fillRect(0, 0, c.width, c.height);
    return c;
  }

  function initParticleSystems(loadedImgs) {
    particleSystems.length = 0;
    if (!config || !Array.isArray(config.particles)) return;
    for (const spec of config.particles) {
      const items = [];
      const count = spec.preset === "stars" ? 90 : spec.preset === "flare" ? 24 : 14;
      for (let i = 0; i < count; i++) {
        items.push(spawnParticle(spec, true));
      }
      const rawImg = spec.texture ? loadedImgs.get(spec.texture) || null : null;
      if (spec.preset === "notes" && rawImg) {
        tintedSheets.set(spec.texture, tintImage(rawImg, accentOverride || spec.color));
      }
      particleSystems.push({ spec, items, rawImg });
    }
  }

  function spawnParticle(spec, randomAge) {
    const refW = config.orthoWidth || 3840;
    const refH = config.orthoHeight || 2160;
    if (spec.preset === "stars") {
      const life = 4 + Math.random() * 5;
      return {
        x: Math.random() * refW,
        y: Math.random() * refH,
        vx: (Math.random() - 0.5) * 35,
        vy: (Math.random() - 0.5) * 35,
        size: 16 + Math.random() * 30,
        twinkle: 1.5 + Math.random() * 2.5,
        phase: Math.random() * Math.PI * 2,
        age: randomAge ? Math.random() * life : 0,
        life
      };
    }
    if (spec.preset === "strings") {
      const life = 3.2 + Math.random() * 2.8;
      const speed = 280 + Math.random() * 320;
      const angle = 2.36 + (Math.random() - 0.5) * 0.16;
      return {
        x: refW * 0.35 + Math.random() * refW * 0.72,
        y: -180 + Math.random() * refH * 0.78,
        vx: Math.cos(angle) * speed,
        vy: Math.sin(angle) * speed,
        length: 340 + Math.random() * 500,
        width: 4 + Math.random() * 9,
        alpha: 0.12 + Math.random() * 0.2,
        wobbleAmp: 12 + Math.random() * 24,
        wobbleFreq: 1.5 + Math.random() * 1.8,
        phase: Math.random() * Math.PI * 2,
        age: randomAge ? Math.random() * life : 0,
        life
      };
    }
    if (spec.preset === "notes") {
      const life = 5.5 + Math.random() * 4.5;
      const count = spec.sheetCount || 41;
      return {
        frame: Math.floor(Math.random() * count),
        x: spec.origin[0] - 800 + Math.random() * 1100,
        y: Math.max(80, spec.origin[1] - 200) + Math.random() * 800,
        vx: -90 - Math.random() * 115,
        vy: 85 + Math.random() * 120,
        size: 46 + Math.random() * 52,
        rot: (Math.random() - 0.5) * 0.7,
        vRot: (Math.random() - 0.5) * 0.4,
        oscAmp: 14 + Math.random() * 24,
        oscFreq: 1.2 + Math.random() * 1.4,
        phase: Math.random() * Math.PI * 2,
        age: randomAge ? Math.random() * life : 0,
        life
      };
    }
    // flare / smoke
    const life = 6 + Math.random() * 5;
    return {
      x: spec.origin[0] - 500 + Math.random() * 1200,
      y: spec.origin[1] + Math.random() * 1200,
      vx: -18 + Math.random() * 44,
      vy: 45 + Math.random() * 65,
      size: 620 + Math.random() * 720,
      alpha: 0.1 + Math.random() * 0.15,
      age: randomAge ? Math.random() * life : 0,
      life
    };
  }

  function drawBackground2D(dt, timeSec, m) {
    const cc = (config && config.clearColor) || [0, 0, 0];
    bgCtx.globalCompositeOperation = "source-over";
    bgCtx.fillStyle = `rgb(${Math.round(cc[0] * 255)}, ${Math.round(cc[1] * 255)}, ${Math.round(cc[2] * 255)})`;
    bgCtx.fillRect(0, 0, viewW, viewH);

    // Draw solid layers (e.g. black backdrop in WE scenes)
    for (const layer of (config.imageLayers || [])) {
      if (layer.kind !== "solid") continue;
      if (!isVisible(layer.visibleProp, layer.visibleDefault)) continue;
      const sc = layer.color || [0, 0, 0];
      const pos = weToScreen(layer.origin[0], layer.origin[1], m);
      const w = (layer.size[0] * (layer.scale ? layer.scale[0] : 1)) * m.scale;
      const h = (layer.size[1] * (layer.scale ? layer.scale[1] : 1)) * m.scale;
      bgCtx.fillStyle = `rgb(${Math.round(sc[0] * 255)}, ${Math.round(sc[1] * 255)}, ${Math.round(sc[2] * 255)})`;
      bgCtx.fillRect(pos.x - w * 0.5, pos.y - h * 0.5, w, h);
    }

    // Optional bottom audio bars if configured
    for (const layer of (config.imageLayers || [])) {
      if (layer.kind === "audioBars" && isVisible(layer.visibleProp, layer.visibleDefault)) {
        const barsCfg = (layer.effects && layer.effects.bars) || {};
        const barCount = barsCfg.barCount || 148;
        const spacing = barsCfg.barSpacing ?? 0.69;
        const rgb = accentOverride || barsCfg.barColor || [0.255, 0.965, 0.953];
        const r = Math.round(rgb[0] * 255);
        const g = Math.round(rgb[1] * 255);
        const b = Math.round(rgb[2] * 255);
        bgCtx.save();
        bgCtx.globalCompositeOperation = "lighter";
        const stepW = viewW / barCount;
        const barW = Math.max(1.5, stepW * (1 - spacing) * 1.9);
        const maxH = viewH * 0.3;
        for (let i = 0; i < barCount; i++) {
          const binF = (i / Math.max(1, barCount - 1)) * 76;
          const b0 = Math.min(RAW_BINS - 1, Math.floor(binF));
          const b1 = Math.min(RAW_BINS - 1, b0 + 1);
          const amp = (smoothAudio[b0] * (1 - (binF - b0)) + smoothAudio[b1] * (binF - b0)) * state.audioSensitivity;
          const h = Math.min(maxH, Math.max(2, amp * maxH * 1.35));
          const x = i * stepW + (stepW - barW) * 0.5;
          const y = viewH - h;
          const grad = bgCtx.createLinearGradient(0, viewH, 0, y);
          grad.addColorStop(0, `rgba(${r},${g},${b},0.92)`);
          grad.addColorStop(1, `rgba(${r},${g},${b},0.25)`);
          bgCtx.fillStyle = grad;
          bgCtx.fillRect(x, y, barW, h);
        }
        bgCtx.restore();
      }
    }

    bgCtx.save();
    bgCtx.globalCompositeOperation = "lighter";

    for (const sys of particleSystems) {
      const spec = sys.spec;
      if (!isVisible(spec.visibleProp, spec.visibleDefault)) continue;
      const rgb = accentOverride || spec.color || [0.3, 0.95, 0.95];
      const r = Math.round(rgb[0] * 255);
      const g = Math.round(rgb[1] * 255);
      const b = Math.round(rgb[2] * 255);

      if (spec.preset === "flare") {
        const pos = weToScreen(spec.origin[0], spec.origin[1] + 650, m);
        const rad = 1100 * m.scale;
        const aura = bgCtx.createRadialGradient(pos.x, pos.y, 10, pos.x, pos.y, rad);
        const s = 0.2 + audioBass * 0.14;
        aura.addColorStop(0, `rgba(${r},${g},${b},${s})`);
        aura.addColorStop(0.5, `rgba(${r},${g},${b},${s * 0.35})`);
        aura.addColorStop(1, "rgba(0,0,0,0)");
        bgCtx.fillStyle = aura;
        bgCtx.fillRect(0, 0, viewW, viewH);
      }

      if (spec.preset === "strings") {
        const beamAlpha = 0.08 + audioBass * 0.08;
        bgCtx.lineCap = "round";
        for (let k = 0; k < 3; k++) {
          const shift = (k - 1) * 145 * m.scale;
          const x1 = m.offsetX - 80 * m.scale + shift;
          const y1 = m.offsetY + 260 * m.scale + shift * 0.35;
          const grad = bgCtx.createLinearGradient(x1, y1, x1 + 1750 * m.scale, y1 + 1750 * m.scale);
          grad.addColorStop(0, `rgba(${r},${g},${b},${beamAlpha * 1.4})`);
          grad.addColorStop(0.65, `rgba(${r},${g},${b},${beamAlpha * 0.5})`);
          grad.addColorStop(1, "rgba(0,0,0,0)");
          bgCtx.strokeStyle = grad;
          bgCtx.lineWidth = (28 - k * 5) * m.scale;
          bgCtx.beginPath();
          bgCtx.moveTo(x1, y1);
          bgCtx.lineTo(x1 + 1750 * m.scale, y1 + 1750 * m.scale);
          bgCtx.stroke();
        }
      }

      for (let i = 0; i < sys.items.length; i++) {
        let p = sys.items[i];
        const boost = spec.preset === "stars" ? 1 : (1 + audioBass * 0.8);
        p.age += dt * boost;
        if (p.age >= p.life) p = sys.items[i] = spawnParticle(spec, false);

        if (spec.preset === "flare") {
          p.x += p.vx * dt;
          p.y += p.vy * dt;
          const fade = Math.sin((p.age / p.life) * Math.PI);
          const a = p.alpha * fade * (0.85 + audioBass * 0.45);
          if (a <= 0.005) continue;
          const pos = weToScreen(p.x, p.y, m);
          const rad = p.size * 0.5 * m.scale;
          const grad = bgCtx.createRadialGradient(pos.x, pos.y, 4, pos.x, pos.y, rad);
          grad.addColorStop(0, `rgba(${r},${g},${b},${a})`);
          grad.addColorStop(0.45, `rgba(${r},${g},${b},${a * 0.4})`);
          grad.addColorStop(1, "rgba(0,0,0,0)");
          bgCtx.fillStyle = grad;
          bgCtx.beginPath();
          bgCtx.arc(pos.x, pos.y, rad, 0, Math.PI * 2);
          bgCtx.fill();
        } else if (spec.preset === "strings") {
          p.x += p.vx * dt;
          p.y += p.vy * dt;
          const fade = Math.sin((p.age / p.life) * Math.PI);
          const a = p.alpha * fade * (0.7 + audioBass * 0.8);
          if (a <= 0.005) continue;
          const head = weToScreen(p.x, p.y, m);
          const len = Math.hypot(p.vx, p.vy) || 1;
          const ux = p.vx / len;
          const uy = -p.vy / len;
          const tailX = head.x - ux * p.length * m.scale;
          const tailY = head.y - uy * p.length * m.scale;
          const midX = (head.x + tailX) * 0.5 + Math.sin(timeSec * p.wobbleFreq + p.phase) * p.wobbleAmp * m.scale;
          const midY = (head.y + tailY) * 0.5 + Math.cos(timeSec * p.wobbleFreq + p.phase) * p.wobbleAmp * m.scale;
          const grad = bgCtx.createLinearGradient(tailX, tailY, head.x, head.y);
          grad.addColorStop(0, "rgba(0,0,0,0)");
          grad.addColorStop(0.55, `rgba(${r},${g},${b},${a * 0.72})`);
          grad.addColorStop(1, `rgba(${r},${g},${b},${a * 0.95})`);
          bgCtx.strokeStyle = grad;
          bgCtx.lineWidth = p.width * m.scale * (1 + audioBass * 0.35);
          bgCtx.beginPath();
          bgCtx.moveTo(tailX, tailY);
          bgCtx.quadraticCurveTo(midX, midY, head.x, head.y);
          bgCtx.stroke();
        } else if (spec.preset === "notes") {
          const sheet = tintedSheets.get(spec.texture);
          if (!sheet) continue;
          p.x += (p.vx + Math.sin(timeSec * p.oscFreq + p.phase) * p.oscAmp) * dt;
          p.y += p.vy * dt;
          p.rot += p.vRot * dt;
          const tNorm = p.age / p.life;
          const fade = Math.min(1, tNorm / 0.18) * Math.min(1, (1 - tNorm) / 0.25);
          const a = 0.72 * fade * (0.8 + audioBass * 0.55);
          if (a <= 0.01) continue;
          const cols = spec.sheetCols || 13;
          const cellW = (spec.cellSize && spec.cellSize[0]) || 130;
          const cellH = (spec.cellSize && spec.cellSize[1]) || 258;
          const col = p.frame % cols;
          const row = Math.floor(p.frame / cols);
          const pos = weToScreen(p.x, p.y, m);
          const drawH = p.size * (0.48 + 0.58 * tNorm) * m.scale * 1.75;
          const drawW = drawH * (cellW / cellH);
          bgCtx.save();
          bgCtx.translate(pos.x, pos.y);
          bgCtx.rotate(p.rot);
          bgCtx.globalAlpha = Math.min(1, a);
          bgCtx.shadowColor = `rgba(${r},${g},${b},0.85)`;
          bgCtx.shadowBlur = 12 * m.scale;
          bgCtx.drawImage(sheet, col * cellW, row * cellH, cellW, cellH, -drawW * 0.5, -drawH * 0.5, drawW, drawH);
          bgCtx.restore();
        } else if (spec.preset === "stars") {
          p.x += p.vx * dt;
          p.y += p.vy * dt;
          const tNorm = p.age / p.life;
          const fade = Math.min(1, tNorm / 0.12) * Math.min(1, (1 - tNorm) / 0.25);
          const twinkle = 0.25 + 0.75 * (Math.sin(timeSec * p.twinkle + p.phase) * 0.5 + 0.5);
          const a = 0.25 * fade * twinkle * (1 + audioBass * 0.8);
          if (a <= 0.005) continue;
          const pos = weToScreen(p.x, p.y, m);
          const rad = p.size * m.scale;
          const grad = bgCtx.createRadialGradient(pos.x, pos.y, 0.5, pos.x, pos.y, rad);
          grad.addColorStop(0, `rgba(${r},${g},${b},${a})`);
          grad.addColorStop(0.5, `rgba(${r},${g},${b},${a * 0.35})`);
          grad.addColorStop(1, "rgba(0,0,0,0)");
          bgCtx.fillStyle = grad;
          bgCtx.beginPath();
          bgCtx.arc(pos.x, pos.y, rad, 0, Math.PI * 2);
          bgCtx.fill();
        }
      }
    }

    bgCtx.restore();
  }

  // === WebGL2 Scene Renderer ===
  const gl = glCanvas.getContext("webgl2", { alpha: true, antialias: true, premultipliedAlpha: true });
  const glTextures = new Map();
  const videoElements = new Map();
  let quadVAO = null;
  let progSprite = null;
  let progRing = null;
  let progRingMask = null;
  let progThresh = null;
  let progBlur = null;
  let progBloomCombine = null;
  let ringFBO = null;
  let spriteFBO = null;
  let bloomA = null;
  let bloomB = null;
  let noiseTex = null;
  let whiteTex = null;
  let blackTex = null;

  function compileShader(type, src) {
    const sh = gl.createShader(type);
    gl.shaderSource(sh, src);
    gl.compileShader(sh);
    if (!gl.getShaderParameter(sh, gl.COMPILE_STATUS)) console.error(gl.getShaderInfoLog(sh));
    return sh;
  }

  function createProgram(vs, fs) {
    const p = gl.createProgram();
    gl.attachShader(p, compileShader(gl.VERTEX_SHADER, vs));
    gl.attachShader(p, compileShader(gl.FRAGMENT_SHADER, fs));
    gl.linkProgram(p);
    return p;
  }

  function createFBO(w, h) {
    const tex = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, tex);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, w, h, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    const fb = gl.createFramebuffer();
    gl.bindFramebuffer(gl.FRAMEBUFFER, fb);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, tex, 0);
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    return { fb, tex, w, h };
  }

  function makeSolidTex(r, g, b, a) {
    const t = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, t);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array([r, g, b, a]));
    return t;
  }

  function makeNoiseTex() {
    const sz = 128;
    const d = new Uint8Array(sz * sz * 4);
    for (let i = 0; i < sz * sz; i++) {
      const v = Math.floor(Math.random() * 255);
      d[i * 4] = v; d[i * 4 + 1] = v; d[i * 4 + 2] = v; d[i * 4 + 3] = 255;
    }
    const t = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, t);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, sz, sz, 0, gl.RGBA, gl.UNSIGNED_BYTE, d);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.REPEAT);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.REPEAT);
    return t;
  }

  const FS_VERT = `#version 300 es
  layout(location = 0) in vec2 a_Pos;
  out vec2 v_UV;
  void main() { v_UV = a_Pos * 0.5 + 0.5; gl_Position = vec4(a_Pos, 0.0, 1.0); }`;

  const WORLD_VERT = `#version 300 es
  layout(location = 0) in vec2 a_Pos;
  uniform vec2 u_Viewport;
  uniform vec2 u_Ortho;
  uniform vec2 u_Origin;
  uniform vec2 u_Size;
  uniform float u_Angle;
  uniform float u_Scale;
  uniform vec2 u_Offset;
  out vec2 v_UV;
  void main() {
    v_UV = a_Pos * 0.5 + 0.5;
    vec2 local = a_Pos * 0.5 * u_Size;
    float c = cos(u_Angle);
    float s = sin(u_Angle);
    vec2 rot = vec2(local.x * c - local.y * s, local.x * s + local.y * c);
    vec2 wePos = u_Origin + rot;
    float px = u_Offset.x + wePos.x * u_Scale;
    float pyTop = u_Offset.y + (u_Ortho.y - wePos.y) * u_Scale;
    vec2 ndc = vec2((px / u_Viewport.x) * 2.0 - 1.0, 1.0 - (pyTop / u_Viewport.y) * 2.0);
    gl_Position = vec4(ndc, 0.0, 1.0);
  }`;

  const SPRITE_FRAG = `#version 300 es
  precision highp float;
  in vec2 v_UV;
  out vec4 fragColor;

  uniform sampler2D u_MainTex;
  uniform sampler2D u_SwayMask;
  uniform sampler2D u_PulseMask;
  uniform sampler2D u_IrisMask;
  uniform sampler2D u_ShakeMask;
  uniform sampler2D u_NoiseTex;

  uniform vec2 u_TexSize;
  uniform float u_Time;
  uniform float u_AudioPulse;
  uniform vec3 u_Tint;
  uniform float u_Alpha;
  uniform vec3 u_Accent;

  uniform float u_HasSway;
  uniform float u_SwayStrength;
  uniform float u_SwaySpeed;
  uniform float u_HasPulse;
  uniform float u_PulseAmount;
  uniform float u_HasIris;
  uniform float u_HasShake;
  uniform float u_ShakeStrength;

  const float PI = 3.14159265359;

  void main() {
    vec2 uv = v_UV;
    vec2 offset = vec2(0.0);

    if (u_HasShake > 0.5) {
      vec2 flow = (texture(u_ShakeMask, uv).rg - vec2(0.498)) * 2.0;
      offset += sin(u_Time * 0.5) * (u_ShakeStrength * u_ShakeStrength * 0.55) * flow;
    }

    if (u_HasSway > 0.5) {
      float m = texture(u_SwayMask, uv).r;
      float n = texture(u_NoiseTex, uv * 0.05).g;
      float ph = (n * PI * 2.0 + uv.x * 10.0 + uv.y * 5.0) * 0.5;
      vec4 sines = sin(ph + u_SwaySpeed * u_Time * vec4(1.0, -0.1616, 0.0083, -0.000198));
      vec4 csines = sin(0.4 + ph + u_SwaySpeed * u_Time * vec4(-0.5, 0.0416, -0.00138, 0.0000248));
      float asp = (u_TexSize.x / max(1.0, u_TexSize.y)) * 0.3;
      float amp = u_SwayStrength * u_SwayStrength * 0.005 * m;
      offset += vec2(asp, 1.0 / max(0.05, asp)) * vec2(dot(sines, vec4(amp)), dot(csines, vec4(amp)));
    }

    if (u_HasIris > 0.5) {
      float im = texture(u_IrisMask, uv).r;
      float it = u_Time * 0.51;
      float ld = floor(it);
      vec2 m2 = sin(1.9 * (ld + vec2(0.0, 1.0)));
      vec4 m4 = sin(2.5 * (ld + vec4(0.0, 0.0, 1.0, 1.0)) + vec4(1.0, 2.0, 1.0, 2.0));
      vec2 da = mix(m2.xx + m4.xy, m2.yy + m4.zw, smoothstep(0.63, 1.0, cos(fract(it) * PI) * -0.5 + 0.5));
      da += vec2(sin(it), cos(it)) * 0.29;
      offset += da * 0.001 * im;
    }

    vec2 suv = uv + offset;
    if (suv.x < 0.0 || suv.x > 1.0 || suv.y < 0.0 || suv.y > 1.0) {
      fragColor = vec4(0.0);
      return;
    }

    vec4 col = texture(u_MainTex, suv);
    col.rgb *= u_Tint;
    col.a *= u_Alpha;

    if (u_HasPulse > 0.5) {
      float pm = texture(u_PulseMask, suv).r;
      float pulse = clamp((sin(u_Time * 3.0) * 0.5 + 0.5) * 0.36 * u_PulseAmount + u_AudioPulse * 1.15, 0.0, 1.45);
      vec3 pulsed = col.rgb + col.rgb * pulse * 0.85 + u_Accent * (pulse * 0.16 * col.a);
      col.rgb = mix(col.rgb, pulsed, pm);
    }

    fragColor = vec4(col.rgb * col.a, col.a);
  }`;

  const RING_FRAG = `#version 300 es
  precision highp float;
  in vec2 v_UV;
  out vec4 fragColor;
  uniform float u_Bins[64];
  uniform float u_SpinAngle;
  uniform float u_R;
  uniform float u_SoundStrength;
  uniform vec3 u_Color;
  const float PI = 3.14159265359;
  const float RECT_W = 0.0029;
  float sdCapsuleBar(vec2 p, float halfH, float angle, vec2 offset) {
    vec2 q = p - offset;
    float c = cos(angle); float s = sin(angle);
    vec2 r = vec2(q.x * c - q.y * s, q.x * s + q.y * c);
    float rect = max(abs(r.x) - RECT_W, abs(r.y) - halfH);
    float c1 = length(p - vec2((u_R - halfH) * sin(angle), (u_R - halfH) * cos(angle))) - RECT_W;
    float c2 = length(p - vec2((u_R + halfH) * sin(angle), (u_R + halfH) * cos(angle))) - RECT_W;
    return min(rect, min(c1, c2));
  }
  void main() {
    vec2 p = v_UV - 0.5;
    float cs = cos(u_SpinAngle); float sn = sin(u_SpinAngle);
    p = vec2(p.x * cs - p.y * sn, p.x * sn + p.y * cs);
    float minDist = 1.0;
    for (int i = 0; i < 64; i++) {
      float theta = PI * 2.0 * float(i) / 64.0;
      float h = 0.0005 + u_Bins[i] * u_SoundStrength;
      minDist = min(minDist, sdCapsuleBar(p, h, theta, vec2(u_R * sin(theta), u_R * cos(theta))));
    }
    float clip = smoothstep(0.499, 0.485, length(v_UV - 0.5));
    float core = smoothstep(0.0018, -0.0009, minDist);
    float halo = exp(-max(minDist, 0.0) * 125.0) * 0.38;
    float a = clamp((core + halo) * clip, 0.0, 1.0);
    vec3 col = mix(u_Color, vec3(0.88, 1.0, 1.0), core * 0.42);
    fragColor = vec4(col * a, a);
  }`;

  const RING_MASK_FRAG = `#version 300 es
  precision highp float;
  in vec2 v_UV;
  out vec4 fragColor;
  uniform sampler2D u_RingTex;
  uniform sampler2D u_OpacityMask;
  uniform float u_MaskFlip;
  void main() {
    vec4 r = texture(u_RingTex, v_UV);
    float m = texture(u_OpacityMask, v_UV).r;
    float mask = mix(m, 1.0 - m, u_MaskFlip);
    fragColor = r * mask;
  }`;

  const THRESH_FRAG = `#version 300 es
  precision highp float;
  in vec2 v_UV;
  out vec4 fragColor;
  uniform sampler2D u_Tex;
  void main() {
    vec4 c = texture(u_Tex, v_UV);
    float l = max(c.r, max(c.g, c.b));
    fragColor = vec4(c.rgb * smoothstep(0.1, 0.45, l), 1.0);
  }`;

  const BLUR_FRAG = `#version 300 es
  precision highp float;
  in vec2 v_UV;
  out vec4 fragColor;
  uniform sampler2D u_Tex;
  uniform vec2 u_TexelDir;
  void main() {
    vec3 sum = texture(u_Tex, v_UV).rgb * 0.227027;
    sum += texture(u_Tex, v_UV + u_TexelDir * 1.384615).rgb * 0.316216;
    sum += texture(u_Tex, v_UV - u_TexelDir * 1.384615).rgb * 0.316216;
    sum += texture(u_Tex, v_UV + u_TexelDir * 3.230769).rgb * 0.070270;
    sum += texture(u_Tex, v_UV - u_TexelDir * 3.230769).rgb * 0.070270;
    fragColor = vec4(sum, 1.0);
  }`;

  const COMBINE_FRAG = `#version 300 es
  precision highp float;
  in vec2 v_UV;
  out vec4 fragColor;
  uniform sampler2D u_BaseFBO;
  uniform sampler2D u_BloomFBO;
  uniform float u_BloomStrength;
  void main() {
    vec4 b = texture(u_BaseFBO, v_UV);
    vec3 g = texture(u_BloomFBO, v_UV).rgb;
    fragColor = vec4(b.rgb + g * u_BloomStrength, b.a);
  }`;

  function initGL() {
    if (!gl) return;
    quadVAO = gl.createVertexArray();
    gl.bindVertexArray(quadVAO);
    const vbo = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, vbo);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1,-1, 1,-1, -1,1, 1,1]), gl.STATIC_DRAW);
    gl.enableVertexAttribArray(0);
    gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
    gl.bindVertexArray(null);

    progSprite = createProgram(FS_VERT, SPRITE_FRAG);
    progRing = createProgram(FS_VERT, RING_FRAG);
    progRingMask = createProgram(WORLD_VERT, RING_MASK_FRAG);
    progThresh = createProgram(FS_VERT, THRESH_FRAG);
    progBlur = createProgram(FS_VERT, BLUR_FRAG);
    progBloomCombine = createProgram(WORLD_VERT, COMBINE_FRAG);

    ringFBO = createFBO(768, 768);
    spriteFBO = createFBO(1536, 1536);
    bloomA = createFBO(384, 384);
    bloomB = createFBO(384, 384);
    noiseTex = makeNoiseTex();
    whiteTex = makeSolidTex(255, 255, 255, 255);
    blackTex = makeSolidTex(127, 127, 0, 255);
  }

  function uploadTex(src) {
    const t = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, t);
    gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, src);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    return t;
  }

  function loadImage(src) {
    return new Promise((res, rej) => {
      const img = new Image();
      img.onload = () => res(img);
      img.onerror = rej;
      img.src = src;
    });
  }

  function updateAudio(dt, timeSec) {
    if (demoMode) {
      hasLiveAudio = true;
      const beat = Math.pow(Math.max(0, Math.sin(timeSec * 3.8)), 4) * 0.65 + 0.15;
      for (let i = 0; i < RAW_BINS; i++) {
        const w = Math.sin(timeSec * 5.2 + i * 0.25) * 0.5 + 0.5;
        rawAudio[i] = Math.min(1, (beat * 0.7 + w * 0.3) * Math.exp(-i * 0.022) * 0.9);
      }
    } else if (hasLiveAudio && performance.now() - lastAudioTime > 1200) {
      rawAudio.fill(0);
    }

    let useBgm = false;
    if (state.playSound && !state.isPaused && bgmSourceConnected && analyser && bgmEl && !bgmEl.paused) {
      analyser.getByteFrequencyData(bgmFreqBytes);
      useBgm = true;
    }

    const attack = 1 - Math.exp(-dt * 26);
    const decay = 1 - Math.exp(-dt * 10);
    for (let i = 0; i < RAW_BINS; i++) {
      let t = rawAudio[i];
      if (useBgm) {
        const b = Math.pow(bgmFreqBytes[i] / 255, 1.25);
        if (b > t) t = b;
      }
      smoothAudio[i] += (t - smoothAudio[i]) * (t > smoothAudio[i] ? attack : decay);
    }

    let bs = 0, ms = 0;
    for (let i = 0; i < 12; i++) bs += smoothAudio[i];
    for (let i = 12; i < 48; i++) ms += smoothAudio[i];
    audioBass = Math.min(1.5, (bs / 12) * state.audioSensitivity);
    audioMid = Math.min(1.5, (ms / 36) * state.audioSensitivity);

    for (let i = 0; i < RING_BARS; i++) {
      const sym = i < 32 ? i / 31 : (63 - i) / 31;
      ringBins[i] = smoothAudio[Math.min(RAW_BINS - 1, Math.floor(sym * 72))];
    }
  }

  function renderWebGL(timeSec, m) {
    if (!gl || !config) return;
    gl.disable(gl.DEPTH_TEST);
    gl.bindVertexArray(quadVAO);

    // Refresh any video textures
    for (const [path, vid] of videoElements.entries()) {
      if (vid.readyState >= 2) {
        const t = glTextures.get(path);
        gl.bindTexture(gl.TEXTURE_2D, t);
        gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true);
        gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, vid);
      }
    }

    // Check if any audioRing layer is active
    const ringLayers = (config.imageLayers || []).filter(l => l.kind === "audioRing" && isVisible(l.visibleProp, l.visibleDefault));
    if (ringLayers.length > 0) {
      const rCfg = (ringLayers[0].effects && ringLayers[0].effects.ring) || {};
      gl.bindFramebuffer(gl.FRAMEBUFFER, ringFBO.fb);
      gl.viewport(0, 0, ringFBO.w, ringFBO.h);
      gl.clearColor(0, 0, 0, 0);
      gl.clear(gl.COLOR_BUFFER_BIT);
      gl.disable(gl.BLEND);
      gl.useProgram(progRing);
      gl.uniform1fv(gl.getUniformLocation(progRing, "u_Bins"), ringBins);
      gl.uniform1f(gl.getUniformLocation(progRing, "u_SpinAngle"), timeSec * (rCfg.spinSpeed ?? 0.2));
      gl.uniform1f(gl.getUniformLocation(progRing, "u_R"), rCfg.r ?? 0.3);
      gl.uniform1f(gl.getUniformLocation(progRing, "u_SoundStrength"), (rCfg.soundStrength ?? 0.135) * state.audioSensitivity);
      gl.uniform3fv(gl.getUniformLocation(progRing, "u_Color"), accentOverride || ringLayers[0].color || [0.243, 0.961, 0.945]);
      gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
    }

    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    gl.viewport(0, 0, glCanvas.width, glCanvas.height);
    gl.clearColor(0, 0, 0, 0);
    gl.clear(gl.COLOR_BUFFER_BIT);

    for (const layer of (config.imageLayers || [])) {
      if (layer.kind === "solid" || layer.kind === "audioBars") continue;
      if (!isVisible(layer.visibleProp, layer.visibleDefault)) continue;

      if (layer.kind === "audioRing") {
        const rCfg = (layer.effects && layer.effects.ring) || {};
        const opTex = (rCfg.opacityMask && glTextures.get(rCfg.opacityMask)) || whiteTex;
        gl.enable(gl.BLEND);
        gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
        gl.bindFramebuffer(gl.FRAMEBUFFER, null);
        gl.viewport(0, 0, glCanvas.width, glCanvas.height);
        gl.useProgram(progRingMask);
        gl.uniform2f(gl.getUniformLocation(progRingMask, "u_Viewport"), viewW, viewH);
        gl.uniform2f(gl.getUniformLocation(progRingMask, "u_Ortho"), m.refW, m.refH);
        gl.uniform2f(gl.getUniformLocation(progRingMask, "u_Origin"), layer.origin[0], layer.origin[1]);
        gl.uniform2f(gl.getUniformLocation(progRingMask, "u_Size"), layer.size[0] * layer.scale[0], layer.size[1] * layer.scale[1]);
        gl.uniform1f(gl.getUniformLocation(progRingMask, "u_Angle"), layer.angle || 0);
        gl.uniform1f(gl.getUniformLocation(progRingMask, "u_Scale"), m.scale);
        gl.uniform2f(gl.getUniformLocation(progRingMask, "u_Offset"), m.offsetX, m.offsetY);
        gl.uniform1f(gl.getUniformLocation(progRingMask, "u_MaskFlip"), rCfg.maskFlip || 0);
        gl.activeTexture(gl.TEXTURE0);
        gl.bindTexture(gl.TEXTURE_2D, ringFBO.tex);
        gl.uniform1i(gl.getUniformLocation(progRingMask, "u_RingTex"), 0);
        gl.activeTexture(gl.TEXTURE1);
        gl.bindTexture(gl.TEXTURE_2D, opTex);
        gl.uniform1i(gl.getUniformLocation(progRingMask, "u_OpacityMask"), 1);
        gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
        continue;
      }

      const mainTex = glTextures.get(layer.texture);
      if (!mainTex) continue;
      const fx = layer.effects || {};

      // Render sprite pass to spriteFBO
      gl.bindFramebuffer(gl.FRAMEBUFFER, spriteFBO.fb);
      gl.viewport(0, 0, spriteFBO.w, spriteFBO.h);
      gl.clearColor(0, 0, 0, 0);
      gl.clear(gl.COLOR_BUFFER_BIT);
      gl.disable(gl.BLEND);

      gl.useProgram(progSprite);
      const bindT = (u, n, tex) => {
        gl.activeTexture(gl.TEXTURE0 + u);
        gl.bindTexture(gl.TEXTURE_2D, tex || blackTex);
        gl.uniform1i(gl.getUniformLocation(progSprite, n), u);
      };
      bindT(0, "u_MainTex", mainTex);
      bindT(1, "u_SwayMask", fx.foliageSway && glTextures.get(fx.foliageSway.mask));
      bindT(2, "u_PulseMask", fx.pulse && glTextures.get(fx.pulse.mask));
      bindT(3, "u_IrisMask", fx.iris && glTextures.get(fx.iris.mask));
      bindT(4, "u_ShakeMask", fx.shake && glTextures.get(fx.shake.mask));
      bindT(5, "u_NoiseTex", noiseTex);

      gl.uniform2f(gl.getUniformLocation(progSprite, "u_TexSize"), layer.size[0], layer.size[1]);
      gl.uniform1f(gl.getUniformLocation(progSprite, "u_Time"), timeSec);
      gl.uniform1f(gl.getUniformLocation(progSprite, "u_AudioPulse"), audioBass * 0.55);
      gl.uniform3fv(gl.getUniformLocation(progSprite, "u_Tint"), layer.color || [1, 1, 1]);
      gl.uniform1f(gl.getUniformLocation(progSprite, "u_Alpha"), layer.alpha ?? 1);
      gl.uniform3fv(gl.getUniformLocation(progSprite, "u_Accent"), accentOverride || [0.243, 0.961, 0.945]);

      gl.uniform1f(gl.getUniformLocation(progSprite, "u_HasSway"), fx.foliageSway ? 1 : 0);
      gl.uniform1f(gl.getUniformLocation(progSprite, "u_SwayStrength"), fx.foliageSway ? fx.foliageSway.strength : 0);
      gl.uniform1f(gl.getUniformLocation(progSprite, "u_SwaySpeed"), fx.foliageSway ? fx.foliageSway.speed : 5);
      gl.uniform1f(gl.getUniformLocation(progSprite, "u_HasPulse"), fx.pulse ? 1 : 0);
      gl.uniform1f(gl.getUniformLocation(progSprite, "u_PulseAmount"), fx.pulse ? fx.pulse.amount : 0.7);
      gl.uniform1f(gl.getUniformLocation(progSprite, "u_HasIris"), fx.iris ? 1 : 0);
      gl.uniform1f(gl.getUniformLocation(progSprite, "u_HasShake"), fx.shake ? 1 : 0);
      gl.uniform1f(gl.getUniformLocation(progSprite, "u_ShakeStrength"), fx.shake ? fx.shake.strength : 0.1);
      gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);

      let bloomStrength = 0;
      if (fx.bloom) {
        bloomStrength = Math.min(0.5, (fx.bloom.opacity || 0.15) * 1.6);
        gl.bindFramebuffer(gl.FRAMEBUFFER, bloomA.fb);
        gl.viewport(0, 0, bloomA.w, bloomA.h);
        gl.useProgram(progThresh);
        gl.activeTexture(gl.TEXTURE0);
        gl.bindTexture(gl.TEXTURE_2D, spriteFBO.tex);
        gl.uniform1i(gl.getUniformLocation(progThresh, "u_Tex"), 0);
        gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);

        gl.useProgram(progBlur);
        gl.uniform1i(gl.getUniformLocation(progBlur, "u_Tex"), 0);
        for (let pass = 0; pass < 2; pass++) {
          gl.bindFramebuffer(gl.FRAMEBUFFER, bloomB.fb);
          gl.bindTexture(gl.TEXTURE_2D, bloomA.tex);
          gl.uniform2f(gl.getUniformLocation(progBlur, "u_TexelDir"), 2 / bloomA.w, 0);
          gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
          gl.bindFramebuffer(gl.FRAMEBUFFER, bloomA.fb);
          gl.bindTexture(gl.TEXTURE_2D, bloomB.tex);
          gl.uniform2f(gl.getUniformLocation(progBlur, "u_TexelDir"), 0, 2 / bloomA.h);
          gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
        }
      }

      gl.bindFramebuffer(gl.FRAMEBUFFER, null);
      gl.viewport(0, 0, glCanvas.width, glCanvas.height);
      gl.enable(gl.BLEND);
      gl.blendFunc(gl.ONE, layer.blending === "additive" ? gl.ONE : gl.ONE_MINUS_SRC_ALPHA);

      gl.useProgram(progBloomCombine);
      gl.uniform2f(gl.getUniformLocation(progBloomCombine, "u_Viewport"), viewW, viewH);
      gl.uniform2f(gl.getUniformLocation(progBloomCombine, "u_Ortho"), m.refW, m.refH);
      gl.uniform2f(gl.getUniformLocation(progBloomCombine, "u_Origin"), layer.origin[0], layer.origin[1]);
      gl.uniform2f(gl.getUniformLocation(progBloomCombine, "u_Size"), layer.size[0] * layer.scale[0], layer.size[1] * layer.scale[1]);
      gl.uniform1f(gl.getUniformLocation(progBloomCombine, "u_Angle"), layer.angle || 0);
      gl.uniform1f(gl.getUniformLocation(progBloomCombine, "u_Scale"), m.scale);
      gl.uniform2f(gl.getUniformLocation(progBloomCombine, "u_Offset"), m.offsetX, m.offsetY);
      gl.uniform1f(gl.getUniformLocation(progBloomCombine, "u_BloomStrength"), bloomStrength);
      gl.activeTexture(gl.TEXTURE0);
      gl.bindTexture(gl.TEXTURE_2D, spriteFBO.tex);
      gl.uniform1i(gl.getUniformLocation(progBloomCombine, "u_BaseFBO"), 0);
      gl.activeTexture(gl.TEXTURE1);
      gl.bindTexture(gl.TEXTURE_2D, bloomA.tex);
      gl.uniform1i(gl.getUniformLocation(progBloomCombine, "u_BloomFBO"), 1);
      gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
    }

    gl.bindVertexArray(null);
  }

  let lastTs = performance.now();
  let simTime = 0;
  let lastSec = -1;

  function tick(now) {
    requestAnimationFrame(tick);
    const dt = Math.min(0.05, Math.max(0.001, (now - lastTs) / 1000));
    lastTs = now;
    if (state.isPaused) return;

    simTime += dt;
    const sec = Math.floor(now / 1000);
    if (sec !== lastSec) {
      lastSec = sec;
      refreshTexts();
    }

    updateAudio(dt, simTime);
    const m = getMetrics();
    drawBackground2D(dt, simTime, m);
    renderWebGL(simTime, m);
  }

  async function boot() {
    window.addEventListener("resize", resizeCanvases);
    resizeCanvases();
    initGL();

    const resp = await fetch("scene-config.json");
    config = await resp.json();

    if (config.defaults) {
      if (typeof config.defaults.playSound === "boolean") state.playSound = config.defaults.playSound;
      if (typeof config.defaults.soundVolume === "number") state.soundVolume = config.defaults.soundVolume / 100;
      if (typeof config.defaults.audioSensitivity === "number") state.audioSensitivity = config.defaults.audioSensitivity / 100;
      if (config.defaults.userProps) Object.assign(state.userProps, config.defaults.userProps);
    }

    if (Array.isArray(config.fonts)) {
      for (const f of config.fonts) {
        try {
          const face = new FontFace(f.family, `url("${f.url}")`);
          await face.load();
          document.fonts.add(face);
        } catch (_) {}
      }
    }

    if (config.audioFile && bgmEl) {
      bgmEl.src = config.audioFile;
    }

    const imgPaths = new Set();
    const videoPaths = new Set();
    for (const l of (config.imageLayers || [])) {
      if (l.kind === "video" && l.texture) videoPaths.add(l.texture);
      else if (l.texture) imgPaths.add(l.texture);
      if (l.effects) {
        for (const k of ["foliageSway", "pulse", "iris", "shake"]) {
          if (l.effects[k] && l.effects[k].mask) imgPaths.add(l.effects[k].mask);
        }
        if (l.effects.ring && l.effects.ring.opacityMask) imgPaths.add(l.effects.ring.opacityMask);
      }
    }
    for (const p of (config.particles || [])) {
      if (p.texture) imgPaths.add(p.texture);
    }

    const loadedImgs = new Map();
    await Promise.all([...imgPaths].map(async (path) => {
      try {
        const img = await loadImage(path);
        loadedImgs.set(path, img);
        if (gl) glTextures.set(path, uploadTex(img));
      } catch (_) {}
    }));

    for (const vPath of videoPaths) {
      const vid = document.createElement("video");
      vid.src = vPath;
      vid.loop = true;
      vid.muted = true;
      vid.playsInline = true;
      vid.play().catch(() => {});
      videoElements.set(vPath, vid);
      if (gl) glTextures.set(vPath, makeSolidTex(0, 0, 0, 255));
    }

    initParticleSystems(loadedImgs);
    buildTextNodes();
    resizeCanvases();
    syncBgmPlayback();

    lastTs = performance.now();
    requestAnimationFrame(tick);
  }

  boot().catch(err => console.error("Scene boot failed:", err));
})();
