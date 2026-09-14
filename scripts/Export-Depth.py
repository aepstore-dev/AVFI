"""Build the AVFI 518px depth model from pinned official weights; validate against PyTorch."""
import argparse, hashlib, json, sys, urllib.request
from pathlib import Path
import numpy as np
import torch

p=argparse.ArgumentParser(); p.add_argument('--root',type=Path,required=True); a=p.parse_args()
base=a.root/'runtime'/'depth'; base.mkdir(parents=True,exist_ok=True)
weights=base/'depth_anything_v2_vits.pth'
expected='715fade13be8f229f8a70cc02066f656f2423a59effd0579197bbf57860e1378'
if not weights.exists(): urllib.request.urlretrieve('https://huggingface.co/depth-anything/Depth-Anything-V2-Small/resolve/main/depth_anything_v2_vits.pth',weights)
assert hashlib.sha256(weights.read_bytes()).hexdigest()==expected, 'Weight checksum mismatch'
sys.path.insert(0,str(a.root/'models-src'/'Depth-Anything-V2'))
from depth_anything_v2.dpt import DepthAnythingV2
torch.set_num_threads(4); torch.manual_seed(42)
model=DepthAnythingV2(encoder='vits',features=64,out_channels=[48,96,192,384]).eval()
model.load_state_dict(torch.load(weights,map_location='cpu',weights_only=True))
x=torch.rand(1,3,518,518)
onnx=base/'model.onnx'
torch.onnx.export(model,x,str(onnx),opset_version=17,input_names=['image'],output_names=['depth'],dynamo=False)
import onnxruntime as ort
session=ort.InferenceSession(str(onnx),providers=['CPUExecutionProvider'])
for seed in [1,2]:
 torch.manual_seed(seed); image=torch.rand(1,3,518,518)
 with torch.no_grad(): reference=model(image).numpy()
 actual=session.run(None,{'image':image.numpy()})[0]
 np.testing.assert_allclose(actual,reference,rtol=0.002,atol=0.002)
manifest={'id':'depth-anything-v2-small-518','source_commit':'a561b849ebae10a6f5ef49e26c83cbbcd36c71bf','weights_sha256':expected,'sha256':hashlib.sha256(onnx.read_bytes()).hexdigest(),'size':onnx.stat().st_size,'url':'https://github.com/aepstore-dev/AVFI/releases/download/v0.8.0/AVFI-Depth-Small-518.onnx','input_size':518,'license':'Apache-2.0'}
(a.root/'model-backend'/'depth-model.json').write_text(json.dumps(manifest,indent=2)+'\n')
print(json.dumps(manifest))
