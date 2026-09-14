// Run only in a dedicated empty AE instance: AfterFX.exe -m -r <this file>.
(function(){
 var root="A:/Projects/AVFI", dir=root+"/work/ae-test";
 function write(name,value){var f=new File(dir+"/"+name);f.open("w");f.write(value);f.close();}
 try {
  if(app.project.numItems) throw Error("Smoke test requires an empty project");
  $.evalFile(new File(root+"/ae/host/index.jsx"));
  var comp=app.project.items.addComp("AVFI source",320,180,1,5,24);
  var solid=comp.layers.addSolid([0.15,0.4,0.7],"Moving box",50,50,1,5);
  solid.property("ADBE Transform Group").property("ADBE Position").setValueAtTime(0,[40,90]);
  solid.property("ADBE Transform Group").property("ADBE Position").setValueAtTime(5,[280,90]);
  var parent=app.project.items.addComp("AVFI timeline",320,180,1,10,24),layer=parent.layers.add(comp);layer.startTime=2;layer.selected=true;parent.openInViewer();
  app.project.save(new File(dir+"/test.aep"));
  write("selection.json",AVFI.call("selection","{}"));write("templates.json",AVFI.call("templates","{}"));
  write("ae-environment.txt",Folder.appPackage.fsName+"\n"+app.version);
 } catch(e){write("ae-error.txt",e.toString());}
}());
