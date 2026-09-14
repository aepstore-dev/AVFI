using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
namespace Flowframes.WinUI;
internal sealed class AePipeline(Func<JsonObject, bool, Task<JsonObject>> engine, Action<JsonObject> emit)
{
    public static void Validate(JsonObject r) {
        if (r["mode"]?.ToString() == "depth-install") return;
        if (r["mode"]?.ToString() is not ("interpolate" or "nr" or "both" or "depth")) throw new ArgumentException("Unknown AE mode");
        if (r["mode"]!.ToString() is "interpolate" or "both" && r["factor"]?.GetValue<int>() is not (2 or 4 or 8 or 12)) throw new ArgumentException("Invalid factor");
        if (r["mode"]!.ToString() is "interpolate" or "both") {
            if (string.IsNullOrWhiteSpace(r["ai"]?.ToString()) || string.IsNullOrWhiteSpace(r["model"]?.ToString())) throw new ArgumentException("Select interpolation model");
            if (r["alpha"]?.GetValue<bool>() == true) {
                var file=Path.Combine(Locations.Root,"model-backend","verified-alpha.json");
                if (!File.Exists(file) || !JsonNode.Parse(File.ReadAllText(file))!.AsArray().Any(x=>x!.ToString()==r["ai"]+"/"+r["model"])) throw new ArgumentException("Model has not passed alpha validation");
            }
        }
        if (r["mode"]!.ToString() is "nr" or "both") {
            int passes=r["nr"]?["nr_passes"]?.GetValue<int>() ?? 1;
            double scale=r["nr"]?["scale"]?.GetValue<double>() ?? 1;
            if (passes<1 || passes>3 || (passes>1 && scale!=1)) throw new ArgumentException("NR: use 1–3 passes; multiple passes require scale 1");
        }
        if (r["source"] is not JsonObject || string.IsNullOrWhiteSpace(r["output_dir"]?.ToString())) throw new ArgumentException("source and output_dir required");
        if (r["source"]?["path"] == null && r["source"]?["project"] == null) throw new ArgumentException("Source path or render snapshot required");
    }
    async Task RunProcess(string exe, IEnumerable<string> args, CancellationToken ct, string stage) {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Locations.Root };
        var temporary=Path.Combine(Locations.Root,"Temp");Directory.CreateDirectory(temporary); info.Environment["TEMP"]=temporary;info.Environment["TMP"]=temporary;
        foreach (var a in args) info.ArgumentList.Add(a);
        using var process = Process.Start(info)!;
        using var registration = ct.Register(() => { try { process.Kill(true); } catch { } });
        async Task Drain(StreamReader stream) { while (await stream.ReadLineAsync() is { } line) {
            try { var obj = JsonNode.Parse(line)?.AsObject(); if (obj != null) { if (obj["type"]?.ToString() == "complete") obj["type"] = "stage_complete"; emit(obj); continue; } } catch { }
            emit(new JsonObject { ["type"] = "log", ["stage"] = stage, ["message"] = line });
        } }
        await Task.WhenAll(Drain(process.StandardOutput), Drain(process.StandardError), process.WaitForExitAsync(ct));
        ct.ThrowIfCancellationRequested(); if (process.ExitCode != 0) throw new IOException(stage + " exited with " + process.ExitCode);
    }
    async Task RenderSnapshot(JsonObject source, string input, string folder, CancellationToken ct) {
        var aerender=source["aerender"]!.ToString();
        if (!Path.GetFileName(aerender).Equals("aerender.exe",StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Expected aerender.exe");
        if (source["renderer"]?.ToString()=="aerender") {
            await RunProcess(aerender,["-project",source["project"]!.ToString(),"-rqindex",source["rqindex"]!.ToString(),"-output",input],ct,"render"); return;
        }
        // Use a dedicated instance: aerender stalls before opening a project on some AE installations.
        var exe=Path.Combine(Path.GetDirectoryName(aerender)!,"AfterFX.exe");
        if (!File.Exists(exe)) throw new FileNotFoundException("After Effects renderer missing",exe);
        string Quote(string value)=>System.Text.Json.JsonSerializer.Serialize(value.Replace('\\','/'));
        var report=Path.Combine(folder,"render-status.txt");
        var script=Path.Combine(folder,"render-snapshot.jsx");
        var jsx="(function(){app.exitAfterLaunchAndEval=true;var report=new File("+Quote(report)+");function write(s){report.encoding='UTF-8';report.open('w');report.write(s);report.close();}try{app.beginSuppressDialogs();app.open(new File("+Quote(source["project"]!.ToString())+"));var q=app.project.renderQueue;var original=q.item("+source["rqindex"]+");var task=original.duplicate();for(var qi=q.numItems;qi>=1;qi--)if(q.item(qi)!==task)q.item(qi).remove();task.comp.displayStartTime=0;task.timeSpanStart=0;task.timeSpanDuration=task.comp.duration;task.outputModule(1).file=new File("+Quote(input)+");task.render=true;var renderErrors=[];app.onError=function(message,severity){renderErrors.push(String(message));};write('rendering');q.render();if(task.status!==RQItemStatus.DONE){var state='unknown';for(var key in RQItemStatus)if(RQItemStatus[key]===task.status)state=key;throw Error('Render did not finish: status='+state+' ('+task.status+'), output='+task.outputModule(1).file.fsName+(renderErrors.length?', AE: '+renderErrors.join('; '):''));}write('completed');app.project.close(CloseOptions.DO_NOT_SAVE_CHANGES);}catch(e){write('error: '+e.toString());}}());";
        await File.WriteAllTextAsync(script,jsx,ct);
        var info=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,WorkingDirectory=folder};
        info.ArgumentList.Add("-m");info.ArgumentList.Add("-r");info.ArgumentList.Add(script);
        var temp=Path.Combine(Locations.Root,"Temp");Directory.CreateDirectory(temp);info.Environment["TEMP"]=temp;info.Environment["TMP"]=temp;
        using var process=Process.Start(info)!;
        using var cancellation=ct.Register(()=>{try{process.Kill(true);}catch{}});
        await process.WaitForExitAsync(ct);ct.ThrowIfCancellationRequested();
        var state=File.Exists(report)?await File.ReadAllTextAsync(report,ct):"Renderer closed before reporting a result";
        if (state!="completed" || !File.Exists(input)) throw new IOException(state);
    }
    void Stage(string s) => emit(new JsonObject { ["type"] = "progress", ["stage"] = s, ["value"] = 0, ["message"] = s });
    async Task<JsonObject> Probe(string path) => JsonNode.Parse(await WorkerBackend.Capture(Locations.Ffprobe,"-v","error","-count_frames","-select_streams","v:0","-show_streams","-of","json",path))!["streams"]![0]!.AsObject();
    static double Rate(string s) { var a=s.Split('/'); return double.Parse(a[0],CultureInfo.InvariantCulture)/(a.Length==2?double.Parse(a[1],CultureInfo.InvariantCulture):1); }
    public async Task Run(JsonObject r, CancellationToken ct) {
        Validate(r);
        if (r["mode"]!.ToString()=="depth-install") { await RunProcess(Locations.Python,[Path.Combine(Locations.Root,"model-backend","setup_depth.py"),Locations.Root],ct,"depth-install"); emit(new JsonObject { ["type"]="complete",["output_path"]="",["role"]="installation" }); return; }
        var mode=r["mode"]!.ToString(); var source=r["source"]!.AsObject();
        var folder=Path.Combine(Path.GetFullPath(r["output_dir"]!.ToString()),r["request_id"]!.ToString()); Directory.CreateDirectory(folder);
          var input=source["path"]?.ToString() ?? Path.Combine(folder,"render."+(source["format"]?.ToString()=="avi"?"avi":"mov"));
          if (source["image_sequence"]?.GetValue<bool>() == true) {
              Stage("sequence");
              var sequenceRate = source["fps"]?.ToString() ?? throw new ArgumentException("Image sequence FPS missing");
              if (!double.IsFinite(Rate(sequenceRate)) || Rate(sequenceRate)<=0) throw new ArgumentException("Invalid image sequence FPS");
              var count=source["frames"]?.GetValue<int>() ?? 0;
              if(count<2)throw new ArgumentException("Image sequence must contain at least two frames");
              var name=System.Text.RegularExpressions.Regex.Match(Path.GetFileName(input),@"^(.*?)(\d+)(\.[^.]+)$");
              if(!name.Success)throw new ArgumentException("Image sequence requires numbered filenames");
              var first=long.Parse(name.Groups[2].Value,CultureInfo.InvariantCulture);
              var digits=name.Groups[2].Value.Length;
              var directory=Path.GetDirectoryName(Path.GetFullPath(input))!;
              for(int n=0;n<count;n++) {
                  ct.ThrowIfCancellationRequested();
                  var frame=Path.Combine(directory,name.Groups[1].Value+(first+n).ToString("D"+digits,CultureInfo.InvariantCulture)+name.Groups[3].Value);
                  if(!File.Exists(frame))throw new FileNotFoundException("Image sequence frame missing",frame);
              }
              var pattern=Path.Combine(directory,name.Groups[1].Value.Replace("%","%%")+"%0"+digits+"d"+name.Groups[3].Value);
              input=Path.Combine(folder,"sequence.mkv");
              await RunProcess(Locations.Ffmpeg,["-hide_banner","-y","-framerate",sequenceRate,"-start_number",first.ToString(CultureInfo.InvariantCulture),"-i",pattern,"-frames:v",count.ToString(CultureInfo.InvariantCulture),"-an","-c:v","ffv1","-level","3",input],ct,"sequence");
              var sequenceInfo=await Probe(input);
              if(sequenceInfo["nb_read_frames"]!.ToString()!=count.ToString(CultureInfo.InvariantCulture))throw new IOException("Image sequence frame count mismatch");
          }
        if (source["project"] != null) {
            Stage("render"); await RenderSnapshot(source,input,folder,ct);
        }
        if (!File.Exists(input)) throw new FileNotFoundException("Source video missing",input);
        Stage("inspect"); var metadata=await Probe(input); var fps=metadata["avg_frame_rate"]!.ToString(); if (!(Rate(fps)>0)) fps=metadata["r_frame_rate"]!.ToString();
        if (!(Rate(fps)>0)) throw new IOException("Source FPS unavailable");
        bool alpha=r["alpha"]?.GetValue<bool>() ?? true;
        // A requested alpha channel must be present after AE render. Never silently flatten it.
        bool hasAlpha=metadata["pix_fmt"]!.ToString() is var pf && (pf.StartsWith("yuva") || pf.Contains("rgba") || pf.Contains("bgra") || pf.StartsWith("gbrap"));
        if (alpha && !hasAlpha && source["project"] != null) throw new IOException("Render template did not preserve alpha. Select RGB+Alpha MOV.");
        alpha = alpha && hasAlpha;
        if (mode=="depth") {
            Stage("depth"); var job=r.DeepClone().AsObject(); job["input"]=input; job["output_dir"]=folder; job["fps"]=fps;
            var jf=Path.Combine(folder,"depth-job.json"); await File.WriteAllTextAsync(jf,job.ToJsonString(),ct);
            await RunProcess(Path.Combine(Locations.Root,"runtime","depth","python","python.exe"),[Path.Combine(Locations.Root,"model-backend","depth.py"),"--root",Locations.Root,"--job",jf],ct,"depth");
            var first=Path.Combine(folder,"DepthMap","000000000.png"); if (!File.Exists(first)) throw new IOException("Depth output missing");
            emit(new JsonObject { ["type"]="complete",["output_path"]=first,["image_sequence"]=true,["fps"]=fps,["role"]="depth" }); return;
        }
        var current=input;
        if (mode is "interpolate" or "both") {
            Stage("interpolate"); var ai=r["ai"]!.ToString(); var model=r["model"]!.ToString();
            if (alpha) {
                // Custom model names are not evidence of working alpha support.
                var verified=Path.Combine(Locations.Root,"model-backend","verified-alpha.json");
                if (!File.Exists(verified) || !(JsonNode.Parse(File.ReadAllText(verified))!.AsArray().Any(x=>x!.ToString()==ai+"/"+model))) throw new IOException("This model has not passed AVFI alpha validation. Choose RGB or a verified alpha model.");
            }
            int factor=r["factor"]!.GetValue<int>(); Directory.CreateDirectory(Path.Combine(folder,"temp"));
            var j=new JsonObject { ["action"]="run",["input"]=current,["output_dir"]=folder,["ai"]=ai,["model"]=model,["fps"]=fps,["factor"]=factor,["speed"]=factor,
                ["export"]=new JsonObject { ["Format"]="Mov",["Encoder"]="ProResKs",["PixelFormat"]=alpha?"Yuva444P10Le":"Yuv422P10Le",["Quality"]=alpha?"4444":"HQ" },
                ["config"]=new JsonObject { ["autoEncMode"]="0",["dedupMode"]="0",["keepAudio"]="False",["keepSubs"]="False",["maxVidHeight"]="16384",["tempFolderLoc"]="4",["tempDirCustom"]=Path.Combine(folder,"temp") } };
            var result=await engine(j,false); current=result["output_path"]?.ToString() ?? throw new IOException("Interpolation output missing");
        }
        var alphaSource=current;
        if (mode is "nr" or "both") {
            Stage("nr"); var nr=r["nr"]?.DeepClone().AsObject() ?? new JsonObject(); nr["mode"]="enhance"; nr["input"]=current; nr["output_dir"]=folder;
            nr["style"] ??= "cinematic"; nr["nr_passes"] ??= 1; nr["scale"] ??= 1; nr["intensity"] ??= 1.0;
            nr["ai_gpu"] ??= "auto"; nr["video_gpu"] ??= "auto"; nr["codec"]="H.264"; nr["quality"]="Max";
            var result=await engine(nr,true); current=result["output_path"]?.ToString() ?? throw new IOException("NR output missing");
        }
        ct.ThrowIfCancellationRequested(); Stage("export"); var final=Path.Combine(folder,"AVFI.mov");
        var finalInfo=await Probe(current);
        long expectedFrames=long.Parse(metadata["nb_read_frames"]!.ToString()) * (mode is "interpolate" or "both" ? r["factor"]!.GetValue<int>() : 1);
        long actualFrames=long.Parse(finalInfo["nb_read_frames"]!.ToString());
        long tail=expectedFrames-actualFrames;
        if (tail<0 || tail>(mode is "interpolate" or "both" ? r["factor"]!.GetValue<int>() : 0)) throw new IOException($"Unexpected frame count: {actualFrames}, expected {expectedFrames}");
        if (Math.Abs(Rate(finalInfo["avg_frame_rate"]!.ToString())-Rate(fps))>0.00001) throw new IOException("Unexpected output FPS");
        var args=new List<string> {"-hide_banner","-y","-i",current};
        if (alpha && current!=alphaSource) {
            var a=await Probe(alphaSource); if (a["nb_read_frames"]?.ToString()!=finalInfo["nb_read_frames"]?.ToString() || Math.Abs(Rate(finalInfo["avg_frame_rate"]!.ToString())-Rate(fps))>0.00001) throw new IOException("NR changed frame count or FPS; cannot safely merge alpha");
            args.AddRange(["-i",alphaSource,"-filter_complex",$"[1:v]alphaextract,scale={finalInfo["width"]}:{finalInfo["height"]}:flags=bilinear[a];[0:v][a]alphamerge,tpad=stop_mode=clone:stop={tail}[v]","-map","[v]"]);
        } else args.AddRange(["-map","0:v:0","-vf",$"tpad=stop_mode=clone:stop={tail}"]);
        args.AddRange(["-an","-c:v","prores_ks","-profile:v",alpha?"4":"3","-pix_fmt",alpha?"yuva444p10le":"yuv422p10le",final]);
        await RunProcess(Locations.Ffmpeg,args,ct,"export");
        var checkedOutput=await Probe(final); if (checkedOutput["nb_read_frames"]!.ToString()!=expectedFrames.ToString()) throw new IOException("Final frame count mismatch");
        emit(new JsonObject { ["type"]="complete",["output_path"]=final,["fps"]=fps,["role"]="video",["alpha"]=alpha });
    }
}
