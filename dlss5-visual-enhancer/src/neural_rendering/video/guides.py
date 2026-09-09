from __future__ import annotations

from dataclasses import dataclass

import cv2
import numpy as np

@dataclass(slots=True)
class GuideFrame:
    motion: np.ndarray
    reset: bool
    scene_score: float
    rejected_fraction: float = 0.0
    mean_motion_pixels: float = 0.0


class TemporalGuideGenerator:
    """Estimate the guide buffers an encoded video does not contain."""

    def __init__(self, width: int, height: int, flow_width: int = 640, mode: str = "legacy") -> None:
        if mode not in ("legacy", "validated", "zero"):
            raise ValueError("Unknown motion guide mode")
        self.mode = mode
        self.width = width
        self.height = height
        scale = min(1.0, flow_width / width)
        self.flow_width = max(64, int(round(width * scale / 2) * 2))
        self.flow_height = max(64, int(round(height * scale / 2) * 2))
        self.previous_gray: np.ndarray | None = None
        self.zero_motion = np.zeros((height, width, 2), dtype=np.float16)
        self.dis = cv2.DISOpticalFlow_create(cv2.DISOPTICAL_FLOW_PRESET_MEDIUM)
        self.dis.setUseSpatialPropagation(True)
        self.dis.setFinestScale(1)
        self.reverse_dis = cv2.DISOpticalFlow_create(cv2.DISOPTICAL_FLOW_PRESET_MEDIUM)
        self.reverse_dis.setUseSpatialPropagation(True)
        self.reverse_dis.setFinestScale(0)
        if mode == "validated": self.dis.setFinestScale(0)

    @staticmethod
    def validate_flow(motion: np.ndarray, backward: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        """Forward/backward cycle in flow-resolution pixels; no invented depth."""
        h, w = motion.shape[:2]
        y, x = np.mgrid[:h, :w].astype(np.float32)
        finite = np.isfinite(motion).all(axis=2)
        flow = np.nan_to_num(motion, nan=0., posinf=0., neginf=0.)
        mx, my = x + flow[..., 0], y + flow[..., 1]
        reverse = cv2.remap(backward, mx, my, cv2.INTER_LINEAR, borderMode=cv2.BORDER_CONSTANT)
        error = np.linalg.norm(flow + reverse, axis=2)
        magnitude = np.linalg.norm(flow, axis=2)
        reliable = finite & np.isfinite(reverse).all(axis=2) & (mx >= 0) & (mx <= w-1) & (my >= 0) & (my <= h-1) & (error <= 1.5 + .05*magnitude)
        flow[~reliable] = 0
        return flow, reliable

    def _small_gray(self, rgba: np.ndarray) -> np.ndarray:
        gray = cv2.cvtColor(rgba, cv2.COLOR_RGBA2GRAY)
        return cv2.resize(
            gray,
            (self.flow_width, self.flow_height),
            interpolation=cv2.INTER_AREA,
        )

    def process(self, rgba: np.ndarray) -> GuideFrame:
        current = self._small_gray(rgba)
        rejected = 0.0
        if self.previous_gray is None:
            motion = self.zero_motion
            reset = True
            scene_score = 1.0
        else:
            scene_score = float(np.mean(cv2.absdiff(current, self.previous_gray))) / 255.0
            reset = scene_score > 0.24
            if reset or self.mode == "zero":
                motion = self.zero_motion
            else:
                motion = self.dis.calc(current, self.previous_gray, None)
                if self.mode == "validated":
                    backward = self.reverse_dis.calc(self.previous_gray, current, None)
                    motion, reliable = self.validate_flow(motion, backward)
                    rejected = 1.0 - float(reliable.mean())
                motion = cv2.resize(
                    motion,
                    (self.width, self.height),
                    interpolation=cv2.INTER_LINEAR,
                )
                motion[..., 0] *= self.width / self.flow_width
                motion[..., 1] *= self.height / self.flow_height
                motion = np.ascontiguousarray(motion.astype(np.float16))
        self.previous_gray = current
        return GuideFrame(
            motion=motion,
            reset=reset,
            scene_score=scene_score,
            rejected_fraction=rejected,
            mean_motion_pixels=float(np.linalg.norm(motion.astype(np.float32), axis=2).mean()),
        )
