"""Compile native single-file HizliIndirici.exe with embedded extension.zip and ICO icon.

Uses Windows built-in .NET Framework 4.8 C# compiler (csc.exe) — zero external SDKs required!
Output: g:/toplu/antigravity/indirme/HizliIndirici.exe (~100 KB, zero Python required on target PCs).
"""

from __future__ import annotations

import json
import os
import re
import struct
import subprocess
import sys
import tempfile
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
NATIVE_DIR = os.path.join(ROOT, "native")
EXT_DIR = os.path.join(ROOT, "extension")
OUT_EXE = os.path.join(ROOT, "HizliIndirici.exe")
OUT_XPI = os.path.join(ROOT, "HizliIndirici-firefox.xpi")
CSC_PATH = r"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

EXT_FILES = [
    "manifest.json",
    "background.js",
    "content.js",
    "content.css",
    "yt_probe.js",
    "blerp_probe.js",
    "icons/icon-16.png",
    "icons/icon-48.png",
    "icons/icon-128.png",
    "popup/popup.html",
    "popup/popup.css",
    "popup/popup.js",
]

def get_cs_files() -> list[str]:
    return sorted(f for f in os.listdir(NATIVE_DIR) if f.endswith(".cs"))


def build_ico_from_pngs(png_paths: list[tuple[int, str]], ico_path: str) -> None:
    """Pack real PNG icons into a crisp multi-resolution Windows .ico file."""
    images: list[tuple[int, bytes]] = []
    for size, p in png_paths:
        with open(p, "rb") as fh:
            images.append((size, fh.read()))

    header = struct.pack("<HHH", 0, 1, len(images))
    entries = bytearray()
    offset = 6 + 16 * len(images)
    payload = bytearray()
    for size, data in images:
        dim = 0 if size >= 256 else size
        entries.extend(struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(data), offset))
        payload.extend(data)
        offset += len(data)

    with open(ico_path, "wb") as fh:
        fh.write(header + bytes(entries) + bytes(payload))


def _write_deterministic_zip_entry(zf: zipfile.ZipFile, full_path: str, arcname: str) -> None:
    zi = zipfile.ZipInfo(arcname, date_time=(2020, 1, 1, 0, 0, 0))
    zi.compress_type = zipfile.ZIP_DEFLATED
    with open(full_path, "rb") as fh:
        zf.writestr(zi, fh.read(), compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)


def build_extension_zip(zip_path: str) -> None:
    with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        for rel in EXT_FILES:
            full = os.path.join(EXT_DIR, rel)
            if not os.path.isfile(full):
                raise FileNotFoundError(f"Eksik eklenti dosyasi: {full}")
            _write_deterministic_zip_entry(zf, full, rel)


def build_firefox_extension_zip(zip_path: str) -> None:
    ff_manifest = os.path.join(EXT_DIR, "manifest.firefox.json")
    if not os.path.isfile(ff_manifest):
        raise FileNotFoundError(f"Eksik Firefox manifest dosyasi: {ff_manifest}")
    with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
        _write_deterministic_zip_entry(zf, ff_manifest, "manifest.json")
        for rel in EXT_FILES:
            if rel == "manifest.json":
                continue
            full = os.path.join(EXT_DIR, rel)
            if not os.path.isfile(full):
                raise FileNotFoundError(f"Eksik eklenti dosyasi: {full}")
            _write_deterministic_zip_entry(zf, full, rel)


def verify_version_sync() -> str:
    with open(os.path.join(EXT_DIR, "manifest.json"), encoding="utf-8") as fh:
        ext_manifest = json.load(fh)
    ext_ver = ext_manifest["version"]
    if not re.match(r"^\d+\.\d+\.\d+$", ext_ver):
        raise RuntimeError(f"Gecersiz surum bicimi (X.Y.Z bekleniyor): {ext_ver}")
    ff_manifest_path = os.path.join(EXT_DIR, "manifest.firefox.json")
    if not os.path.isfile(ff_manifest_path):
        raise FileNotFoundError(f"Eksik Firefox manifest dosyasi: {ff_manifest_path}")
    with open(ff_manifest_path, encoding="utf-8") as fh:
        ff_manifest = json.load(fh)
    ff_ver = ff_manifest["version"]
    if ff_ver != ext_ver:
        raise RuntimeError(f"Surum uyumsuzlugu! manifest.json={ext_ver}, manifest.firefox.json={ff_ver}.")
    for shared_key in ("manifest_version", "name", "description", "action", "permissions", "host_permissions", "content_scripts", "icons"):
        if ext_manifest.get(shared_key) != ff_manifest.get(shared_key):
            raise RuntimeError(f"Manifest uyumsuzlugu: '{shared_key}' manifest.json ve manifest.firefox.json arasinda farkli.")
    with open(os.path.join(NATIVE_DIR, "Models.cs"), encoding="utf-8") as fh:
        models_src = fh.read()
    expected = f'AppVersion = "{ext_ver}"'
    if expected not in models_src:
        raise RuntimeError(f"Surum uyumsuzlugu! manifest.json={ext_ver}, Models.cs icinde '{expected}' bulunamadi.")
    readme_path = os.path.join(ROOT, "README.md")
    if os.path.isfile(readme_path):
        with open(readme_path, encoding="utf-8") as fh:
            readme_src = fh.read()
        if re.search(r"\(`v\d+\.\d+\.\d+`\)", readme_src):
            expected_readme = f"(`v{ext_ver}`)"
            if expected_readme not in readme_src:
                raise RuntimeError(f"Surum uyumsuzlugu! README.md icinde '{expected_readme}' bulunamadi.")
    return ext_ver


APP_MANIFEST_XML = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0">
  <assemblyIdentity version="2.0.1.0" name="HizliIndirici.app" type="win32"/>
  <trustInfo xmlns="urn:schemas-microsoft-com:asm.v2">
    <security>
      <requestedPrivileges xmlns="urn:schemas-microsoft-com:asm.v3">
        <requestedExecutionLevel level="asInvoker" uiAccess="false"/>
      </requestedPrivileges>
    </security>
  </trustInfo>
  <compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1">
    <application>
      <supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}"/>
    </application>
  </compatibility>
  <application xmlns="urn:schemas-microsoft-com:asm.v3">
    <windowsSettings>
      <dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true/pm</dpiAware>
      <dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2, PerMonitor</dpiAwareness>
    </windowsSettings>
  </application>
  <dependency>
    <dependentAssembly>
      <assemblyIdentity type="win32" name="Microsoft.Windows.Common-Controls" version="6.0.0.0" processorArchitecture="*" publicKeyToken="6595b64144ccf1df" language="*"/>
    </dependentAssembly>
  </dependency>
</assembly>
"""


def is_matching_signed_xpi(xpi_path: str, expected_ver: str) -> bool:
    if not os.path.isfile(xpi_path):
        return False
    try:
        with zipfile.ZipFile(xpi_path, "r") as zf:
            names = set(zf.namelist())
            if "META-INF/mozilla.rsa" not in names or "manifest.json" not in names:
                return False
            m = json.loads(zf.read("manifest.json").decode("utf-8"))
            if m.get("version") != expected_ver:
                return False
            with open(os.path.join(EXT_DIR, "manifest.firefox.json"), encoding="utf-8") as fh:
                if m != json.load(fh):
                    return False
            for rel in EXT_FILES:
                if rel == "manifest.json":
                    continue
                if rel not in names:
                    return False
                with open(os.path.join(EXT_DIR, rel), "rb") as fh:
                    if zf.read(rel) != fh.read():
                        return False
            return True
    except Exception:
        return False


def main() -> int:
    if not os.path.isfile(CSC_PATH):
        raise FileNotFoundError(f".NET csc.exe bulunamadi: {CSC_PATH}")

    ver = verify_version_sync()
    with tempfile.TemporaryDirectory(prefix="hi_build_") as td:
        ext_zip = os.path.join(td, "extension.zip")
        ext_ff_zip = os.path.join(td, "extension-firefox.zip")
        app_ico = os.path.join(td, "app.ico")
        app_manifest = os.path.join(td, "app.manifest")
        with open(app_manifest, "w", encoding="utf-8") as mf:
            mf.write(APP_MANIFEST_XML.replace("2.0.1.0", f"{ver}.0"))
        asm_info = os.path.join(td, "AssemblyInfo.cs")
        with open(asm_info, "w", encoding="utf-8") as af:
            af.write(
                "using System.Reflection;\n"
                '[assembly: AssemblyTitle("Hizli Indirici")]\n'
                '[assembly: AssemblyDescription("Local media download service and installer for Chromium and Firefox browsers")]\n'
                '[assembly: AssemblyProduct("Hizli Indirici")]\n'
                '[assembly: AssemblyCompany("mehmettasdmir")]\n'
                f'[assembly: AssemblyVersion("{ver}.0")]\n'
                f'[assembly: AssemblyFileVersion("{ver}.0")]\n'
                f'[assembly: AssemblyInformationalVersion("{ver}")]\n'
            )
        build_extension_zip(ext_zip)
        if is_matching_signed_xpi(OUT_XPI, ver):
            with open(OUT_XPI, "rb") as src_xpi, open(ext_ff_zip, "wb") as dst_ff:
                dst_ff.write(src_xpi.read())
        else:
            build_firefox_extension_zip(ext_ff_zip)
            with open(ext_ff_zip, "rb") as src_xpi, open(OUT_XPI, "wb") as dst_xpi:
                dst_xpi.write(src_xpi.read())
        build_ico_from_pngs(
            [
                (16, os.path.join(EXT_DIR, "icons", "icon-16.png")),
                (48, os.path.join(EXT_DIR, "icons", "icon-48.png")),
                (128, os.path.join(EXT_DIR, "icons", "icon-128.png")),
            ],
            app_ico,
        )

        tmp_exe = OUT_EXE + ".tmp"
        cmd = [
            CSC_PATH,
            "/nologo",
            "/optimize+",
            "/codepage:65001",
            "/target:winexe",
            "/platform:anycpu",
            f"/out:{tmp_exe}",
            f"/win32icon:{app_ico}",
            f"/win32manifest:{app_manifest}",
            f"/resource:{ext_zip},HizliIndirici.extension.zip",
            f"/resource:{ext_ff_zip},HizliIndirici.extension-firefox.zip",
            "/reference:System.dll",
            "/reference:System.Core.dll",
            "/reference:System.Drawing.dll",
            "/reference:System.Windows.Forms.dll",
            "/reference:System.IO.Compression.dll",
            "/reference:System.IO.Compression.FileSystem.dll",
            "/reference:System.Web.Extensions.dll",
            asm_info,
        ] + [os.path.join(NATIVE_DIR, f) for f in get_cs_files()]

        try:
            proc = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
            enc = sys.stdout.encoding or "utf-8"
            out = proc.stdout.decode("mbcs", errors="replace").strip()
            if out:
                print(out.encode(enc, errors="replace").decode(enc, errors="replace"))
            if proc.returncode != 0:
                return proc.returncode

            os.replace(tmp_exe, OUT_EXE)
        finally:
            if os.path.exists(tmp_exe):
                try:
                    os.remove(tmp_exe)
                except OSError:
                    pass
        size_kb = os.path.getsize(OUT_EXE) / 1024.0
        print(f"[OK] HizliIndirici.exe v{ver} derlendi: {OUT_EXE} ({size_kb:.1f} KB)")
        return 0


if __name__ == "__main__":
    sys.exit(main())
