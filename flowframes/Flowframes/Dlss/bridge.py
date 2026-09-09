"""JSON-lines adapter for the separately supplied Merserk v7.0 runtime.

No NVIDIA binaries or model code are embedded here. stdout is the protocol;
runtime diagnostics go to stderr. A line 'cancel' on stdin cancels the job.
"""
from __future__ import annotations

import argparse
import contextlib
import json
import sys
import threading
import traceback
import subprocess
from dataclasses import asdict, replace
from fractions import Fraction
from pathlib import Path

PROTOCOL = sys.stdout
sys.path.insert(0, str(Path(__file__).resolve().parent))


def multiplied_rate(source, factor, ffprobe):
    if isinstance(factor, bool) or factor not in (2, 4, 8, 12):
        raise ValueError("Interpolation factor must be 2, 4, 8 or 12.")
    result = subprocess.run([str(ffprobe), '-v', 'error', '-select_streams', 'v:0',
                             '-show_entries', 'stream=avg_frame_rate,r_frame_rate',
                             '-of', 'json', str(source)], capture_output=True, text=True, timeout=30)
    if result.returncode:
        raise ValueError('Cannot read source FPS: ' + result.stderr[-1000:])
    stream = json.loads(result.stdout)['streams'][0]
    for field in ('avg_frame_rate', 'r_frame_rate'):
        try:
            rate = Fraction(stream.get(field, '0/0'))
            if rate > 0:
                return rate, rate * factor
        except (ValueError, ZeroDivisionError):
            pass
    raise ValueError('Source FPS is unavailable; cannot calculate the interpolation factor.')


def emit(event, **values):
    PROTOCOL.write(json.dumps(dict(event=event, **values), ensure_ascii=True) + "\n")
    PROTOCOL.flush()


def execute(runtime, job=None):
    runtime = Path(runtime).resolve(strict=True)
    if not (runtime / "src/core/runtime.py").is_file():
        raise ValueError("Select the extracted DLSS 5 Visual Enhancer v7.0 folder.")
    sys.path.insert(0, str(runtime))
    if job is not None and job.get("nr_diagnostic"):
        from nr_diagnostic import run_diagnostic
        return run_diagnostic(runtime, job, emit)
    from src.core.gpu_detection import detect_gpus
    if job is None:
        from src.core.paths import WORKER, ADDON, NEURAL_RUNTIME, DLSS_SUPERRES, FFMPEG, FFPROBE
        from src.frame_interpolation.capabilities import DLSSG_WORKER
        missing = [str(p) for p in (WORKER, ADDON, NEURAL_RUNTIME, DLSS_SUPERRES, FFMPEG, FFPROBE, DLSSG_WORKER) if not p.is_file()]
        try:
            gpus, detail = list(detect_gpus()), ""
        except RuntimeError as exc:
            gpus, detail = [], str(exc)
        emit("probe", gpus=gpus, missing=missing, detail=detail)
        return

    from src.core.jobs import JobController, Cancelled
    from src.frame_interpolation.models import FrameInterpolationOptions
    from src.frame_interpolation.processor import interpolate_video
    from src.neural_rendering.video.models import ConversionOptions
    from src.neural_rendering.video.processor import convert_video

    source = Path(job["input"]).resolve(strict=True)
    if not source.is_file():
        raise ValueError("Input must be a video file.")
    mode = job["mode"]
    if mode not in ("interpolate", "enhance", "both"):
        raise ValueError("Unknown processing mode.")
    output = Path(job["output_dir"]).resolve()
    output.mkdir(parents=True, exist_ok=True)
    controller = JobController()

    def listen():
        for line in sys.stdin:
            if line.strip() == "cancel":
                controller.stop()
                return
        # Parent exited or closed its pipe. Never leave native workers behind.
        controller.stop()

    threading.Thread(target=listen, daemon=True).start()
    common = dict(ai_gpu_uuid=job.get("ai_gpu", "auto"),
                  video_gpu_uuid=job.get("video_gpu", "auto"),
                  codec=job.get("codec", "H.264"), container="MKV",
                  quality=job.get("quality", "Best"))
    results = []
    diagnostics = dict(request=job, stages=results)
    warnings = []

    def progress(stage, offset, scale):
        def report(value, desc):
            if controller.cancel.is_set():
                raise Cancelled("Cancelled")
            emit("progress", value=offset + max(0, min(1, float(value))) * scale,
                 stage=stage, message=desc)
        return report

    try:
        if controller.cancel.is_set():
            raise Cancelled("Cancelled")
        if mode in ("interpolate", "both"):
            # Keep a completed first stage if enhancement fails or is cancelled.
            fg_options = dict(common)
            if mode == "both":
                fg_options.update(codec="H.264", quality="Max")
            from src.core.paths import FFPROBE
            source_rate, target_rate = multiplied_rate(source, job.get("factor", 2), FFPROBE)
            diagnostics['fps'] = dict(source=str(source_rate), output=str(target_rate), factor=job.get('factor', 2))
            emit('progress', value=0, stage='FPS', message=f'{float(source_rate):.6g} × {job.get("factor", 2)} = {float(target_rate):.6g} FPS')
            opts = FrameInterpolationOptions(**fg_options, target_fps=target_rate)
            result = interpolate_video(source, opts,
                                       progress("Frame Generation", 0, 0.5 if mode == "both" else 1),
                                       output_dir=output, controller=controller)
            source = Path(result.output_path)
            results.append(asdict(result))
            emit("stage_complete", **asdict(result))
            if getattr(result, 'generated_frames', None) == 0:
                warnings.append('Frame Generation не добавил синтезированных кадров: выход собран из копий исходных кадров.')
        if controller.cancel.is_set():
            raise Cancelled("Cancelled")
        if mode in ("enhance", "both"):
            passes = job.get('nr_passes', 1)
            if isinstance(passes, bool) or passes not in (1, 2, 3):
                raise ValueError('NR passes must be 1, 2 or 3.')
            if passes > 1 and float(job.get('scale', 1)) != 1:
                raise ValueError('For multiple NR passes select native scale 1×.')
            opts = ConversionOptions(**common,
                                     nr_intensity=float(job.get("intensity", 1)),
                                     nr_style=job.get("style", "Default"),
                                     local_tone_strength=float(job.get('tone', 1)),
                                     local_structure_strength=float(job.get('structure', 1)),
                                     skin_structure_strength=float(job.get('skin', -1)),
                                     nr_preset=job.get('nr_preset', 'Default'),
                                     automatic_mask=bool(job.get('automatic_mask', False)),
                                     motion_mode=job.get('motion_mode', 'legacy'),
                                     upscaling_factor=float(job.get("scale", 1)))
            from src.core.runtime import resolve_native_settings
            diagnostics['requested_native_settings'] = resolve_native_settings(opts)
            nr_input = source
            diagnostics['nr_passes'] = []
            for pass_index in range(passes):
                offset, span = (0.5, 0.5) if mode == 'both' else (0., 1.)
                pass_options = replace(opts, codec='H.264', quality='Max') if pass_index < passes-1 else opts
                result = convert_video(source, pass_options,
                                       progress(f'Neural Rendering · проход {pass_index+1}/{passes}', offset + span*pass_index/passes, span/passes),
                                       output_dir=output, controller=controller)
                source = Path(result.output_path)
                diagnostics['nr_passes'].append(asdict(result))
            source = Path(result.output_path)
            results.append(asdict(result))
            emit("stage_complete", **asdict(result))
            try:
                native_report = json.loads(Path(result.report_path).read_text(encoding='utf-8'))
                diagnostics['neural_rendering_report'] = native_report
                if native_report.get('feature_18_confirmed') is not True:
                    warnings.append('В отчёте нет подтверждения выполнения Neural Rendering feature 18.')
                if native_report.get('nr_native_fallback'):
                    warnings.append('Runtime отказался от NR-upscaling и перешёл на native-путь. Увеличенный размер файла не подтверждает работу NR-upscaling; проверьте масштаб 1×.')
                from compare import compare_videos
                diagnostics['comparison'] = compare_videos(nr_input, source, controller)
                if diagnostics['comparison']['mean_absolute_difference_255'] < 1:
                    warnings.append('Кадры до/после почти одинаковы: средняя разница меньше 1/255. Заметный эффект DLSS не подтверждён.')
            except Exception as exc:
                if controller.cancel.is_set():
                    raise
                warnings.append('Сравнение/отчёт не удалось проверить: ' + str(exc))
        if controller.cancel.is_set():
            raise Cancelled("Cancelled")
        if not source.is_file() or source.stat().st_size == 0:
            raise RuntimeError("Runtime returned no non-empty output video.")
        diagnostics['warnings'] = warnings
        report_path = source.with_suffix('.flowframes.json')
        report_path.write_text(json.dumps(diagnostics, indent=2, ensure_ascii=False), encoding='utf-8')
        emit("complete", output_path=str(source), results=results, warnings=warnings, report_path=str(report_path))
    except Exception:
        if controller.cancel.is_set():
            emit("cancelled", completed=results)
            return 2
        raise
    finally:
        controller.terminate_processes()
    return 0


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--runtime", required=True)
    parser.add_argument("--job")
    args = parser.parse_args()
    try:
        job = json.loads(Path(args.job).read_text(encoding="utf-8-sig")) if args.job else None
        with contextlib.redirect_stdout(sys.stderr):
            return execute(args.runtime, job) or 0
    except Exception as exc:
        emit("error", message=str(exc))
        traceback.print_exc(file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
