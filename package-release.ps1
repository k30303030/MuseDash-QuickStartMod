param([string]$GameDir = $env:MD_DIRECTORY)

$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'build.ps1') -GameDir $GameDir -Configuration Release

$projectFile = Join-Path $PSScriptRoot 'src/InstantReadyGo/InstantReadyGo.csproj'
[xml]$project = Get-Content -LiteralPath $projectFile -Raw
$version = [string]$project.Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Expected a three-part release version in the project file.' }

$dist = Join-Path $PSScriptRoot 'dist'
$dll = Join-Path $dist 'InstantReadyGo.dll'
if ([Reflection.AssemblyName]::GetAssemblyName($dll).Version -ne [version]"$version.0") {
  throw 'Built assembly version does not match the project version.'
}

$release = Join-Path $PSScriptRoot 'release'
New-Item -ItemType Directory -Force -Path $release | Out-Null
$assetName = "InstantReadyGo-v$version-win-x64.zip"
$archive = Join-Path $release $assetName
$manifest = Join-Path $release "$assetName.sha256"

$files = @(
  $dll
  (Join-Path $dist 'README.md')
  (Join-Path $PSScriptRoot 'CHANGELOG.md')
  (Join-Path $dist 'SHA256SUMS.txt')
  (Join-Path $dist 'docs')
)
Compress-Archive -LiteralPath $files -DestinationPath $archive -Force
$hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText($manifest, "$hash  $assetName`n")
Write-Host "Release assets: $archive, $manifest"
