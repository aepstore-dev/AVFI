const assert=require('node:assert/strict'),fs=require('node:fs'),vm=require('node:vm'),path=require('node:path');
for(const failSave of [false,true]){
const statuses={QUEUED:1,UNQUEUED:2,DONE:3,STOPPED:4,RENDERING:5};
function item(state){return {status:state,get render(){return this.status!==2},set render(v){if([3,4,5].includes(this.status))throw Error('Protected queue status');this.status=v?1:2;}};}
const original=[item(3),item(4),item(1),item(2)],queueItems=[...original];
class CompItem{constructor(){this.id=1;this.duration=5;this.displayStartTime=5.56;this.frameRate=24;this.selectedLayers=[];this.name='Source';}}
class File{constructor(s){this.fsName=s;}}class Folder{constructor(){this.exists=true;}}Folder.appPackage={fsName:'C:/AE'};
const comp=new CompItem(), project={file:new File('A:/project.aep'),activeItem:comp,save(file){if(file?.fsName.endsWith('snapshot.aep')){assert.equal(queueItems.at(-1).timeSpanStart,undefined);assert.equal(queueItems.at(-1).timeSpanDuration,undefined);}if(file?.fsName.endsWith('snapshot.aep')&&failSave)throw Error('Snapshot save failed');if(file)this.file=file;},renderQueue:{get numItems(){return queueItems.length;},rendering:false,item:n=>queueItems[n-1],items:{add(){const task={outputModule:()=>({applyTemplate(){},getSettings:()=>({Format:'AVI'})}),remove(){queueItems.splice(queueItems.indexOf(task),1);}};queueItems.push(task);return task;}}}};
const ctx=vm.createContext({app:{project},CompItem,FootageItem:class{},AVLayer:class{},File,Folder,RQItemStatus:statuses,GetSettingsFormat:{STRING:1}});
vm.runInContext(fs.readFileSync(path.join(__dirname,'../ae/host/index.jsx'),'utf8'),ctx);
const result=JSON.parse(ctx.AVFI.call('prepare',JSON.stringify({folder:'A:/test',format:'avi',template:'Lossless'})));
assert.equal(result.ok,!failSave,JSON.stringify(result));assert.deepEqual(original.map(x=>x.status),[3,4,1,2]);assert.equal(queueItems.length,4);assert.equal(project.file.fsName,'A:/project.aep');
if(!failSave){
assert.equal(result.value.source.frames,120);
const footage=new ctx.FootageItem();Object.assign(footage,{id:2,name:'DepthMap',file:new File('A:/DepthMap/000000000.png'),frameRate:18,duration:7/18,mainSource:{isStill:false}});
const layer=new ctx.AVLayer();Object.assign(layer,{id:10,source:footage,startTime:0});comp.selectedLayers=[layer];
const sequence=JSON.parse(ctx.AVFI.call('prepare',JSON.stringify({folder:'A:/test',format:'avi'})));
assert.equal(sequence.ok,true);assert.equal(sequence.value.source.image_sequence,true);assert.equal(sequence.value.source.frames,7);assert.equal(sequence.value.source.fps,18);
}
}
console.log('AE preparation: DONE/STOPPED remain untouched; queued flags, temporary item and project path restored on success and failed snapshot save.');
