# AGENTS.md – Leitfaden für KI-Agenten und Mitentwickler

Diese Datei richtet sich an KI-Coding-Agenten (Claude Code, Codex, Copilot, Cursor …) und an Menschen,
die LstMail weiterentwickeln – auch ohne tiefe .NET-Kenntnisse („Vibe Coding“). Sie beschreibt, wie das
Projekt aufgebaut ist, wie man baut und testet, und welche Regeln **nicht** gebrochen werden dürfen.

> **LstMail ist sicherheitsrelevant:** Es druckt Alarmdepeschen für Einsatzkräfte. Ein Fehler kann
> bedeuten, dass ein Alarm nicht ausgedruckt wird. Lieber eine Änderung weniger als eine ungetestete.

## Worum es geht

Windows-Dienst, der ein Postfach (IMAP mit IDLE/Push oder POP3) überwacht. Mails von vertrauenswürdigen
Absendern mit passwortgeschütztem ZIP werden entpackt, die PDF-Alarmdepesche wird auf mehreren Druckern
(je eigene Anzahl) gedruckt, abgelegt, später archiviert, und die Mail wird vom Server gelöscht. Dazu ein
Konfigurationsprogramm (WinForms) und ein MSI-Setup. Bedienung: [docs/Anleitung.md](docs/Anleitung.md).

## Schnellstart

Voraussetzungen: Windows 10/11 x64, **.NET 10 SDK**, für den E2E-Test **Python 3**.

```powershell
dotnet build LstMail.slnx                                         # bauen
dotnet test tests\LstMail.Tests\LstMail.Tests.csproj              # Unit-Tests (~1 s)
powershell -ExecutionPolicy Bypass -File tools\e2e\run-e2e.ps1    # Ende-zu-Ende-Test (~30 s, ohne Admin)
.\build.ps1 -Version 1.2.3 -SkipSign                              # Tests + Veröffentlichung + MSI nach artifacts\
```

Alles funktioniert **ohne Administratorrechte** – außer dem Installieren des MSI.

## Projektstruktur

```
src/LstMail.Core/          Gesamte Fachlogik (von Dienst und Konfig-Tool genutzt)
  AppPaths.cs              Namen, Pfade, Testmodus über LSTMAIL_DATA
  Configuration/           AppConfig (Modell + Validate), ConfigStore (JSON), SecretProtector (DPAPI)
  Mail/                    MailConnector (TCP-Keepalive), ImapAlarmReceiver, Pop3AlarmReceiver,
                           SenderFilter, MailState (bereits gesehene Mails), MailConnectionTester
  Alarm/                   AlarmExtractor (ZIP->PDF), AlarmProcessor (drucken, ablegen),
                           AlarmFileStore, Archiver
  Printing/                PdfiumNative (P/Invoke), PdfRasterizer, PdfPrinter (GDI+), TestPdf
  Power/StandbyBlocker.cs  PowerCreateRequest/PowerSetRequest
  Ipc/                     Steuer-Pipe (Status, Druckerliste, Testdruck), ServiceStatus
  Diagnostics/AppLog.cs    EventIds (alle Ereignis-IDs!), EventLogWriter, ErrorThrottle
src/LstMail.Service/       Windows-Dienst (Generic Host): MailWorker, ArchiveWorker, StandbyWorker,
                           ControlPipeServer, LifecycleLogger
src/LstMail.Config/        Konfigurationsprogramm (WinForms, UI im Code gebaut, kein Designer)
tests/LstMail.Tests/       xUnit-Tests (ZIP, PDF, Archiv, Konfiguration, AlarmProcessor)
tools/e2e/                 Ende-zu-Ende-Test: POP3-Testserver, MailFactory, run-e2e.ps1
installer/                 WiX-v5-MSI (Package.wxs, License.rtf)
.github/workflows/         ci.yml (Build, Tests, E2E, Secret-Scan), release.yml (Tag v* -> Release)
docs/Anleitung.md          Bedienungs- und Installationsanleitung (Endanwender)
```

### Ablauf einer Alarm-Mail

`MailWorker` → `ImapAlarmReceiver`/`Pop3AlarmReceiver` (neue Mails seit letzter UID, Absender prüfen)
→ `AlarmProcessor.Process` → `AlarmExtractor.Extract` (ZIP muss verschlüsselt sein, PDF muss drin sein)
→ **erst drucken** (`GdiAlarmPrinter`: einmal rendern, auf alle Drucker) → **dann ablegen**
→ Mail-Status merken → Mail vom Server löschen.

## Testen

| Was | Wie |
|---|---|
| Unit-Tests | `dotnet test tests\LstMail.Tests\LstMail.Tests.csproj` |
| Ende-zu-Ende (Mail → Verarbeitung → Ablage → Löschen) | `tools\e2e\run-e2e.ps1` – startet POP3-Testserver und Dienst im Konsolenmodus, prüft Ereignis-IDs |
| Dienst manuell | `$env:LSTMAIL_DATA="C:\temp\lstmail-dev"; .\src\LstMail.Service\bin\Debug\net10.0-windows\win-x64\LstMail.Service.exe` (Konsole, Ereignisse werden ausgegeben) |
| Konfig-Tool ohne Admin | `$env:__COMPAT_LAYER="RunAsInvoker"; $env:LSTMAIL_DATA="C:\temp\lstmail-dev"` dann `LstMail.Config.exe` starten (Speichern/Dienststeuerung brauchen sonst Admin) |
| Bildschirmfotos aller Tabs | zusätzlich `$env:LSTMAIL_SCREENSHOT_DIR="C:\temp\shots"` – das Programm fotografiert alle Registerkarten und beendet sich |
| MSI | `.\build.ps1 -SkipSign`, danach `artifacts\LstMail-Setup-*.msi` auf einer Test-VM installieren |

Mit gesetztem `LSTMAIL_DATA` verwenden Dienst und Konfig-Tool ein eigenes Datenverzeichnis, ändern keine
ACLs und nutzen eine eigene Steuer-Pipe – sie stören also einen installierten Dienst nicht.

Was die Tests **nicht** abdecken: IMAP (nur POP3 im E2E), echtes Drucken auf Papier, Installation/Update
des MSI. Bei Änderungen in diesen Bereichen bitte manuell testen und das im Pull Request erwähnen.

## Regeln, die nicht gebrochen werden dürfen

1. **Kein Doppeldruck, kein Altdruck.** Beim ersten Verbinden werden vorhandene Mails übersprungen
   (Ereignis 1104). Der Status (`state.json`) wird **vor** dem Löschen gespeichert. Mails älter als
   `MaxAlarmAgeMinutes` werden abgelegt, aber nicht gedruckt.
2. **Verarbeitete und verworfene Alarm-Mails werden vom Server gelöscht**; Mails fremder Absender bleiben
   unberührt (außer Option „fremde löschen“). Eine Mail wird nur gelöscht, wenn jede Depesche gespeichert
   wurde (notfalls in der Notablage).
3. **Nur verschlüsselte ZIPs** werden akzeptiert. Mails ohne ZIP, mit unverschlüsseltem ZIP, falschem
   Passwort oder ohne PDF → Fehler im Ereignisprotokoll (3000–3005) und verwerfen.
4. **Drucken vor Ablegen** (Zeitkritik). Ein hängender Netzlaufwerk-Ordner darf den Druck nicht verzögern.
5. **Ereignis-IDs sind eine Schnittstelle** (Anwender richten Benachrichtigungen darauf ein). Bestehende IDs
   nicht umnummerieren. Neue IDs in `Diagnostics/AppLog.cs` anlegen **und** in `docs/Anleitung.md`
   (Abschnitt 9) dokumentieren.
6. **Der Dienst darf beim Start nie abstürzen** – das MSI startet ihn während der Installation; ein Absturz
   bricht das Setup ab. Unkonfiguriert läuft er ruhig weiter (Ereignis 1003).
7. **Keine Geheimnisse und keine echten Alarmdaten ins Repo** (siehe unten).
8. **Abwärtskompatible Konfiguration:** `config.json` älterer Versionen muss weiter geladen werden. Neue
   Einstellungen brauchen sinnvolle Standardwerte. Passwörter nur über `SecretProtector` (DPAPI).

## Technische Fallstricke

- **Gemeinsames Programmverzeichnis:** Dienst und Konfig-Tool werden self-contained in denselben Ordner
  veröffentlicht. Deshalb nutzt `LstMail.Core` `<UseWindowsForms>true</UseWindowsForms>` (gleiche
  Laufzeitdateien). `build.ps1` bricht ab, wenn beide unterschiedliche Versionen gleicher Dateien liefern.
  Keine Pakete wie `System.Drawing.Common` oder `System.Diagnostics.EventLog` einzeln hinzufügen.
- **PDFium ist nicht threadsicher:** Alle Aufrufe unter `PdfiumNative.Sync`.
- **Drucken aus dem Dienst:** `StandardPrintController` verwenden (kein Statusdialog in Session 0). Der Dienst
  läuft als *LocalSystem* und sieht nur Drucker, die für alle Benutzer installiert sind.
- **PowerShell-Skripte** müssen in Windows PowerShell 5.1 **und** PowerShell 7 (CI) laufen:
  `-p:Name=Wert`-Argumente an `dotnet` immer in Anführungszeichen; **keine typografischen
  Anführungszeichen („“)** in Skripten und Workflows – PowerShell wertet sie als String-Ende.
  Skripte möglichst ASCII.
- **WiX bleibt auf v5** (v6+ verlangt eine EULA-/Wartungsgebühren-Zustimmung). `AppDir` wird von
  `build.ps1` übergeben; im MSI sind nur `LstMail.Service.exe` und `LstMail.Config.exe` explizit, der Rest
  kommt per `<Files>`.
- **MailKit bleibt vorerst auf 4.x** (5.x hat API-Änderungen; Umstieg nur mit Test gegen echten IMAP-Server).
- **Konfig-Tool braucht Admin** (Manifest `requireAdministrator`), der Dienst nicht (`asInvoker`).
- **Steuer-Pipe** ist nur für Administratoren/SYSTEM zugänglich – nichts Sensibles darüber zurückgeben.

## Konventionen

- **Sprache:** Oberfläche, Ereignistexte, Anleitung und Commit-Beschreibungen auf **Deutsch** mit echten
  Umlauten in C#-Strings und Markdown. Code-Bezeichner Englisch.
- **Stil:** .NET-Standardstil, Nullable aktiviert, `ConfigureAwait(false)` in `LstMail.Core`.
- **UI:** Kein WinForms-Designer; Layout über `UiBuilder` (TableLayoutPanel/FlowLayoutPanel). Nach
  UI-Änderungen Bildschirmfotos erzeugen und prüfen (siehe oben), ggf. `docs/img/` aktualisieren.
- **Dokumentation mitpflegen:** Verhalten geändert → `docs/Anleitung.md` (und ggf. `README.md`) anpassen.

## Definition of Done (vor jedem Commit/PR)

- [ ] `dotnet build LstMail.slnx` ohne Fehler und ohne neue Warnungen
- [ ] `dotnet test` grün
- [ ] `tools\e2e\run-e2e.ps1` grün (bei Änderungen an Mail, Alarmverarbeitung, Ablage, Dienst)
- [ ] Bei UI-Änderungen: Bildschirmfotos geprüft
- [ ] Neue Einstellungen/Ereignisse in `docs/Anleitung.md` dokumentiert
- [ ] Keine Geheimnisse, keine echten Alarm-Mails/-PDFs, keine persönlichen Daten im Diff
- [ ] Bei Installer-Änderungen: `.\build.ps1 -SkipSign` erzeugt das MSI

## Geheimnisse und Datenschutz

- **Niemals einchecken:** Postfach-/ZIP-Passwörter, `config.json`/`state.json`, Zertifikate (`*.pfx` …),
  Tokens, echte Alarm-Mails (`*.eml`), echte Depeschen (`*.pdf`, `*.zip`) – sie enthalten
  Gesundheitsdaten. `.gitignore` blockiert die gängigen Dateitypen; die CI prüft jeden Push mit
  **gitleaks**.
- Für Tests nur erfundene Daten verwenden (`*.example`-Domains, `TestPdf`, `tools/e2e/MailFactory`).
- Signierschlüssel liegen ausschließlich in GitHub-Secrets (siehe README, „Code-Signierung“).
- Taucht doch ein Geheimnis im Repo auf: sofort beim Anbieter ändern/widerrufen – das Löschen aus der
  Git-Historie allein reicht nicht.

## Release

Version = Git-Tag. `git tag v1.2.3 && git push origin v1.2.3` → Workflow *Release* baut, testet, signiert
(falls eingerichtet) und veröffentlicht `LstMail-Setup-1.2.3.msi`. Versionen: `x.y.z`, z ≤ 65535.
Vorher die CI auf `main` grün sehen.

## Credits

Idee: Moritz Klein · Umsetzung: Opus 5.5 · Lizenz: MIT (siehe [LICENSE](LICENSE)).
Bei Weiterentwicklung die Credits erhalten und eigene Beiträge gern ergänzen.
