import sys
from pathlib import Path
import unittest
import cv2
import numpy as np
ROOT=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/'runtime'/'dlss5-visual-enhancer-v7.0'))
from src.neural_rendering.video.guides import TemporalGuideGenerator

class Guides(unittest.TestCase):
    def test_cycle_rejects_inconsistent_and_out_of_bounds_vectors(self):
        flow=np.zeros((32,64,2),np.float32); flow[...,0]=-4
        reverse=-flow
        out,mask=TemporalGuideGenerator.validate_flow(flow,reverse)
        self.assertTrue(mask[:,4:].all()); self.assertFalse(mask[:,:4].any())
        self.assertTrue(np.all(out[:,4:,0]==-4))
        reverse[...,0]=0
        out,mask=TemporalGuideGenerator.validate_flow(flow,reverse)
        self.assertFalse(mask.any()); self.assertTrue(np.all(out==0))
    def test_invalid_vectors_do_not_reach_fp16_stream(self):
        flow=np.full((8,8,2),np.nan,np.float32)
        out,mask=TemporalGuideGenerator.validate_flow(flow,np.zeros_like(flow))
        self.assertTrue(np.isfinite(out).all()); self.assertFalse(mask.any())
    def test_motion_direction_and_units_on_translated_texture(self):
        rng=np.random.default_rng(4)
        image=cv2.GaussianBlur(rng.integers(20,230,(192,320),dtype=np.uint8),(5,5),0)
        current=cv2.warpAffine(image,np.float32([[1,0,6],[0,1,0]]),(320,192),borderMode=cv2.BORDER_REFLECT)
        rgba=lambda a:cv2.cvtColor(a,cv2.COLOR_GRAY2RGBA)
        guide=TemporalGuideGenerator(320,192,flow_width=160,mode='validated')
        self.assertTrue(guide.process(rgba(image)).reset)
        result=guide.process(rgba(current))
        self.assertFalse(result.reset)
        self.assertAlmostEqual(float(np.median(result.motion[30:-30,30:-30,0])),-6,delta=.7)
        self.assertEqual(result.motion.dtype,np.float16)
        self.assertEqual(result.motion.shape,(192,320,2))
    def test_scene_reset_and_zero_control(self):
        guide=TemporalGuideGenerator(64,64,mode='validated')
        guide.process(np.zeros((64,64,4),np.uint8))
        result=guide.process(np.full((64,64,4),255,np.uint8))
        self.assertTrue(result.reset); self.assertFalse(result.motion.any())

if __name__=='__main__': unittest.main()
