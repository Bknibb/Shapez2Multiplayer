param([Parameter(Mandatory=$true)][string]$GameDirectory)
$ErrorActionPreference = 'Stop'
$env:SPZ2_PATH = (Resolve-Path -LiteralPath (Join-Path $GameDirectory 'shapez 2_Data\Managed')).Path
$env:SPZ2_PERSISTENT = Join-Path $PSScriptRoot 'build'
$mod = Join-Path $env:SPZ2_PERSISTENT 'mods\Shapez2Multiplayer'
$dest = Join-Path $env:SPZ2_PERSISTENT 'package\FactoryCoop'
$dotnet = 'dotnet'
if (Test-Path "$env:LOCALAPPDATA\Microsoft\dotnet\sdk\8.*") {
    $env:DOTNET_ROOT = "$env:LOCALAPPDATA\Microsoft\dotnet"
    $dotnet = Join-Path $env:DOTNET_ROOT 'dotnet.exe'
}
foreach ($project in 'ui\Shapez2UILib.csproj','Shapez2Multiplayer.csproj') {
    & $dotnet build (Join-Path $PSScriptRoot $project) -c Release --nologo
    if ($LASTEXITCODE -ne 0) {throw "Build failed for $project"}
}
& $dotnet run --project (Join-Path $PSScriptRoot 'tests\Checks.csproj') -c Release
if ($LASTEXITCODE -ne 0) {throw 'Checks failed'}
New-Item -ItemType Directory -Path $dest -Force | Out-Null
$files=@('Shapez2Multiplayer.dll','ENet-CSharp.dll','enet.dll','manifest.json','translations.json','K4os.Compression.LZ4.dll','K4os.Hash.xxHash.dll','System.Runtime.CompilerServices.Unsafe.dll','Shapez2UILib.dll','0Harmony.dll','MonoMod.Backports.dll','MonoMod.Core.dll','MonoMod.Iced.dll','MonoMod.ILHelpers.dll','MonoMod.RuntimeDetour.dll','MonoMod.Utils.dll','Mono.Cecil.dll','Mono.Cecil.Mdb.dll','Mono.Cecil.Pdb.dll','Mono.Cecil.Rocks.dll','System.Reflection.Emit.ILGeneration.dll','System.Reflection.Emit.Lightweight.dll','System.Reflection.Emit.dll','System.Text.Json.dll','System.Text.Encodings.Web.dll','Microsoft.Bcl.AsyncInterfaces.dll','System.Threading.Tasks.Extensions.dll','System.Numerics.Vectors.dll')
foreach ($file in $files) {
    Copy-Item -LiteralPath (Join-Path $mod $file) -Destination $dest -Force
}
Write-Host "Windows mod folder ready at $dest"
