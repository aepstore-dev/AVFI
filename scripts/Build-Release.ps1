param([Parameter(Mandatory)][string]$RuntimeRoot, [string]$Iscc = 'ISCC.exe')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$RuntimeRoot = (Resolve-Path -LiteralPath $RuntimeRoot).Path
foreach ($required in @('engine\Flowframes.exe','runtime\dlss5-visual-enhancer-v7.0')) {
    if (!(Test-Path -LiteralPath (Join-Path $RuntimeRoot $required))) { throw "Missing runtime component: $required. See docs/BUILD.md." }
}
[xml]$project = Get-Content -LiteralPath "$root\winui\Flowframes.WinUI.csproj"
$version = [string]$project.Project.PropertyGroup.Version
& dotnet publish "$root\winui\Flowframes.WinUI.csproj" -c Release -o "$root\app"
if ($LASTEXITCODE) { throw 'Application build failed' }
& $Iscc "/DRoot=$root" "/DRuntimeRoot=$RuntimeRoot" "/DAppVersion=$version" "$root\installer\AVFI.iss"
if ($LASTEXITCODE) { throw 'Installer build failed' }
$file = "$root\dist\AVFI-Setup.exe"
$hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$file.sha256", "$hash  AVFI-Setup.exe`n")
Write-Output "Built AVFI $version : $file"
