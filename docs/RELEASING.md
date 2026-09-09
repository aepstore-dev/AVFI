# Important releases

Release only when a tested change is ready for users. Releases are explicit; ordinary commits do not create tags or notify the updater.

From a clean `main` branch, with GitHub CLI authenticated and push rights:

```powershell
./scripts/New-Release.ps1 -Bump minor -NotesFile 'D:\notes.md' -RuntimeRoot 'D:\AVFI-runtime' -Iscc 'D:\Tools\InnoSetup\ISCC.exe'
```

Use `major` for breaking changes, `minor` for features and `patch` for fixes. The script increments the desktop project version, tests, builds the installer, commits the version and release notes, creates an annotated `vX.Y.Z` tag, pushes, uploads both assets to a draft release, and publishes only after upload succeeds. Do not force-move published tags. A failed upload leaves a recoverable draft/tag; inspect it before retrying.

The updater consumes the latest non-prerelease GitHub release. It requires `AVFI-Setup.exe` and `AVFI-Setup.exe.sha256`, checks version and trusted repository URLs, validates the complete downloaded file, and runs the installer in the existing installation directory. This is a checksum check, not a code-signing identity. Keep repository/release permissions restricted.

Before publishing: verify English/Russian UI, saved queue/settings after language switch, AMD RIFE operation and any changed RTX processing, then test upgrading a disposable installation. Never upload user config, logs, caches, credentials or private media.
