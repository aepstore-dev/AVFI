param([Parameter(Mandatory)][string]$InstallRoot)
$ErrorActionPreference='Stop'
$InstallRoot=(Resolve-Path -LiteralPath $InstallRoot).Path
$info=Get-Content -LiteralPath (Join-Path $InstallRoot 'app\build-info.json') -Raw|ConvertFrom-Json
$panel=Join-Path $env:APPDATA 'Adobe\CEP\extensions\dev.aepstore.avfi\client\panel.js'
$service=Join-Path $InstallRoot 'app\service\AVFI.Service.dll'
if((Get-FileHash -LiteralPath $panel).Hash -ne $info.panelSha256){throw 'Installed AE panel does not match this build'}
if((Get-FileHash -LiteralPath $service).Hash -ne $info.serviceSha256){throw 'Installed service does not match this build'}
$pointer=Get-Content -LiteralPath (Join-Path $InstallRoot 'WinUIData\api\endpoint.json') -Raw|ConvertFrom-Json
$ep=Get-Content -LiteralPath $pointer.credentialsFile -Raw|ConvertFrom-Json
$headers=@{Authorization="Bearer $($ep.token)"}
$health=Invoke-RestMethod ($ep.url+'/v1/health') -Headers $headers -TimeoutSec 5
if($health.version -ne $info.version){throw 'Running service version does not match installer'}
if([IO.Path]::GetFullPath($health.root) -ne $InstallRoot){throw 'API is running from another installation'}
$catalog=Invoke-RestMethod ($ep.url+'/v1/capabilities') -Headers $headers -TimeoutSec 120
$count=0
foreach($ai in $catalog.ais){if($ai.available){$count+=$ai.models.Count}}
if($count -eq 0){throw 'No available interpolation models returned'}
[pscustomobject]@{Version=$health.version;InstallRoot=$InstallRoot;PanelMatches=$true;ServiceMatches=$true;AvailableModels=$count}
