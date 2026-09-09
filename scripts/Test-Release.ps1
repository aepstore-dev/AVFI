$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
& dotnet run --project "$root\tests\desktop\DesktopChecks.csproj" -c Release
if ($LASTEXITCODE) { throw 'Desktop checks failed' }
foreach ($path in @('scripts\Build-Release.ps1','scripts\New-Release.ps1')) {
    $errors=$null; $tokens=$null
    [Management.Automation.Language.Parser]::ParseFile((Join-Path $root $path),[ref]$tokens,[ref]$errors) | Out-Null
    if ($errors.Count) { throw ($errors | Out-String) }
}
Write-Output 'Release scripts parsed successfully.'
