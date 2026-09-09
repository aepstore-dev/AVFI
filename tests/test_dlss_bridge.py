"""Adapter tests with stub renderers; these do NOT validate NVIDIA rendering."""
import importlib.util
import io
import json
import sys
import tempfile
import unittest
from dataclasses import dataclass
from pathlib import Path
from fractions import Fraction
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
RUNTIME = ROOT / "runtime/dlss5-visual-enhancer-v7.0"
sys.path.insert(0, str(RUNTIME))
spec = importlib.util.spec_from_file_location("bridge", ROOT / "flowframes/Flowframes/Dlss/bridge.py")
bridge = importlib.util.module_from_spec(spec)
spec.loader.exec_module(bridge)

@dataclass
class Result:
    output_path: str
    report_path: str = "diagnostic.json"

class BridgeTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(dir=ROOT / "work")
        self.folder = Path(self.tmp.name)
        self.source = self.folder / "input with spaces.mkv"
        self.source.write_bytes(b"input fixture")
        self.events = io.StringIO()
        self.calls = []
        self.job = dict(input=str(self.source), output_dir=str(self.folder), mode="both",
                        factor=4, ai_gpu="GPU-test", video_gpu="GPU-video", intensity=0.75, style='Cinematic',
                        tone=2, structure=2, skin=2, nr_preset='Preset #2')
        self.stack = __import__('contextlib').ExitStack()
        self.stack.enter_context(patch.object(bridge, "PROTOCOL", self.events))
        self.stack.enter_context(patch.object(bridge.threading, "Thread"))
        self.stack.enter_context(patch.object(bridge, 'multiplied_rate', return_value=(Fraction(24000, 1001), Fraction(96000, 1001))))
        self.stack.enter_context(patch("src.frame_interpolation.processor.interpolate_video", side_effect=self.fg))
        self.stack.enter_context(patch("src.neural_rendering.video.processor.convert_video", side_effect=self.nr))

    def tearDown(self):
        self.stack.close()
        self.tmp.cleanup()

    def fg(self, source, options, progress, **kwargs):
        self.calls.append(("fg", source, options))
        progress(0.5, "test")
        output = self.folder / "fg.mkv"
        output.write_bytes(b"completed stage fixture")
        return Result(str(output))

    def nr(self, source, options, progress, **kwargs):
        self.calls.append(("nr", source, options))
        progress(0.5, "test")
        output = self.folder / "nr.mkv"
        output.write_bytes(b"completed result fixture")
        return Result(str(output))

    def messages(self):
        return [json.loads(line) for line in self.events.getvalue().splitlines()]

    def test_two_stage_order_and_settings(self):
        self.assertEqual(bridge.execute(RUNTIME, self.job), 0)
        self.assertEqual([c[0] for c in self.calls], ["fg", "nr"])
        self.assertEqual(self.calls[1][1], self.folder / "fg.mkv")
        self.assertEqual(self.calls[0][2].target_rate, Fraction(96000, 1001))
        self.assertEqual(self.calls[0][2].quality, "Max")
        self.assertEqual(self.calls[1][2].nr_intensity, 0.75)
        self.assertEqual(self.calls[1][2].nr_style, 'Cinematic')
        self.assertEqual(self.calls[1][2].local_tone_strength, 2)
        self.assertEqual(self.calls[1][2].local_structure_strength, 2)
        self.assertEqual(self.calls[1][2].skin_structure_strength, 2)
        self.assertEqual(self.calls[1][2].nr_preset, 'Preset #2')
        from src.core.runtime import resolve_native_settings
        self.assertEqual(resolve_native_settings(self.calls[1][2])['preset'], 2)
        self.assertEqual(self.calls[1][2].ai_gpu_uuid, "GPU-test")
        self.assertEqual(self.calls[1][2].video_gpu_uuid, "GPU-video")
        self.assertEqual([m['value'] for m in self.messages() if m['event']=='progress'], [0, 0.25, 0.75])
        self.assertEqual(self.messages()[-1]['event'], 'complete')
        self.assertEqual(self.source.read_bytes(), b"input fixture")

    def test_independent_modes(self):
        for mode, expected in [('interpolate', 'fg'), ('enhance', 'nr')]:
            with self.subTest(mode=mode):
                self.calls.clear()
                bridge.execute(RUNTIME, dict(self.job, mode=mode))
                self.assertEqual([c[0] for c in self.calls], [expected])

    def test_nr_cascade_uses_previous_output_and_preserves_settings(self):
        bridge.execute(RUNTIME, dict(self.job, mode='enhance', nr_passes=3, motion_mode='validated', automatic_mask=True))
        self.assertEqual([c[0] for c in self.calls], ['nr','nr','nr'])
        self.assertEqual(self.calls[0][1], self.source)
        self.assertEqual(self.calls[1][1], self.folder/'nr.mkv')
        self.assertEqual(self.calls[2][1], self.folder/'nr.mkv')
        self.assertEqual(self.calls[0][2].quality, 'Max')
        self.assertTrue(self.calls[-1][2].automatic_mask)
        self.assertEqual(self.calls[-1][2].motion_mode,'validated')
        report=json.loads((self.folder/'nr.flowframes.json').read_text(encoding='utf-8'))
        self.assertEqual(len(report['nr_passes']),3)

    def test_cascade_rejects_compounding_upscale(self):
        with self.assertRaisesRegex(ValueError,'native scale'):
            bridge.execute(RUNTIME, dict(self.job,mode='enhance',nr_passes=2,scale=2))

    def test_failure_preserves_completed_stage(self):
        with patch('src.neural_rendering.video.processor.convert_video', side_effect=RuntimeError('GPU failure')):
            with self.assertRaisesRegex(RuntimeError, 'GPU failure'):
                bridge.execute(RUNTIME, self.job)
        self.assertTrue((self.folder / 'fg.mkv').is_file())
        self.assertNotIn('complete', [m['event'] for m in self.messages()])

    def test_cancelled_stage_is_not_success(self):
        def cancel(*args, **kwargs):
            kwargs['controller'].stop()
            raise RuntimeError('worker stopped')
        with patch('src.neural_rendering.video.processor.convert_video', side_effect=cancel):
            self.assertEqual(bridge.execute(RUNTIME, self.job), 2)
        self.assertEqual(self.messages()[-1]['event'], 'cancelled')
        self.assertTrue((self.folder / 'fg.mkv').is_file())

    def test_invalid_mode_rejected_before_render(self):
        with self.assertRaisesRegex(ValueError, 'mode'):
            bridge.execute(RUNTIME, dict(self.job, mode='invalid'))
        self.assertEqual(self.calls, [])

    def test_missing_result_rejected(self):
        with patch('src.neural_rendering.video.processor.convert_video', return_value=Result(str(self.folder / 'missing.mkv'))):
            with self.assertRaisesRegex(RuntimeError, 'output video'):
                bridge.execute(RUNTIME, dict(self.job, mode='enhance'))
        self.assertNotIn('complete', [m['event'] for m in self.messages()])

class RateTests(unittest.TestCase):
    def test_ntsc_factors_exact(self):
        import types
        response = types.SimpleNamespace(returncode=0, stdout='{"streams":[{"avg_frame_rate":"24000/1001","r_frame_rate":"24"}]}')
        with patch.object(bridge.subprocess, 'run', return_value=response):
            for factor in (2, 4, 8, 12):
                source, target = bridge.multiplied_rate('input', factor, 'ffprobe')
                self.assertEqual(source, Fraction(24000, 1001))
                self.assertEqual(target, Fraction(24000 * factor, 1001))

    def test_unknown_fps_rejected(self):
        import types
        response = types.SimpleNamespace(returncode=0, stdout='{"streams":[{"avg_frame_rate":"0/0","r_frame_rate":"0/0"}]}')
        with patch.object(bridge.subprocess, 'run', return_value=response):
            with self.assertRaisesRegex(ValueError, 'unavailable'):
                bridge.multiplied_rate('input', 2, 'ffprobe')

if __name__ == '__main__':
    (ROOT / 'work').mkdir(exist_ok=True)
    unittest.main(verbosity=2)
