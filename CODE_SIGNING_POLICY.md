# Code Signing Policy

Free code signing is planned/provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

## Scope
- **Signed binaries:** `HizliIndirici.exe` (built solely from public open-source C# and browser extension sources in this repository via GitHub Actions on GitHub-hosted `windows-latest` runners).
- **Third-party tools:** Optional runtime dependencies (`yt-dlp`, `FFmpeg`, `Deno`) are downloaded directly from their official upstream releases by the user's local installation and are **never** re-signed by this project.

## Roles & Governance
- **Committers & Reviewers:** Project maintainers listed in the GitHub repository (`Zrandmind`).
- **Approvers:** Project maintainers approving release signing requests in SignPath.
- **Build Integrity:** Release binaries are built automatically from tagged commits on `main` via [.github/workflows/build-and-release.yml](.github/workflows/build-and-release.yml).

## Privacy & Security
- This software does not collect, transmit, or sell any user telemetry or personal data.
- All media downloads and conversions run locally on `127.0.0.1:17890`.
- For security issues, please open a private security advisory or issue on GitHub.
