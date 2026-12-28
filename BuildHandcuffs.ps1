param([string]$Game = "$env:APPDATA\Vintagestory")
$ErrorActionPreference = 'Stop'
$src = Join-Path $PSScriptRoot handcuffs
$info = Get-Content "$src\modinfo.json" -Raw | ConvertFrom-Json
$version = (Get-Item "$Game\VintagestoryLib.dll").VersionInfo.ProductVersion
Write-Host "Building $($info.name) against Vintage Story $version"
$dist = Join-Path $PSScriptRoot dist
[void][IO.Directory]::CreateDirectory($dist)
$dll = Join-Path $PSScriptRoot '.work\GaHandcuffs.dll'
[void][IO.Directory]::CreateDirectory((Split-Path $dll))
& "$PSScriptRoot\Compile.ps1" $Game "$src\src" $dll @('Mods\VSEssentials.dll','Mods\VSSurvivalMod.dll','Lib\0Harmony.dll','Lib\cairo-sharp.dll')
$zip = Join-Path $dist "$($info.modid)-$($info.version).zip"
Compress-Archive -LiteralPath $dll,"$src\modinfo.json","$src\assets" -DestinationPath $zip -Force
Write-Host $zip
