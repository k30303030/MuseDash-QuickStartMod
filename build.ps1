param(
  [string]$GameDir = $env:MD_DIRECTORY,
  [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release'
)
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($GameDir)) {
  throw 'Provide -GameDir or set MD_DIRECTORY to the Muse Dash installation folder.'
}
$GameDir = (Resolve-Path -LiteralPath $GameDir).Path
Push-Location $PSScriptRoot
try {
  & dotnet run --project tests/InstantReadyGo.Tests -c Release
  if ($LASTEXITCODE -ne 0) { throw 'Offline tests failed.' }
  & dotnet build src/InstantReadyGo/InstantReadyGo.csproj -c $Configuration "-p:GameDir=$GameDir" --nologo
  if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
  $destination = Join-Path $PSScriptRoot 'dist'
  New-Item -ItemType Directory -Force -Path $destination | Out-Null
  $binary = Join-Path $PSScriptRoot "artifacts/$Configuration/InstantReadyGo.dll"
  if ($Configuration -eq 'Release') {
    $text = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($binary))
    if ($text -match '[A-Za-z]:[\\/](Users|Documents and Settings)[\\/]' -or $text -match '\.pdb') {
      throw 'Release binary unexpectedly contains a local path or PDB record.'
    }
  }
  Copy-Item -LiteralPath $binary -Destination $destination
  Copy-Item -LiteralPath README.md -Destination $destination
  $docs = Join-Path $destination 'docs'
  New-Item -ItemType Directory -Force -Path $docs | Out-Null
  Copy-Item -LiteralPath docs/COMPATIBILITY.md -Destination $docs
  Copy-Item -LiteralPath docs/TESTING.md -Destination $docs
  Copy-Item -LiteralPath docs/AUDIT.md -Destination $docs
  $hash = (Get-FileHash -LiteralPath "$destination/InstantReadyGo.dll" -Algorithm SHA256).Hash
  [IO.File]::WriteAllText((Join-Path $destination 'SHA256SUMS.txt'), "$hash  InstantReadyGo.dll`n")
  Write-Host "Build complete: $destination (not installed into the game)."
} finally {
  Pop-Location
}
