using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Net;
using Flowframes.WinUI;

// Do not restart from CEP while the installer is replacing application files.
if(Mutex.TryOpenExisting(@"Local\AVFI.Setup",out var setupGate)){setupGate.Dispose();return;}
// Owned for the process lifetime; do not release a thread-affine mutex after an await.
using var processSingleton=new Mutex(false,@"Local\AVFI.Api."+System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value);
try { if(!processSingleton.WaitOne(0))return; } catch(AbandonedMutexException) { }
var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AVFI", "api");
Directory.CreateDirectory(data);
FileStream singleton;
try { singleton = new FileStream(Path.Combine(data,"service.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None); } catch(IOException) { return; }
using var singletonLifetime = singleton;
var tokenFile = Path.Combine(data, "token");
if (!File.Exists(tokenFile)) File.WriteAllText(tokenFile, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
var token = File.ReadAllText(tokenFile).Trim();
var builder = WebApplication.CreateSlimBuilder(args);
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(o => { o.Listen(IPAddress.Loopback, 0); o.Limits.MaxRequestBodySize = 1024 * 1024; });
var app = builder.Build();
var jobs = new JobQueue(data);
app.Use(async (ctx, next) => {
    if (ctx.Request.Host.Host != "127.0.0.1" || ctx.Request.Headers.Authorization.ToString() != "Bearer " + token) { ctx.Response.StatusCode = 401; return; }
    try { await next(); }
    catch (Exception e) { ctx.Response.StatusCode = 400; await ctx.Response.WriteAsJsonAsync(new { error = e.Message }); }
});
app.MapGet("/v1/health", () => new { protocol = 1, version = typeof(AePipeline).Assembly.GetName().Version!.ToString(3), root = Locations.Root });
app.MapGet("/v1/capabilities", async () => await jobs.Capabilities());
app.MapGet("/v1/jobs", () => jobs.List());
app.MapPost("/v1/jobs", (JsonObject request) => jobs.Add(request));
app.MapGet("/v1/jobs/{id}", (string id, long? after) => jobs.Get(id, after ?? 0));
app.MapPost("/v1/jobs/{id}/cancel", (string id) => { jobs.Cancel(id); return new { ok = true }; });
app.MapPost("/v1/jobs/{id}/pause", async (string id, JsonObject request) => { await jobs.Pause(id, request["paused"]!.GetValue<bool>()); return new { ok = true }; });
await app.StartAsync();
var endpoint = new JsonObject { ["url"] = app.Urls.Single(), ["token"] = token, ["pid"] = Environment.ProcessId }.ToJsonString();
void WriteEndpoint(string directory, string payload) {
    Directory.CreateDirectory(directory);
    var file=Path.Combine(directory,"endpoint.json");
    File.WriteAllText(file+".tmp",payload);File.Move(file+".tmp",file,true);
}
WriteEndpoint(data,endpoint);
// CEP may inherit a different LOCALAPPDATA; keep a pointer beside the installed app too.
// This file is in the same per-user installation that already hosts settings and worker jobs.
WriteEndpoint(Path.Combine(Locations.Root,"WinUIData","api"),new JsonObject { ["credentialsFile"]=EndpointFile.PhysicalPath(Path.Combine(data,"endpoint.json")), ["pid"]=Environment.ProcessId }.ToJsonString());

await app.WaitForShutdownAsync();

namespace Flowframes.WinUI {
    internal static class L { public static string T(string s) => s; public static string I(FormattableString s) => s.ToString(); }
}
