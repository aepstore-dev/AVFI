# AVFI

**Aepstore Video Frame Interpolation** — a Windows desktop application for video frame interpolation and experimental neural rendering.

[Download the latest version](https://github.com/aepstore-dev/AVFI/releases/latest)

- RIFE NCNN, GMFSS_union and VFSS integration.
- 2×, 4×, 8× and 12× interpolation; source FPS detection and slow motion.
- Batch queue, export settings and output preview.
- Experimental DLSS NR/FG processing, 1–3 NR passes and short comparison runs.
- Russian and English interface, startup update checks and in-app update installation.

![Original and DLSSNR comparison](docs/media/original-vs-dlssnr.png)

User-supplied comparison: original on the left, processed frame on the right. This example is not a guarantee for other footage or settings. Temporal stability must be assessed on video.

## Requirements

Windows 10/11 x64. RIFE NCNN uses Vulkan (including compatible AMD GPUs). The current GMFSS/VFSS adapters require NVIDIA CUDA; their optional environment and weights are downloaded from the Models page. DLSS requires compatible NVIDIA RTX hardware and drivers.

## Development and releases

See [build instructions](docs/BUILD.md), [release procedure](docs/RELEASING.md), and [third-party notices](THIRD_PARTY_NOTICES.md). Source components retain their original licenses. Runtime binaries and model weights are not stored in Git.
