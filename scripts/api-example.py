"""python api-example.py A:/Video/input.mov A:/Video/output"""
import json,os,sys,time,uuid,urllib.request
from pathlib import Path
endpoint=json.loads((Path(os.environ['LOCALAPPDATA'])/'AVFI/api/endpoint.json').read_text())
def request(method,route,data=None):
    req=urllib.request.Request(endpoint['url']+route,method=method,data=json.dumps(data).encode() if data else None,headers={'Authorization':'Bearer '+endpoint['token'],'Content-Type':'application/json'})
    with urllib.request.urlopen(req) as response:return json.load(response)
job=request('POST','/v1/jobs',dict(request_id=str(uuid.uuid4()),kind='ae',mode='interpolate',source={'path':sys.argv[1]},output_dir=sys.argv[2],ai='RIFE_NCNN',model='rife-v4.26',factor=8,alpha=False))
while True:
    state=request('GET','/v1/jobs/'+job['id']);print(state['state'],state.get('stage'),state.get('progress'))
    if state['state'] in ('completed','failed','cancelled','interrupted'): print(state.get('result') or state.get('error'));break
    time.sleep(1)
