<#
.SYNOPSIS
  Baut LstMail: Tests, Veroeffentlichung (self-contained, win-x64), optional Code-Signierung, MSI.

.EXAMPLE
  .\build.ps1 -Version 1.2.0

.NOTES
  Code-Signierung (optional, sonst bleiben die Dateien unsigniert):
    CODESIGN_PFX_PATH + CODESIGN_PFX_PASSWORD   PFX-Datei mit Code-Signing-Zertifikat
    CODESIGN_CERT_THUMBPRINT                     alternativ: Zertifikat aus Cert:\CurrentUser\My
    CODESIGN_TIMESTAMP_URL                       Zeitstempeldienst (Standard: DigiCert)
  Mit -SkipSign wird nie signiert (z. B. wenn in der CI mit Azure Artifact Signing signiert wird).
#>
[CmdletBinding()]
param(
    [string]$Version = "1.0.0",
    [ValidateSet("All", "Publish", "Installer")]
    [string]$Stage = "All",
    [switch]$SkipTests,
    [switch]$SkipSign
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$artifacts = Join-Path $root "artifacts"
$publishRoot = Join-Path $artifacts "publish"
$appDir = Join-Path $publishRoot "app"
$installerOut = Join-Path $artifacts "installer"

function Invoke-Dotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args -join ' ') ist fehlgeschlagen (Exit-Code $LASTEXITCODE)." }
}

function Get-SigningCertificate {
    if ($env:CODESIGN_PFX_PATH) {
        $flags = [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::UserKeySet
        return New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($env:CODESIGN_PFX_PATH, $env:CODESIGN_PFX_PASSWORD, $flags)
    }
    if ($env:CODESIGN_CERT_THUMBPRINT) {
        return Get-Item "Cert:\CurrentUser\My\$($env:CODESIGN_CERT_THUMBPRINT)"
    }
    return $null
}

function Invoke-CodeSign([string[]]$Files) {
    if ($SkipSign) { return }
    $cert = Get-SigningCertificate
    if (-not $cert) {
        Write-Warning "Kein Code-Signing-Zertifikat konfiguriert - $($Files.Count) Datei(en) bleiben unsigniert."
        return
    }
    $timestamp = if ($env:CODESIGN_TIMESTAMP_URL) { $env:CODESIGN_TIMESTAMP_URL } else { "http://timestamp.digicert.com" }
    foreach ($file in $Files) {
        $result = Set-AuthenticodeSignature -FilePath $file -Certificate $cert -HashAlgorithm SHA256 -TimestampServer $timestamp -IncludeChain NotRoot
        # "UnknownError" = gueltig signiert, aber Stammzertifikat auf diesem Rechner nicht vertrauenswuerdig (Testzertifikat)
        if ($result.Status -ne "Valid" -and -not ($result.Status -eq "UnknownError" -and $env:CODESIGN_ALLOW_UNTRUSTED -eq "1")) {
            throw "Signieren von $file fehlgeschlagen: $($result.Status) $($result.StatusMessage)"
        }
        Write-Host "Signiert: $(Split-Path $file -Leaf) [$($result.Status)]"
    }
}

if ($Stage -in "All", "Publish") {
    if (-not $SkipTests) {
        Invoke-Dotnet test (Join-Path $root "tests\LstMail.Tests\LstMail.Tests.csproj") "-c" "Release"
    }

    if (Test-Path $publishRoot) { Remove-Item $publishRoot -Recurse -Force }
    foreach ($project in "LstMail.Service", "LstMail.Config") {
        # MSBuild-Properties immer in Anfuehrungszeichen: PowerShell 7 zerlegt sonst "-p:Name=Wert"
        Invoke-Dotnet publish (Join-Path $root "src\$project\$project.csproj") `
            "-c" "Release" "-r" "win-x64" "--self-contained" "true" `
            "-p:Version=$Version" "-p:DebugType=None" "-p:DebugSymbols=false" `
            "-o" (Join-Path $publishRoot $project)
    }

    # Dienst und Konfig-Tool teilen sich ein Programmverzeichnis (gleiche .NET-Laufzeit)
    New-Item -ItemType Directory -Force $appDir | Out-Null
    Copy-Item (Join-Path $publishRoot "LstMail.Service\*") $appDir -Recurse -Force
    $configDir = Join-Path $publishRoot "LstMail.Config"
    $conflicts = @()
    Get-ChildItem $configDir -Recurse -File | ForEach-Object {
        $relative = $_.FullName.Substring($configDir.Length + 1)
        $target = Join-Path $appDir $relative
        if (Test-Path $target) {
            if ((Get-FileHash $target).Hash -ne (Get-FileHash $_.FullName).Hash) { $conflicts += $relative }
        }
        else {
            New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
            Copy-Item $_.FullName $target
        }
    }
    if ($conflicts.Count -gt 0) {
        throw "Dienst und Konfig-Tool liefern unterschiedliche Versionen gleicher Dateien: $($conflicts -join ', ')"
    }

    $ownFiles = Get-ChildItem $appDir -File | Where-Object { $_.Name -like "LstMail.*.exe" -or $_.Name -like "LstMail.*.dll" } | ForEach-Object FullName
    Invoke-CodeSign $ownFiles
    Write-Host "Programmdateien: $appDir ($((Get-ChildItem $appDir -Recurse -File).Count) Dateien)"
}

if ($Stage -in "All", "Installer") {
    if (-not (Test-Path (Join-Path $appDir "LstMail.Service.exe"))) { throw "Bitte zuerst -Stage Publish ausfuehren." }
    $msiVersion = ($Version -split '[-+]')[0]
    if (Test-Path $installerOut) { Remove-Item $installerOut -Recurse -Force }
    Invoke-Dotnet build (Join-Path $root "installer\LstMail.Installer.wixproj") "-c" "Release" `
        "-p:ProductVersion=$msiVersion" "-p:AppDir=$appDir" "-o" $installerOut

    $msi = Get-ChildItem $installerOut -Recurse -Filter "*.msi" | Select-Object -First 1
    if (-not $msi) { throw "MSI wurde nicht erzeugt." }
    $final = Join-Path $artifacts "LstMail-Setup-$Version.msi"
    Copy-Item $msi.FullName $final -Force
    Invoke-CodeSign @($final)
    $hash = (Get-FileHash $final -Algorithm SHA256).Hash
    "$hash  $(Split-Path $final -Leaf)" | Set-Content -Encoding ascii "$final.sha256"
    Write-Host "Setup: $final"
    Write-Host "SHA256: $hash"
}
