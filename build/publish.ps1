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
$name = "TrashPanda-$version-$Runtime$suffix"
Get-ChildItem $dist -Filter "$name*" -ErrorAction SilentlyContinue | Remove-Item -Force

# 1) Tek başına çalışan exe
$target = Join-Path $dist "$name.exe"
Copy-Item (Join-Path $out "TrashPanda.exe") $target -Force

# 2) Kurulum paketi: exe + Kur.cmd + install.ps1 + BENIOKU.txt
$stage = Join-Path $root "artifacts\zip\$name"
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item (Join-Path $out "TrashPanda.exe") (Join-Path $stage "TrashPanda.exe")
Copy-Item (Join-Path $PSScriptRoot "install.ps1"), (Join-Path $PSScriptRoot "Kur.cmd"), (Join-Path $PSScriptRoot "BENIOKU.txt") $stage
$zip = Join-Path $dist "$name-kurulum.zip"
Compress-Archive -Path (Join-Path $stage "*") -DestinationPath $zip -Force

# 3) Doğrulama özetleri
$sums = foreach ($f in $target, $zip) { "{0}  {1}" -f (Get-FileHash $f -Algorithm SHA256).Hash.ToLower(), (Split-Path $f -Leaf) }
$sums | Set-Content (Join-Path $dist "SHA256SUMS.txt") -Encoding ascii

"Hazır:"
foreach ($f in $target, $zip) { "  {0} ({1:N1} MB)" -f (Split-Path $f -Leaf), ((Get-Item $f).Length / 1MB) }
