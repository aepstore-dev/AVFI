"""Media plumbing tests use a deterministic CPU stand-in, not an actual AI model."""
import importlib.util
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import types
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / 'model-backend'))
import interpolate as adapter

class Validation(unittest.TestCase):
    def test_arbitrary_factors_and_last_frame_duration(self):
        for n in (1,2,3,5):
            for f in (2,4,8,12):
                samples=list(adapter.times(n,f))
                self.assertEqual(len(samples),n*f)
                self.assertEqual(samples[-1],(n-1,(f-1)/f))
    def test_invalid_model_rejected(self):
        with self.assertRaises(ValueError): adapter.validate({'ai':'VFSS','model':'../../outside'})

class MediaPipeline(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        import torch
        import numpy as np
        import cv2
        cls.torch, cls.np, cls.cv2 = torch,np,cv2
    def test_both_adapters_export_all_factors(self):
        torch,np,cv2=self.torch,self.np,self.cv2
        class StandIn:
            def load_model(self,*args): pass
            def eval(self): pass
            def device(self): pass
            def reuse(self,*args): return None
            def inference(self,*args):
                tensors=args[:-2]; t=args[-1]
                a,b=tensors[1:3] if len(tensors)==4 else tensors
                return a*(1-t)+b*t
        module=types.ModuleType('model'); module.__path__=[]
        g=types.ModuleType('model.gmfss'); g.Model=StandIn
        v=types.ModuleType('model.VFSS_infer_b'); v.Model=StandIn
        with tempfile.TemporaryDirectory(dir=ROOT/'work',prefix='adapter-test-') as td:
            base=Path(td); source=base/'frames'; source.mkdir()
            for i in range(3): cv2.imwrite(str(source/f'{i}.png'),np.full((64,64,3),i*50,dtype=np.uint8))
            # Use the installed binary directory without copying the large runtime.
            runtime=base/'runtime'; runtime.mkdir()
            ffmpeg=next((ROOT/'runtime'/'dlss5-visual-enhancer-v7.0').rglob('ffmpeg.exe'))
            import shutil
            shutil.copy2(ffmpeg,runtime/'ffmpeg.exe')
            probe=next((ROOT/'runtime'/'dlss5-visual-enhancer-v7.0').rglob('ffprobe.exe'))
            for engine,variant in [('GMFSS_union','prototype_vanillagan'),('VFSS','anime')]:
                weights=runtime/'interpolation-cuda'/'weights'/engine/variant; weights.mkdir(parents=True)
                from setup_models import REQUIRED
                for name in REQUIRED[engine]: (weights/name).write_bytes(b'0'*1025)
                for factor in (2,4,8,12):
                    job={'ai':engine,'model':variant,'input':str(source),'output_dir':str(base/'results'),'factor':factor,'fps':'24000/1001','speed':1,'config':{'tempDirCustom':str(base/'temp'),'scnDetect':'False'},'export':{'Format':'Mp4','Encoder':'X264','PixelFormat':'Yuv420P','Quality':'High'}}
                    events=[]
                    with patch.dict(sys.modules,{'model':module,'model.gmfss':g,'model.VFSS_infer_b':v}), patch.object(torch.cuda,'is_available',return_value=True), patch.object(torch.cuda,'get_device_name',return_value='CPU test stand-in'), patch.object(torch.Tensor,'cuda',lambda self:self), patch.object(adapter,'emit',lambda kind,**data:events.append(dict(type=kind,**data))):
                        adapter.execute(base,job)
                    complete=[e for e in events if e['type']=='complete']
                    self.assertEqual(len(complete),1)
                    info=json.loads(subprocess.check_output([str(probe),'-v','error','-count_frames','-select_streams','v:0','-show_entries','stream=nb_read_frames,r_frame_rate','-of','json',complete[0]['output_path']]))['streams'][0]
                    self.assertEqual(int(info['nb_read_frames']),3*factor)
                    self.assertEqual(adapter.Fraction(info['r_frame_rate']),adapter.Fraction('24000/1001')*factor)
                    self.assertFalse(list((base/'temp').iterdir()))

if __name__=='__main__': unittest.main()
