/* AVFI host bridge. All persistent references use AE IDs, not layer indices. */
var AVFI = (function () {
    function encode(v) {
        if (v === null || v === undefined) return "null";
        if (typeof v === "string") return '"' + v.replace(/\\/g,"\\\\").replace(/"/g,'\\"').replace(/\r/g,"\\r").replace(/\n/g,"\\n").replace(/\t/g,"\\t") + '"';
        if (typeof v !== "object") return String(v);
        var a=[],k; if (v instanceof Array) { for(k=0;k<v.length;k++) a.push(encode(v[k])); return "["+a.join(",")+"]"; }
        for(k in v) if(v.hasOwnProperty(k)) a.push(encode(k)+":"+encode(v[k])); return "{"+a.join(",")+"}";
    }
    function selected() {
        var c=app.project.activeItem;
        if (!(c instanceof CompItem)) throw Error("Activate a composition in AE");
        if(c.selectedLayers.length===0)return {comp:c,layer:null};
        if(c.selectedLayers.length!==1)throw Error("Select one source layer, or deselect layers to process the active composition");
        var l=c.selectedLayers[0]; if (!(l instanceof AVLayer) || !l.source) throw Error("Selected layer has no source");
        if (!(l.source instanceof CompItem) && (!(l.source instanceof FootageItem) || !l.source.file || l.source.mainSource.isStill)) throw Error("Select video footage or a precomposition");
        return {comp:c,layer:l};
    }
    function selection() {
        var s=selected(), src=s.layer?s.layer.source:s.comp;
        return {name:src.name,compId:s.comp.id,layerId:s.layer?s.layer.id:null,sourceId:src.id,startTime:s.layer?s.layer.startTime:0,project:app.project.file?app.project.file.fsName:null,kind:src instanceof CompItem?"comp":"file",path:src instanceof FootageItem?src.file.fsName:null,fps:src.frameRate,duration:src.duration};
    }
    function findTarget(t) {
        if ((app.project.file?app.project.file.fsName:null)!==t.project) return null;
        var c=app.project.itemByID(t.compId); if (!(c instanceof CompItem)) return null;
        for(var i=1;i<=c.numLayers;i++) if(c.layer(i).id===t.layerId) return c.layer(i);
        return null;
    }
    function templates(options) {
        var s=selected(), comp=s.layer && s.layer.source instanceof CompItem?s.layer.source:s.comp, item=app.project.renderQueue.items.add(comp);
        try { var names=[].concat(item.outputModule(1).templates),valid=[];for(var n=0;n<names.length;n++)try{var om=item.outputModule(1);om.applyTemplate(names[n]);var fmt=String(om.getSettings(GetSettingsFormat.STRING)["Format"]);if((options.format==="avi"?/AVI|Video for Windows/i:/QuickTime/i).test(fmt))valid.push(names[n]);}catch(ignore){}return valid; } finally { item.remove(); }
    }
    function prepare(options) {
        var s, t;
        if(options.target && options.target.layerId===null) {t=options.target;if((app.project.file?app.project.file.fsName:null)!==t.project)throw Error("Project changed");var comp=app.project.itemByID(t.compId);if(!(comp instanceof CompItem))throw Error("Composition unavailable");s={comp:comp,layer:null};}
        else if(options.target) { var originalLayer=findTarget(options.target); if(!originalLayer) throw Error("Original layer unavailable"); if(!originalLayer.source || originalLayer.source.id!==options.target.sourceId) throw Error("Layer source changed. Select it again."); s={comp:originalLayer.containingComp,layer:originalLayer}; t=options.target; }
        else { s=selected(); t=selection(); }
        if(options.target && (options.target.compId!==t.compId || options.target.layerId!==t.layerId || options.target.sourceId!==t.sourceId)) throw Error("Selection changed. Read selection again.");
        if(!app.project.file) { var file=File.saveDialog("Save project", "*.aep"); if(!file) throw Error("Save cancelled"); app.project.save(file); } else app.project.save();
        t.project=app.project.file.fsName;
        if(t.kind==="file") {
            var source={path:t.path};
            if(/\.(png|jpe?g|tiff?|bmp|exr|dpx)$/i.test(t.path)) {
                source.image_sequence=true;source.fps=t.fps;source.frames=Math.round(t.duration*t.fps);
            }
            return {target:t,source:source};
        }
        var original=app.project.file, queue=app.project.renderQueue, flags=[], item=null;
        if(queue.rendering) throw Error("AE is already rendering");
        try {
            for(var i=1;i<=queue.numItems;i++) {
                var existing=queue.item(i);
                // DONE/STOPPED items may report render=true but reject assignments.
                if(existing.status===RQItemStatus.QUEUED) { existing.render=false; flags.push(existing); }
            }
            // The worker sets the full range after normalizing the snapshot timecode.
            // Setting a range here can produce AE warnings for nonzero display starts.
            var src=s.layer?s.layer.source:s.comp;item=queue.items.add(src);
            var om=item.outputModule(1);if(options.template)om.applyTemplate(options.template);
            var fmt=String(om.getSettings(GetSettingsFormat.STRING)["Format"]);
            if(!(options.format==="avi"?/AVI|Video for Windows/i:/QuickTime/i).test(fmt))throw Error("Choose a compatible "+options.format.toUpperCase()+" Output Module in Settings. Current format: "+fmt);
            var dir=new Folder(options.folder); if(!dir.exists && !dir.create()) throw Error("Cannot create render folder");
            item.outputModule(1).file=new File(options.folder+"/render."+options.format);
            var snapshot=new File(options.folder+"/snapshot.aep"); app.project.save(snapshot);
            return {target:t,source:{project:snapshot.fsName,rqindex:queue.numItems,format:options.format,frames:Math.round(t.duration*t.fps),aerender:Folder.appPackage.fsName+"/aerender.exe"}};
        } finally {
            if(item) item.remove();
            for(var n=0;n<flags.length;n++) { try { flags[n].render=true; } catch(e) {} }
            app.project.save(original);
        }
    }
    function copyProperty(src,dst) {
        if(!src || !dst) return;
        if(src.propertyType!==PropertyType.PROPERTY) { for(var n=1;n<=src.numProperties;n++) copyProperty(src.property(n),dst.property(src.property(n).matchName)); return; }
        if(src.matchName==="ADBE Opacity") return;
        if(src.numKeys) { for(var k=1;k<=src.numKeys;k++) { dst.setValueAtTime(src.keyTime(k),src.keyValue(k)); try { dst.setInterpolationTypeAtKey(k,src.keyInInterpolationType(k),src.keyOutInterpolationType(k)); dst.setTemporalEaseAtKey(k,src.keyInTemporalEase(k),src.keyOutTemporalEase(k)); if(src.isSpatial) { dst.setSpatialTangentsAtKey(k,src.keyInSpatialTangent(k),src.keyOutSpatialTangent(k)); dst.setSpatialContinuousAtKey(k,src.keySpatialContinuous(k)); } } catch(e) {} } }
        else { try { dst.setValue(src.value); } catch(e) {} }
    }
    function importResult(options) {
        var result=options.result, target=options.target, l=target&&target.layerId!==null?findTarget(target):null;
        if(target && target.layerId!==null && !l && !options.manual) return {pending:true,message:"Original project/layer unavailable. Manual import is available."};
        var marker="AVFI:"+options.id;
        for(var i=1;i<=app.project.numItems;i++) if(app.project.item(i).comment===marker) return {imported:true,alreadyImported:true};
        app.beginUndoGroup("Import AVFI result");
        var footage=null,added=null;
        try {
            var opts=new ImportOptions(new File(result.output_path)); opts.sequence=result.image_sequence===true; opts.forceAlphabetical=false;
            footage=app.project.importFile(opts);
            var f=String(result.fps).split("/"); footage.mainSource.conformFrameRate=Number(f[0])/(f.length>1?Number(f[1]):1);
            if(result.role==="depth") { footage.name+=" DepthMap"; /* AE does not expose Preserve RGB through the documented scripting API. */ }
            if(result.alpha) footage.mainSource.alphaMode=AlphaMode.STRAIGHT;
            if(l) {
                added=l.containingComp.layers.add(footage); added.moveBefore(l); added.startTime=target.startTime;
                added.threeDLayer=l.threeDLayer; added.setParentWithJump(l.parent);
                var transform=l.property("ADBE Transform Group"), dest=added.property("ADBE Transform Group");
                if(transform.property("ADBE Position").dimensionsSeparated) dest.property("ADBE Position").dimensionsSeparated=true;
                copyProperty(transform,dest); added.audioEnabled=false;
                if(result.role==="depth") added.enabled=false;
            }
            footage.comment=marker;
            return {imported:true,message:result.role==="depth"?"DepthMap imported. Color-managed project: enable Interpret Footage > Color > Preserve RGB.":null};
        } catch(e) { if(added) { try { added.remove(); } catch(ignore) {} } if(footage) { try { footage.remove(); } catch(ignore2) {} } throw e; } finally { app.endUndoGroup(); }
    }
    return {call:function(method,json) { try { var args=eval("("+json+")"), value;
        if(method==="selection") value=selection(); else if(method==="templates") value=templates(args); else if(method==="prepare") value=prepare(args); else if(method==="import") value=importResult(args); else throw Error("Unknown host operation");
        return encode({ok:true,value:value}); } catch(e) { return encode({ok:false,error:e.toString()}); } }};
}());
