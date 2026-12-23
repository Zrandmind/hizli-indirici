(() => {
  if (window.__hiYtProbeLoaded) return;
  window.__hiYtProbeLoaded = true;

  function getCurrentVideoId() {
    try {
      const p = location.pathname || "";
      if (p === "/watch") {
        return new URLSearchParams(location.search).get("v") || "";
      }
      const m = p.match(/^\/(?:shorts|live)\/([^/?#]+)/);
      if (m) return m[1];
    } catch {}
    return "";
  }

  function scanFormats(formats, state) {
    if (!Array.isArray(formats)) return;
    for (let i = 0; i < formats.length; i++) {
      const f = formats[i];
      if (!f) continue;
      const rawH = Number(f.height || 0);
      const rawW = Number(f.width || 0);
      const h = Number.isFinite(rawH) && rawH > 0 ? rawH : 0;
      const w = Number.isFinite(rawW) && rawW > 0 ? rawW : 0;
      // Use shortest side when both dims exist so 1080p portrait Shorts (1080x1920) never falsely show 2K/4K!
      const effH = w > 0 && h > 0 ? Math.min(w, h) : h;
      const q = String(f.quality || "").toLowerCase();

      if (effH > state.maxHeight) state.maxHeight = effH;
      if (effH >= 2160 || q === "hd2160" || q === "highres") {
        state.has4k = true;
      } else if (effH >= 1440 || q === "hd1440") {
        state.has2k = true;
      }
    }
  }

  function scanQualityStrings(list, state) {
    if (!Array.isArray(list)) return;
    for (let j = 0; j < list.length; j++) {
      const item = list[j];
      const q = String(typeof item === "string" ? item : (item && item.quality) || "").toLowerCase();
      if (q === "hd2160" || q === "highres") {
        state.has4k = true;
        state.maxHeight = Math.max(state.maxHeight, 2160);
      } else if (q === "hd1440") {
        state.has2k = true;
        state.maxHeight = Math.max(state.maxHeight, 1440);
      }
    }
  }

  function probeQualities() {
    const curId = getCurrentVideoId();
    const state = { v: curId, has4k: false, has2k: false, maxHeight: 0 };
    if (!curId) return state;

    const players = [];
    if ((location.pathname || "").startsWith("/shorts/")) {
      const activeShort = document.querySelector("ytd-reel-video-renderer[is-active] #shorts-player");
      if (activeShort) players.push(activeShort);
      const sp = document.getElementById("shorts-player");
      if (sp && sp !== activeShort) players.push(sp);
    }
    const mp = document.getElementById("movie_player");
    if (mp) players.push(mp);

    for (let i = 0; i < players.length; i++) {
      const pl = players[i];
      if (!pl) continue;

      let prMatched = false;
      let prMismatched = false;
      try {
        if (typeof pl.getPlayerResponse === "function") {
          const pr = pl.getPlayerResponse();
          const prId = pr && pr.videoDetails && pr.videoDetails.videoId;
          if (prId === curId) {
            prMatched = true;
            scanFormats(pr.streamingData && pr.streamingData.adaptiveFormats, state);
          } else if (prId) {
            prMismatched = true;
          }
        }
      } catch {}

      if (prMismatched) continue;

      // Only query live quality levels/data when getVideoData().video_id strictly matches curId (blocks stale SPA leaks & pre-roll ads!)
      let vdMatched = false;
      try {
        if (typeof pl.getVideoData === "function") {
          const vd = pl.getVideoData();
          if (vd && vd.video_id === curId) vdMatched = true;
        }
      } catch {}

      if (vdMatched) {
        try {
          if (typeof pl.getAvailableQualityData === "function") {
            scanQualityStrings(pl.getAvailableQualityData(), state);
          }
        } catch {}
        try {
          if (typeof pl.getAvailableQualityLevels === "function") {
            scanQualityStrings(pl.getAvailableQualityLevels(), state);
          }
        } catch {}
      }

      if (prMatched || state.has4k || state.has2k || state.maxHeight > 0) break;
    }

    // Fallback 1: ytd-watch-flexy.playerData (stays accurate during pre-roll ads after SPA navigation!)
    if (!state.has4k && !state.has2k && state.maxHeight === 0) {
      try {
        const flexy = document.querySelector("ytd-watch-flexy");
        const pd = flexy && flexy.playerData;
        if (pd && pd.videoDetails && pd.videoDetails.videoId === curId) {
          scanFormats(pd.streamingData && pd.streamingData.adaptiveFormats, state);
        }
      } catch {}
    }

    // Fallback 2: SSR ytInitialPlayerResponse whenever its videoId matches current URL
    if (!state.has4k && !state.has2k && state.maxHeight === 0) {
      try {
        const init = window.ytInitialPlayerResponse;
        if (init && init.videoDetails && init.videoDetails.videoId === curId) {
          scanFormats(init.streamingData && init.streamingData.adaptiveFormats, state);
        }
      } catch {}
    }

    return state;
  }

  document.addEventListener("hi-probe-yt-qualities", () => {
    try {
      document.documentElement.dataset.hiYtQualities = JSON.stringify(probeQualities());
    } catch {}
  });
})();
