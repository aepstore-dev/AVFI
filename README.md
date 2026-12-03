# AVFI

[English](README.md) · [Русский](README-RU.md)

**Aepstore Video Frame Interpolation** — a Windows desktop application for video frame interpolation and experimental neural rendering.

[Download 0.8.4 Alpha 1 — includes the After Effects panel](https://github.com/aepstore-dev/AVFI/releases/tag/v0.8.4-alpha.1) · [Stable release](https://github.com/aepstore-dev/AVFI/releases/latest)

**0.8.4 is an Alpha for testing.** Stable update checks do not install prereleases. The Alpha installer updates an existing AVFI installation; use a copy of your AE project for testing.

## Start here

View the [existing frame comparison](#neural-rendering-comparison), then read the [AE workflow](docs/AFTER-EFFECTS.md) and [validation limits](docs/releases/v0.8.4-alpha.1.md). The comparison shows processed output, not the desktop or AE interface. It does not establish temporal consistency or performance.

For hands-on review, use a short clip you own and a copy of an AE project, following the quick start below. Choose a backend supported by your GPU. The source checkout alone does not include runtime binaries or model weights; see [build requirements](docs/BUILD.md).

| Area | Source | What to examine |
| --- | --- | --- |
| Desktop UI | [Main window](winui/MainWindow.cs), [settings](winui/SettingsPages.cs) | User-facing controls and backend configuration. |
| Creator workflow | [AE panel](ae/client/panel.js), [AE host script](ae/host/index.jsx) | Moving work between the creative application and processing service. |
| Shared processing | [Job queue](service/JobQueue.cs), [AE pipeline](service/AePipeline.cs), [local API](docs/API.md) | Progress, cancellation, idempotent requests, and restart behavior shared by desktop and AE clients. |
| Reproducibility | [Build guide](docs/BUILD.md), [release procedure](docs/RELEASING.md) | Runtime/model requirements and which hardware checks remain manual. |

## Contribution and attribution

Nikita Vakhrushev's stated contribution covers product requirements, interface design, architecture, implementation review, and security/operations decisions, using AI-assisted development. AVFI integrates and modifies existing software; it does not claim authorship of the underlying neural models. Flowframes, the DLSS integration, model implementations, and other dependencies are credited in [third-party notices](THIRD_PARTY_NOTICES.md). The walkthrough describes the application and integration layer without attributing all source code to one person.

## Features

- RIFE NCNN, GMFSS_union and VFSS integration.
- 2×, 4×, 8× and 12× interpolation; source FPS detection and slow motion.
- Batch queue, export settings and output preview.
- Experimental DLSS NR/FG processing, 1–3 NR passes and short comparison runs.
- Russian and English interface, startup update checks and in-app update installation.
- English-only After Effects panel: interpolation, neural rendering, combined processing and DepthMap.
- Background jobs with progress, cancellation and result import into AE.
- Depth Anything V2 Small with DirectML or CPU, exporting 16-bit PNG depth sequences.

## After Effects quick start

1. Download **AVFI-Setup-0.8.4.exe** from the [Alpha release](https://github.com/aepstore-dev/AVFI/releases/tag/v0.8.4-alpha.1).
2. During installation, select **After Effects — AVFI panel**. AVFI can be installed on a drive other than C:.
3. Restart After Effects and open **Window → Extensions → AVFI**.
4. Select a video or precomposition layer, choose a mode and start processing. Configure models and render templates in **Settings**.

The installer includes the panel. A separate panel ZIP is also available for an existing AVFI 0.8.4 installation; follow its included instructions.

In AE, 2×/4×/8×/12× increase the frame count while keeping the source FPS: 5 seconds at 24 FPS with 8× becomes 40 seconds at 24 FPS. Processing uses the entire source, without the parent layer's effects, trims or Time Remap. The result is placed above the captured source layer at its Start Time; the parent composition duration stays unchanged.

See the [After Effects guide](docs/AFTER-EFFECTS.md) and [local API documentation](docs/API.md).

## Neural rendering comparison

![Original and DLSSNR comparison](docs/media/original-vs-dlssnr.png)

User-supplied comparison: original on the left, processed frame on the right. This example is not a guarantee for other footage or settings. Temporal stability must be assessed on video.

## Requirements

Windows 10/11 x64. RIFE NCNN uses Vulkan (including compatible AMD GPUs). The current GMFSS/VFSS adapters require NVIDIA CUDA; their optional environment and weights are downloaded from the Models page. DLSS requires compatible NVIDIA RTX hardware and drivers.

DepthMap supports DirectML on compatible AMD/NVIDIA hardware or explicitly selected CPU processing. Install its runtime through Settings. The Alpha includes the verified Depth Anything V2 Small ONNX model.

## Alpha status

The AE integration has been tested locally on AE 2026 (26.3) with a Radeon RX 5700 XT. RTX NR and transparent-edge validation are still pending; unsupported alpha combinations are blocked.

DepthMap is relative depth and can flicker between frames. In color-managed AE projects, enable **Interpret Footage → Color → Preserve RGB** for depth footage. Interpolating a depth sequence uses the video pipeline and does not retain its original 16-bit numerical precision.

See [0.8.4 Alpha release notes](docs/releases/v0.8.4-alpha.1.md) for validation details and known limitations.

## Support

[Create an issue](https://github.com/aepstore-dev/AVFI/issues/new/choose) using the **Bug**, **Suggestion** or **Question** template. For bugs, include the AVFI/AE version, GPU and driver, selected model, reproduction steps and relevant logs. Remove private paths or sensitive information before sharing logs.

## Development and releases

See [build instructions](docs/BUILD.md), [release procedure](docs/RELEASING.md), and [third-party notices](THIRD_PARTY_NOTICES.md). Source components retain their original licenses. Runtime binaries and model weights are not stored in Git.
