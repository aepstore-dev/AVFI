# Third-party notices

AVFI contains a modified Flowframes engine (n00mkrad/flowframes, GPL-3.0), its dependency nmkd-utils, and integration code derived from Merserk/dlss5-visual-enhancer. Their source and original license/copyright notices are preserved in the corresponding directories. `sources.lock.json` records the imported revisions. AVFI modifications include the desktop interface, job bridge, model adapters, motion guides, release tools and update client.

GMFSS_union, VFSS and the RIFE implementations retain their respective author and license notices. Model weights are separate downloads. NVIDIA NGX/DLSS, CUDA, FFmpeg, ReShade/RenoDX and other runtime binaries remain subject to their own bundled licenses; the root GPL license does not relicense these components. The supplied Aepstore logo is branding, not a grant of trademark rights.

Depth Anything V2 Small (vits) source and weights are Apache-2.0; its license is retained in models-src/Depth-Anything-V2/LICENSE. AVFI exports its own fixed-size ONNX model and verifies the official checkpoint hash and numerical parity. ONNX Runtime and its DirectML execution provider retain their upstream license notices in the installed Python distribution.
