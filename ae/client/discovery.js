/* Bounded discovery only: saved path, CEP registration, uninstall registry, common install locations. */
(function(global){
function create(options){
 const {fs,path,cp,env}=options;
 function valid(candidate){
  if(typeof candidate!=='string'||!candidate.trim())return null;
  candidate=candidate.trim();
  if(candidate[0]==='"')candidate=candidate.slice(1,candidate.indexOf('"',1));
  candidate=candidate.replace(/,\s*-?\d+$/,'');
  if(!path.isAbsolute(candidate))return null;
  const choices=/\.exe$/i.test(candidate)?[candidate]:[path.join(candidate,'app','AVFI.exe'),path.join(candidate,'AVFI.exe')];
  return choices.find(p=>path.basename(p).toLowerCase()==='avfi.exe'&&fs.existsSync(p)&&fs.existsSync(path.join(path.dirname(p),'service','AVFI.Service.exe')))||null;
 }
 function registration(file){try{return JSON.parse(fs.readFileSync(file,'utf8').replace(/^\uFEFF/,'')).app;}catch(e){return null;}}
 function registry(key){
  return new Promise(resolve=>cp.execFile(path.join(env.SystemRoot||'C:\\Windows','System32','reg.exe'),['query',key,'/reg:64'],{windowsHide:true,timeout:2500},(error,text)=>{
   if(error)return resolve([]);
   resolve(text.split(/\r?\n/).map(line=>line.match(/^\s*(?:InstallLocation|DisplayIcon)\s+REG_(?:EXPAND_)?SZ\s+(.+)$/i)).filter(Boolean).map(m=>m[1]));
  }));
 }
 async function find(preferred){
  const first=[preferred,registration(path.join(options.extensionRoot,'installation.json'))];
  if(env.LOCALAPPDATA)first.push(registration(path.join(env.LOCALAPPDATA,'AVFI','installation.json')));
  for(const p of first){const found=valid(p);if(found)return found;}
  const suffix='Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\{209390D7-5618-49A5-B5CB-FFE14C43074F}_is1';
  for(const values of await Promise.all(['HKCU','HKLM'].map(h=>registry(h+'\\'+suffix))))for(const p of values){const found=valid(p);if(found)return found;}
  for(const folder of [env.ProgramW6432,env.ProgramFiles,env.LOCALAPPDATA&&path.join(env.LOCALAPPDATA,'Programs')].filter(Boolean)){
   const found=valid(path.join(folder,'AVFI'));if(found)return found;
  }
  return null;
 }
 return {find,valid};
}
if(typeof module==='object'&&module.exports)module.exports=create;global.createAvfiDiscovery=create;
})(this);
