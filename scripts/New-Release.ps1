param(
    [Parameter(Mandatory)][ValidateSet('major','minor','patch')][string]$Bump,
    [Parameter(Mandatory)][string]$NotesFile,
    [Parameter(Mandatory)][string]$RuntimeRoot,
    [string]$Iscc = 'ISCC.exe'
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location -LiteralPath $root
if (git status --porcelain) { throw 'Commit or stash local changes before releasing.' }
if ((git branch --show-current) -ne 'main') { throw 'Release from main.' }
$notes = Get-Content -LiteralPath (Resolve-Path -LiteralPath $NotesFile) -Raw
if ([string]::IsNullOrWhiteSpace($notes)) { throw 'Release notes are required.' }
$project = Join-Path $root 'winui\Flowframes.WinUI.csproj'
$text = Get-Content -LiteralPath $project -Raw
$old = [version]([regex]::Match($text,'<Version>(.*?)</Version>').Groups[1].Value)
$new = switch($Bump) { major { "$($old.Major+1).0.0" } minor { "$($old.Major).$($old.Minor+1).0" } patch { "$($old.Major).$($old.Minor).$($old.Build+1)" } }
if (git tag --list "v$new") { throw 'Tag already exists.' }
[IO.File]::WriteAllText($project, $text.Replace("<Version>$old</Version>","<Version>$new</Version>"))
try {
    & "$PSScriptRoot\Test-Release.ps1"
    & "$PSScriptRoot\Build-Release.ps1" -RuntimeRoot $RuntimeRoot -Iscc $Iscc
} catch { [IO.File]::WriteAllText($project,$text); throw }
$notePath = "docs/releases/v$new.md"
New-Item -ItemType Directory -Force docs/releases | Out-Null
[IO.File]::WriteAllText((Join-Path $root $notePath),$notes)
git add -- winui/Flowframes.WinUI.csproj $notePath
git commit -m "Release AVFI $new"
if ($LASTEXITCODE) { throw 'Commit failed' }
git tag -a "v$new" -m "AVFI $new"
if ($LASTEXITCODE) { throw 'Tag failed' }
git push origin main "v$new"
if ($LASTEXITCODE) { throw 'Push failed; local release commit/tag retained for retry.' }
gh release create "v$new" dist/AVFI-Setup.exe dist/AVFI-Setup.exe.sha256 --repo aepstore-dev/AVFI --verify-tag --draft --title "AVFI $new" --notes-file $notePath
if ($LASTEXITCODE) { throw 'Release upload failed; inspect the tag before retrying.' }
gh release edit "v$new" --repo aepstore-dev/AVFI --draft=false --latest
if ($LASTEXITCODE) { throw 'Publishing failed; release remains a draft.' }
