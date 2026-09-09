# Building on Windows

Install .NET SDK 8, the Windows SDK dependencies restored by the WinUI project, and Inno Setup 6. Set DOTNET_ROOT/PATH and NuGet/temp directories as desired; no fixed drive is required by the build scripts.

The source tree contains the modified engine, desktop app, Python bridge, model adapters and modified NR video guides. Git excludes compiled runtimes and model weights. `sources.lock.json` records the original runtime archive SHA-256 and source revisions.

For packaging, pass a prepared AVFI installation/workspace as `RuntimeRoot`. It must contain `engine/Flowframes.exe` and `runtime/dlss5-visual-enhancer-v7.0`, including its embedded Python, native workers and media tools. Runtime binaries retain their bundled licenses. Do not substitute model DLLs without validating compatibility.

To rebuild the engine: `dotnet publish flowframes/Flowframes/Flowframes.csproj -c Release -r win-x64 --self-contained true -o <RuntimeRoot>/engine`. Retain its `FlowframesData/pkgs` component directory from the prepared runtime. Copy the versioned `dlss5-visual-enhancer/src` tree over the matching runtime's `src` directory to include the modified video guides. GMFSS/VFSS weights are optional and downloaded by the application.

```powershell
./scripts/Test-Release.ps1
./scripts/Build-Release.ps1 -RuntimeRoot 'D:\AVFI-runtime' -Iscc 'D:\Tools\InnoSetup\ISCC.exe'
```

Output: `dist/AVFI-Setup.exe` and its SHA-256 file. Installer and application versions must match. Tests do not substitute for NR/FG/CUDA validation on RTX hardware.
