<#
.SYNOPSIS
  TrashPanda'yı bu kullanıcı için kurar ya da kaldırır (yönetici izni gerekmez).
.DESCRIPTION
  Kurulum: exe'yi %LOCALAPPDATA%\Programs\TrashPanda klasörüne kopyalar, Başlat menüsüne (istenirse masaüstüne)
  kısayol ekler ve Windows Ayarlar > Uygulamalar listesine kaydeder; oradan kaldırılabilir.
  Kaldırma: programı, kısayolları, Dosya Gezgini menüsünü ve zamanlanmış taramayı siler.
  Tarama geçmişi, karantina ve ayarlar (%LOCALAPPDATA%\TrashPanda) yalnızca -RemoveData ile silinir.
.EXAMPLE
  .\install.ps1                 # yanındaki TrashPanda-*.exe dosyasını kurar
  .\install.ps1 -Desktop        # masaüstü kısayolu da ekler
  .\install.ps1 -Uninstall      # kaldırır
#>
param(
    [string]$Exe,
    [switch]$Desktop,
    [switch]$Uninstall,
    [switch]$RemoveData,
    [switch]$Quiet
)
$ErrorActionPreference = "Stop"

$installDir = Join-Path $env:LOCALAPPDATA "Programs\TrashPanda"
$target = Join-Path $installDir "TrashPanda.exe"
$startMenu = Join-Path ([Environment]::GetFolderPath("Programs")) "TrashPanda.lnk"
$desktopLnk = Join-Path ([Environment]::GetFolderPath("Desktop")) "TrashPanda.lnk"
$uninstallKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\TrashPanda"

# Açık TrashPanda'nın kapanmasını ister ve bekler. Zorla kapatılmaz: silme ya da geri yükleme yarıda kalabilir.
function Stop-TrashPanda([string]$quitWith) {
    # Yönetici olarak açık kopyanın yolu okunamaz (boş gelir); o da kurulu kopya olabilir.
    $find = { Get-Process TrashPanda -ErrorAction SilentlyContinue | Where-Object { -not $_.Path -or $_.Path -eq $target } }
    if (-not (& $find)) { return }

    Write-Host "TrashPanda açık; kapanması isteniyor. Süren bir işlem varsa TrashPanda penceresinde sorulur..."
    try { Start-Process $quitWith "--quit" -NoNewWindow -Wait } catch { }
    while (& $find) {
        if ($Quiet) { throw "TrashPanda açık. Kapatıp yeniden deneyin." }
        Read-Host "TrashPanda hâlâ açık. Kapatın, sonra Enter'a basın (vazgeçmek için Ctrl+C)" | Out-Null
    }
}

function New-Shortcut([string]$path, [string]$exe) {
    $shell = New-Object -ComObject WScript.Shell
    $lnk = $shell.CreateShortcut($path)
    $lnk.TargetPath = $exe
    $lnk.WorkingDirectory = Split-Path $exe
    $lnk.IconLocation = "$exe,0"
    $lnk.Description = "Diskinizi neyin doldurduğunu bulun ve çöp dosyaları temizleyin"
    $lnk.Save()
}

if ($Uninstall) {
    Stop-TrashPanda $target
    Remove-Item $startMenu, $desktopLnk -Force -ErrorAction SilentlyContinue
    foreach ($k in "Directory\shell\TrashPanda", "Directory\Background\shell\TrashPanda", "Drive\shell\TrashPanda") {
        Remove-Item "HKCU:\Software\Classes\$k" -Recurse -Force -ErrorAction SilentlyContinue
    }
    # Görev hiç oluşturulmadıysa schtasks hata yazar; "Stop" ile bu, kaldırmayı yarıda keserdi.
    $ErrorActionPreference = "Continue"
    schtasks.exe /Delete /TN "TrashPanda\Düzenli tarama" /F 2>$null | Out-Null
    $ErrorActionPreference = "Stop"
    Remove-Item $uninstallKey -Recurse -Force -ErrorAction SilentlyContinue
    if ($RemoveData) { Remove-Item (Join-Path $env:LOCALAPPDATA "TrashPanda") -Recurse -Force -ErrorAction SilentlyContinue }
    # Çalışan betik kendi klasöründe olabilir; klasörü biraz sonra silen ayrı bir işlem başlat.
    Start-Process cmd.exe -ArgumentList "/c timeout /t 2 /nobreak >nul & rmdir /s /q `"$installDir`"" -WindowStyle Hidden
    Write-Host "TrashPanda kaldırıldı."
    if (-not $RemoveData) { Write-Host "Tarama geçmişi, karantina ve ayarlar duruyor: $env:LOCALAPPDATA\TrashPanda" }
    # Diğer sürücülerdeki karantinalara dokunulmaz: içinde geri istenecek dosyalar olabilir.
    foreach ($drive in [IO.DriveInfo]::GetDrives() | Where-Object { $_.DriveType -in "Fixed", "Removable" }) {
        $folder = Join-Path $drive.Name "TrashPanda.Karantina"
        if ([IO.Directory]::Exists($folder)) { Write-Host "Karantina klasörü duruyor, isterseniz elle silebilirsiniz: $folder" }
    }
    return
}

if (-not $Exe) {
    $Exe = Get-ChildItem $PSScriptRoot -Filter "TrashPanda*.exe" | Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $Exe -or -not (Test-Path $Exe)) { throw "Kurulacak TrashPanda exe dosyası bulunamadı. -Exe ile yolunu verin." }

Stop-TrashPanda (Resolve-Path $Exe).ProviderPath
New-Item -ItemType Directory -Force $installDir | Out-Null
Copy-Item $Exe $target -Force
Copy-Item $PSCommandPath (Join-Path $installDir "install.ps1") -Force

New-Shortcut $startMenu $target
if ($Desktop) { New-Shortcut $desktopLnk $target }

$version = (Get-Item $target).VersionInfo.ProductVersion
if (-not $version) { $version = "0.1.0" }
$version = ($version -split '\+')[0]
New-Item $uninstallKey -Force | Out-Null
$ps = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$installDir\install.ps1`" -Uninstall"
$values = @{
    DisplayName = "TrashPanda"; DisplayVersion = $version; Publisher = "TrashPanda"
    DisplayIcon = "$target,0"; InstallLocation = $installDir
    UninstallString = $ps; QuietUninstallString = "$ps -Quiet"
    EstimatedSize = [int]((Get-Item $target).Length / 1KB)
}
foreach ($k in $values.Keys) { Set-ItemProperty $uninstallKey -Name $k -Value $values[$k] }
Set-ItemProperty $uninstallKey -Name NoModify -Value 1 -Type DWord
Set-ItemProperty $uninstallKey -Name NoRepair -Value 1 -Type DWord

Write-Host "TrashPanda kuruldu: $target"
Write-Host "Başlat menüsünden açabilirsiniz. Kaldırmak için: Ayarlar > Uygulamalar > TrashPanda."
if (-not $Quiet) { Start-Process $target }
