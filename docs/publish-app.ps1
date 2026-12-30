[CmdletBinding()]
param()

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$appProject = Join-Path $repoRoot 'software/dotnet/Harp.Hobgoblin.App/Harp.Hobgoblin.App.csproj'
$publishRoot = Join-Path $repoRoot 'artifacts/docs/app-publish'
$siteApp = Join-Path $repoRoot 'artifacts/docs/site/app'

# The documentation job restores the .NET solution before invoking this script.
dotnet publish $appProject --configuration Release --no-restore --output $publishRoot
if ($LASTEXITCODE -ne 0) { throw 'Hobgoblin app publish failed.' }

$webRoot = Join-Path $publishRoot 'wwwroot'
if (-not (Test-Path (Join-Path $webRoot 'index.html'))) {
    throw "The app publish did not create $webRoot/index.html."
}
New-Item -ItemType Directory -Path $siteApp -Force | Out-Null
Copy-Item -Path (Join-Path $webRoot '*') -Destination $siteApp -Recurse -Force
if (-not (Test-Path (Join-Path $siteApp '_framework/blazor.webassembly.js'))) {
    throw 'The documentation app is missing its Blazor runtime.'
}
if (-not (Test-Path (Join-Path $siteApp '_content/BFC.WebSerial/bfc-webserial.js'))) {
    throw 'The documentation app is missing its Web Serial module.'
}
