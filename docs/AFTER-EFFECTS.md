# After Effects integration (0.8 preview)

Install the optional After Effects panel component, then restart AE and open **Window > Extensions > AVFI**. For a source checkout, publish both projects and run `scripts/Install-AEPanel.ps1 -AppPath <root>\app\AVFI.exe`. The development CEP package uses Adobe's PlayerDebugMode flag for CSXS 11–14; it is not a signed marketplace extension.

Select a video/precomposition layer in AE, choose a processing tile and click **Start processing**. The panel captures the selection at Start. With no selected layer, the active composition is rendered and the result is imported into Project. The compact panel is English only. Models, paths and export options open in a separate **Settings** window; **UI size** offers Compact and Comfortable. For precompositions, refresh the AE Output Module templates and select a MOV/AVI template. The template controls the actual codec/container; changing the extension alone does not convert it. Select RGB+Alpha for transparency. The project is saved before the render snapshot is made. Rendering uses the whole source; layer effects, trims, stretch and Time Remap are not baked.

Interpolation factor is a slow-motion factor: 5 seconds at 24 FPS with 8× produces 40 seconds at 24 FPS. The result is inserted above the original layer at its captured Start Time. The original remains enabled and the parent composition is not lengthened. New footage has no audio. Switching selection while processing does not retarget the job. Results survive cancellation of later stages and closing the panel. If the target project/layer is gone, use manual import.

DepthMap uses Depth Anything V2 Small, a fixed 518×518 ONNX export checked against PyTorch, letterboxing to preserve aspect ratio, and scene-wide min/max normalization. It creates 16-bit PNG sequences at the original size and FPS. White means near; inversion is optional. It is relative depth, not metric distance, and frame-to-frame flicker remains possible. The imported depth layer is disabled so it does not cover the image. DirectML and CPU are explicit choices; CUDA is not required for DepthMap.

## Preview limitations / validation gates

- Preserve RGB is not exposed by AE's documented ExtendScript API. In a color-managed project, check **Interpret Footage > Color > Preserve RGB** on the imported depth footage before using it as data. The panel reports this step; it does not claim to set a nonexistent scripting property.
- Alpha interpolation is blocked until the chosen model is in `model-backend/verified-alpha.json`. This allowlist records models actually checked through the full RGBA pipeline, rather than trusting a model name alone. RGB pipelines remain available.
- DLSS NR requires compatible NVIDIA RTX hardware and runtime. RGB processing may lower bit depth/change color; this is not an HDR-preserving workflow.
- Multiple NR passes require scale 1×. Generated RGB detail may not align exactly with the preserved alpha silhouette.
- A normal release must wait for the RTX and alpha acceptance checks. GPU/AE validation evidence is kept in the release notes.

No uwu2x binaries, weights or code are included.

Numbered image sequences selected as AE footage are sent with AE's interpreted
FPS and frame count. AVFI validates that every frame exists and creates a lossless
FFV1 intermediate before processing. Selecting an AVFI DepthMap sequence therefore
processes the whole sequence, not just its first PNG. Interpolation still uses the
video model's RGB precision and exports a video; it does not preserve the full
16-bit numerical precision of the original depth data.

Connection diagnostics: the app and CEP first read `WinUIData/api/endpoint.json`
beside the installation. This pointer contains the physical path of the private
per-user credentials file, not the token. Resolving the physical file is necessary
when an MSIX-packaged launcher redirects LocalAppData: AE can otherwise read an
older endpoint at the same logical path. The latest sanitized CEP connection state
is saved to `%LOCALAPPDATA%/AVFI/ae-connection-panel.json` (or `-settings.json`).

The background renderer uses a dedicated AfterFX instance with a job-owned JSX script and AEP snapshot. This avoids an observed AE 2026 aerender startup stall. API clients can explicitly set source.renderer to aerender. Closing a render instance is normal after its status file confirms completion; it does not close the interactive project.

Snapshot preparation leaves DONE and STOPPED render items untouched and restores
only queued items it disabled. The background instance keeps only its own render
item to avoid duplicate output paths. It sets the source composition's display
start to zero in memory before rendering its entire duration; the interactive
project retains its original timecode. This handles trimmed compositions whose
display start differs from their internal layer times.

The preview installer includes the verified ONNX file. Install DepthMap in Settings to provision its isolated DirectML runtime. The model release URL is reserved for the eventual validated 0.8 release; the included model avoids relying on that unpublished asset.

Local acceptance (AE 26.3, Radeon RX 5700 XT): full precomp render/interpolate/import, 120 → 960 frames at 24 FPS, 5 → 40 seconds, negative Start Time, unchanged parent duration, original layer enabled, muted result, duplicate import, deleted-layer handling, 120-frame DirectML depth sequence and disabled depth-layer import. RTX NR, RGBA edges, and automatic Preserve RGB are not certified.
