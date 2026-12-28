/* WE2Lively: Wallpaper Engine -> Lively Wallpaper API Compatibility Shim */
(function () {
  "use strict";

  const audioListeners = [];
  const propertyQueue = {};
  let hasQueuedProps = false;
  let flushScheduled = false;

  // Built-in optional soundtrack support if user attached audio
  let bgmEl = null;
  let audioCtx = null;
  let analyser = null;
  let gainNode = null;
  let bgmSourceConnected = false;
  let playSound = true;
  let soundVolume = 0.35;
  let isPaused = false;
  let bgmBins = new Uint8Array(128);
  let lastSysAudio = new Float32Array(128);

  function computeGain(v) {
    const clamped = Math.max(0, Math.min(1, v));
    return clamped <= 0 ? 0 : Math.pow(clamped, 1.35) * 0.85;
  }

  function applyVolume() {
    if (!bgmEl) return;
    const g = computeGain(soundVolume);
    if (bgmSourceConnected && gainNode) {
      bgmEl.volume = 1.0;
      gainNode.gain.value = g;
    } else {
      bgmEl.volume = g;
    }
  }

  function ensureBgmAudio() {
    if (bgmEl || !window.__WE2LIVELY_BGM__) return;
    bgmEl = document.createElement("audio");
    bgmEl.src = window.__WE2LIVELY_BGM__;
    bgmEl.loop = true;
    bgmEl.preload = "auto";
    bgmEl.style.display = "none";
    document.body && document.body.appendChild(bgmEl);

    bgmEl.addEventListener("play", () => {
      if (!playSound || isPaused) bgmEl.pause();
    });

    const connectCtx = () => {
      if (bgmSourceConnected) return;
      const AC = window.AudioContext || window.webkitAudioContext;
      if (!AC) return;
      if (!audioCtx) {
        audioCtx = new AC();
        analyser = audioCtx.createAnalyser();
        analyser.fftSize = 256;
        gainNode = audioCtx.createGain();
      }
      if (audioCtx.state === "running") {
        try {
          const src = audioCtx.createMediaElementSource(bgmEl);
          src.connect(analyser);
          analyser.connect(gainNode);
          gainNode.connect(audioCtx.destination);
          bgmSourceConnected = true;
          applyVolume();
        } catch (_) {}
      } else {
        audioCtx.resume().then(connectCtx).catch(() => {});
      }
    };

    const sync = () => {
      applyVolume();
      if (playSound && !isPaused) {
        connectCtx();
        if (bgmEl.paused) bgmEl.play().catch(() => {});
      } else if (!bgmEl.paused) {
        bgmEl.pause();
      }
    };

    window.__we2livelySyncAudio = sync;
    window.addEventListener("pointerdown", sync, { passive: true });
    sync();

    function pumpBgmAudio() {
      requestAnimationFrame(pumpBgmAudio);
      if (audioListeners.length === 0 || isPaused) return;
      if (playSound && bgmSourceConnected && analyser && !bgmEl.paused) {
        analyser.getByteFrequencyData(bgmBins);
        const out = new Array(128);
        for (let i = 0; i < 128; i++) {
          const v = Math.pow(bgmBins[i] / 255, 1.2);
          out[i] = Math.max(v, lastSysAudio[i] || 0);
        }
        dispatchWeAudio(out);
      }
    }
    requestAnimationFrame(pumpBgmAudio);
  }

  function convertToWeProperty(val) {
    if (typeof val === "boolean") return { value: val };
    if (typeof val === "number") return { value: val };
    if (typeof val === "string" && /^#[0-9a-fA-F]{6}$/.test(val)) {
      const r = parseInt(val.slice(1, 3), 16) / 255;
      const g = parseInt(val.slice(3, 5), 16) / 255;
      const b = parseInt(val.slice(5, 7), 16) / 255;
      return { value: `${r.toFixed(4)} ${g.toFixed(4)} ${b.toFixed(4)}` };
    }
    return { value: val };
  }

  function flushProperties() {
    flushScheduled = false;
    if (!hasQueuedProps) return;
    if (window.wallpaperPropertyListener && typeof window.wallpaperPropertyListener.applyUserProperties === "function") {
      const payload = Object.assign({}, propertyQueue);
      hasQueuedProps = false;
      for (const k of Object.keys(propertyQueue)) delete propertyQueue[k];
      window.wallpaperPropertyListener.applyUserProperties(payload);
    }
  }

  function dispatchWeAudio(arr) {
    if (audioListeners.length === 0) return;
    // WE passes 128-element array: 0..63 left, 64..127 right
    const weArr = new Array(128);
    for (let i = 0; i < 64; i++) {
      const idx = Math.min(arr.length - 1, Math.floor((i / 64) * arr.length));
      const v = Number(arr[idx]) || 0;
      weArr[i] = v;
      weArr[i + 64] = v;
    }
    for (const fn of audioListeners) {
      try { fn(weArr); } catch (_) {}
    }
  }

  window.wallpaperRegisterAudioListener = function (callback) {
    if (typeof callback === "function" && audioListeners.indexOf(callback) === -1) {
      audioListeners.push(callback);
    }
  };

  window.wallpaperRequestRandomFileForProperty = function () {};

  const prevPropListener = window.livelyPropertyListener;
  window.livelyPropertyListener = function (name, val) {
    if (name === "__we2livelyPlaySound") {
      playSound = Boolean(val);
      if (window.__we2livelySyncAudio) window.__we2livelySyncAudio();
      return;
    }
    if (name === "__we2livelySoundVolume") {
      soundVolume = Math.max(0, Math.min(1, Number(val) / 100));
      if (window.__we2livelySyncAudio) window.__we2livelySyncAudio();
      return;
    }

    propertyQueue[name] = convertToWeProperty(val);
    hasQueuedProps = true;
    if (!flushScheduled) {
      flushScheduled = true;
      setTimeout(flushProperties, 0);
    }
    if (typeof prevPropListener === "function") prevPropListener(name, val);
  };

  const prevAudioListener = window.livelyAudioListener;
  window.livelyAudioListener = function (audioArray) {
    if (Array.isArray(audioArray)) {
      for (let i = 0; i < Math.min(128, audioArray.length); i++) {
        lastSysAudio[i] = Number(audioArray[i]) || 0;
      }
      dispatchWeAudio(audioArray);
    }
    if (typeof prevAudioListener === "function") prevAudioListener(audioArray);
  };

  const prevPlayback = window.livelyWallpaperPlaybackChanged;
  window.livelyWallpaperPlaybackChanged = function (data) {
    try {
      const obj = typeof data === "string" ? JSON.parse(data) : data;
      isPaused = Boolean(obj && obj.IsPaused);
      if (window.__we2livelySyncAudio) window.__we2livelySyncAudio();
      if (window.wallpaperPropertyListener && typeof window.wallpaperPropertyListener.setPaused === "function") {
        window.wallpaperPropertyListener.setPaused(isPaused);
      }
    } catch (_) {}
    if (typeof prevPlayback === "function") prevPlayback(data);
  };

  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", () => {
      ensureBgmAudio();
      flushProperties();
    });
  } else {
    ensureBgmAudio();
    setTimeout(flushProperties, 50);
  }
})();
