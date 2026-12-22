# Regenerates lib/refs (metadata-only reference assemblies) from a local Dressmaker install.
# Run after a game update changes Assembly-CSharp / Framework, then commit lib/refs.
# The assembly list comes from the <Reference> items in DressmakerMultiplayer.csproj, so the two can't drift.
param([string]$GameDir = "C:\Program Files (x86)\Steam\steamapps\common\Dressmaker")

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot
$out = Join-Path $root "lib\refs"
$managed = Join-Path $GameDir "Dressmaker_Data\Managed"
$core = Join-Path $GameDir "BepInEx\core"

[xml]$proj = Get-Content (Join-Path $root "DressmakerMultiplayer.csproj") -Encoding UTF8
$dlls = $proj.Project.ItemGroup.Reference | Where-Object { $_.Include } | ForEach-Object { $_.Include + ".dll" }
$fromCore = $dlls | Where-Object { Test-Path (Join-Path $core $_) }
$fromManaged = $dlls | Where-Object { $fromCore -notcontains $_ }

dotnet build (Join-Path $PSScriptRoot "refstrip\refstrip.csproj") -c Release -nologo -v q
$tool = Join-Path $PSScriptRoot "refstrip\bin\Release\net8.0\refstrip.dll"

Remove-Item (Join-Path $out "*.dll") -ErrorAction SilentlyContinue
dotnet $tool $managed $out @fromManaged
dotnet $tool $core $out @fromCore
