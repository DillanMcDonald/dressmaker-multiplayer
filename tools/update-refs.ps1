# Regenerates lib/refs (metadata-only reference assemblies) from a local Dressmaker install.
# Run after a game update changes Assembly-CSharp / Framework, then commit lib/refs.
param([string]$GameDir = "C:\Program Files (x86)\Steam\steamapps\common\Dressmaker")

$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot
$out = Join-Path $root "lib\refs"
$managed = Join-Path $GameDir "Dressmaker_Data\Managed"
$core = Join-Path $GameDir "BepInEx\core"

dotnet build (Join-Path $PSScriptRoot "refstrip\refstrip.csproj") -c Release -nologo -v q
$tool = Join-Path $PSScriptRoot "refstrip\bin\Release\net8.0\refstrip.dll"

dotnet $tool $managed $out Assembly-CSharp.dll Framework.dll Newtonsoft.Json.dll com.rlabrecque.steamworks.net.dll `
    UnityEngine.dll UnityEngine.CoreModule.dll UnityEngine.IMGUIModule.dll UnityEngine.InputLegacyModule.dll `
    UnityEngine.ImageConversionModule.dll UnityEngine.TextRenderingModule.dll UnityEngine.UIModule.dll `
    UnityEngine.UI.dll Unity.TextMeshPro.dll
dotnet $tool $core $out BepInEx.dll 0Harmony.dll
