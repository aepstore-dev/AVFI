const assert=require('node:assert/strict'),fs=require('node:fs'),path=require('node:path');
const {JSDOM}=require('jsdom');
const root=path.resolve(__dirname,'..'),html=fs.readFileSync(path.join(root,'ae/client/index.html'),'utf8');
const dom=new JSDOM(html,{url:'https://avfi.local',runScripts:'outside-only'});
const w=dom.window;
const {EventEmitter}=require('node:events');
w.apiFailure=false;w.apiPort=9999;let shared={};
const catalog={ais:[{id:'RIFE_NCNN',available:true,models:[{Dir:'rife-v2.3',Name:'RIFE 2.3',FixedFactors:[2]},{Dir:'rife-v4.25',Name:'RIFE 4.25'}]},{id:'RIFE_CUDA',available:false,models:[{Dir:'cuda',Name:'CUDA model'}]}],nr:{available:true}};
w.require=n=>n==='fs'?{...fs,existsSync:()=>true,mkdirSync:()=>{},writeFileSync:(p,value)=>{if(String(p).endsWith('ae-settings.json'))shared=JSON.parse(value);},readFileSync:p=>JSON.stringify(String(p).endsWith('ae-settings.json')?shared:String(p).endsWith('physical-endpoint.json')?{url:'http://127.0.0.1:'+w.apiPort,token:'test'}:String(p).includes('WinUIData')?{credentialsFile:'A:/physical-endpoint.json'}:String(p).endsWith('endpoint.json')?{url:'http://127.0.0.1:9998',token:'stale'}:{app:path.join(root,'app','AVFI.exe')})}:n==='http'?{
 request:(url,options,callback)=>{
  assert(url instanceof require('url').URL,'Node HTTP requires Node URL');const req=new EventEmitter();req.setTimeout=()=>{};req.write=()=>{};req.end=()=>process.nextTick(()=>{if(Number(url.port)!==w.apiPort){req.emit('error',Object.assign(Error('Refused old port'),{code:'ECONNREFUSED'}));return;}
   const res=new EventEmitter();res.statusCode=w.apiFailure&&url.pathname==='/v1/capabilities'?500:200;callback(res);
   res.emit('data',JSON.stringify(res.statusCode===500?{error:'Test catalog failure'}:url.pathname==='/v1/health'?{root}:url.pathname.startsWith('/v1/jobs/')?{state:'failed',stage:'render',error:'Old render error',events:[]}:catalog));res.emit('end');
  });return req;
 }
}:require(n);
const opened=[],hostCalls=[];w.__adobe_cep__={requestOpenExtension:id=>opened.push(id),closeExtension:()=>opened.push('closed'),evalScript:(code,callback)=>{const method=JSON.parse(code.match(/AVFI.call\(("[^"]+")/)[1]);hostCalls.push(method);if(method==='prepare'&&w.prepareFailure){callback(JSON.stringify({ok:false,error:'Snapshot save failed'}));return;}callback(JSON.stringify({ok:true,value:method==='selection'?{compId:1,layerId:2,sourceId:3,kind:'comp'}:method==='templates'?['High Quality']:{source:{path:'D:/test.mov'},target:{compId:1,layerId:2}}}));}};
w.process=process;w.__dirname=path.join(root,'ae/client');w.setInterval=()=>0;
w.eval(fs.readFileSync(path.join(root,'ae/client/discovery.js'),'utf8'));
w.eval(fs.readFileSync(path.join(root,'ae/client/panel.js'),'utf8')+';window.testCapabilities=capabilities;window.testStart=start;window.testRequest=request;window.testPoll=poll;');
const $=id=>w.document.getElementById(id);
assert.equal($('mode').value,'interpolate');
assert.equal($('factor').value,'8');
(async()=>{
 await w.testCapabilities();
 w.apiPort=10001;const reconnected=await w.testRequest('GET','/v1/capabilities');assert.equal(reconnected.ais.length,2,'Request should recover after service port changes');
 assert.equal($('model').options.length,3,'Catalog should load without a selected source');
 assert.equal($('model').disabled,false);
 $('model').value=JSON.stringify({ai:'RIFE_NCNN',model:'rife-v4.25'});$('model').dispatchEvent(new w.Event('change'));
 await w.testCapabilities();assert.equal(JSON.parse($('model').value).model,'rife-v4.25','Saved model preserved');
 w.apiFailure=true;await assert.rejects(w.testCapabilities(),/Test catalog failure/);
 assert.match($('modelStatus').textContent,/Could not load models/);
 w.apiFailure=false;await w.testCapabilities();assert.equal($('model').disabled,false);

 $('bothMode').click();await new Promise(r=>setImmediate(r));assert.equal($('mode').value,'both');
 assert.equal($('factorRow').hidden,false);assert.equal($('scaleRow').hidden,false);
 $('nrMode').click();await new Promise(r=>setImmediate(r));assert.equal($('mode').value,'nr');
 assert.equal($('factorRow').hidden,true);
 $('depthMode').click();await new Promise(r=>setImmediate(r));
 assert.equal($('mode').value,'depth');assert($('depthMode').classList.contains('active'));
 $('settingsButton').click();await new Promise(r=>setImmediate(r));assert.equal(opened.pop(),'dev.aepstore.avfi.settings');assert.equal($('settingsPanel').hidden,true);
 $('closeSettings').click();await new Promise(r=>setImmediate(r));assert.equal(opened.pop(),'closed');
 $('uiSize').value='comfortable';$('uiSize').dispatchEvent(new w.Event('change'));
 assert(w.document.body.classList.contains('comfortable'));
 const saved=JSON.parse(w.localStorage.getItem('avfi.settings'));assert.equal(saved.uiSize,'comfortable');
 assert(!/[А-Яа-яЁё]/.test(w.document.body.textContent));
 assert.equal(w.document.querySelectorAll('[id]').length,new Set([...w.document.querySelectorAll('[id]')].map(e=>e.id)).size);
 assert.equal($('selection'),null,'Manual source button must be removed');
 await w.testStart();assert.deepEqual(hostCalls,['selection','templates','prepare'],'Source is captured automatically at Start');
 await w.testPoll();w.prepareFailure=true;
 $('start').click();await new Promise(r=>setTimeout(r,30));await w.testPoll();assert.match($('status').textContent,/Snapshot save failed/,'Old terminal job must not overwrite a new preparation error');
 console.log('Panel: startup model loading, saved model, failure/retry; mode combinations, depth selection, settings, UI size, persistence, English text and unique controls passed.');
 dom.window.close();
})().catch(e=>{console.error(e);process.exitCode=1});
