<#
.SYNOPSIS
  TrashPanda'yı tek dosyalık exe olarak yayınlar.
.DESCRIPTION
  Varsayılan: .NET çalışma zamanını içine alan (self-contained) tek exe → dist\TrashPanda-<sürüm>-win-x64.exe
  -FrameworkDependent: .NET 10 Desktop Runtime kurulu bilgisayarlar için çok daha küçük exe.
.EXAMPLE
  .\build\publish.ps1
  .\build\publish.ps1 -FrameworkDependent -Runtime win-arm64
#>
param(
    [string]$Runtime = "win-x64",
    [switch]$FrameworkDependent
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root "src\TrashPanda.App\TrashPanda.App.csproj"
$out = Join-Path $root "artifacts\publish\$Runtime"
$dist = Join-Path $root "dist"

[xml]$csproj = Get-Content $project
$version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { $version = "0.0.0" }

$selfContained = if ($FrameworkDependent) { "false" } else { "true" }
dotnet publish $project -c Release -r $Runtime -o $out `
    -p:SelfContained=$selfContained `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=$selfContained `
    -p:DebugType=none `
    -p:SatelliteResourceLanguages=tr%3Ben
if ($LASTEXITCODE -ne 0) { throw "dotnet publish başarısız oldu." }

New-Item -ItemType Directory -Force $dist | Out-Null
$suffix = if ($FrameworkDependent) { "-fd" } else { "" }
$target = Join-Path $dist "TrashPanda-$version-$Runtime$suffix.exe"
Copy-Item (Join-Path $out "TrashPanda.exe") $target -Force
Copy-Item (Join-Path $PSScriptRoot "install.ps1"), (Join-Path $PSScriptRoot "Kur.cmd") $dist -Force
$hash = (Get-FileHash $target -Algorithm SHA256).Hash
"{0}  {1}" -f $hash.ToLower(), (Split-Path $target -Leaf) | Set-Content "$target.sha256" -Encoding ascii
"Hazır: $target ({0:N1} MB)" -f ((Get-Item $target).Length / 1MB)
