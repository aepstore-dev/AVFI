'use strict';
const fs=require('fs'),path=require('path'),http=require('http'),cp=require('child_process'),crypto=require('crypto'),{URL}=require('url');
const $=id=>document.getElementById(id), settingsIds=['uiSize','appPath','folder','format','template','mode','model','factor','nrPreset','intensity','passes','scale','device','gpu','invert','alpha'];
const settingsWindow=document.body.dataset.settingsWindow==='true';
const settingsFile=path.join(process.env.LOCALAPPDATA,'AVFI','ae-settings.json');
function readSettings(){try{return JSON.parse(fs.readFileSync(settingsFile,'utf8'));}catch(e){return JSON.parse(localStorage.getItem('avfi.settings')||'{}');}}
let saved=readSettings(), selected=null, connection=null, busy=false;
let current=JSON.parse(localStorage.getItem('avfi.job')||'null'), lastState=null, polling=false;
for(const id of settingsIds) if(saved[id]!==undefined) $(id).type==='checkbox'?$(id).checked=saved[id]:$(id).value=saved[id];

// Inline CEP scripts do not reliably use the client directory as Node's __dirname.
let extensionRoot;
try{
 const clientFile=decodeURIComponent(window.location.pathname).replace(/^\/(?=[A-Za-z]:)/,'');
 extensionRoot=path.dirname(path.dirname(clientFile));
}catch(e){extensionRoot=path.dirname(__dirname);}
const discovery=window.createAvfiDiscovery({fs,path,cp,env:process.env,extensionRoot});
let discoveryPending=null;
function discoverApp(){
 if(discoveryPending)return discoveryPending;
 discoveryPending=discovery.find($('appPath').value).then(found=>{
  if(found){
   $('appPath').value=found;
   if(!$('folder').value)$('folder').value=path.join(path.dirname(path.dirname(found)),'Output');
   $('appDiscoveryStatus').textContent='AVFI found';save();
  }else $('appDiscoveryStatus').textContent='AVFI not found. Browse to AVFI.exe if using a portable installation.';
  return found;
 }).finally(()=>{discoveryPending=null;});
 return discoveryPending;
}
const uuid=()=>crypto.randomUUID?crypto.randomUUID():[4,2,2,2,6].map(n=>crypto.randomBytes(n).toString('hex')).join('-');
function save(){
 const shared=readSettings();
 for(const id of settingsIds){const value=$(id).type==='checkbox'?$(id).checked:$(id).value;if(['model','template'].includes(id)&&!value)continue;if(value!==saved[id])shared[id]=value;}
 saved=shared;localStorage.setItem('avfi.settings',JSON.stringify(saved));
 fs.mkdirSync(path.dirname(settingsFile),{recursive:true});fs.writeFileSync(settingsFile,JSON.stringify(saved),'utf8');
 translate();modes();
}
function reloadSettings(){saved=readSettings();for(const id of settingsIds)if(saved[id]!==undefined){if(['model','template'].includes(id)&&![...$(id).options].some(x=>x.value===saved[id])){const o=document.createElement('option');o.value=o.textContent=saved[id];$(id).appendChild(o);}$(id).type==='checkbox'?$(id).checked=saved[id]:$(id).value=saved[id];}translate();modes();}
async function refreshTemplates(){const items=await host('templates',{format:$('format').value});const previous=$('template').value||saved.template;$('template').innerHTML='';for(const name of items){const o=document.createElement('option');o.value=o.textContent=name;$('template').appendChild(o);}if(items.includes(previous))$('template').value=previous;if(!items.length)throw Error('No compatible '+$('format').value.toUpperCase()+' Output Module available in AE');save();}
function openSettings(){save();window.__adobe_cep__.requestOpenExtension('dev.aepstore.avfi.settings','');}
function translate(){document.body.classList.toggle('comfortable',$('uiSize').value==='comfortable');}
function modes(){
 const factor=Number($('factor').value);
 for(const option of $('model').options){
  const fixed=JSON.parse(option.dataset.factors||'[]');
  if(option.dataset.available!==undefined)option.disabled=option.dataset.available==='false'||(fixed.length>0&&!fixed.includes(factor));
 }
 if($('model').selectedOptions[0]?.disabled){
  const options=[...$('model').options].filter(x=>!x.disabled&&x.value);
  const best=options.find(x=>x.dataset.default==='true'&&JSON.parse(x.value).ai==='RIFE_NCNN')||options.find(x=>x.dataset.default==='true')||options[0];
  if(best)$('model').value=best.value;
 }
 const m=$('mode').value;
 $('factorRow').hidden=!['interpolate','both'].includes(m);
 $('scaleRow').hidden=!['nr','both'].includes(m);
 for(const [id,mode] of Object.entries({interpolateMode:'interpolate',nrMode:'nr',bothMode:'both',depthMode:'depth'})){
  $(id).classList.toggle('active',m===mode);
  $(id).setAttribute('aria-pressed',String(m===mode));
 }
 $('start').textContent=m==='depth'?'Generate depth':'Start processing';
}
function status(s){$('status').textContent=s;}
function log(s){$('log').textContent=($('log').textContent+'\n'+s).slice(-40000);}
function host(method,args={}){return new Promise((resolve,reject)=>window.__adobe_cep__.evalScript('AVFI.call('+JSON.stringify(method)+','+JSON.stringify(JSON.stringify(args))+')',raw=>{try{const r=JSON.parse(raw);r.ok?resolve(r.value):reject(Error(r.error));}catch(e){reject(Error('AE bridge: '+raw));}}));}
function request(method,url,body,retried=false){return new Promise((resolve,reject)=>{const u=new URL(url,connection.url);const req=http.request(u,{method,headers:{Authorization:'Bearer '+connection.token,'Content-Type':'application/json'}},res=>{let text='';res.on('data',x=>text+=x);res.on('end',()=>{try{const data=JSON.parse(text);res.statusCode<300?resolve(data):reject(Error(data.error||text));}catch(e){reject(e);}});});req.on('error',reject);req.setTimeout(url==='/v1/health'?3000:120000,()=>req.destroy(Error('API timeout')));if(body)req.write(JSON.stringify(body));req.end();}).catch(async e=>{
 if(!retried&&url!=='/v1/health'&&['ECONNREFUSED','ECONNRESET','EPIPE'].includes(e.code)){connection=null;await connect();return request(method,url,body,true);}
 throw e;
});}
function connectionDiagnostic(event,details){
 try{const file=path.join(process.env.LOCALAPPDATA,'AVFI','ae-connection-'+(settingsWindow?'settings':'panel')+'.json');
 fs.writeFileSync(file,JSON.stringify({time:new Date().toISOString(),event,node:process.version,pid:process.pid,extensionRoot,localAppData:process.env.LOCALAPPDATA,...details}),'utf8');}catch(e){}
}
let connectPending=null;
function connect(){
 if(connectPending)return connectPending;
 connectPending=(async()=>{
  await discoverApp();let lastError;
  const appRoot=path.dirname(path.dirname($('appPath').value));
  const files=[path.join(appRoot,'WinUIData','api','endpoint.json'),path.join(process.env.LOCALAPPDATA,'AVFI','api','endpoint.json')];
  for(let i=0;i<40;i++){
   for(const file of files)try{
    let candidate=JSON.parse(fs.readFileSync(file,'utf8').replace(/^\uFEFF/,''));
    if(candidate.credentialsFile)candidate=JSON.parse(fs.readFileSync(candidate.credentialsFile,'utf8').replace(/^\uFEFF/,''));
    if(new URL(candidate.url).hostname!=='127.0.0.1')throw Error('Invalid API endpoint');
    connection=candidate;connectionDiagnostic('trying',{file,url:candidate.url,servicePid:candidate.pid});
    const health=await request('GET','/v1/health');
    const running=discovery.valid(path.join(health.root||'','app','AVFI.exe'));
    if(running){$('appPath').value=running;if(!$('folder').value)$('folder').value=path.join(health.root,'Output');save();}
    connectionDiagnostic('connected',{file,url:candidate.url,servicePid:candidate.pid});
    if($('status').textContent.startsWith('AVFI service unavailable'))status('Connected');
    return;
   }catch(e){lastError=e;connectionDiagnostic('failed',{file,url:connection?.url,error:e.message,code:e.code});}
   if(i===0){
    const exe=path.join(path.dirname($('appPath').value),'service','AVFI.Service.exe');
    if(!fs.existsSync(exe))throw Error('Select installed AVFI.exe in Settings');
    const child=cp.spawn(exe,[],{detached:true,stdio:'ignore',windowsHide:true});child.on('error',e=>log(e.message));child.unref();
   }
   await new Promise(r=>setTimeout(r,250));
  }
  throw Error('AVFI service unavailable: '+(lastError?.message||'connection failed'));
 })().finally(()=>{connectPending=null;});
 return connectPending;
}
let catalogPending=null;
function capabilities(){
 if(catalogPending)return catalogPending;
 const previous=$('model').value||saved.model;
 $('modelStatus').textContent='Loading models…';$('model').disabled=true;
 catalogPending=(async()=>{
 try{
 await connect();
 const c=await request('GET','/v1/capabilities');$('model').innerHTML='';for(const ai of c.ais||[])for(const model of ai.models||[]){const option=document.createElement('option');option.value=JSON.stringify({ai:ai.id,model:model.Dir});option.disabled=ai.available===false;option.dataset.available=String(ai.available!==false);option.dataset.factors=JSON.stringify(model.FixedFactors||[]);option.dataset.default=String(!!model.IsDefault);option.dataset.alpha=String(!!model.alpha_verified);option.textContent=ai.id+' · '+model.Name+(model.SupportsAlpha?' · Alpha':'');$('model').appendChild(option);}for(const id of ['nrMode','bothMode']){$(id).disabled=!c.nr?.available;$(id).title=c.nr?.available?'':(c.nr?.detail||'Requires a compatible NVIDIA GPU');}for(const option of $('mode').options)if(['nr','both'].includes(option.value))option.disabled=!c.nr?.available; if(previous)$('model').value=previous;if(!$('model').value||$('model').selectedOptions[0]?.disabled){const available=[...$('model').options].find(x=>!x.disabled&&x.dataset.default==='true'&&JSON.parse(x.value).ai==='RIFE_NCNN')||[...$('model').options].find(x=>!x.disabled);if(available)$('model').value=available.value;}
 modes();
 const available=[...$('model').options].filter(x=>!x.disabled);
 $('modelStatus').textContent=available.length?available.length+' models available':'No compatible models installed. Install a model in AVFI.';
 $('model').disabled=!available.length;
 if(!available.length){const option=document.createElement('option');option.value='';option.textContent='No compatible models';option.disabled=true;option.selected=true;$('model').appendChild(option);}
 save();
 }catch(e){
 $('modelStatus').textContent='Could not load models: '+e.message;
 if(!$('model').options.length){const option=document.createElement('option');option.value='';option.textContent='Models unavailable';$('model').appendChild(option);}
 throw e;
 }finally{catalogPending=null;}
 })();
 return catalogPending;
}
function choose(folder){const r=window.cep.fs.showOpenDialogEx(false,folder,'AVFI','',folder?'':'');if(r.err||!r.data.length)return null;return r.data[0];}
async function start(){if(busy) return;busy=true;$('start').disabled=true;try{reloadSettings();selected=await host('selection');await discoverApp();save();if(!$('folder').value)throw Error('Choose an output folder in Settings');if(!selected)throw Error('Select a source');await capabilities();if(['interpolate','both'].includes($('mode').value)&&(!$('model').value||$('model').selectedOptions[0]?.disabled))throw Error('No compatible interpolation model selected');const id=uuid();let prepared;
 const model=JSON.parse($('model').value||'{}');if($('alpha').checked&&['interpolate','both'].includes($('mode').value)&&$('model').selectedOptions[0]?.dataset.alpha!=='true')throw Error('No verified alpha support for this model');if(Number($('passes').value)>1&&Number($('scale').value)!==1&&['nr','both'].includes($('mode').value))throw Error('Multiple NR passes require scale 1');
 const renderFolder=path.join($('folder').value,id);fs.mkdirSync(renderFolder,{recursive:true});
 if(selected.external)prepared={source:{path:selected.path},target:null};else {await refreshTemplates();prepared=await host('prepare',{target:selected,folder:renderFolder,format:$('format').value,template:$('template').value});}
 const job={request_id:id,kind:'ae',source:prepared.source,mode:$('mode').value,ai:model.ai,model:model.model,factor:Number($('factor').value),output_dir:$('folder').value,alpha:$('mode').value!=='depth'&&$('alpha').checked,depth:{provider:$('device').value,device_id:Number($('gpu').value),invert:$('invert').checked,input_size:518},nr:{style:$('nrPreset').value,intensity:Number($('intensity').value),nr_passes:Number($('passes').value),scale:Number($('scale').value)}};
 await request('POST','/v1/jobs',job);current={id,target:prepared.target,after:0,imported:false};persist();status('Queued');
 }finally{busy=false;$('start').disabled=!!current&&!current.imported;}}
function persist(){localStorage.setItem('avfi.job',JSON.stringify(current));}
async function poll(){if(!current||current.finished||busy||polling||(settingsWindow&&!current.install))return;polling=true;try{if(!connection)await connect();const s=await request('GET','/v1/jobs/'+current.id+'?after='+(current.after||0));lastState=s;$('cancel').disabled=!['queued','running'].includes(s.state);$('progress').hidden=false;for(const e of s.events){current.after=e.sequence;if(e.message)log(e.message);}persist();if(!busy)status(current.notice||((s.stage||'')+' · '+s.state+(s.error?' · '+s.error:'')));$('progress').value=s.progress||0;
 if(['failed','cancelled','interrupted'].includes(s.state)){current.finished=true;persist();$('start').disabled=false;}
 if(s.state==='completed'){ $('start').disabled=false;$('progress').value=1;if(s.result&&s.result.output_path&&!current.imported&&!current.pending){const result=await host('import',{id:current.id,target:current.target,result:s.result});current.imported=!!result.imported;current.pending=!!result.pending;persist();if(result.message){status(result.message);log(result.message);current.notice=result.message;persist();}}}
 }catch(e){connection=null;status(e.message);} finally {polling=false;} }
function action(id,fn){$(id).onclick=()=>Promise.resolve().then(fn).catch(e=>{status(e.message);log(e.stack||e.message);});}
action('locate',()=>{const p=choose(false);if(p){const found=discovery.valid(p);if(!found)throw Error('Choose AVFI.exe with the service folder beside it');$('appPath').value=found;save();return capabilities();}});
action('autoFind',async()=>{await capabilities();});
action('refreshModels',capabilities);
action('chooseFolder',()=>{const p=choose(true);if(p){$('folder').value=p;save();}});
action('templates',refreshTemplates);
action('start',start);action('cancel',async()=>{if(current){await connect();await request('POST','/v1/jobs/'+current.id+'/cancel');}});
action('import',async()=>{if(lastState&&lastState.result){const r=await host('import',{id:current.id,target:current.target,result:lastState.result,manual:true});current.imported=!!r.imported;persist();}});
action('open',()=>{const p=lastState&&lastState.result?path.dirname(lastState.result.output_path):$('folder').value;if(fs.existsSync(p))cp.execFile('explorer.exe',[p],{windowsHide:true});});
action('installDepth',async()=>{await connect();const id=uuid();await request('POST','/v1/jobs',{request_id:id,kind:'ae',mode:'depth-install',output_dir:$('folder').value});current={id,after:0,imported:true,install:true};persist();});
action('settingsTop',openSettings);
action('settingsButton',openSettings);
action('closeSettings',()=>window.__adobe_cep__.closeExtension());
action('depthMode',()=>{$('mode').value='depth';save();});
for(const [id,mode] of Object.entries({interpolateMode:'interpolate',nrMode:'nr',bothMode:'both'}))action(id,()=>{$('mode').value=mode;save();});
document.addEventListener('keydown',e=>{if(e.key==='Escape'&&settingsWindow)window.__adobe_cep__.closeExtension();});
settingsIds.forEach(id=>$(id).addEventListener('change',save));translate();modes();setInterval(poll,1000);capabilities().catch(e=>status(e.message));if(current)poll();

if(settingsWindow){$('settingsPanel').hidden=false;$('settingsPanel').appendChild($('jobBar'));refreshTemplates().catch(e=>status(e.message));}
window.addEventListener('focus',()=>{if(!busy)reloadSettings();});
