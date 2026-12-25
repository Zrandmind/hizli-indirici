const statusBadge = document.getElementById("statusBadge");
const statusText = document.getElementById("statusText");
const offlineBanner = document.getElementById("offlineBanner");
const versionBanner = document.getElementById("versionBanner");
const siteChip = document.getElementById("siteChip");
const siteChipText = document.getElementById("siteChipText");
const qualityPanelEl = document.getElementById("qualityPanel");
const videoControlsEl = document.getElementById("videoControls");
const clipboardCardEl = document.getElementById("clipboardCard");
const clipboardLabelEl = document.getElementById("clipboardLabel");
const clipboardUrlTextEl = document.getElementById("clipboardUrlText");
const clipboardUseBtnEl = document.getElementById("clipboardUseBtn");
const clipboardDismissBtnEl = document.getElementById("clipboardDismissBtn");
const moreDrawerEl = document.getElementById("moreDrawer");
const moreActiveBadgeEl = document.getElementById("moreActiveBadge");
const tabTitleEl = document.getElementById("tabTitle");
const estSpans = Array.from(document.querySelectorAll("[data-est]"));
const actionFeedback = document.getElementById("actionFeedback");
const updateFeedback = document.getElementById("updateFeedback");
const jobsListEl = document.getElementById("jobsList");
const jobsCountEl = document.getElementById("jobsCount");
const clearJobsBtn = document.getElementById("clearJobsBtn");
const refreshJobsBtn = document.getElementById("refreshJobsBtn");
const uhdRow = document.getElementById("uhdRow");
const cell4k = document.getElementById("cell4k");
const cell2k = document.getElementById("cell2k");
const saveModeEl = document.getElementById("saveMode");
const audioBitrateEl = document.getElementById("audioBitrate");
const showFloatingEl = document.getElementById("showFloatingButton");
const discordLimitEl = document.getElementById("discordLimit");
const clipStartInputEl = document.getElementById("clipStartInput");
const clipEndInputEl = document.getElementById("clipEndInput");
const clipNowBtnEl = document.getElementById("clipNowBtn");
const clipDurChipEl = document.getElementById("clipDurChip");
const clipSliderWrapEl = document.getElementById("clipSliderWrap");
const clipSliderFillEl = document.getElementById("clipSliderFill");
const clipRangeStartEl = document.getElementById("clipRangeStart");
const clipRangeEndEl = document.getElementById("clipRangeEnd");
const subtitleModeEl = document.getElementById("subtitleMode");
const subtitleLangEl = document.getElementById("subtitleLang");
const srtDownloadBtnEl = document.getElementById("srtDownloadBtn");
const playlistBarEl = document.getElementById("playlistBar");
const playlistModeEl = document.getElementById("playlistMode");
const versionInfoEl = document.getElementById("versionInfo");
const updateBtn = document.getElementById("updateBtn");
const formatButtons = Array.from(document.querySelectorAll(".fmt-btn"));
const subPills = Array.from(document.querySelectorAll(".sub-pill"));
const fmtCells = Array.from(document.querySelectorAll(".fmt-cell"));

const ACTIVE_STATUSES = new Set(["queued", "downloading", "processing", "needs_cookies", "ready"]);
const TERMINAL_STATUSES = new Set(["completed", "error", "cancelled"]);

let activeTab = null;
let pollTimer = null;
let requestInFlight = false;
let mutationInFlightCount = 0;
let serviceOnline = false;
let settingsLoaded = false;
let jobsRenderSeq = 0;
let lastRenderedJobs = [];
let activeVideoDuration = 0;
let clipboardOverrideUrl = "";
let detectedClipboardUrl = "";

function formatEstSize(mb) {
  if (!Number.isFinite(mb) || mb <= 0) return "";
  if (mb < 1) return `~${Math.max(100, Math.round(mb * 1024))} KB`;
  if (mb < 10) return `~${mb.toFixed(1)} MB`;
  return `~${Math.round(mb)} MB`;
}

function getEffectiveClipSeconds() {
  if (activeVideoDuration <= 1) return 0;
  const s = parseTimeToSeconds(clipStartInputEl?.value);
  const e = parseTimeToSeconds(clipEndInputEl?.value);
  if (s !== null || e !== null) {
    const start = Math.max(0, s ?? 0);
    const end = e !== null ? Math.min(activeVideoDuration, e) : activeVideoDuration;
    if (end > start) return end - start;
  }
  return activeVideoDuration;
}

function updateEstimatedSizes() {
  const dur = getEffectiveClipSeconds();
  const rates = {
    mp3: (Number(audioBitrateEl?.value) || 320) / 8192,
    "2160p": 0.85,
    "1440p": 0.47,
    "1080p": 0.22,
    "720p": 0.115,
    "480p": 0.062,
    "360p": 0.036,
    gif: 0.32,
  };
  for (const el of estSpans) {
    const key = el.dataset.est;
    const fallback = el.dataset.fallback || "";
    if (dur <= 1 || !rates[key]) {
      el.textContent = fallback;
      continue;
    }
    const effDur = key === "gif" ? Math.min(dur, 15) : dur;
    const est = formatEstSize(effDur * rates[key]);
    const hasArrow = fallback.includes("▴");
    el.textContent = est ? (hasArrow ? `${est} ▴` : est) : fallback;
  }
}

function updateMoreActiveBadge() {
  if (!moreActiveBadgeEl) return;
  const hasClip = Boolean(clipStartInputEl?.value?.trim() || clipEndInputEl?.value?.trim());
  const hasSub = Boolean(subtitleModeEl && subtitleModeEl.value !== "off");
  const hasDc = Boolean(discordLimitEl?.checked);
  const hasPl = Boolean(playlistModeEl && !playlistBarEl?.classList.contains("hidden") && playlistModeEl.checked);
  moreActiveBadgeEl.classList.toggle("hidden", !(hasClip || hasSub || hasDc || hasPl));
}

function syncClipSliderVisuals() {
  if (!clipSliderWrapEl || activeVideoDuration <= 1) return;
  const max = activeVideoDuration;
  const s = Math.max(0, Math.min(max - 1, Number(clipRangeStartEl.value) || 0));
  const e = Math.max(s + 1, Math.min(max, Number(clipRangeEndEl.value) || max));
  clipRangeStartEl.value = String(s);
  clipRangeEndEl.value = String(e);
  if (clipSliderFillEl) {
    clipSliderFillEl.style.left = `${(s / max) * 100}%`;
    clipSliderFillEl.style.width = `${((e - s) / max) * 100}%`;
  }
  if (clipDurChipEl) {
    const isTrimmed = s > 0 || e < max;
    clipDurChipEl.textContent = formatSecondsToClock(e - s);
    clipDurChipEl.classList.toggle("hidden", !isTrimmed);
  }
  updateEstimatedSizes();
  updateMoreActiveBadge();
}

function configureClipSlider(durationSec) {
  const dur = Number.isFinite(durationSec) && durationSec > 1 ? Math.floor(durationSec) : 0;
  activeVideoDuration = dur;
  if (!clipSliderWrapEl || !clipRangeStartEl || !clipRangeEndEl) return;
  if (dur <= 1) {
    clipSliderWrapEl.classList.add("hidden");
    if (clipDurChipEl) clipDurChipEl.classList.add("hidden");
    if (clipEndInputEl) clipEndInputEl.placeholder = "01:30";
    return;
  }
  if (clipEndInputEl) clipEndInputEl.placeholder = formatSecondsToClock(dur);
  clipRangeStartEl.min = "0";
  clipRangeStartEl.max = String(dur);
  clipRangeEndEl.min = "0";
  clipRangeEndEl.max = String(dur);
  const sVal = parseTimeToSeconds(clipStartInputEl?.value);
  const eVal = parseTimeToSeconds(clipEndInputEl?.value);
  clipRangeStartEl.value = String(sVal !== null ? Math.min(dur - 1, Math.floor(sVal)) : 0);
  clipRangeEndEl.value = String(eVal !== null ? Math.min(dur, Math.floor(eVal)) : dur);
  clipSliderWrapEl.classList.remove("hidden");
  syncClipSliderVisuals();
  updateEstimatedSizes();
}

function canStartDownload() {
  const targetUrl = clipboardOverrideUrl || activeTab?.url;
  return Boolean(detectSite(targetUrl)) && serviceOnline && !requestInFlight;
}

function formatDisplay(fmt) {
  if (fmt === "2160p") return "4K";
  if (fmt === "1440p") return "2K";
  return String(fmt || "").toUpperCase();
}

function updateUhdRow(qualities) {
  const has4k = Boolean(qualities?.has4k);
  const has2k = Boolean(qualities?.has2k);
  cell4k.classList.toggle("hidden", !has4k);
  cell2k.classList.toggle("hidden", !has2k);
  const count = (has4k ? 1 : 0) + (has2k ? 1 : 0);
  uhdRow.classList.toggle("hidden", count === 0);
  uhdRow.classList.toggle("single", count === 1);
  cell4k.classList.toggle("align-left", has4k && has2k);
  cell4k.classList.toggle("align-center", has4k && !has2k);
  cell2k.classList.toggle("align-right", has4k && has2k);
  cell2k.classList.toggle("align-center", !has4k && has2k);
}

function isHost(host, domain) {
  return host === domain || host.endsWith("." + domain);
}

function isYouTubePlaylistUrl(url) {
  if (!url) return false;
  try {
    const parsed = new URL(url);
    const host = parsed.hostname.toLowerCase();
    if (!isHost(host, "youtube.com")) return false;
    const listId = (parsed.searchParams.get("list") || "").trim();
    return Boolean(listId);
  } catch {
    return false;
  }
}

function parseTimeToSeconds(raw) {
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

function formatSecondsToClock(sec) {
  const s = Math.max(0, Math.floor(Number(sec) || 0));
  const h = Math.floor(s / 3600);
  const m = Math.floor((s % 3600) / 60);
  const r = s % 60;
  const pad = (n) => String(n).padStart(2, "0");
  return h > 0 ? `${h}:${pad(m)}:${pad(r)}` : `${pad(m)}:${pad(r)}`;
}

function detectSite(url) {
  if (!url) return null;
  try {
    const parsed = new URL(url);
    if (parsed.protocol !== "http:" && parsed.protocol !== "https:") return null;
    const host = parsed.hostname.toLowerCase();
    const path = (parsed.pathname || "/").toLowerCase();
    if (isHost(host, "youtube.com")) {
      if (path === "/watch" || path.startsWith("/shorts/") || path.startsWith("/live/") || (path === "/playlist" && parsed.searchParams.has("list"))) return "YouTube";
      return null;
    }
    if (isHost(host, "youtu.be")) return path.length > 1 ? "YouTube" : null;
    if (isHost(host, "x.com") || isHost(host, "twitter.com")) {
      if (
        /^\/(notifications|messages|settings|compose|login|signup|tos|privacy|i\/flow)(\/|$)/.test(path)
      ) {
        return null;
      }
      return "X";
    }
    if (isHost(host, "instagram.com")) {
      if (/^\/(direct|accounts|emails|session|legal|about|developer)(\/|$)/.test(path)) {
        return null;
      }
      return "Instagram";
    }
    if (isHost(host, "tiktok.com")) {
      if (/^\/(messages|setting|settings|login|signup|upload|feedback|legal|about|privacy|terms)(\/|$)/.test(path)) {
        return null;
      }
      return "TikTok";
    }
    if (isHost(host, "blerp.com")) {
      return "Blerp";
    }
    if (isHost(host, "reddit.com") || isHost(host, "redd.it") || isHost(host, "v.redd.it")) {
      return "Reddit";
    }
    if (isHost(host, "soundcloud.com")) {
      return "SoundCloud";
    }
    if (isHost(host, "watchseries.bar")) {
      return "Video";
    }
    return null;
  } catch {
    return null;
  }
}

function showFeedback(text, isError = false, targetEl = actionFeedback) {
  targetEl.textContent = text;
  targetEl.classList.remove("hidden", "err");
  if (isError) targetEl.classList.add("err");
}

function statusLabel(job) {
  switch (job.status) {
    case "queued":
      return "Sırada...";
    case "needs_cookies":
      return "Doğrulanıyor...";
    case "downloading": {
      const pct = Math.round(job.progress || 0);
      if (pct <= 0 && !job.speed) return "Bağlanıyor...";
      const parts = [`%${pct}`];
      if (job.speed) parts.push(job.speed);
      return parts.join(" · ");
    }
    case "processing":
      return job.format === "gif"
        ? "GIF oluşturuluyor..."
        : job.discord_limit
          ? "Sıkıştırılıyor (<10 MB)..."
          : "Birleştiriliyor...";
    case "ready":
      return "Tarayıcıya aktarılıyor...";
    case "completed":
      return "Tamamlandı";
    case "cancelled":
      return "İptal edildi";
    case "error":
      return job.error || "Hata";
    default:
      return job.status;
  }
}

function hasActiveJobs(jobs) {
  return (jobs || []).some((j) => ACTIVE_STATUSES.has(j.status));
}

function stopPollTimer() {
  if (pollTimer) {
    clearTimeout(pollTimer);
    pollTimer = null;
  }
}

function scheduleNextPoll(jobs) {
  stopPollTimer();
  if (mutationInFlightCount === 0 && hasActiveJobs(jobs)) {
    pollTimer = setTimeout(async () => {
      pollTimer = null;
      await refreshJobs();
    }, 1400);
  }
}

function jobTagText(job) {
  const fmtUpper = formatDisplay(job.format);
  let detail =
    job.format === "mp3" && job.audio_bitrate
      ? `MP3 ${job.audio_bitrate}K`
      : job.fps
        ? `${fmtUpper} ${job.fps}FPS`
        : fmtUpper;
  if (job.discord_limit) detail += " · DC";
  return `${job.platform} · ${detail}`;
}

function computeActionState(job) {
  if (ACTIVE_STATUSES.has(job.status)) return "active";
  if (job.status === "completed") {
    if (job.output_path) return "done_disk";
    if (job.save_mode === "ask_browser") return "done_browser";
    return "done_plain";
  }
  if (TERMINAL_STATUSES.has(job.status)) return "terminal";
  return "none";
}

function computeEtaText(job) {
  if (job.status === "downloading") {
    return job.eta ? `~${job.eta}` : "Hesaplanıyor...";
  }
  if (job.status === "processing") {
    const fastRemux = job.format !== "gif" && !job.discord_limit && job.fps !== 30 && job.fps !== 45;
    return fastRemux ? "Son saniyeler" : "İşleniyor...";
  }
  if (job.status === "queued") return "Sırada";
  if (job.status === "ready") return "Aktarılıyor";
  return "";
}

async function runJobMutation(fn) {
  stopPollTimer();
  mutationInFlightCount++;
  const seq = ++jobsRenderSeq;
  try {
    return await fn(seq);
  } finally {
    mutationInFlightCount = Math.max(0, mutationInFlightCount - 1);
    scheduleNextPoll(lastRenderedJobs);
  }
}

function buildActionControls(actsEl, job, actionState) {
  actsEl.innerHTML = "";
  if (actionState === "active") {
    const etaEl = document.createElement("span");
    etaEl.className = "job-eta";
    actsEl.appendChild(etaEl);

    const cancelBtn = document.createElement("button");
    cancelBtn.type = "button";
    cancelBtn.className = "cancel-btn";
    cancelBtn.textContent = "İptal";
    cancelBtn.title = "İndirmeyi durdur ve iptal et";
    cancelBtn.addEventListener("click", async () => {
      if (cancelBtn.disabled) return;
      cancelBtn.disabled = true;
      cancelBtn.textContent = "...";
      await runJobMutation(async (seq) => {
        try {
          const res = await chrome.runtime.sendMessage({ action: "cancelJob", jobId: job.id });
          if (seq !== jobsRenderSeq) {
            cancelBtn.disabled = false;
            cancelBtn.textContent = "İptal";
            return;
          }
          if (res?.ok) {
            renderJobs(res.jobs || []);
            showFeedback("İndirme iptal edildi.");
          } else {
            cancelBtn.disabled = false;
            cancelBtn.textContent = "İptal";
            showFeedback(res?.error || "İptal edilemedi.", true);
          }
        } catch {
          cancelBtn.disabled = false;
          cancelBtn.textContent = "İptal";
        }
      });
    });
    actsEl.appendChild(cancelBtn);
    return;
  }

  if (actionState === "done_disk" || actionState === "done_browser") {
    const revealBtn = document.createElement("button");
    revealBtn.type = "button";
    revealBtn.className = "link-btn";
    revealBtn.textContent = "Klasörde Göster";
    revealBtn.addEventListener("click", async () => {
      try {
        const res = await chrome.runtime.sendMessage({
          action: "revealJob",
          jobId: job.id,
          preferBrowserDownload: actionState === "done_browser",
        });
        if (res && !res.ok && res.error) {
          showFeedback(res.error, true);
        }
      } catch {
        showFeedback("Servis erişilemiyor.", true);
      }
    });
    actsEl.appendChild(revealBtn);
  }

  if (actionState === "done_disk" || actionState === "done_browser" || actionState === "done_plain" || actionState === "terminal") {
    const rmBtn = document.createElement("button");
    rmBtn.type = "button";
    rmBtn.className = "remove-btn";
    rmBtn.textContent = "×";
    rmBtn.title = "Listeden kaldır (indirilen dosya silinmez)";
    rmBtn.addEventListener("click", async () => {
      if (rmBtn.disabled) return;
      rmBtn.disabled = true;
      await runJobMutation(async (seq) => {
        try {
          const res = await chrome.runtime.sendMessage({ action: "clearJobs", jobId: job.id });
          if (seq !== jobsRenderSeq) {
            rmBtn.disabled = false;
            return;
          }
          if (res?.ok) {
            renderJobs(res.jobs || []);
          } else {
            rmBtn.disabled = false;
            showFeedback(res?.error || "Kaldırılamadı.", true);
          }
        } catch {
          rmBtn.disabled = false;
        }
      });
    });
    actsEl.appendChild(rmBtn);
  }
}

function createJobItem(job) {
  const item = document.createElement("div");
  item.className = "job-item";
  item.dataset.jobId = String(job.id);
  item.dataset.actionState = "";

  const top = document.createElement("div");
  top.className = "job-top";

  const name = document.createElement("span");
  name.className = "job-name";

  const tag = document.createElement("span");
  tag.className = "job-tag";

  top.appendChild(name);
  top.appendChild(tag);

  const bar = document.createElement("div");
  bar.className = "job-bar";
  const fill = document.createElement("div");
  bar.appendChild(fill);

  const meta = document.createElement("div");
  meta.className = "job-meta";
  const info = document.createElement("span");
  info.className = "job-status-text";
  const acts = document.createElement("span");
  acts.className = "job-actions";
  meta.appendChild(info);
  meta.appendChild(acts);

  item.appendChild(top);
  item.appendChild(bar);
  item.appendChild(meta);
  return item;
}

function updateJobItem(item, job) {
  const nameEl = item.querySelector(".job-name");
  const tagEl = item.querySelector(".job-tag");
  const barEl = item.querySelector(".job-bar");
  const fillEl = barEl.firstElementChild;
  const infoEl = item.querySelector(".job-status-text");
  const actsEl = item.querySelector(".job-actions");

  const nextName = job.title || job.filename || job.platform;
  if (nameEl.textContent !== nextName) nameEl.textContent = nextName;
  const nextTitle = job.filename || job.title || "";
  if (nameEl.title !== nextTitle) nameEl.title = nextTitle;

  const nextTag = jobTagText(job);
  if (tagEl.textContent !== nextTag) tagEl.textContent = nextTag;

  barEl.classList.toggle("done", job.status === "completed");
  barEl.classList.toggle("err", job.status === "error" || job.status === "cancelled");
  const pct = TERMINAL_STATUSES.has(job.status) ? 100 : Math.max(4, Math.min(100, job.progress || 0));
  fillEl.style.width = `${pct}%`;

  const nextStatus = statusLabel(job);
  if (infoEl.textContent !== nextStatus) infoEl.textContent = nextStatus;

  const nextActionState = computeActionState(job);
  if (item.dataset.actionState !== nextActionState) {
    item.dataset.actionState = nextActionState;
    buildActionControls(actsEl, job, nextActionState);
  }
  if (nextActionState === "active") {
    const etaEl = actsEl.querySelector(".job-eta");
    if (etaEl) {
      const etaText = computeEtaText(job);
      etaEl.textContent = etaText;
      etaEl.classList.toggle("hidden", !etaText);
    }
  }
}

function renderJobs(jobs) {
  const list = Array.isArray(jobs) ? jobs : [];
  lastRenderedJobs = list;

  const hasClearable = list.some((j) => TERMINAL_STATUSES.has(j.status));
  clearJobsBtn.classList.toggle("hidden", !hasClearable);
  jobsCountEl.textContent = String(list.length);
  jobsCountEl.classList.toggle("hidden", list.length === 0);

  if (list.length === 0) {
    if (!jobsListEl.querySelector(".empty")) {
      jobsListEl.innerHTML = '<p class="empty">Henüz indirme yok.</p>';
    }
    return;
  }

  const emptyEl = jobsListEl.querySelector(".empty");
  if (emptyEl) emptyEl.remove();

  const visible = list.slice(0, 8);
  const existingById = new Map();
  for (const child of Array.from(jobsListEl.children)) {
    if (child.dataset?.jobId) existingById.set(child.dataset.jobId, child);
  }

  const keepIds = new Set(visible.map((j) => String(j.id)));
  for (const [id, node] of existingById.entries()) {
    if (!keepIds.has(id)) {
      node.remove();
      existingById.delete(id);
    }
  }

  let cursor = jobsListEl.firstElementChild;
  for (const job of visible) {
    const id = String(job.id);
    let item = existingById.get(id);
    if (!item) {
      item = createJobItem(job);
    }
    updateJobItem(item, job);
    if (item !== cursor) {
      jobsListEl.insertBefore(item, cursor);
    } else {
      cursor = cursor.nextElementSibling;
    }
  }
}

function compareVersions(a, b) {
  const pa = String(a || "").replace(/^v/i, "").split(".").map((x) => parseInt(x, 10) || 0);
  const pb = String(b || "").replace(/^v/i, "").split(".").map((x) => parseInt(x, 10) || 0);
  const n = Math.max(pa.length, pb.length);
  for (let i = 0; i < n; i++) {
    const da = pa[i] || 0;
    const db = pb[i] || 0;
    if (da !== db) return da > db ? 1 : -1;
  }
  return 0;
}

function renderAppUpdateBanner(message, buttonLabel, targetVersion = "") {
  versionBanner.textContent = "";
  const msgSpan = document.createElement("span");
  msgSpan.textContent = message + " ";
  const btn = document.createElement("button");
  btn.type = "button";
  btn.className = "link-btn";
  btn.style.marginLeft = "6px";
  btn.textContent = buttonLabel;
  btn.addEventListener("click", async () => {
    if (btn.disabled) return;
    btn.disabled = true;
    btn.textContent = "İndiriliyor...";
    try {
      const upRes = await chrome.runtime.sendMessage({ action: "applyAppUpdate" });
      if (upRes?.ok) {
        const verLabel = targetVersion ? `v${targetVersion}` : "Yeni sürüm";
        versionBanner.textContent = `${verLabel} kuruluyor... Servis yeniden başlatılıyor...`;
        const pollUntil = Date.now() + 18000;
        const pollRestart = async () => {
          try {
            const h = await chrome.runtime.sendMessage({ action: "getHealth" });
            if (h?.ok && (!targetVersion || h.data?.app_version === targetVersion || Date.now() > pollUntil - 6000)) {
              updateCheckTriggered = false;
              await refreshHealth();
              return;
            }
          } catch {}
          if (Date.now() < pollUntil) {
            setTimeout(pollRestart, 1000);
          } else {
            updateCheckTriggered = false;
            await refreshHealth();
          }
        };
        setTimeout(pollRestart, 1800);
      } else {
        btn.disabled = false;
        btn.textContent = "Tekrar Dene";
        showFeedback(upRes?.message || "Güncelleme başarısız.", true);
      }
    } catch {
      btn.disabled = false;
      btn.textContent = "Tekrar Dene";
    }
  });
  versionBanner.appendChild(msgSpan);
  versionBanner.appendChild(btn);
  versionBanner.classList.remove("hidden");
}

async function refreshHealth() {
  let res = null;
  try {
    res = await chrome.runtime.sendMessage({ action: "getHealth" });
  } catch {
    res = null;
  }
  const extVer = chrome.runtime.getManifest?.().version || "";
  serviceOnline = Boolean(res?.ok);
  if (serviceOnline) {
    statusBadge.className = "status-pill online";
    statusText.textContent = "Hazır";
    offlineBanner.classList.add("hidden");
    const d = res.data || {};
    versionInfoEl.textContent = d.yt_dlp_version ? `v${extVer} · yt-dlp ${d.yt_dlp_version}` : `v${extVer}`;
    if (d.app_version && extVer && d.app_version !== extVer) {
      if (compareVersions(extVer, d.app_version) > 0) {
        renderAppUpdateBanner(
          `Servis eski (v${d.app_version} → v${extVer}).`,
          "Servisi Güncelle",
          extVer
        );
        checkForAppUpdate();
      } else {
        const reloadHint = location.protocol === "moz-extension:"
          ? "about:debugging'ten Yeniden Yükle basın."
          : "chrome://extensions'tan Yenile (↻) basın.";
        versionBanner.textContent = `Sürüm farkı (Eklenti v${extVer} / Servis v${d.app_version}). ${reloadHint}`;
        versionBanner.classList.remove("hidden");
      }
    } else {
      versionBanner.classList.add("hidden");
      checkForAppUpdate();
    }
  } else {
    statusBadge.className = "status-pill offline";
    statusText.textContent = "Kapalı";
    offlineBanner.classList.remove("hidden");
    versionBanner.classList.add("hidden");
    versionInfoEl.textContent = "Çevrimdışı";
  }
  setButtonsEnabled(canStartDownload());
  return serviceOnline;
}

let updateCheckTriggered = false;
async function checkForAppUpdate() {
  if (updateCheckTriggered || !serviceOnline) return;
  updateCheckTriggered = true;
  try {
    const res = await chrome.runtime.sendMessage({ action: "checkAppUpdate" });
    if (!res?.ok || !res.data?.update_available) return;
    const latest = res.data.latest_version || "";
    renderAppUpdateBanner(`Yeni sürüm mevcut (v${latest})`, "Şimdi Güncelle", latest);
  } catch {
  }
}

async function refreshJobs() {
  if (mutationInFlightCount > 0) return true;
  const seq = ++jobsRenderSeq;
  let res = null;
  try {
    res = await chrome.runtime.sendMessage({ action: "getJobs" });
  } catch {
    res = null;
  }
  if (mutationInFlightCount > 0 || seq !== jobsRenderSeq) return true;
  if (res?.ok) {
    const jobs = res.jobs || [];
    renderJobs(jobs);
    scheduleNextPoll(jobs);
    return true;
  }
  if (!serviceOnline) {
    renderJobs([]);
    scheduleNextPoll([]);
  } else if (hasActiveJobs(lastRenderedJobs)) {
    scheduleNextPoll(lastRenderedJobs);
  }
  return false;
}

async function loadSettings() {
  try {
    const res = await chrome.runtime.sendMessage({ action: "getSettings" });
    if (!res?.ok || !res.settings) return;
    const s = res.settings;
    saveModeEl.value = s.saveMode || "ask_now";
    audioBitrateEl.value = String(s.audioBitrate || "320");
    showFloatingEl.checked = s.showFloatingButton !== false;
    discordLimitEl.checked = Boolean(s.discordLimit);
    if (subtitleModeEl) subtitleModeEl.value = s.subtitleMode || "off";
    if (subtitleLangEl) subtitleLangEl.value = s.subtitleLang || "tr";
    settingsLoaded = true;
    updateEstimatedSizes();
    updateMoreActiveBadge();
  } catch {
  }
}

async function persistSettings(partial) {
  try {
    await chrome.runtime.sendMessage({ action: "saveSettings", settings: partial });
  } catch {
  }
}

async function resolveActiveVideoContext() {
  if (!activeTab?.url) return null;
  if (activeTab.id) {
    try {
      const res = await chrome.tabs.sendMessage(activeTab.id, { action: "getPageVideoContext" });
      if (res?.ok && res.context?.url) {
        return res.context;
      }
    } catch {
    }
  }
  return { url: activeTab.url, title: activeTab.title || "", currentTime: 0 };
}

function setButtonsEnabled(enabled) {
  for (const btn of formatButtons) btn.disabled = !enabled;
  for (const pill of subPills) pill.disabled = !enabled;
  for (const cell of fmtCells) cell.classList.toggle("disabled", !enabled);
  if (srtDownloadBtnEl) srtDownloadBtnEl.disabled = !enabled;
}

async function probeClipboardForUrl(currentTabUrl) {
  if (!clipboardCardEl || !navigator.clipboard?.readText) return;
  try {
    const raw = (await navigator.clipboard.readText() || "").trim();
    if (!raw || raw.length > 1024 || !/^https?:\/\//i.test(raw)) return;
    const firstToken = raw.split(/\s+/)[0];
    const clipSite = detectSite(firstToken);
    if (!clipSite || clipSite === "Video") return;
    if (clipSite === "Blerp" && !/\/soundbites\/|[?&]itemId=|cdn\.blerp\.com\//i.test(firstToken)) return;
    if (currentTabUrl && firstToken === currentTabUrl.trim()) return;
    detectedClipboardUrl = firstToken;
    if (clipboardLabelEl) clipboardLabelEl.textContent = `Panoda ${clipSite} linki bulundu`;
    if (clipboardUrlTextEl) clipboardUrlTextEl.textContent = firstToken;
    clipboardCardEl.classList.remove("hidden");
  } catch {
  }
}

function activateClipboardTarget(url) {
  const site = detectSite(url);
  if (!site) return;
  clipboardOverrideUrl = url;
  if (clipboardCardEl) clipboardCardEl.classList.add("hidden");
  if (qualityPanelEl) qualityPanelEl.classList.remove("no-video");
  if (videoControlsEl) videoControlsEl.classList.remove("hidden");
  if (clipNowBtnEl) clipNowBtnEl.classList.add("hidden");
  siteChip.dataset.site = site;
  siteChipText.textContent = `${site} · Pano`;
  tabTitleEl.textContent = url;
  updateUhdRow(null);
  configureClipSlider(0);
  updateEstimatedSizes();
  const hasPlaylist = isYouTubePlaylistUrl(url);
  if (playlistBarEl) playlistBarEl.classList.toggle("hidden", !hasPlaylist);
  if (playlistModeEl) playlistModeEl.checked = false;
  setButtonsEnabled(canStartDownload());
  updateMoreActiveBadge();
}

async function initActiveTab() {
  clipboardOverrideUrl = "";
  if (clipNowBtnEl) clipNowBtnEl.classList.remove("hidden");
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  activeTab = tab || null;
  const site = detectSite(activeTab?.url);
  if (site) {
    if (qualityPanelEl) qualityPanelEl.classList.remove("no-video");
    if (videoControlsEl) videoControlsEl.classList.remove("hidden");
    siteChip.dataset.site = site;
    siteChipText.textContent = site;
    tabTitleEl.textContent = activeTab.title || activeTab.url;
    setButtonsEnabled(canStartDownload());
    if (site === "Video" && activeTab?.id) {
      try {
        const sRes = await chrome.runtime.sendMessage({ action: "getCapturedStream", tabId: activeTab.id });
        siteChipText.textContent = sRes?.hasStream ? "Video · Hazır" : "Video · Oynatın";
      } catch {}
    }
    const ctx = await resolveActiveVideoContext();
    if (ctx?.title) {
      tabTitleEl.textContent = ctx.title;
    }
    if (site === "Blerp") {
      const hasBlerpMedia = Boolean(ctx?.url && (ctx.url.includes("cdn.blerp.com/") || /\/soundbites\/|[?&]itemId=/i.test(ctx.url)));
      siteChipText.textContent = hasBlerpMedia ? "Blerp · Hazır" : "Blerp · Karttan İndir";
      setButtonsEnabled(canStartDownload());
    }
    updateUhdRow(ctx?.qualities);
    configureClipSlider(ctx?.duration);
    updateEstimatedSizes();
    const hasPlaylist = isYouTubePlaylistUrl(activeTab?.url);
    if (playlistBarEl) playlistBarEl.classList.toggle("hidden", !hasPlaylist);
    if (playlistModeEl) {
      try {
        const u = new URL(activeTab.url);
        playlistModeEl.checked = hasPlaylist && u.pathname.toLowerCase() === "/playlist";
      } catch {
        playlistModeEl.checked = false;
      }
    }
    updateMoreActiveBadge();
  } else {
    if (qualityPanelEl) qualityPanelEl.classList.add("no-video");
    if (videoControlsEl) videoControlsEl.classList.add("hidden");
    siteChip.dataset.site = "none";
    siteChipText.textContent = "Video Yok";
    tabTitleEl.textContent = "YouTube, X, Instagram, TikTok, Reddit, SoundCloud veya Blerp açın.";
    updateUhdRow(null);
    configureClipSlider(0);
    updateEstimatedSizes();
    if (playlistBarEl) playlistBarEl.classList.add("hidden");
    if (playlistModeEl) playlistModeEl.checked = false;
    setButtonsEnabled(false);
    updateMoreActiveBadge();
  }
  await probeClipboardForUrl(activeTab?.url || "");
}

async function runPopupDownload(
  format,
  { fps = null, audioBitrate = null, gifMode = null, clipDuration = null } = {}
) {
  const effectiveUrl = clipboardOverrideUrl || activeTab?.url;
  if (!effectiveUrl || requestInFlight) return;
  document.activeElement?.blur?.();
  requestInFlight = true;
  setButtonsEnabled(false);
  const isUhd = format === "2160p" || format === "1440p" || format === "srt";
  const useDiscord = isUhd ? false : settingsLoaded ? Boolean(discordLimitEl.checked) : null;
  const subMode = subtitleModeEl ? subtitleModeEl.value : "off";
  const subLang = subtitleLangEl ? subtitleLangEl.value : "tr";
  const fmtDisp = formatDisplay(format);
  let label =
    format === "mp3"
      ? `MP3 ${audioBitrate || audioBitrateEl.value}K`
      : format === "gif"
        ? "GIF"
        : format === "srt"
          ? `Altyazı (${subLang.toUpperCase()})`
          : fps
            ? `${fmtDisp} ${fps}FPS`
            : fmtDisp;
  if (useDiscord) label += " · <10MB";

  showFeedback(
    saveModeEl.value === "ask_now"
      ? `Kayıt yeri açılıyor (${label})...`
      : `${label} başlatılıyor...`
  );
  try {
    const ctx = clipboardOverrideUrl
      ? { url: clipboardOverrideUrl, title: "", currentTime: 0 }
      : await resolveActiveVideoContext();
    const usePlaylist = Boolean(playlistModeEl && !playlistBarEl?.classList.contains("hidden") && playlistModeEl.checked);
    const manualStart = parseTimeToSeconds(clipStartInputEl?.value);
    const manualEnd = parseTimeToSeconds(clipEndInputEl?.value);
    if (!usePlaylist && manualStart !== null && manualEnd !== null && manualEnd <= manualStart) {
      showFeedback("Bitiş zamanı başlangıçtan büyük olmalı.", true);
      return;
    }
    let clipStart = null;
    let clipEnd = null;
    let effDuration = null;
    if (!usePlaylist) {
      if (format === "gif" && (gifMode || (manualStart === null && manualEnd === null))) {
        clipStart =
          gifMode === "now" || !gifMode
            ? Number(ctx?.currentTime || 0)
            : gifMode === "start" || gifMode === "full"
              ? 0
              : null;
        effDuration = clipDuration || 15;
      } else if (manualStart !== null || manualEnd !== null) {
        clipStart = manualStart ?? 0;
        clipEnd = manualEnd;
        if (format === "gif" && clipEnd !== null) {
          effDuration = Math.min(20, Math.max(1, clipEnd - clipStart));
          clipEnd = null;
        }
      }
    }
    const res = await chrome.runtime.sendMessage({
      action: "startDownload",
      url: usePlaylist ? effectiveUrl : (ctx?.url || effectiveUrl),
      format,
      fps,
      audioBitrate,
      discordLimit: useDiscord,
      clipStart,
      clipDuration: effDuration,
      clipEnd,
      playlistMode: usePlaylist,
      subtitleMode: subMode,
      subtitleLang: subLang,
      imageUrl: ctx?.imageUrl || null,
      title: clipboardOverrideUrl ? "" : (ctx?.title || activeTab?.title || ""),
      tabId: activeTab?.id,
      quietToast: true,
    });
    if (!res?.ok) {
      showFeedback(res?.error || "İndirme başlatılamadı.", true);
    } else if (res.status === "cancelled") {
      showFeedback("İptal edildi.");
    } else if (res.playlist) {
      showFeedback(`Oynatma listesi kuyruğa alındı (${res.count || 0} video).`);
    } else {
      showFeedback(`Başlatıldı: ${label}`);
    }
    await refreshJobs();
  } catch {
    showFeedback("Servis ile iletişim kurulamadı.", true);
  } finally {
    requestInFlight = false;
    setButtonsEnabled(canStartDownload());
  }
}

for (const btn of formatButtons) {
  btn.addEventListener("click", () => runPopupDownload(btn.dataset.format));
}

if (clipNowBtnEl) {
  clipNowBtnEl.addEventListener("click", async () => {
    const ctx = await resolveActiveVideoContext();
    const cur = Math.floor(ctx?.currentTime || 0);
    if (clipStartInputEl) clipStartInputEl.value = formatSecondsToClock(cur);
    if (activeVideoDuration > 1 && clipRangeStartEl) {
      clipRangeStartEl.value = String(Math.min(activeVideoDuration - 1, cur));
      if (Number(clipRangeEndEl.value) <= cur) {
        clipRangeEndEl.value = String(activeVideoDuration);
      }
      syncClipSliderVisuals();
    }
  });
}

if (clipRangeStartEl && clipRangeEndEl) {
  clipRangeStartEl.addEventListener("input", () => {
    let s = Number(clipRangeStartEl.value) || 0;
    const e = Number(clipRangeEndEl.value) || activeVideoDuration;
    if (s >= e) s = Math.max(0, e - 1);
    clipRangeStartEl.value = String(s);
    if (clipStartInputEl) clipStartInputEl.value = s > 0 ? formatSecondsToClock(s) : "";
    if (clipEndInputEl && e < activeVideoDuration) clipEndInputEl.value = formatSecondsToClock(e);
    syncClipSliderVisuals();
  });
  clipRangeEndEl.addEventListener("input", () => {
    const s = Number(clipRangeStartEl.value) || 0;
    let e = Number(clipRangeEndEl.value) || activeVideoDuration;
    if (e <= s) e = Math.min(activeVideoDuration, s + 1);
    clipRangeEndEl.value = String(e);
    if (clipEndInputEl) clipEndInputEl.value = e < activeVideoDuration ? formatSecondsToClock(e) : "";
    if (clipStartInputEl && s > 0) clipStartInputEl.value = formatSecondsToClock(s);
    syncClipSliderVisuals();
  });
}

if (clipStartInputEl) {
  clipStartInputEl.addEventListener("input", () => {
    updateMoreActiveBadge();
    updateEstimatedSizes();
    if (activeVideoDuration <= 1 || !clipRangeStartEl) return;
    const raw = clipStartInputEl.value.trim();
    if (!raw) {
      clipRangeStartEl.value = "0";
      syncClipSliderVisuals();
      return;
    }
    const s = parseTimeToSeconds(raw);
    if (s !== null) {
      clipRangeStartEl.value = String(Math.min(activeVideoDuration - 1, Math.floor(s)));
      syncClipSliderVisuals();
    }
  });
}

if (clipEndInputEl) {
  clipEndInputEl.addEventListener("input", () => {
    updateMoreActiveBadge();
    updateEstimatedSizes();
    if (activeVideoDuration <= 1 || !clipRangeEndEl) return;
    const raw = clipEndInputEl.value.trim();
    if (!raw) {
      clipRangeEndEl.value = String(activeVideoDuration);
      syncClipSliderVisuals();
      return;
    }
    const e = parseTimeToSeconds(raw);
    if (e !== null) {
      clipRangeEndEl.value = String(Math.min(activeVideoDuration, Math.floor(e)));
      syncClipSliderVisuals();
    }
  });
}

if (subtitleModeEl) {
  subtitleModeEl.addEventListener("change", () => {
    persistSettings({ subtitleMode: subtitleModeEl.value });
    updateMoreActiveBadge();
  });
}

if (subtitleLangEl) {
  subtitleLangEl.addEventListener("change", () => persistSettings({ subtitleLang: subtitleLangEl.value }));
}

if (srtDownloadBtnEl) {
  srtDownloadBtnEl.addEventListener("click", () => runPopupDownload("srt"));
}

if (clipboardUseBtnEl) {
  clipboardUseBtnEl.addEventListener("click", () => {
    if (detectedClipboardUrl) activateClipboardTarget(detectedClipboardUrl);
  });
}

if (clipboardDismissBtnEl) {
  clipboardDismissBtnEl.addEventListener("click", () => {
    detectedClipboardUrl = "";
    if (clipboardCardEl) clipboardCardEl.classList.add("hidden");
  });
}

if (playlistModeEl) {
  playlistModeEl.addEventListener("change", () => updateMoreActiveBadge());
}

for (const pill of subPills) {
  pill.addEventListener("click", (e) => {
    e.stopPropagation();
    runPopupDownload(pill.dataset.format, {
      fps: pill.dataset.fps ? Number(pill.dataset.fps) : null,
      audioBitrate: pill.dataset.bitrate || null,
      gifMode: pill.dataset.gifMode || null,
      clipDuration: pill.dataset.duration ? Number(pill.dataset.duration) : null,
    });
  });
}

saveModeEl.addEventListener("change", () => persistSettings({ saveMode: saveModeEl.value }));
audioBitrateEl.addEventListener("change", () => {
  persistSettings({ audioBitrate: audioBitrateEl.value });
  updateEstimatedSizes();
});
showFloatingEl.addEventListener("change", () =>
  persistSettings({ showFloatingButton: showFloatingEl.checked })
);
discordLimitEl.addEventListener("change", () => {
  persistSettings({ discordLimit: discordLimitEl.checked });
  updateMoreActiveBadge();
});

clearJobsBtn.addEventListener("click", async () => {
  if (clearJobsBtn.disabled) return;
  clearJobsBtn.disabled = true;
  try {
    await runJobMutation(async (seq) => {
      try {
        const res = await chrome.runtime.sendMessage({ action: "clearJobs" });
        if (seq !== jobsRenderSeq) return;
        if (res?.ok) {
          renderJobs(res.jobs || []);
          if (res.removed > 0) {
            showFeedback(`${res.removed} kayıt listeden temizlendi.`);
          }
        } else {
          showFeedback(res?.error || "Liste temizlenemedi.", true);
        }
      } catch {
        showFeedback("Servis kapalı.", true);
      }
    });
  } finally {
    clearJobsBtn.disabled = false;
  }
});

refreshJobsBtn.addEventListener("click", async () => {
  refreshJobsBtn.disabled = true;
  refreshJobsBtn.textContent = "...";
  try {
    const [online] = await Promise.all([refreshHealth(), initActiveTab()]);
    await refreshJobs();
    refreshJobsBtn.textContent = online ? "✓" : "Yenile";
    if (!online) {
      showFeedback("Arka plan servisi kapalı.", true);
    }
  } finally {
    setTimeout(() => {
      refreshJobsBtn.textContent = "Yenile";
      refreshJobsBtn.disabled = false;
    }, 650);
  }
});

updateBtn.addEventListener("click", async () => {
  updateBtn.disabled = true;
  updateBtn.textContent = "Güncelleniyor...";
  updateFeedback.classList.add("hidden");
  try {
    const res = await chrome.runtime.sendMessage({ action: "updateYtDlp" });
    showFeedback(res?.message || "Tamamlandı.", !res?.ok, updateFeedback);
  } catch {
    showFeedback("Güncelleme sırasında bağlantı kesildi.", true, updateFeedback);
  } finally {
    updateBtn.disabled = false;
    updateBtn.textContent = "yt-dlp Güncelle";
    await refreshHealth();
  }
});

if (chrome.storage?.onChanged) {
  chrome.storage.onChanged.addListener((changes, area) => {
    if (area !== "local" || !changes.settings?.newValue) return;
    const s = changes.settings.newValue;
    if (s.saveMode) saveModeEl.value = s.saveMode;
    if (s.audioBitrate) audioBitrateEl.value = String(s.audioBitrate);
    if (typeof s.showFloatingButton === "boolean") showFloatingEl.checked = s.showFloatingButton;
    if (typeof s.discordLimit === "boolean") discordLimitEl.checked = s.discordLimit;
    if (typeof s.subtitleMode === "string" && subtitleModeEl) subtitleModeEl.value = s.subtitleMode;
    if (typeof s.subtitleLang === "string" && subtitleLangEl) subtitleLangEl.value = s.subtitleLang;
    updateEstimatedSizes();
    updateMoreActiveBadge();
  });
}

(async () => {
  await Promise.all([initActiveTab(), loadSettings(), refreshHealth(), refreshJobs()]);
})();

document.addEventListener("keydown", (e) => {
  if (e.key === "Escape") {
    document.activeElement?.blur?.();
  }
});

window.addEventListener("unload", () => {
  stopPollTimer();
});
