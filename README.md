# LstMail – Leitstellen-Mail

*Idee: Moritz Klein · Umsetzung: Opus 5.5 · Open Source ([MIT-Lizenz](LICENSE))*

📖 **[Bedienungs- und Installationsanleitung](docs/Anleitung.md)**

LstMail ist ein Windows-Dienst, der im Hintergrund auf Alarm-Mails der Rettungsleitstelle wartet.
Kommt eine Mail von einem vertrauenswürdigen Absender an, wird der angehängte, **passwortgeschützte
ZIP-Anhang** entpackt, die darin enthaltene **Alarmdepesche (PDF)** auf einem oder mehreren Druckern
– je Drucker in individueller Anzahl – ausgedruckt und in einem Ablageordner gespeichert.
Ältere Depeschen werden automatisch archiviert.

![Konfiguration – Postfach](docs/img/postfach.png)

## Funktionen

| Bereich | Umsetzung |
|---|---|
| Mail-Empfang | IMAP mit **Push (IDLE)** – Alarm-Mails werden sofort erkannt; alternativ IMAP-Polling oder POP3. TCP-Keepalive erkennt tote Verbindungen in < 1 Minute, automatischer Wiederaufbau. |
| Absenderprüfung | Nur Mails von konfigurierten Adressen (`alarm@leitstelle.de`) oder Domains (`@leitstelle.de`) werden verarbeitet. |
| ZIP | Passwortgeschützte ZIPs (AES-128/256 und ZipCrypto). Mails **ohne ZIP**, mit **unverschlüsseltem ZIP**, **falschem Passwort** oder **ohne PDF** werden als Fehler ins Ereignisprotokoll geschrieben und verworfen. |
| Druck | PDF-Darstellung mit PDFium, Ausdruck ohne Dialog direkt aus dem Dienst; beliebig viele Drucker mit je eigener Anzahl; Hoch-/Querformat automatisch. |
| Ablage | `Ablageordner\JJJJ-MM-TT_hh-mm-ss_Name.pdf` (atomar geschrieben, damit Anzeigeprogramme nie halbe Dateien sehen). Ist der Ordner nicht erreichbar, wird in eine Notablage gespeichert. |
| Archiv | Depeschen werden nach 12, 24, 48, 72 Stunden oder 7 Tagen ins Archiv verschoben (Archiv darf ein Unterordner sein). |
| Postfach sauber halten | **Erfolgreich verarbeitete und verworfene Alarm-Mails werden vom Mailserver gelöscht.** Mails fremder Absender bleiben unberührt (optional: löschen). |
| Schutz vor Altalarmen | Nach Erstverbindung werden vorhandene Mails nicht verarbeitet; Mails, die älter als X Minuten sind (z. B. nach Stromausfall), werden abgelegt, aber nicht gedruckt. Kein Doppeldruck nach Neustart. |
| Standby | Optional verhindert der Dienst den Standby des PCs (Power-Request, sichtbar mit `powercfg /requests`). |
| Ereignisprotokoll | Ereignisse, Warnungen und Fehler im Windows-Ereignisprotokoll *Anwendung*, Quelle **LstMail** (siehe Tabelle unten). |
| Konfiguration | Programm „LstMail Konfiguration“ (Startmenü) – öffnet sich automatisch am Ende des Setups; jederzeit erneut aufrufbar. Mit **Mail-Verbindungstest**, **Testdruck durch den Dienst**, **Test mit gespeicherter ZIP/.eml**, Dienststatus und Ereignisanzeige. |
| Sicherheit | Passwörter per DPAPI (Maschinenschlüssel) verschlüsselt; Konfigurationsordner nur für SYSTEM/Administratoren; Steuerverbindung (Named Pipe) nur für Administratoren. |

## Installation

1. Unter **Releases** die Datei `LstMail-Setup-x.y.z.msi` herunterladen.
2. Setup ausführen (Administratorrechte erforderlich). Installiert werden
   - der Windows-Dienst **LstMail** (Autostart, Konto *LocalSystem*, automatischer Neustart bei Fehlern),
   - das Programm **LstMail Konfiguration** im Startmenü,
   - die Ereignisquelle **LstMail** im Anwendungsprotokoll.
3. Am Ende des Setups „LstMail jetzt konfigurieren“ angehakt lassen. In der Konfiguration:
   1. **Postfach**: Server, Port, Verschlüsselung, Benutzer, Passwort → *Verbindung testen*. Die letzten
      Mails werden angezeigt; die Absenderadresse der Leitstelle kann direkt übernommen werden.
   2. **Alarm-Mails**: vertrauenswürdige Absender, ZIP-Passwort → optional mit einer gespeicherten
      ZIP- oder .eml-Datei testen.
   3. **Drucker**: Drucker und Anzahl der Ausdrucke → *Testseite drucken* (der Dienst druckt eine als
      „TESTDRUCK – KEIN EINSATZ“ gekennzeichnete Seite).
   4. **Ablage & Archiv**: Ordner und Archivierungsdauer.
   5. **Optionen**: Standby verhindern.
   6. **Speichern und Dienst neu starten**.

Updates: neue MSI einfach installieren – Konfiguration und Status bleiben erhalten
(`%ProgramData%\LstMail`).

![Konfiguration – Drucker](docs/img/drucker.png)

### Voraussetzungen

- Windows 10/11 oder Windows Server 2016+ (64 Bit). .NET muss **nicht** installiert sein (im Setup enthalten).
- Postfach mit IMAP oder POP3 und Passwort-Anmeldung (z. B. IONOS, Strato, GMX, web.de, eigener Server;
  Gmail mit App-Passwort). **Microsoft 365 / Exchange Online** unterstützt keine Passwort-Anmeldung mehr und
  wird derzeit nicht unterstützt.
- Ein **eigenes Postfach** nur für Alarm-Mails wird empfohlen, da verarbeitete Mails gelöscht werden.

### Drucker und Dienstkonto

Der Dienst läuft als *LocalSystem* und sieht nur Drucker, die **für alle Benutzer** installiert sind
(lokal per USB oder über einen *Standard-TCP/IP-Port*). Per Doppelklick verbundene Freigaben
(`\\server\drucker`) sind nur im jeweiligen Benutzerprofil sichtbar. Abhilfe:

- Drucker lokal über die IP-Adresse einrichten (empfohlen), oder
- Freigabe für alle Benutzer verbinden: `rundll32 printui.dll,PrintUIEntry /ga /n"\\server\drucker"` und den
  Druckwarteschlangen-Dienst neu starten.

Die Registerkarte *Drucker* zeigt die Druckerliste **aus Sicht des Dienstes**; der Testdruck läuft ebenfalls
über den Dienst und prüft damit genau den Weg eines echten Alarms.

### Energieoptionen

„Standby verhindern“ blockiert den Leerlauf-Standby. Zusätzlich empfehlenswert: in den Energieoptionen
„Netzwerkkarte darf Computer nicht ausschalten“ bzw. Energiesparen der Netzwerkkarte deaktivieren und
bei Laptops „Zuklappen: Nichts unternehmen“ einstellen.

## Ereignisprotokoll (Quelle „LstMail“)

Alle Ereignis-IDs (1000 Dienst … 3000 verworfene Mails … 6000 Testdruck) sind in der
[Anleitung, Abschnitt 9](docs/Anleitung.md#9-ereignisprotokoll) beschrieben. Die wichtigsten:
**1101** Verbindung zum Postfach gestört, **3000–3005** Alarm-Mail verworfen (kein ZIP, ZIP ohne Passwort,
falsches Passwort, keine PDF), **3100/3101** Druckfehler.

## Code-Signierung (Installation ohne „Unbekannter Herausgeber“)

Damit Windows beim Setup keinen Warnhinweis „Unbekannter Herausgeber“ zeigt, müssen Programmdateien und
MSI mit einem **Code-Signing-Zertifikat einer vertrauenswürdigen Zertifizierungsstelle** signiert sein.
Ein solches Zertifikat lässt sich nicht selbst erzeugen – es muss erworben werden. Die Release-Pipeline
signiert automatisch, sobald eine der beiden Varianten eingerichtet ist:

**A) Azure Artifact Signing** (früher *Trusted Signing*, ca. 10 €/Monat, für Organisationen in der EU verfügbar)
– Repository-Einstellungen → *Secrets and variables → Actions*:

| Art | Name | Wert |
|---|---|---|
| Variable | `AZURE_SIGNING_ENDPOINT` | z. B. `https://weu.codesigning.azure.net/` |
| Variable | `AZURE_SIGNING_ACCOUNT` | Name des Artifact-Signing-Kontos |
| Variable | `AZURE_SIGNING_PROFILE` | Name des Zertifikatprofils |
| Secret | `AZURE_TENANT_ID`, `AZURE_CLIENT_ID`, `AZURE_CLIENT_SECRET` | App-Registrierung mit der Rolle *Artifact Signing Certificate Profile Signer* |

**B) Eigenes Code-Signing-Zertifikat (PFX)** von einer CA (z. B. Certum, Sectigo, DigiCert):

```powershell
gh secret set CODESIGN_PFX_BASE64 --body ([Convert]::ToBase64String([IO.File]::ReadAllBytes("codesign.pfx")))
gh secret set CODESIGN_PFX_PASSWORD
```

Hinweise:
- Seit 2023 werden neue OV/EV-Zertifikate nur noch auf Hardware-Token/HSM ausgegeben; ein exportierbares PFX
  ist dann nicht erhältlich – Variante A ist in der CI deutlich einfacher.
- Die Signatur beseitigt die Meldung „Unbekannter Herausgeber“ in der Benutzerkontensteuerung.
  **SmartScreen** („Der Computer wurde durch Windows geschützt“) bewertet zusätzlich die *Reputation*;
  bei einem neuen Zertifikat kann die Meldung anfangs noch erscheinen, bis genügend Downloads erfolgt sind.
  Wird das MSI per Softwareverteilung/GPO oder von einem Netzlaufwerk installiert, greift SmartScreen nicht.
- Lokal signiert `build.ps1` mit `CODESIGN_PFX_PATH`/`CODESIGN_PFX_PASSWORD` oder `CODESIGN_CERT_THUMBPRINT`.

## Entwicklung

Mitentwickeln – auch mit KI-Unterstützung („Vibe Coding“) – ist ausdrücklich erwünscht. Projektaufbau,
Tests und die Regeln, die nicht gebrochen werden dürfen, stehen in **[AGENTS.md](AGENTS.md)**
(Claude Code liest zusätzlich [CLAUDE.md](CLAUDE.md)).

Voraussetzung: .NET 10 SDK (für den Ende-zu-Ende-Test zusätzlich Python 3).

```powershell
.\build.ps1 -Version 1.0.0          # Tests, Veröffentlichung, MSI → artifacts\LstMail-Setup-1.0.0.msi
dotnet test                         # nur Tests
powershell -ExecutionPolicy Bypass -File tools\e2e\run-e2e.ps1   # Ende-zu-Ende-Test ohne Admin/Postfach
```

Der Dienst lässt sich zum Debuggen auch als Konsolenprogramm starten (`LstMail.Service.exe`); mit der
Umgebungsvariable `LSTMAIL_DATA` wird ein anderes Datenverzeichnis verwendet.

Projektstruktur:

```
src/LstMail.Core      Konfiguration, Mail (IMAP/POP3), ZIP, PDF-Druck (PDFium), Archiv, Standby, Steuer-Pipe
src/LstMail.Service   Windows-Dienst (Worker): Mail-Empfang, Archivierung, Standby, Steuer-Pipe
src/LstMail.Config    Konfigurationsprogramm (WinForms, erfordert Administratorrechte)
tests/LstMail.Tests   Unit-Tests (xUnit)
tools/e2e             Ende-zu-Ende-Test: POP3-Testserver, Test-Mail-Generator
installer/            WiX-v5-Setup (MSI)
```

### Release erstellen

```powershell
git tag v1.0.1
git push origin v1.0.1
```

Der Workflow *Release* baut, testet, signiert (falls eingerichtet) und veröffentlicht das MSI als GitHub-Release.

## Lizenz

LstMail ist Open Source unter der [MIT-Lizenz](LICENSE).
Idee: Moritz Klein · Umsetzung: Opus 5.5.

LstMail ergänzt die primäre Alarmierung (Meldeempfänger, Sirene, App), ersetzt sie aber nicht.
Die Software wird ohne Gewährleistung bereitgestellt.

Verwendete Drittkomponenten: .NET (MIT), MailKit/MimeKit (MIT), SharpZipLib (MIT), PDFium
(BSD-3-Clause/Apache-2.0, Binärdateien von bblanchon/pdfium-binaries), WiX Toolset (MS-RL, nur Build).
