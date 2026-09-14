const assert=require('node:assert/strict'),path=require('node:path').win32;
const create=require('../ae/client/discovery.js');
const app='D:\\Apps\\AVFI\\app\\AVFI.exe',service='D:\\Apps\\AVFI\\app\\service\\AVFI.Service.exe';
function fake(manifest,reg='',existing=[app,service]){
 let queries=0;
 const d=create({path,fs:{existsSync:p=>existing.includes(p),readFileSync:p=>{if(p=== 'C:\\CEP\\AVFI\\installation.json'&&manifest!==null)return manifest;throw Error('missing');}},cp:{execFile:(exe,args,opts,done)=>{queries++;done(null,reg);}},env:{SystemRoot:'C:\\Windows'},extensionRoot:'C:\\CEP\\AVFI'});
 return {d,queries:()=>queries};
}
(async()=>{
 let t=fake('\uFEFF'+JSON.stringify({app}));assert.equal(await t.d.find('Z:\\gone\\AVFI.exe'),app);assert.equal(t.queries(),0);
 t=fake(null,'    InstallLocation    REG_SZ    D:\\Apps\\AVFI\r\n');assert.equal(await t.d.find(''),app);assert.equal(t.queries(),2);
 t=fake(null,'    DisplayIcon    REG_SZ    "'+app+'",0\r\n');assert.equal(await t.d.find(''),app);
 t=fake(null,'',[app]);assert.equal(await t.d.find(app),null);
 assert.equal(t.d.valid('AVFI.exe'),null);assert.equal(t.d.valid('D:\\Apps\\AVFI\\other.exe'),null);
 console.log('Discovery: CEP registration/BOM, stale setting, registry location/icon, missing service and relative-path rejection passed.');
})().catch(e=>{console.error(e);process.exitCode=1;});
