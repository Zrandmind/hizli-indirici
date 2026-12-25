const API_BASE = "http://127.0.0.1:17890";
const APP_CLIENT_HEADER = "hizli-indirici";
const POLL_ALARM = "hizli-indirici-poll";
const PING_RETRY_ALARM = "hizli-indirici-ping-retry";
const MAX_CONSECUTIVE_POLL_FAILS = 4;

const DEFAULT_SETTINGS = {
  saveMode: "ask_now",
  audioBitrate: "320",
  showFloatingButton: true,
  discordLimit: false,
  subtitleMode: "off",
  subtitleLang: "tr",
};

const FORMAT_ITEMS = [
  { id: "mp3", label: "MP3 (Sadece Ses)" },
  { id: "1080p", label: "MP4 — 1080p (Full HD)" },
  { id: "720p", label: "MP4 — 720p (HD)" },
  { id: "480p", label: "MP4 — 480p (SD)" },
  { id: "360p", label: "MP4 — 360p (Küçük)" },
  { id: "gif", label: "GIF (Animasyon)" },
  { id: "srt", label: "Altyazı (.srt)" },
];

const SUPPORTED_HOSTS = [
  "youtube.com",
  "youtu.be",
  "x.com",
  "twitter.com",
  "instagram.com",
  "tiktok.com",
  "blerp.com",
  "reddit.com",
  "redd.it",
  "v.redd.it",
  "soundcloud.com",
  "watchseries.bar",
];

const WINDOWS_RESERVED = new Set([
  "CON", "PRN", "AUX", "NUL",
  "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
  "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
]);

let activePollPromise = null;
let repollPending = false;
let quickPollTimer = null;
let settingsWriteChain = Promise.resolve();
let lastPollOnline = true;
let lastJobsSnapshot = [];
let lastBroadcastSig = "";

const SNIFF_HOSTS = ["watchseries.bar"];
const snifferTabIds = new Set();
const capturedStreamsByTab = new Map();
const recentReqHeaders = new Map();

function isSniffHostUrl(rawUrl) {
  if (!rawUrl) return false;
  try {
    const h = new URL(rawUrl).hostname.toLowerCase();
    return SNIFF_HOSTS.some((d) => isHost(h, d));
  } catch {
    return false;
  }
}

function classifyStreamUrl(rawUrl) {
  if (!rawUrl || !/^https?:\/\//i.test(rawUrl)) return 0;
  const low = rawUrl.toLowerCase();
  if (/(\/ads\/|doubleclick\.|googlesyndication\.|googleadservices\.|imasdk\.|analytics|beacon|telemetry|\.ts(\?|$|#)|\.m4s(\?|$|#)|\.vtt(\?|$|#)|\.srt(\?|$|#)|\.png(\?|$|#)|\.jpg(\?|$|#)|\.webp(\?|$|#)|\.css(\?|$|#)|\.js(\?|$|#))/i.test(low)) {
    return 0;
  }
  if (/\/master[^/?#]*\.m3u8(\?|$|#)/i.test(low)) return 5;
  if (/\/(playlist|index)[^/?#]*\.m3u8(\?|$|#)/i.test(low)) return 4;
  if (/\.m3u8(\?|$|#)/i.test(low) || /[?&](?:file|url|src|stream)=[^&]*m3u8/i.test(low)) return 3;
  if (/\.mpd(\?|$|#)/i.test(low)) return 2;
  if (/\.(mp4|webm|mkv)(\?|$|#)/i.test(low)) return 1;
  return 0;
}

function classifyStreamContentType(ct) {
  if (!ct) return 0;
  const low = ct.toLowerCase();
  if (low.includes("mpegurl") || low.includes("vnd.apple.mpegurl")) return 3;
  if (low.includes("dash+xml")) return 2;
  if (low.includes("video/mp4") || low.includes("video/webm")) return 1;
  return 0;
}

async function persistCapturedStream(tabId, entry) {
  if (!chrome.storage?.session) return;
  try {
    const data = await chrome.storage.session.get("hi_streams");
    const map = data.hi_streams && typeof data.hi_streams === "object" ? data.hi_streams : {};
    if (entry) {
      map[String(tabId)] = entry;
      const keys = Object.keys(map);
      if (keys.length > 20) {
        keys.sort((a, b) => (map[a]?.updatedAt || 0) - (map[b]?.updatedAt || 0));
        for (let i = 0; i < keys.length - 20; i++) delete map[keys[i]];
      }
    } else {
      delete map[String(tabId)];
    }
    await chrome.storage.session.set({ hi_streams: map });
  } catch {}
}

async function getCapturedStreamForTab(tabId) {
  if (typeof tabId !== "number" || tabId < 0) return null;
  const mem = capturedStreamsByTab.get(tabId);
  if (mem) return mem;
  if (!chrome.storage?.session) return null;
  try {
    const data = await chrome.storage.session.get("hi_streams");
    const entry = data.hi_streams?.[String(tabId)] || null;
    if (entry) capturedStreamsByTab.set(tabId, entry);
    return entry;
  } catch {
    return null;
  }
}

function recordCapturedStream(tabId, url, priority, referer, origin, userAgent) {
  const now = Date.now();
  const prev = capturedStreamsByTab.get(tabId);
  if (prev && priority < prev.priority && now - prev.updatedAt < 10000) return;
  const entry = {
    url,
    referer: referer || prev?.referer || "",
    origin: origin || prev?.origin || "",
    userAgent: userAgent || prev?.userAgent || (typeof navigator !== "undefined" ? navigator.userAgent : ""),
    priority,
    updatedAt: now,
  };
  capturedStreamsByTab.set(tabId, entry);
  persistCapturedStream(tabId, entry);
}

function refreshSnifferTabs() {
  if (!chrome.tabs?.query) return;
  chrome.tabs.query({ url: "*://*.watchseries.bar/*" }).then((tabs) => {
    for (const t of tabs || []) {
      if (t?.id) snifferTabIds.add(t.id);
    }
  }).catch(() => {});
}

if (typeof chrome !== "undefined" && chrome.tabs?.onUpdated) {
  refreshSnifferTabs();
  chrome.tabs.onUpdated.addListener((tabId, changeInfo, tab) => {
    const u = changeInfo.url || tab?.url || "";
    if (isSniffHostUrl(u)) {
      snifferTabIds.add(tabId);
      if (changeInfo.url) {
        capturedStreamsByTab.delete(tabId);
        persistCapturedStream(tabId, null);
      }
    } else if (changeInfo.url) {
      snifferTabIds.delete(tabId);
      capturedStreamsByTab.delete(tabId);
      persistCapturedStream(tabId, null);
    }
  });
  chrome.tabs.onRemoved?.addListener((tabId) => {
    snifferTabIds.delete(tabId);
    capturedStreamsByTab.delete(tabId);
    persistCapturedStream(tabId, null);
  });
}

if (typeof chrome !== "undefined" && chrome.webRequest?.onBeforeSendHeaders) {
  const onBeforeSendHeadersHandler = (details) => {
    if (details.tabId < 0) return;
    if (!snifferTabIds.has(details.tabId)) {
      const hintUrl = details.initiator || details.documentUrl || details.originUrl || "";
      if (isSniffHostUrl(hintUrl)) {
        snifferTabIds.add(details.tabId);
      } else {
        const maybePrio = classifyStreamUrl(details.url);
        if (maybePrio > 0 && chrome.tabs?.get) {
          let referer = "";
          let origin = "";
          let userAgent = "";
          for (const h of details.requestHeaders || []) {
            const n = (h.name || "").toLowerCase();
            if (n === "referer") referer = h.value || "";
            else if (n === "origin") origin = h.value || "";
            else if (n === "user-agent") userAgent = h.value || "";
          }
          chrome.tabs.get(details.tabId).then((tab) => {
            if (tab?.url && isSniffHostUrl(tab.url)) {
              snifferTabIds.add(details.tabId);
              recordCapturedStream(details.tabId, details.url, maybePrio, referer, origin, userAgent);
            }
          }).catch(() => {});
        }
        return;
      }
    }
    let referer = "";
    let origin = "";
    let userAgent = "";
    for (const h of details.requestHeaders || []) {
      const n = (h.name || "").toLowerCase();
      if (n === "referer") referer = h.value || "";
      else if (n === "origin") origin = h.value || "";
      else if (n === "user-agent") userAgent = h.value || "";
    }
    const prio = classifyStreamUrl(details.url);
    if (prio > 0) {
      recordCapturedStream(details.tabId, details.url, prio, referer, origin, userAgent);
    } else if (details.type === "xmlhttprequest" || details.type === "media" || details.type === "other") {
      if (recentReqHeaders.size > 60) {
        const firstKey = recentReqHeaders.keys().next().value;
        recentReqHeaders.delete(firstKey);
      }
      recentReqHeaders.set(details.requestId, { referer, origin, userAgent });
    }
  };
  try {
    chrome.webRequest.onBeforeSendHeaders.addListener(
      onBeforeSendHeadersHandler,
      { urls: ["https://*/*", "http://*/*"], types: ["xmlhttprequest", "media", "other"] },
      ["requestHeaders", "extraHeaders"]
    );
  } catch {
    try {
      chrome.webRequest.onBeforeSendHeaders.addListener(
        onBeforeSendHeadersHandler,
        { urls: ["https://*/*", "http://*/*"], types: ["xmlhttprequest", "media", "other"] },
        ["requestHeaders"]
      );
    } catch {}
  }

  chrome.webRequest.onHeadersReceived?.addListener(
    (details) => {
      if (details.tabId < 0) return;
      const savedHdrs = recentReqHeaders.get(details.requestId);
      if (savedHdrs) recentReqHeaders.delete(details.requestId);
      let ct = "";
      for (const h of details.responseHeaders || []) {
        if ((h.name || "").toLowerCase() === "content-type") {
          ct = h.value || "";
          break;
        }
      }
      const prio = classifyStreamContentType(ct);
      if (prio <= 0) return;
      if (!snifferTabIds.has(details.tabId)) {
        if (chrome.tabs?.get) {
          chrome.tabs.get(details.tabId).then((tab) => {
            if (tab?.url && isSniffHostUrl(tab.url)) {
              snifferTabIds.add(details.tabId);
              recordCapturedStream(details.tabId, details.url, prio, savedHdrs?.referer || "", savedHdrs?.origin || "", savedHdrs?.userAgent || "");
            }
          }).catch(() => {});
        }
        return;
      }
      recordCapturedStream(details.tabId, details.url, prio, savedHdrs?.referer || "", savedHdrs?.origin || "", savedHdrs?.userAgent || "");
    },
    { urls: ["https://*/*", "http://*/*"], types: ["xmlhttprequest", "media", "other"] },
    ["responseHeaders"]
  );
}

const SUPPORTED_TAB_PATTERNS = [
  "*://*.youtube.com/*",
  "*://youtu.be/*",
  "*://*.x.com/*",
  "*://*.twitter.com/*",
  "*://*.instagram.com/*",
  "*://*.tiktok.com/*",
  "*://*.blerp.com/*",
  "*://*.reddit.com/*",
  "*://*.soundcloud.com/*",
];

function buildBroadcastSignature(jobs) {
  if (!Array.isArray(jobs) || jobs.length === 0) return "";
  return jobs
    .slice(0, 12)
    .map((j) => `${j.id}:${j.status}:${Math.round(j.progress || 0)}:${j.speed || ""}:${j.eta || ""}`)
    .join("|");
}

async function broadcastJobsToTabs(jobs, force = false) {
  if (!chrome.tabs?.query || !chrome.tabs?.sendMessage) return;
  const list = Array.isArray(jobs) ? jobs : [];
  const sig = buildBroadcastSignature(list);
  if (!force && sig === lastBroadcastSig) return;
  lastBroadcastSig = sig;
  try {
    const tabs = await chrome.tabs.query({ url: SUPPORTED_TAB_PATTERNS });
    if (!Array.isArray(tabs) || !tabs.length) return;
    const compact = list.slice(0, 12);
    for (const tab of tabs) {
      if (tab?.id) {
        chrome.tabs.sendMessage(tab.id, { action: "jobsUpdate", jobs: compact }).catch(() => {});
      }
    }
  } catch {
  }
}

function isHost(host, domain) {
  return host === domain || host.endsWith("." + domain);
}

function isSupportedUrl(rawUrl) {
  if (!rawUrl || rawUrl.length > 2048) return false;
  try {
    const parsed = new URL(rawUrl);
    if (parsed.protocol !== "http:" && parsed.protocol !== "https:") return false;
    const host = parsed.hostname.toLowerCase();
    return SUPPORTED_HOSTS.some((d) => isHost(host, d));
  } catch {
    return false;
  }
}

function isVideoLinkUrl(rawUrl) {
  if (!isSupportedUrl(rawUrl)) return false;
  try {
    const parsed = new URL(rawUrl);
    const host = parsed.hostname.toLowerCase();
    const p = parsed.pathname || "";
    if (isHost(host, "youtu.be")) return p.length > 1;
    if (isHost(host, "youtube.com")) return p === "/watch" || p.startsWith("/shorts/") || p.startsWith("/live/");
    if (isHost(host, "x.com") || isHost(host, "twitter.com")) return /\/status\/\d+/.test(p);
    if (isHost(host, "instagram.com")) return /\/(reel|reels|p)\/[^/?#]+/.test(p);
    if (isHost(host, "tiktok.com")) return /\/video\/\d+/.test(p) || /\/t\/[^/?#]+/.test(p);
    if (isHost(host, "blerp.com")) {
      return /^\/soundbites\/[^/?#]+/i.test(p) || (host === "cdn.blerp.com" && /^\/(?:mp3|normalized|audio)\//i.test(p));
    }
    return false;
  } catch {
    return false;
  }
}

function isBlerpUrl(rawUrl) {
  if (!rawUrl) return false;
  try {
    return isHost(new URL(rawUrl).hostname.toLowerCase(), "blerp.com");
  } catch {
    return false;
  }
}

function extractBlerpBiteId(rawUrl) {
  if (!rawUrl) return "";
  try {
    const parsed = new URL(rawUrl);
    const m = (parsed.pathname || "").match(/^\/soundbites\/([a-z0-9_-]+)/i);
    if (m) return m[1];
    const itemId = parsed.searchParams.get("itemId");
    if (itemId && /^[a-z0-9_-]{8,64}$/i.test(itemId)) return itemId;
  } catch {}
  return "";
}

function decodeHtmlEntities(str) {
  return String(str || "")
    .replace(/&amp;/g, "&")
    .replace(/&quot;/g, '"')
    .replace(/&#39;/g, "'")
    .replace(/&lt;/g, "<")
    .replace(/&gt;/g, ">");
}

async function resolveBlerpSoundbite(rawUrl) {
  const parsed = new URL(rawUrl);
  const host = parsed.hostname.toLowerCase();
  if (host === "cdn.blerp.com") {
    return { audioUrl: parsed.href, pageUrl: "https://blerp.com/", title: "", imageUrl: "" };
  }
  const biteId = extractBlerpBiteId(rawUrl);
  if (!biteId) return null;
  const pageUrl = `https://blerp.com/soundbites/${encodeURIComponent(biteId)}`;
  try {
    const ctrl = new AbortController();
    const timer = setTimeout(() => ctrl.abort(), 12000);
    const res = await fetch(pageUrl, { credentials: "include", signal: ctrl.signal });
    clearTimeout(timer);
    if (!res.ok) return { audioUrl: pageUrl, pageUrl, title: "", imageUrl: "" };
    const html = await res.text();
    const ogAudio =
      html.match(/<meta[^>]+property=["']og:audio["'][^>]+content=["']([^"']+)["']/i) ||
      html.match(/<meta[^>]+content=["']([^"']+)["'][^>]+property=["']og:audio["']/i) ||
      html.match(/<meta[^>]+name=["']twitter:player:stream["'][^>]+content=["']([^"']+)["']/i) ||
      html.match(/<meta[^>]+content=["']([^"']+)["'][^>]+name=["']twitter:player:stream["']/i) ||
      html.match(/(https:\/\/cdn\.blerp\.com\/(?:mp3|normalized|audio)\/[^"'\s<>]+)/i);
    const ogTitle =
      html.match(/<meta[^>]+property=["']og:title["'][^>]+content=["']([^"']+)["']/i) ||
      html.match(/<meta[^>]+content=["']([^"']+)["'][^>]+property=["']og:title["']/i);
    const ogImage =
      html.match(/<meta[^>]+property=["']og:image["'][^>]+content=["']([^"']+)["']/i) ||
      html.match(/<meta[^>]+content=["']([^"']+)["'][^>]+property=["']og:image["']/i);
    const audioUrl = ogAudio ? decodeHtmlEntities(ogAudio[1]).trim() : pageUrl;
    const title = ogTitle ? decodeHtmlEntities(ogTitle[1]).replace(/\s*[-|•]\s*Blerp\s*$/i, "").trim() : "";
    const imageUrl = ogImage ? decodeHtmlEntities(ogImage[1]).trim() : "";
    return { audioUrl, pageUrl, title, imageUrl };
  } catch {
    return { audioUrl: pageUrl, pageUrl, title: "", imageUrl: "" };
  }
}

async function getSettings() {
  const data = await chrome.storage.local.get("settings");
  return { ...DEFAULT_SETTINGS, ...(data.settings || {}) };
}

function saveSettings(partial) {
  const run = settingsWriteChain.then(async () => {
    const current = await getSettings();
    const next = { ...current, ...partial };
    await chrome.storage.local.set({ settings: next });
    return next;
  });
  settingsWriteChain = run.catch(() => {});
  return run;
}

async function getTrackedState() {
  const data = await chrome.storage.local.get([
    "notifiedJobs",
    "deliveredJobs",
    "retriedCookieJobs",
    "browserDownloads",
    "pollFailures",
  ]);
  return {
    notifiedJobs: data.notifiedJobs || {},
    deliveredJobs: data.deliveredJobs || {},
    retriedCookieJobs: data.retriedCookieJobs || {},
    browserDownloads: data.browserDownloads || {},
    pollFailures: Number(data.pollFailures || 0),
  };
}

const activeBrowserDownloads = new Map();
let trackedStateChain = Promise.resolve();

function updateTrackedState(mutator) {
  trackedStateChain = trackedStateChain.then(async () => {
    const cur = await getTrackedState();
    const res = mutator(cur);
    await saveTrackedState(cur);
    return res;
  }).catch(() => undefined);
  return trackedStateChain;
}

async function saveTrackedState(state) {
  const trim = (obj) => {
    const keys = Object.keys(obj);
    if (keys.length <= 60) return obj;
    const trimmed = {};
    for (const k of keys.slice(-60)) trimmed[k] = obj[k];
    return trimmed;
  };
  await chrome.storage.local.set({
    notifiedJobs: trim(state.notifiedJobs),
    deliveredJobs: trim(state.deliveredJobs),
    retriedCookieJobs: trim(state.retriedCookieJobs),
    browserDownloads: trim(state.browserDownloads || {}),
    pollFailures: state.pollFailures || 0,
  });
}

async function notifyUser(title, message, uniqueKey = "") {
  try {
    const id = uniqueKey ? `hi_${uniqueKey}` : `hi_${Date.now()}_${Math.random().toString(36).slice(2, 6)}`;
    await chrome.notifications.create(id, {
      type: "basic",
      iconUrl: "icons/icon-128.png",
      title,
      message,
    });
  } catch {
  }
}

async function sendTabToast(tabId, message, type = "info") {
  if (!tabId) return;
  try {
    await chrome.tabs.sendMessage(tabId, {
      action: "showToast",
      message,
      type,
    });
  } catch {
  }
}

async function fetchSiteCookies(url) {
  try {
    const parsed = new URL(url);
    const host = parsed.hostname.toLowerCase();
    const baseDomains = [];

    if (isHost(host, "youtube.com") || isHost(host, "youtu.be")) {
      baseDomains.push("youtube.com");
    } else if (isHost(host, "x.com") || isHost(host, "twitter.com")) {
      baseDomains.push("x.com", "twitter.com");
    } else if (isHost(host, "instagram.com")) {
      baseDomains.push("instagram.com");
    } else if (isHost(host, "tiktok.com")) {
      baseDomains.push("tiktok.com");
    } else if (isHost(host, "watchseries.bar")) {
      baseDomains.push("watchseries.bar");
    } else {
      return [];
    }

    const seen = new Set();
    const collected = [];
    for (const domain of baseDomains) {
      const list = await chrome.cookies.getAll({ domain });
      for (const c of list) {
        const key = `${c.domain}|${c.path}|${c.name}`;
        if (seen.has(key)) continue;
        seen.add(key);
        collected.push({
          domain: c.domain,
          path: c.path,
          secure: c.secure,
          expirationDate: c.expirationDate ?? null,
          name: c.name,
          value: c.value,
        });
      }
    }
    return collected;
  } catch {
    return [];
  }
}

function sanitizeDownloadFilename(rawName, fallbackExt) {
  const clean = String(rawName || "")
    .replace(/[<>:"/\\|?*\x00-\x1f\u200e\u200f\u202a-\u202e\u2066-\u2069]/g, " ")
    .replace(/\.{2,}/g, ".")
    .replace(/\s+/g, " ")
    .trim()
    .replace(/^[.\s]+|[.\s]+$/g, "");
  const safeFallback = fallbackExt && fallbackExt.startsWith(".") ? fallbackExt.toLowerCase() : ".mp4";
  let stem = clean;
  let ext = safeFallback;
  const lastDot = clean.lastIndexOf(".");
  if (lastDot > 0) {
    const candidateExt = clean.slice(lastDot).toLowerCase();
    if (/^\.[a-z0-9]{2,5}$/.test(candidateExt)) {
      stem = clean.slice(0, lastDot).replace(/[.\s]+$/g, "");
      ext = candidateExt;
    }
  }
  if (!stem) stem = "video";
  const maxStem = Math.max(16, 130 - ext.length);
  if (stem.length > maxStem) stem = stem.slice(0, maxStem).replace(/[.\s]+$/g, "");
  if (!stem) stem = "video";
  const baseToken = stem.split(".")[0].trim().toUpperCase();
  if (WINDOWS_RESERVED.has(baseToken)) stem = `_${stem}`;
  return `${stem}${ext}`;
}

async function apiRequest(path, options = {}) {
  const { timeoutMs = 0, ...fetchOpts } = options;
  const headers = {
    "X-App-Client": APP_CLIENT_HEADER,
    ...(fetchOpts.body ? { "Content-Type": "application/json" } : {}),
    ...(fetchOpts.headers || {}),
  };
  let controller = null;
  let timer = null;
  if (timeoutMs > 0) {
    controller = new AbortController();
    timer = setTimeout(() => controller.abort(), timeoutMs);
  }
  try {
    const resp = await fetch(`${API_BASE}${path}`, {
      ...fetchOpts,
      headers,
      ...(controller ? { signal: controller.signal } : {}),
    });
    let json = null;
    try {
      json = await resp.json();
    } catch {
      json = null;
    }
    return { ok: resp.ok, status: resp.status, data: json };
  } finally {
    if (timer) clearTimeout(timer);
  }
}

function clearQuickPoll() {
  if (quickPollTimer !== null) {
    clearTimeout(quickPollTimer);
    quickPollTimer = null;
  }
}

async function scheduleActivePolling() {
  clearQuickPoll();
  quickPollTimer = setTimeout(() => {
    quickPollTimer = null;
    pollJobsOnce({ fromActivePoll: true });
  }, 850);

  const existing = await chrome.alarms.get(POLL_ALARM);
  if (!existing) {
    await chrome.alarms.create(POLL_ALARM, { periodInMinutes: 0.5 });
  }
}

async function stopAllPolling() {
  clearQuickPoll();
  await chrome.alarms.clear(POLL_ALARM);
}

async function setupContextMenus() {
  try {
    await chrome.contextMenus.removeAll();
    const ignoreErr = () => void chrome.runtime.lastError;
    const sitePatterns = [
      "*://*.youtube.com/*",
      "*://youtu.be/*",
      "*://*.x.com/*",
      "*://*.twitter.com/*",
      "*://*.instagram.com/*",
      "*://*.tiktok.com/*",
      "*://*.reddit.com/*",
      "*://redd.it/*",
      "*://v.redd.it/*",
      "*://*.soundcloud.com/*",
      "*://*.blerp.com/*",
    ];

    chrome.contextMenus.create(
      {
        id: "hi-root",
        title: "Hızlı İndirici ile İndir",
        contexts: ["page", "video", "audio"],
        documentUrlPatterns: sitePatterns,
      },
      ignoreErr
    );

    chrome.contextMenus.create(
      {
        id: "hi-root-link",
        title: "Bağlantıyı Hızlı İndirici ile İndir",
        contexts: ["link"],
        targetUrlPatterns: sitePatterns,
      },
      ignoreErr
    );

    for (const item of FORMAT_ITEMS) {
      chrome.contextMenus.create(
        {
          id: `hi-fmt-${item.id}`,
          parentId: "hi-root",
          title: item.label,
          contexts: ["page", "video", "audio"],
        },
        ignoreErr
      );
      chrome.contextMenus.create(
        {
          id: `hi-link-fmt-${item.id}`,
          parentId: "hi-root-link",
          title: item.label,
          contexts: ["link"],
        },
        ignoreErr
      );
    }
  } catch {
  }
}

function b64ToUint8Array(b64) {
  const bin = atob(b64);
  const bytes = new Uint8Array(bin.length);
  for (let i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
  return bytes;
}

async function fetchAndUploadBlerpBlob(rawUrl, tabId) {
  if (!rawUrl || !/^https?:\/\//i.test(rawUrl)) return "";
  try {
    const parsed = new URL(rawUrl);
    const h = parsed.hostname.toLowerCase();
    if (h !== "blerp.com" && !h.endsWith(".blerp.com")) return "";
  } catch {
    return "";
  }
  let bytes = null;
  let contentType = "application/octet-stream";

  if (typeof tabId === "number" && tabId >= 0 && chrome.tabs?.sendMessage) {
    try {
      const tabRes = await chrome.tabs.sendMessage(tabId, { action: "fetchBlerpBytes", url: rawUrl });
      if (tabRes?.ok && tabRes.b64) {
        bytes = b64ToUint8Array(tabRes.b64);
        contentType = tabRes.contentType || contentType;
      }
    } catch {}
  }

  if (!bytes) {
    try {
      const ctrl = new AbortController();
      const timer = setTimeout(() => ctrl.abort(), 20000);
      let res = await fetch(rawUrl, { credentials: "include", signal: ctrl.signal });
      if (!res.ok) res = await fetch(rawUrl, { credentials: "omit", signal: ctrl.signal });
      clearTimeout(timer);
      if (res.ok) {
        contentType = res.headers.get("content-type") || contentType;
        bytes = new Uint8Array(await res.arrayBuffer());
      }
    } catch {}
  }

  if (!bytes || bytes.byteLength === 0) return "";

  try {
    const ctrl = new AbortController();
    const timer = setTimeout(() => ctrl.abort(), 20000);
    const up = await fetch(`${API_BASE}/api/media-blob`, {
      method: "POST",
      headers: {
        "Content-Type": contentType,
        "X-App-Client": APP_CLIENT_HEADER,
      },
      body: bytes,
      signal: ctrl.signal,
    });
    clearTimeout(timer);
    if (!up.ok) return "";
    const data = await up.json().catch(() => null);
    return data?.ok && data.id ? String(data.id) : "";
  } catch {
    return "";
  }
}

async function startDownload({
  url,
  format,
  title,
  tabId,
  fps = null,
  audioBitrate = null,
  discordLimit = null,
  clipStart = null,
  clipDuration = null,
  clipEnd = null,
  playlistMode = false,
  subtitleMode = null,
  subtitleLang = null,
  imageUrl = null,
  quietToast = false,
}) {
  if (!isSupportedUrl(url)) {
    const msg = "Bu sayfa desteklenmiyor (YouTube, X, Instagram, TikTok, Reddit, SoundCloud veya Blerp olmalı).";
    await sendTabToast(tabId, msg, "error");
    return { ok: false, error: msg };
  }

  const isBlerp = isBlerpUrl(url);

  const settings = await getSettings();
  const chosenBitrate = audioBitrate ? String(audioBitrate) : settings.audioBitrate;
  const chosenFps = fps ? Number(fps) : null;
  const chosenSubMode = typeof subtitleMode === "string" ? subtitleMode : (settings.subtitleMode || "off");
  const chosenSubLang = typeof subtitleLang === "string" ? subtitleLang : (settings.subtitleLang || "tr");
  const isUhd = format === "2160p" || format === "1440p" || format === "srt";
  const useDiscord = isUhd
    ? false
    : typeof discordLimit === "boolean"
      ? discordLimit
      : Boolean(settings.discordLimit);
  const fmtDisp = format === "2160p" ? "4K" : format === "1440p" ? "2K" : format.toUpperCase();
  let label =
    format === "mp3"
      ? `MP3 ${chosenBitrate}K`
      : format === "gif"
        ? "GIF"
        : format === "srt"
          ? `Altyazı (${chosenSubLang.toUpperCase()})`
          : chosenFps
            ? `${fmtDisp} ${chosenFps}FPS`
            : fmtDisp;
  if (useDiscord) label += " · <10MB";

  if (!quietToast) {
    if (settings.saveMode === "ask_now") {
      await sendTabToast(tabId, `Kayıt yeri açılıyor (${label})...`, "info");
    } else {
      await sendTabToast(tabId, `${label} başlatılıyor...`, "info");
    }
  }

  let keepAliveTimer = null;
  if (settings.saveMode === "ask_now") {
    keepAliveTimer = setInterval(() => {
      try {
        chrome.runtime.getPlatformInfo?.(() => {});
      } catch {}
    }, 20000);
  }

  let targetUrl = url;
  let pageUrl = "";
  let referer = "";
  let originHeader = "";
  let userAgent = "";
  let resolvedImageUrl = imageUrl || "";
  let audioBlobId = "";
  let imageBlobId = "";

  let res;
  try {
    if (isBlerp) {
      const resolved = await resolveBlerpSoundbite(url);
      if (!resolved?.audioUrl) {
        const msg = "İndirmek için bir Blerp kartındaki indir butonuna tıklayın veya bir sesi oynatın.";
        await sendTabToast(tabId, msg, "warn");
        return { ok: false, error: msg };
      }
      targetUrl = resolved.audioUrl;
      pageUrl = resolved.pageUrl || url;
      referer = "https://blerp.com/";
      originHeader = "https://blerp.com";
      if (!title && resolved.title) title = resolved.title;
      if (!resolvedImageUrl && resolved.imageUrl) resolvedImageUrl = resolved.imageUrl;

      if (targetUrl.includes("cdn.blerp.com/")) {
        audioBlobId = await fetchAndUploadBlerpBlob(targetUrl, tabId);
      }
      if (format !== "mp3" && resolvedImageUrl) {
        imageBlobId = await fetchAndUploadBlerpBlob(resolvedImageUrl, tabId);
      }
    } else if (isSniffHostUrl(url)) {
      const stream = await getCapturedStreamForTab(tabId);
      if (!stream?.url) {
        const msg = "Önce videoyu oynatın (Play'e basın), akış yakalanınca tekrar indirmeye tıklayın.";
        return { ok: false, error: msg };
      }
      targetUrl = stream.url;
      pageUrl = url;
      referer = stream.referer || stream.origin || url;
      originHeader = stream.origin || "";
      userAgent = stream.userAgent || (typeof navigator !== "undefined" ? navigator.userAgent : "");
    }

    res = await apiRequest("/api/download", {
      method: "POST",
      body: JSON.stringify({
        url: targetUrl,
        page_url: pageUrl,
        image_url: resolvedImageUrl,
        audio_blob_id: audioBlobId,
        image_blob_id: imageBlobId,
        referer,
        origin_header: originHeader,
        user_agent: userAgent,
        format,
        fps: chosenFps,
        title: title || "",
        save_mode: settings.saveMode,
        audio_bitrate: chosenBitrate,
        discord_limit: useDiscord,
        clip_start: clipStart,
        clip_duration: clipDuration,
        clip_end: clipEnd,
        playlist_mode: Boolean(playlistMode),
        subtitle_mode: chosenSubMode,
        subtitle_lang: chosenSubLang,
      }),
    });
  } catch {
    const msg = "Arka plan servisi kapalı! HizliIndirici.exe'yi açıp 'Kur ve Başlat'a basın.";
    await sendTabToast(tabId, msg, "error");
    await notifyUser("Hızlı İndirici", msg, "offline");
    return { ok: false, error: msg };
  } finally {
    if (keepAliveTimer !== null) clearInterval(keepAliveTimer);
  }

  if (!res.ok || !res.data?.ok) {
    const msg = res.data?.error || "İndirme başlatılamadı.";
    await sendTabToast(tabId, msg, "error");
    return { ok: false, error: msg };
  }

  if (res.data.status === "cancelled") {
    if (!quietToast) {
      await sendTabToast(tabId, "İndirme iptal edildi.", "warn");
    }
    return { ok: true, status: "cancelled" };
  }

  const job = res.data.job;
  if (!quietToast) {
    await sendTabToast(tabId, `İndiriliyor: ${label} — ${job?.title || title || ""}`, "success");
  }
  await scheduleActivePolling();
  await pollJobsOnce({ fromActivePoll: true });
  return {
    ok: true,
    status: "started",
    job,
    playlist: Boolean(res.data.playlist),
    count: Number(res.data.count || 0),
  };
}

async function _pollJobsInternal(fromActivePoll = false) {
  const state = await getTrackedState();
  let res;
  try {
    res = await apiRequest("/api/jobs", { timeoutMs: 8000 });
    lastPollOnline = Boolean(res.ok && res.data?.jobs);
  } catch {
    res = null;
    lastPollOnline = false;
  }

  if (!res || !res.ok || !res.data?.jobs) {
    const existingAlarm = await chrome.alarms.get(POLL_ALARM);
    const wasPolling = fromActivePoll || Boolean(existingAlarm) || quickPollTimer !== null;
    if (!wasPolling) {
      return [];
    }
    state.pollFailures += 1;
    await saveTrackedState(state);
    if (state.pollFailures >= MAX_CONSECUTIVE_POLL_FAILS) {
      lastJobsSnapshot = [];
      await chrome.action.setBadgeText({ text: "" });
      await stopAllPolling();
      await broadcastJobsToTabs([], true);
    } else {
      await scheduleActivePolling();
    }
    return [];
  }

  let stateChanged = false;
  if (state.pollFailures > 0) {
    state.pollFailures = 0;
    stateChanged = true;
  }

  const jobs = res.data.jobs;
  lastJobsSnapshot = jobs;
  let hasActive = false;

  for (const job of jobs) {
    if (
      job.status === "queued" ||
      job.status === "downloading" ||
      job.status === "processing" ||
      job.status === "needs_cookies" ||
      job.status === "ready"
    ) {
      hasActive = true;
    }

    if (job.status === "needs_cookies" && !state.retriedCookieJobs[job.id]) {
      state.retriedCookieJobs[job.id] = true;
      await saveTrackedState(state);
      stateChanged = false;
      const cookies = await fetchSiteCookies(job.url);
      try {
        await apiRequest(`/api/jobs/${encodeURIComponent(job.id)}/retry-with-cookies`, {
          method: "POST",
          timeoutMs: 12000,
          body: JSON.stringify({ cookies }),
        });
      } catch {
      }
      hasActive = true;
    }

    if (job.status === "ready" && job.has_ready_file && job.download_token && !state.deliveredJobs[job.id]) {
      state.deliveredJobs[job.id] = true;
      await saveTrackedState(state);
      stateChanged = false;
      const fallbackExt = job.format === "mp3" ? ".mp3" : job.format === "gif" ? ".gif" : job.format === "srt" ? ".srt" : ".mp4";
      try {
        const dlId = await chrome.downloads.download({
          url: `${API_BASE}/api/file/${encodeURIComponent(job.id)}?t=${encodeURIComponent(job.download_token)}`,
          filename: sanitizeDownloadFilename(job.filename, fallbackExt),
          saveAs: job.save_mode === "ask_browser",
        });
        if (typeof dlId === "number") {
          const rec = { jobId: job.id, title: job.filename || job.title };
          activeBrowserDownloads.set(dlId, rec);
          state.browserDownloads[`dl_${dlId}`] = rec;
          state.browserDownloads[`job_${job.id}`] = dlId;
          await updateTrackedState((s) => {
            s.deliveredJobs[job.id] = true;
            s.browserDownloads[`dl_${dlId}`] = rec;
            s.browserDownloads[`job_${job.id}`] = dlId;
          });
        }
      } catch (err) {
        const errMsg = String(err?.message || "");
        try {
          await apiRequest(`/api/jobs/${encodeURIComponent(job.id)}/cancel`, { method: "POST" });
        } catch {}
        if (!/cancel/i.test(errMsg)) {
          await notifyUser("Hızlı İndirici — Hata", `Dosya kaydedilemedi: ${job.title}`, `${job.id}_dlerr`);
        }
      }
      hasActive = true;
    }

    if (job.status === "completed" && !state.notifiedJobs[job.id]) {
      state.notifiedJobs[job.id] = "completed";
      stateChanged = true;
      if (job.save_mode !== "ask_browser") {
        await notifyUser("İndirme Tamamlandı", `${job.filename || job.title} kaydedildi.`, `${job.id}_done`);
      }
    }

    if (job.status === "error" && !state.notifiedJobs[job.id]) {
      state.notifiedJobs[job.id] = "error";
      stateChanged = true;
      await notifyUser("İndirme Hatası", job.error || `${job.title} indirilemedi.`, `${job.id}_err`);
    }
  }

  if (stateChanged) {
    await saveTrackedState(state);
  }

  const activeCount = jobs.filter((j) =>
    ["queued", "downloading", "processing", "needs_cookies", "ready"].includes(j.status)
  ).length;

  if (hasActive || activeCount > 0) {
    await chrome.action.setBadgeText({ text: String(Math.max(1, activeCount)) });
    await chrome.action.setBadgeBackgroundColor({ color: "#0EA5E9" });
    await scheduleActivePolling();
  } else {
    await chrome.action.setBadgeText({ text: "" });
    await stopAllPolling();
  }

  await broadcastJobsToTabs(jobs);
  return jobs;
}

async function pollJobsOnce({ fromActivePoll = false } = {}) {
  if (activePollPromise) {
    if (fromActivePoll) repollPending = true;
    return activePollPromise;
  }
  activePollPromise = _pollJobsInternal(fromActivePoll).finally(() => {
    activePollPromise = null;
    if (repollPending) {
      repollPending = false;
      pollJobsOnce({ fromActivePoll: true });
    }
  });
  return activePollPromise;
}

if (chrome.downloads?.onChanged) {
  chrome.downloads.onChanged.addListener(async (delta) => {
    if (!delta?.state?.current) return;
    if (delta.state.current !== "complete" && delta.state.current !== "interrupted") return;
    let rec = activeBrowserDownloads.get(delta.id) || null;
    if (rec) activeBrowserDownloads.delete(delta.id);
    if (!rec) {
      const state = await getTrackedState();
      rec = state.browserDownloads[`dl_${delta.id}`] || null;
    }
    if (!rec) return;
    if (delta.state.current === "complete") {
      await notifyUser("İndirme Tamamlandı", `${rec.title} kaydedildi.`, `${rec.jobId}_bdone`);
    } else if (delta.state.current === "interrupted") {
      await updateTrackedState((s) => {
        delete s.browserDownloads[`job_${rec.jobId}`];
        delete s.browserDownloads[`dl_${delta.id}`];
      });
      try {
        await apiRequest(`/api/jobs/${encodeURIComponent(rec.jobId)}/cancel`, { method: "POST" });
      } catch {}
    }
  });
}

async function pingLocalService(scheduleRetryOnFail = false) {
  try {
    const res = await apiRequest("/api/ping", { method: "POST", body: "{}", timeoutMs: 3000 });
    if (res.ok) return true;
  } catch {
  }
  if (scheduleRetryOnFail) {
    try {
      await chrome.alarms.create(PING_RETRY_ALARM, { delayInMinutes: 0.17 });
    } catch {}
  }
  return false;
}

chrome.runtime.onInstalled.addListener(async () => {
  await getSettings();
  await setupContextMenus();
  await pingLocalService(true);
});

chrome.runtime.onStartup.addListener(async () => {
  await setupContextMenus();
  await pingLocalService(true);
});

chrome.alarms.onAlarm.addListener(async (alarm) => {
  if (alarm.name === POLL_ALARM) {
    await pollJobsOnce({ fromActivePoll: true });
  } else if (alarm.name === PING_RETRY_ALARM) {
    await pingLocalService(false);
  }
});

chrome.contextMenus.onClicked.addListener(async (info, tab) => {
  const rawId = String(info.menuItemId || "");
  let format = "";
  let forcedLink = false;
  if (rawId.startsWith("hi-link-fmt-")) {
    format = rawId.replace("hi-link-fmt-", "");
    forcedLink = true;
  } else if (rawId.startsWith("hi-fmt-")) {
    format = rawId.replace("hi-fmt-", "");
  } else {
    return;
  }
  const isLinkTarget = forcedLink || Boolean(info.linkUrl && isVideoLinkUrl(info.linkUrl));
  let targetUrl = isLinkTarget && info.linkUrl ? info.linkUrl : tab?.url || info.pageUrl || "";
  let title = isLinkTarget && info.linkUrl !== tab?.url ? "" : tab?.title || "";
  let imageUrl = null;
  let clipStart = null;
  const clipDuration = format === "gif" ? 15 : null;

  if (!isLinkTarget && tab?.id) {
    try {
      const ctxRes = await chrome.tabs.sendMessage(tab.id, { action: "getPageVideoContext" });
      if (ctxRes?.ok && ctxRes.context?.url && isSupportedUrl(ctxRes.context.url)) {
        targetUrl = ctxRes.context.url;
        if (ctxRes.context.title) title = ctxRes.context.title;
        if (ctxRes.context.imageUrl) imageUrl = ctxRes.context.imageUrl;
        if (format === "gif" && Number.isFinite(ctxRes.context.currentTime)) {
          clipStart = Number(ctxRes.context.currentTime);
        }
      }
    } catch {
    }
  }

  await startDownload({
    url: targetUrl,
    format,
    title,
    imageUrl,
    tabId: tab?.id,
    clipStart,
    clipDuration,
  });
});

chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
  (async () => {
    try {
      switch (message?.action) {
        case "startDownload": {
          const result = await startDownload({
            url: message.url,
            format: message.format,
            fps: message.fps ?? null,
            audioBitrate: message.audioBitrate ?? null,
            discordLimit: typeof message.discordLimit === "boolean" ? message.discordLimit : null,
            clipStart: message.clipStart ?? null,
            clipDuration: message.clipDuration ?? null,
            clipEnd: message.clipEnd ?? null,
            playlistMode: Boolean(message.playlistMode),
            subtitleMode: typeof message.subtitleMode === "string" ? message.subtitleMode : null,
            subtitleLang: typeof message.subtitleLang === "string" ? message.subtitleLang : null,
            imageUrl: message.imageUrl || null,
            title: message.title || sender?.tab?.title || "",
            tabId: message.tabId || sender?.tab?.id,
            quietToast: Boolean(message.quietToast),
          });
          sendResponse(result);
          break;
        }
        case "getActiveJobs": {
          try {
            const hasCachedActive = lastJobsSnapshot.some((j) =>
              ["queued", "downloading", "processing", "needs_cookies", "ready"].includes(j.status)
            );
            const shouldFetch = Boolean(message.force) || hasCachedActive || lastJobsSnapshot.length === 0;
            const jobs = shouldFetch ? await pollJobsOnce() : lastJobsSnapshot;
            sendResponse({ ok: true, jobs });
          } catch {
            sendResponse({ ok: false, jobs: [] });
          }
          break;
        }
        case "getHealth": {
          try {
            const res = await apiRequest("/api/health", { timeoutMs: 4000 });
            sendResponse({ ok: res.ok && !!res.data?.ok, data: res.data });
          } catch {
            sendResponse({ ok: false, data: null });
          }
          break;
        }
        case "getJobs": {
          try {
            const jobs = await pollJobsOnce();
            sendResponse({ ok: lastPollOnline, jobs });
          } catch {
            sendResponse({ ok: false, jobs: [] });
          }
          break;
        }
        case "clearJobs": {
          try {
            const res = await apiRequest("/api/jobs/clear", {
              method: "POST",
              timeoutMs: 6000,
              body: JSON.stringify({ job_id: message.jobId || "" }),
            });
            if (res.ok && res.data?.ok) {
              const jobs = res.data.jobs || [];
              lastJobsSnapshot = jobs;
              await broadcastJobsToTabs(jobs, true);
              sendResponse({
                ok: true,
                removed: res.data.removed || 0,
                jobs,
              });
            } else {
              sendResponse({ ok: false, error: res.data?.error || "Temizlenemedi." });
            }
          } catch {
            sendResponse({ ok: false, error: "Servis kapalı." });
          }
          break;
        }
        case "cancelJob": {
          try {
            const res = await apiRequest(`/api/jobs/${encodeURIComponent(message.jobId || "")}/cancel`, {
              method: "POST",
              timeoutMs: 6000,
              body: JSON.stringify({}),
            });
            if (res.ok && res.data?.ok) {
              const jobs = res.data.jobs || [];
              lastJobsSnapshot = jobs;
              const activeLeft = jobs.filter((j) =>
                ["queued", "downloading", "processing", "needs_cookies", "ready"].includes(j.status)
              ).length;
              if (activeLeft === 0) {
                await chrome.action.setBadgeText({ text: "" });
                await stopAllPolling();
              } else {
                await chrome.action.setBadgeText({ text: String(activeLeft) });
              }
              await broadcastJobsToTabs(jobs, true);
              sendResponse({
                ok: true,
                cancelled: Boolean(res.data.cancelled),
                jobs,
              });
            } else {
              sendResponse({ ok: false, error: res.data?.error || "İptal edilemedi." });
            }
          } catch {
            sendResponse({ ok: false, error: "Servis kapalı." });
          }
          break;
        }
        case "revealJob": {
          try {
            const state = await getTrackedState();
            const dlId = state.browserDownloads[`job_${message.jobId}`];
            if (typeof dlId === "number" && message.preferBrowserDownload) {
              try {
                await Promise.resolve(chrome.downloads.show(dlId));
                sendResponse({ ok: true });
                break;
              } catch {}
            }
            let res = null;
            try {
              res = await apiRequest("/api/reveal", {
                method: "POST",
                timeoutMs: 6000,
                body: JSON.stringify({ job_id: message.jobId }),
              });
            } catch {
              res = null;
            }
            if (res?.ok) {
              sendResponse({ ok: true });
            } else if (typeof dlId === "number") {
              try {
                await Promise.resolve(chrome.downloads.show(dlId));
                sendResponse({ ok: true });
              } catch {
                sendResponse({ ok: false, error: res?.data?.error || "Dosya bulunamadı." });
              }
            } else {
              sendResponse({ ok: false, error: res?.data?.error || "Dosya bulunamadı." });
            }
          } catch {
            sendResponse({ ok: false, error: "Servis erişilemiyor." });
          }
          break;
        }
        case "checkAppUpdate": {
          try {
            const q = message.force ? "?force=1" : "";
            const res = await apiRequest(`/api/check-update${q}`, { timeoutMs: 10000 });
            sendResponse({ ok: res.ok && !!res.data?.ok, data: res.data || null });
          } catch {
            sendResponse({ ok: false, data: null });
          }
          break;
        }
        case "applyAppUpdate": {
          try {
            const res = await apiRequest("/api/update-app", {
              method: "POST",
              timeoutMs: 30000,
              body: JSON.stringify({}),
            });
            sendResponse({
              ok: res.ok && !!res.data?.ok,
              message: res.data?.message || res.data?.error || "Güncelleme başlatılamadı.",
              latestVersion: res.data?.latest_version || "",
            });
          } catch {
            sendResponse({ ok: false, message: "Servis kapalı olduğu için güncellenemedi." });
          }
          break;
        }
        case "updateYtDlp": {
          try {
            const res = await apiRequest("/api/update-ytdlp", {
              method: "POST",
              body: JSON.stringify({}),
            });
            sendResponse({
              ok: res.ok && !!res.data?.ok,
              message: res.data?.message || res.data?.error || "İşlem tamamlandı.",
            });
          } catch {
            sendResponse({ ok: false, message: "Servis kapalı olduğu için güncellenemedi." });
          }
          break;
        }
        case "getCapturedStream": {
          const stream = await getCapturedStreamForTab(message.tabId);
          sendResponse({ ok: true, hasStream: Boolean(stream?.url) });
          break;
        }
        case "getSettings": {
          sendResponse({ ok: true, settings: await getSettings() });
          break;
        }
        case "saveSettings": {
          const settings = await saveSettings(message.settings || {});
          sendResponse({ ok: true, settings });
          break;
        }
        default:
          sendResponse({ ok: false, error: "Bilinmeyen işlem." });
      }
    } catch (err) {
      sendResponse({ ok: false, error: err?.message || "Beklenmeyen hata." });
    }
  })();
  return true;
});
