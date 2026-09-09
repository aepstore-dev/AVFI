"""Small decoded-frame comparison; differences alone do not prove DLSS execution."""
from pathlib import Path
import av
import cv2
import numpy as np


def sample_at(path, seconds):
    with av.open(str(path)) as container:
        stream = container.streams.video[0]
        start = stream.start_time or 0
        target = start + int(seconds / stream.time_base)
        container.seek(target, stream=stream, backward=True)
        last = None
        for frame in container.decode(stream):
            last = frame
            if frame.pts is not None and frame.pts >= target:
                break
        if last is None:
            raise ValueError('Could not decode a comparison frame.')
        return last.to_ndarray(format='rgb24'), float((last.pts - start) * stream.time_base) if last.pts is not None else None


def compare_videos(before, after, controller):
    with av.open(str(before)) as container:
        stream = container.streams.video[0]
        duration = float(stream.duration * stream.time_base) if stream.duration else float(container.duration or 0) / av.time_base
    if duration <= 0:
        raise ValueError('Cannot determine comparison duration.')
    records, previews = [], []
    for position in (0.1, 0.5, 0.9):
        if controller.cancel.is_set():
            raise RuntimeError('Cancelled')
        a, ta = sample_at(before, duration * position)
        b, tb = sample_at(after, duration * position)
        # Compare at source dimensions when enhancement also upscaled the video.
        b = cv2.resize(b, (a.shape[1], a.shape[0]), interpolation=cv2.INTER_AREA)
        diff = np.abs(a.astype(np.float32) - b.astype(np.float32))
        records.append(dict(before_seconds=ta, after_seconds=tb,
                            mean_absolute_difference_255=float(diff.mean()),
                            changed_pixel_percent=float((diff.max(axis=2) > 2).mean() * 100)))
        width = min(640, a.shape[1])
        height = max(1, round(a.shape[0] * width / a.shape[1]))
        row = np.concatenate([cv2.resize(a, (width, height)), cv2.resize(b, (width, height))], axis=1)
        heading = np.zeros((32, width * 2, 3), dtype=np.uint8)
        cv2.putText(heading, f'BEFORE {ta:.3f}s', (8, 22), cv2.FONT_HERSHEY_SIMPLEX, .5, (255, 255, 255), 1)
        cv2.putText(heading, f'AFTER {tb:.3f}s', (width + 8, 22), cv2.FONT_HERSHEY_SIMPLEX, .5, (255, 255, 255), 1)
        previews.append(np.concatenate([heading, row], axis=0))
    image_path = Path(after).with_suffix('.comparison.png')
    image = cv2.cvtColor(np.concatenate(previews, axis=0), cv2.COLOR_RGB2BGR)
    success, encoded = cv2.imencode('.png', image)
    if not success:
        raise RuntimeError('Comparison image could not be encoded.')
    image_path.write_bytes(encoded.tobytes())
    return dict(mean_absolute_difference_255=float(np.mean([r['mean_absolute_difference_255'] for r in records])),
                samples=records, image_path=str(image_path),
                note='Three sampled decoded frames. Compression, resizing and timestamp differences can affect the metric; it does not prove DLSS execution.')
