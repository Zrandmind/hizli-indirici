# Code Signing Policy

Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

## Scope
- **Signed binaries:** `HizliIndirici.exe` (built solely from public open-source C# and browser extension sources in this repository via GitHub Actions on GitHub-hosted `windows-latest` runners).
- **Third-party tools:** Optional runtime dependencies (`yt-dlp`, `FFmpeg`, `Deno`) are downloaded directly from their official upstream releases by the user's local installation and are **never** re-signed by this project.

## Roles & Governance
- **Committers and Reviewers:** `Zrandmind`
- **Approvers:** `Zrandmind`
- **Build Integrity:** Release binaries are built automatically from tagged commits on `main` via [.github/workflows/build-and-release.yml](.github/workflows/build-and-release.yml).

## Privacy Policy
This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

- All media downloads and conversions run locally on `127.0.0.1:17890`.
- No telemetry, analytics, or personal data is collected or transmitted.
- For security issues, please open a private security advisory or issue on GitHub.
