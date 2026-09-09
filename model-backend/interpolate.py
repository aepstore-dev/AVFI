"""Flowframes adapter: official model APIs, bounded four-frame context, FFmpeg export."""
import argparse
from collections import OrderedDict
from fractions import Fraction
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import threading
import time
from setup_models import emit, valid, VARIANTS

cancelled = threading.Event()
paused = threading.Event()
def commands():
    for line in sys.stdin:
        if line.strip() == 'cancel': cancelled.set()
        elif line.strip() == 'pause': paused.set()
        elif line.strip() == 'resume': paused.clear()

def checkpoint():
    while paused.is_set() and not cancelled.is_set(): time.sleep(.1)
    if cancelled.is_set(): raise InterruptedError('Отменено')

def run(args):
    with subprocess.Popen(list(map(str, args)), stdout=subprocess.DEVNULL, stderr=subprocess.PIPE) as p:
        errors = []
        def read():
            for line in iter(p.stderr.readline, b''):
                errors.append(line.decode('utf-8', errors='replace'))
                if len(errors) > 60: errors.pop(0)
        t = threading.Thread(target=read); t.start()
        while p.poll() is None:
            if cancelled.is_set(): p.kill(); p.wait(); t.join(); raise InterruptedError()
            time.sleep(.1)
        t.join()
        if p.returncode: raise RuntimeError(''.join(errors))

def times(count, factor):
    for i in range(count):
        for step in range(factor):
            yield i, step / factor

def validate(job):
    if job['model'] not in VARIANTS.get(job['ai'], []): raise ValueError('Неизвестная модель')
    if job.get('action', 'run') != 'run': raise ValueError('GMFSS/VFSS: используйте полную обработку, пошаговый режим пока недоступен.')
    if job['factor'] not in (2, 4, 8, 12): raise ValueError('Недопустимый множитель')
    if Fraction(job['fps']) <= 0 or int(job.get('speed', 1)) <= 0: raise ValueError('Некорректная частота кадров')
    export = job['export']
    if export['Format'] not in ('Mkv', 'Mp4', 'Mov', 'Webm', 'Images'): raise ValueError('GMFSS/VFSS: выберите MKV, MP4, MOV, WebM или PNG.')
    if export['Encoder'] not in CODECS: raise ValueError('Кодировщик не поддерживается адаптером GMFSS/VFSS: ' + export['Encoder'])
    if export['PixelFormat'].lower() not in ('yuv420p','yuv420p10le','yuv444p','yuv444p10le','p010le','rgb24','rgba'): raise ValueError('Неподдерживаемый формат пикселей: ' + export['PixelFormat'])
    if export['Format']=='Images' and export['Encoder']!='Png': raise ValueError('Для кадров GMFSS/VFSS выберите PNG.')

CODECS = {'X264': 'libx264', 'X265': 'libx265', 'Nvenc264': 'h264_nvenc', 'Nvenc265': 'hevc_nvenc', 'NvencAv1': 'av1_nvenc', 'SvtAv1': 'libsvtav1', 'VpxVp9': 'libvpx-vp9', 'Png': 'png'}

def execute(root, job):
    validate(job)
    engine, variant = job['ai'], job['model']
    base = root / 'runtime' / 'interpolation-cuda'
    weights = base / 'weights' / engine / variant
    if not valid(weights, engine): raise RuntimeError('Откройте «Модели» → «Загрузить выбранную модель».')
    # Add pip CUDA DLL directories without requiring a machine-wide CUDA Toolkit.
    handles = []
    site = Path(sys.executable).parent / 'Lib' / 'site-packages'
    for directory in [site / 'torch' / 'lib', *list((site / 'nvidia').glob('*/bin'))]:
        if directory.exists(): handles.append(os.add_dll_directory(str(directory)))
    os.environ['CUDA_PATH'] = str(site / 'nvidia' / 'cuda_runtime')
    os.environ['CUPY_CACHE_DIR'] = str(base / 'kernel-cache')
    os.environ['TORCH_HOME'] = str(base / 'torch-cache')
    gpu = str(job.get('config', {}).get('torchGpus', '0')).split(',')[0].strip()
    if not gpu.isdigit(): raise ValueError('GPU CUDA должен быть числом, например 0')
    os.environ['CUDA_VISIBLE_DEVICES'] = gpu
    import torch
    import cupy
    import cv2
    import numpy as np
    from torch.nn import functional as F
    if not torch.cuda.is_available(): raise RuntimeError('Для GMFSS_union и VFSS нужна NVIDIA GPU и совместимый драйвер CUDA 12.8.')
    emit('log', message=f'GPU: {torch.cuda.get_device_name(0)}; PyTorch {torch.__version__}; CuPy {cupy.__version__}')
    sys.path.insert(0, str(root / 'models-src' / engine))
    if engine == 'VFSS': from model.VFSS_infer_b import Model
    else: from model.gmfss import Model
    model = Model(); model.load_model(str(weights), -1); model.eval(); model.device()
    ffmpeg = next((root / 'runtime').rglob('ffmpeg.exe'))
    source = Path(job['input']); config = job.get('config', {})
    tempbase = Path(config.get('tempDirCustom') or root / 'Temp'); tempbase.mkdir(parents=True, exist_ok=True)
    temp = Path(tempfile.mkdtemp(prefix='flowframes-cuda-', dir=tempbase))
    emit('log', message='Временные кадры: ' + str(temp))
    flag = lambda key, default=False: str(config.get(key, default)).lower() == 'true'
    try:
        incoming = temp / 'input'; incoming.mkdir()
        emit('progress', value=.01, message='Извлечение кадров…')
        if source.is_dir():
            files = sorted([p for p in source.iterdir() if p.suffix.lower() in ('.png','.jpg','.jpeg','.bmp')], key=lambda p: [int(x) if x.isdigit() else x for x in re.split('(\d+)', p.name)])
            if job.get('trim'): raise ValueError('Для папки кадров отключите обрезку видео.')
        else:
            args = [ffmpeg, '-hide_banner', '-y']
            if job.get('trim'): args += ['-ss', job['trim_start'], '-to', job['trim_end']]
            args += ['-i', source, '-map', '0:v:0', '-vsync', '0', incoming / '%09d.png']
            run(args); files = sorted(incoming.glob('*.png'))
        if not files: raise ValueError('В исходнике нет кадров')
        raw = cv2.imread(str(files[0]))
        if raw is None: raise ValueError('Не удалось прочитать первый кадр')
        h, w = raw.shape[:2]
        limit = int(config.get('maxVidHeight', '0'))
        if limit > 0 and h > limit: w, h = max(2, round(w * limit / h)), limit
        w, h = w + w % 2, h + h % 2
        ph, pw = ((h + 63) // 64)*64, ((w + 63) // 64)*64
        cache = OrderedDict()
        def frame(i):
            i = max(0, min(i, len(files)-1))
            if i not in cache:
                image = cv2.imread(str(files[i]))
                if image is None: raise ValueError(f'Повреждённый кадр: {files[i]}')
                image = cv2.resize(image, (w,h))[:,:,::-1].copy()
                tensor = torch.from_numpy(image.transpose(2,0,1)).cuda().unsqueeze(0).float()/255
                cache[i] = (image, F.interpolate(tensor, (ph,pw), mode='bilinear', align_corners=False))
                while len(cache)>4: cache.popitem(last=False)
            return cache[i]
        generated = temp / 'output'; generated.mkdir()
        factor = job['factor']; index = 0
        scale = .5 if max(w,h) >= 2560 else 1.
        torch.set_grad_enabled(False)
        with torch.inference_mode():
            for i in range(len(files)):
                checkpoint()
                prev, a, b, nex = frame(i-1)[1], frame(i), frame(i+1), frame(i+2)[1]
                context = (prev,a[1],b[1],nex) if engine == 'VFSS' else (a[1],b[1])
                cut = flag('scnDetect',True) and float(np.abs(a[0].astype(float)-b[0].astype(float)).mean()/255) > float(config.get('scnDetectValue', '.2'))
                reuse = model.reuse(*context, scale) if i < len(files)-1 and not cut else None
                for step in range(factor):
                    checkpoint()
                    if step == 0 or i == len(files)-1 or cut: out = a[0]
                    else:
                        mid = model.inference(*context, reuse, step/factor)
                        mid = F.interpolate(mid,(h,w),mode='bilinear',align_corners=False)
                        out = (mid[0].clamp(0,1)*255).byte().cpu().numpy().transpose(1,2,0)
                    if not cv2.imwrite(str(generated / f'{index:09d}.png'), out[:,:,::-1]): raise IOError('Не удалось сохранить кадр: проверьте свободное место')
                    index += 1
                emit('progress', value=.05+.85*(i+1)/len(files), message=f'{engine}: {i+1}/{len(files)} кадров')
        destination = Path(job['output_dir']); destination.mkdir(parents=True,exist_ok=True)
        name = f'{source.stem}-{factor}x-{engine}-{variant}-{time.time_ns()}'
        export = job['export']; outpath = destination / (name + '.' + export['Format'].lower())
        if export['Format'] == 'Images':
            outpath = destination / name; shutil.copytree(generated,outpath)
        else:
            rate = Fraction(job['fps'])*factor/int(job.get('speed',1))
            args = [ffmpeg,'-hide_banner','-y','-framerate',str(rate),'-i',generated / '%09d.png']
            audio = not source.is_dir() and flag('keepAudio',True) and job.get('speed',1)==1
            if not source.is_dir():
                if job.get('trim'): args += ['-ss',job['trim_start'],'-to',job['trim_end']]
                args += ['-i',source]
            args += ['-map','0:v:0']
            if audio: args += ['-map','1:a?','-c:a','aac']
            if not source.is_dir() and flag('keepSubs',True) and job.get('speed',1)==1:
                args += ['-map','1:s?', '-c:s', 'copy' if export['Format']=='Mkv' else 'mov_text'] if export['Format']!='Webm' else []
            if not source.is_dir() and flag('keepMeta',True): args += ['-map_metadata','1']
            codec = CODECS[export['Encoder']]
            args += ['-c:v',codec,'-pix_fmt',export['PixelFormat'].lower()]
            q = export['Quality']; crf = int(export.get('CustomQuality','18')) if q=='Custom' else {'Lossless':0,'VeryHigh':16,'High':18,'Medium':23,'Low':28}.get(q,18)
            args += ['-cq' if 'nvenc' in codec else '-crf',str(crf)]
            if codec in ('libx264','libx265'): args += ['-preset',config.get('ffEncPreset','fast')]
            if codec=='libvpx-vp9': args += ['-b:v','0']
            args += [outpath]
            emit('progress',value=.92,message='Кодирование результата…'); run(args)
        checkpoint()
        emit('complete',output_path=str(outpath),message='Готово')
    finally:
        if not flag('keepTempFolder') and temp.resolve().parent == tempbase.resolve() and temp.name.startswith('flowframes-cuda-'):
            shutil.rmtree(temp)

if __name__ == '__main__':
    parser=argparse.ArgumentParser(); parser.add_argument('--root',required=True); parser.add_argument('--job',required=True); args=parser.parse_args()
    threading.Thread(target=commands,daemon=True).start()
    try: execute(Path(args.root),json.loads(Path(args.job).read_text(encoding='utf-8-sig')))
    except InterruptedError: emit('cancelled')
    except Exception as e:
        import traceback
        traceback.print_exc(file=sys.stderr); emit('error',message=str(e)); sys.exit(1)
