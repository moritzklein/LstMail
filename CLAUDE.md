# CLAUDE.md

Die vollständigen Projektregeln stehen in AGENTS.md (gilt für alle KI-Agenten):

@AGENTS.md

## Zusätzlich für Claude Code

- Zu Beginn einer Aufgabe kurz `AGENTS.md` → „Regeln, die nicht gebrochen werden dürfen“ beachten.
  LstMail ist sicherheitsrelevant (Alarmierung von Einsatzkräften).
- Nach Code-Änderungen selbstständig ausführen und das Ergebnis berichten:
  `dotnet build LstMail.slnx`, `dotnet test tests\LstMail.Tests\LstMail.Tests.csproj` und – bei Änderungen an
  Mail, Alarmverarbeitung, Ablage oder Dienst – `powershell -ExecutionPolicy Bypass -File tools\e2e\run-e2e.ps1`.
- UI-Änderungen mit dem Screenshot-Modus (`LSTMAIL_SCREENSHOT_DIR`, siehe AGENTS.md) prüfen und die Bilder ansehen.
- Nichts installieren, keine Dienste/Drucker/Energieeinstellungen des Rechners ändern und kein MSI
  installieren, ohne dass der Nutzer zugestimmt hat.
- Keine Commits mit Geheimnissen oder echten Alarmdaten; vor dem Commit den Diff daraufhin prüfen.
- Antworten und Texte für Anwender auf Deutsch.
