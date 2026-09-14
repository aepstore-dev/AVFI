"""Relative depth with scene-wide normalization and 16-bit image sequence output."""
import argparse,hashlib,json,sys
from pathlib import Path
import cv2
import numpy as np
import onnxruntime as ort

def emit(kind,**v): print(json.dumps(dict(type=kind,**v)),flush=True)
def normalized(depth,lo,hi,invert=False):
    value=np.clip((depth-lo)/max(hi-lo,1e-6),0,1)
    if invert: value=1-value
    return np.rint(value*65535).astype(np.uint16)
def prepare(image,size=518):
    h,w=image.shape[:2]; ratio=min(size/w,size/h); nw=max(1,round(w*ratio)); nh=max(1,round(h*ratio))
    resized=cv2.resize(image,(nw,nh),interpolation=cv2.INTER_CUBIC)
    padded=cv2.copyMakeBorder(resized,0,size-nh,0,size-nw,cv2.BORDER_REPLICATE)
    rgb=padded[:,:,::-1].astype(np.float32)/255
    rgb=(rgb-np.array([.485,.456,.406],np.float32))/np.array([.229,.224,.225],np.float32)
    return np.ascontiguousarray(rgb.transpose(2,0,1)[None]),(nh,nw)
def run(root,job):
    opts=job.get('depth',{}); provider=opts.get('provider','directml')
    if provider not in ('cpu','directml'): raise ValueError('Unknown execution provider')
    base=root/'runtime'/'depth'; model=base/'model.onnx'
    manifest=json.loads((root/'model-backend'/'depth-model.json').read_text())
    if hashlib.sha256(model.read_bytes()).hexdigest()!=manifest['sha256']: raise ValueError('Depth model checksum mismatch')
    so=ort.SessionOptions(); so.enable_mem_pattern=False; so.execution_mode=ort.ExecutionMode.ORT_SEQUENTIAL
    providers=['CPUExecutionProvider'] if provider=='cpu' else [('DmlExecutionProvider',{'device_id':str(opts.get('device_id',0))})]
    if provider=='directml' and 'DmlExecutionProvider' not in ort.get_available_providers(): raise ValueError('DirectML unavailable; select CPU explicitly')
    session=ort.InferenceSession(str(model),sess_options=so,providers=providers)
    if provider=='directml' and session.get_providers()[0]!='DmlExecutionProvider': raise ValueError('DirectML initialization failed')
    folder=Path(job['output_dir']); temp=folder/'depth-raw'; temp.mkdir(exist_ok=True); out=folder/'DepthMap';out.mkdir(exist_ok=True)
    cap=cv2.VideoCapture(job['input']); total=max(1,int(cap.get(cv2.CAP_PROP_FRAME_COUNT))); scenes=[]; scene=[]; lo=float('inf');hi=-float('inf');previous=None;i=0
    def finish():
        nonlocal scene,lo,hi
        if scene: scenes.append((scene,lo,hi))
        scene=[];lo=float('inf');hi=-float('inf')
    try:
        while True:
            ok,image=cap.read()
            if not ok: break
            thumbnail=cv2.resize(image,(64,36)).astype(np.float32)/255
            if previous is not None and np.mean(np.abs(thumbnail-previous))>.3: finish()
            previous=thumbnail
            tensor,(nh,nw)=prepare(image); depth=session.run(None,{'image':tensor})[0][0,:nh,:nw]
            depth=cv2.resize(depth,(image.shape[1],image.shape[0]),interpolation=cv2.INTER_LINEAR)
            if not np.isfinite(depth).all(): raise ValueError('Non-finite depth prediction')
            file=temp/f'{i:09d}.npy';np.save(file,depth);scene.append(i);lo=min(lo,float(depth.min()));hi=max(hi,float(depth.max()));i+=1
            emit('progress',value=.85*i/total,stage='depth',message=f'DepthMap {i}/{total}')
        finish()
    finally: cap.release()
    if not i: raise ValueError('No video frames decoded')
    done=0
    for indices,lo,hi in scenes:
        for index in indices:
            file=temp/f'{index:09d}.npy';image=normalized(np.load(file),lo,hi,opts.get('invert',False))
            if not cv2.imwrite(str(out/f'{index:09d}.png'),image): raise IOError('Cannot write depth frame')
            file.unlink();done+=1;emit('progress',value=.85+.15*done/i,stage='depth-export')
    (folder/'depth-report.json').write_text(json.dumps({'frames':i,'fps':job['fps'],'provider':session.get_providers(),'scenes':len(scenes),'normalization':'scene-min-max','near':'black' if opts.get('invert') else 'white'}))
    emit('complete',output_path=str(out/'000000000.png'))
if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('--root',type=Path,required=True);p.add_argument('--job',type=Path,required=True);a=p.parse_args()
    try: run(a.root,json.loads(a.job.read_text(encoding='utf-8-sig')))
    except Exception as e: emit('error',message=str(e));sys.exit(1)
