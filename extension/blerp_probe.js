(() => {
  if (window.__hiBlerpProbeLoaded) return;
  window.__hiBlerpProbeLoaded = true;

  const audioByBiteId = new Map();
  const titleByBiteId = new Map();
  const biteIdByThumb = new Map();
  const audioByThumb = new Map();
  const biteIdByTitle = new Map();
  const audioByTitle = new Map();

  let lastPlayedAudioUrl = "";
  let lastPlayedAt = 0;

  const CDN_AUDIO_RE = /^https?:\/\/cdn\.blerp\.com\/(?:mp3|normalized|audio)\/[^/?#\s"'<>]+/i;
  const THUMB_UUID_RE = /cdn\.blerp\.com\/thumbnails\/([a-z0-9-]+)/i;
  const BITE_ID_RE = /^[a-f0-9]{20,32}$/i;

  function normTitle(t) {
    return String(t || "").trim().toLowerCase().replace(/\s+/g, " ");
  }

  function extractThumbUuid(raw) {
    if (!raw || typeof raw !== "string") return "";
    const m = raw.match(THUMB_UUID_RE);
    return m ? m[1].toLowerCase() : "";
  }

  function isAudioUrl(raw) {
    return typeof raw === "string" && CDN_AUDIO_RE.test(raw.trim());
  }

  function pickAudioUrlFromObj(obj) {
    if (!obj || typeof obj !== "object") return "";
    const candidates = [
      obj.audio?.mp3?.url,
      obj.audio?.normalized?.url,
      obj.audio?.url,
      obj.mp3?.url,
      obj.mp3Url,
      obj.audioUrl,
      obj.soundUrl,
      obj.previewUrl,
      obj.url,
    ];
    for (let i = 0; i < candidates.length; i++) {
      if (isAudioUrl(candidates[i])) return candidates[i].trim();
    }
    return "";
  }

  function pickBiteIdFromObj(obj) {
    if (!obj || typeof obj !== "object") return "";
    const candidates = [
      obj.biteId,
      obj.itemId,
      obj.soundId,
      obj.bite?.id,
      obj.bite?._id,
      obj.sound?.id,
      obj.sound?._id,
      obj._id,
      obj.id,
    ];
    for (let i = 0; i < candidates.length; i++) {
      const c = candidates[i];
      if (typeof c === "string" && BITE_ID_RE.test(c.trim())) {
        return c.trim();
      }
    }
    return "";
  }

  function pickTitleFromObj(obj) {
    if (!obj || typeof obj !== "object") return "";
    const candidates = [obj.title, obj.name, obj.bite?.title, obj.sound?.title];
    for (let i = 0; i < candidates.length; i++) {
      if (typeof candidates[i] === "string" && candidates[i].trim()) {
        return candidates[i].trim();
      }
    }
    return "";
  }

  function pickThumbFromObj(obj) {
    if (!obj || typeof obj !== "object") return "";
    const candidates = [
      obj.imageUrl,
      obj.thumbnailUrl,
      obj.thumbnail,
      obj.image?.url,
      obj.image?.staticUrl,
      obj.staticImage?.url,
      obj.coverImage?.url,
      obj.media?.imageUrl,
    ];
    for (let i = 0; i < candidates.length; i++) {
      const u = extractThumbUuid(candidates[i]);
      if (u) return u;
    }
    return "";
  }

  const MAX_CACHE_ENTRIES = 500;

  function setCapped(map, key, val) {
    if (map.size >= MAX_CACHE_ENTRIES && !map.has(key)) {
      map.delete(map.keys().next().value);
    }
    map.set(key, val);
  }

  function recordBiteMeta({ biteId, audioUrl, title, thumbUuid }) {
    if (biteId && audioUrl) setCapped(audioByBiteId, biteId, audioUrl);
    if (biteId && title && !titleByBiteId.has(biteId)) setCapped(titleByBiteId, biteId, title);
    if (thumbUuid && biteId) setCapped(biteIdByThumb, thumbUuid, biteId);
    if (thumbUuid && audioUrl) setCapped(audioByThumb, thumbUuid, audioUrl);
    const nt = normTitle(title);
    if (nt) {
      if (biteId && !biteIdByTitle.has(nt)) setCapped(biteIdByTitle, nt, biteId);
      if (audioUrl && !audioByTitle.has(nt)) setCapped(audioByTitle, nt, audioUrl);
    }
  }

  function scanPayload(node, depth = 0, seen = new WeakSet()) {
    if (!node || typeof node !== "object" || depth > 12) return;
    if (seen.has(node)) return;
    seen.add(node);

    if (Array.isArray(node)) {
      for (let i = 0; i < node.length; i++) {
        scanPayload(node[i], depth + 1, seen);
      }
      return;
    }

    const biteId = pickBiteIdFromObj(node);
    const audioUrl = pickAudioUrlFromObj(node);
    const title = pickTitleFromObj(node);
    const thumbUuid = pickThumbFromObj(node);
    if (biteId || audioUrl) {
      recordBiteMeta({ biteId, audioUrl, title, thumbUuid });
    }

    const keys = Object.keys(node);
    for (let i = 0; i < keys.length; i++) {
      const val = node[keys[i]];
      if (val && typeof val === "object") {
        scanPayload(val, depth + 1, seen);
      }
    }
  }

  function handleCdnUrl(url) {
    if (isAudioUrl(url)) {
      lastPlayedAudioUrl = url.trim();
      lastPlayedAt = Date.now();
    }
  }

  try {
    const origFetch = window.fetch;
    if (typeof origFetch === "function") {
      window.fetch = function (...args) {
        const req = args[0];
        const url = typeof req === "string"
          ? req
          : req instanceof URL
            ? req.href
            : req && typeof req.url === "string"
              ? req.url
              : "";
        handleCdnUrl(url);
        const promise = origFetch.apply(this, args);
        if (url && /api\.blerp\.com\/graphql/i.test(url)) {
          promise
            .then((res) => {
              try {
                if (res && res.ok) {
                  res
                    .clone()
                    .json()
                    .then((json) => scanPayload(json))
                    .catch(() => {});
                }
              } catch {}
            })
            .catch(() => {});
        }
        return promise;
      };
    }
  } catch {}

  try {
    const origOpen = XMLHttpRequest.prototype.open;
    const origSend = XMLHttpRequest.prototype.send;
    XMLHttpRequest.prototype.open = function (method, url, ...rest) {
      try {
        this.__hiUrl = typeof url === "string" ? url : String(url || "");
        handleCdnUrl(this.__hiUrl);
      } catch {}
      return origOpen.call(this, method, url, ...rest);
    };
    XMLHttpRequest.prototype.send = function (...args) {
      try {
        if (this.__hiUrl && /api\.blerp\.com\/graphql/i.test(this.__hiUrl)) {
          this.addEventListener(
            "load",
            () => {
              try {
                if (this.status >= 200 && this.status < 300 && this.responseText) {
                  const json = JSON.parse(this.responseText);
                  scanPayload(json);
                }
              } catch {}
            },
            { once: true }
          );
        }
      } catch {}
      return origSend.apply(this, args);
    };
  } catch {}

  try {
    const origPlay = HTMLMediaElement.prototype.play;
    if (typeof origPlay === "function") {
      HTMLMediaElement.prototype.play = function (...args) {
        try {
          handleCdnUrl(this.currentSrc || this.src || "");
        } catch {}
        return origPlay.apply(this, args);
      };
    }
  } catch {}

  function inspectPropsShallow(obj, out, depth = 0, seen = new WeakSet()) {
    if (!obj || typeof obj !== "object" || depth > 4) return;
    if (seen.has(obj)) return;
    seen.add(obj);

    if (!out.audioUrl) {
      const a = pickAudioUrlFromObj(obj);
      if (a) out.audioUrl = a;
    }
    if (!out.biteId) {
      const b = pickBiteIdFromObj(obj);
      if (b) out.biteId = b;
    }
    if (!out.title) {
      const t = pickTitleFromObj(obj);
      if (t) out.title = t;
    }
    if (!out.thumbUuid) {
      const th = pickThumbFromObj(obj);
      if (th) out.thumbUuid = th;
    }
    if (out.audioUrl && out.biteId && out.title) return;

    const keys = Object.keys(obj);
    for (let i = 0; i < keys.length; i++) {
      const k = keys[i];
      if (k === "children" || k === "ref" || k === "_owner" || k === "style" || k.startsWith("__")) continue;
      const v = obj[k];
      if (Array.isArray(v)) continue;
      if (v && typeof v === "object" && !(v instanceof Element)) {
        inspectPropsShallow(v, out, depth + 1, seen);
        if (out.audioUrl && out.biteId && out.title) return;
      }
    }
  }

  function inspectReactFiber(el) {
    const out = { audioUrl: "", biteId: "", title: "", thumbUuid: "" };
    if (!el) return out;
    try {
      const keys = Object.keys(el);
      let fiber = null;
      for (let i = 0; i < keys.length; i++) {
        if (keys[i].startsWith("__reactFiber$") || keys[i].startsWith("__reactInternalInstance$")) {
          fiber = el[keys[i]];
          break;
        }
      }
      if (!fiber) {
        for (let i = 0; i < keys.length; i++) {
          if (keys[i].startsWith("__reactProps$")) {
            inspectPropsShallow(el[keys[i]], out, 0);
            break;
          }
        }
        return out;
      }
      let cur = fiber;
      for (let step = 0; step < 18 && cur; step++) {
        if (cur.memoizedProps && typeof cur.memoizedProps === "object") {
          inspectPropsShallow(cur.memoizedProps, out, 0);
        }
        if (out.audioUrl && out.biteId) break;
        cur = cur.return;
      }
    } catch {}
    return out;
  }

  function resolveCardElement(el) {
    const res = inspectReactFiber(el);

    if (!res.thumbUuid && el) {
      const img = el.querySelector?.('img[src*="cdn.blerp.com/thumbnails/"]');
      if (img) res.thumbUuid = extractThumbUuid(img.getAttribute("src") || img.src || "");
    }
    if (!res.title && el) {
      res.title =
        el.getAttribute("title") ||
        el.querySelector?.("span[title]")?.getAttribute("title") ||
        el.querySelector?.("h1, h2, h3")?.textContent?.trim() ||
        "";
    }
    if (!res.biteId && el) {
      const link = el.querySelector?.('a[href*="/soundbites/"]') || el.closest?.('a[href*="/soundbites/"]');
      const href = link?.getAttribute?.("href") || "";
      const m = href.match(/\/soundbites\/([a-z0-9_-]+)/i);
      if (m) res.biteId = m[1];
    }

    if (!res.biteId && res.thumbUuid && biteIdByThumb.has(res.thumbUuid)) {
      res.biteId = biteIdByThumb.get(res.thumbUuid);
    }
    const nt = normTitle(res.title);
    if (!res.biteId && nt && biteIdByTitle.has(nt)) {
      res.biteId = biteIdByTitle.get(nt);
    }
    if (!res.audioUrl && res.biteId && audioByBiteId.has(res.biteId)) {
      res.audioUrl = audioByBiteId.get(res.biteId);
    }
    if (!res.audioUrl && res.thumbUuid && audioByThumb.has(res.thumbUuid)) {
      res.audioUrl = audioByThumb.get(res.thumbUuid);
    }
    if (!res.audioUrl && nt && audioByTitle.has(nt)) {
      res.audioUrl = audioByTitle.get(nt);
    }
    if (!res.title && res.biteId && titleByBiteId.has(res.biteId)) {
      res.title = titleByBiteId.get(res.biteId);
    }

    return {
      audioUrl: res.audioUrl || "",
      biteId: res.biteId || "",
      title: res.title || "",
      lastPlayedAudioUrl: Date.now() - lastPlayedAt < 600000 ? lastPlayedAudioUrl : "",
    };
  }

  document.addEventListener("hi-probe-blerp-card", () => {
    try {
      const probeId = document.documentElement.dataset.hiBlerpProbeTarget || "";
      const el = probeId ? document.querySelector(`[data-hi-blerp-probe="${probeId}"]`) : null;
      const result = resolveCardElement(el);
      document.documentElement.dataset.hiBlerpProbeResult = JSON.stringify(result);
    } catch {
      document.documentElement.dataset.hiBlerpProbeResult = "{}";
    }
  });

  document.addEventListener("hi-probe-blerp-page", () => {
    try {
      let biteId = "";
      let audioUrl = "";
      let title = "";
      const p = location.pathname || "";
      const pathMatch = p.match(/^\/soundbites\/([a-z0-9_-]+)/i);
      if (pathMatch) {
        biteId = pathMatch[1];
      } else {
        const sp = new URLSearchParams(location.search);
        const itemId = sp.get("itemId") || "";
        if (itemId) {
          biteId = itemId;
          title = sp.get("title") || "";
        }
      }
      if (biteId && audioByBiteId.has(biteId)) {
        audioUrl = audioByBiteId.get(biteId);
      }
      if (!title && biteId && titleByBiteId.has(biteId)) {
        title = titleByBiteId.get(biteId);
      }
      if (!audioUrl && !biteId && Date.now() - lastPlayedAt < 600000 && lastPlayedAudioUrl) {
        audioUrl = lastPlayedAudioUrl;
      }
      document.documentElement.dataset.hiBlerpPageResult = JSON.stringify({
        audioUrl,
        biteId,
        title,
        lastPlayedAudioUrl: Date.now() - lastPlayedAt < 600000 ? lastPlayedAudioUrl : "",
      });
    } catch {
      document.documentElement.dataset.hiBlerpPageResult = "{}";
    }
  });
})();
