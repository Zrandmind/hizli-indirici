from __future__ import annotations

import http.client
import json
import os
import shutil
import socket
import subprocess
import time
import unittest

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
EXE_PATH = os.path.join(ROOT, "HizliIndirici.exe")
EXT_DIR = os.path.join(ROOT, "extension")
ALLOWED_ORIGIN = "chrome-extension://oegdipinjjlamaaefnaiinbdbdiiieoo"
STRESS_PORT = 17898


class TestLiveSecurityAndStressRegressions(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        cls.proc = subprocess.Popen(
            [EXE_PATH, "--port", str(STRESS_PORT), "--service"],
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
        )
        deadline = time.time() + 6.0
        time.sleep(0.12)
        while time.time() < deadline:
            conn = http.client.HTTPConnection("127.0.0.1", STRESS_PORT, timeout=0.35)
            try:
                conn.request("GET", "/api/health", headers={"X-App-Client": "hizli-indirici"})
                resp = conn.getresponse()
                resp.read()
                if resp.status == 200:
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
        raise RuntimeError("Stress test service failed to start")

    @classmethod
    def tearDownClass(cls) -> None:
        subprocess.run(
            [EXE_PATH, "--port", str(STRESS_PORT), "--stop"],
            stdout=subprocess.DEVNULL,
            stderr=subprocess.DEVNULL,
            timeout=10,
        )
        try:
            cls.proc.wait(timeout=5)
        except Exception:
            cls.proc.kill()
        local_app = os.environ.get("LOCALAPPDATA", "")
        if local_app:
            tmp_dir = os.path.join(local_app, "HizliIndirici", f"tmp_{STRESS_PORT}")
            if os.path.isdir(tmp_dir):
                shutil.rmtree(tmp_dir, ignore_errors=True)

    def _raw_exchange(self, payload: bytes, timeout: float = 2.0) -> bytes:
        with socket.create_connection(("127.0.0.1", STRESS_PORT), timeout=timeout) as s:
            s.settimeout(timeout)
            s.sendall(payload)
            chunks = []
            try:
                while True:
                    chunk = s.recv(4096)
                    if not chunk:
                        break
                    chunks.append(chunk)
            except socket.timeout:
                pass
            return b"".join(chunks)

    def test_options_unread_body_closes_keepalive(self) -> None:
        raw = (
            f"OPTIONS /api/download HTTP/1.1\r\n"
            f"Host: 127.0.0.1:{STRESS_PORT}\r\n"
            f"Origin: {ALLOWED_ORIGIN}\r\n"
            f"Content-Length: 20\r\n"
            f"Connection: keep-alive\r\n\r\n"
            f"01234567890123456789"
            f"GET /api/health HTTP/1.1\r\n"
            f"Host: 127.0.0.1:{STRESS_PORT}\r\n"
            f"X-App-Client: hizli-indirici\r\n\r\n"
        ).encode("ascii")
        resp = self._raw_exchange(raw)
        self.assertTrue(resp.startswith(b"HTTP/1.1 204 No Content"))
        self.assertIn(b"Connection: close", resp)
        self.assertEqual(resp.count(b"HTTP/1.1 "), 1)

    def test_malformed_percent_query_returns_400(self) -> None:
        conn = http.client.HTTPConnection("127.0.0.1", STRESS_PORT, timeout=3)
        try:
            conn.request("GET", "/api/health?foo=%ZZ", headers={"X-App-Client": "hizli-indirici"})
            resp = conn.getresponse()
            resp.read()
            self.assertEqual(resp.status, 400)
        finally:
            conn.close()

    def test_preauth_large_media_blob_rejected_immediately(self) -> None:
        t0 = time.perf_counter()
        raw = (
            f"POST /api/media-blob HTTP/1.1\r\n"
            f"Host: 127.0.0.1:{STRESS_PORT}\r\n"
            f"Content-Length: 20000000\r\n\r\n"
            f"0123456789"
        ).encode("ascii")
        resp = self._raw_exchange(raw, timeout=2.0)
        elapsed = time.perf_counter() - t0
        self.assertTrue(resp.startswith(b"HTTP/1.1 403 Forbidden"))
        self.assertLess(elapsed, 1.5)

    def test_blob_cap_evicts_over_16_files(self) -> None:
        for i in range(20):
            conn = http.client.HTTPConnection("127.0.0.1", STRESS_PORT, timeout=5)
            try:
                conn.request(
                    "POST",
                    "/api/media-blob",
                    body=f"blob-{i}".encode("utf-8"),
                    headers={
                        "Host": f"127.0.0.1:{STRESS_PORT}",
                        "Origin": ALLOWED_ORIGIN,
                        "X-App-Client": "hizli-indirici",
                        "Content-Type": "application/octet-stream",
                    },
                )
                resp = conn.getresponse()
                resp.read()
                self.assertEqual(resp.status, 200)
            finally:
                conn.close()
        local_app = os.environ.get("LOCALAPPDATA", "")
        if local_app:
            blob_dir = os.path.join(local_app, "HizliIndirici", f"tmp_{STRESS_PORT}", "blobs")
            if os.path.isdir(blob_dir):
                self.assertLessEqual(len(os.listdir(blob_dir)), 16)

    def test_firefox_mv3_and_blerp_probe_runtime(self) -> None:
        js = r"""
const fs = require('fs');
const vm = require('vm');
const path = require('path');
const extDir = process.env.HI_EXT_DIR;

const listeners = { onBeforeSendHeaders: null, onMessage: null };
const chromeMock = {
  runtime: {
    getManifest: () => ({ version: '2.4.12' }),
    onInstalled: { addListener: () => {} },
    onStartup: { addListener: () => {} },
    onMessage: { addListener: (fn) => { listeners.onMessage = fn; } },
    getPlatformInfo: (cb) => cb && cb({}),
  },
  storage: {
    local: {
      get: async () => ({ browserDownloads: { job_j1: 77 } }),
      set: async () => {},
    },
  },
  tabs: {
    query: async () => [],
    onUpdated: { addListener: () => {} },
    onRemoved: { addListener: () => {} },
    sendMessage: async () => ({}),
  },
  webRequest: {
    onBeforeSendHeaders: {
      addListener: (fn, filter, extra) => {
        if (Array.isArray(extra) && extra.includes('extraHeaders')) {
          throw new TypeError('Invalid enumeration value "extraHeaders"');
        }
        listeners.onBeforeSendHeaders = extra;
      },
    },
    onHeadersReceived: { addListener: () => {} },
  },
  contextMenus: {
    removeAll: (cb) => cb && cb(),
    create: () => {},
    onClicked: { addListener: () => {} },
  },
  alarms: {
    create: async () => {},
    clear: async () => {},
    onAlarm: { addListener: () => {} },
  },
  notifications: { create: async () => {} },
  downloads: {
    show: () => Promise.reject(new Error('Download item not found')),
    onChanged: { addListener: () => {} },
  },
  action: {
    setBadgeText: async () => {},
    setBadgeBackgroundColor: async () => {},
  },
  cookies: { getAll: async () => [] },
};

const bgCtx = {
  chrome: chromeMock,
  console,
  URL,
  URLSearchParams,
  setTimeout,
  clearTimeout,
  setInterval,
  clearInterval,
  AbortController,
  TextEncoder,
  TextDecoder,
  fetch: async () => { throw new Error('offline'); },
  navigator: { userAgent: 'Firefox/135.0' },
};
bgCtx.globalThis = bgCtx;
vm.runInNewContext(fs.readFileSync(path.join(extDir, 'background.js'), 'utf8'), bgCtx);
if (!Array.isArray(listeners.onBeforeSendHeaders) || listeners.onBeforeSendHeaders[0] !== 'requestHeaders') {
  throw new Error('Firefox webRequest fallback failed');
}

let unhandled = null;
process.on('unhandledRejection', (e) => { unhandled = e; });

(async () => {
  const resp = await new Promise((resolve) => {
    listeners.onMessage({ action: 'revealJob', jobId: 'j1', preferBrowserDownload: true }, {}, resolve);
  });
  await new Promise((r) => setTimeout(r, 20));
  if (unhandled) throw new Error('Unhandled rejection: ' + unhandled);
  if (resp.ok !== false) throw new Error('Expected ok:false when downloads.show rejects and service offline');
  console.log('RUNTIME_OK');
})().catch((e) => {
  console.error(e);
  process.exit(1);
});
"""
        proc = subprocess.run(
            ["node", "-e", js],
            env=dict(os.environ, HI_EXT_DIR=EXT_DIR),
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            timeout=10,
        )
        self.assertEqual(proc.returncode, 0, proc.stderr.decode("utf-8", errors="replace"))
        self.assertIn("RUNTIME_OK", proc.stdout.decode("utf-8"))


if __name__ == "__main__":
    unittest.main()
