(function(){
app.exitAfterLaunchAndEval=true;app.beginSuppressDialogs();
var root="A:/Projects/AVFI/",report=new File(root+"work/ae-test/host-acceptance.json");
function read(p){var f=new File(root+p);f.encoding="UTF-8";f.open("r");var v=eval("("+f.read()+")");f.close();return v;}
function check(condition,message){if(!condition)throw Error(message);}
try{
app.open(new File(root+"work/ae-test/test.aep"));$.evalFile(new File(root+"ae/host/index.jsx"));
var t=read("work/ae-test/selection.json").value,c=app.project.itemByID(t.compId),original=c.layer(1);
original.startTime=-1.5;t.startTime=-1.5;
var result=read("work/ae-test/result-render-interpolate.json");
var request={id:"acceptance-"+new Date().getTime(),target:t,result:result};
var r=eval("("+AVFI.call("import",request.toSource())+")");
check(r.ok&&r.value.imported,"Video import failed: "+r.error);
check(c.layer(1).startTime===-1.5,"Negative Start Time lost");
check(c.layer(1).source.duration===40,"Expected 40 seconds");
check(c.duration===10&&original.enabled,"Original/parent changed");
check(!c.layer(1).audioEnabled,"Audio unexpectedly enabled");
var count=c.numLayers;AVFI.call("import",request.toSource());check(c.numLayers===count,"Duplicate import");
var depth=read("work/ae-test/result-depth.json");
var dr=eval("("+AVFI.call("import",({id:request.id+"-depth",target:t,result:depth}).toSource())+")");
check(dr.ok&&dr.value.imported,"Depth import failed");
check(!c.layer(2).enabled&&c.layer(2).startTime===-1.5,"Depth placement");
check(c.layer(2).source.frameRate===24&&c.layer(2).source.duration===5,"Depth timing");
original.remove();
var missing=eval("("+AVFI.call("import",({id:request.id+"-missing",target:t,result:result}).toSource())+")");
check(missing.ok&&missing.value.pending,"Removed source not detected");
report.open("w");report.write('{"ok":true,"checks":["precomp-render-interpolate-import","negative-start-time","40-second-duration","unchanged-parent","original-enabled","muted-output","idempotent-import","depth-sequence-timing","depth-disabled","deleted-layer-manual-import"]}');report.close();
app.project.close(CloseOptions.DO_NOT_SAVE_CHANGES);
}catch(e){report.open("w");report.write(e.toString());report.close();}
}());
