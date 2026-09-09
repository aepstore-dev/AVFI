using System.Text.Json.Nodes;
using System.Text.Json;
using System.Text;
using Flowframes.WinUI;
int passed=0;
void Assert(bool condition,string name) { if(!condition) throw new Exception(name); passed++; }
string Release(string version="v0.8.0",bool prerelease=false,string repo="aepstore-dev/AVFI") => JsonSerializer.Serialize(new { tag_name=version, prerelease, draft=false, assets=new[]{new {name="AVFI-Setup.exe", browser_download_url=$"https://github.com/{repo}/releases/download/{version}/AVFI-Setup.exe"},new{name="AVFI-Setup.exe.sha256",browser_download_url=$"https://github.com/{repo}/releases/download/{version}/AVFI-Setup.exe.sha256"}} });
Assert(Updates.Parse(Release(),new Version(0,7,0,0))?.Version == new Version(0,8,0),"new version");
Assert(Updates.Parse(Release("v0.7.0"),new Version(0,7,0,0)) == null,"equal version");
Assert(Updates.Parse(Release("v0.6.0"),new Version(0,7,0,0)) == null,"no downgrade");
Assert(Updates.Parse(Release(prerelease:true),new Version(0,7,0)) == null,"ignore prerelease");
try { Updates.Parse(Release(repo:"other/AVFI"),new Version(0,7,0)); throw new Exception("accepted wrong origin"); } catch(IOException) { passed++; }
try { var node=JsonNode.Parse(Release())!; node["assets"]!.AsArray().RemoveAt(1); Updates.Parse(node.ToJsonString(),new Version(0,7,0)); throw new Exception("accepted missing checksum"); } catch(IOException) { passed++; }
var translations=JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Assets/en.json")))!;
Assert(translations.Count>=280,"all UI strings present");
foreach(var (ru,en) in translations) { Assert(!string.IsNullOrWhiteSpace(en),"empty translation"); if(ru!="Русский") Assert(ru!=en,"untranslated: "+ru); if(ru.Contains("{0}")) Assert(CompositeFormat.Parse(ru).MinimumArgumentCount==CompositeFormat.Parse(en).MinimumArgumentCount,"format placeholders"); }
Directory.CreateDirectory(Locations.Data);
try {
 File.WriteAllText(Path.Combine(Locations.Data,"settings.json"),"{\"language\":\"en\"}"); L.Initialize(); Assert(L.T("Настройки")=="Settings","English selection"); Assert(L.T("Готово")=="Done","queue state migration RU->EN");
 File.WriteAllText(Path.Combine(Locations.Data,"settings.json"),"{\"language\":\"ru\"}"); L.Initialize(); Assert(L.T("Settings")=="Настройки","Russian selection"); Assert(L.T("Done")=="Готово","queue state migration EN->RU");
} finally { Directory.Delete(Locations.Data,true); }
var downloadRoot=Path.Combine(AppContext.BaseDirectory,"download-test-"+Guid.NewGuid().ToString("N"));
try {
 var candidate=Updates.Parse(Release(),new Version(0,7,0))!;
 using var client=new System.Net.Http.HttpClient(new DownloadFixture(false));
 var file=await Updates.Download(candidate,downloadRoot,new Progress<double>(),client);
 Assert(File.ReadAllText(file)=="test installer bytes","verified download");
 using var badClient=new System.Net.Http.HttpClient(new DownloadFixture(true));
 try { await Updates.Download(candidate,downloadRoot,new Progress<double>(),badClient); throw new Exception("accepted corrupted installer"); } catch(IOException) { passed++; }
 Assert(!Directory.EnumerateFiles(downloadRoot,"*.partial",SearchOption.AllDirectories).Any(),"failed download cleanup");
} finally { if(Directory.Exists(downloadRoot)) Directory.Delete(downloadRoot,true); }
Console.WriteLine($"PASS: {passed} updater and localization checks. No GPU rendering in this test.");
class DownloadFixture(bool corrupt) : System.Net.Http.HttpMessageHandler {
 protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request,CancellationToken token) {
 var bytes=Encoding.UTF8.GetBytes("test installer bytes");
 var checksum=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))+"  AVFI-Setup.exe";
 var content=request.RequestUri!.AbsolutePath.EndsWith(".sha256") ? checksum : corrupt ? "corrupted bytes" : "test installer bytes";
 return Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK){Content=new System.Net.Http.StringContent(content)});
 }
}
namespace Flowframes.WinUI { internal static class Locations { public static string Data {get;}=Path.Combine(AppContext.BaseDirectory,"test-data-"+Guid.NewGuid().ToString("N")); } }
namespace Windows.Globalization { internal static class ApplicationLanguages { public static string PrimaryLanguageOverride { get; set; }=""; } }
