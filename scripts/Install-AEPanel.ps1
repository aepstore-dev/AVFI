param([Parameter(Mandatory)][string]$AppPath)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$AppPath=(Resolve-Path -LiteralPath $AppPath).Path
if (!(Test-Path -LiteralPath (Join-Path (Split-Path $AppPath) 'service\AVFI.Service.exe'))) { throw 'Publish/install the AVFI service first.' }
$target=Join-Path $env:APPDATA 'Adobe\CEP\extensions\dev.aepstore.avfi'
New-Item -ItemType Directory -Force -Path $target | Out-Null
Copy-Item -Path "$root\ae\*" -Destination $target -Recurse -Force
[IO.File]::WriteAllText((Join-Path $target 'installation.json'),(@{app=$AppPath}|ConvertTo-Json))
foreach ($version in 11..14) {
    $key="HKCU:\Software\Adobe\CSXS.$version"
    New-Item -Path $key -Force | Out-Null
    New-ItemProperty -Path $key -Name PlayerDebugMode -Value '1' -PropertyType String -Force | Out-Null
}
Write-Output "Panel installed: $target. Restart AE; Window > Extensions > AVFI."
