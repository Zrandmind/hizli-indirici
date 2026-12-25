"""Comprehensive end-to-end security, performance, and functional tests for native HizliIndirici.exe."""

from __future__ import annotations

import base64
import concurrent.futures
import ctypes
import hashlib
import http.client
import json
import os
import shutil
import socket
import struct
import subprocess
import tempfile
import time
import unittest
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
EXE_PATH = os.path.join(ROOT, "HizliIndirici.exe")
EXT_DIR = os.path.join(ROOT, "extension")


def _get_dotnet_local_appdata() -> str:
    """Resolve CSIDL_LOCAL_APPDATA identically to .NET Environment.GetFolderPath(LocalApplicationData)."""
    buf = ctypes.create_unicode_buffer(1024)
    rc = ctypes.windll.shell32.SHGetFolderPathW(0, 0x001C, 0, 0, buf)
    if rc == 0 and buf.value:
        return buf.value
    return os.environ.get("LOCALAPPDATA", "")

PORT = 17899
EXPECTED_VERSION = "2.6.0"
ALLOWED_EXTENSION_ID = "oegdipinjjlamaaefnaiinbdbdiiieoo"
ALLOWED_ORIGIN = f"chrome-extension://{ALLOWED_EXTENSION_ID}"
ROGUE_EXT_ORIGIN = "chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"


class TestNativeExeArtifacts(unittest.TestCase):
    def test_exe_exists_small_and_embeds_extension_and_manifest_key(self) -> None:
        self.assertTrue(os.path.isfile(EXE_PATH), "HizliIndirici.exe missing")
        size_kb = os.path.getsize(EXE_PATH) / 1024.0
        self.assertLess(size_kb, 400.0, f"Native EXE unexpectedly huge: {size_kb:.1f} KB")

        with open(os.path.join(EXT_DIR, "manifest.json"), encoding="utf-8") as fh:
            manifest = json.load(fh)
        self.assertEqual(manifest["manifest_version"], 3)
        self.assertEqual(manifest["version"], EXPECTED_VERSION)
        self.assertIn("clipboardRead", manifest["permissions"])
        der = base64.b64decode(manifest["key"])
        digest = hashlib.sha256(der).hexdigest()[:32]
        derived_id = "".join(chr(ord("a") + int(c, 16)) for c in digest)
        self.assertEqual(derived_id, ALLOWED_EXTENSION_ID)

        for sz_str, rel in manifest["icons"].items():
            sz = int(sz_str)
            p = os.path.join(EXT_DIR, rel)
            with open(p, "rb") as fh:
                self.assertEqual(fh.read(8), b"\x89PNG\r\n\x1a\n")
                _, typ = struct.unpack(">I4s", fh.read(8))
                self.assertEqual(typ, b"IHDR")
                w, h = struct.unpack(">II", fh.read(8))
                self.assertEqual((w, h), (sz, sz))

    def test_embedded_extension_zip_matches_disk_sha256(self) -> None:
        with tempfile.TemporaryDirectory(prefix="hi_res_") as td:
            out_zip = os.path.join(td, "embedded.zip")
            out_ff_zip = os.path.join(td, "embedded_ff.zip")
            ps_script = (
                "$b=[IO.File]::ReadAllBytes($env:HI_EXE);"
                "$a=[Reflection.Assembly]::Load($b);"
                "$s=$a.GetManifestResourceStream('HizliIndirici.extension.zip');"
                "$f=[IO.File]::Create($env:HI_OUT);"
                "$s.CopyTo($f);$f.Close();$s.Close();"
                "$s2=$a.GetManifestResourceStream('HizliIndirici.extension-firefox.zip');"
                "$f2=[IO.File]::Create($env:HI_OUT_FF);"
                "$s2.CopyTo($f2);$f2.Close();$s2.Close()"
            )
            env = dict(os.environ, HI_EXE=EXE_PATH, HI_OUT=out_zip, HI_OUT_FF=out_ff_zip)
            proc = subprocess.run(
                ["powershell", "-NoProfile", "-Command", ps_script],
                env=env,
                stdout=subprocess.PIPE,
                stderr=subprocess.PIPE,
                timeout=15,
            )
            self.assertEqual(proc.returncode, 0, proc.stderr.decode("utf-8", errors="replace"))
            with zipfile.ZipFile(out_zip, "r") as zf:
                names = sorted(zf.namelist())
                self.assertEqual(len(names), 12)
                for rel in names:
                    disk_path = os.path.join(EXT_DIR, rel.replace("/", os.sep))
                    self.assertTrue(os.path.isfile(disk_path), f"Missing on disk: {rel}")
                    h_zip = hashlib.sha256(zf.read(rel)).hexdigest()
                    with open(disk_path, "rb") as fh:
                        h_disk = hashlib.sha256(fh.read()).hexdigest()
                    self.assertEqual(h_zip, h_disk, f"SHA-256 mismatch for {rel}")
            with zipfile.ZipFile(out_ff_zip, "r") as zf_ff:
                ff_names = sorted(n for n in zf_ff.namelist() if not n.startswith("META-INF/") and not n.endswith("/"))
                self.assertEqual(len(ff_names), 12)
                ff_manifest = json.loads(zf_ff.read("manifest.json").decode("utf-8"))
                self.assertEqual(ff_manifest["version"], EXPECTED_VERSION)
                self.assertEqual(ff_manifest["background"]["scripts"], ["background.js"])
                self.assertEqual(ff_manifest["browser_specific_settings"]["gecko"]["id"], "hizli-indirici@zrandmind.github.io")
                for rel in ff_names:
                    disk_rel = "manifest.firefox.json" if rel == "manifest.json" else rel
                    disk_path = os.path.join(EXT_DIR, disk_rel.replace("/", os.sep))
                    self.assertTrue(os.path.isfile(disk_path), f"Missing on disk: {disk_rel}")
                    if rel == "manifest.json":
                        with open(disk_path, encoding="utf-8") as fh:
                            self.assertEqual(json.loads(zf_ff.read(rel).decode("utf-8")), json.load(fh))
                        continue
                    with open(disk_path, "rb") as fh:
                        h_disk = hashlib.sha256(fh.read()).hexdigest()
                    self.assertEqual(
                        hashlib.sha256(zf_ff.read(rel)).hexdigest(),
                        h_disk,
                        f"Firefox ZIP SHA-256 mismatch for {rel}",
                    )

    def test_extension_js_sanitization_and_url_logic(self) -> None:
        bg_path = os.path.join(EXT_DIR, "background.js")
        js_test = r"""
const fs = require('fs');
const vm = require('vm');
const src = fs.readFileSync(process.env.HI_BG, 'utf8');
let stored = {};
let alarmsCreated = 0;
let nextTimerId = 1;
const pendingTimers = new Set();
let lastStartBody = null;
let pingCount = 0;
let intervalsCreated = 0;
let intervalsCleared = 0;
let tabToasts = [];
let tabJobBroadcasts = [];
const listeners = { contextClick: null, message: null, installed: null };
const sandbox = {
  URL, Set, Map, Number, String, Boolean, Math, Date, Promise, RegExp, Object, Array,
  setTimeout: (fn, ms) => { const id = nextTimerId++; pendingTimers.add(id); return id; },
  clearTimeout: (id) => { pendingTimers.delete(id); },
  setInterval: () => { intervalsCreated++; return 9000 + intervalsCreated; },
  clearInterval: () => { intervalsCleared++; },
  AbortController,
  fetch: async (url, opts) => {
    if (url.endsWith('/api/ping')) {
      pingCount++;
      return { ok: true, status: 200, json: async () => ({ ok: true }) };
    }
    if (url.endsWith('/api/jobs')) throw new Error('offline');
    if (url.endsWith('/api/download')) {
      lastStartBody = JSON.parse(opts.body);
      return { ok: true, status: 200, json: async () => ({ ok: true, status: 'cancelled' }) };
    }
    return { ok: true, status: 200, json: async () => ({ ok: true }) };
  },
  chrome: {
    storage: {
      local: {
        get: async (k) => {
          await new Promise(r => setImmediate(r));
          if (typeof k === 'string') return { [k]: stored[k] };
          const out = {};
          for (const key of k) out[key] = stored[key];
          return out;
        },
        set: async (obj) => {
          await new Promise(r => setImmediate(r));
          Object.assign(stored, obj);
        },
      },
    },
    alarms: {
      get: async () => null,
      create: async () => { alarmsCreated++; },
      clear: async () => {},
      onAlarm: { addListener() {} },
    },
    runtime: {
      onInstalled: { addListener(fn) { listeners.installed = fn; } },
      onStartup: { addListener() {} },
      onMessage: { addListener(fn) { listeners.message = fn; } },
      lastError: null,
    },
    contextMenus: {
      removeAll: async () => {},
      create() {},
      onClicked: { addListener(fn) { listeners.contextClick = fn; } },
    },
    action: { setBadgeText: async () => {}, setBadgeBackgroundColor: async () => {} },
    notifications: { create: async () => {} },
    tabs: {
      query: async () => [{ id: 42, url: 'https://www.youtube.com/watch?v=jNQXAC9IVRw' }],
      sendMessage: async (_tabId, msg) => {
        if (msg.action === 'getPageVideoContext') {
          return { ok: true, context: { url: 'https://x.com/user/status/99999', title: 'Tweet Vid', currentTime: 12.4 } };
        }
        if (msg.action === 'showToast') tabToasts.push(msg);
        if (msg.action === 'jobsUpdate') tabJobBroadcasts.push(msg.jobs);
        return { ok: true };
      },
    },
    cookies: { getAll: async () => [] },
    downloads: { download: async () => 1 },
  },
};
vm.createContext(sandbox);
vm.runInContext(src, sandbox);

(async () => {
  const assert = (cond, msg) => { if (!cond) throw new Error('FAIL: ' + msg); };
  const longVer = sandbox.sanitizeDownloadFilename('v2.0 ' + 'A'.repeat(130) + '.mp4', '.mp4');
  assert(longVer.endsWith('.mp4'), 'Long name with dot lost extension: ' + longVer);
  assert(longVer.length <= 130, 'Long name exceeded 130 chars: ' + longVer.length);

  const verOnly = sandbox.sanitizeDownloadFilename('v2.0', '.mp4');
  assert(verOnly === 'v2.0.mp4', 'v2.0 should get fallback .mp4: ' + verOnly);

  const reserved = sandbox.sanitizeDownloadFilename('CON.mp3', '.mp3');
  assert(reserved === '_CON.mp3', 'CON.mp3 must be prefixed: ' + reserved);

  const reservedSpace = sandbox.sanitizeDownloadFilename('CON .mp4', '.mp4');
  assert(reservedSpace === '_CON.mp4', 'CON .mp4 must be prefixed: ' + reservedSpace);

  const reservedDotSpace = sandbox.sanitizeDownloadFilename('CON .foo.mp4', '.mp4');
  assert(reservedDotSpace === '_CON .foo.mp4', 'CON .foo.mp4 must be prefixed: ' + reservedDotSpace);

  const bidi = sandbox.sanitizeDownloadFilename('clip\u202Egpj.mp4', '.mp4');
  assert(!bidi.includes('\u202E') && bidi.endsWith('.mp4'), 'Bidi not stripped: ' + bidi);

  const empty = sandbox.sanitizeDownloadFilename('   ...', '.gif');
  assert(empty === 'video.gif', 'Empty fallback failed: ' + empty);

  assert(sandbox.isSupportedUrl('https://www.youtube.com/watch?v=jNQXAC9IVRw'), 'youtube');
  assert(sandbox.isSupportedUrl('https://x.com/user/status/123'), 'x');
  assert(sandbox.isSupportedUrl('https://blerp.com/x/jahrein'), 'blerp storefront');
  assert(sandbox.isSupportedUrl('https://blerp.com/soundbites/6b29d38562207dd03d794f91'), 'blerp soundbite');
  assert(sandbox.isSupportedUrl('https://cdn.blerp.com/mp3/bf1cfdb0-fda7-11f1-a7ff-fbe2d945eaa1'), 'blerp cdn');
  assert(!sandbox.isSupportedUrl('https://blerp.com.evil.com/x/jahrein'), 'blerp evil subdomain');
  assert(!sandbox.isSupportedUrl('https://www.netflix.com/watch/1'), 'netflix');
  assert(!sandbox.isSupportedUrl('https://youtube.com.evil.com/watch?v=1'), 'evil subdomain');
  assert(!sandbox.isSupportedUrl('javascript:alert(1)'), 'js scheme');

  // isVideoLinkUrl must distinguish real video links from profile/channel/feed links
  assert(sandbox.isVideoLinkUrl('https://www.youtube.com/watch?v=jNQXAC9IVRw'), 'vid yt watch');
  assert(sandbox.isVideoLinkUrl('https://www.youtube.com/shorts/abc123'), 'vid yt shorts');
  assert(sandbox.isVideoLinkUrl('https://www.youtube.com/live/xyz999'), 'vid yt live');
  assert(sandbox.isVideoLinkUrl('https://youtu.be/jNQXAC9IVRw'), 'vid youtu.be');
  assert(sandbox.isVideoLinkUrl('https://x.com/user/status/12345'), 'vid x status');
  assert(sandbox.isVideoLinkUrl('https://www.instagram.com/reel/Cx123/'), 'vid ig reel');
  assert(sandbox.isVideoLinkUrl('https://www.instagram.com/reels/Cx123/'), 'vid ig reels');
  assert(sandbox.isVideoLinkUrl('https://www.instagram.com/p/Cx123/'), 'vid ig post');
  assert(sandbox.isVideoLinkUrl('https://www.tiktok.com/@creator/video/7123456'), 'vid tiktok');
  assert(sandbox.isVideoLinkUrl('https://blerp.com/soundbites/6b29d38562207dd03d794f91'), 'vid blerp soundbite');
  assert(sandbox.isVideoLinkUrl('https://cdn.blerp.com/mp3/bf1cfdb0-fda7-11f1-a7ff-fbe2d945eaa1'), 'vid blerp cdn');
  assert(!sandbox.isVideoLinkUrl('https://blerp.com/x/jahrein'), 'reject blerp storefront as single link');
  assert(!sandbox.isVideoLinkUrl('https://www.youtube.com/@somechannel'), 'reject yt channel');
  assert(!sandbox.isVideoLinkUrl('https://x.com/someuser'), 'reject x profile');
  assert(!sandbox.isVideoLinkUrl('https://www.instagram.com/reels/'), 'reject ig reels root');
  assert(!sandbox.isVideoLinkUrl('https://www.tiktok.com/@creator'), 'reject tiktok profile');

  // Serialized saveSettings must not lose concurrent updates
  await Promise.all([
    sandbox.saveSettings({ discordLimit: true }),
    sandbox.saveSettings({ audioBitrate: '192' }),
  ]);
  assert(stored.settings.discordLimit === true && stored.settings.audioBitrate === '192', 'Concurrent saveSettings lost update');

  // Offline one-shot pollJobsOnce (popup open) must NOT create background alarm/timer
  alarmsCreated = 0; pendingTimers.clear();
  await sandbox.pollJobsOnce();
  assert(alarmsCreated === 0 && pendingTimers.size === 0, 'Offline getJobs unexpectedly scheduled polling');

  // Right-click GIF on X feed must resolve active tweet video permalink + currentTime
  await listeners.contextClick(
    { menuItemId: 'hi-fmt-gif', pageUrl: 'https://x.com/home' },
    { id: 42, url: 'https://x.com/home', title: 'Home / X' }
  );
  assert(lastStartBody && lastStartBody.url === 'https://x.com/user/status/99999', 'Context menu did not resolve feed video URL');
  assert(lastStartBody.clip_start === 12.4 && lastStartBody.clip_duration === 15, 'Context menu GIF clip params wrong');
  // ask_now SaveFileDialog keep-alive interval must always be cleared after the request
  assert(intervalsCreated === intervalsCleared, 'SW keep-alive interval leaked: ' + intervalsCreated + ' vs ' + intervalsCleared);

  // onInstalled must send /api/ping so the 10s setup wizard detects installation
  pingCount = 0;
  await listeners.installed();
  assert(pingCount === 1, 'onInstalled did not ping /api/ping');

  // quietToast=true (inline button start) must NOT spam page toasts on normal start/cancel
  tabToasts = [];
  await sandbox.startDownload({
    url: 'https://www.youtube.com/watch?v=jNQXAC9IVRw',
    format: '1080p',
    title: 'Test',
    tabId: 42,
    quietToast: true,
  });
  assert(tabToasts.length === 0, 'quietToast leaked toasts: ' + JSON.stringify(tabToasts));

  // broadcastJobsToTabs must push live progress updates and deduplicate identical snapshots
  tabJobBroadcasts = [];
  const sampleJobs = [{ id: 'j1', url: 'https://www.youtube.com/watch?v=jNQXAC9IVRw', status: 'downloading', progress: 14, speed: '8.2 MB/s', eta: '30 sn' }];
  await sandbox.broadcastJobsToTabs(sampleJobs);
  await sandbox.broadcastJobsToTabs(sampleJobs); // identical snapshot skipped
  assert(tabJobBroadcasts.length === 1 && tabJobBroadcasts[0][0].progress === 14, 'broadcastJobsToTabs failed');

  console.log('JS_OK');
})().catch((e) => { console.error(e); process.exit(1); });
"""
        proc = subprocess.run(
            ["node", "-e", js_test],
            env=dict(os.environ, HI_BG=bg_path),
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            timeout=10,
        )
        self.assertEqual(proc.returncode, 0, proc.stderr.decode("utf-8", errors="replace"))
        self.assertIn("JS_OK", proc.stdout.decode("utf-8"))

        # Verify yt_probe.js 2K/4K detection & stale videoId protection
        probe_path = os.path.join(EXT_DIR, "yt_probe.js")
        probe_test = r"""
const fs = require('fs');
const vm = require('vm');
const src = fs.readFileSync(process.env.HI_PROBE, 'utf8');
let handler = null;
const dataset = {};
let mockLoc = { pathname: '/watch', search: '?v=vid4k' };
let mockPlayer = null;
let mockFlexy = null;
const sandbox = {
  URLSearchParams, Array, Number, String, Boolean, Math, JSON,
  get location() { return mockLoc; },
  window: {},
  document: {
    documentElement: { dataset },
    addEventListener(evt, fn) { if (evt === 'hi-probe-yt-qualities') handler = fn; },
    getElementById(id) { return id === 'movie_player' ? mockPlayer : null; },
    querySelector(sel) { return sel === 'ytd-watch-flexy' ? mockFlexy : null; },
  },
};
sandbox.window = sandbox;
vm.createContext(sandbox);
vm.runInContext(src, sandbox);

const assert = (c, m) => { if (!c) throw new Error('FAIL: ' + m); };
// 1. 4K + 2K video
mockPlayer = {
  getVideoData: () => ({ video_id: 'vid4k' }),
  getPlayerResponse: () => ({ videoDetails: { videoId: 'vid4k' }, streamingData: { adaptiveFormats: [{ height: 2160 }, { height: 1440 }, { height: 1080 }] } }),
};
handler();
let res = JSON.parse(dataset.hiYtQualities);
assert(res.has4k === true && res.has2k === true && res.maxHeight === 2160, '4K video failed');

// 2. 1080p-only video must NOT show 2K or 4K
mockLoc = { pathname: '/watch', search: '?v=vid1080' };
mockPlayer = {
  getVideoData: () => ({ video_id: 'vid1080' }),
  getPlayerResponse: () => ({ videoDetails: { videoId: 'vid1080' }, streamingData: { adaptiveFormats: [{ height: 1080 }, { height: 720 }] } }),
};
handler();
res = JSON.parse(dataset.hiYtQualities);
assert(res.has4k === false && res.has2k === false && res.maxHeight === 1080, '1080p video leaked UHD');

// 3. Stale player video_id must be ignored (including when getVideoData() is null)!
mockLoc = { pathname: '/watch', search: '?v=newvid' };
mockPlayer = {
  getVideoData: () => null,
  getPlayerResponse: () => ({ videoDetails: { videoId: 'vid4k' } }),
  getAvailableQualityLevels: () => ['hd2160', 'hd1440'],
};
handler();
res = JSON.parse(dataset.hiYtQualities);
assert(res.has4k === false && res.has2k === false, 'Stale player ID leaked UHD');

// 4. Portrait 1080p Short (1080x1920) must NOT falsely report 2K!
mockLoc = { pathname: '/shorts/short1080', search: '' };
mockPlayer = {
  getVideoData: () => ({ video_id: 'short1080' }),
  getPlayerResponse: () => ({ videoDetails: { videoId: 'short1080' }, streamingData: { adaptiveFormats: [{ width: 1080, height: 1920 }, { width: 720, height: 1280 }] } }),
};
handler();
res = JSON.parse(dataset.hiYtQualities);
assert(res.has4k === false && res.has2k === false && res.maxHeight === 1080, 'Portrait 1080p Short falsely reported 2K: ' + JSON.stringify(res));

// 5. Portrait 4K Short (2160x3840) reports 4K only (no 2K fallthrough) & Infinity ignored & /live/ works!
mockLoc = { pathname: '/live/live4k', search: '' };
mockPlayer = {
  getVideoData: () => ({ video_id: 'live4k' }),
  getPlayerResponse: () => ({ videoDetails: { videoId: 'live4k' }, streamingData: { adaptiveFormats: [{ width: 2160, height: 3840 }, { height: Infinity }] } }),
};
handler();
res = JSON.parse(dataset.hiYtQualities);
assert(res.has4k === true && res.has2k === false && res.maxHeight === 2160, 'Live 4K / Infinity failed: ' + JSON.stringify(res));

// 6. Pre-roll ad playing on SPA navigation -> falls back to ytd-watch-flexy.playerData
mockLoc = { pathname: '/watch', search: '?v=real4k' };
mockPlayer = {
  getVideoData: () => ({ video_id: 'ad_video_999' }),
  getPlayerResponse: () => ({ videoDetails: { videoId: 'ad_video_999' }, streamingData: { adaptiveFormats: [{ height: 720 }] } }),
};
mockFlexy = {
  playerData: { videoDetails: { videoId: 'real4k' }, streamingData: { adaptiveFormats: [{ height: 2160 }, { height: 1440 }] } },
};
handler();
res = JSON.parse(dataset.hiYtQualities);
assert(res.has4k === true && res.has2k === true && res.maxHeight === 2160, 'Pre-roll ad flexy fallback failed: ' + JSON.stringify(res));
mockFlexy = null;

console.log('PROBE_OK');
"""
        proc2 = subprocess.run(
            ["node", "-e", probe_test],
            env=dict(os.environ, HI_PROBE=probe_path),
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            timeout=10,
        )
        self.assertEqual(proc2.returncode, 0, proc2.stderr.decode("utf-8", errors="replace"))
        self.assertIn("PROBE_OK", proc2.stdout.decode("utf-8"))

        # Verify content.js YouTube single-instance dedup, post-Share placement, and inline progress animation
        content_path = os.path.join(EXT_DIR, "content.js")
        content_test = r"""
const fs = require('fs');
const vm = require('vm');
const src = fs.readFileSync(process.env.HI_CONTENT, 'utf8');

class MockEl {
  constructor(tag, id = '', cls = '') {
    this.tagName = tag.toUpperCase();
    this.nodeType = 1;
    this.id = id;
    this.className = cls;
    this.children = [];
    this.parentElement = null;
    this.dataset = {};
    this.attrs = {};
    this.style = {
      _vars: {},
      setProperty(k, v) { this._vars[k] = v; },
      getPropertyValue(k) { return this._vars[k] || ''; },
    };
    this.textContent = '';
    this.title = '';
    this._innerHTML = '';
    this.offsetParent = { tagName: 'BODY' };
    this.offsetWidth = 200;
    this.offsetHeight = 36;
    this.classList = {
      _set: new Set(cls ? cls.split(/\s+/).filter(Boolean) : []),
      add(...xs) { xs.forEach(x => this._set.add(x)); this._sync(); },
      remove(...xs) { xs.forEach(x => this._set.delete(x)); this._sync(); },
      contains(x) { return this._set.has(x); },
      toggle(x, f) { if (f === undefined) { if (this._set.has(x)) this._set.delete(x); else this._set.add(x); } else if (f) this._set.add(x); else this._set.delete(x); this._sync(); },
      _sync: () => { this.className = Array.from(this.classList._set).join(' '); },
    };
  }
  get innerHTML() { return this._innerHTML; }
  set innerHTML(v) { this._innerHTML = String(v); }
  get isConnected() {
    let n = this;
    while (n) { if (n === docBody || n === docRoot) return true; n = n.parentElement; }
    return false;
  }
  get nextSibling() {
    if (!this.parentElement) return null;
    const i = this.parentElement.children.indexOf(this);
    return i >= 0 ? (this.parentElement.children[i + 1] || null) : null;
  }
  get lastElementChild() { return this.children[this.children.length - 1] || null; }
  setAttribute(k, v) { this.attrs[k] = String(v); if (k === 'class') { this.className = String(v); this.classList._set = new Set(this.className.split(/\s+/).filter(Boolean)); } }
  hasAttribute(k) { return Object.prototype.hasOwnProperty.call(this.attrs, k); }
  getAttribute(k) { return this.attrs[k] ?? null; }
  getBoundingClientRect() { return { left: 100, top: 200, right: 300, bottom: 236, width: this.offsetWidth, height: this.offsetHeight }; }
  addEventListener() {}
  attachShadow() {
    const sr = new MockEl('shadow-root');
    sr.parentElement = this;
    return sr;
  }
  appendChild(ch) {
    if (ch.parentElement) ch.remove();
    ch.parentElement = this;
    this.children.push(ch);
    return ch;
  }
  insertBefore(ch, ref) {
    if (ch.parentElement) ch.remove();
    ch.parentElement = this;
    const idx = ref ? this.children.indexOf(ref) : -1;
    if (idx >= 0) this.children.splice(idx, 0, ch);
    else this.children.push(ch);
    return ch;
  }
  remove() {
    if (!this.parentElement) return;
    const i = this.parentElement.children.indexOf(this);
    if (i >= 0) this.parentElement.children.splice(i, 1);
    this.parentElement = null;
  }
  _matchesSimple(sel) {
    const parts = sel.trim().split(/\s+/);
    const last = parts[parts.length - 1];
    const matchAtom = (el, atom) => {
      if (atom.startsWith('.')) return el.className.split(/\s+/).includes(atom.slice(1));
      if (atom.startsWith('#')) return el.id === atom.slice(1);
      return el.tagName === atom.toUpperCase();
    };
    if (!matchAtom(this, last)) return false;
    let cur = this.parentElement;
    for (let p = parts.length - 2; p >= 0; p--) {
      let ok = false;
      while (cur) {
        if (matchAtom(cur, parts[p])) { ok = true; cur = cur.parentElement; break; }
        cur = cur.parentElement;
      }
      if (!ok) return false;
    }
    return true;
  }
  querySelectorAll(selector) {
    const sels = selector.split(',').map(s => s.trim()).filter(Boolean);
    const out = [];
    const walk = (n) => {
      for (const c of n.children) {
        if (sels.some(s => c._matchesSimple(s))) out.push(c);
        walk(c);
      }
    };
    walk(this);
    return out;
  }
  querySelector(selector) { return this.querySelectorAll(selector)[0] || null; }
}

const docRoot = new MockEl('html');
docRoot.setAttribute('dark', '');
const docBody = new MockEl('body');
docRoot.appendChild(docBody);

// Build YouTube Watch DOM with 2 stale duplicate buttons (reproducing the exact bug screenshot!)
const watchMeta = new MockEl('ytd-watch-metadata');
const actions = new MockEl('div', 'actions');
const actionsInner = new MockEl('div', 'actions-inner');
const menuRenderer = new MockEl('ytd-menu-renderer');
const topLevel = new MockEl('div', 'top-level-buttons-computed');
const likeBtn = new MockEl('button');
const shareBtn = new MockEl('button');
const staleDup1 = new MockEl('button', '', 'hi-inline-btn');
topLevel.appendChild(likeBtn);
topLevel.appendChild(staleDup1);
topLevel.appendChild(shareBtn);
const flexItems = new MockEl('div', 'flexible-item-buttons');
const overflowBtn = new MockEl('yt-button-shape', 'button-shape');
const staleDup2 = new MockEl('button', '', 'hi-inline-btn');
menuRenderer.appendChild(topLevel);
menuRenderer.appendChild(flexItems);
menuRenderer.appendChild(overflowBtn);
actionsInner.appendChild(menuRenderer);
actions.appendChild(actionsInner);
actions.appendChild(staleDup2);
watchMeta.appendChild(actions);
docBody.appendChild(watchMeta);

let msgListener = null;
const sandbox = {
  URL, URLSearchParams, Set, Map, WeakMap, WeakSet, Array, Object, Number, String, Boolean, Math, Date, Promise, RegExp, JSON,
  globalThis: {},
  location: { hostname: 'www.youtube.com', origin: 'https://www.youtube.com', pathname: '/watch', search: '?v=abc12345678', href: 'https://www.youtube.com/watch?v=abc12345678&t=12' },
  document: {
    hidden: false,
    title: 'Test Video - YouTube',
    documentElement: docRoot,
    body: docBody,
    createElement: (t) => new MockEl(t),
    createElementNS: (_ns, t) => new MockEl(t),
    querySelectorAll: (s) => docRoot.querySelectorAll(s),
    querySelector: (s) => docRoot.querySelector(s),
    addEventListener() {},
    dispatchEvent() {},
  },
  window: { innerWidth: 1440, innerHeight: 900, addEventListener() {}, matchMedia: () => ({ matches: true }) },
  getComputedStyle: () => ({ backgroundColor: 'rgb(15, 15, 15)', display: 'flex', flexDirection: 'row', position: 'static', marginLeft: '0px' }),
  MutationObserver: class { observe() {} disconnect() {} },
  CustomEvent: class { constructor(n) { this.type = n; } },
  requestAnimationFrame: (fn) => fn(),
  setTimeout: (fn) => { return 1; },
  clearTimeout: () => {},
  chrome: {
    runtime: {
      id: 'oegdipinjjlamaaefnaiinbdbdiiieoo',
      sendMessage: async (m) => {
        if (m.action === 'getSettings') return { ok: true, settings: { showFloatingButton: true, saveMode: 'ask_now', discordLimit: false } };
        if (m.action === 'getActiveJobs') return { ok: true, jobs: [] };
        return { ok: true };
      },
      onMessage: { addListener(fn) { msgListener = fn; } },
    },
    storage: { onChanged: { addListener() {} } },
  },
};
sandbox.globalThis = sandbox;
vm.createContext(sandbox);
vm.runInContext(src, sandbox);

(async () => {
  await new Promise(r => setImmediate(r));
  await new Promise(r => setImmediate(r));
  const assert = (c, m) => { if (!c) throw new Error('FAIL: ' + m); };

  // 1. Both stale duplicate .hi-inline-btn buttons MUST be removed, leaving strictly ONE .hi-yt-btn!
  const allBtns = docRoot.querySelectorAll('.hi-yt-btn, .hi-inline-btn');
  assert(allBtns.length === 1, 'Expected strictly 1 YouTube download button, found ' + allBtns.length);
  const ytBtn = allBtns[0];
  assert(ytBtn.parentElement === menuRenderer, 'Button must sit inside ytd-menu-renderer');
  assert(menuRenderer.children[0] === topLevel && menuRenderer.children[1] === ytBtn && menuRenderer.children[2] === flexItems,
    'Button must sit right after #top-level-buttons-computed (Share) and before #flexible-item-buttons');
  assert(ytBtn.dataset.hiTheme === 'dark', 'YouTube dark theme not detected');
  assert(ytBtn.dataset.state === 'idle', 'Initial state must be idle');

  // 2. Live progress broadcast animates the button inline without needing popup!
  assert(typeof msgListener === 'function', 'onMessage listener missing');
  msgListener({
    action: 'jobsUpdate',
    jobs: [{ id: 'job1', url: 'https://youtu.be/abc12345678', format: '1080p', fps: 60, status: 'downloading', progress: 14.2, speed: '12.5 MB/s', eta: '45 sn' }],
  }, {}, () => {});
  assert(ytBtn.dataset.state === 'downloading', 'Button did not enter downloading state: ' + ytBtn.dataset.state);
  assert(ytBtn.style.getPropertyValue('--hi-pct') === '14%', 'Progress CSS var wrong: ' + ytBtn.style.getPropertyValue('--hi-pct'));
  assert(ytBtn.querySelector('.hi-lbl').textContent === 'İndiriliyor', 'Label wrong: ' + ytBtn.querySelector('.hi-lbl').textContent);
  assert(ytBtn.querySelector('.hi-pct').textContent === '14%', 'Pct text wrong: ' + ytBtn.querySelector('.hi-pct').textContent);

  // 3. Completion transitions cleanly to completed state, cancelled returns cleanly to idle (never error)
  msgListener({
    action: 'jobsUpdate',
    jobs: [{ id: 'job1', url: 'https://www.youtube.com/watch?v=abc12345678', format: '1080p', fps: 60, status: 'completed', progress: 100 }],
  }, {}, () => {});
  assert(ytBtn.dataset.state === 'completed', 'Button did not enter completed state: ' + ytBtn.dataset.state);
  assert(ytBtn.querySelector('.hi-lbl').textContent === 'İndirildi', 'Done label wrong');

  msgListener({
    action: 'jobsUpdate',
    jobs: [{ id: 'job2', url: 'https://www.youtube.com/watch?v=abc12345678', format: '1080p', fps: 60, status: 'cancelled', progress: 42 }],
  }, {}, () => {});
  assert(ytBtn.dataset.state === 'idle', 'Cancelled job must return button to idle, got: ' + ytBtn.dataset.state);

  // 4. "En İyi" (best) option must be removed from user-facing menus
  assert(!src.includes('id: "best"'), 'best option still present in content.js FORMATS');

  // 5. v2.3.0 Obsidian Graphite UI anti-overlap invariants
  assert(!src.includes('backdrop-filter'), 'content.js must use opaque surfaces without backdrop-filter bleed');
  assert(src.includes('bottom: 68px;'), 'toasts must sit above floating button (bottom: 68px)');

  console.log('CONTENT_OK');
})().catch((e) => { console.error(e); process.exit(1); });
"""
        proc3 = subprocess.run(
            ["node", "-e", content_test],
            env=dict(os.environ, HI_CONTENT=content_path),
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            timeout=10,
        )
        self.assertEqual(proc3.returncode, 0, proc3.stderr.decode("utf-8", errors="replace"))
        self.assertIn("CONTENT_OK", proc3.stdout.decode("utf-8"))
        with open(os.path.join(EXT_DIR, "popup", "popup.html"), encoding="utf-8") as fh:
            popup_html = fh.read()
        self.assertNotIn('data-format="best"', popup_html)
        self.assertNotIn("En İyi", popup_html)
        self.assertNotIn("pop-down", popup_html)
        with open(os.path.join(EXT_DIR, "popup", "popup.css"), encoding="utf-8") as fh:
            popup_css = fh.read()
        self.assertNotIn("backdrop-filter", popup_css)
        with open(os.path.join(EXT_DIR, "content.css"), encoding="utf-8") as fh:
            content_css = fh.read()
        self.assertNotIn("backdrop-filter", content_css)
        with open(os.path.join(ROOT, "native", "UiControls.cs"), encoding="utf-8") as fh:
            ctrl_cs = fh.read()
        self.assertIn("TextFormatFlags.NoPrefix", ctrl_cs)

        # Verify YouTube Shorts, Instagram Reels (Turkish labels + overlay auto-upgrade), and TikTok action rail mounting
        rails_test = r"""
const fs = require('fs');
const vm = require('vm');
const src = fs.readFileSync(process.env.HI_CONTENT, 'utf8');

class El {
  constructor(tag, opts = {}) {
    this.tagName = tag.toUpperCase();
    this.nodeType = 1;
    this.id = opts.id || '';
    this._cls = opts.cls || '';
    this.children = [];
    this.parentElement = null;
    this.dataset = {};
    this.attrs = Object.assign({}, opts.attrs || {});
    this._rect = opts.rect || { left: 0, top: 0, width: 48, height: 48 };
    this._cs = opts.cs || { display: 'flex', flexDirection: 'column', visibility: 'visible', opacity: '1', backgroundColor: 'rgb(15,15,15)', position: 'relative' };
    this.style = { _v: {}, setProperty(k, v) { this._v[k] = v; }, getPropertyValue(k) { return this._v[k] || ''; } };
    this.textContent = '';
    this.title = '';
    this._innerHTML = '';
    this.offsetParent = { tagName: 'BODY' };
    this.readyState = 2;
    this.classList = {
      _s: new Set(this._cls ? this._cls.split(/\s+/).filter(Boolean) : []),
      add(...xs) { xs.forEach(x => this._s.add(x)); this._sync(); },
      remove(...xs) { xs.forEach(x => this._s.delete(x)); this._sync(); },
      contains(x) { return this._s.has(x); },
      toggle(x, f) { if (f === undefined) { if (this._s.has(x)) this._s.delete(x); else this._s.add(x); } else if (f) this._s.add(x); else this._s.delete(x); this._sync(); },
      _sync: () => { this._cls = Array.from(this.classList._s).join(' '); },
    };
  }
  get className() { return this._cls; }
  set className(v) { this._cls = String(v || ''); this.classList._s = new Set(this._cls.split(/\s+/).filter(Boolean)); }
  get offsetWidth() { return this._rect.width; }
  get offsetHeight() { return this._rect.height; }
  get innerHTML() { return this._innerHTML; }
  set innerHTML(v) { this._innerHTML = String(v); }
  get firstElementChild() { return this.children[0] || null; }
  get lastElementChild() { return this.children[this.children.length - 1] || null; }
  get nextSibling() {
    if (!this.parentElement) return null;
    const i = this.parentElement.children.indexOf(this);
    return i >= 0 ? (this.parentElement.children[i + 1] || null) : null;
  }
  get isConnected() { let n = this; while (n) { if (n.tagName === 'HTML') return true; n = n.parentElement; } return false; }
  setAttribute(k, v) { this.attrs[k] = String(v); if (k === 'class') { this.className = String(v); this.classList._s = new Set(this.className.split(/\s+/).filter(Boolean)); } }
  hasAttribute(k) { return Object.prototype.hasOwnProperty.call(this.attrs, k); }
  getAttribute(k) { return this.attrs[k] ?? null; }
  getBoundingClientRect() { const r = this._rect; return { left: r.left, top: r.top, right: r.left + r.width, bottom: r.top + r.height, width: r.width, height: r.height }; }
  addEventListener() {}
  attachShadow() { const sr = new El('shadow-root'); sr.parentElement = this; return sr; }
  contains(node) { let c = node; while (c) { if (c === this) return true; c = c.parentElement; } return false; }
  appendChild(ch) { if (ch.parentElement) ch.remove(); ch.parentElement = this; this.children.push(ch); return ch; }
  insertBefore(ch, ref) { if (ch.parentElement) ch.remove(); ch.parentElement = this; const i = ref ? this.children.indexOf(ref) : -1; if (i >= 0) this.children.splice(i, 0, ch); else this.children.push(ch); return ch; }
  remove() { if (!this.parentElement) return; const i = this.parentElement.children.indexOf(this); if (i >= 0) this.parentElement.children.splice(i, 1); this.parentElement = null; }
  _matchAtom(atom) {
    let rest = atom;
    let tag = '';
    const mTag = rest.match(/^[a-zA-Z0-9_-]+/);
    if (mTag) { tag = mTag[0].toUpperCase(); rest = rest.slice(mTag[0].length); }
    if (tag && this.tagName !== tag) return false;
    while (rest.length) {
      if (rest[0] === '.') {
        const m = rest.match(/^\.([a-zA-Z0-9_-]+)/);
        if (!m || !this.classList.contains(m[1])) return false;
        rest = rest.slice(m[0].length);
      } else if (rest[0] === '#') {
        const m = rest.match(/^#([a-zA-Z0-9_-]+)/);
        if (!m || this.id !== m[1]) return false;
        rest = rest.slice(m[0].length);
      } else if (rest[0] === '[') {
        const m = rest.match(/^\[([a-zA-Z0-9_-]+)(?:="([^"]*)")?\]/);
        if (!m) return false;
        if (m[2] !== undefined) { if (this.getAttribute(m[1]) !== m[2]) return false; }
        else if (!this.hasAttribute(m[1])) return false;
        rest = rest.slice(m[0].length);
      } else return false;
    }
    return true;
  }
  _matches(sel) {
    const parts = sel.trim().replace(/:scope\s*>\s*/g, '').split(/\s+/);
    if (!this._matchAtom(parts[parts.length - 1])) return false;
    let cur = this.parentElement;
    for (let i = parts.length - 2; i >= 0; i--) {
      let ok = false;
      while (cur) { if (cur._matchAtom(parts[i])) { ok = true; cur = cur.parentElement; break; } cur = cur.parentElement; }
      if (!ok) return false;
    }
    return true;
  }
  closest(selector) {
    const sels = selector.split(',').map(s => s.trim()).filter(Boolean);
    let cur = this;
    while (cur) { if (sels.some(s => cur._matches(s))) return cur; cur = cur.parentElement; }
    return null;
  }
  querySelectorAll(selector) {
    const sels = selector.split(',').map(s => s.trim()).filter(Boolean);
    const out = [];
    const walk = (n) => { for (const c of n.children) { if (sels.some(s => c._matches(s))) out.push(c); walk(c); } };
    walk(this);
    return out;
  }
  querySelector(selector) { return this.querySelectorAll(selector)[0] || null; }
}

async function runCase(loc, buildDom) {
  const root = new El('html', { attrs: { dark: '' } });
  const body = new El('body', { rect: { left: 0, top: 0, width: 1440, height: 900 } });
  root.appendChild(body);
  const refs = buildDom(body);
  const sb = {
    URL, URLSearchParams, Set, Map, WeakMap, WeakSet, Array, Object, Number, String, Boolean, Math, Date, Promise, RegExp, JSON,
    globalThis: {},
    location: loc,
    document: {
      hidden: false, title: 'Test', documentElement: root, body,
      createElement: (t) => new El(t),
      createElementNS: (_ns, t) => new El(t),
      querySelectorAll: (s) => root.querySelectorAll(s),
      querySelector: (s) => root.querySelector(s),
      addEventListener() {}, dispatchEvent() {},
    },
    window: { innerWidth: 1440, innerHeight: 900, addEventListener() {}, matchMedia: () => ({ matches: true }) },
    getComputedStyle: (el) => el._cs || { display: 'flex', flexDirection: 'column', visibility: 'visible', opacity: '1', backgroundColor: 'rgb(15,15,15)', position: 'relative', marginLeft: '0px' },
    MutationObserver: class { observe() {} disconnect() {} },
    CustomEvent: class { constructor(n) { this.type = n; } },
    requestAnimationFrame: (fn) => fn(),
    setTimeout: () => 1, clearTimeout: () => {},
    chrome: {
      runtime: {
        id: 'oegdipinjjlamaaefnaiinbdbdiiieoo',
        sendMessage: async (m) => m.action === 'getSettings' ? { ok: true, settings: { showFloatingButton: true, saveMode: 'ask_now', discordLimit: false } } : { ok: true, jobs: [] },
        onMessage: { addListener() {} },
      },
      storage: { onChanged: { addListener() {} } },
    },
  };
  sb.globalThis = sb;
  vm.createContext(sb);
  vm.runInContext(src, sb);
  await new Promise(r => setImmediate(r));
  await new Promise(r => setImmediate(r));
  return { root, refs };
}

(async () => {
  const assert = (c, m) => { if (!c) throw new Error('FAIL: ' + m); };

  // 1. YouTube Shorts: button must mount inside reel-action-bar-view-model RIGHT AFTER share-button-view-model!
  const yt = await runCase(
    { hostname: 'www.youtube.com', origin: 'https://www.youtube.com', pathname: '/shorts/shortXYZ123', search: '', href: 'https://www.youtube.com/shorts/shortXYZ123' },
    (body) => {
      const renderer = new El('ytd-reel-video-renderer', { attrs: { 'is-active': '' }, rect: { left: 400, top: 20, width: 420, height: 740 } });
      const bar = new El('reel-action-bar-view-model', { rect: { left: 840, top: 220, width: 64, height: 420 } });
      bar.offsetParent = null; // Simulate position:fixed ancestor!
      const like = new El('like-button-view-model');
      const comment = new El('comments-button-view-model');
      const share = new El('share-button-view-model');
      const remix = new El('remix-button-view-model');
      bar.appendChild(like); bar.appendChild(comment); bar.appendChild(share); bar.appendChild(remix);
      renderer.appendChild(bar); body.appendChild(renderer);
      return { bar, share, remix };
    }
  );
  const ytShortBtn = yt.refs.bar.querySelector('.hi-yt-short');
  assert(ytShortBtn, 'YouTube Shorts button did not mount in reel-action-bar-view-model');
  assert(yt.refs.bar.children[2] === yt.refs.share && yt.refs.bar.children[3] === ytShortBtn && yt.refs.bar.children[4] === yt.refs.remix,
    'YouTube Shorts button must sit right after Share and before Remix');

  // 2. Instagram Reels (15-level nested <video>, 5-level nested icons, Turkish labels ONLY on <svg aria-label>!):
  const ig = await runCase(
    { hostname: 'www.instagram.com', origin: 'https://www.instagram.com', pathname: '/reels/CxReel999/', search: '', href: 'https://www.instagram.com/reels/CxReel999/' },
    (body) => {
      const main = new El('main', { rect: { left: 0, top: 0, width: 1440, height: 900 } });
      const reelWrap = new El('div', { rect: { left: 420, top: 40, width: 520, height: 740 }, cs: { display: 'flex', flexDirection: 'row', visibility: 'visible', opacity: '1' } });
      // Simulate Instagram's real 15-level StyleX wrapper chain around <video>
      const vidBox = new El('div', { rect: { left: 420, top: 40, width: 410, height: 740 } });
      let cur = vidBox;
      for (let d = 0; d < 14; d++) {
        const w = new El('div', { rect: { left: 420, top: 40, width: 410, height: 740 } });
        cur.appendChild(w);
        cur = w;
      }
      const vid = new El('video', { rect: { left: 420, top: 40, width: 410, height: 740 } });
      cur.appendChild(vid);
      const col = new El('div', { rect: { left: 848, top: 320, width: 56, height: 340 }, cs: { display: 'flex', flexDirection: 'column', visibility: 'visible', opacity: '1' } });
      const mkAction = (lbl, y) => {
        const slot = new El('div', { rect: { left: 852, top: y, width: 44, height: 54 } });
        const w1 = new El('div', { rect: { left: 854, top: y, width: 40, height: 40 } });
        const w2 = new El('div', { rect: { left: 854, top: y, width: 40, height: 40 } });
        const w3 = new El('div', { rect: { left: 854, top: y, width: 40, height: 40 } });
        // Note: aria-label ONLY on <svg>, NOT on div[role="button"] (real Instagram Reels DOM!)
        const b = new El('div', { attrs: { role: 'button' }, rect: { left: 856, top: y, width: 36, height: 36 } });
        b.appendChild(new El('svg', { attrs: { 'aria-label': lbl }, rect: { left: 862, top: y + 6, width: 24, height: 24 } }));
        w3.appendChild(b); w2.appendChild(w3); w1.appendChild(w2); slot.appendChild(w1);
        return slot;
      };
      const sLike = mkAction('Beğen', 330);
      const sComment = mkAction('Yorum Yap', 400);
      const sShare = mkAction('Paylaş', 470);
      const sSave = mkAction('Kaydet', 540);
      col.appendChild(sLike); col.appendChild(sComment); col.appendChild(sShare); col.appendChild(sSave);
      reelWrap.appendChild(vidBox); reelWrap.appendChild(col);
      main.appendChild(reelWrap); body.appendChild(main);
      return { col, sShare, sSave, vidBox };
    }
  );
  const igReelBtn = ig.refs.col.querySelector('.hi-ig-reel');
  assert(igReelBtn, 'Instagram Reels button did not mount in right-side Like/Comment/Share column (15-level deep DOM)');
  assert(ig.refs.col.children[2] === ig.refs.sShare && ig.refs.col.children[3] === igReelBtn && ig.refs.col.children[4] === ig.refs.sSave,
    'Instagram Reels button must sit right after Paylaş and before Kaydet');
  assert(!ig.refs.vidBox.querySelector('.hi-media-btn'), 'Fallback overlay must NOT appear when Reels rail is mounted');

  // 2b. Instagram Reels Pass 2 pure geometric fallback (unlabeled SVGs / any locale):
  const igGeo = await runCase(
    { hostname: 'www.instagram.com', origin: 'https://www.instagram.com', pathname: '/reels/GeoReel01/', search: '', href: 'https://www.instagram.com/reels/GeoReel01/' },
    (body) => {
      const main = new El('main', { rect: { left: 0, top: 0, width: 1440, height: 900 } });
      const wrap = new El('div', { rect: { left: 400, top: 40, width: 520, height: 740 } });
      const vBox = new El('div', { rect: { left: 400, top: 40, width: 410, height: 740 } });
      vBox.appendChild(new El('video', { rect: { left: 400, top: 40, width: 410, height: 740 } }));
      const col = new El('div', { rect: { left: 830, top: 340, width: 52, height: 320 }, cs: { display: 'flex', flexDirection: 'column', visibility: 'visible', opacity: '1' } });
      for (const y of [350, 420, 490, 560]) {
        const slot = new El('div', { rect: { left: 834, top: y, width: 44, height: 50 } });
        const b = new El('div', { attrs: { role: 'button' }, rect: { left: 836, top: y, width: 38, height: 38 } });
        b.appendChild(new El('svg', { rect: { left: 842, top: y + 6, width: 24, height: 24 } }));
        slot.appendChild(b); col.appendChild(slot);
      }
      wrap.appendChild(vBox); wrap.appendChild(col); main.appendChild(wrap); body.appendChild(main);
      return { col, vBox };
    }
  );
  assert(igGeo.refs.col.querySelector('.hi-ig-reel'), 'Instagram Reels geometric fallback failed to mount in unlabeled right column');
  assert(!igGeo.refs.vBox.querySelector('.hi-media-btn'), 'Fallback overlay must NOT appear on geometric Reels match');

  // 3. TikTok For You HOMEPAGE ('/') with 14-level nested xgplayer <video> AND <button> holding BOTH icon + count!
  const tt = await runCase(
    { hostname: 'www.tiktok.com', origin: 'https://www.tiktok.com', pathname: '/', search: '', href: 'https://www.tiktok.com/' },
    (body) => {
      const main = new El('main', { rect: { left: 0, top: 0, width: 1440, height: 900 } });
      const item = new El('article', { attrs: { 'data-e2e': 'recommend-list-item-container' }, rect: { left: 380, top: 20, width: 540, height: 760 } });
      const vOuter = new El('div', { rect: { left: 380, top: 20, width: 420, height: 760 } });
      let cur = vOuter;
      for (let d = 0; d < 13; d++) {
        const w = new El('div', { rect: { left: 380, top: 20, width: 420, height: 760 } });
        cur.appendChild(w); cur = w;
      }
      const vid = new El('video', { rect: { left: 380, top: 20, width: 420, height: 760 } });
      cur.appendChild(vid);
      const rail = new El('section', { rect: { left: 820, top: 260, width: 68, height: 380 }, cs: { display: 'flex', flexDirection: 'column', visibility: 'visible', opacity: '1' } });
      const mkTt = (iconE2e, countE2e, y) => {
        // Real TikTok <button> contains BOTH *-icon AND strong[data-e2e="*-count"] — must NEVER nest our button inside <button>!
        const b = new El('button', { rect: { left: 828, top: y, width: 48, height: 70 }, cs: { display: 'flex', flexDirection: 'column', visibility: 'visible', opacity: '1' } });
        b.appendChild(new El('span', { attrs: { 'data-e2e': iconE2e }, rect: { left: 828, top: y, width: 48, height: 48 } }));
        b.appendChild(new El('strong', { attrs: { 'data-e2e': countE2e }, rect: { left: 828, top: y + 50, width: 48, height: 16 } }));
        return b;
      };
      const bLike = mkTt('like-icon', 'like-count', 270);
      const bComment = mkTt('comment-icon', 'comment-count', 350);
      const bFav = mkTt('undefined-icon', 'undefined-count', 430);
      const bShare = mkTt('share-icon', 'share-count', 510);
      rail.appendChild(bLike); rail.appendChild(bComment); rail.appendChild(bFav); rail.appendChild(bShare);
      item.appendChild(vOuter); item.appendChild(rail);
      main.appendChild(item); body.appendChild(main);
      return { rail, bShare, vOuter };
    }
  );
  const ttBtn = tt.refs.rail.querySelector('.hi-tt-rail');
  assert(ttBtn, 'TikTok For You button did not mount in right-side Like/Comment/Share rail');
  assert(ttBtn.parentElement === tt.refs.rail, 'TikTok button MUST be direct child of <section> rail, NOT nested inside <button>!');
  assert(tt.refs.rail.children[3] === tt.refs.bShare && tt.refs.rail.children[4] === ttBtn,
    'TikTok button must sit right after Share in action rail');
  assert(!tt.refs.vOuter.querySelector('.hi-media-btn'), 'Fallback overlay must NOT appear when TikTok rail is mounted');

  // 4. TikTok Split-Pane /video/<id> browse modal horizontal bar (also icon+count inside same <button>!):
  const ttBrowse = await runCase(
    { hostname: 'www.tiktok.com', origin: 'https://www.tiktok.com', pathname: '/@creator/video/7400000000000000002', search: '', href: 'https://www.tiktok.com/@creator/video/7400000000000000002' },
    (body) => {
      const wrap = new El('div', { rect: { left: 0, top: 0, width: 1440, height: 900 } });
      const leftPane = new El('div', { rect: { left: 0, top: 0, width: 900, height: 900 } });
      leftPane.appendChild(new El('video', { rect: { left: 180, top: 40, width: 420, height: 800 } }));
      const rightPane = new El('div', { rect: { left: 900, top: 0, width: 540, height: 900 } });
      const hBar = new El('div', { rect: { left: 930, top: 260, width: 440, height: 48 }, cs: { display: 'flex', flexDirection: 'row', visibility: 'visible', opacity: '1' } });
      const mkH = (ic, ct, x) => {
        const b = new El('button', { rect: { left: x, top: 264, width: 70, height: 36 }, cs: { display: 'flex', flexDirection: 'row', visibility: 'visible', opacity: '1' } });
        b.appendChild(new El('span', { attrs: { 'data-e2e': ic }, rect: { left: x, top: 266, width: 32, height: 32 } }));
        b.appendChild(new El('strong', { attrs: { 'data-e2e': ct }, rect: { left: x + 36, top: 272, width: 28, height: 16 } }));
        return b;
      };
      const hLike = mkH('browse-like-icon', 'browse-like-count', 940);
      const hCom = mkH('browse-comment-icon', 'browse-comment-count', 1020);
      const hShare = mkH('browse-share-icon', 'browse-share-count', 1100);
      hBar.appendChild(hLike); hBar.appendChild(hCom); hBar.appendChild(hShare);
      rightPane.appendChild(hBar); wrap.appendChild(leftPane); wrap.appendChild(rightPane); body.appendChild(wrap);
      return { hBar, hShare, leftPane };
    }
  );
  const ttInlineBtn = ttBrowse.refs.hBar.querySelector('.hi-tt-inline');
  assert(ttInlineBtn && ttInlineBtn.parentElement === ttBrowse.refs.hBar, 'TikTok browse modal button must mount directly in horizontal bar');
  assert(ttBrowse.refs.hBar.children[2] === ttBrowse.refs.hShare && ttBrowse.refs.hBar.children[3] === ttInlineBtn,
    'TikTok browse modal button must sit right after browse-share-icon');
  assert(!ttBrowse.refs.leftPane.querySelector('.hi-media-btn'), 'Fallback overlay must NOT appear on TikTok browse modal');

  console.log('RAILS_OK');
})().catch((e) => { console.error(e); process.exit(1); });
"""
        proc4 = subprocess.run(
            ["node", "-e", rails_test],
            env=dict(os.environ, HI_CONTENT=content_path),
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            timeout=10,
        )
        self.assertEqual(proc4.returncode, 0, proc4.stderr.decode("utf-8", errors="replace"))
        self.assertIn("RAILS_OK", proc4.stdout.decode("utf-8"))

    def test_ffmpeg_portrait_odd_dim_gif_discord_and_fps_filters(self) -> None:
        if not shutil.which("ffmpeg"):
            self.skipTest("ffmpeg not installed on PATH")
        with tempfile.TemporaryDirectory(prefix="hi_ff_") as td:
            src = os.path.join(td, "in.mp4")
            gif = os.path.join(td, "out.gif")
            dc = os.path.join(td, "dc.mp4")
            fps = os.path.join(td, "fps.mp4")
            subprocess.run(
                [
                    "ffmpeg", "-y",
                    "-f", "lavfi", "-i", "testsrc2=size=361x641:rate=60:duration=2",
                    "-f", "lavfi", "-i", "sine=frequency=440:duration=2",
                    "-c:v", "libx264", "-pix_fmt", "yuv444p", "-c:a", "aac", src,
                ],
                check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=30,
            )
            vf_gif = "[0:v:0]fps=15,scale='min(480,iw)':'min(480,ih)':force_original_aspect_ratio=decrease:flags=lanczos,split[s0][s1];[s0]palettegen=max_colors=128:stats_mode=diff[p];[s1][p]paletteuse=dither=bayer:bayer_scale=4[out]"
            r1 = subprocess.run(
                ["ffmpeg", "-y", "-ss", "0.00", "-t", "1.50", "-i", src, "-filter_complex", vf_gif, "-map", "[out]", "-loop", "0", "-threads", "2", gif],
                stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=30,
            )
            self.assertEqual(r1.returncode, 0, r1.stderr.decode("utf-8", errors="replace")[-300:])
            with open(gif, "rb") as fh:
                self.assertEqual(fh.read(6), b"GIF89a")

            vf_dc = "scale='min(640,iw)':'min(640,ih)':force_original_aspect_ratio=decrease,scale=trunc(iw/2)*2:trunc(ih/2)*2"
            r2 = subprocess.run(
                ["ffmpeg", "-y", "-i", src, "-map", "0:v:0", "-map", "0:a:0?", "-vf", vf_dc,
                 "-c:v", "libx264", "-preset", "veryfast", "-b:v", "500k", "-maxrate", "575k", "-bufsize", "1000k",
                 "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "96k", "-movflags", "+faststart", "-threads", "2", dc],
                stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=30,
            )
            self.assertEqual(r2.returncode, 0, r2.stderr.decode("utf-8", errors="replace")[-300:])
            self.assertGreater(os.path.getsize(dc), 1000)

            r3 = subprocess.run(
                ["ffmpeg", "-y", "-i", src, "-map", "0:v:0", "-map", "0:a:0?", "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2",
                 "-c:v", "libx264", "-preset", "veryfast", "-crf", "20", "-r", "45",
                 "-pix_fmt", "yuv420p", "-c:a", "copy", "-movflags", "+faststart", "-threads", "2", fps],
                stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=30,
            )
            self.assertEqual(r3.returncode, 0, r3.stderr.decode("utf-8", errors="replace")[-300:])
            self.assertGreater(os.path.getsize(fps), 1000)


class TestNativeExeHttpSecurityAndLifecycle(unittest.TestCase):
    proc: subprocess.Popen

    @classmethod
    def setUpClass(cls) -> None:
        # Stop any previously running test service cleanly (also exercises reversed arg order!)
        subprocess.run([EXE_PATH, "--port", str(PORT), "--stop"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=10)
        cls.start_t0 = time.perf_counter()
        # Exercise reversed flag order: --port <N> BEFORE --service
        cls.proc = subprocess.Popen(
            [EXE_PATH, "--port", str(PORT), "--service"],
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
        )
        deadline = time.time() + 6.0
        time.sleep(0.12)
        while time.time() < deadline:
            if cls.proc.poll() is not None:
                raise RuntimeError(f"HizliIndirici.exe exited early with code {cls.proc.returncode}")
            conn = http.client.HTTPConnection("127.0.0.1", PORT, timeout=0.35)
            try:
                conn.request("GET", "/api/health", headers={"X-App-Client": "hizli-indirici"})
                resp = conn.getresponse()
                resp.read()
                if resp.status == 200:
                    cls.startup_ms = (time.perf_counter() - cls.start_t0) * 1000.0
                    return
            except Exception:
                time.sleep(0.05)
            finally:
                conn.close()
        try:
            cls.proc.kill()
            cls.proc.wait(timeout=3)
        except Exception:
            pass
        raise RuntimeError("HizliIndirici.exe --port <N> --service failed to start")

    @classmethod
    def tearDownClass(cls) -> None:
        subprocess.run([EXE_PATH, "--port", str(PORT), "--stop"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=10)
        try:
            cls.proc.wait(timeout=5)
        except Exception:
            cls.proc.kill()
        # Clean isolated test temp dir after stopping
        local_app = _get_dotnet_local_appdata()
        if local_app:
            test_tmp = os.path.join(local_app, "HizliIndirici", f"tmp_{PORT}")
            if os.path.isdir(test_tmp):
                shutil.rmtree(test_tmp, ignore_errors=True)
            test_pid = os.path.join(local_app, "HizliIndirici", f"service_{PORT}.pid")
            if os.path.isfile(test_pid):
                try:
                    os.remove(test_pid)
                except OSError:
                    pass

    def _req(self, method: str, path: str, headers: dict[str, str], body: bytes = b"") -> tuple[int, dict, bytes]:
        conn = http.client.HTTPConnection("127.0.0.1", PORT, timeout=5)
        try:
            conn.request(method, path, body=body, headers=headers)
            resp = conn.getresponse()
            data = resp.read()
            hdrs = {k.lower(): v for k, v in resp.getheaders()}
            return resp.status, hdrs, data
        finally:
            conn.close()

    def _raw_send(self, payload: bytes) -> bytes:
        s = socket.create_connection(("127.0.0.1", PORT), timeout=5)
        try:
            s.sendall(payload)
            s.settimeout(3.0)
            chunks = []
            while True:
                try:
                    data = s.recv(4096)
                except socket.timeout:
                    break
                if not data:
                    break
                chunks.append(data)
            return b"".join(chunks)
        finally:
            s.close()

    def test_startup_fast_health_privacy_and_port_isolation(self) -> None:
        self.assertLess(self.startup_ms, 2500.0, f"Slow startup: {self.startup_ms:.1f}ms")

        # Isolated PID file for custom port
        local_app = _get_dotnet_local_appdata()
        if local_app:
            iso_pid = os.path.join(local_app, "HizliIndirici", f"service_{PORT}.pid")
            self.assertTrue(os.path.isfile(iso_pid), f"Custom port must write isolated service_{PORT}.pid at {iso_pid}")
            with open(iso_pid, encoding="utf-8") as fh:
                self.assertEqual(int(fh.read().strip()), self.proc.pid)

        # --port <N> --status must exit 0 while running
        st = subprocess.run([EXE_PATH, "--port", str(PORT), "--status"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=5)
        self.assertEqual(st.returncode, 0)

        # Missing client header rejected
        code, _, _ = self._req("GET", "/api/health", {"Host": f"127.0.0.1:{PORT}"})
        self.assertEqual(code, 403)

        # DNS rebinding Host rejected
        code, _, _ = self._req("GET", "/api/health", {"Host": "evil.attacker.com", "X-App-Client": "hizli-indirici"})
        self.assertEqual(code, 403)

        # Valid health check
        code, hdrs, data = self._req("GET", "/api/health", {"Host": f"127.0.0.1:{PORT}", "X-App-Client": "hizli-indirici"})
        self.assertEqual(code, 200)
        self.assertEqual(hdrs.get("x-content-type-options"), "nosniff")
        self.assertEqual(hdrs.get("keep-alive"), "timeout=20")
        payload = json.loads(data.decode("utf-8"))
        self.assertTrue(payload["ok"])
        self.assertEqual(payload["app_version"], EXPECTED_VERSION)
        self.assertIsInstance(payload.get("extension_ever_connected"), bool)
        self.assertNotIn("last_save_dir", payload)
        if shutil.which("ffmpeg") or os.path.isfile(os.path.join(os.environ.get("LOCALAPPDATA", ""), "HizliIndirici", "bin", "ffmpeg.exe")):
            self.assertTrue(payload["ffmpeg"])
        else:
            self.assertIsInstance(payload["ffmpeg"], bool)
        self.assertTrue(payload["node"])

    def test_exclusive_port_blocks_double_bind(self) -> None:
        s = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        try:
            s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            with self.assertRaises(OSError):
                s.bind(("127.0.0.1", PORT))
        finally:
            s.close()

    def test_evil_and_rogue_extension_origins_blocked(self) -> None:
        for bad in ("https://evil.com", ROGUE_EXT_ORIGIN, "moz-extension://evil", "moz-extension://12345"):
            for method, path in [
                ("GET", "/api/health"),
                ("GET", "/api/jobs"),
                ("OPTIONS", "/api/download"),
                ("POST", "/api/download"),
            ]:
                code, _, _ = self._req(
                    method,
                    path,
                    {"Host": f"127.0.0.1:{PORT}", "Origin": bad, "X-App-Client": "hizli-indirici"},
                    body=b"{}" if method == "POST" else b"",
                )
                self.assertEqual(code, 403, f"{method} {path} must reject {bad}")

    def test_shutdown_blocks_browser_origin(self) -> None:
        code, _, _ = self._req(
            "POST",
            "/api/shutdown",
            {"Host": f"127.0.0.1:{PORT}", "Origin": ALLOWED_ORIGIN, "X-App-Client": "hizli-indirici", "Content-Type": "application/json"},
            body=b"{}",
        )
        self.assertEqual(code, 403)

    def test_allowed_extension_cors_and_jobs(self) -> None:
        code, hdrs, _ = self._req(
            "OPTIONS",
            "/api/download",
            {"Host": f"127.0.0.1:{PORT}", "Origin": ALLOWED_ORIGIN},
        )
        self.assertEqual(code, 204)
        self.assertEqual(hdrs.get("access-control-allow-origin"), ALLOWED_ORIGIN)

        code, _, data = self._req(
            "GET",
            "/api/jobs",
            {"Host": f"127.0.0.1:{PORT}", "Origin": ALLOWED_ORIGIN, "X-App-Client": "hizli-indirici"},
        )
        self.assertEqual(code, 200)
        self.assertTrue(json.loads(data.decode("utf-8"))["ok"])

        moz_origin = "moz-extension://12345678-1234-4123-8123-123456789abc"
        code, hdrs, _ = self._req(
            "OPTIONS",
            "/api/download",
            {"Host": f"127.0.0.1:{PORT}", "Origin": moz_origin},
        )
        self.assertEqual(code, 204)
        self.assertEqual(hdrs.get("access-control-allow-origin"), moz_origin)
        code, _, data = self._req(
            "GET",
            "/api/jobs",
            {"Host": f"127.0.0.1:{PORT}", "Origin": moz_origin, "X-App-Client": "hizli-indirici"},
        )
        self.assertEqual(code, 200)
        self.assertTrue(json.loads(data.decode("utf-8"))["ok"])
        code, _, _ = self._req(
            "POST",
            "/api/ping",
            {"Host": f"127.0.0.1:{PORT}", "Origin": moz_origin, "X-App-Client": "hizli-indirici"},
            body=b"{}",
        )
        self.assertEqual(code, 200)
        code, _, _ = self._req(
            "POST",
            "/api/shutdown",
            {"Host": f"127.0.0.1:{PORT}", "Origin": moz_origin, "X-App-Client": "hizli-indirici"},
            body=b"{}",
        )
        self.assertEqual(code, 403)

        # /api/ping rejects missing/evil Origin, accepts ALLOWED_ORIGIN and marks extension_connected=True
        code, _, _ = self._req(
            "POST",
            "/api/ping",
            {"Host": f"127.0.0.1:{PORT}", "X-App-Client": "hizli-indirici", "Content-Type": "application/json"},
            body=b"{}",
        )
        self.assertEqual(code, 403)

        code, _, _ = self._req(
            "POST",
            "/api/ping",
            {"Host": f"127.0.0.1:{PORT}", "Origin": ROGUE_EXT_ORIGIN, "X-App-Client": "hizli-indirici", "Content-Type": "application/json"},
            body=b"{}",
        )
        self.assertEqual(code, 403)

        code, _, data = self._req(
            "POST",
            "/api/ping",
            {"Host": f"127.0.0.1:{PORT}", "Origin": ALLOWED_ORIGIN, "X-App-Client": "hizli-indirici", "Content-Type": "application/json"},
            body=b"{}",
        )
        self.assertEqual(code, 200)
        self.assertTrue(json.loads(data.decode("utf-8"))["ok"])

        code, _, hdata = self._req(
            "GET",
            "/api/health",
            {"Host": f"127.0.0.1:{PORT}", "X-App-Client": "hizli-indirici"},
        )
        self.assertEqual(code, 200)
        hp = json.loads(hdata.decode("utf-8"))
        self.assertTrue(hp["extension_connected"])
        self.assertTrue(hp["extension_ever_connected"])
        self.assertGreater(hp["extension_last_seen"], 0)
        self.assertGreater(hp["extension_last_ping"], 0)

        # /api/jobs/{id}/cancel rejects rogue origins, missing ID -> 404, valid nonexistent -> 200 cancelled=False
        code, _, _ = self._req(
            "POST",
            "/api/jobs/nonexistent/cancel",
            {"Host": f"127.0.0.1:{PORT}", "Origin": ROGUE_EXT_ORIGIN, "X-App-Client": "hizli-indirici", "Content-Type": "application/json"},
            body=b"{}",
        )
        self.assertEqual(code, 403)

        code, _, _ = self._req(
            "POST",
            "/api/jobs//cancel",
            {"Host": f"127.0.0.1:{PORT}", "Origin": ALLOWED_ORIGIN, "X-App-Client": "hizli-indirici", "Content-Type": "application/json"},
            body=b"{}",
        )
        self.assertEqual(code, 404)

        code, _, kdata = self._req(
            "POST",
            "/api/jobs/nonexistent/cancel",
            {"Host": f"127.0.0.1:{PORT}", "Origin": ALLOWED_ORIGIN, "X-App-Client": "hizli-indirici", "Content-Type": "application/json"},
            body=b"{}",
        )
        self.assertEqual(code, 200)
        kp = json.loads(kdata.decode("utf-8"))
        self.assertTrue(kp["ok"])
        self.assertFalse(kp["cancelled"])
        self.assertEqual(kp["jobs"], [])

        # /api/jobs/clear clears finished jobs and rejects rogue origins
        code, _, _ = self._req(
            "POST",
            "/api/jobs/clear",
            {"Host": f"127.0.0.1:{PORT}", "Origin": ROGUE_EXT_ORIGIN, "X-App-Client": "hizli-indirici", "Content-Type": "application/json"},
            body=b"{}",
        )
        self.assertEqual(code, 403)

        code, _, cdata = self._req(
            "POST",
            "/api/jobs/clear",
            {"Host": f"127.0.0.1:{PORT}", "Origin": ALLOWED_ORIGIN, "X-App-Client": "hizli-indirici", "Content-Type": "application/json"},
            body=b"{}",
        )
        self.assertEqual(code, 200)
        cp = json.loads(cdata.decode("utf-8"))
        self.assertTrue(cp["ok"])
        self.assertEqual(cp["removed"], 0)
        self.assertEqual(cp["jobs"], [])

    def test_file_token_sec_fetch_and_url_validation(self) -> None:
        code, _, _ = self._req(
            "GET",
            "/api/jobs",
            {"Host": f"127.0.0.1:{PORT}", "Sec-Fetch-Site": "cross-site", "X-App-Client": "hizli-indirici"},
        )
        self.assertEqual(code, 403)

        code, _, _ = self._req("GET", "/api/file/nonexistent", {"Host": f"127.0.0.1:{PORT}"})
        self.assertEqual(code, 403)
        code, _, _ = self._req("GET", "/api/file/nonexistent?t=wrong", {"Host": f"127.0.0.1:{PORT}"})
        self.assertEqual(code, 403)

        ext_hdrs = {
            "Host": f"127.0.0.1:{PORT}",
            "Origin": ALLOWED_ORIGIN,
            "X-App-Client": "hizli-indirici",
            "Content-Type": "application/json",
        }
        # netflix.com / invalid scheme / bad subdomain / userinfo / bare @ / control chars rejected
        for bad_url in (
            "https://www.netflix.com/watch/1",
            "file:///C:/Windows/win.ini",
            "https://youtube.com.evil.com/v",
            "https://reddit.com.evil.com/r/test/comments/1",
            "https://127.0.0.1.nip.io/video.mp4",
            "https://user:pass@youtube.com/watch?v=123",
            "https://@youtube.com/watch?v=123",
            "https://youtube.com/watch?v=123\r\nX-Injected: 1",
        ):
            code, _, _ = self._req("POST", "/api/download", ext_hdrs, body=json.dumps({"url": bad_url, "format": "mp3"}).encode("utf-8"))
            self.assertEqual(code, 400, f"Must reject {bad_url!r}")

        code, _, _ = self._req("POST", "/api/download", ext_hdrs, body=json.dumps({"url": "https://youtu.be/jNQXAC9IVRw", "format": "exe"}).encode("utf-8"))
        self.assertEqual(code, 400)

        # Invalid save_mode rejected with 400 (must never silently trigger SaveFileDialog)
        code, _, _ = self._req("POST", "/api/download", ext_hdrs, body=json.dumps({"url": "https://youtu.be/jNQXAC9IVRw", "format": "mp3", "save_mode": "invalid_mode"}).encode("utf-8"))
        self.assertEqual(code, 400)

        # Missing job ID segment in /api/jobs/retry-with-cookies must return clean 404 (not crash/drop socket!)
        code, _, data = self._req("POST", "/api/jobs/retry-with-cookies", ext_hdrs, body=b'{"cookies":[]}')
        self.assertEqual(code, 404)
        self.assertFalse(json.loads(data.decode("utf-8"))["ok"])

    def test_http_parser_hardening_smuggling_and_32kb_boundary(self) -> None:
        ext_hdrs = {
            "Host": f"127.0.0.1:{PORT}",
            "Origin": ALLOWED_ORIGIN,
            "X-App-Client": "hizli-indirici",
            "Content-Type": "application/json",
        }
        # Malformed JSON
        code, hdrs, _ = self._req("POST", "/api/download", ext_hdrs, body=b"{broken")
        self.assertEqual(code, 400)
        self.assertEqual(hdrs.get("connection"), "close")

        # Invalid UTF-8
        code, hdrs, _ = self._req("POST", "/api/download", ext_hdrs, body=b"\xff\xfe\xfd")
        self.assertEqual(code, 400)
        self.assertEqual(hdrs.get("connection"), "close")

        # Oversized Content-Length > 2MB MUST close connection (no keep-alive desync!)
        code, hdrs, _ = self._req("POST", "/api/download", {**ext_hdrs, "Content-Length": str(3 * 1024 * 1024)}, body=b"abc")
        self.assertEqual(code, 400)
        self.assertEqual(hdrs.get("connection"), "close")

        # JSON array body rejected
        code, _, _ = self._req("POST", "/api/download", ext_hdrs, body=b"[1,2,3]")
        self.assertEqual(code, 400)

        # Transfer-Encoding: chunked rejected with 400 + close
        raw_te = (
            f"POST /api/download HTTP/1.1\r\n"
            f"Host: 127.0.0.1:{PORT}\r\n"
            f"X-App-Client: hizli-indirici\r\n"
            f"Transfer-Encoding: chunked\r\n\r\n0\r\n\r\n"
        ).encode("ascii")
        resp_te = self._raw_send(raw_te)
        self.assertIn(b"400 Bad Request", resp_te)
        self.assertIn(b"Connection: close", resp_te)

        # Duplicate Host header rejected with 400 + close
        raw_dup_host = (
            f"GET /api/health HTTP/1.1\r\n"
            f"Host: 127.0.0.1:{PORT}\r\n"
            f"Host: evil.com\r\n"
            f"X-App-Client: hizli-indirici\r\n\r\n"
        ).encode("ascii")
        resp_dup = self._raw_send(raw_dup_host)
        self.assertIn(b"400 Bad Request", resp_dup)
        self.assertIn(b"Connection: close", resp_dup)

        # Signed Content-Length (+5) rejected
        raw_signed = (
            f"POST /api/download HTTP/1.1\r\n"
            f"Host: 127.0.0.1:{PORT}\r\n"
            f"X-App-Client: hizli-indirici\r\n"
            f"Content-Length: +2\r\n\r\n{{}}"
        ).encode("ascii")
        resp_signed = self._raw_send(raw_signed)
        self.assertIn(b"400 Bad Request", resp_signed)

        # OPTIONS with oversized Content-Length must be rejected with 400 (NOT 204!)
        raw_opt = (
            f"OPTIONS /api/download HTTP/1.1\r\n"
            f"Host: 127.0.0.1:{PORT}\r\n"
            f"Origin: {ALLOWED_ORIGIN}\r\n"
            f"Content-Length: 3000000\r\n\r\n"
        ).encode("ascii")
        resp_opt = self._raw_send(raw_opt)
        self.assertIn(b"400 Bad Request", resp_opt)

        # Exact 32,768-byte unterminated header ending in \r\n\r must NOT return 200 OK!
        prefix = f"GET /api/health HTTP/1.1\r\nHost: 127.0.0.1:{PORT}\r\nX-App-Client: hizli-indirici\r\nX-Pad: ".encode("ascii")
        pad_len = 32768 - len(prefix) - 3  # ends with \r\n\r (missing final \n -> 32768 bytes!)
        payload_32k = prefix + (b"A" * pad_len) + b"\r\n\r"
        self.assertEqual(len(payload_32k), 32768)
        resp_32k = self._raw_send(payload_32k)
        self.assertNotIn(b"200 OK", resp_32k, "Unterminated 32768-byte header must never succeed!")

        # Strict HTTP request-line validation & RFC 9112 HTTP/1.0 default Connection: close
        for bad_req in (
            f"GET /api/health\r\nHost: 127.0.0.1:{PORT}\r\nX-App-Client: hizli-indirici\r\n\r\n".encode("ascii"),
            f"GET /api/health HTTP/9.9\r\nHost: 127.0.0.1:{PORT}\r\nX-App-Client: hizli-indirici\r\n\r\n".encode("ascii"),
            f"GET /api/health HTTP/1.1 EXTRA\r\nHost: 127.0.0.1:{PORT}\r\nX-App-Client: hizli-indirici\r\n\r\n".encode("ascii"),
        ):
            r = self._raw_send(bad_req)
            self.assertIn(b"400 Bad Request", r)
            self.assertIn(b"Connection: close", r)

        resp_10 = self._raw_send(f"GET /api/health HTTP/1.0\r\nHost: 127.0.0.1:{PORT}\r\nX-App-Client: hizli-indirici\r\n\r\n".encode("ascii"))
        self.assertIn(b"200 OK", resp_10)
        self.assertIn(b"Connection: close", resp_10)

    def test_concurrency_burst_and_idle_ram(self) -> None:
        def worker(i: int) -> int:
            path = "/api/health" if i % 2 == 0 else "/api/jobs"
            code, _, _ = self._req("GET", path, {"Host": f"127.0.0.1:{PORT}", "X-App-Client": "hizli-indirici"})
            return code

        t0 = time.perf_counter()
        with concurrent.futures.ThreadPoolExecutor(max_workers=16) as pool:
            codes = list(pool.map(worker, range(100)))
        elapsed_ms = (time.perf_counter() - t0) * 1000.0
        self.assertEqual(codes.count(200), 100, f"Non-200 codes in burst: {set(codes)}")

        # Measure native EXE idle RAM via Windows PowerShell
        ps = subprocess.run(
            ["powershell", "-NoProfile", "-Command", f"(Get-Process -Id {self.proc.pid}).PrivateMemorySize64"],
            stdout=subprocess.PIPE,
            stderr=subprocess.DEVNULL,
            timeout=5,
        )
        priv_mb = int(ps.stdout.decode().strip()) / (1024.0 * 1024.0)
        print(f"\n[METRIC] HizliIndirici.exe v{EXPECTED_VERSION} startup={self.startup_ms:.1f}ms, 100-req-burst={elapsed_ms:.0f}ms, idle_private_ram={priv_mb:.1f}MB")
        self.assertLess(priv_mb, 80.0, f"Unexpectedly high idle RAM: {priv_mb:.1f} MB")

    def test_blerp_media_blob_mp3_mp4_gif_end_to_end(self) -> None:
        ffmpeg = shutil.which("ffmpeg")
        if not ffmpeg:
            self.skipTest("ffmpeg not found on PATH")

        ext_hdrs = {
            "Host": f"127.0.0.1:{PORT}",
            "Origin": ALLOWED_ORIGIN,
            "X-App-Client": "hizli-indirici",
        }

        with tempfile.TemporaryDirectory(prefix="hi_blerp_e2e_") as td:
            mp3_src = os.path.join(td, "sample.mp3")
            webp_src = os.path.join(td, "anim.webp")
            subprocess.run(
                [ffmpeg, "-y", "-f", "lavfi", "-i", "sine=frequency=440:duration=2.0", "-c:a", "libmp3lame", mp3_src],
                check=True,
                stdout=subprocess.DEVNULL,
                stderr=subprocess.DEVNULL,
            )
            subprocess.run(
                [ffmpeg, "-y", "-f", "lavfi", "-i", "testsrc=size=240x240:rate=10:duration=1.0", "-loop", "0", webp_src],
                check=True,
                stdout=subprocess.DEVNULL,
                stderr=subprocess.DEVNULL,
            )
            with open(mp3_src, "rb") as fh:
                mp3_bytes = fh.read()
            with open(webp_src, "rb") as fh:
                webp_bytes = fh.read()

            # Rogue origin must be rejected on /api/media-blob
            bad_code, _, _ = self._req(
                "POST",
                "/api/media-blob",
                {"Host": f"127.0.0.1:{PORT}", "Origin": ROGUE_EXT_ORIGIN, "X-App-Client": "hizli-indirici", "Content-Type": "audio/mpeg"},
                body=mp3_bytes,
            )
            self.assertEqual(bad_code, 403)

            def upload_blob(data: bytes, ct: str) -> str:
                c, _, b = self._req("POST", "/api/media-blob", {**ext_hdrs, "Content-Type": ct}, body=data)
                self.assertEqual(c, 200, b.decode("utf-8", errors="replace"))
                d = json.loads(b.decode("utf-8"))
                self.assertTrue(d.get("ok") and d.get("id"))
                return d["id"]

            cases = [
                ("mp3", None, None, b"ID3"),
                ("720p", 30, webp_bytes, b"ftyp"),
                ("gif", None, webp_bytes, b"GIF8"),
            ]
            for fmt, fps, vis_data, magic in cases:
                a_id = upload_blob(mp3_bytes, "audio/mpeg")
                v_id = upload_blob(vis_data, "image/webp") if vis_data else ""
                payload = {
                    "url": "https://cdn.blerp.com/mp3/bf1cfdb0-fda7-11f1-a7ff-fbe2d945eaa1",
                    "page_url": "https://blerp.com/soundbites/6b29d38562207dd03d794f91",
                    "audio_blob_id": a_id,
                    "image_blob_id": v_id,
                    "format": fmt,
                    "fps": fps,
                    "title": f"blerp_test_{fmt}",
                    "save_mode": "ask_browser",
                    "audio_bitrate": "320",
                }
                c, _, b = self._req("POST", "/api/download", {**ext_hdrs, "Content-Type": "application/json"}, body=json.dumps(payload).encode("utf-8"))
                self.assertEqual(c, 200, f"{fmt} start failed: {b}")
                job = json.loads(b.decode("utf-8"))["job"]
                jid = job["id"]

                deadline = time.time() + 15.0
                final_job = None
                while time.time() < deadline:
                    jc, _, jb = self._req("GET", "/api/jobs", ext_hdrs)
                    self.assertEqual(jc, 200)
                    jobs = json.loads(jb.decode("utf-8")).get("jobs", [])
                    cur = next((j for j in jobs if j["id"] == jid), None)
                    if cur and cur["status"] in ("ready", "completed", "error"):
                        final_job = cur
                        break
                    time.sleep(0.15)

                self.assertIsNotNone(final_job, f"Blerp {fmt} job timed out (hung in processing!)")
                self.assertEqual(final_job["status"], "ready", f"Blerp {fmt} failed: {final_job.get('error')}")
                tok = final_job["download_token"]
                fc, _, fb = self._req("GET", f"/api/file/{jid}?t={tok}", {"Host": f"127.0.0.1:{PORT}", "Sec-Fetch-Site": "none"})
                self.assertEqual(fc, 200)
                self.assertGreater(len(fb), 500, f"Blerp {fmt} output too small")
                self.assertIn(magic, fb[:16], f"Blerp {fmt} missing expected magic {magic!r}")


if __name__ == "__main__":
    unittest.main(verbosity=2)
