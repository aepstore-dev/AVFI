# AVFI local API v1

Run `app/service/AVFI.Service.exe`. A per-user exclusive service lock prevents duplicate listeners. The address uses an ephemeral port on `127.0.0.1`. Read `%LOCALAPPDATA%/AVFI/api/endpoint.json` and send `Authorization: Bearer <token>`. Do not expose the token or endpoint over a network. API requests have a 1 MiB limit; arbitrary shell command strings are not accepted.

`GET /v1/health` returns protocol, version and installation root. `GET /v1/capabilities` returns the engine model catalog and depth/NR capabilities. `GET /v1/jobs` lists durable job states. `POST /v1/jobs` creates a job; `GET /v1/jobs/{id}?after=0` returns state, result and up to 500 events, each with a monotonically increasing `sequence`. Pass the last event sequence on the next poll. `POST /v1/jobs/{id}/cancel` cancels active/queued work. Engine stages support `POST /v1/jobs/{id}/pause` with `{"paused":true}` where the engine implements pause.

Job states: queued, running, completed, failed, cancelled, interrupted. Reusing a `request_id` UUID with identical JSON is idempotent; different parameters produce HTTP 400. Nonterminal jobs found after a service restart become interrupted and are not automatically rerun. Both the desktop app and AE panel use this queue.

Example AE request:

```json
{
  "request_id": "cdb526ae-056f-49f7-b705-bb7de29d764a",
  "kind": "ae",
  "mode": "interpolate",
  "source": {"path": "A:/Video/source.mov"},
  "output_dir": "A:/Video/AVFI",
  "ai": "RIFE_NCNN",
  "model": "rife-v4.26",
  "factor": 8,
  "alpha": false
}
```

AE modes: interpolate, nr, both, depth. `nr` contains existing NR style/intensity/scale/nr_passes settings. `depth` contains provider (`directml` or `cpu`), `device_id`, `input_size` (518) and `invert`. `depth-install` installs the isolated runtime/model and does not require a source. For render snapshots, source contains project, rqindex, aerender and format instead of path. Only trusted clients should submit snapshots and local executable paths.

Engine requests use `kind: engine`, `job: <existing engine JSON>`, and `dlss: true|false`. This preserves the existing desktop job protocol. Results expose output_path, role (video/depth/installation), fps and image_sequence where applicable. An installation result has an empty output_path. Only a completed job confirms a usable final result.

Large media and temporary files live under the supplied output directory; the small state journal lives in the user's local app data. The installer does not remove user output on uninstall.
