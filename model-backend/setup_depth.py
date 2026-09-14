"""Separate CPU/DirectML runtime: never replace the CUDA environment's ONNX provider."""
import hashlib,json,os,subprocess,sys,urllib.request,zipfile
from pathlib import Path

def emit(kind,**v): print(json.dumps(dict(type=kind,**v)),flush=True)
def download(url,path,sha=None):
    tmp=path.with_suffix(path.suffix+'.partial')
    urllib.request.urlretrieve(url,tmp)
    if sha and hashlib.sha256(tmp.read_bytes()).hexdigest()!=sha: tmp.unlink(); raise ValueError('Download checksum mismatch')
    tmp.replace(path)
def setup(root):
    base=root/'runtime'/'depth'; base.mkdir(parents=True,exist_ok=True)
    cache=base/'cache'; cache.mkdir(exist_ok=True)
    os.environ.update(TEMP=str(cache),TMP=str(cache),PIP_CACHE_DIR=str(cache/'pip'))
    pyhome=base/'python'; py=pyhome/'python.exe'
    if not py.exists():
        archive=cache/'python.zip'; download('https://www.python.org/ftp/python/3.11.9/python-3.11.9-embed-amd64.zip',archive)
        pyhome.mkdir(exist_ok=True)
        with zipfile.ZipFile(archive) as z:
            for name in z.namelist():
                if not (pyhome/name).resolve().is_relative_to(pyhome.resolve()): raise ValueError('Invalid archive path')
            z.extractall(pyhome)
    (pyhome/'python311._pth').write_text('python311.zip\n.\nLib/site-packages\n../../../model-backend\nimport site\n')
    if not (base/'environment.json').exists():
        emit('progress',value=.1,message='Installing isolated DepthMap runtime')
        pip=cache/'get-pip.py'; download('https://bootstrap.pypa.io/get-pip.py',pip)
        subprocess.run([str(py),str(pip)],check=True,stdout=sys.stderr)
        subprocess.run([str(py),'-m','pip','install','numpy==1.26.4','opencv-python-headless==4.11.0.86','onnxruntime-directml==1.20.1'],check=True,stdout=sys.stderr)
        subprocess.run([str(py),'-c','import onnxruntime,cv2,numpy; assert "DmlExecutionProvider" in onnxruntime.get_available_providers()'],check=True)
        (base/'environment.json').write_text('{"version":1}')
    manifest=json.loads((root/'model-backend'/'depth-model.json').read_text())
    model=base/'model.onnx'
    if not model.exists() or hashlib.sha256(model.read_bytes()).hexdigest()!=manifest['sha256']:
        emit('progress',value=.7,message='Downloading verified Depth Anything V2 Small')
        download(manifest['url'],model,manifest['sha256'])
    emit('complete',message='DepthMap installed')
if __name__=='__main__':
    try: setup(Path(sys.argv[1]).resolve())
    except Exception as e: emit('error',message=str(e)); sys.exit(1)
