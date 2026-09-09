"""Controlled NR A/B experiment; all outputs are native NR, never substitute filters."""
import html
import json
from pathlib import Path
import subprocess
import sys
import threading
import time
from dataclasses import asdict

def variants(job):
    common = dict(nr_intensity=float(job.get('intensity',1)), nr_style=job.get('style','Default'), local_tone_strength=float(job.get('tone',1)), local_structure_strength=float(job.get('structure',1)), skin_structure_strength=float(job.get('skin',-1)), nr_preset=job.get('nr_preset','Default'))
    result = [('01_original_guides', dict(common, motion_mode='legacy', automatic_mask=False)), ('02_validated_guides', dict(common, motion_mode='validated', automatic_mask=False)), ('03_automatic_mask', dict(common, motion_mode='validated', automatic_mask=True))]
    for preset in range(1,4):
        result.append((f'0{preset+3}_preset_{preset}',dict(common, motion_mode='validated', automatic_mask=False, nr_preset=f'Preset #{preset}',nr_style='Cinematic',nr_intensity=2.,local_tone_strength=2.,local_structure_strength=2.,skin_structure_strength=2.)))
    result.append(('07_two_pass',dict(result[3][1])))
    return result

def write_index(folder, results):
    cards=['<article><h2>Исходник</h2><video src="source.mkv" controls muted></video></article>']
    for item in results:
        name=html.escape(item['name'])
        if 'output' in item:
            # Browser preview uses an H.264 MP4 copy, keeping the original NR result.
            cards.append(f'<article><h2>{name}</h2><video src="{html.escape(item["preview"])}" controls muted></video><p>Разница пикселей: {item.get("difference",0):.2f}/255. Это не оценка качества.</p></article>')
        else: cards.append(f'<article><h2>{name}</h2><pre>{html.escape(item.get("error","Ошибка"))}</pre></article>')
    page='''<!doctype html><meta charset="utf-8"><title>Flowframes · NR A/B</title><style>body{background:#202124;color:#eee;font:15px Segoe UI;padding:24px}main{display:grid;grid-template-columns:repeat(auto-fit,minmax(400px,1fr));gap:16px}article{background:#303236;border-radius:10px;padding:16px}video{width:100%;max-height:480px}button{padding:12px;border:0;border-radius:6px;background:#009ea5;color:white}pre{white-space:pre-wrap}</style><h1>NR: сравнение одинакового фрагмента</h1><p>01–03 меняют только движение и автоматическую маску. 04–06 проверяют NR-пресеты с одинаковой максимальной интенсивностью. Большая разница не означает лучшее качество.</p><button onclick="document.querySelectorAll('video').forEach(v=>{v.currentTime=0;v.play().catch(()=>{})})">Запустить синхронно</button><button onclick="document.querySelectorAll('video').forEach(v=>v.pause())">Пауза</button><main>'''+''.join(cards)+'</main>'
    (folder/'index.html').write_text(page.replace('src="source.mkv"','src="source.mp4"'),encoding='utf-8')

def run_diagnostic(runtime, job, emit):
    from src.core.jobs import JobController, Cancelled
    from src.core.paths import FFMPEG
    from src.neural_rendering.video.models import ConversionOptions
    from src.neural_rendering.video.processor import convert_video
    from compare import compare_videos
    controller=JobController()
    def listen():
        for line in sys.stdin:
            if line.strip()=='cancel': controller.stop(); return
        controller.stop()
    threading.Thread(target=listen,daemon=True).start()
    folder=Path(job['output_dir'])/('NR-AB-'+str(time.time_ns())); folder.mkdir(parents=True)
    clip=folder/'source.mp4'
    seconds=float(job.get('test_seconds',3)); start=float(job.get('test_start',0))
    if not 1<=seconds<=10 or start<0: raise ValueError('Тест: длительность 1–10 секунд, начало неотрицательное.')
    def ffmpeg(args):
        with subprocess.Popen([str(FFMPEG),'-hide_banner','-loglevel','error','-y',*map(str,args)],stdout=subprocess.DEVNULL,stderr=subprocess.PIPE,creationflags=getattr(subprocess,'CREATE_NO_WINDOW',0)) as process:
            controller.register(process)
            _,errors=process.communicate()
            controller.unregister(process)
            if controller.cancel.is_set(): raise Cancelled('Cancelled')
            if process.returncode: raise RuntimeError(errors.decode(errors='replace'))
    results=[]
    try:
        emit('progress',value=0,message='Подготовка одинакового фрагмента для семи NR-вариантов…')
        ffmpeg(['-ss',str(start),'-i',job['input'],'-t',str(seconds),'-map','0:v:0','-an','-c:v','libx264','-crf','0','-preset','fast','-pix_fmt','yuv420p',clip])
        for i,(name,settings) in enumerate(variants(job)):
            if controller.cancel.is_set(): raise Cancelled('Cancelled')
            item=dict(name=name,settings=settings); results.append(item)
            try:
                options=ConversionOptions(**settings,upscaling_factor=1.,warmup_frames=0,codec='H.264',container='MKV',quality='Max',ai_gpu_uuid=job.get('ai_gpu','auto'),video_gpu_uuid=job.get('video_gpu','auto'))
                pass_source=clip
                passes=2 if name=='07_two_pass' else 1
                item['passes']=[]
                for pass_index in range(passes):
                    result=convert_video(pass_source,options,progress=lambda v,d:emit('progress',value=(i+(pass_index+float(v))/passes)/7,message=f'{name} · {pass_index+1}/{passes}: {d}'),output_dir=folder,controller=controller)
                    pass_source=Path(result.output_path)
                    item['passes'].append(asdict(result))
                item['output']=Path(result.output_path).name
                item['result']=asdict(result)
                report=json.loads(Path(result.report_path).read_text(encoding='utf-8'))
                (folder/(name+'.json')).write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf-8')
                comparison=compare_videos(clip,result.output_path,controller)
                item['difference']=comparison['mean_absolute_difference_255']
                item['preview']=name+'.mp4'
                ffmpeg(['-i',result.output_path,'-map','0:v:0','-an','-c:v','copy',folder/item['preview']])
            except Exception as exc:
                if controller.cancel.is_set(): raise
                item['error']=str(exc)
                emit('log',message=name+': '+str(exc))
                if i==0: raise
            finally:
                (folder/'experiment.json').write_text(json.dumps(dict(request=job,results=results),ensure_ascii=False,indent=2),encoding='utf-8')
                write_index(folder,results)
        emit('complete',output_path=str(folder/'index.html'),warnings=[r['name']+': '+r['error'] for r in results if 'error' in r],report_path=str(folder/'experiment.json'))
    except Exception:
        if controller.cancel.is_set(): emit('cancelled'); return 2
        raise
    finally: controller.terminate_processes()
    return 0
