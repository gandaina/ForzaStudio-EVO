# Builds the tool in obj\HaltechDash, makes the dash of one car and checks it. Changes nothing in the game.
#   powershell -ExecutionPolicy Bypass -File build.ps1 -Game F:\Xenia\Games\FM4_Extracted -Car TOY_SupraRZ_98 -Out D:\dash
param([Parameter(Mandatory=$true)][string]$Game, [Parameter(Mandatory=$true)][string]$Car, [Parameter(Mandatory=$true)][string]$Out)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot\..\..").Path; $bin = "$repo\bin\Debug"; $obj = "$repo\obj\HaltechDash"
if (-not (Test-Path "$bin\ForzaStudioEVO.exe")) { throw "Build Forza Studio EVO (Debug) first" }
New-Item -ItemType Directory -Force $obj | Out-Null
Copy-Item "$bin\ForzaStudioEVO.exe" $obj -Force
Get-ChildItem $bin -Filter *.dll | Copy-Item -Destination $obj -Force
$xna = (Get-ChildItem 'C:\Windows\assembly\GAC_32\Microsoft.Xna.Framework\3.1*\*.dll' | Select-Object -First 1).FullName
foreach ($n in 'build', 'check') {
    & C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe -nologo -optimize -platform:x86 "-r:$obj\ForzaStudioEVO.exe" "-r:$xna" "-out:$obj\$n.exe" "$PSScriptRoot\$n.cs"
    if ($LASTEXITCODE) { throw "$n.cs does not compile" }
    Copy-Item "$PSScriptRoot\app.config" "$obj\$n.exe.config" -Force
}
& "$obj\build.exe" "$Game\Media\cars\CHE_55_FLM09_10.zip" "$PSScriptRoot\png" $Out "$bin\texconv.exe" $Car
if ($LASTEXITCODE) { throw 'dash not made' }
& "$obj\check.exe" $Out
