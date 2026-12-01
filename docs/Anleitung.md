# LstMail – Bedienungs- und Installationsanleitung

**LstMail – Leitstellen-Mail** · Version 1.x
*Idee: Moritz Klein · Umsetzung: Opus 5.5 · Open Source (MIT-Lizenz)*

---

## Inhalt

1. [Was macht LstMail?](#1-was-macht-lstmail)
2. [Voraussetzungen](#2-voraussetzungen)
3. [Vorbereitung – Checkliste](#3-vorbereitung--checkliste)
4. [Installation](#4-installation)
5. [Ersteinrichtung](#5-ersteinrichtung)
6. [Funktionstest vor dem Echtbetrieb](#6-funktionstest-vor-dem-echtbetrieb)
7. [Betrieb im Alltag](#7-betrieb-im-alltag)
8. [Konfiguration nachträglich ändern](#8-konfiguration-nachträglich-ändern)
9. [Ereignisprotokoll](#9-ereignisprotokoll)
10. [Fehlerbehebung](#10-fehlerbehebung)
11. [Update und Deinstallation](#11-update-und-deinstallation)
12. [Datenschutz und Sicherheit](#12-datenschutz-und-sicherheit)
13. [Technische Referenz](#13-technische-referenz)
14. [Lizenz und Haftung](#14-lizenz-und-haftung)

---

## 1. Was macht LstMail?

LstMail läuft als **Windows-Dienst** unsichtbar im Hintergrund – auch wenn niemand angemeldet ist – und
wartet auf Alarm-Mails der Rettungsleitstelle. Für jede eingehende Alarm-Mail läuft automatisch ab:

```mermaid
flowchart LR
    A[Alarm-Mail trifft ein] --> B{Absender<br>vertrauenswürdig?}
    B -- nein --> X[ignorieren<br>Warnung im Protokoll]
    B -- ja --> C{ZIP-Anhang,<br>passwortgeschützt,<br>Passwort korrekt,<br>PDF enthalten?}
    C -- nein --> E[Fehler im Protokoll<br>Mail verwerfen]
    C -- ja --> D[PDF auf allen Druckern<br>in eingestellter Anzahl drucken]
    D --> F[PDF im Ablageordner speichern]
    F --> G[Mail vom Server löschen]
```

1. Die Mail wird per **IMAP-Push** sofort erkannt (alternativ regelmäßige Abfrage per IMAP oder POP3).
2. Nur Mails von **vertrauenswürdigen Absendern** werden verarbeitet.
3. Der **passwortgeschützte ZIP-Anhang** wird entpackt.
4. Die enthaltene **Alarmdepesche (PDF)** wird auf allen eingestellten Druckern gedruckt – je Drucker in
   der gewünschten Anzahl.
5. Die Depesche wird im **Ablageordner** gespeichert, z. B. `2026-12-01_14-30-05_Einsatz.pdf`.
6. Die verarbeitete Mail wird **vom Mailserver gelöscht**, damit das Postfach nicht vollläuft.
7. Nach 12, 24, 48 … Stunden werden ältere Depeschen automatisch ins **Archiv** verschoben.

Alle Vorgänge, Warnungen und Fehler werden im **Windows-Ereignisprotokoll** festgehalten.

> ⚠️ **Wichtig:** LstMail ist ein ergänzendes Hilfsmittel. Es ersetzt **nicht** die primäre Alarmierung
> (Meldeempfänger, Sirene, Alarmierungs-App). E-Mail-Zustellung kann durch Störungen verzögert werden
> oder ausfallen.

---

## 2. Voraussetzungen

| Bereich | Anforderung |
|---|---|
| Betriebssystem | Windows 10 oder 11 (64 Bit), Windows Server 2016 oder neuer. .NET muss **nicht** installiert sein. |
| Rechte | Administratorrechte für Installation und Konfiguration. |
| PC | Dauerhaft eingeschaltet, mit Internetverbindung (LAN empfohlen). |
| Postfach | E-Mail-Postfach mit **IMAP** (empfohlen) oder **POP3** und Anmeldung per Passwort. Ein **eigenes Postfach nur für Alarm-Mails** wird dringend empfohlen, da verarbeitete Mails gelöscht werden. |
| Drucker | Auf dem PC **für alle Benutzer** installiert (USB oder Netzwerkdrucker über *Standard-TCP/IP-Port*). Siehe [Abschnitt 10](#drucker-wird-nicht-angezeigt--drucker-nicht-gefunden-3101). |
| Leitstelle | Absenderadresse der Alarm-Mails und das ZIP-Passwort. |

**Nicht unterstützt:** Microsoft 365 / Exchange Online / Outlook.com (keine Anmeldung per Passwort mehr möglich).

### Typische Postfach-Einstellungen

| Anbieter | Server (IMAP) | Port | Verschlüsselung | Hinweis |
|---|---|---|---|---|
| IONOS | `imap.ionos.de` | 993 | SSL/TLS | |
| Strato | `imap.strato.de` | 993 | SSL/TLS | |
| GMX | `imap.gmx.net` | 993 | SSL/TLS | Im Webmailer unter *Einstellungen → POP3/IMAP-Abruf* aktivieren |
| WEB.DE | `imap.web.de` | 993 | SSL/TLS | Im Webmailer unter *Einstellungen → POP3/IMAP-Abruf* aktivieren |
| T-Online | `secureimap.t-online.de` | 993 | SSL/TLS | Eigenes *E-Mail-Passwort* im Kundencenter anlegen |
| Gmail | `imap.gmail.com` | 993 | SSL/TLS | Zwei-Faktor-Anmeldung + **App-Passwort** erforderlich |
| Posteo | `posteo.de` | 993 | SSL/TLS | |
| mailbox.org | `imap.mailbox.org` | 993 | SSL/TLS | |
| Eigener Server | lt. Administrator | 993 / 143 | SSL/TLS / STARTTLS | |

---

## 3. Vorbereitung – Checkliste

Bitte vor der Installation bereitlegen:

- [ ] Zugangsdaten des Alarm-Postfachs (Server, Benutzername, Passwort)
- [ ] Absenderadresse(n), von der/denen die Leitstelle Alarm-Mails verschickt (z. B. `alarmierung@ils-beispiel.de`)
- [ ] ZIP-Passwort der Alarmdepeschen (von der Leitstelle)
- [ ] Drucker sind installiert und drucken eine Windows-Testseite
- [ ] Ordner für die Ablage festgelegt (Standard: `C:\Users\Public\Documents\Alarmdepeschen`)
- [ ] Optional: eine gespeicherte Alarm-Mail (`.eml`) oder ZIP-Datei zum Testen

---

## 4. Installation

1. Die Datei **`LstMail-Setup-x.y.z.msi`** aus dem Bereich *Releases* des GitHub-Repositorys herunterladen.
2. Doppelklick auf die MSI-Datei.
   - Falls Windows „*Der Computer wurde durch Windows geschützt*“ anzeigt: *Weitere Informationen* →
     *Trotzdem ausführen* (nur bei Setups ohne vertrauenswürdige Signatur, siehe README *Code-Signierung*).
3. **Willkommen / Lizenz:** Hinweise lesen, *„Ich akzeptiere die Bedingungen …“* anhaken → *Installieren*.
4. Die **Benutzerkontensteuerung** mit *Ja* bestätigen.
5. Das Setup installiert:
   - das Programm nach `C:\Program Files\LstMail`,
   - den Windows-Dienst **LstMail** (startet automatisch mit Windows, wird bei Fehlern automatisch neu gestartet),
   - den Startmenü-Eintrag **LstMail Konfiguration**,
   - die Ereignisquelle **LstMail** im Windows-Ereignisprotokoll.
6. Im letzten Fenster **„LstMail jetzt konfigurieren“** angehakt lassen → *Fertig stellen*.
   Die Konfiguration öffnet sich (nach einer weiteren Bestätigung der Benutzerkontensteuerung).

> Der Dienst läuft nach der Installation bereits, ruft aber erst nach dem Speichern der Konfiguration Mails ab.

---

## 5. Ersteinrichtung

Das Programm **LstMail Konfiguration** hat sechs Registerkarten. Bei der Ersteinrichtung erscheint oben ein
gelber Hinweis. Unten zeigt die Statusleiste jederzeit den Zustand von Dienst und Postfach.

### 5.1 Postfach

![Registerkarte Postfach](img/postfach.png)

| Feld | Bedeutung |
|---|---|
| Protokoll | **IMAP** (empfohlen) oder POP3. |
| Mailserver | Servername des Anbieters, z. B. `imap.ionos.de`. |
| Verschlüsselung | **SSL/TLS** (Port 993 bzw. 995) empfohlen; STARTTLS (Port 143 bzw. 110) bei manchen eigenen Servern. Der Port wird beim Umschalten automatisch angepasst. |
| Port | Wird automatisch vorbelegt. |
| Benutzername / Passwort | Zugangsdaten des Postfachs (meist die vollständige Mail-Adresse). |
| IMAP-Ordner | Ordner, in dem die Alarm-Mails eingehen – normalerweise `INBOX` (Posteingang). |
| Push | **IMAP IDLE**: Der Server meldet neue Mails sofort. Unbedingt aktiviert lassen. |
| Abrufintervall | Für POP3 oder Server ohne IDLE: Abfrage alle *n* Sekunden (Standard 30). |
| Zertifikate | Nur für interne Mailserver mit selbstsigniertem Zertifikat aktivieren. |

**Verbindung testen** prüft Verbindung und Anmeldung und zeigt:

- links das **Testergebnis** (grün = in Ordnung, rot = Fehler mit Erklärung),
- rechts die **letzten Nachrichten** im Postfach mit Absender, Betreff, ob ein ZIP anhängt und ob der Absender
  bereits als vertrauenswürdig eingetragen ist.

**Tipp:** Eine bereits eingegangene Alarm-Mail der Leitstelle markieren und *„Markierten Absender als
vertrauenswürdig übernehmen“* klicken – damit ist die Absenderadresse garantiert richtig geschrieben.

### 5.2 Alarm-Mails

![Registerkarte Alarm-Mails](img/alarm-mails.png)

| Feld | Bedeutung |
|---|---|
| Vertrauenswürdige Absender | Eine Adresse pro Zeile, z. B. `alarmierung@ils-beispiel.de`. Mit `@ils-beispiel.de` werden **alle** Absender dieser Domain akzeptiert. Mails anderer Absender werden nicht verarbeitet. |
| ZIP-Passwort | Passwort der ZIP-Anhänge (von der Leitstelle). |
| Nicht drucken, wenn älter als | Mails, die beim Abruf älter als diese Zeit sind (z. B. nach Stromausfall oder Wochenende mit ausgeschaltetem PC), werden **abgelegt, aber nicht gedruckt**. Standard 60 Minuten, `0` = immer drucken. |
| Fremde Absender | Wenn aktiviert, werden Mails von nicht vertrauenswürdigen Absendern (z. B. Spam) vom Server gelöscht. Standard: aus (fremde Mails bleiben unberührt). |

**Regeln der Verarbeitung**

| Fall | Ergebnis |
|---|---|
| Gültige Alarm-Mail | Drucken, ablegen, **Mail vom Server löschen** |
| Kein ZIP-Anhang | Fehler 3000 im Ereignisprotokoll, Mail wird verworfen (gelöscht) |
| ZIP **ohne** Passwortschutz | Fehler 3001, Mail wird verworfen |
| ZIP-Passwort falsch | Fehler 3002, Mail wird verworfen |
| ZIP ohne PDF | Fehler 3003, Mail wird verworfen |
| Fremder Absender | Warnung 2100, Mail bleibt im Postfach (oder wird gelöscht, falls eingestellt) |

**Test mit einer gespeicherten Alarmdepesche:** Über *„ZIP- oder Mail-Datei (.eml) prüfen …“* eine
ZIP-Datei oder eine als `.eml` gespeicherte Alarm-Mail auswählen. LstMail prüft Absender, Passwort und
PDF und bietet anschließend einen Testdruck auf allen aktiven Druckern an.
*Eine Mail als .eml speichern:* in Thunderbird *Datei → Speichern unter → Datei*, in vielen Webmailern
*„Original/Quelltext herunterladen“*. (Outlook-Dateien `.msg` werden nicht unterstützt.)

### 5.3 Drucker

![Registerkarte Drucker](img/drucker.png)

- **Drucker hinzufügen** fügt eine Zeile hinzu; in der Spalte *Drucker* den Drucker auswählen.
- **Aktiv**: Nur angehakte Drucker drucken. So lässt sich ein Drucker vorübergehend abschalten, ohne ihn zu löschen.
- **Anzahl Ausdrucke**: 1–99 Exemplare je Drucker, z. B. 3 für die Fahrzeughalle, 1 für das Büro.
- **Druckerliste aktualisieren** liest die Drucker neu ein.

Die Druckerliste wird **aus Sicht des Dienstes** angezeigt – es erscheinen genau die Drucker, die der Dienst
verwenden kann. Ein rot dargestellter Drucker ist für den Dienst nicht (mehr) sichtbar.

**Druck-Test:**

| Schaltfläche | Wirkung |
|---|---|
| Testseite auf markiertem Drucker | Testseite in der eingestellten Anzahl auf dem markierten Drucker (auch wenn er nicht aktiv ist) |
| Testseite auf allen aktiven Druckern | Testseite auf allen aktiven Druckern in der eingestellten Anzahl – wie bei einem echten Alarm |
| PDF-Datei testweise drucken … | Eine beliebige PDF (z. B. alte Alarmdepesche) auf allen aktiven Druckern |

Die Testseite trägt groß die Aufschrift **„TESTDRUCK – KEIN EINSATZ“** sowie Drucker, Datum, Rechner und
Dienstkonto. Der Testdruck wird **vom Dienst** ausgeführt und prüft damit genau den Weg eines echten Alarms.
Das Ergebnis erscheint im Textfeld und im Ereignisprotokoll (ID 6000).

### 5.4 Ablage & Archiv

![Registerkarte Ablage & Archiv](img/ablage.png)

| Feld | Bedeutung |
|---|---|
| Ablageordner | Hier wird jede Alarmdepesche als `JJJJ-MM-TT_hh-mm-ss_Name.pdf` gespeichert. *Öffnen* zeigt den Ordner im Explorer. |
| Archivierung | Ältere Depeschen automatisch verschieben. |
| Archivieren nach | 12, 24, 48, 72 Stunden oder 7 Tage. |
| Archivordner | Ziel der Archivierung. Darf ein Unterordner des Ablageordners sein (Schaltfläche *Unterordner „Archiv“*). |

Archiviert werden nur PDF-Dateien, die **direkt** im Ablageordner liegen. Die Prüfung erfolgt alle 5 Minuten.
Ist eine Datei gerade geöffnet, wird sie beim nächsten Lauf verschoben.

**Hinweis:** Ein Netzlaufwerk als Ablageordner ist möglich, wenn das Computerkonto (Dienst läuft als
*LocalSystem*) Schreibrechte auf der Freigabe hat. Ist der Ordner beim Alarm nicht erreichbar, wird die
Depesche in der **Notablage** `C:\ProgramData\LstMail\Notablage` gespeichert (Warnung 2005) und trotzdem gedruckt.

### 5.5 Optionen

| Option | Bedeutung |
|---|---|
| Standby/Energiesparmodus verhindern | **Empfohlen.** Sobald LstMail konfiguriert ist, teilt der Dienst Windows mit, dass das System benötigt wird; der PC geht bei Leerlauf nicht in den Standby. Der Bildschirm darf weiterhin abschalten. Manuelles Herunterfahren/Zuklappen wird nicht verhindert. Kontrolle in der Eingabeaufforderung: `powercfg /requests` (Eintrag unter *SYSTEM*). |
| Dienstkonto | Zeigt, unter welchem Konto der Dienst läuft (Standard *LocalSystem*). |
| Datenverzeichnis | `C:\ProgramData\LstMail` (Konfiguration, Status, Notablage). |
| Über LstMail | Version, Credits, Lizenz. |

### 5.6 Speichern

**„Speichern und Dienst neu starten“** prüft die Eingaben (fehlende Angaben werden aufgelistet), speichert
die Konfiguration und startet den Dienst neu. In der Statusleiste erscheint nach wenigen Sekunden
*„Postfach: Verbunden – IMAP …, Push (IDLE)“*.

Beim **ersten** Verbinden merkt sich LstMail die vorhandenen Mails und verarbeitet sie **nicht** (Ereignis 1104).
Nur ab jetzt eingehende Alarm-Mails werden gedruckt – alte Alarme im Postfach lösen also keinen Druck aus.

---

## 6. Funktionstest vor dem Echtbetrieb

1. **Postfach:** *Verbindung testen* → grünes Ergebnis.
2. **Drucker:** *Testseite auf allen aktiven Druckern* → alle Drucker liefern die gewünschte Anzahl Testseiten.
3. **Alarm-Mails:** Mit einer gespeicherten Alarm-Mail/ZIP *prüfen* → „Passwort korrekt, 1 Alarmdepesche gefunden“.
4. **Speichern** → Statusleiste zeigt „Verbunden“.
5. **Probealarm:** Mit der Leitstelle eine Test-Alarmierung an das Postfach vereinbaren und prüfen:
   - Ausdruck auf allen Druckern,
   - PDF im Ablageordner,
   - Mail ist aus dem Postfach verschwunden,
   - Registerkarte *Status & Ereignisse*: Ereignisse 2000, 2002, 2001, 2003.
6. **Neustart-Test:** PC neu starten, ohne sich anzumelden ein paar Minuten warten, dann prüfen, ob
   Ereignis 1100 („Mit Postfach verbunden“) protokolliert wurde.

---

## 7. Betrieb im Alltag

Im Normalbetrieb ist **keine Bedienung** nötig. Der Dienst startet mit Windows, auch ohne Anmeldung.

### Registerkarte „Status & Ereignisse“

- **Dienststatus** mit Schaltflächen *starten*, *stoppen*, *neu starten* und **„Postfach jetzt prüfen“**.
- **Statusdetails:** Version, Dienstkonto, Verbindungszustand, letzte Prüfung des Postfachs, letzter Alarm,
  Anzahl Alarme/verworfener Mails seit dem Start, Standby-Verhinderung.
- **Letzte Ereignisse** aus dem Windows-Ereignisprotokoll (Doppelklick zeigt die vollständige Meldung).

### Empfohlene regelmäßige Kontrollen

| Wann | Was |
|---|---|
| Wöchentlich | Statusleiste/Ereignisse auf rote Einträge (Fehler) prüfen |
| Monatlich | Testseite auf allen aktiven Druckern; Papier und Toner prüfen |
| Nach Änderungen bei der Leitstelle | Absenderadresse und ZIP-Passwort prüfen, Probealarm |
| Nach Passwortänderung des Postfachs | Neues Passwort eintragen, *Verbindung testen*, speichern |

### Benachrichtigung bei Störungen (optional)

In der Windows-**Ereignisanzeige** (*Windows-Protokolle → Anwendung*) einen Eintrag der Quelle *LstMail* mit
ID **1101** (Verbindung gestört) rechts anklicken → *Aufgabe an dieses Ereignis anfügen …* – so kann z. B.
ein Skript eine Benachrichtigung auslösen.

---

## 8. Konfiguration nachträglich ändern

1. Startmenü → **LstMail Konfiguration** (Administratorrechte werden abgefragt).
2. Werte ändern, ggf. testen.
3. **Speichern und Dienst neu starten.**

Jede Änderung wird mit Benutzername im Ereignisprotokoll vermerkt (ID 1004). Beim Schließen mit
ungespeicherten Änderungen fragt das Programm nach.

---

## 9. Ereignisprotokoll

Alle Meldungen stehen in der Windows-Ereignisanzeige unter *Windows-Protokolle → Anwendung*, **Quelle „LstMail“**,
und in der Registerkarte *Status & Ereignisse*.

| ID | Typ | Bedeutung |
|---|---|---|
| 1000 / 1001 | Information | Dienst gestartet (mit Konfigurationsübersicht) / beendet |
| 1003 | Warnung | Noch nicht konfiguriert |
| 1004 | Information | Konfiguration geändert (mit Benutzer) |
| 1005 | Warnung/Fehler | Konfiguration nicht lesbar / Passwort nicht entschlüsselbar |
| 1100 | Information | Mit Postfach verbunden |
| 1101 | **Fehler** | Verbindung zum Postfach gestört – **kein Alarm-Empfang**. Wird bei andauernder Störung alle 30 Minuten wiederholt. |
| 1102 | **Fehler** | Anmeldung am Postfach fehlgeschlagen (Passwort?) |
| 1103 | Information | Verbindung wiederhergestellt (mit Dauer der Störung) |
| 1104 | Information | Postfach erstmals verbunden – vorhandene Mails werden nicht verarbeitet |
| 1105 | Warnung | Postfach vom Server neu nummeriert – vorhandene Mails werden nicht erneut verarbeitet |
| 1110 | Warnung | Mail konnte nicht gelöscht werden – wird später erneut versucht |
| 2000 | Information | Alarm-Mail empfangen |
| 2001 | Information | Alarmdepesche abgelegt (mit Dateipfad) |
| 2002 | Information | Alarmdepesche gedruckt (je Drucker mit Anzahl) |
| 2003 | Information | Verarbeitete Alarm-Mail vom Server gelöscht |
| 2004 | Warnung | Alarm zu alt – abgelegt, aber nicht gedruckt |
| 2005 | Warnung | In Notablage gespeichert (Ablageordner nicht erreichbar) |
| 2100 | Warnung | Mail eines nicht vertrauenswürdigen Absenders ignoriert |
| 2101 | Information | Mail eines nicht vertrauenswürdigen Absenders gelöscht |
| 3000 | **Fehler** | Alarm-Mail ohne ZIP-Anhang – verworfen |
| 3001 | **Fehler** | ZIP nicht passwortgeschützt – verworfen |
| 3002 | **Fehler** | ZIP-Passwort falsch – verworfen |
| 3003 | **Fehler** | Keine PDF im ZIP – verworfen |
| 3004 | **Fehler** | ZIP-Datei beschädigt – verworfen |
| 3005 | **Fehler** | Mail/ZIP zu groß – verworfen |
| 3100 | **Fehler** | Druckfehler |
| 3101 | **Fehler** | Drucker nicht gefunden |
| 3102 | Warnung | Kein aktiver Drucker konfiguriert |
| 3200 | **Fehler** | Speichern im Ablageordner fehlgeschlagen |
| 4000 | Information | Depeschen ins Archiv verschoben |
| 4001 | Warnung | Archivierung fehlgeschlagen (wird erneut versucht) |
| 5000 | Information | Standby-Verhinderung aktiv |
| 5002 | **Fehler** | Standby-Verhinderung fehlgeschlagen |
| 6000 | Information/Warnung | Testdruck (mit auslösendem Benutzer und Ergebnis) |
| 9000 / 0 | **Fehler** | Unerwarteter Fehler (ID 0: Fehler der .NET-Laufzeit) |

---

## 10. Fehlerbehebung

### „Verbindung testen“ schlägt fehl

| Meldung | Ursache / Lösung |
|---|---|
| *Anmeldung fehlgeschlagen* | Benutzername/Passwort prüfen. Bei GMX/WEB.DE IMAP-Zugriff im Webmailer freischalten; bei Gmail App-Passwort verwenden; bei T-Online das separate E-Mail-Passwort. |
| *Mailserver wurde nicht gefunden* | Schreibweise des Servers prüfen; Internetverbindung prüfen. |
| *Zeitüberschreitung* / *Verbindung abgelehnt* | Port und Verschlüsselung prüfen (993 = SSL/TLS, 143 = STARTTLS); Firewall/Proxy prüfen. |
| *TLS/SSL-Fehler* | Verschlüsselung passt nicht zum Port, oder interner Server mit eigenem Zertifikat (Option *Zertifikate*). |
| *IMAP-Ordner existiert nicht* | `INBOX` eintragen oder den genauen Ordnernamen. |

### Alarm-Mail kommt an, wird aber nicht verarbeitet

- Ereignis **2100** (fremder Absender): Absenderadresse in *Alarm-Mails* ergänzen. Tipp: In *Postfach*
  *Verbindung testen* und den Absender aus der Liste übernehmen.
- Ereignis **3000–3005**: Mail wurde verworfen – Meldung zeigt den Grund (z. B. falsches ZIP-Passwort).
- Ereignis **2004**: Mail war älter als die eingestellte Grenze → nur abgelegt. Grenze ggf. erhöhen.
- Kein Ereignis: Statusleiste prüfen – ist das Postfach verbunden? *Postfach jetzt prüfen* klicken.
- Mail ging vor der ersten Verbindung ein: wird bewusst nicht verarbeitet (Ereignis 1104).

### Drucker wird nicht angezeigt / „Drucker nicht gefunden“ (3101)

Der Dienst läuft als *LocalSystem* und sieht nur **für alle Benutzer installierte** Drucker:

- **Empfohlen:** Drucker in Windows über *Drucker hinzufügen → manuell → TCP/IP-Adresse* einrichten.
- Alternativ eine Druckerfreigabe für alle Benutzer verbinden (Eingabeaufforderung als Administrator):
  ```
  rundll32 printui.dll,PrintUIEntry /ga /n"\\server\drucker"
  ```
  danach den Dienst *Druckwarteschlange* neu starten.
- Nach Druckertausch/Umbenennung den Drucker in LstMail neu auswählen.

### Es wird gedruckt, aber falsch (abgeschnitten, zu klein)

LstMail passt jede Seite unter Beibehaltung des Seitenverhältnisses in den bedruckbaren Bereich ein und wählt
Hoch-/Querformat automatisch. Papierformat und Schacht werden über die **Standard-Druckeinstellungen** des
Druckers in Windows festgelegt (*Drucker → Druckeinstellungen*, als Administrator *Erweitert → Standardwerte*).

### PC geht trotzdem in den Standby

- Option *Standby verhindern* aktiv? Dienst neu gestartet? Kontrolle: `powercfg /requests`.
- Zuklappen eines Laptops oder der Netzschalter werden nicht verhindert → in den Energieoptionen
  *„Beim Zuklappen: Nichts unternehmen“* einstellen.
- Netzwerkkarte: im Geräte-Manager unter *Energieverwaltung* „Computer kann das Gerät ausschalten“ deaktivieren.

### Dienst startet nicht / Konfiguration öffnet nicht

- *Status & Ereignisse* bzw. Ereignisanzeige auf Fehler prüfen.
- Dienst manuell starten: `services.msc` → *LstMail - Leitstellen-Mail* → *Starten*.
- Setup erneut ausführen (Reparatur) oder neueste Version installieren.

### Passwort nicht entschlüsselbar (1005)

Die Konfiguration stammt von einem anderen PC oder Windows wurde neu installiert. Passwörter sind an den PC
gebunden – bitte Postfach- und ZIP-Passwort neu eingeben und speichern.

---

## 11. Update und Deinstallation

**Update:** Die neue `LstMail-Setup-x.y.z.msi` einfach ausführen. Der Dienst wird kurz angehalten und mit der
neuen Version gestartet. Konfiguration, Status und Ablage bleiben erhalten.

**Deinstallation:** *Einstellungen → Apps → Installierte Apps → LstMail - Leitstellen-Mail → Deinstallieren.*
Dienst, Programm, Startmenü-Eintrag und Ereignisquelle werden entfernt. **Erhalten bleiben** (bei Bedarf
manuell löschen):
- `C:\ProgramData\LstMail` (Konfiguration, Status, Notablage),
- Ablage- und Archivordner mit den Alarmdepeschen.

**Unbeaufsichtigte Installation** (z. B. Softwareverteilung):
```
msiexec /i LstMail-Setup-x.y.z.msi /qn
```
Anschließend die Konfiguration einmalig mit *LstMail Konfiguration* vornehmen.

---

## 12. Datenschutz und Sicherheit

- **Passwörter** (Postfach, ZIP) werden mit der Windows-Datenschutz-API (DPAPI, Maschinenschlüssel) verschlüsselt
  gespeichert und sind nur auf diesem PC verwendbar.
- Der Konfigurationsordner `C:\ProgramData\LstMail` ist nur für *SYSTEM* und *Administratoren* zugänglich.
- Die Konfiguration und die Steuerung des Dienstes erfordern Administratorrechte.
- Es werden nur Mails **vertrauenswürdiger Absender** mit **passwortgeschütztem** ZIP verarbeitet. Das
  ZIP-Passwort ist das eigentliche Echtheitsmerkmal – Absenderadressen können gefälscht werden.
- **Alarmdepeschen enthalten personenbezogene (Gesundheits-)Daten.** Ablage- und Archivordner nur berechtigten
  Personen zugänglich machen; Ausdrucke datenschutzgerecht vernichten; Aufbewahrungsfristen beachten
  (alte Depeschen ggf. regelmäßig aus dem Archiv löschen).
- Die Verbindung zum Mailserver sollte immer verschlüsselt sein (SSL/TLS oder STARTTLS).

---

## 13. Technische Referenz

| Element | Wert |
|---|---|
| Programmverzeichnis | `C:\Program Files\LstMail` |
| Dienst | Name `LstMail`, Anzeigename *LstMail - Leitstellen-Mail*, Starttyp automatisch, Konto *LocalSystem*, Neustart bei Fehler nach 10 s |
| Konfiguration | `C:\ProgramData\LstMail\config.json` (Passwörter DPAPI-verschlüsselt) |
| Status | `C:\ProgramData\LstMail\state.json` (zuletzt verarbeitete Mail, ausstehende Löschungen) |
| Notablage | `C:\ProgramData\LstMail\Notablage` |
| Ereignisprotokoll | *Anwendung*, Quelle `LstMail` |
| Steuerverbindung | Named Pipe `\\.\pipe\LstMail.Control` (nur Administratoren/SYSTEM) |
| Mail | IMAP (IDLE, Erneuerung alle 4 min, TCP-Keepalive 30 s) oder POP3 (UIDL); Wiederverbindung nach 5–60 s |
| ZIP | AES-128/256 und ZipCrypto; max. 50 MB je PDF |
| Druck | PDFium-Rendering mit 300 dpi, Ausgabe über die Windows-Druckwarteschlange, Kopien über den Treiber (falls unterstützt) |
| Archiv | Prüfung alle 5 Minuten, maßgeblich ist das Änderungsdatum der Datei |

---

## 14. Lizenz und Haftung

LstMail ist **Open Source** unter der [MIT-Lizenz](../LICENSE).

**Idee:** Moritz Klein · **Umsetzung:** Opus 5.5

Die Software wird ohne Gewährleistung bereitgestellt. LstMail ergänzt die primäre Alarmierung, ersetzt sie
aber nicht. Der Betreiber ist für regelmäßige Funktionsprüfungen verantwortlich.

Verwendete Komponenten: .NET (MIT), MailKit/MimeKit (MIT), SharpZipLib (MIT), PDFium (BSD-3-Clause/Apache-2.0).
