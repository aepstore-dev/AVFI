"""Exercises real trim/remux/compare/HTML with a stand-in for the GPU renderer."""
import sys,json,tempfile,shutil,unittest
from pathlib import Path
from dataclasses import dataclass
from unittest.mock import patch
ROOT=Path(__file__).resolve().parents[1]
sys.path[:0]=[str(ROOT/'flowframes/Flowframes/Dlss'),str(ROOT/'runtime/dlss5-visual-enhancer-v7.0')]
import nr_diagnostic as diag
@dataclass
class Result:
    output_path:str
    report_path:str
class Diagnostic(unittest.TestCase):
    def test_seven_comparisons_eight_real_pass_calls(self):
        with tempfile.TemporaryDirectory(dir=ROOT/'work',prefix='nr-test-') as td:
            folder=Path(td); calls=[]; events=[]
            def render(source,options,progress,output_dir,**kwargs):
                calls.append((Path(source),options))
                output=Path(output_dir)/f'render-{len(calls)}.mkv'
                # Content is MP4 here; FFmpeg probes the bitstream independently of extension.
                shutil.copy2(source,output)
                report=output.with_suffix('.json'); report.write_text('{}')
                return Result(str(output),str(report))
            with patch('src.neural_rendering.video.processor.convert_video',side_effect=render),patch.object(diag.threading,'Thread'):
                diag.run_diagnostic(ROOT/'runtime/dlss5-visual-enhancer-v7.0',dict(input=str(ROOT/'work/winui-test.mp4'),output_dir=str(folder),test_seconds=1),lambda kind,**data:events.append(dict(type=kind,**data)))
            self.assertEqual(len(calls),8)
            self.assertEqual(calls[-1][0].name,'render-7.mkv')
            result=events[-1]; self.assertEqual(result['type'],'complete')
            report=json.loads(Path(result['report_path']).read_text(encoding='utf-8'))
            self.assertEqual(len(report['results']),7)
            self.assertTrue(all('error' not in r for r in report['results']))
            self.assertTrue(all(r['difference'] < 1 for r in report['results']))
            page=Path(result['output_path']).read_text(encoding='utf-8')
            self.assertEqual(page.count('<video '),8)
            self.assertEqual(calls[0][1].motion_mode,'legacy')
            self.assertEqual(calls[1][1].motion_mode,'validated')
            self.assertTrue(calls[2][1].automatic_mask)

if __name__=='__main__':unittest.main()
