(() => {
  if (globalThis.__hizliIndiriciLoaded) return;
  globalThis.__hizliIndiriciLoaded = true;

  const FORMATS = [
    {
      id: "mp3",
      label: "MP3",
      sub: "Ses ▸",
      children: [
        { label: "320 kbps", sub: "En Yüksek", audioBitrate: "320" },
        { label: "256 kbps", sub: "Yüksek", audioBitrate: "256" },
        { label: "192 kbps", sub: "Standart", audioBitrate: "192" },
        { label: "128 kbps", sub: "Küçük", audioBitrate: "128" },
      ],
    },
    {
      id: "2160p",
      label: "4K",
      sub: "2160p ▸",
      uhd: true,
      dynamic: true,
      children: [
        { label: "60 FPS", sub: "Akıcı", fps: 60 },
        { label: "45 FPS", sub: "Dengeli", fps: 45 },
        { label: "30 FPS", sub: "Standart", fps: 30 },
      ],
    },
    {
      id: "1440p",
      label: "2K",
      sub: "1440p ▸",
      uhd: true,
      dynamic: true,
      children: [
        { label: "60 FPS", sub: "Akıcı", fps: 60 },
        { label: "45 FPS", sub: "Dengeli", fps: 45 },
        { label: "30 FPS", sub: "Standart", fps: 30 },
      ],
    },
    {
      id: "1080p",
      label: "1080p",
      sub: "Full HD ▸",
      children: [
        { label: "60 FPS", sub: "Akıcı", fps: 60 },
        { label: "45 FPS", sub: "Dengeli", fps: 45 },
        { label: "30 FPS", sub: "Standart", fps: 30 },
      ],
    },
    {
      id: "720p",
      label: "720p",
      sub: "HD ▸",
      children: [
        { label: "60 FPS", sub: "Akıcı", fps: 60 },
        { label: "45 FPS", sub: "Dengeli", fps: 45 },
        { label: "30 FPS", sub: "Standart", fps: 30 },
      ],
    },
    { id: "480p", label: "480p", sub: "SD" },
    { id: "360p", label: "360p", sub: "Küçük" },
    {
      id: "gif",
      label: "GIF",
      sub: "Klip ▸",
      children: [
        { label: "Bu Andan (8 sn)", sub: "Aktif an", gifMode: "now", clipDuration: 8 },
        { label: "Bu Andan (15 sn)", sub: "Aktif an", gifMode: "now", clipDuration: 15 },
        { label: "Baştan (10 sn)", sub: "00:00+", gifMode: "start", clipDuration: 10 },
        { label: "Tam (≤20 sn)", sub: "Kısa klip", gifMode: "full", clipDuration: 20 },
      ],
    },
  ];

  const ACTIVE_STATUSES = new Set(["queued", "downloading", "processing", "needs_cookies", "ready"]);
  const RING_CIRCUMFERENCE = 135.09;
  const DONE_DISPLAY_MS = 4500;

  function isHost(host, domain) {
    return host === domain || host.endsWith("." + domain);
  }

  const HOST = location.hostname.toLowerCase();
  const SITE = isHost(HOST, "youtube.com") || isHost(HOST, "youtu.be")
    ? "youtube"
    : isHost(HOST, "x.com") || isHost(HOST, "twitter.com")
      ? "x"
      : isHost(HOST, "instagram.com")
        ? "instagram"
        : isHost(HOST, "tiktok.com")
          ? "tiktok"
          : isHost(HOST, "blerp.com")
            ? "blerp"
            : isHost(HOST, "reddit.com") || isHost(HOST, "redd.it") || isHost(HOST, "v.redd.it")
              ? "reddit"
              : isHost(HOST, "soundcloud.com")
                ? "soundcloud"
                : "other";

  if (SITE === "other") return;

  const SVG_NS = "http://www.w3.org/2000/svg";
  const ICON_SPECS = {
    dl: { cls: "hi-icon-dl", sw: "1.85", join: true, paths: ["M12 4v11.5", "m7.5 11 4.5 4.5 4.5-4.5", "M5 19h14"] },
    spin: { cls: "hi-icon-spin", sw: "2", join: false, paths: ["M21 12a9 9 0 1 1-3.2-6.9"] },
    check: { cls: "", sw: "2.2", join: true, paths: ["M5 13l4 4L19 7"] },
    err: { cls: "", sw: "2", join: true, circles: [{ cx: "12", cy: "12", r: "9" }], paths: ["M12 8v5", "M12 16.5h.01"] },
  };

  function createSvgIcon(key) {
    const spec = ICON_SPECS[key] || ICON_SPECS.dl;
    const svg = document.createElementNS(SVG_NS, "svg");
    if (spec.cls) svg.setAttribute("class", spec.cls);
    svg.setAttribute("viewBox", "0 0 24 24");
    svg.setAttribute("fill", "none");
    svg.setAttribute("stroke", "currentColor");
    svg.setAttribute("stroke-width", spec.sw);
    svg.setAttribute("stroke-linecap", "round");
    if (spec.join) svg.setAttribute("stroke-linejoin", "round");
    svg.setAttribute("aria-hidden", "true");
    if (spec.circles) {
      for (const c of spec.circles) {
        const el = document.createElementNS(SVG_NS, "circle");
        el.setAttribute("cx", c.cx);
        el.setAttribute("cy", c.cy);
        el.setAttribute("r", c.r);
        svg.appendChild(el);
      }
    }
    for (const d of spec.paths) {
      const el = document.createElementNS(SVG_NS, "path");
      el.setAttribute("d", d);
      svg.appendChild(el);
    }
    return svg;
  }

  let showFloating = true;
  let saveMode = "ask_now";
  let discordLimit = false;
  let subtitleMode = "off";
  let subtitleLang = "tr";
  let shadowHost = null;
  let shadowRoot = null;
  let menuEl = null;
  let menuJobBoxEl = null;
  let discordCheckEl = null;
  let menuClipStartEl = null;
  let menuClipEndEl = null;
  let menuClipSliderWrapEl = null;
  let menuClipSliderFillEl = null;
  let menuClipRangeStartEl = null;
  let menuClipRangeEndEl = null;
  let menuVideoDuration = 0;
  let menuSubModeEl = null;
  let menuSubLangEl = null;
  let menuPlaylistRowEl = null;
  let menuPlaylistCheckEl = null;
  let floatingEl = null;
  let floatingEntry = null;
  let toastContainer = null;
  let activeMenuContext = null;
  let lastMenuMediaKey = "";
  let redditShadowSheet = null;
  let ytInlineBtn = null;
  let lastHref = "";
  let debounceTimer = null;
  let rafPending = false;
  let lastJobs = [];
  let lastJobsUpdateTs = 0;
  let syncPokeTimer = null;
  let doneRevertTimer = null;

  const videoButtons = new WeakMap();
  const buttonLiveVideo = new WeakMap();
  const smallLoadedVideos = new WeakSet();
  const trackedButtons = new Set();
  const optimisticStates = new Map();
  const seenActiveJobIds = new Set();
  const terminalDisplayUntil = new Map();

  function extractMediaKey(rawUrl) {
    if (!rawUrl) return "";
    try {
      const u = new URL(rawUrl, location.origin);
      const h = u.hostname.toLowerCase();
      const p = u.pathname || "/";
      if (isHost(h, "youtu.be")) {
        const id = p.replace(/^\/+/, "").split(/[/?#]/)[0];
        return id ? `yt:${id}` : "";
      }
      if (isHost(h, "youtube.com")) {
        if (p === "/watch") {
          const id = u.searchParams.get("v");
          return id ? `yt:${id}` : "";
        }
        if (p === "/playlist") {
          const listId = u.searchParams.get("list");
          return listId ? `ytpl:${listId}` : "";
        }
        const m = p.match(/^\/(?:shorts|live|embed)\/([^/?#]+)/);
        if (m) return `yt:${m[1]}`;
      }
      if (isHost(h, "reddit.com") || isHost(h, "redd.it") || isHost(h, "v.redd.it")) {
        const m = p.match(/\/comments\/([a-z0-9]+)/i);
        if (m) return `rd:${m[1].toLowerCase()}`;
        return `rd:${p.replace(/\/+$/, "")}`;
      }
      if (isHost(h, "soundcloud.com")) {
        return `sc:${p.replace(/\/+$/, "").toLowerCase()}`;
      }
      if (isHost(h, "x.com") || isHost(h, "twitter.com")) {
        const m = p.match(/\/status\/(\d+)/);
        if (m) return `x:${m[1]}`;
      }
      if (isHost(h, "instagram.com")) {
        const m = p.match(/\/(?:reel|reels|p)\/([^/?#]+)/);
        if (m) return `ig:${m[1]}`;
      }
      if (isHost(h, "tiktok.com")) {
        const m = p.match(/\/video\/(\d+)/);
        if (m) return `tt:${m[1]}`;
        const t = p.match(/\/t\/([^/?#]+)/);
        if (t) return `tt-t:${t[1]}`;
      }
      if (isHost(h, "blerp.com")) {
        if (h === "cdn.blerp.com") {
          const m = p.match(/^\/(?:mp3|normalized|audio)\/([^/?#]+)/i);
          if (m) return `blerp-cdn:${m[1]}`;
        }
        const sb = p.match(/^\/soundbites\/([^/?#]+)/i);
        if (sb) return `blerp:${sb[1]}`;
        const itemId = u.searchParams.get("itemId");
        if (itemId) return `blerp:${itemId}`;
      }
      return `${u.origin}${p.replace(/\/+$/, "")}`;
    } catch {
      return String(rawUrl || "");
    }
  }

  function parseRgbLuminance(bg) {
    if (!bg || bg === "transparent") return null;
    const m = bg.match(/rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)(?:\s*,\s*([\d.]+))?\s*\)/);
    if (!m) return null;
    const alpha = m[4] !== undefined ? Number(m[4]) : 1;
    if (alpha < 0.1) return null;
    const r = Number(m[1]);
    const g = Number(m[2]);
    const b = Number(m[3]);
    return 0.2126 * r + 0.7152 * g + 0.0722 * b;
  }

  function detectPageTheme() {
    if (SITE === "youtube") {
      if (document.documentElement.hasAttribute("dark")) return "dark";
      const lum = parseRgbLuminance(getComputedStyle(document.documentElement).backgroundColor);
      if (lum !== null) return lum < 128 ? "dark" : "light";
      return "light";
    }
    if (SITE === "reddit") {
      if (document.documentElement.classList.contains("theme-dark")) return "dark";
      if (document.documentElement.classList.contains("theme-light")) return "light";
    }
    const probes = [
      document.body,
      document.documentElement,
      document.querySelector("main"),
      document.querySelector('[role="main"]'),
    ];
    for (const el of probes) {
      if (!el) continue;
      const lum = parseRgbLuminance(getComputedStyle(el).backgroundColor);
      if (lum !== null) return lum < 128 ? "dark" : "light";
    }
    try {
      return window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light";
    } catch {
      return "dark";
    }
  }

  function formatDisplay(fmt) {
    if (fmt === "2160p") return "4K";
    if (fmt === "1440p") return "2K";
    return String(fmt || "").toUpperCase();
  }

  function jobShortLabel(job) {
    const f = formatDisplay(job.format);
    if (job.format === "mp3" && job.audio_bitrate) return `MP3 ${job.audio_bitrate}K`;
    if (job.fps) return `${f} ${job.fps}FPS`;
    return f;
  }

  function createPillInner(btn, defaultLabel) {
    btn.dataset.state = "idle";
    btn.dataset.hiTheme = detectPageTheme();
    btn.style.setProperty("--hi-pct", "0%");

    const fill = document.createElement("span");
    fill.className = "hi-prog-fill";
    fill.setAttribute("aria-hidden", "true");

    const inner = document.createElement("span");
    inner.className = "hi-btn-inner";

    const icon = document.createElement("span");
    icon.className = "hi-icon";
    icon.dataset.iconKey = "dl";
    icon.appendChild(createSvgIcon("dl"));

    const lbl = document.createElement("span");
    lbl.className = "hi-lbl";
    lbl.textContent = defaultLabel;

    const pct = document.createElement("span");
    pct.className = "hi-pct";
    pct.textContent = "";

    inner.appendChild(icon);
    inner.appendChild(lbl);
    inner.appendChild(pct);
    btn.appendChild(fill);
    btn.appendChild(inner);
  }

  function createRailInner(btn, extraClass) {
    btn.className = `hi-rail-btn ${extraClass || ""}`.trim();
    btn.dataset.state = "idle";
    btn.dataset.hiTheme = detectPageTheme();
    btn.style.setProperty("--hi-ring", String(RING_CIRCUMFERENCE));

    const circle = document.createElement("span");
    circle.className = "hi-rail-circle";

    const ring = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    ring.setAttribute("class", "hi-ring-svg");
    ring.setAttribute("viewBox", "0 0 48 48");
    ring.setAttribute("aria-hidden", "true");
    ring.innerHTML = `<circle class="hi-ring-track" cx="24" cy="24" r="21.5"/><circle class="hi-ring-fg" cx="24" cy="24" r="21.5"/>`;

    const icon = document.createElement("span");
    icon.className = "hi-icon";
    icon.dataset.iconKey = "dl";
    icon.appendChild(createSvgIcon("dl"));

    circle.appendChild(ring);
    circle.appendChild(icon);

    const lbl = document.createElement("span");
    lbl.className = "hi-rail-lbl";
    lbl.textContent = "İndir";

    btn.appendChild(circle);
    btn.appendChild(lbl);
  }

  function setButtonIcon(el, key) {
    const iconEl = el.querySelector(".hi-icon");
    if (!iconEl || iconEl.dataset.iconKey === key) return;
    iconEl.dataset.iconKey = key;
    iconEl.textContent = "";
    iconEl.appendChild(createSvgIcon(key));
  }

  function findBestJobForKey(mediaKey) {
    if (!mediaKey || !lastJobs.length) return null;
    const now = Date.now();
    let activeMatch = null;
    let activePriority = -1;
    let recentTerminal = null;

    const prio = (st) => {
      if (st === "downloading") return 5;
      if (st === "processing") return 4;
      if (st === "ready") return 3;
      if (st === "queued") return 2;
      if (st === "needs_cookies") return 1;
      return 0;
    };

    for (const job of lastJobs) {
      if (extractMediaKey(job.url) !== mediaKey && extractMediaKey(job.page_url || "") !== mediaKey) continue;
      if (ACTIVE_STATUSES.has(job.status)) {
        const p = prio(job.status);
        if (p > activePriority) {
          activePriority = p;
          activeMatch = job;
        }
      } else if (job.status === "completed" || job.status === "error") {
        const until = terminalDisplayUntil.get(job.id);
        if (until && until > now && !recentTerminal) {
          recentTerminal = job;
        }
      }
    }
    return activeMatch || recentTerminal;
  }

  function buildJobTooltip(job) {
    const tag = jobShortLabel(job);
    if (job.status === "downloading") {
      const pct = Math.round(job.progress || 0);
      const parts = [`${tag} · %${pct}`];
      if (job.speed) parts.push(job.speed);
      if (job.eta) parts.push(`Kalan ~${job.eta}`);
      return `${parts.join(" · ")} — Detay veya iptal için tıklayın`;
    }
    if (job.status === "processing") {
      return `${tag} işleniyor... — İptal veya yeni format için tıklayın`;
    }
    if (job.status === "completed") {
      return `${tag} indirildi — Klasörde açmak veya yeni format için tıklayın`;
    }
    if (job.status === "error") {
      return `Hata: ${job.error || "İndirilemedi"} — Tekrar denemek için tıklayın`;
    }
    return `${tag} hazırlanıyor...`;
  }

  function applyStateToButton(entry, theme) {
    const { el, kind, getUrl } = entry;
    if (!el || !el.isConnected) return false;
    if (el.dataset.hiTheme !== theme) el.dataset.hiTheme = theme;

    const url = getUrl();
    const key = extractMediaKey(url);
    const job = findBestJobForKey(key);
    const opt = !job && key ? optimisticStates.get(key) : null;
    const isFullPill = kind === "yt-watch" || kind === "floating" || kind === "rd-post";
    const isRail = kind === "yt-short" || kind === "tt-rail" || kind === "ig-reel";

    let state = "idle";
    let iconKey = "dl";
    let label = isFullPill || isRail ? "İndir" : "";
    let pctText = "";
    let pctNum = 0;
    let tooltip = "İndir — MP3 / 4K / MP4 / GIF";

    if (job) {
      tooltip = buildJobTooltip(job);
      if (job.status === "downloading") {
        state = "downloading";
        iconKey = "dl";
        pctNum = Math.max(0, Math.min(99, Math.round(job.progress || 0)));
        if (isFullPill) {
          label = "İndiriliyor";
          pctText = `${pctNum}%`;
        } else if (isRail) {
          label = `${pctNum}%`;
        } else {
          label = "";
          pctText = `${pctNum}%`;
        }
      } else if (job.status === "processing") {
        state = "processing";
        iconKey = "spin";
        pctNum = 99;
        if (isFullPill) {
          label = job.format === "gif" ? "GIF hazırlanıyor" : job.discord_limit ? "Sıkıştırılıyor" : "İşleniyor";
        } else if (isRail) {
          label = "İşleniyor";
        } else {
          label = "...";
        }
      } else if (job.status === "queued" || job.status === "needs_cookies" || job.status === "ready") {
        state = "preparing";
        iconKey = "spin";
        pctNum = job.status === "ready" ? 100 : 0;
        if (isFullPill) {
          label = job.status === "ready" ? "Kaydediliyor" : "Hazırlanıyor";
        } else if (isRail) {
          label = "...";
        } else {
          label = "...";
        }
      } else if (job.status === "completed") {
        state = "completed";
        iconKey = "check";
        pctNum = 100;
        label = isFullPill || isRail ? "İndirildi" : "";
      } else if (job.status === "error") {
        state = "error";
        iconKey = "err";
        pctNum = 0;
        label = isFullPill || isRail ? "Hata" : "";
      }
    } else if (opt && Date.now() - opt.ts < 120000) {
      state = "preparing";
      iconKey = "spin";
      label = isFullPill ? opt.label : "...";
      tooltip = opt.label;
    }

    if (el.dataset.state !== state) el.dataset.state = state;
    if (el.title !== tooltip) el.title = tooltip;
    setButtonIcon(el, iconKey);

    if (isRail) {
      const offset =
        state === "downloading"
          ? RING_CIRCUMFERENCE * (1 - pctNum / 100)
          : state === "completed"
            ? 0
            : state === "processing"
              ? RING_CIRCUMFERENCE * 0.15
              : RING_CIRCUMFERENCE * 0.72;
      el.style.setProperty("--hi-ring", offset.toFixed(2));
      const lblEl = el.querySelector(".hi-rail-lbl");
      if (lblEl && lblEl.textContent !== label) lblEl.textContent = label;
    } else {
      el.style.setProperty("--hi-pct", `${pctNum}%`);
      const lblEl = el.querySelector(".hi-lbl");
      const pctEl = el.querySelector(".hi-pct");
      if (lblEl && lblEl.textContent !== label) lblEl.textContent = label;
      if (pctEl && pctEl.textContent !== pctText) pctEl.textContent = pctText;
    }

    return state === "downloading" || state === "preparing" || state === "processing";
  }

  function scheduleDoneRevertCheck() {
    if (doneRevertTimer) {
      clearTimeout(doneRevertTimer);
      doneRevertTimer = null;
    }
    const now = Date.now();
    let nearest = Infinity;
    for (const [id, until] of terminalDisplayUntil.entries()) {
      if (until <= now) {
        terminalDisplayUntil.delete(id);
      } else if (until < nearest) {
        nearest = until;
      }
    }
    if (nearest < Infinity) {
      doneRevertTimer = setTimeout(() => {
        doneRevertTimer = null;
        refreshAllButtons();
      }, Math.max(200, nearest - now + 60));
    }
  }

  function updateSyncWatchdog(hasActiveOnPage) {
    if (!hasActiveOnPage || document.hidden) {
      if (syncPokeTimer) {
        clearTimeout(syncPokeTimer);
        syncPokeTimer = null;
      }
      return;
    }
    if (syncPokeTimer) return;
    syncPokeTimer = setTimeout(async () => {
      syncPokeTimer = null;
      if (document.hidden || !chrome.runtime?.id) return;
      if (Date.now() - lastJobsUpdateTs >= 2400) {
        try {
          const res = await chrome.runtime.sendMessage({ action: "getActiveJobs", force: true });
          if (res?.ok && Array.isArray(res.jobs)) {
            ingestJobs(res.jobs);
          }
        } catch {
        }
      } else {
        refreshAllButtons();
      }
    }, 2600);
  }

  function refreshAllButtons() {
    const theme = detectPageTheme();
    if (menuEl) menuEl.dataset.theme = theme;
    let hasActiveOnPage = false;

    for (const entry of Array.from(trackedButtons)) {
      if (!entry.el || !entry.el.isConnected) {
        if (entry !== floatingEntry) trackedButtons.delete(entry);
        continue;
      }
      if (applyStateToButton(entry, theme)) {
        hasActiveOnPage = true;
      }
    }

    if (menuEl && menuEl.classList.contains("open")) {
      renderMenuActiveJob();
    }
    scheduleDoneRevertCheck();
    updateSyncWatchdog(hasActiveOnPage);
  }

  function ingestJobs(jobs, isInitialSeed = false) {
    lastJobs = Array.isArray(jobs) ? jobs : [];
    lastJobsUpdateTs = Date.now();
    const now = Date.now();

    for (const job of lastJobs) {
      const key = extractMediaKey(job.url);
      const pageKey = extractMediaKey(job.page_url || "");
      if (ACTIVE_STATUSES.has(job.status)) {
        seenActiveJobIds.add(job.id);
        if (key) optimisticStates.delete(key);
        if (pageKey) optimisticStates.delete(pageKey);
      } else if (job.status === "completed" || job.status === "error") {
        if (key) optimisticStates.delete(key);
        if (pageKey) optimisticStates.delete(pageKey);
        if (!isInitialSeed && seenActiveJobIds.has(job.id) && !terminalDisplayUntil.has(job.id)) {
          terminalDisplayUntil.set(job.id, now + DONE_DISPLAY_MS);
        }
      } else if (job.status === "cancelled") {
        if (key) optimisticStates.delete(key);
        if (pageKey) optimisticStates.delete(pageKey);
        seenActiveJobIds.delete(job.id);
        terminalDisplayUntil.delete(job.id);
      }
    }

    if (seenActiveJobIds.size > 120) {
      const liveIds = new Set(lastJobs.map((j) => j.id));
      for (const id of seenActiveJobIds) {
        if (!liveIds.has(id)) seenActiveJobIds.delete(id);
      }
    }

    refreshAllButtons();
  }

  function ensureShadowUI() {
    if (shadowHost && shadowHost.isConnected) return;
    menuEl = null;
    menuJobBoxEl = null;
    discordCheckEl = null;
    floatingEl = null;
    floatingEntry = null;
    toastContainer = null;
    activeMenuContext = null;

    shadowHost = document.createElement("div");
    shadowHost.id = "hi-shadow-host";
    shadowHost.style.cssText = "all:initial;position:fixed;inset:0;pointer-events:none;z-index:2147483647;";
    shadowRoot = shadowHost.attachShadow({ mode: "closed" });

    const style = document.createElement("style");
    style.textContent = `
      * { box-sizing: border-box; font-family: "Inter", -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif; -webkit-font-smoothing: antialiased; }
      @keyframes hi-spin { to { transform: rotate(360deg); } }
      @keyframes hi-bob { 0%, 100% { transform: translateY(0); } 50% { transform: translateY(1.5px); } }
      @keyframes hi-pop-in {
        from { opacity: 0; transform: translateY(3px); }
        to { opacity: 1; transform: translateY(0); }
      }

      /* Obsidian Graphite Floating Fallback Button */
      .floating {
        position: fixed;
        right: 18px;
        bottom: 20px;
        pointer-events: auto;
        overflow: hidden;
        display: none;
        align-items: center;
        justify-content: center;
        height: 36px;
        padding: 0 15px;
        border: 1px solid #2c303b;
        border-radius: 9999px;
        background: #13151a;
        color: #f4f4f5;
        font-size: 13px;
        font-weight: 600;
        letter-spacing: -0.01em;
        cursor: pointer;
        box-shadow: 0 8px 24px rgba(0, 0, 0, 0.48);
        transition: background .14s ease, border-color .14s ease, min-width .2s ease;
      }
      .floating[data-hi-theme="light"] {
        background: #ffffff;
        border-color: #d4d7de;
        color: #111827;
        box-shadow: 0 6px 20px rgba(15, 23, 42, 0.14);
      }
      .floating:hover { background: #1d2028; border-color: #464c5e; }
      .floating[data-hi-theme="light"]:hover { background: #f9fafb; border-color: #9ca3af; }
      .floating .hi-prog-fill {
        position: absolute; top: 0; left: 0; bottom: 0; width: var(--hi-pct, 0%);
        background: rgba(255, 255, 255, 0.18); border-right: 1px solid rgba(255, 255, 255, 0.28);
        opacity: 0; pointer-events: none; transition: width .35s cubic-bezier(0.22,1,0.36,1), opacity .2s ease;
      }
      .floating[data-hi-theme="light"] .hi-prog-fill {
        background: rgba(17, 24, 39, 0.1); border-right-color: rgba(17, 24, 39, 0.2);
      }
      .floating[data-state="downloading"] { min-width: 152px; }
      .floating[data-state="downloading"] .hi-prog-fill { opacity: 1; }
      .floating[data-state="preparing"] .hi-prog-fill,
      .floating[data-state="processing"] .hi-prog-fill { opacity: 1; width: 100%; border-right: none; background: rgba(255,255,255,0.08); }
      .floating[data-state="completed"] { background: #166534; color: #f0fdf4; border-color: #22c55e; }
      .floating[data-state="error"] { background: #7f1d1d; color: #fef2f2; border-color: #ef4444; }
      .floating .hi-btn-inner { position: relative; z-index: 1; display: inline-flex; align-items: center; gap: 7px; width: 100%; }
      .floating .hi-icon { display: inline-flex; }
      .floating .hi-icon svg { width: 16px; height: 16px; }
      .floating .hi-pct { margin-left: auto; font-size: 12.5px; font-variant-numeric: tabular-nums; }
      .floating .hi-pct:empty { display: none; }
      .floating[data-state="downloading"] .hi-icon-dl { animation: hi-bob 1.25s ease-in-out infinite; }
      .floating[data-state="preparing"] .hi-icon-spin,
      .floating[data-state="processing"] .hi-icon-spin { animation: hi-spin 0.9s linear infinite; }

      /* Obsidian Graphite Crisp Matte Menu — 100% opaque, zero text bleed over any video/page */
      .menu {
        --m-bg: #13151a;
        --m-sub-bg: #181b22;
        --m-border: #282c37;
        --m-fg: #f4f4f5;
        --m-muted: #8b919e;
        --m-hover: #212530;
        --m-div: #23262f;
        --m-shadow: 0 18px 44px rgba(0, 0, 0, 0.65);
        --m-uhd: #fbbf24;
        position: fixed;
        min-width: 198px;
        padding: 6px;
        border-radius: 10px;
        background: var(--m-bg);
        border: 1px solid var(--m-border);
        box-shadow: var(--m-shadow);
        pointer-events: auto;
        display: none;
        flex-direction: column;
        gap: 2px;
      }
      .menu[data-theme="light"] {
        --m-bg: #ffffff;
        --m-sub-bg: #ffffff;
        --m-border: #e5e7eb;
        --m-fg: #111827;
        --m-muted: #6b7280;
        --m-hover: #f3f4f6;
        --m-div: #eceef2;
        --m-shadow: 0 16px 38px rgba(15, 23, 42, 0.16), 0 0 0 1px rgba(15, 23, 42, 0.04);
        --m-uhd: #d97706;
      }
      .menu.open {
        display: flex;
        animation: hi-pop-in 0.12s ease-out;
      }

      .menu-job-box {
        display: none;
        flex-direction: column;
        gap: 6px;
        padding: 8px 9px;
        margin-bottom: 4px;
        border-radius: 7px;
        background: var(--m-hover);
        border: 1px solid var(--m-div);
      }
      .menu-job-box.visible { display: flex; }
      .menu-job-row {
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: 8px;
        font-size: 12px;
        color: var(--m-fg);
      }
      .menu-job-meta {
        font-size: 11px;
        color: var(--m-muted);
        font-variant-numeric: tabular-nums;
      }
      .menu-job-bar {
        height: 3.5px;
        border-radius: 99px;
        background: var(--m-div);
        overflow: hidden;
      }
      .menu-job-bar > div {
        height: 100%;
        width: 0%;
        background: var(--m-fg);
        border-radius: 99px;
        transition: width .28s ease;
      }
      .menu-job-bar.done > div { background: #22c55e; }
      .menu-job-btn {
        border: 1px solid rgba(239, 68, 68, 0.35);
        border-radius: 6px;
        padding: 2.5px 8px;
        font-size: 11px;
        font-weight: 600;
        cursor: pointer;
        background: rgba(239, 68, 68, 0.14);
        color: #fca5a5;
        flex-shrink: 0;
        transition: background .12s ease, color .12s ease;
      }
      .menu[data-theme="light"] .menu-job-btn { color: #b91c1c; background: rgba(239, 68, 68, 0.1); border-color: rgba(239, 68, 68, 0.25); }
      .menu-job-btn:hover { background: #ef4444; color: #ffffff; }
      .menu-job-btn.reveal { background: rgba(34, 197, 94, 0.14); color: #86efac; border-color: rgba(34, 197, 94, 0.34); }
      .menu[data-theme="light"] .menu-job-btn.reveal { color: #15803d; background: rgba(34, 197, 94, 0.12); border-color: rgba(34, 197, 94, 0.28); }
      .menu-job-btn.reveal:hover { background: #22c55e; color: #052e16; }

      .menu-title {
        display: flex;
        align-items: center;
        justify-content: space-between;
        padding: 3px 8px 4px;
        font-size: 10px;
        font-weight: 600;
        letter-spacing: 0.05em;
        text-transform: uppercase;
        color: var(--m-muted);
      }
      .menu-group { position: relative; width: 100%; }
      .menu-item {
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: 12px;
        width: 100%;
        padding: 7px 9px;
        border: none;
        border-radius: 7px;
        background: transparent;
        color: var(--m-fg);
        font-size: 12.5px;
        font-weight: 500;
        letter-spacing: -0.01em;
        cursor: pointer;
        text-align: left;
        transition: background .1s ease;
      }
      .menu-item.uhd { color: var(--m-uhd); font-weight: 600; }
      .menu-item:hover, .menu-group:hover > .menu-item { background: var(--m-hover); }
      .menu-sub { font-size: 11px; font-weight: 400; color: var(--m-muted); }
      .submenu {
        position: absolute;
        top: -5px;
        left: calc(100% + 7px);
        min-width: 156px;
        padding: 5px;
        border-radius: 9px;
        background: var(--m-sub-bg);
        border: 1px solid var(--m-border);
        box-shadow: var(--m-shadow);
        display: none;
        flex-direction: column;
        gap: 2px;
        z-index: 5;
      }
      .submenu::before {
        content: "";
        position: absolute;
        top: -6px;
        bottom: -6px;
        left: -12px;
        width: 14px;
      }
      .menu.flip-left .submenu { left: auto; right: calc(100% + 7px); }
      .menu.flip-left .submenu::before { left: auto; right: -12px; }
      .menu-group.sub-up > .submenu { top: auto; bottom: -5px; }
      .menu-group:hover > .submenu,
      .menu:not(:hover) .menu-group:focus-within > .submenu {
        display: flex;
      }
      .submenu-item {
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: 12px;
        width: 100%;
        padding: 6.5px 9px;
        border: none;
        border-radius: 6px;
        background: transparent;
        color: var(--m-fg);
        font-size: 12px;
        font-weight: 500;
        font-variant-numeric: tabular-nums;
        cursor: pointer;
        text-align: left;
        white-space: nowrap;
        transition: background .1s ease;
      }
      .submenu-item:hover { background: var(--m-hover); }
      .menu-divider { height: 1px; margin: 4px 5px; background: var(--m-div); }
      .menu-clip-row {
        display: flex;
        align-items: center;
        gap: 4px;
        padding: 4px 9px 6px;
        font-size: 11px;
        color: var(--m-muted);
      }
      .menu-clip-row input {
        width: 48px;
        padding: 2px 5px;
        border-radius: 5px;
        border: 1px solid var(--m-border);
        background: var(--m-sub-bg);
        color: var(--m-fg);
        font-size: 11px;
        text-align: center;
        outline: none;
      }
      .menu-clip-row input:focus {
        border-color: #38bdf8;
      }
      .menu-clip-row span:first-child {
        margin-right: auto;
      }
      .menu-clip-slider {
        position: relative;
        height: 16px;
        margin: 2px 9px 6px;
        display: none;
        align-items: center;
      }
      .menu-clip-slider-track {
        position: absolute;
        left: 0;
        right: 0;
        height: 3.5px;
        border-radius: 99px;
        background: var(--m-div);
        overflow: hidden;
      }
      .menu-clip-slider-fill {
        position: absolute;
        top: 0;
        bottom: 0;
        left: 0;
        width: 100%;
        background: #38bdf8;
        border-radius: 99px;
      }
      .menu-clip-slider input[type="range"] {
        position: absolute;
        left: 0;
        right: 0;
        width: 100%;
        margin: 0;
        height: 16px;
        background: transparent;
        pointer-events: none;
        -webkit-appearance: none;
        appearance: none;
      }
      .menu-clip-slider input[type="range"]::-webkit-slider-thumb {
        pointer-events: auto;
        -webkit-appearance: none;
        appearance: none;
        width: 11px;
        height: 11px;
        border-radius: 50%;
        background: #f8fafc;
        border: 2px solid #38bdf8;
        cursor: grab;
      }
      .menu-clip-slider input[type="range"]::-moz-range-thumb {
        pointer-events: auto;
        width: 11px;
        height: 11px;
        border-radius: 50%;
        background: #f8fafc;
        border: 2px solid #38bdf8;
        cursor: grab;
      }
      .menu-sub-row {
        display: flex;
        align-items: center;
        gap: 5px;
        padding: 4px 9px 6px;
        font-size: 11px;
        color: var(--m-muted);
      }
      .menu-sub-row span:first-child {
        margin-right: auto;
      }
      .menu-sub-row select {
        padding: 2.5px 5px;
        border-radius: 5px;
        border: 1px solid var(--m-div);
        background: var(--m-sub-bg);
        color: var(--m-fg);
        font-size: 10.5px;
        outline: none;
        cursor: pointer;
      }
      .menu-srt-btn {
        padding: 2.5px 7px;
        border-radius: 5px;
        border: 1px solid rgba(56, 189, 248, 0.35);
        background: rgba(56, 189, 248, 0.14);
        color: #7dd3fc;
        font-size: 10px;
        font-weight: 600;
        cursor: pointer;
      }
      .menu[data-theme="light"] .menu-srt-btn {
        color: #0369a1;
        background: rgba(14, 165, 233, 0.12);
      }
      .menu-srt-btn:hover {
        background: rgba(56, 189, 248, 0.25);
      }
      .menu-more {
        margin: 2px 2px 1px;
        border-radius: 7px;
      }
      .menu-more-summary {
        list-style: none;
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: 6px;
        padding: 6.5px 8px;
        border-radius: 7px;
        font-size: 11.5px;
        font-weight: 500;
        color: var(--m-muted);
        cursor: pointer;
        user-select: none;
        transition: background .1s ease, color .1s ease;
      }
      .menu-more-summary::-webkit-details-marker { display: none; }
      .menu-more-summary::before {
        content: "▸";
        font-size: 10px;
        margin-right: 4px;
        transition: transform .14s ease;
      }
      .menu-more[open] > .menu-more-summary::before {
        transform: rotate(90deg);
      }
      .menu-more-summary > span:first-child { margin-right: auto; }
      .menu-more-summary:hover { background: var(--m-hover); color: var(--m-fg); }
      .menu-more-badge {
        padding: 1px 6px;
        border-radius: 5px;
        font-size: 10px;
        font-weight: 600;
        background: rgba(56, 189, 248, 0.16);
        color: #7dd3fc;
        display: none;
      }
      .menu[data-theme="light"] .menu-more-badge {
        background: rgba(14, 165, 233, 0.14);
        color: #0369a1;
      }
      .menu-more-body {
        padding-top: 2px;
      }
      .menu-switch-row {
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: 10px;
        padding: 6.5px 9px;
        border-radius: 7px;
        color: var(--m-muted);
        font-size: 11.5px;
        font-weight: 500;
        cursor: pointer;
        user-select: none;
        transition: background .1s ease, color .1s ease;
      }
      .menu-switch-row:hover { background: var(--m-hover); color: var(--m-fg); }
      .switch-wrap { position: relative; display: inline-block; width: 32px; height: 18px; flex-shrink: 0; }
      .switch-wrap input { opacity: 0; width: 0; height: 0; position: absolute; }
      .switch-slider {
        position: absolute; inset: 0; border-radius: 9999px;
        background: #2b303c; border: 1px solid #3c4252;
        transition: background .16s ease, border-color .16s ease;
      }
      .menu[data-theme="light"] .switch-slider { background: #d1d5db; border-color: #cbd5e1; }
      .switch-slider::after {
        content: ""; position: absolute; left: 2px; top: 2px; width: 12px; height: 12px;
        border-radius: 50%; background: #f4f4f5;
        transition: transform .16s cubic-bezier(0.22, 1, 0.36, 1);
      }
      .switch-wrap input:checked + .switch-slider { background: #6366f1; border-color: #6366f1; }
      .switch-wrap input:checked + .switch-slider::after { transform: translateX(14px); background: #ffffff; }

      .toasts {
        position: fixed; right: 18px; bottom: 68px;
        display: flex; flex-direction: column; gap: 7px;
        pointer-events: none; max-width: 312px;
      }
      .toast {
        padding: 9px 13px; border-radius: 8px; color: #f4f4f5;
        font-size: 12px; font-weight: 500; line-height: 1.38;
        background: #13151a;
        border: 1px solid #2a2e39;
        border-left: 3px solid #f4f4f5;
        box-shadow: 0 10px 26px rgba(0, 0, 0, 0.55);
      }
      .toast.success { border-left-color: #22c55e; }
      .toast.error { border-left-color: #ef4444; }
      .toast.warn { border-left-color: #f59e0b; }
    `;
    shadowRoot.appendChild(style);

    floatingEl = document.createElement("button");
    floatingEl.type = "button";
    floatingEl.className = "floating";
    createPillInner(floatingEl, "İndir");
    floatingEl.title = "İndir — MP3 / 4K / MP4 / GIF";
    floatingEl.addEventListener("click", (e) => {
      if (!e.isTrusted) return;
      e.stopPropagation();
      openMenu(floatingEl, getPageVideoContext(false));
    });
    shadowRoot.appendChild(floatingEl);

    floatingEntry = {
      el: floatingEl,
      kind: "floating",
      getUrl: () => getPageVideoContext(false).url,
    };
    trackedButtons.add(floatingEntry);

    toastContainer = document.createElement("div");
    toastContainer.className = "toasts";
    shadowRoot.appendChild(toastContainer);

    (document.body || document.documentElement).appendChild(shadowHost);
    updateFloatingVisibility();
  }

  function getExpectedYouTubeId() {
    try {
      const p = location.pathname || "";
      if (p === "/watch") return new URLSearchParams(location.search).get("v") || "";
      const m = p.match(/^\/(?:shorts|live)\/([^/?#]+)/);
      return m ? m[1] : "";
    } catch {
      return "";
    }
  }

  function probeYouTubeQualities() {
    if (SITE !== "youtube") return { has4k: false, has2k: false, maxHeight: 0 };
    const expectedId = getExpectedYouTubeId();
    if (!expectedId) return { has4k: false, has2k: false, maxHeight: 0 };
    try {
      delete document.documentElement.dataset.hiYtQualities;
      document.dispatchEvent(new CustomEvent("hi-probe-yt-qualities"));
      const raw = document.documentElement?.dataset?.hiYtQualities;
      delete document.documentElement.dataset.hiYtQualities;
      if (!raw || raw.length > 1024) return { has4k: false, has2k: false, maxHeight: 0 };
      const parsed = JSON.parse(raw);
      if (!parsed || parsed.v !== expectedId) return { has4k: false, has2k: false, maxHeight: 0 };
      const maxH = Number(parsed.maxHeight || 0);
      return {
        has4k: Boolean(parsed.has4k),
        has2k: Boolean(parsed.has2k),
        maxHeight: Number.isFinite(maxH) && maxH > 0 ? maxH : 0,
      };
    } catch {
      return { has4k: false, has2k: false, maxHeight: 0 };
    }
  }

  function getActiveVideoCurrentTime(hintVideo = null) {
    const v =
      (hintVideo && hintVideo.isConnected ? hintVideo : null) ||
      findMostVisibleVideo() ||
      document.querySelector("video");
    if (v && Number.isFinite(v.currentTime) && v.currentTime > 0) {
      return Math.floor(v.currentTime * 10) / 10;
    }
    return 0;
  }

  function renderMenuActiveJob() {
    if (!menuJobBoxEl || !activeMenuContext) return;
    const key = extractMediaKey(activeMenuContext.url);
    const job = findBestJobForKey(key);
    if (!job || (!ACTIVE_STATUSES.has(job.status) && job.status !== "completed")) {
      menuJobBoxEl.classList.remove("visible");
      delete menuJobBoxEl.dataset.jobId;
      delete menuJobBoxEl.dataset.jobMode;
      menuJobBoxEl.innerHTML = "";
      return;
    }

    const isDone = job.status === "completed";
    const pct = isDone ? 100 : Math.max(2, Math.min(100, Math.round(job.progress || 0)));
    const statusParts = [];
    if (job.status === "downloading") {
      statusParts.push(`%${Math.round(job.progress || 0)}`);
      if (job.speed) statusParts.push(job.speed);
      if (job.eta) statusParts.push(`~${job.eta}`);
    } else if (job.status === "processing") {
      statusParts.push(job.format === "gif" ? "GIF hazırlanıyor..." : "İşleniyor...");
    } else if (job.status === "completed") {
      statusParts.push("Tamamlandı");
    } else if (job.status === "ready") {
      statusParts.push("Kaydediliyor...");
    } else {
      statusParts.push("Hazırlanıyor...");
    }

    const mode = isDone ? (job.output_path || job.save_mode === "ask_browser" ? "done_reveal" : "done_plain") : "active";
    menuJobBoxEl.classList.add("visible");

    if (menuJobBoxEl.dataset.jobId === String(job.id) && menuJobBoxEl.dataset.jobMode === mode) {
      const strongEl = menuJobBoxEl.querySelector(".menu-job-title");
      const metaEl = menuJobBoxEl.querySelector(".menu-job-meta");
      const barEl = menuJobBoxEl.querySelector(".menu-job-bar");
      const fillEl = barEl?.firstElementChild;
      if (strongEl) strongEl.textContent = jobShortLabel(job);
      if (metaEl) metaEl.textContent = statusParts.join(" · ");
      if (barEl) barEl.className = isDone ? "menu-job-bar done" : "menu-job-bar";
      if (fillEl) fillEl.style.width = `${pct}%`;
      return;
    }

    menuJobBoxEl.dataset.jobId = String(job.id);
    menuJobBoxEl.dataset.jobMode = mode;
    menuJobBoxEl.innerHTML = "";

    const row = document.createElement("div");
    row.className = "menu-job-row";

    const infoWrap = document.createElement("div");
    const strong = document.createElement("div");
    strong.className = "menu-job-title";
    strong.style.fontWeight = "600";
    strong.textContent = jobShortLabel(job);
    const meta = document.createElement("div");
    meta.className = "menu-job-meta";
    meta.textContent = statusParts.join(" · ");
    infoWrap.appendChild(strong);
    infoWrap.appendChild(meta);
    row.appendChild(infoWrap);

    if (isDone && (job.output_path || job.save_mode === "ask_browser")) {
      const revealBtn = document.createElement("button");
      revealBtn.type = "button";
      revealBtn.className = "menu-job-btn reveal";
      revealBtn.textContent = "Aç";
      revealBtn.title = "Klasörde Göster";
      revealBtn.addEventListener("click", async (e) => {
        if (!e.isTrusted) return;
        e.stopPropagation();
        closeMenu();
        try {
          await chrome.runtime.sendMessage({
            action: "revealJob",
            jobId: job.id,
            preferBrowserDownload: !job.output_path && job.save_mode === "ask_browser",
          });
        } catch {}
      });
      row.appendChild(revealBtn);
    } else if (!isDone) {
      const cancelBtn = document.createElement("button");
      cancelBtn.type = "button";
      cancelBtn.className = "menu-job-btn";
      cancelBtn.textContent = "İptal";
      cancelBtn.addEventListener("click", async (e) => {
        if (!e.isTrusted) return;
        e.stopPropagation();
        cancelBtn.disabled = true;
        cancelBtn.textContent = "...";
        try {
          const res = await chrome.runtime.sendMessage({ action: "cancelJob", jobId: job.id });
          if (res?.ok && Array.isArray(res.jobs)) {
            ingestJobs(res.jobs);
          }
        } catch {}
        closeMenu();
      });
      row.appendChild(cancelBtn);
    }

    const bar = document.createElement("div");
    bar.className = isDone ? "menu-job-bar done" : "menu-job-bar";
    const fill = document.createElement("div");
    fill.style.width = `${pct}%`;
    bar.appendChild(fill);

    menuJobBoxEl.appendChild(row);
    menuJobBoxEl.appendChild(bar);
    if (menuEl && menuEl.classList.contains("open")) {
      positionMenu();
    }
  }

  function ensureMenuEl() {
    ensureShadowUI();
    if (menuEl && menuEl.isConnected) return;
    menuEl = document.createElement("div");
    menuEl.className = "menu";
    menuEl.dataset.theme = detectPageTheme();

    menuJobBoxEl = document.createElement("div");
    menuJobBoxEl.className = "menu-job-box";
    menuEl.appendChild(menuJobBoxEl);

    const header = document.createElement("div");
    header.className = "menu-title";
    header.innerHTML = `<span>Kalite Seç</span>`;
    menuEl.appendChild(header);

    for (const f of FORMATS) {
      const group = document.createElement("div");
      group.className = f.id === "gif" ? "menu-group sub-up" : "menu-group";
      if (f.dynamic) {
        group.dataset.dynamicFmt = f.id;
        group.style.display = "none";
      }

      const item = document.createElement("button");
      item.type = "button";
      item.className = f.uhd ? "menu-item uhd" : "menu-item";
      const left = document.createElement("span");
      left.textContent = f.label;
      const right = document.createElement("span");
      right.className = "menu-sub";
      right.textContent = f.sub;
      item.appendChild(left);
      item.appendChild(right);
      item.addEventListener("click", async (e) => {
        if (!e.isTrusted) return;
        e.stopPropagation();
        const ctx = activeMenuContext || getPageVideoContext(false);
        const clipStart = f.id === "gif" ? getActiveVideoCurrentTime(ctx.videoEl) : null;
        const extra = menuEl?.__readMenuExtraOpts ? menuEl.__readMenuExtraOpts(f.id, clipStart, f.id === "gif" ? 15 : null) : { clipStart, clipDuration: f.id === "gif" ? 15 : null, clipEnd: null, playlistMode: false };
        if (extra.invalid) return;
        closeMenu();
        await triggerDownload(extra.playlistMode ? location.href : ctx.url, f.id, ctx.title, {
          clipStart: extra.clipStart,
          clipDuration: extra.clipDuration,
          clipEnd: extra.clipEnd,
          playlistMode: extra.playlistMode,
          imageUrl: ctx.imageUrl ?? null,
        });
      });
      group.appendChild(item);

      if (f.children && f.children.length) {
        const sub = document.createElement("div");
        sub.className = "submenu";
        for (const ch of f.children) {
          const subBtn = document.createElement("button");
          subBtn.type = "button";
          subBtn.className = "submenu-item";
          const sLeft = document.createElement("span");
          sLeft.textContent = ch.label;
          const sRight = document.createElement("span");
          sRight.className = "menu-sub";
          sRight.textContent = ch.sub;
          subBtn.appendChild(sLeft);
          subBtn.appendChild(sRight);
          subBtn.addEventListener("click", async (e) => {
            if (!e.isTrusted) return;
            e.stopPropagation();
            const ctx = activeMenuContext || getPageVideoContext(false);
            const clipStart =
              ch.gifMode === "now"
                ? getActiveVideoCurrentTime(ctx.videoEl)
                : ch.gifMode === "start" || ch.gifMode === "full"
                  ? 0
                  : null;
            const extra = menuEl?.__readMenuExtraOpts ? menuEl.__readMenuExtraOpts(f.id, clipStart, ch.clipDuration ?? null) : { clipStart, clipDuration: ch.clipDuration ?? null, clipEnd: null, playlistMode: false };
            if (extra.invalid) return;
            closeMenu();
            await triggerDownload(extra.playlistMode ? location.href : ctx.url, f.id, ctx.title, {
              fps: ch.fps ?? null,
              audioBitrate: ch.audioBitrate ?? null,
              clipStart: extra.clipStart,
              clipDuration: extra.clipDuration,
              clipEnd: extra.clipEnd,
              playlistMode: extra.playlistMode,
              imageUrl: ctx.imageUrl ?? null,
            });
          });
          sub.appendChild(subBtn);
        }
        group.appendChild(sub);
      }

      menuEl.appendChild(group);
    }

    function parseMenuTime(raw) {
      const s = String(raw || "").trim();
      if (!s) return null;
      if (/^\d+(?:\.\d+)?$/.test(s)) {
        const v = Number(s);
        return Number.isFinite(v) && v >= 0 ? v : null;
      }
      const parts = s.split(":").map((p) => p.trim());
      if (parts.length < 2 || parts.length > 3 || parts.some((p) => !/^\d+(?:\.\d+)?$/.test(p))) return null;
      let total = 0;
      for (const p of parts) total = total * 60 + Number(p);
      return Number.isFinite(total) && total >= 0 ? total : null;
    }

    function readMenuExtraOpts(fmtId, fallbackClipStart, fallbackClipDur) {
      const playlistMode = Boolean(menuPlaylistRowEl && menuPlaylistRowEl.style.display !== "none" && menuPlaylistCheckEl?.checked);
      if (playlistMode) {
        return { clipStart: null, clipDuration: null, clipEnd: null, playlistMode: true };
      }
      const ms = parseMenuTime(menuClipStartEl?.value);
      const me = parseMenuTime(menuClipEndEl?.value);
      if (ms !== null && me !== null && me <= ms) {
        showToast("Bitiş zamanı başlangıçtan büyük olmalı.", "warn");
        return { invalid: true };
      }
      if (ms !== null || me !== null) {
        const st = ms ?? 0;
        if (fmtId === "gif" && me !== null) {
          return { clipStart: st, clipDuration: Math.min(20, Math.max(1, me - st)), clipEnd: null, playlistMode: false };
        }
        return { clipStart: st, clipDuration: null, clipEnd: me, playlistMode: false };
      }
      return { clipStart: fallbackClipStart, clipDuration: fallbackClipDur, clipEnd: null, playlistMode: false };
    }

    const divider = document.createElement("div");
    divider.className = "menu-divider";
    menuEl.appendChild(divider);

    const moreDrawer = document.createElement("details");
    moreDrawer.className = "menu-more";
    moreDrawer.addEventListener("click", (e) => e.stopPropagation());
    moreDrawer.addEventListener("toggle", () => {
      requestAnimationFrame(() => positionMenu());
    });
    const moreSummary = document.createElement("summary");
    moreSummary.className = "menu-more-summary";
    const moreTitle = document.createElement("span");
    moreTitle.textContent = "Seçenekler";
    const moreBadge = document.createElement("span");
    moreBadge.className = "menu-more-badge";
    moreBadge.textContent = "Aktif";
    moreSummary.appendChild(moreTitle);
    moreSummary.appendChild(moreBadge);
    moreDrawer.appendChild(moreSummary);

    const moreBody = document.createElement("div");
    moreBody.className = "menu-more-body";
    moreDrawer.appendChild(moreBody);
    menuEl.appendChild(moreDrawer);

    function updateMenuMoreBadge() {
      const hasClip = Boolean(menuClipStartEl?.value?.trim() || menuClipEndEl?.value?.trim());
      const hasSub = Boolean(menuSubModeEl && menuSubModeEl.value !== "off");
      const hasDc = Boolean(discordCheckEl?.checked);
      const hasPl = Boolean(menuPlaylistRowEl && menuPlaylistRowEl.style.display !== "none" && menuPlaylistCheckEl?.checked);
      moreBadge.style.display = hasClip || hasSub || hasDc || hasPl ? "inline-block" : "none";
    }
    menuEl.__updateMenuMoreBadge = updateMenuMoreBadge;

    const clipRow = document.createElement("div");
    clipRow.className = "menu-clip-row";
    clipRow.addEventListener("click", (e) => e.stopPropagation());
    const clipLbl = document.createElement("span");
    clipLbl.textContent = "Kesit";
    menuClipStartEl = document.createElement("input");
    menuClipStartEl.type = "text";
    menuClipStartEl.placeholder = "00:00";
    menuClipStartEl.maxLength = 10;
    const clipSep = document.createElement("span");
    clipSep.textContent = "–";
    menuClipEndEl = document.createElement("input");
    menuClipEndEl.type = "text";
    menuClipEndEl.placeholder = "01:30";
    menuClipEndEl.maxLength = 10;
    clipRow.appendChild(clipLbl);
    clipRow.appendChild(menuClipStartEl);
    clipRow.appendChild(clipSep);
    clipRow.appendChild(menuClipEndEl);
    moreBody.appendChild(clipRow);

    function formatMenuClock(sec) {
      const s = Math.max(0, Math.floor(Number(sec) || 0));
      const h = Math.floor(s / 3600);
      const m = Math.floor((s % 3600) / 60);
      const r = s % 60;
      const pad = (n) => String(n).padStart(2, "0");
      return h > 0 ? `${h}:${pad(m)}:${pad(r)}` : `${pad(m)}:${pad(r)}`;
    }

    function syncMenuSliderFill() {
      if (!menuClipSliderFillEl || menuVideoDuration <= 1) return;
      const max = menuVideoDuration;
      const s = Math.max(0, Math.min(max - 1, Number(menuClipRangeStartEl.value) || 0));
      const e = Math.max(s + 1, Math.min(max, Number(menuClipRangeEndEl.value) || max));
      menuClipRangeStartEl.value = String(s);
      menuClipRangeEndEl.value = String(e);
      menuClipSliderFillEl.style.left = `${(s / max) * 100}%`;
      menuClipSliderFillEl.style.width = `${((e - s) / max) * 100}%`;
    }

    menuClipSliderWrapEl = document.createElement("div");
    menuClipSliderWrapEl.className = "menu-clip-slider";
    menuClipSliderWrapEl.addEventListener("click", (e) => e.stopPropagation());
    const sliderTrack = document.createElement("div");
    sliderTrack.className = "menu-clip-slider-track";
    menuClipSliderFillEl = document.createElement("div");
    menuClipSliderFillEl.className = "menu-clip-slider-fill";
    sliderTrack.appendChild(menuClipSliderFillEl);
    menuClipRangeStartEl = document.createElement("input");
    menuClipRangeStartEl.type = "range";
    menuClipRangeStartEl.min = "0";
    menuClipRangeStartEl.max = "100";
    menuClipRangeStartEl.value = "0";
    menuClipRangeStartEl.step = "1";
    menuClipRangeEndEl = document.createElement("input");
    menuClipRangeEndEl.type = "range";
    menuClipRangeEndEl.min = "0";
    menuClipRangeEndEl.max = "100";
    menuClipRangeEndEl.value = "100";
    menuClipRangeEndEl.step = "1";
    menuClipRangeStartEl.addEventListener("input", () => {
      let s = Number(menuClipRangeStartEl.value) || 0;
      const e = Number(menuClipRangeEndEl.value) || menuVideoDuration;
      if (s >= e) s = Math.max(0, e - 1);
      menuClipRangeStartEl.value = String(s);
      menuClipStartEl.value = s > 0 ? formatMenuClock(s) : "";
      if (e < menuVideoDuration) menuClipEndEl.value = formatMenuClock(e);
      syncMenuSliderFill();
      updateMenuMoreBadge();
    });
    menuClipRangeEndEl.addEventListener("input", () => {
      const s = Number(menuClipRangeStartEl.value) || 0;
      let e = Number(menuClipRangeEndEl.value) || menuVideoDuration;
      if (e <= s) e = Math.min(menuVideoDuration, s + 1);
      menuClipRangeEndEl.value = String(e);
      menuClipEndEl.value = e < menuVideoDuration ? formatMenuClock(e) : "";
      if (s > 0) menuClipStartEl.value = formatMenuClock(s);
      syncMenuSliderFill();
      updateMenuMoreBadge();
    });
    menuClipStartEl.addEventListener("input", () => {
      updateMenuMoreBadge();
      if (menuVideoDuration <= 1) return;
      const raw = menuClipStartEl.value.trim();
      if (!raw) { menuClipRangeStartEl.value = "0"; syncMenuSliderFill(); return; }
      const s = parseMenuTime(raw);
      if (s !== null) {
        menuClipRangeStartEl.value = String(Math.min(menuVideoDuration - 1, Math.floor(s)));
        syncMenuSliderFill();
      }
    });
    menuClipEndEl.addEventListener("input", () => {
      updateMenuMoreBadge();
      if (menuVideoDuration <= 1) return;
      const raw = menuClipEndEl.value.trim();
      if (!raw) { menuClipRangeEndEl.value = String(menuVideoDuration); syncMenuSliderFill(); return; }
      const e = parseMenuTime(raw);
      if (e !== null) {
        menuClipRangeEndEl.value = String(Math.min(menuVideoDuration, Math.floor(e)));
        syncMenuSliderFill();
      }
    });
    menuClipSliderWrapEl.appendChild(sliderTrack);
    menuClipSliderWrapEl.appendChild(menuClipRangeStartEl);
    menuClipSliderWrapEl.appendChild(menuClipRangeEndEl);
    moreBody.appendChild(menuClipSliderWrapEl);
    menuEl.__syncMenuSlider = (dur) => {
      menuVideoDuration = Number.isFinite(dur) && dur > 1 ? Math.floor(dur) : 0;
      if (menuVideoDuration <= 1) {
        menuClipSliderWrapEl.style.display = "none";
        if (menuClipEndEl) menuClipEndEl.placeholder = "01:30";
        updateMenuMoreBadge();
        return;
      }
      if (menuClipEndEl) menuClipEndEl.placeholder = formatMenuClock(menuVideoDuration);
      menuClipRangeStartEl.max = String(menuVideoDuration);
      menuClipRangeEndEl.max = String(menuVideoDuration);
      const s = parseMenuTime(menuClipStartEl.value);
      const e = parseMenuTime(menuClipEndEl.value);
      menuClipRangeStartEl.value = String(s !== null ? Math.min(menuVideoDuration - 1, Math.floor(s)) : 0);
      menuClipRangeEndEl.value = String(e !== null ? Math.min(menuVideoDuration, Math.floor(e)) : menuVideoDuration);
      menuClipSliderWrapEl.style.display = "flex";
      syncMenuSliderFill();
      updateMenuMoreBadge();
    };

    const subRow = document.createElement("div");
    subRow.className = "menu-sub-row";
    subRow.addEventListener("click", (e) => e.stopPropagation());
    const subLbl = document.createElement("span");
    subLbl.textContent = "Altyazı";
    menuSubModeEl = document.createElement("select");
    for (const [val, txt] of [["off", "Kapalı"], ["soft", "MP4 Göm"], ["hard", "Yak"]]) {
      const opt = document.createElement("option");
      opt.value = val;
      opt.textContent = txt;
      menuSubModeEl.appendChild(opt);
    }
    menuSubModeEl.value = subtitleMode;
    menuSubModeEl.addEventListener("change", async () => {
      subtitleMode = menuSubModeEl.value;
      updateMenuMoreBadge();
      if (!chrome.runtime?.id) return;
      try { await chrome.runtime.sendMessage({ action: "saveSettings", settings: { subtitleMode } }); } catch {}
    });
    menuSubLangEl = document.createElement("select");
    for (const [val, txt] of [["tr", "TR"], ["en", "EN"], ["tr,en", "TR+EN"], ["auto", "Oto"]]) {
      const opt = document.createElement("option");
      opt.value = val;
      opt.textContent = txt;
      menuSubLangEl.appendChild(opt);
    }
    menuSubLangEl.value = subtitleLang;
    menuSubLangEl.addEventListener("change", async () => {
      subtitleLang = menuSubLangEl.value;
      if (!chrome.runtime?.id) return;
      try { await chrome.runtime.sendMessage({ action: "saveSettings", settings: { subtitleLang } }); } catch {}
    });
    const srtBtn = document.createElement("button");
    srtBtn.type = "button";
    srtBtn.className = "menu-srt-btn";
    srtBtn.textContent = ".SRT";
    srtBtn.title = "Sadece .srt altyazı dosyasını indir";
    srtBtn.addEventListener("click", (e) => {
      if (!e.isTrusted) return;
      e.stopPropagation();
      const ctx = activeMenuContext;
      if (!ctx) return;
      closeMenu();
      triggerDownload(ctx.url, "srt", ctx.title, { imageUrl: ctx.imageUrl || null });
    });
    subRow.appendChild(subLbl);
    subRow.appendChild(menuSubModeEl);
    subRow.appendChild(menuSubLangEl);
    subRow.appendChild(srtBtn);
    moreBody.appendChild(subRow);

    menuPlaylistRowEl = document.createElement("label");
    menuPlaylistRowEl.className = "menu-switch-row";
    menuPlaylistRowEl.style.display = "none";
    menuPlaylistRowEl.title = "İşaretlenirse oynatma listesindeki tüm videolar (en fazla 25) toplu indirilir";
    const plText = document.createElement("span");
    plText.textContent = "Tüm listeyi indir (Toplu)";
    const plSwWrap = document.createElement("span");
    plSwWrap.className = "switch-wrap";
    menuPlaylistCheckEl = document.createElement("input");
    menuPlaylistCheckEl.type = "checkbox";
    menuPlaylistCheckEl.addEventListener("change", () => updateMenuMoreBadge());
    const plSlider = document.createElement("span");
    plSlider.className = "switch-slider";
    plSwWrap.appendChild(menuPlaylistCheckEl);
    plSwWrap.appendChild(plSlider);
    menuPlaylistRowEl.addEventListener("click", (e) => e.stopPropagation());
    menuPlaylistRowEl.appendChild(plText);
    menuPlaylistRowEl.appendChild(plSwWrap);
    moreBody.appendChild(menuPlaylistRowEl);

    menuEl.__readMenuExtraOpts = readMenuExtraOpts;

    const dcLabel = document.createElement("label");
    dcLabel.className = "menu-switch-row";
    dcLabel.title = "Seçilirse dosya Discord için 10 MB altına sıkıştırılır (2K/4K hariç)";
    const dcText = document.createElement("span");
    dcText.textContent = "Discord <10 MB";
    const swWrap = document.createElement("span");
    swWrap.className = "switch-wrap";
    discordCheckEl = document.createElement("input");
    discordCheckEl.type = "checkbox";
    discordCheckEl.checked = discordLimit;
    const swSlider = document.createElement("span");
    swSlider.className = "switch-slider";
    swWrap.appendChild(discordCheckEl);
    swWrap.appendChild(swSlider);

    dcLabel.addEventListener("click", (e) => e.stopPropagation());
    discordCheckEl.addEventListener("change", async (e) => {
      if (!e.isTrusted) {
        discordCheckEl.checked = discordLimit;
        return;
      }
      discordLimit = discordCheckEl.checked;
      updateMenuMoreBadge();
      if (!chrome.runtime?.id) return;
      try {
        await chrome.runtime.sendMessage({
          action: "saveSettings",
          settings: { discordLimit },
        });
      } catch {}
    });
    dcLabel.appendChild(dcText);
    dcLabel.appendChild(swWrap);
    moreBody.appendChild(dcLabel);

    shadowRoot.appendChild(menuEl);
  }

  function showToast(message, type = "info") {
    ensureShadowUI();
    const el = document.createElement("div");
    el.className = `toast ${type}`;
    el.textContent = message;
    toastContainer.appendChild(el);
    setTimeout(() => el.remove(), 3400);
  }

  function positionMenu() {
    if (!menuEl || !activeMenuContext?.anchor) return;
    const anchorEl = activeMenuContext.anchor;
    const rect = anchorEl.getBoundingClientRect();
    const mw = menuEl.offsetWidth || 200;
    const mh = menuEl.offsetHeight || 300;
    const vw = window.innerWidth || 1280;
    const vh = window.innerHeight || 800;

    let left = rect.left;
    if (left + mw > vw - 12) left = rect.right - mw;
    if (left < 12) left = 12;
    if (left + mw > vw - 12) left = Math.max(12, vw - mw - 12);

    let top = rect.bottom + 8;
    if (top + mh > vh - 12) top = rect.top - mh - 8;
    if (top < 12) top = Math.max(12, vh - mh - 12);

    menuEl.style.left = `${Math.round(left)}px`;
    menuEl.style.top = `${Math.round(top)}px`;

    const spaceRight = vw - (left + mw);
    const spaceLeft = left;
    const flipLeft = spaceRight < 176 && spaceLeft > spaceRight;
    menuEl.classList.toggle("flip-left", flipLeft);

    const groups = menuEl.querySelectorAll(".menu-group");
    for (const grp of groups) {
      const sub = grp.querySelector(".submenu");
      if (!sub) continue;
      const gr = grp.getBoundingClientRect();
      const subEstH = Math.max(115, sub.children.length * 34 + 14);
      const roomBelow = vh - gr.top - 12;
      const roomAbove = gr.bottom - 12;
      grp.classList.toggle("sub-up", roomBelow < subEstH && roomAbove > roomBelow);
    }
  }

  function openMenu(anchorEl, ctx) {
    ensureMenuEl();
    menuEl.dataset.theme = detectPageTheme();
    if (discordCheckEl) discordCheckEl.checked = discordLimit;
    if (menuSubModeEl) menuSubModeEl.value = subtitleMode;
    if (menuSubLangEl) menuSubLangEl.value = subtitleLang;
    if (menuEl.classList.contains("open") && activeMenuContext?.anchor === anchorEl) {
      closeMenu();
      return;
    }
    activeMenuContext = { ...ctx, anchor: anchorEl };
    const nextMediaKey = extractMediaKey(ctx.url || "");
    if (nextMediaKey !== lastMenuMediaKey) {
      lastMenuMediaKey = nextMediaKey;
      if (menuClipStartEl) menuClipStartEl.value = "";
      if (menuClipEndEl) menuClipEndEl.value = "";
    }
    renderMenuActiveJob();
    if (menuEl.__syncMenuSlider) {
      const vEl = ctx.videoEl || findMostVisibleVideo();
      menuEl.__syncMenuSlider(vEl && Number.isFinite(vEl.duration) ? vEl.duration : 0);
    }

    const q = ctx.qualities || probeYouTubeQualities();
    const el4k = menuEl.querySelector('[data-dynamic-fmt="2160p"]');
    const el2k = menuEl.querySelector('[data-dynamic-fmt="1440p"]');
    if (el4k) el4k.style.display = q.has4k ? "" : "none";
    if (el2k) el2k.style.display = q.has2k ? "" : "none";
    if (menuPlaylistRowEl) {
      const hasList = SITE === "youtube" && Boolean(new URLSearchParams(location.search).get("list"));
      menuPlaylistRowEl.style.display = hasList ? "flex" : "none";
      if (menuPlaylistCheckEl) {
        menuPlaylistCheckEl.checked = hasList && location.pathname === "/playlist";
      }
    }
    if (menuEl.__updateMenuMoreBadge) menuEl.__updateMenuMoreBadge();
    menuEl.classList.add("open");
    positionMenu();
  }

  function closeMenu() {
    if (menuEl) menuEl.classList.remove("open");
    activeMenuContext = null;
  }

  async function triggerDownload(url, format, title, opts = {}) {
    if (!chrome.runtime?.id) {
      showToast("Eklenti güncellendi — sayfayı yenileyip (F5) tekrar deneyin.", "warn");
      return;
    }
    const isUhd = format === "2160p" || format === "1440p" || format === "srt";
    const key = extractMediaKey(url);
    if (key) {
      optimisticStates.set(key, {
        state: "preparing",
        label: saveMode === "ask_now" ? "Kayıt yeri..." : "Hazırlanıyor",
        ts: Date.now(),
      });
      refreshAllButtons();
    }

    try {
      const res = await chrome.runtime.sendMessage({
        action: "startDownload",
        url,
        format,
        fps: opts.fps ?? null,
        audioBitrate: opts.audioBitrate ?? null,
        discordLimit: isUhd ? false : discordLimit,
        clipStart: opts.clipStart ?? null,
        clipDuration: opts.clipDuration ?? null,
        clipEnd: opts.clipEnd ?? null,
        playlistMode: Boolean(opts.playlistMode),
        subtitleMode,
        subtitleLang,
        imageUrl: opts.imageUrl ?? null,
        title: title || document.title,
        quietToast: true,
      });
      if (!res?.ok || res.status === "cancelled") {
        if (key) optimisticStates.delete(key);
        refreshAllButtons();
      } else if (res.job) {
        seenActiveJobIds.add(res.job.id);
        if (key) optimisticStates.delete(key);
        const others = lastJobs.filter((j) => j.id !== res.job.id);
        ingestJobs([res.job, ...others]);
      }
    } catch {
      if (key) optimisticStates.delete(key);
      refreshAllButtons();
      showToast("Eklenti ile iletişim kurulamadı. Sayfayı yenileyip (F5) tekrar deneyin.", "error");
    }
  }

  function getCleanTitle() {
    if (SITE === "youtube") {
      if (location.pathname.startsWith("/shorts/")) {
        const shortTitle =
          document.querySelector("ytd-reel-video-renderer[is-active] h2.ytShortsVideoTitleViewModelShortsVideoTitle") ||
          document.querySelector("ytd-reel-video-renderer[is-active] h2") ||
          document.querySelector("h2.ytd-reel-player-header-renderer");
        const txt = shortTitle?.textContent?.trim() || "";
        if (txt && txt.toLowerCase() !== "shorts") return txt;
      } else {
        const visibleMeta = Array.from(document.querySelectorAll("ytd-watch-metadata")).find((el) =>
          isVisiblyRendered(el)
        );
        const watchTitle =
          visibleMeta?.querySelector("h1 yt-formatted-string") ||
          visibleMeta?.querySelector("h1") ||
          document.querySelector("ytd-watch-metadata h1 yt-formatted-string") ||
          document.querySelector("h1.ytd-watch-metadata");
        if (watchTitle?.textContent?.trim()) return watchTitle.textContent.trim();
      }
    }
    return document.title || "";
  }

  function canonicalizeXStatusUrl(rawHref) {
    if (!rawHref) return null;
    try {
      const u = new URL(rawHref, location.origin);
      const m = u.pathname.match(/^\/([^/]+)\/status\/(\d+)/);
      if (m) return `${u.origin}/${m[1]}/status/${m[2]}`;
    } catch {}
    return null;
  }

  function getTweetTitle(article) {
    const textEl = article.querySelector('[data-testid="tweetText"]');
    const userEl = article.querySelector('[data-testid="User-Name"] a span');
    const txt = textEl?.textContent?.trim()?.replace(/\s+/g, " ")?.slice(0, 80);
    const usr = userEl?.textContent?.trim();
    if (usr && txt) return `${usr} - ${txt}`;
    return txt || usr || document.title;
  }

  function getTweetActionBar(article) {
    const groups = Array.from(article.querySelectorAll('[role="group"]'));
    if (!groups.length) return null;
    const actionGroup = groups.find((g) =>
      g.querySelector('[data-testid="reply"], [data-testid="like"], [data-testid="unlike"], [data-testid="bookmark"]')
    );
    return actionGroup || groups[groups.length - 1];
  }

  function getTweetPermalink(article, videoEl = null) {
    if (videoEl) {
      let node = videoEl.parentElement;
      while (node && node !== article) {
        if (node.getAttribute?.("role") === "link" || node.getAttribute?.("tabindex") === "0") {
          const quotedStatus = node.querySelector('a[href*="/status/"]');
          const qCanon = canonicalizeXStatusUrl(quotedStatus?.href);
          if (qCanon) return qCanon;
        }
        node = node.parentElement;
      }
    }
    const timeLink = article.querySelector('a[href*="/status/"] time')?.closest("a");
    const tCanon = canonicalizeXStatusUrl(timeLink?.href);
    if (tCanon) return tCanon;
    const anyStatus = article.querySelector('a[href*="/status/"]');
    const aCanon = canonicalizeXStatusUrl(anyStatus?.href);
    if (aCanon) return aCanon;
    return canonicalizeXStatusUrl(location.href);
  }

  function resolveTikTokCardPermalink(card, videoEl) {
    const directLink = card?.querySelector('a[href*="/video/"]')?.href;
    if (directLink) return directLink;
    const wrap = videoEl?.closest('[id^="xgwrapper-"]') || card?.querySelector('[id^="xgwrapper-"]');
    const match = wrap?.id?.match(/(\d{15,22})$/);
    if (match) {
      const authorHref = card?.querySelector('a[href^="/@"]')?.getAttribute("href");
      let author = "/@tiktok";
      if (authorHref) {
        try {
          const m = new URL(authorHref, location.origin).pathname.match(/^\/@[^/]+/);
          author = m ? m[0] : "/@tiktok";
        } catch {}
      }
      return `${location.origin}${author}/video/${match[1]}`;
    }
    return location.href;
  }

  function resolveInstagramPermalink(videoEl, explicitCard) {
    const container =
      explicitCard ||
      videoEl?.closest("article") ||
      videoEl?.closest('[role="dialog"]') ||
      videoEl?.closest('[role="presentation"]') ||
      videoEl?.closest("section") ||
      videoEl?.parentElement?.parentElement?.parentElement;
    const link = container?.querySelector('a[href*="/reel/"], a[href*="/reels/"], a[href*="/p/"]')?.href;
    if (link && /\/(reel|reels|p)\/[^/?#]+/.test(link)) return link;
    if (/\/(reel|reels|p)\/[^/?#]+/.test(location.pathname)) {
      return location.href;
    }
    return location.href;
  }

  function findMostVisibleVideo() {
    const videos = document.querySelectorAll("video");
    let best = null;
    let bestScore = 0;
    const vw = window.innerWidth || 1280;
    const vh = window.innerHeight || 800;
    for (const v of videos) {
      if (v.offsetWidth < 120 || v.offsetHeight < 120) continue;
      const r = v.getBoundingClientRect();
      if (r.width < 120 || r.height < 120) continue;
      const visibleH = Math.max(0, Math.min(r.bottom, vh) - Math.max(r.top, 0));
      const visibleW = Math.max(0, Math.min(r.right, vw) - Math.max(r.left, 0));
      if (visibleH <= 0 || visibleW <= 0) continue;
      const score = visibleH * visibleW * (v.paused ? 1 : 2) * (v.readyState >= 1 ? 1.5 : 0.5);
      if (score > bestScore) {
        bestScore = score;
        best = v;
      }
    }
    return best;
  }

  function getPageVideoContext(includeQualities = true) {
    const visVideo = findMostVisibleVideo();
    const currentTime = getActiveVideoCurrentTime(visVideo);
    const duration = visVideo && Number.isFinite(visVideo.duration) && visVideo.duration > 0 ? Math.floor(visVideo.duration) : null;
    if (SITE === "youtube") {
      return {
        url: location.href,
        title: getCleanTitle(),
        videoEl: visVideo,
        currentTime,
        duration,
        qualities: includeQualities ? probeYouTubeQualities() : undefined,
      };
    }
    if (SITE === "x") {
      const article = visVideo?.closest("article") || document.querySelector("article video")?.closest("article");
      if (article) {
        const permalink = getTweetPermalink(article, visVideo);
        if (permalink) {
          return { url: permalink, title: getTweetTitle(article), videoEl: visVideo, currentTime, duration };
        }
      }
      const statusCanon = canonicalizeXStatusUrl(location.href);
      if (statusCanon) {
        return { url: statusCanon, title: document.title, videoEl: visVideo, currentTime, duration };
      }
    }
    if (SITE === "instagram") {
      const permalink = resolveInstagramPermalink(visVideo);
      const article = visVideo?.closest("article");
      const caption =
        article?.querySelector("h1")?.textContent?.trim()?.slice(0, 80) ||
        article?.querySelector("span[dir='auto']")?.textContent?.trim()?.slice(0, 80);
      return { url: permalink, title: caption || document.title, videoEl: visVideo, currentTime, duration };
    }
    if (SITE === "tiktok") {
      if (/\/video\/\d+/.test(location.pathname)) {
        return { url: location.href, title: document.title, videoEl: visVideo, currentTime, duration };
      }
      const card =
        visVideo?.closest('[data-e2e="recommend-list-item-container"], article') ||
        visVideo?.closest('[class*="DivItemContainer"], [data-e2e*="item"]');
      const permalink = resolveTikTokCardPermalink(card, visVideo);
      if (permalink && permalink !== location.href) {
        const desc = card?.querySelector('[data-e2e="video-desc"]')?.textContent?.trim()?.slice(0, 80);
        return { url: permalink, title: desc || document.title, videoEl: visVideo, currentTime, duration };
      }
    }
    if (SITE === "reddit") {
      const post =
        visVideo?.closest("shreddit-post") ||
        Array.from(document.querySelectorAll("shreddit-post")).find((p) => isRedditMediaPost(p) && isInViewport(p)) ||
        document.querySelector("shreddit-post");
      if (post) {
        const ctx = resolveRedditPostContext(post);
        const vEl = ctx.videoEl || visVideo;
        const rdDur = vEl && Number.isFinite(vEl.duration) && vEl.duration > 0 ? Math.floor(vEl.duration) : duration;
        return { url: ctx.url, title: ctx.title, videoEl: vEl, currentTime, duration: rdDur };
      }
    }
    if (SITE === "blerp") {
      return getBlerpPageContext();
    }
    return { url: location.href, title: document.title, videoEl: visVideo, currentTime, duration };
  }

  function isVisiblyRendered(el) {
    if (!el || !el.isConnected) return false;
    const r = el.getBoundingClientRect();
    if (r.width <= 0 || r.height <= 0) return false;
    const cs = getComputedStyle(el);
    return cs.display !== "none" && cs.visibility !== "hidden" && cs.opacity !== "0";
  }

  function isInViewport(el) {
    if (!isVisiblyRendered(el)) return false;
    const r = el.getBoundingClientRect();
    const vw = window.innerWidth || 1280;
    const vh = window.innerHeight || 800;
    return r.bottom > 0 && r.top < vh && r.right > 0 && r.left < vw;
  }

  function hasVisibleNativeButton() {
    for (const entry of trackedButtons) {
      if (entry === floatingEntry) continue;
      if (entry.el && entry.el.isConnected && isVisiblyRendered(entry.el)) {
        return true;
      }
    }
    return false;
  }

  function isVideoPageForFloatingFallback() {
    const p = location.pathname || "/";
    if (SITE === "youtube") return p === "/watch" || p.startsWith("/shorts/") || p.startsWith("/live/") || (p === "/playlist" && Boolean(new URLSearchParams(location.search).get("list")));
    if (SITE === "x") return /\/status\/\d+/.test(p) && Boolean(document.querySelector("video"));
    if (SITE === "instagram") return /\/(reel|reels|p)\/[^/?#]+/.test(p) && Boolean(document.querySelector("video"));
    if (SITE === "tiktok") return Boolean(document.querySelector("video"));
    if (SITE === "blerp") return /^\/soundbites\/[^/?#]+/i.test(p);
    if (SITE === "reddit") return /\/comments\/[a-z0-9]+/i.test(p) || Boolean(document.querySelector("shreddit-player, video"));
    if (SITE === "soundcloud") return p.split("/").filter(Boolean).length >= 2;
    return false;
  }

  function updateFloatingVisibility() {
    if (!floatingEl) return;
    const inFullscreen = Boolean(document.fullscreenElement || document.webkitFullscreenElement);
    const shouldShow = !inFullscreen && showFloating && isVideoPageForFloatingFallback() && !hasVisibleNativeButton();
    floatingEl.style.display = shouldShow ? "inline-flex" : "none";
  }

  function registerButton(el, kind, getUrl) {
    const entry = { el, kind, getUrl };
    trackedButtons.add(entry);
    applyStateToButton(entry, detectPageTheme());
    return entry;
  }

  /* ==========================================================================
     YOUTUBE WATCH & SHORTS INJECTION (Strict Global Single-Instance Dedup)
     ========================================================================== */
  function syncYouTubeButtonMetrics(btn, menuRenderer, topLevel) {
    if (!btn) return;
    const refBtn =
      topLevel?.querySelector("button") ||
      menuRenderer?.querySelector("button:not(.hi-yt-btn)");
    if (!refBtn) return;
    const cs = getComputedStyle(refBtn);
    const h = Math.round(parseFloat(cs.height) || 0);
    if (h >= 30 && h <= 48) {
      btn.style.setProperty("--hi-yt-h", `${h}px`);
    }
  }

  function injectYouTubeWatchButton() {
    const p = location.pathname;
    if (p !== "/watch" && !p.startsWith("/live/")) {
      for (const stale of document.querySelectorAll(".hi-yt-btn, .hi-inline-btn")) {
        stale.remove();
      }
      ytInlineBtn = null;
      return;
    }

    const watchMeta = Array.from(document.querySelectorAll("ytd-watch-metadata")).find(
      (el) => el.offsetParent !== null && el.getBoundingClientRect().width > 0
    );
    const topLevel =
      watchMeta?.querySelector("#actions-inner ytd-menu-renderer #top-level-buttons-computed") ||
      watchMeta?.querySelector("ytd-menu-renderer #top-level-buttons-computed") ||
      Array.from(document.querySelectorAll("ytd-watch-metadata #top-level-buttons-computed")).find(
        (el) => el.offsetParent !== null
      );

    if (!topLevel || topLevel.offsetParent === null || !topLevel.querySelector("button")) return;

    const menuRenderer = topLevel.parentElement;
    const useSiblingSlot = Boolean(menuRenderer && menuRenderer.tagName === "YTD-MENU-RENDERER");
    const targetParent = useSiblingSlot ? menuRenderer : topLevel;

    for (const node of document.querySelectorAll(".hi-yt-btn, .hi-inline-btn")) {
      if (node !== ytInlineBtn) node.remove();
    }

    if (ytInlineBtn && ytInlineBtn.isConnected) {
      syncYouTubeButtonMetrics(ytInlineBtn, menuRenderer, topLevel);
      if (ytInlineBtn.parentElement === targetParent && ytInlineBtn.offsetParent !== null) {
        return;
      }
      if (useSiblingSlot) {
        targetParent.insertBefore(ytInlineBtn, topLevel.nextSibling);
      } else {
        targetParent.appendChild(ytInlineBtn);
      }
      return;
    }

    const btn = document.createElement("button");
    btn.type = "button";
    btn.className = "hi-yt-btn";
    createPillInner(btn, "İndir");
    btn.addEventListener("click", (e) => {
      if (!e.isTrusted) return;
      e.preventDefault();
      e.stopPropagation();
      const mainVideo =
        document.querySelector("ytd-watch-flexy video.html5-main-video") ||
        findMostVisibleVideo() ||
        document.querySelector("video");
      openMenu(btn, { url: location.href, title: getCleanTitle(), videoEl: mainVideo });
    });

    if (useSiblingSlot) {
      targetParent.insertBefore(btn, topLevel.nextSibling);
    } else {
      targetParent.appendChild(btn);
    }
    syncYouTubeButtonMetrics(btn, menuRenderer, topLevel);
    ytInlineBtn = btn;
    registerButton(btn, "yt-watch", () => location.href);
  }

  function findDirectChildContaining(parent, target) {
    let cur = target;
    while (cur && cur.parentElement && cur.parentElement !== parent) {
      cur = cur.parentElement;
    }
    return cur && cur.parentElement === parent ? cur : null;
  }

  function findActiveShortsActionBar() {
    const activeReel = document.querySelector("ytd-reel-video-renderer[is-active]");
    const bars = Array.from(document.querySelectorAll("reel-action-bar-view-model"));
    let actionBar =
      activeReel?.querySelector("reel-action-bar-view-model") ||
      bars.find((b) => isInViewport(b)) ||
      activeReel?.querySelector("#actions") ||
      activeReel?.querySelector("like-button-view-model, #like-button")?.parentElement ||
      null;

    if (!actionBar || !isVisiblyRendered(actionBar)) {
      const visibleLike = Array.from(
        document.querySelectorAll("like-button-view-model, #like-button")
      ).find((el) => isInViewport(el));
      if (visibleLike?.parentElement && isVisiblyRendered(visibleLike.parentElement)) {
        actionBar = visibleLike.parentElement;
      }
    }
    if (!actionBar || !isVisiblyRendered(actionBar)) return null;

    let rail = actionBar;
    if (rail.children.length === 1 && rail.firstElementChild?.children?.length >= 2) {
      rail = rail.firstElementChild;
    }
    const reelHost = rail.closest("ytd-reel-video-renderer") || activeReel || rail.parentElement;
    return { rail, reelHost };
  }

  function injectYouTubeShortsButton() {
    if (!location.pathname.startsWith("/shorts/")) {
      for (const stale of document.querySelectorAll(".hi-yt-short")) stale.remove();
      return;
    }
    const found = findActiveShortsActionBar();
    if (!found) return;
    const { rail, reelHost } = found;

    const existing = (reelHost || rail).querySelectorAll(".hi-yt-short");
    if (existing.length > 1) {
      for (let i = 1; i < existing.length; i++) existing[i].remove();
    }
    if (existing.length >= 1 && existing[0].parentElement === rail && isVisiblyRendered(existing[0])) {
      return;
    }
    for (const stale of existing) stale.remove();

    const btn = document.createElement("button");
    btn.type = "button";
    createRailInner(btn, "hi-yt-short");
    btn.addEventListener("click", (e) => {
      if (!e.isTrusted) return;
      e.preventDefault();
      e.stopPropagation();
      const shortVideo = reelHost?.querySelector("video") || findMostVisibleVideo();
      openMenu(btn, { url: location.href, title: getCleanTitle(), videoEl: shortVideo });
    });

    const anchorTarget =
      rail.querySelector("share-button-view-model, #share-button") ||
      rail.querySelector("comments-button-view-model, #comments-button") ||
      rail.querySelector("dislike-button-view-model, #dislike-button") ||
      rail.querySelector("like-button-view-model, #like-button");
    const anchorChild = anchorTarget ? findDirectChildContaining(rail, anchorTarget) : null;
    if (anchorChild) {
      rail.insertBefore(btn, anchorChild.nextSibling);
    } else {
      rail.appendChild(btn);
    }
    registerButton(btn, "yt-short", () =>
      !reelHost || reelHost.hasAttribute("is-active") || isInViewport(btn) ? location.href : ""
    );
  }

  /* ==========================================================================
     X (TWITTER) NATIVE ACTION BAR INJECTION
     ========================================================================== */
  function injectXButtons() {
    const videos = document.querySelectorAll("article video");
    for (const video of videos) {
      const existingBtn = videoButtons.get(video);
      if (existingBtn && existingBtn.isConnected) continue;
      const article = video.closest("article");
      if (!article) continue;

      const existingInArticle = article.querySelectorAll(".hi-x-btn");
      if (existingInArticle.length > 0) {
        for (let i = 1; i < existingInArticle.length; i++) existingInArticle[i].remove();
        videoButtons.set(video, existingInArticle[0]);
        buttonLiveVideo.set(existingInArticle[0], video);
        continue;
      }

      const permalink = getTweetPermalink(article, video);
      const actionBar = getTweetActionBar(article);
      if (!permalink || !actionBar) continue;

      const btn = document.createElement("button");
      btn.type = "button";
      btn.className = "hi-x-btn";
      createPillInner(btn, "");
      btn.setAttribute("aria-label", "Videoyu indir");
      buttonLiveVideo.set(btn, video);
      btn.addEventListener("click", (e) => {
        if (!e.isTrusted) return;
        e.preventDefault();
        e.stopPropagation();
        const curVid = buttonLiveVideo.get(btn);
        const liveVid = curVid?.isConnected ? curVid : article.querySelector("video");
        openMenu(btn, {
          url: getTweetPermalink(article, liveVid) || permalink,
          title: getTweetTitle(article),
          videoEl: liveVid,
        });
      });

      actionBar.appendChild(btn);
      videoButtons.set(video, btn);
      registerButton(btn, "x", () => {
        const curVid = buttonLiveVideo.get(btn);
        const liveVid = curVid?.isConnected ? curVid : article.querySelector("video");
        return getTweetPermalink(article, liveVid) || permalink;
      });
    }
  }

  /* ==========================================================================
     INSTAGRAM & TIKTOK NATIVE ACTION BAR + DISCREET FALLBACK INJECTION
     ========================================================================== */
  function findBestCardHost(video) {
    let host = video.parentElement;
    if (!host) return null;
    for (let depth = 0; depth < 2 && host.parentElement; depth++) {
      const parent = host.parentElement;
      if (parent === document.body || parent.tagName === "ARTICLE" || parent.tagName === "MAIN") break;
      const pw = parent.offsetWidth;
      const ph = parent.offsetHeight;
      if (
        pw >= video.offsetWidth &&
        ph >= video.offsetHeight &&
        pw <= video.offsetWidth * 1.25 &&
        ph <= video.offsetHeight * 1.25
      ) {
        host = parent;
      } else {
        break;
      }
    }
    return host;
  }

  function findInstagramArticleActionBar(article) {
    if (!article) return null;
    const sections = article.querySelectorAll("section");
    for (const sec of sections) {
      if (sec.closest("header") || sec.closest("form") || sec.offsetParent === null) continue;
      const svgs = sec.querySelectorAll("svg");
      if (svgs.length < 3 || svgs.length > 10) continue;
      const directRow = Array.from(sec.children).find((c) => {
        const cs = getComputedStyle(c);
        return cs.display.includes("flex") && cs.flexDirection !== "column" && c.querySelectorAll("svg").length >= 3;
      });
      const row = directRow || sec;
      const r = row.getBoundingClientRect();
      if (r.width >= 160 && r.height >= 28 && r.height <= 80) {
        return row;
      }
    }
    return null;
  }

  function mountDiscreetOverlayButton(video, extraClass, resolveContext) {
    const host = findBestCardHost(video);
    if (!host) return null;
    const existingInHost = host.querySelector(":scope > .hi-media-btn");
    if (existingInHost) {
      videoButtons.set(video, existingInHost);
      return existingInHost;
    }
    if (getComputedStyle(host).position === "static") {
      host.style.position = "relative";
    }
    const btn = document.createElement("button");
    btn.type = "button";
    btn.className = `hi-media-btn ${extraClass || ""}`.trim();
    createPillInner(btn, "");
    btn.setAttribute("aria-label", "Videoyu indir");

    const stopOverlay = (e) => {
      if (!e.isTrusted) return;
      e.stopPropagation();
      e.stopImmediatePropagation?.();
    };
    btn.addEventListener("pointerdown", stopOverlay);
    btn.addEventListener("mousedown", stopOverlay);
    btn.addEventListener("click", (e) => {
      if (!e.isTrusted) return;
      e.preventDefault();
      e.stopPropagation();
      e.stopImmediatePropagation?.();
      openMenu(btn, resolveContext(video));
    });

    host.appendChild(btn);
    videoButtons.set(video, btn);
    registerButton(btn, "overlay", () => resolveContext(video).url);
    return btn;
  }

  function isReadyVideo(video, allowUpgradeFromOverlay = false) {
    const existingBtn = videoButtons.get(video);
    if (existingBtn && existingBtn.isConnected) {
      if (!allowUpgradeFromOverlay || !existingBtn.classList.contains("hi-media-btn")) {
        return false;
      }
    }
    if (smallLoadedVideos.has(video)) return false;
    const ow = video.offsetWidth;
    const oh = video.offsetHeight;
    if (ow === 0 && oh === 0) return false;
    if (ow < 120 || oh < 120) {
      if (video.readyState >= 1) smallLoadedVideos.add(video);
      return false;
    }
    return true;
  }

  function removeFallbackOverlayIfAny(video) {
    const existing = videoButtons.get(video);
    if (existing && existing.classList.contains("hi-media-btn")) {
      existing.remove();
      videoButtons.delete(video);
    }
  }

  const videoFirstSeen = new WeakMap();

  function isInteractiveTag(el) {
    if (!el || el.nodeType !== 1) return false;
    const tag = el.tagName;
    if (tag === "BUTTON" || tag === "A") return true;
    const role = el.getAttribute?.("role");
    return role === "button" || role === "link";
  }

  function findCommonCard(a, b) {
    if (!a || !b) return null;
    let cur = a.parentElement;
    for (let d = 0; d < 22 && cur && cur !== document.body && cur.tagName !== "MAIN"; d++) {
      if (cur.contains(b)) return cur;
      cur = cur.parentElement;
    }
    return null;
  }

  function getActionLabelText(el) {
    if (!el) return "";
    const parts = [
      el.getAttribute?.("aria-label") || "",
      el.getAttribute?.("title") || "",
      el.getAttribute?.("data-e2e") || "",
      el.querySelector?.("svg[aria-label]")?.getAttribute("aria-label") || "",
      el.querySelector?.("svg title")?.textContent || "",
      el.querySelector?.("[data-e2e]")?.getAttribute("data-e2e") || "",
    ];
    return parts.join(" ").toLowerCase();
  }

  const IG_ACTION_RX = /(?:^|[\s\-_/])(like|unlike|comment|share|send|save|remove|beğen|yorum|paylaş|gönder|kaydet)/i;
  const IG_SHARE_RX = /(?:^|[\s\-_/])(share|send|paylaş|gönder)/i;
  const IG_COMMENT_RX = /(?:^|[\s\-_/])(comment|yorum)/i;
  const IG_LIKE_RX = /(?:^|[\s\-_/])(like|unlike|beğen)/i;

  const TT_ACTION_SEL =
    '[data-e2e="like-icon"], [data-e2e="comment-icon"], [data-e2e="share-icon"], [data-e2e="undefined-icon"], [data-e2e="feed-like-icon"], [data-e2e="browse-like-icon"], [data-e2e="browse-comment-icon"], [data-e2e="browse-share-icon"], strong[data-e2e="like-count"], strong[data-e2e="comment-count"], strong[data-e2e="share-count"], strong[data-e2e="undefined-count"], strong[data-e2e="browse-like-count"], strong[data-e2e="browse-comment-count"], strong[data-e2e="browse-share-count"]';
  const TT_ACTION_RX = /(?:^|[\s\-_/])(like|unlike|comment|share|favorite|favourite|bookmark|save|beğen|yorum|paylaş|favori|kaydet)/i;
  const TT_SHARE_RX = /(?:^|[\s\-_/])(share|paylaş)/i;
  const TT_COMMENT_RX = /(?:^|[\s\-_/])(comment|yorum)/i;
  const TT_LIKE_RX = /(?:^|[\s\-_/])(like|beğen)/i;

  function deduplicateControls(list) {
    const out = [];
    for (const el of list) {
      if (!el || !el.isConnected) continue;
      let replaced = false;
      let skip = false;
      for (let i = 0; i < out.length; i++) {
        const cur = out[i];
        if (cur === el || cur.contains(el)) {
          skip = true;
          break;
        }
        if (el.contains(cur)) {
          out[i] = el;
          replaced = true;
          break;
        }
      }
      if (!skip && !replaced) out.push(el);
    }
    return out;
  }

  function insertIntoVerticalRail(rail, btn, anchorChild, isReversed) {
    if (anchorChild && anchorChild.parentElement === rail) {
      rail.insertBefore(btn, isReversed ? anchorChild : anchorChild.nextSibling);
    } else {
      rail.appendChild(btn);
    }
  }

  function bindRailClickStoppers(btn) {
    const stop = (e) => {
      if (!e.isTrusted) return;
      e.stopPropagation();
    };
    btn.addEventListener("pointerdown", stop);
    btn.addEventListener("mousedown", stop);
  }

  function canMountFallbackOverlay(video, isFeedPage) {
    if (!isInViewport(video)) return false;
    if (!isFeedPage) return true;
    const now = Date.now();
    let seenAt = videoFirstSeen.get(video);
    if (!seenAt) {
      videoFirstSeen.set(video, now);
      setTimeout(() => scheduleScan(true), 750);
      return false;
    }
    return now - seenAt >= 700;
  }

  /**
   * Unified YouTube-Shorts-formula right-side vertical action rail discovery for Instagram Reels & TikTok.
   * Locates Like / Comment / Share icon controls visually beside the video (works regardless of DOM nesting
   * depth, virtualized portals, or framework wrapper depth), strictly excludes interactive buttons & any
   * ancestor containing <video>, and picks the tightest vertical column holding distinct action children.
   */
  function findRightSideVerticalRailForVideo(video, opts) {
    const vRect = video.getBoundingClientRect();
    if (vRect.width < 120 || vRect.height < 160) return null;

    const searchRoot = document.querySelector("main") || document.body;
    if (!searchRoot) return null;

    const yPadTop = vRect.height < 420 ? 180 : 60;
    const yPadBottom = vRect.height < 420 ? 220 : 120;
    const isInRightBand = (r) =>
      r.width >= 14 &&
      r.width <= 120 &&
      r.height >= 14 &&
      r.height <= 135 &&
      r.left >= vRect.right - 130 &&
      r.left <= vRect.right + 250 &&
      r.bottom >= vRect.top - yPadTop &&
      r.top <= vRect.bottom + yPadBottom;

    const resolveClickableControl = (el) => {
      const interactive = el.closest('button, div[role="button"], span[role="button"], a');
      if (interactive && !interactive.contains(video)) {
        const ir = interactive.getBoundingClientRect();
        if (ir.width >= 14 && ir.width <= 125 && ir.height >= 14 && ir.height <= 140) {
          return interactive;
        }
      }
      return el.closest("svg") || el;
    };

    const semRaw = [];
    const semSelector = opts.dataE2eSel
      ? `${opts.dataE2eSel}, svg[aria-label], svg title, button[aria-label], div[role="button"][aria-label], span[role="button"][aria-label]`
      : 'svg[aria-label], svg title, button[aria-label], div[role="button"][aria-label], span[role="button"][aria-label]';

    for (const node of searchRoot.querySelectorAll(semSelector)) {
      if (node.closest(".hi-rail-btn, .hi-bar-btn, .hi-media-btn, header, nav, form")) continue;
      if (node.contains(video)) continue;
      const isTitle = node.tagName === "TITLE";
      const target = isTitle ? node.parentElement : node;
      if (!target || target.contains(video)) continue;
      const lbl = isTitle
        ? (node.textContent || "").toLowerCase()
        : getActionLabelText(target);
      const hasE2e = opts.dataE2eRx && opts.dataE2eRx.test(target.getAttribute?.("data-e2e") || "");
      if (!hasE2e && !opts.actionRx.test(lbl)) continue;

      const ctrl = resolveClickableControl(target);
      if (!ctrl || ctrl.contains(video)) continue;
      if (ctrl.closest(".hi-rail-btn, .hi-bar-btn, .hi-media-btn, header, nav, form")) continue;
      const r = ctrl.getBoundingClientRect();
      if (!isInRightBand(r)) continue;
      semRaw.push(ctrl);
    }

    let controls = deduplicateControls(semRaw);
    let usedSemantic = controls.length >= 2;

    if (!usedSemantic) {
      const geoRaw = [];
      for (const el of searchRoot.querySelectorAll('button, div[role="button"], span[role="button"], a')) {
        if (el.classList.contains("hi-media-btn") || el.classList.contains("hi-rail-btn") || el.classList.contains("hi-bar-btn")) continue;
        if (el.closest(".hi-rail-btn, .hi-bar-btn, .hi-media-btn, header, nav, form")) continue;
        if (el.contains(video) || !el.querySelector("svg")) continue;
        const r = el.getBoundingClientRect();
        if (r.width < 18 || r.width > 110 || r.height < 18 || r.height > 125) continue;
        if (r.left < vRect.right - 120 || r.left > vRect.right + 230) continue;
        if (r.bottom < vRect.top + 20 || r.top > vRect.bottom + 100) continue;
        geoRaw.push(el);
      }
      const geoClean = deduplicateControls(geoRaw);
      const clusters = [];
      for (const el of geoClean) {
        const r = el.getBoundingClientRect();
        const cx = r.left + r.width / 2;
        const cy = r.top + r.height / 2;
        let placed = false;
        for (const cl of clusters) {
          if (Math.abs(cx - cl.cx) <= 36) {
            if (!cl.ys.some((y) => Math.abs(y - cy) < 20)) {
              cl.items.push(el);
              cl.ys.push(cy);
              cl.cx = (cl.cx * (cl.items.length - 1) + cx) / cl.items.length;
            }
            placed = true;
            break;
          }
        }
        if (!placed) {
          clusters.push({ cx, ys: [cy], items: [el] });
        }
      }
      let bestCluster = null;
      let bestClusterScore = -Infinity;
      for (const cl of clusters) {
        if (cl.items.length < 3) continue;
        const dist = Math.abs(cl.cx - (vRect.right + 28));
        const sc = cl.items.length * 40 - dist * 0.25;
        if (sc > bestClusterScore) {
          bestClusterScore = sc;
          bestCluster = cl;
        }
      }
      controls = bestCluster ? bestCluster.items : [];
    }

    const minNeeded = usedSemantic ? 2 : 3;
    if (controls.length < minNeeded) return null;

    const railChildren = new Map();
    const railDepth = new Map();
    const railSemantic = new Map();

    for (const ctrl of controls) {
      const isSem =
        (opts.dataE2eRx && opts.dataE2eRx.test(getActionLabelText(ctrl))) ||
        opts.actionRx.test(getActionLabelText(ctrl));
      let prev = ctrl;
      let anc = ctrl.parentElement;
      for (let up = 1; up <= 12 && anc && anc !== document.body && anc !== document.documentElement && anc.tagName !== "MAIN"; up++) {
        if (anc.contains(video)) break;
        if (!isInteractiveTag(anc)) {
          const ar = anc.getBoundingClientRect();
          if (ar.width >= 26 && ar.width <= 165 && ar.height >= 90 && ar.height <= Math.max(vRect.height + 200, 860)) {
            let set = railChildren.get(anc);
            if (!set) {
              set = new Set();
              railChildren.set(anc, set);
            }
            set.add(prev);
            if (!railDepth.has(anc) || up < railDepth.get(anc)) railDepth.set(anc, up);
            if (isSem) railSemantic.set(anc, (railSemantic.get(anc) || 0) + 1);
          }
        }
        prev = anc;
        anc = anc.parentElement;
      }
    }

    let bestRail = null;
    let bestScore = -Infinity;
    for (const [anc, childSet] of railChildren.entries()) {
      if (childSet.size < minNeeded) continue;
      const cs = getComputedStyle(anc);
      const ar = anc.getBoundingClientRect();
      const isVertical =
        cs.flexDirection === "column" ||
        cs.flexDirection === "column-reverse" ||
        ar.height > ar.width * 1.2;
      if (!isVertical) continue;
      const depth = railDepth.get(anc) || 1;
      const sem = railSemantic.get(anc) || 0;
      const score = childSet.size * 120 + sem * 15 - depth * 12 - ar.width * 0.15;
      if (score > bestScore) {
        bestScore = score;
        bestRail = anc;
      }
    }
    if (!bestRail) return null;

    const inRail = controls.filter((c) => bestRail.contains(c));
    const anchorCtrl =
      inRail.find((c) => opts.shareRx.test(getActionLabelText(c))) ||
      inRail.find((c) => opts.commentRx.test(getActionLabelText(c))) ||
      inRail.find((c) => opts.likeRx.test(getActionLabelText(c))) ||
      inRail[Math.min(2, inRail.length - 1)] ||
      null;
    const anchorChild = anchorCtrl ? findDirectChildContaining(bestRail, anchorCtrl) : null;
    const isReversed = getComputedStyle(bestRail).flexDirection === "column-reverse";
    return { rail: bestRail, anchorChild, isReversed, isVertical: true };
  }

  function findInstagramReelsActionRail(video) {
    return findRightSideVerticalRailForVideo(video, {
      actionRx: IG_ACTION_RX,
      shareRx: IG_SHARE_RX,
      commentRx: IG_COMMENT_RX,
      likeRx: IG_LIKE_RX,
    });
  }

  function resolveInstagramContext(v, btn) {
    const card =
      v?.closest("article") ||
      findCommonCard(v, btn) ||
      v?.closest('[role="dialog"]');
    const caption =
      card?.querySelector("h1")?.textContent?.trim()?.slice(0, 80) ||
      card?.querySelector("span[dir='auto']")?.textContent?.trim()?.slice(0, 80);
    return { url: resolveInstagramPermalink(v, card), title: caption || document.title, videoEl: v };
  }

  function injectInstagramButtons() {
    const isReelsPage = /\/(reel|reels)(\/|$)/.test(location.pathname);
    for (const video of document.querySelectorAll("video")) {
      if (!isReadyVideo(video, true)) continue;
      if (videoButtons.get(video)?.isConnected && !isInViewport(video)) continue;

      const reelsRail = findInstagramReelsActionRail(video);
      if (reelsRail) {
        const { rail, anchorChild, isReversed } = reelsRail;
        const existingRailBtn = rail.querySelector(".hi-ig-reel");
        if (existingRailBtn && existingRailBtn.isConnected) {
          removeFallbackOverlayIfAny(video);
          videoButtons.set(video, existingRailBtn);
          buttonLiveVideo.set(existingRailBtn, video);
          continue;
        }
        removeFallbackOverlayIfAny(video);
        const btn = document.createElement("button");
        btn.type = "button";
        createRailInner(btn, "hi-ig-reel");
        btn.setAttribute("aria-label", "Videoyu indir");
        bindRailClickStoppers(btn);
        buttonLiveVideo.set(btn, video);
        btn.addEventListener("click", (e) => {
          if (!e.isTrusted) return;
          e.preventDefault();
          e.stopPropagation();
          const v = buttonLiveVideo.get(btn);
          const liveV = v?.isConnected ? v : findMostVisibleVideo();
          openMenu(btn, resolveInstagramContext(liveV, btn));
        });
        insertIntoVerticalRail(rail, btn, anchorChild, isReversed);
        videoButtons.set(video, btn);
        registerButton(btn, "ig-reel", () => {
          const v = buttonLiveVideo.get(btn);
          const liveV = v?.isConnected ? v : findMostVisibleVideo();
          const card = findCommonCard(liveV, btn);
          const direct = card?.querySelector('a[href*="/reel/"], a[href*="/reels/"], a[href*="/p/"]')?.href;
          if (direct && /\/(reel|reels|p)\/[^/?#]+/.test(direct)) return direct;
          return isInViewport(btn) ? resolveInstagramPermalink(liveV, card) : "";
        });
        continue;
      }

      const barHost = video.closest("article") || video.closest('[role="dialog"]');
      if (barHost) {
        const existingBar = barHost.querySelector(".hi-ig-bar");
        if (existingBar && existingBar.isConnected) {
          removeFallbackOverlayIfAny(video);
          videoButtons.set(video, existingBar);
          buttonLiveVideo.set(existingBar, video);
          continue;
        }
        const actionBar = findInstagramArticleActionBar(barHost);
        if (actionBar) {
          removeFallbackOverlayIfAny(video);
          const btn = document.createElement("button");
          btn.type = "button";
          btn.className = "hi-bar-btn hi-ig-bar";
          createPillInner(btn, "");
          btn.setAttribute("aria-label", "Videoyu indir");
          buttonLiveVideo.set(btn, video);
          btn.addEventListener("click", (e) => {
            if (!e.isTrusted) return;
            e.preventDefault();
            e.stopPropagation();
            const v = buttonLiveVideo.get(btn);
            const liveV = v?.isConnected ? v : barHost.querySelector("video") || findMostVisibleVideo();
            openMenu(btn, resolveInstagramContext(liveV, btn));
          });
          const saveSlot = Array.from(actionBar.children).find((ch) => {
            const ml = getComputedStyle(ch).marginLeft;
            return ml === "auto" || (parseFloat(ml) > 40 && ch === actionBar.lastElementChild);
          });
          if (saveSlot) {
            actionBar.insertBefore(btn, saveSlot);
          } else {
            actionBar.appendChild(btn);
          }
          videoButtons.set(video, btn);
          registerButton(btn, "ig-bar", () => {
            const v = buttonLiveVideo.get(btn);
            return resolveInstagramPermalink(v?.isConnected ? v : barHost.querySelector("video"), barHost);
          });
          continue;
        }
      }

      if (!videoButtons.get(video)?.isConnected && canMountFallbackOverlay(video, isReelsPage)) {
        mountDiscreetOverlayButton(video, "hi-ig-overlay", (v) => resolveInstagramContext(v, null));
      }
    }
  }

  function findTikTokHorizontalBrowseBar(video) {
    const vRect = video.getBoundingClientRect();
    const browseHooks = Array.from(
      document.querySelectorAll(
        '[data-e2e="browse-share-icon"], [data-e2e="browse-comment-icon"], [data-e2e="browse-like-icon"]'
      )
    ).filter((el) => isInViewport(el) && !el.contains(video));
    if (!browseHooks.length) return null;

    let anchorHook = browseHooks[0];
    let bestDist = Infinity;
    for (const hk of browseHooks) {
      const hr = hk.getBoundingClientRect();
      const dist = Math.abs((hr.top + hr.bottom) / 2 - (vRect.top + vRect.bottom) / 2);
      if (dist < bestDist) {
        bestDist = dist;
        anchorHook = hk;
      }
    }

    const anchorBtn = anchorHook.closest('button, [role="button"]') || anchorHook;
    let rail = anchorBtn.parentElement;
    for (let up = 0; up < 8 && rail && rail !== document.body && rail.tagName !== "MAIN"; up++) {
      if (rail.contains(video)) break;
      if (!isInteractiveTag(rail)) {
        const distinctActionChildren = Array.from(rail.children).filter(
          (ch) => ch.querySelector(TT_ACTION_SEL) || ch.matches?.(TT_ACTION_SEL)
        ).length;
        if (distinctActionChildren >= 2) {
          const r = rail.getBoundingClientRect();
          if (r.height >= 24 && r.height <= 115 && r.width >= 90) {
            const shareTarget =
              rail.querySelector('[data-e2e="browse-share-icon"]') ||
              rail.querySelector('[data-e2e="browse-comment-icon"]') ||
              anchorHook;
            const anchorChild = findDirectChildContaining(rail, shareTarget);
            return { rail, isVertical: false, anchorChild, isReversed: false };
          }
        }
      }
      rail = rail.parentElement;
    }
    return null;
  }

  function findTikTokActionRail(video) {
    const verticalRail = findRightSideVerticalRailForVideo(video, {
      dataE2eSel: TT_ACTION_SEL,
      dataE2eRx: /(like|comment|share|undefined)-(icon|count)/i,
      actionRx: TT_ACTION_RX,
      shareRx: TT_SHARE_RX,
      commentRx: TT_COMMENT_RX,
      likeRx: TT_LIKE_RX,
    });
    if (verticalRail) return verticalRail;

    if (/\/video\/\d+/.test(location.pathname)) {
      return findTikTokHorizontalBrowseBar(video);
    }
    return null;
  }

  function resolveTikTokContext(v, btn) {
    const card =
      v?.closest('[data-e2e="recommend-list-item-container"], article') ||
      v?.closest('[class*="DivItemContainer"], [data-e2e*="item"]') ||
      findCommonCard(v, btn);
    const permalink = resolveTikTokCardPermalink(card, v);
    const desc =
      card?.querySelector('[data-e2e="video-desc"]')?.textContent?.trim()?.slice(0, 80) ||
      document.querySelector('[data-e2e="browse-video-desc"]')?.textContent?.trim()?.slice(0, 80);
    return { url: permalink, title: desc || document.title, videoEl: v };
  }

  function injectTikTokButtons() {
    const isFeedOrVideo =
      location.pathname === "/" ||
      /^\/(foryou|following|friends|explore)(\/|$)/.test(location.pathname) ||
      /\/video\/\d+/.test(location.pathname);

    for (const video of document.querySelectorAll("video")) {
      if (!isReadyVideo(video, true)) continue;
      if (videoButtons.get(video)?.isConnected && !isInViewport(video)) continue;

      const found = findTikTokActionRail(video);
      if (found) {
        const { rail, isVertical, anchorChild, isReversed } = found;
        const existingInRail = rail.querySelector(".hi-tt-rail, .hi-tt-inline");
        if (existingInRail && existingInRail.isConnected) {
          removeFallbackOverlayIfAny(video);
          videoButtons.set(video, existingInRail);
          buttonLiveVideo.set(existingInRail, video);
          continue;
        }
        removeFallbackOverlayIfAny(video);
        const btn = document.createElement("button");
        btn.type = "button";
        if (isVertical) {
          createRailInner(btn, "hi-tt-rail");
        } else {
          btn.className = "hi-bar-btn hi-tt-inline";
          createPillInner(btn, "");
          btn.setAttribute("aria-label", "Videoyu indir");
        }
        bindRailClickStoppers(btn);
        buttonLiveVideo.set(btn, video);
        btn.addEventListener("click", (e) => {
          if (!e.isTrusted) return;
          e.preventDefault();
          e.stopPropagation();
          const v = buttonLiveVideo.get(btn);
          const liveV = v?.isConnected ? v : findMostVisibleVideo();
          openMenu(btn, resolveTikTokContext(liveV, btn));
        });
        insertIntoVerticalRail(rail, btn, anchorChild, isReversed);
        videoButtons.set(video, btn);
        registerButton(btn, isVertical ? "tt-rail" : "tt-inline", () => {
          const v = buttonLiveVideo.get(btn);
          const liveV = v?.isConnected ? v : findMostVisibleVideo();
          const url = resolveTikTokContext(liveV, btn).url;
          if (url === location.href && !isInViewport(btn)) return "";
          return url;
        });
        continue;
      }

      if (!videoButtons.get(video)?.isConnected && canMountFallbackOverlay(video, isFeedOrVideo)) {
        mountDiscreetOverlayButton(video, "hi-tt-overlay", (v) => resolveTikTokContext(v, null));
      }
    }
  }

  function isRedditMediaPost(post) {
    if (!post) return false;
    const postType = (post.getAttribute("post-type") || "").toLowerCase();
    if (postType === "video" || postType === "gif") return true;
    if (post.querySelector("shreddit-player, shreddit-player-2, video, [packaged-media-json], shreddit-embed")) {
      return true;
    }
    const contentHref = post.getAttribute("content-href") || "";
    if (/v\.redd\.it|redgifs\.com|streamable\.com|youtu\.be|youtube\.com|clips\.twitch\.tv/i.test(contentHref)) {
      return true;
    }
    return false;
  }

  function resolveRedditPostContext(post) {
    const rawLink =
      post?.getAttribute("permalink") ||
      post?.querySelector('a[slot="full-post-link"], a[href*="/comments/"]')?.getAttribute("href") ||
      "";
    let url = location.href;
    if (rawLink) {
      try {
        url = new URL(rawLink, location.origin).href;
      } catch {}
    }
    const title =
      post?.getAttribute("post-title")?.trim() ||
      post?.querySelector('[slot="title"], h1')?.textContent?.trim() ||
      document.title;
    const player = post?.querySelector("shreddit-player, shreddit-player-2");
    const videoEl =
      post?.querySelector("video") ||
      player?.shadowRoot?.querySelector("video") ||
      null;
    return { url, title: title.slice(0, 120), videoEl };
  }

  const REDDIT_SHADOW_CSS = `
    @keyframes hi-rd-sheen {
      0% { transform: translateX(-120%); }
      100% { transform: translateX(220%); }
    }
    @keyframes hi-rd-indet {
      0% { transform: translateX(-100%); }
      100% { transform: translateX(260%); }
    }
    @keyframes hi-rd-spin {
      to { transform: rotate(360deg); }
    }
    @keyframes hi-rd-bob {
      0%, 100% { transform: translateY(0); }
      50% { transform: translateY(1.5px); }
    }
    .hi-rd-btn {
      position: relative;
      overflow: hidden;
      display: inline-flex;
      align-items: center;
      justify-content: center;
      box-sizing: border-box;
      height: var(--size-button-sm-h, 32px);
      min-height: var(--size-button-sm-h, 32px);
      padding: 0 12px 0 10px;
      margin: 0;
      border: 1px solid transparent;
      border-radius: 999px;
      background: var(--color-secondary-background, #2a3236);
      color: var(--color-neutral-content-strong, #f2f4f5);
      font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, "Helvetica Neue", Arial, sans-serif;
      font-size: var(--font-label-2-size, 12px);
      font-weight: var(--font-label-2-weight, 600);
      line-height: 1;
      cursor: pointer;
      white-space: nowrap;
      flex-shrink: 0;
      user-select: none;
      vertical-align: middle;
      transition: background-color 0.15s ease, color 0.15s ease, min-width 0.24s cubic-bezier(0.22, 1, 0.36, 1), padding 0.2s ease, box-shadow 0.2s ease;
    }
    .hi-rd-btn:hover {
      background: var(--color-secondary-background-hover, #333d42);
    }
    .hi-rd-btn:active {
      background: var(--color-secondary-background-selected, #3d494f);
    }
    .hi-rd-btn[data-hi-theme="light"] {
      background: var(--color-secondary-background, #e5ebee);
      color: var(--color-neutral-content-strong, #0f1a1c);
    }
    .hi-rd-btn[data-hi-theme="light"]:hover {
      background: var(--color-secondary-background-hover, #dbe4e9);
    }
    .hi-rd-btn[data-hi-theme="light"]:active {
      background: var(--color-secondary-background-selected, #cfdbe2);
    }
    .hi-rd-btn .hi-prog-fill {
      position: absolute;
      top: 0;
      left: 0;
      bottom: 0;
      width: var(--hi-pct, 0%);
      pointer-events: none;
      z-index: 0;
      opacity: 0;
      overflow: hidden;
      background: rgba(255, 69, 0, 0.24);
      border-right: 1px solid rgba(255, 69, 0, 0.52);
      transition: width 0.36s cubic-bezier(0.22, 1, 0.36, 1), opacity 0.2s ease;
    }
    .hi-rd-btn[data-hi-theme="light"] .hi-prog-fill {
      background: rgba(255, 69, 0, 0.16);
      border-right: 1px solid rgba(255, 69, 0, 0.42);
    }
    .hi-rd-btn .hi-prog-fill::after {
      content: "";
      position: absolute;
      inset: 0;
      width: 55%;
      background: linear-gradient(90deg, transparent, rgba(255, 255, 255, 0.16), transparent);
      opacity: 0;
      pointer-events: none;
    }
    .hi-rd-btn .hi-btn-inner {
      position: relative;
      z-index: 1;
      display: inline-flex;
      align-items: center;
      justify-content: center;
      gap: 6px;
      width: 100%;
      min-width: 0;
    }
    .hi-rd-btn .hi-icon {
      display: inline-flex;
      align-items: center;
      justify-content: center;
      flex-shrink: 0;
    }
    .hi-rd-btn .hi-icon svg {
      display: block;
      width: 16px;
      height: 16px;
      stroke-width: 2;
    }
    .hi-rd-btn .hi-lbl {
      line-height: 1;
    }
    .hi-rd-btn .hi-pct {
      font-variant-numeric: tabular-nums;
      font-weight: 600;
      white-space: nowrap;
    }
    .hi-rd-btn .hi-pct:empty,
    .hi-rd-btn .hi-lbl:empty {
      display: none;
    }
    .hi-rd-btn[data-state="downloading"] .hi-icon-dl {
      animation: hi-rd-bob 1.25s ease-in-out infinite;
    }
    .hi-rd-btn[data-state="preparing"] .hi-icon-spin,
    .hi-rd-btn[data-state="processing"] .hi-icon-spin {
      animation: hi-rd-spin 0.9s linear infinite;
    }
    .hi-rd-btn[data-state="downloading"],
    .hi-rd-btn[data-state="preparing"],
    .hi-rd-btn[data-state="processing"] {
      min-width: 124px;
      padding: 0 11px;
      border-color: rgba(255, 69, 0, 0.36);
    }
    .hi-rd-btn[data-state="downloading"] .hi-pct {
      margin-left: auto;
      padding-left: 5px;
      font-size: 11.5px;
      color: #ff6a33;
    }
    .hi-rd-btn[data-hi-theme="light"][data-state="downloading"] .hi-pct {
      color: #d93a00;
    }
    .hi-rd-btn[data-state="downloading"] .hi-prog-fill {
      opacity: 1;
    }
    .hi-rd-btn[data-state="downloading"] .hi-prog-fill::after {
      opacity: 1;
      animation: hi-rd-sheen 2.1s ease-in-out infinite;
    }
    .hi-rd-btn[data-state="preparing"] .hi-prog-fill,
    .hi-rd-btn[data-state="processing"] .hi-prog-fill {
      opacity: 1;
      width: 100%;
      border-right: none;
      background: rgba(255, 69, 0, 0.1);
    }
    .hi-rd-btn[data-state="preparing"] .hi-prog-fill::after,
    .hi-rd-btn[data-state="processing"] .hi-prog-fill::after {
      opacity: 1;
      width: 45%;
      animation: hi-rd-indet 1.4s ease-in-out infinite;
    }
    .hi-rd-btn[data-state="completed"] {
      background: rgba(34, 197, 94, 0.2);
      color: #bbf7d0;
    }
    .hi-rd-btn[data-hi-theme="light"][data-state="completed"] {
      background: rgba(22, 163, 74, 0.14);
      color: #15803d;
    }
    .hi-rd-btn[data-state="error"] {
      background: rgba(244, 63, 94, 0.2);
      color: #fecdd3;
    }
    .hi-rd-btn[data-hi-theme="light"][data-state="error"] {
      background: rgba(225, 29, 72, 0.12);
      color: #be123c;
    }
    @media (prefers-reduced-motion: reduce) {
      .hi-rd-btn .hi-prog-fill,
      .hi-rd-btn .hi-prog-fill::after,
      .hi-rd-btn .hi-icon-dl,
      .hi-rd-btn .hi-icon-spin {
        animation: none !important;
        transition: none !important;
      }
    }
  `;

  function ensureRedditShadowStyle(root) {
    if (!root) return;
    try {
      if (typeof CSSStyleSheet === "function" && Array.isArray(root.adoptedStyleSheets)) {
        if (!redditShadowSheet) {
          redditShadowSheet = new CSSStyleSheet();
          redditShadowSheet.replaceSync(REDDIT_SHADOW_CSS);
        }
        if (!root.adoptedStyleSheets.includes(redditShadowSheet)) {
          root.adoptedStyleSheets = [...root.adoptedStyleSheets, redditShadowSheet];
        }
        return;
      }
    } catch {}
    if (root.querySelector("style[data-hi-rd-style]")) return;
    const style = document.createElement("style");
    style.setAttribute("data-hi-rd-style", "1");
    style.textContent = REDDIT_SHADOW_CSS;
    root.appendChild(style);
  }

  function injectRedditButtons() {
    for (const post of document.querySelectorAll("shreddit-post")) {
      if (!isRedditMediaPost(post)) continue;
      const sr = post.shadowRoot;
      const actionRow =
        sr?.querySelector('div[data-testid="action-row"]') ||
        sr?.querySelector("rpl-action-bar")?.shadowRoot?.querySelector('div[data-testid="action-row"]') ||
        post.querySelector('div[data-testid="action-row"]');
      if (actionRow) {
        const staleSlotBtn = post.querySelector(':scope > .hi-rd-btn[slot="action-row-whitespace"]');
        if (staleSlotBtn && staleSlotBtn !== actionRow.querySelector(".hi-rd-btn")) {
          staleSlotBtn.remove();
        }
        if (actionRow.querySelector(".hi-rd-btn")?.isConnected) continue;
        const styleRoot = actionRow.getRootNode?.() instanceof ShadowRoot ? actionRow.getRootNode() : null;
        if (styleRoot) ensureRedditShadowStyle(styleRoot);
        const btn = document.createElement("button");
        btn.type = "button";
        btn.className = "hi-rd-btn";
        createPillInner(btn, "İndir");
        btn.setAttribute("aria-label", "Videoyu indir");
        bindRailClickStoppers(btn);
        btn.addEventListener("click", (e) => {
          if (!e.isTrusted) return;
          e.preventDefault();
          e.stopPropagation();
          openMenu(btn, resolveRedditPostContext(post));
        });
        const shareSlot = actionRow.querySelector('slot[name="share-button"]');
        const trailingAuto = actionRow.querySelector(".ms-auto");
        if (shareSlot && shareSlot.parentElement === actionRow) {
          shareSlot.insertAdjacentElement("afterend", btn);
        } else if (trailingAuto && trailingAuto.parentElement === actionRow) {
          actionRow.insertBefore(btn, trailingAuto);
        } else {
          actionRow.appendChild(btn);
        }
        registerButton(btn, "rd-post", () => resolveRedditPostContext(post).url);
        continue;
      }

      if (post.querySelector(".hi-rd-btn")?.isConnected) continue;
      if (sr?.querySelector('slot[name="action-row-whitespace"]')) {
        const btn = document.createElement("button");
        btn.type = "button";
        btn.className = "hi-rd-btn";
        btn.setAttribute("slot", "action-row-whitespace");
        createPillInner(btn, "İndir");
        btn.setAttribute("aria-label", "Videoyu indir");
        bindRailClickStoppers(btn);
        btn.addEventListener("click", (e) => {
          if (!e.isTrusted) return;
          e.preventDefault();
          e.stopPropagation();
          openMenu(btn, resolveRedditPostContext(post));
        });
        post.appendChild(btn);
        registerButton(btn, "rd-post", () => resolveRedditPostContext(post).url);
      }
    }

    for (const thing of document.querySelectorAll(".thing.link")) {
      const dataUrl = thing.getAttribute("data-url") || "";
      const hasMedia =
        /v\.redd\.it|redgifs\.com|streamable\.com|youtu\.be|youtube\.com|clips\.twitch\.tv/i.test(dataUrl) ||
        Boolean(thing.querySelector("video, .expando-button.video, .reddit-video-player-root"));
      if (!hasMedia) continue;
      const buttonsList = thing.querySelector("ul.flat-list.buttons");
      if (!buttonsList || buttonsList.querySelector(".hi-rd-btn")) continue;

      const li = document.createElement("li");
      li.className = "hi-rd-old-item";
      const btn = document.createElement("button");
      btn.type = "button";
      btn.className = "hi-rd-btn hi-rd-old";
      createPillInner(btn, "İndir");
      btn.setAttribute("aria-label", "Videoyu indir");
      const rawPerma = thing.getAttribute("data-permalink") || "";
      const getOldUrl = () => {
        if (rawPerma) {
          try {
            return new URL(rawPerma, location.origin).href;
          } catch {}
        }
        return location.href;
      };
      btn.addEventListener("click", (e) => {
        if (!e.isTrusted) return;
        e.preventDefault();
        e.stopPropagation();
        const title = thing.querySelector("a.title")?.textContent?.trim() || document.title;
        openMenu(btn, { url: getOldUrl(), title: title.slice(0, 120), videoEl: thing.querySelector("video") });
      });
      li.appendChild(btn);
      buttonsList.appendChild(li);
      registerButton(btn, "rd-post", getOldUrl);
    }
  }

  /* ==========================================================================
     BLERP.COM
     ========================================================================== */
  const blerpAudioCache = new Map();
  const blerpBtnTarget = new WeakMap();
  let blerpProbeSeq = 0;

  function probeBlerpCard(cardEl) {
    if (!cardEl) return {};
    const probeId = `hi_bp_${++blerpProbeSeq}`;
    try {
      cardEl.setAttribute("data-hi-blerp-probe", probeId);
      document.documentElement.dataset.hiBlerpProbeTarget = probeId;
      document.documentElement.dataset.hiBlerpProbeResult = "";
      document.dispatchEvent(new CustomEvent("hi-probe-blerp-card"));
      const raw = document.documentElement.dataset.hiBlerpProbeResult || "";
      return raw ? JSON.parse(raw) : {};
    } catch {
      return {};
    } finally {
      try {
        cardEl.removeAttribute("data-hi-blerp-probe");
        delete document.documentElement.dataset.hiBlerpProbeTarget;
        delete document.documentElement.dataset.hiBlerpProbeResult;
      } catch {}
    }
  }

  function probeBlerpPage() {
    try {
      document.documentElement.dataset.hiBlerpPageResult = "";
      document.dispatchEvent(new CustomEvent("hi-probe-blerp-page"));
      const raw = document.documentElement.dataset.hiBlerpPageResult || "";
      return raw ? JSON.parse(raw) : {};
    } catch {
      return {};
    } finally {
      try {
        delete document.documentElement.dataset.hiBlerpPageResult;
      } catch {}
    }
  }

  function decodeHtmlEnt(s) {
    return String(s || "")
      .replace(/&amp;/g, "&")
      .replace(/&quot;/g, '"')
      .replace(/&#39;/g, "'")
      .replace(/&lt;/g, "<")
      .replace(/&gt;/g, ">");
  }

  async function fetchBlerpAudioByBiteId(biteId) {
    if (!biteId) return "";
    if (blerpAudioCache.has(biteId)) return blerpAudioCache.get(biteId);
    try {
      const res = await fetch(`https://blerp.com/soundbites/${encodeURIComponent(biteId)}`, {
        credentials: "include",
      });
      if (!res.ok) return "";
      const html = await res.text();
      const m =
        html.match(/<meta[^>]+property=["']og:audio["'][^>]+content=["']([^"']+)["']/i) ||
        html.match(/<meta[^>]+content=["']([^"']+)["'][^>]+property=["']og:audio["']/i) ||
        html.match(/<meta[^>]+name=["']twitter:player:stream["'][^>]+content=["']([^"']+)["']/i) ||
        html.match(/<meta[^>]+content=["']([^"']+)["'][^>]+name=["']twitter:player:stream["']/i) ||
        html.match(/(https:\/\/cdn\.blerp\.com\/(?:mp3|normalized|audio)\/[^"'\s<>]+)/i);
      const url = m ? decodeHtmlEnt(m[1]).trim() : "";
      if (url) blerpAudioCache.set(biteId, url);
      return url;
    } catch {
      return "";
    }
  }

  function getBlerpCardTitle(cardEl) {
    if (!cardEl) return "";
    const direct =
      cardEl.getAttribute("title") ||
      cardEl.querySelector("span[title]")?.getAttribute("title") ||
      cardEl.querySelector("a[title]")?.getAttribute("title") ||
      cardEl.querySelector("h1, h2, h3")?.textContent?.trim() ||
      "";
    if (direct) return direct.trim();
    const playBtn = cardEl.querySelector("button.blerp-playbutton");
    const aria = playBtn?.getAttribute("aria-label") || "";
    const m = aria.match(/^(?:Preview|Pause preview|Play|Pause)\s+(.+)$/i);
    if (m) return m[1].trim();
    return "";
  }

  function getBlerpPageContext() {
    const probed = probeBlerpPage();
    const p = location.pathname || "";
    const sbMatch = p.match(/^\/soundbites\/([^/?#]+)/i);
    const sp = new URLSearchParams(location.search);
    const biteId = probed.biteId || (sbMatch ? sbMatch[1] : sp.get("itemId") || "");
    let title = probed.title || sp.get("title") || "";
    if (!title && sbMatch) {
      title = document.querySelector("h1")?.textContent?.trim() || document.title.replace(/\s*[-|•]\s*Blerp\s*$/i, "").trim();
    }
    let url = probed.audioUrl || (biteId ? blerpAudioCache.get(biteId) || "" : "");
    if (!url && sbMatch) {
      const ogUrl = document.querySelector('meta[property="og:url"]')?.getAttribute("content") || "";
      if (!ogUrl || ogUrl.includes(sbMatch[1])) {
        const ogAudio =
          document.querySelector('meta[property="og:audio"]')?.getAttribute("content") ||
          document.querySelector('meta[name="twitter:player:stream"]')?.getAttribute("content") ||
          "";
        if (ogAudio && ogAudio.includes("cdn.blerp.com/")) url = ogAudio.trim();
      }
    }
    if (!url && biteId) {
      url = `https://blerp.com/soundbites/${encodeURIComponent(biteId)}`;
    }
    if (!url && probed.lastPlayedAudioUrl) {
      url = probed.lastPlayedAudioUrl;
    }
    const rawSpImg = sp.get("imageUrl") || "";
    let safeSpImg = "";
    if (rawSpImg) {
      try {
        const u = new URL(rawSpImg);
        const h = u.hostname.toLowerCase();
        if ((u.protocol === "https:" || u.protocol === "http:") && (h === "blerp.com" || h.endsWith(".blerp.com"))) {
          safeSpImg = u.href;
        }
      } catch {}
    }
    const imgUrl =
      safeSpImg ||
      document.querySelector('meta[property="og:image"]')?.getAttribute("content") ||
      document.querySelector('img[src*="cdn.blerp.com/thumbnails/"]')?.getAttribute("src") ||
      "";
    return {
      url: url || location.href,
      title: title || document.title.replace(/\s*[-|•]\s*Blerp\s*$/i, "").trim() || "blerp",
      imageUrl: imgUrl,
      videoEl: null,
      currentTime: 0,
    };
  }

  function mountBlerpButton(cardEl, mediaHostEl, isHeroPage = false) {
    if (!cardEl || !mediaHostEl || mediaHostEl.querySelector(".hi-blerp-btn")) return;
    if (getComputedStyle(mediaHostEl).position === "static") {
      mediaHostEl.style.position = "relative";
    }

    const btn = document.createElement("button");
    btn.type = "button";
    btn.className = isHeroPage ? "hi-blerp-btn hi-blerp-hero" : "hi-blerp-btn";
    btn.dataset.hiBtn = "1";
    btn.setAttribute("aria-label", "İndir — MP3 / MP4 / GIF");
    createPillInner(btn, "");

    const stopEvt = (e) => {
      e.stopPropagation();
      e.preventDefault();
    };
    btn.addEventListener("pointerdown", stopEvt);
    btn.addEventListener("mousedown", stopEvt);
    btn.addEventListener("click", async (e) => {
      e.stopPropagation();
      e.preventDefault();
      if (menuEl && menuEl.classList.contains("open") && activeMenuContext?.anchor === btn) {
        closeMenu();
        return;
      }
      if (btn.dataset.hiBusy === "1") return;
      btn.dataset.hiBusy = "1";

      try {
        const probed = probeBlerpCard(cardEl);
        let audioUrl = probed.audioUrl || "";
        let biteId = probed.biteId || "";
        let title = probed.title || getBlerpCardTitle(cardEl);
        const imgEl = cardEl.querySelector('img[src*="cdn.blerp.com/"]') || cardEl.querySelector("img");
        let imageUrl = imgEl?.src || "";

        if (!biteId) {
          const link = cardEl.querySelector('a[href*="/soundbites/"]') || cardEl.closest('a[href*="/soundbites/"]');
          const href = link?.getAttribute("href") || "";
          const m = href.match(/\/soundbites\/([a-z0-9_-]+)/i);
          if (m) biteId = m[1];
        }
        if (!biteId && isHeroPage) {
          const m = (location.pathname || "").match(/^\/soundbites\/([a-z0-9_-]+)/i);
          if (m) biteId = m[1];
        }
        if (!title && isHeroPage) {
          title = document.querySelector("h1")?.textContent?.trim() || "";
        }
        if (!imageUrl && isHeroPage) {
          imageUrl = document.querySelector('meta[property="og:image"]')?.getAttribute("content") || "";
        }

        if (!audioUrl && biteId && blerpAudioCache.has(biteId)) {
          audioUrl = blerpAudioCache.get(biteId);
        }

        if (!audioUrl && isHeroPage) {
          const ogUrl = document.querySelector('meta[property="og:url"]')?.getAttribute("content") || "";
          if (!ogUrl || !biteId || ogUrl.includes(biteId)) {
            const ogAudio =
              document.querySelector('meta[property="og:audio"]')?.getAttribute("content") ||
              document.querySelector('meta[name="twitter:player:stream"]')?.getAttribute("content") ||
              "";
            if (ogAudio && ogAudio.includes("cdn.blerp.com/")) {
              audioUrl = ogAudio.trim();
              if (biteId) blerpAudioCache.set(biteId, audioUrl);
            }
          }
        }

        if (!audioUrl && biteId) {
          btn.dataset.state = "preparing";
          setButtonIcon(btn, "spin");
          audioUrl = await fetchBlerpAudioByBiteId(biteId);
        }

        const finalUrl = audioUrl || (biteId ? `https://blerp.com/soundbites/${encodeURIComponent(biteId)}` : "");
        if (!finalUrl) {
          showToast("Ses bağlantısı bulunamadı. Blerp'i bir kez oynatıp tekrar deneyin.", "warn");
          return;
        }

        blerpBtnTarget.set(btn, finalUrl);
        openMenu(btn, {
          url: finalUrl,
          title: title || "blerp",
          imageUrl: imageUrl || "",
          videoEl: null,
          qualities: { has4k: false, has2k: false },
        });
      } finally {
        delete btn.dataset.hiBusy;
        refreshAllButtons();
      }
    });

    mediaHostEl.appendChild(btn);
    registerButton(btn, "blerp-card", () => {
      const cached = blerpBtnTarget.get(btn);
      if (cached) return cached;
      const link = cardEl.querySelector('a[href*="/soundbites/"]') || cardEl.closest('a[href*="/soundbites/"]');
      if (link) {
        const href = link.getAttribute("href") || "";
        if (href) return new URL(href, location.origin).href;
      }
      if (isHeroPage && /^\/soundbites\/[^/?#]+/i.test(location.pathname)) {
        return location.href;
      }
      return "";
    });
  }

  function injectBlerpButtons() {
    const tiles = document.querySelectorAll("[data-tile-layout]");
    for (const tile of tiles) {
      if (!isVisiblyRendered(tile)) continue;
      const mediaBox = tile.querySelector(".aspect-square") || tile.querySelector("img")?.parentElement || tile;
      mountBlerpButton(tile, mediaBox, false);
    }

    const discCards = document.querySelectorAll("[data-discoverystate]");
    for (const card of discCards) {
      if (!isVisiblyRendered(card) || card.querySelector(".hi-blerp-btn")) continue;
      const mediaBox = card.querySelector(".aspect-square") || card.querySelector("img")?.parentElement || card;
      mountBlerpButton(card, mediaBox, false);
    }

    const isSoundbitePage = /^\/soundbites\/[^/?#]+/i.test(location.pathname || "");
    const playBtns = document.querySelectorAll("button.blerp-playbutton");
    for (const pb of playBtns) {
      if (pb.closest("[data-tile-layout], [data-discoverystate]")) continue;
      const card =
        pb.closest("article, [role='listitem'], [class*='card' i], [class*='tile' i]") ||
        pb.parentElement?.parentElement ||
        pb.parentElement;
      if (!card || card.querySelector(".hi-blerp-btn")) continue;
      const mediaBox =
        pb.closest(".aspect-square") ||
        card.querySelector(".aspect-square") ||
        pb.parentElement?.parentElement ||
        pb.parentElement;
      if (!mediaBox || !isVisiblyRendered(mediaBox)) continue;
      const r = mediaBox.getBoundingClientRect();
      if (r.width < 56 || r.height < 56) continue;
      const isHero = isSoundbitePage && r.width >= 150 && !card.querySelector('a[href*="/soundbites/"]');
      mountBlerpButton(card, mediaBox, isHero);
    }
  }

  function runScan() {
    rafPending = false;
    if (!chrome.runtime?.id) {
      try { observer.disconnect(); } catch {}
      return;
    }
    if (document.hidden) return;

    const hrefChanged = location.href !== lastHref;
    if (hrefChanged) {
      lastHref = location.href;
      closeMenu();
    }

    ensureShadowUI();

    if (SITE === "youtube") {
      injectYouTubeWatchButton();
      injectYouTubeShortsButton();
    } else if (SITE === "x") {
      injectXButtons();
    } else if (SITE === "instagram") {
      injectInstagramButtons();
    } else if (SITE === "tiktok") {
      injectTikTokButtons();
    } else if (SITE === "reddit") {
      injectRedditButtons();
    } else if (SITE === "blerp") {
      injectBlerpButtons();
    }

    updateFloatingVisibility();
    if (hrefChanged) {
      refreshAllButtons();
    }
  }

  function scheduleScan(immediate = false) {
    if (document.hidden) return;
    if (immediate) {
      if (debounceTimer) {
        clearTimeout(debounceTimer);
        debounceTimer = null;
      }
      if (!rafPending) {
        rafPending = true;
        requestAnimationFrame(runScan);
      }
      return;
    }
    if (debounceTimer) return;
    debounceTimer = setTimeout(() => {
      debounceTimer = null;
      if (!rafPending && !document.hidden) {
        rafPending = true;
        requestAnimationFrame(runScan);
      }
    }, 340);
  }

  document.addEventListener(
    "pointerdown",
    (e) => {
      if (!menuEl || !menuEl.classList.contains("open")) return;
      const path = e.composedPath ? e.composedPath() : [];
      if (
        !path.includes(shadowHost) &&
        !path.includes(menuEl) &&
        !path.includes(floatingEl) &&
        (!activeMenuContext?.anchor || !path.includes(activeMenuContext.anchor))
      ) {
        closeMenu();
      }
    },
    true
  );

  document.addEventListener("keydown", (e) => {
    if (e.key === "Escape") closeMenu();
  });

  window.addEventListener(
    "scroll",
    (e) => {
      if (menuEl && menuEl.classList.contains("open")) {
        if (
          e.target === document ||
          e.target === document.documentElement ||
          e.target === window ||
          (e.target instanceof Node && activeMenuContext?.anchor && e.target.contains(activeMenuContext.anchor))
        ) {
          closeMenu();
        }
      }
      if (
        SITE === "instagram" ||
        SITE === "tiktok" ||
        SITE === "reddit" ||
        SITE === "blerp" ||
        (SITE === "youtube" && location.pathname.startsWith("/shorts/"))
      ) {
        scheduleScan(false);
      }
    },
    { passive: true, capture: true }
  );

  window.addEventListener(
    "resize",
    () => {
      if (menuEl && menuEl.classList.contains("open")) closeMenu();
    },
    { passive: true }
  );

  document.addEventListener("visibilitychange", () => {
    if (!document.hidden) {
      scheduleScan(true);
      refreshAllButtons();
    } else if (syncPokeTimer) {
      clearTimeout(syncPokeTimer);
      syncPokeTimer = null;
    }
  });

  document.addEventListener("fullscreenchange", () => updateFloatingVisibility());
  document.addEventListener("webkitfullscreenchange", () => updateFloatingVisibility());

  window.addEventListener("popstate", () => scheduleScan(true));
  window.addEventListener("yt-navigate-finish", () => scheduleScan(true));

  let lastObservedTheme = detectPageTheme();
  let themeRaf = 0;
  const onThemeMutation = () => {
    if (!chrome.runtime?.id) {
      themeObs.disconnect();
      return;
    }
    if (themeRaf) return;
    themeRaf = requestAnimationFrame(() => {
      themeRaf = 0;
      const nextTheme = detectPageTheme();
      if (nextTheme !== lastObservedTheme) {
        lastObservedTheme = nextTheme;
        refreshAllButtons();
      }
    });
  };
  const themeObs = new MutationObserver(onThemeMutation);
  if (SITE === "youtube") {
    themeObs.observe(document.documentElement, { attributes: true, attributeFilter: ["dark"] });
  } else {
    themeObs.observe(document.documentElement, { attributes: true, attributeFilter: ["class", "style", "data-theme"] });
    if (document.body) {
      themeObs.observe(document.body, { attributes: true, attributeFilter: ["class", "style"] });
    }
  }

  const HI_BTN_SELECTOR = ".hi-yt-btn, .hi-rail-btn, .hi-x-btn, .hi-bar-btn, .hi-media-btn, .hi-blerp-btn, .hi-rd-btn";

  const observer = new MutationObserver((mutations) => {
    if (!chrome.runtime?.id) {
      observer.disconnect();
      return;
    }
    if (document.hidden || debounceTimer) return;
    if (
      SITE === "youtube" &&
      location.href === lastHref &&
      ((location.pathname !== "/watch" && !location.pathname.startsWith("/live/") && !location.pathname.startsWith("/shorts/")) ||
        ((location.pathname === "/watch" || location.pathname.startsWith("/live/")) &&
          ytInlineBtn?.isConnected &&
          ytInlineBtn.offsetParent !== null &&
          shadowHost?.isConnected))
    ) {
      return;
    }
    for (let i = 0; i < mutations.length; i++) {
      const m = mutations[i];
      if (m.target === shadowHost) continue;
      if (m.addedNodes.length) {
        for (let j = 0; j < m.addedNodes.length; j++) {
          if (m.addedNodes[j].nodeType === 1) {
            scheduleScan(false);
            return;
          }
        }
      }
      if (m.removedNodes.length) {
        for (let j = 0; j < m.removedNodes.length; j++) {
          const rn = m.removedNodes[j];
          if (rn.nodeType === 1 && (rn === shadowHost || rn === ytInlineBtn || rn.matches?.(HI_BTN_SELECTOR) || rn.querySelector?.(HI_BTN_SELECTOR))) {
            scheduleScan(false);
            return;
          }
        }
      }
    }
  });

  if (document.body) {
    observer.observe(document.body, { childList: true, subtree: true });
  }

  if (chrome.storage?.onChanged) {
    chrome.storage.onChanged.addListener((changes, area) => {
      if (area !== "local" || !changes.settings?.newValue) return;
      const next = changes.settings.newValue;
      if (typeof next.showFloatingButton === "boolean") {
        showFloating = next.showFloatingButton;
        updateFloatingVisibility();
      }
      if (typeof next.saveMode === "string") {
        saveMode = next.saveMode;
      }
      if (typeof next.discordLimit === "boolean") {
        discordLimit = next.discordLimit;
        if (discordCheckEl) discordCheckEl.checked = discordLimit;
      }
      if (typeof next.subtitleMode === "string") {
        subtitleMode = next.subtitleMode;
        if (menuSubModeEl) menuSubModeEl.value = subtitleMode;
      }
      if (typeof next.subtitleLang === "string") {
        subtitleLang = next.subtitleLang;
        if (menuSubLangEl) menuSubLangEl.value = subtitleLang;
      }
    });
  }

  chrome.runtime.onMessage.addListener((msg, _sender, sendResponse) => {
    if (msg?.action === "showToast") {
      showToast(msg.message || "", msg.type || "info");
      sendResponse({ ok: true });
    } else if (msg?.action === "jobsUpdate") {
      ingestJobs(msg.jobs || []);
      sendResponse({ ok: true });
    } else if (msg?.action === "getPageVideoContext") {
      const ctx = getPageVideoContext(true);
      sendResponse({
        ok: true,
        context: {
          url: ctx.url,
          title: ctx.title,
          imageUrl: ctx.imageUrl || "",
          currentTime: ctx.currentTime,
          duration: ctx.duration ?? null,
          qualities: ctx.qualities || { has4k: false, has2k: false, maxHeight: 0 },
        },
      });
    } else if (msg?.action === "fetchBlerpBytes" && msg.url) {
      (async () => {
        try {
          let res = await fetch(msg.url, { credentials: "omit" });
          if (!res.ok) res = await fetch(msg.url, { credentials: "include" });
          if (!res.ok) {
            sendResponse({ ok: false, status: res.status });
            return;
          }
          const ct = res.headers.get("content-type") || "application/octet-stream";
          const buf = new Uint8Array(await res.arrayBuffer());
          const CHUNK = 0x8000;
          let bin = "";
          for (let i = 0; i < buf.length; i += CHUNK) {
            bin += String.fromCharCode.apply(null, buf.subarray(i, i + CHUNK));
          }
          sendResponse({ ok: true, b64: btoa(bin), contentType: ct });
        } catch (err) {
          sendResponse({ ok: false, error: err?.message || "fetch failed" });
        }
      })();
      return true;
    }
  });

  (async () => {
    if (!chrome.runtime?.id) return;
    try {
      const [settingsRes, jobsRes] = await Promise.all([
        chrome.runtime.sendMessage({ action: "getSettings" }).catch(() => null),
        chrome.runtime.sendMessage({ action: "getActiveJobs" }).catch(() => null),
      ]);
      if (settingsRes?.ok && settingsRes.settings) {
        if (typeof settingsRes.settings.showFloatingButton === "boolean") {
          showFloating = settingsRes.settings.showFloatingButton;
        }
        if (typeof settingsRes.settings.saveMode === "string") {
          saveMode = settingsRes.settings.saveMode;
        }
        discordLimit = Boolean(settingsRes.settings.discordLimit);
        if (typeof settingsRes.settings.subtitleMode === "string") {
          subtitleMode = settingsRes.settings.subtitleMode;
          if (menuSubModeEl) menuSubModeEl.value = subtitleMode;
        }
        if (typeof settingsRes.settings.subtitleLang === "string") {
          subtitleLang = settingsRes.settings.subtitleLang;
          if (menuSubLangEl) menuSubLangEl.value = subtitleLang;
        }
      }
      if (jobsRes?.ok && Array.isArray(jobsRes.jobs)) {
        ingestJobs(jobsRes.jobs, true);
      }
    } catch {
    }
    scheduleScan(true);
  })();
})();
