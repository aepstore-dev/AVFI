"""Live service integration test. Writes only under work/ae-test and its own jobs."""
import json,os,time,urllib.request,urllib.error,uuid,subprocess
from pathlib import Path
root=Path(__file__).resolve().parents[1]
ep=json.loads((Path(os.environ['LOCALAPPDATA'])/'AVFI/api/endpoint.json').read_text())
def req(method,route,data=None,auth=True):
    r=urllib.request.Request(ep['url']+route,data=json.dumps(data).encode() if data is not None else None,method=method,headers={'Content-Type':'application/json',**({'Authorization':'Bearer '+ep['token']} if auth else {})})
    with urllib.request.urlopen(r,timeout=180) as response:return json.load(response)
try: req('GET','/v1/health',auth=False);raise AssertionError('Unauthenticated access allowed')
except urllib.error.HTTPError as e: assert e.code==401
def submit(mode,**extra):
    data=dict(request_id=str(uuid.uuid4()),kind='ae',mode=mode,source={'path':str(root/'work/ae-test/input.mov')},output_dir=str(root/'work/ae-test'),alpha=False,**extra)
    first=req('POST','/v1/jobs',data);again=req('POST','/v1/jobs',data);assert first['id']==again['id']
    different={**data,'alpha':True}
    try:req('POST','/v1/jobs',different);raise AssertionError('Accepted changed duplicate')
    except urllib.error.HTTPError as e:assert e.code==400
    return data['request_id']
ids=[submit('interpolate',ai='RIFE_NCNN',model='rife-v4.26',factor=8),submit('depth',depth={'provider':'directml','device_id':0}),submit('depth',depth={'provider':'cpu'})]
req('POST','/v1/jobs/'+ids[-1]+'/cancel')
assert req('GET','/v1/jobs/'+ids[-1])['state']=='cancelled'
(root/'work/ae-test/live-ids.json').write_text(json.dumps(ids))
deadline=time.time()+900
for id in ids[:2]:
    while time.time()<deadline:
        state=req('GET','/v1/jobs/'+id)
        if state['state'] in ('failed','cancelled','completed','interrupted'):break
        time.sleep(2)
    assert state['state']=='completed',state.get('error',state['state'])
    (root/'work/ae-test'/('result-'+state['request']['mode']+'.json')).write_text(json.dumps(state['result']))
    if state['request']['mode']=='interpolate':
        probe=root/'runtime/dlss5-visual-enhancer-v7.0/bin/ffmpeg/bin/ffprobe.exe'
        metadata=json.loads(subprocess.check_output([str(probe),'-v','error','-count_frames','-show_streams','-of','json',state['result']['output_path']]))['streams'][0]
        assert metadata['nb_read_frames']=='960' and metadata['avg_frame_rate']=='24/1' and float(metadata['duration'])==40,metadata
    else:
        frames=list(Path(state['result']['output_path']).parent.glob('*.png'))
        assert len(frames)==120 and all(f.read_bytes()[24]==16 for f in frames),'Expected 120 16-bit depth frames'
    print(state['request']['mode'],state['result'],flush=True)
print('API auth, idempotency, conflict, sequential work and queued cancellation passed')
