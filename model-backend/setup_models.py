"""Local, restartable optional CUDA environment and official model downloads."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import urllib.request
import zipfile

VARIANTS = {'GMFSS_union': ['prototype_vanillagan', 'prototype_wgan'], 'VFSS': ['anime', 'real']}
REQUIRED = {'GMFSS_union': ['flownet.pkl', 'rife.pkl', 'metric.pkl', 'fusionnet.pkl'], 'VFSS': ['flownet.pkl', 'feat.pkl', 'metric.pkl', 'fusionnet.pkl']}
IDS = {'prototype_vanillagan': '1AsA7a4HNR4RjCeEmNUJWy5kY3dBC-mru', 'prototype_wgan': '1GAp9DljP1RCQXz0uu_GNn751NBMEQOUB'}

def emit(kind, **data):
    print(json.dumps(dict(type=kind, **data), ensure_ascii=False), flush=True)

def valid(folder, engine):
    return all((folder / name).is_file() and (folder / name).stat().st_size > 1024 for name in REQUIRED[engine])

def extract(archive, target):
    with zipfile.ZipFile(archive) as z:
        for name in z.namelist():
            if not (target / name).resolve().is_relative_to(target.resolve()):
                raise ValueError('Unsafe archive path')
        z.extractall(target)

def command(args):
    emit('log', message=' '.join(map(str, args)))
    subprocess.run(list(map(str, args)), check=True, stdout=sys.stderr)

def setup(root, engine, variant):
    if variant not in VARIANTS.get(engine, []):
        raise ValueError('Unknown model')
    base = root / 'runtime' / 'interpolation-cuda'
    base.mkdir(parents=True, exist_ok=True)
    cache = base / 'downloads'; cache.mkdir(exist_ok=True)
    os.environ.update(TEMP=str(cache), TMP=str(cache), PIP_CACHE_DIR=str(cache / 'pip'))
    pyhome = base / 'python'; py = pyhome / 'python.exe'
    if not py.exists():
        emit('progress', value=0.02, message='Загрузка локального Python 3.11…')
        archive = cache / 'python.zip'
        urllib.request.urlretrieve('https://www.python.org/ftp/python/3.11.9/python-3.11.9-embed-amd64.zip', archive)
        pyhome.mkdir(exist_ok=True); extract(archive, pyhome)
    (pyhome / 'python311._pth').write_text('python311.zip\n.\nLib/site-packages\n../../../model-backend\nimport site\n')
    if not (base / 'environment-v1.json').exists():
        pip = cache / 'get-pip.py'
        urllib.request.urlretrieve('https://bootstrap.pypa.io/get-pip.py', pip)
        command([py, pip])
        emit('progress', value=0.1, message='Установка PyTorch CUDA 12.8; требуется несколько ГБ…')
        command([py, '-m', 'pip', 'install', 'torch==2.7.1', 'torchvision==0.22.1', '--index-url', 'https://download.pytorch.org/whl/cu128'])
        command([py, '-m', 'pip', 'install', 'numpy==1.26.4', 'opencv-python==4.11.0.86', 'cupy-cuda12x==13.6.0', 'nvidia-cuda-runtime-cu12==12.8.90', 'nvidia-cuda-nvrtc-cu12==12.8.93', 'timm==0.5.4', 'einops==0.8.1', 'yacs==0.1.8', 'scipy==1.15.3', 'gdown==5.2.0'])
        command([py, '-c', 'import torch, torchvision, cupy, cv2, timm, einops, yacs; print(torch.__version__)'])
        (base / 'environment-v1.json').write_text(json.dumps({'torch': '2.7.1+cu128', 'python': '3.11.9', 'cupy': '13.6.0'}))
    target = base / 'weights' / engine / variant
    if not valid(target, engine):
        emit('progress', value=0.65, message='Загрузка весов из официального Google Drive…')
        stage = Path(tempfile.mkdtemp(prefix='weights-', dir=cache))
        if engine == 'GMFSS_union':
            archive = stage / 'weights.zip'
            command([py, '-m', 'gdown', IDS[variant], '-O', archive])
            extract(archive, stage / 'unpacked')
            matches = [p.parent for p in stage.rglob('flownet.pkl') if valid(p.parent, engine)]
        else:
            command([py, '-m', 'gdown', '--folder', 'https://drive.google.com/drive/folders/14ipRJCDBaiS1JUW-iGetTzAXgdeLVTB0', '-O', str(stage)])
            matches = [p.parent for p in stage.rglob('flownet.pkl') if p.parent.name == variant and valid(p.parent, engine)]
        if len(matches) != 1:
            raise RuntimeError('В загрузке не найдены все веса модели. Проверьте журнал и повторите установку.')
        target.mkdir(parents=True, exist_ok=True)
        for name in REQUIRED[engine]: shutil.copy2(matches[0] / name, target / name)
    emit('complete', message=f'{engine} / {variant}: компоненты установлены', output_path='')

if __name__ == '__main__':
    p = argparse.ArgumentParser(); p.add_argument('--root', required=True); p.add_argument('--job', required=True)
    a = p.parse_args()
    try:
        job = json.loads(Path(a.job).read_text(encoding='utf-8-sig'))
        setup(Path(a.root), job['ai'], job['model'])
    except Exception as e:
        emit('error', message=str(e)); sys.exit(1)
