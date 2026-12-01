<#
.SYNOPSIS
  Ende-zu-Ende-Test von LstMail ohne Administratorrechte und ohne echtes Postfach.

.DESCRIPTION
  1. Baut den Dienst und das Hilfsprogramm MailFactory.
  2. Startet einen lokalen POP3-Testserver (pop3server.py, Python 3) mit einer "alten" Mail.
  3. Startet LstMail.Service im Konsolenmodus mit eigenem Datenverzeichnis (LSTMAIL_DATA).
  4. Legt Test-Mails ab (gueltiger Alarm, ohne ZIP, unverschluesseltes ZIP, falsches Passwort,
     fremder Absender) und prueft Ereignisse, Ablage und Loeschungen auf dem Server.

  Gedruckt wird dabei nicht (kein Drucker konfiguriert -> Warnung 3102 ist erwartet).
  Exit-Code 0 = alle Pruefungen bestanden.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\e2e\run-e2e.ps1
#>
[CmdletBinding()]
param(
    [int]$Port = 0,
    [int]$TimeoutSeconds = 90,
    [switch]$KeepWorkDir
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$work = Join-Path $PSScriptRoot ('.work\' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$maildir = Join-Path $work 'maildir'
$data = Join-Path $work 'data'
$ablage = Join-Path $work 'ablage'
New-Item -ItemType Directory -Force $maildir, $data, $ablage | Out-Null

function Invoke-Dotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args -join ' ') ist fehlgeschlagen ($LASTEXITCODE)." }
}

function Get-FreePort {
    $listener = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, 0)
    $listener.Start(); $p = $listener.LocalEndpoint.Port; $listener.Stop(); return $p
}

function Get-Python {
    foreach ($candidate in @('python', 'python3', 'py')) {
        $cmd = Get-Command $candidate -ErrorAction SilentlyContinue
        if ($cmd) { return $cmd.Source }
    }
    throw 'Python 3 wurde nicht gefunden (benoetigt fuer den POP3-Testserver).'
}

function Get-EventIds([string]$file) {
    if (-not (Test-Path $file)) { return @() }
    # Zeilen wie "22:04:50 [Information] 2000: ..."
    return @(Select-String -Path $file -Pattern '^\d\d:\d\d:\d\d \[\w+\] (\d+):' | ForEach-Object { [int]$_.Matches[0].Groups[1].Value })
}

function Wait-Until([scriptblock]$condition, [string]$what) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if (& $condition) { return }
        Start-Sleep -Milliseconds 500
    }
    throw "Zeitueberschreitung: $what"
}

if ($Port -eq 0) { $Port = Get-FreePort }
$python = Get-Python
$serviceOut = Join-Path $work 'service.out.txt'
$serviceErr = Join-Path $work 'service.err.txt'
$popLog = Join-Path $work 'pop3.log'
$pop = $null
$service = $null
$failures = New-Object System.Collections.Generic.List[string]
$previousData = $env:LSTMAIL_DATA

try {
    Write-Host "== Build (Arbeitsverzeichnis $work)"
    Invoke-Dotnet build (Join-Path $repo 'src\LstMail.Service\LstMail.Service.csproj') '-c' 'Debug' '-o' (Join-Path $work 'service') '--nologo' '-v' 'q'
    Invoke-Dotnet build (Join-Path $PSScriptRoot 'MailFactory\MailFactory.csproj') '-c' 'Debug' '-o' (Join-Path $work 'mailfactory') '--nologo' '-v' 'q'
    $factory = Join-Path $work 'mailfactory\MailFactory.exe'

    & $factory config $data $Port $ablage | Out-Host
    & $factory mail $maildir old '0-old.eml' | Out-Host

    Write-Host "== POP3-Testserver auf 127.0.0.1:$Port"
    $pop = Start-Process $python -ArgumentList @("`"$PSScriptRoot\pop3server.py`"", "`"$maildir`"", $Port, "`"$popLog`"") -PassThru -WindowStyle Hidden

    Write-Host '== LstMail-Dienst im Konsolenmodus'
    $env:LSTMAIL_DATA = $data
    $service = Start-Process (Join-Path $work 'service\LstMail.Service.exe') -PassThru -WindowStyle Hidden `
        -RedirectStandardOutput $serviceOut -RedirectStandardError $serviceErr
    Wait-Until { (Get-EventIds $serviceOut) -contains 1104 } 'Erstverbindung mit dem Postfach (Ereignis 1104)'

    Write-Host '== Test-Mails einliefern'
    foreach ($kind in 'alarm', 'nozip', 'unencrypted', 'wrongpw', 'foreign') {
        & $factory mail $maildir $kind "$kind.eml" | Out-Host
    }
    Wait-Until {
        ((Get-EventIds $serviceOut) -contains 2003) -and (@(Get-ChildItem $maildir -Filter '*.eml').Count -le 2)
    } 'Verarbeitung und Loeschung der Test-Mails'
    Start-Sleep -Seconds 2

    Write-Host '== Pruefungen'
    $ids = Get-EventIds $serviceOut
    $expected = [ordered]@{
        1100 = 'Mit Postfach verbunden'
        1104 = 'Erstverbindung: vorhandene Mail wird nicht verarbeitet'
        2000 = 'Alarm-Mail empfangen'
        2001 = 'Alarmdepesche abgelegt'
        2003 = 'Mails vom Server geloescht'
        2100 = 'Fremder Absender ignoriert'
        3000 = 'Verworfen: kein ZIP'
        3001 = 'Verworfen: ZIP ohne Passwort'
        3002 = 'Verworfen: falsches ZIP-Passwort'
        3102 = 'Kein Drucker konfiguriert (im Test erwartet)'
    }
    foreach ($entry in $expected.GetEnumerator()) {
        if ($ids -contains $entry.Key) { Write-Host ("  OK      {0} {1}" -f $entry.Key, $entry.Value) }
        else { $failures.Add("Ereignis $($entry.Key) fehlt ($($entry.Value))") }
    }
    # Fehler, die in diesem Ablauf nicht auftreten duerfen
    $forbidden = @(1005, 1101, 1102, 3003, 3004, 3005, 3100, 3101, 3200, 9000)
    $unexpected = @($ids | Where-Object { $forbidden -contains $_ })
    if ($unexpected) { $failures.Add("Unerwartete Fehlerereignisse: $($unexpected -join ', ')") }

    $remaining = @(Get-ChildItem $maildir -Filter '*.eml' | ForEach-Object Name | Sort-Object)
    if (($remaining -join ',') -eq '0-old.eml,foreign.eml') { Write-Host '  OK      Im Postfach verbleiben nur die alte und die fremde Mail' }
    else { $failures.Add("Unerwartete Mails im Postfach: $($remaining -join ', ')") }

    $pdfs = @(Get-ChildItem $ablage -Filter '*.pdf' -File)
    if ($pdfs.Count -eq 1 -and $pdfs[0].Name -match '^\d{4}-\d\d-\d\d_\d\d-\d\d-\d\d_Einsatz_4711\.pdf$') {
        Write-Host "  OK      Ablage: $($pdfs[0].Name)"
    }
    else { $failures.Add("Ablage enthaelt $($pdfs.Count) PDF(s): $($pdfs.Name -join ', ')") }

    $stderr = Get-Content $serviceErr -Raw -ErrorAction SilentlyContinue
    if ($stderr -and $stderr.Trim()) { $failures.Add("Fehlerausgabe des Dienstes: $stderr") }
}
catch {
    $failures.Add($_.Exception.Message)
}
finally {
    if ($service -and -not $service.HasExited) { Stop-Process -Id $service.Id -Force }
    if ($pop -and -not $pop.HasExited) { Stop-Process -Id $pop.Id -Force }
    $env:LSTMAIL_DATA = $previousData
}

if ($failures.Count -gt 0) {
    Write-Host ''
    Write-Host '== FEHLGESCHLAGEN' -ForegroundColor Red
    $failures | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
    Write-Host "Protokolle: $work"
    Write-Host '--- Dienst-Ausgabe (Auszug)'
    Get-Content $serviceOut -ErrorAction SilentlyContinue | Select-String '^\d\d:\d\d' | Select-Object -Last 30 | ForEach-Object Line
    exit 1
}

Write-Host ''
Write-Host '== Ende-zu-Ende-Test bestanden' -ForegroundColor Green
if (-not $KeepWorkDir) { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
exit 0
