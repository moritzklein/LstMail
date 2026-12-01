using System.Diagnostics;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using LstMail.Core;
using LstMail.Core.Alarm;
using LstMail.Core.Configuration;
using LstMail.Core.Diagnostics;
using LstMail.Core.Ipc;
using LstMail.Core.Mail;
using LstMail.Core.Printing;
using MimeKit;
using static LstMail.Config.UiBuilder;

namespace LstMail.Config;

internal sealed class MainForm : Form
{
    private const string Title = "LstMail – Leitstellen-Mail";
    private static readonly int[] ArchiveHours = { 12, 24, 48, 72, 168 };

    private readonly bool _setupMode;
    private readonly ConfigStore _store = new();
    private string _savedSnapshot = "";
    private bool _closeConfirmed;
    private bool _statusBusy;
    private MailProtocol _lastProtocol;
    private MailSecurity _lastSecurity;
    private IReadOnlyList<string> _knownPrinters = Array.Empty<string>();

    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };

    // Postfach
    private readonly ComboBox _protocol = DropDown("IMAP (empfohlen)", "POP3");
    private readonly TextBox _host = new() { PlaceholderText = "z. B. imap.ionos.de" };
    private readonly ComboBox _security = DropDown("SSL/TLS (empfohlen)", "STARTTLS", "Automatisch", "Keine Verschlüsselung (unsicher)");
    private readonly NumericUpDown _port = new() { Minimum = 1, Maximum = 65535, Width = 90 };
    private readonly TextBox _user = new() { PlaceholderText = "meist die vollständige Mail-Adresse" };
    private readonly TextBox _password = new() { UseSystemPasswordChar = true };
    private readonly CheckBox _showPassword = new() { Text = "anzeigen", AutoSize = true };
    private readonly TextBox _folder = new();
    private readonly CheckBox _useIdle = new() { Text = "Push per IMAP IDLE – Alarm-Mails werden sofort erkannt (empfohlen)", AutoSize = true };
    private readonly NumericUpDown _pollInterval = new() { Minimum = 10, Maximum = 3600, Width = 90 };
    private readonly CheckBox _acceptInvalidCerts = new() { Text = "Ungültige/selbstsignierte Serverzertifikate akzeptieren (nur für interne Server)", AutoSize = true };
    private readonly TextBox _mailLog = LogBox(100);
    private readonly ListView _recentMails = new()
    {
        View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false, Height = 150,
    };
    private Button _testMailButton = null!;

    // Alarm-Mails
    private readonly TextBox _senders = new() { Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, Height = 80 };
    private readonly TextBox _zipPassword = new() { UseSystemPasswordChar = true };
    private readonly CheckBox _showZipPassword = new() { Text = "anzeigen", AutoSize = true };
    private readonly NumericUpDown _maxAge = new() { Minimum = 0, Maximum = 10080, Width = 90 };
    private readonly CheckBox _deleteForeign = new() { Text = "Mails von nicht vertrauenswürdigen Absendern vom Server löschen", AutoSize = true };
    private readonly TextBox _zipLog = LogBox(120);

    // Drucker
    private readonly DataGridView _printers = new()
    {
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        AllowUserToResizeRows = false,
        RowHeadersVisible = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        MultiSelect = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        BackgroundColor = SystemColors.Window,
        EditMode = DataGridViewEditMode.EditOnEnter,
        Height = 160,
    };
    private readonly DataGridViewCheckBoxColumn _colEnabled = new() { HeaderText = "Aktiv", FillWeight = 10 };
    private readonly DataGridViewComboBoxColumn _colPrinter = new()
    {
        HeaderText = "Drucker", FillWeight = 70, FlatStyle = FlatStyle.Flat,
        DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton,
    };
    private readonly DataGridViewTextBoxColumn _colCopies = new() { HeaderText = "Anzahl Ausdrucke", FillWeight = 20 };
    private readonly Label _printerSource = Hint("");
    private readonly TextBox _printLog = LogBox(110);

    // Ablage
    private readonly TextBox _alarmFolder = new();
    private readonly CheckBox _archiveEnabled = new() { Text = "Ältere Alarmdepeschen automatisch in das Archiv verschieben", AutoSize = true };
    private readonly ComboBox _archiveAfter = DropDown();
    private readonly TextBox _archiveFolder = new();

    // Optionen
    private readonly CheckBox _preventStandby = new() { Text = "Standby/Energiesparmodus des PCs verhindern (empfohlen)", AutoSize = true };
    private readonly Label _accountInfo = Hint("");

    // Status
    private readonly Label _serviceState = new() { AutoSize = true, Font = new Font(DefaultFont.FontFamily, 11f, FontStyle.Bold), Margin = new Padding(3, 4, 3, 8) };
    private readonly TextBox _statusDetails = LogBox(150);
    private readonly ListView _events = new() { View = View.Details, FullRowSelect = true, MultiSelect = false, HideSelection = false };
    private Button _startButton = null!, _stopButton = null!, _restartButton = null!, _checkNowButton = null!;

    private readonly ToolStripStatusLabel _stripService = new() { Text = "Dienst: ..." };
    private readonly ToolStripStatusLabel _stripMail = new() { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly System.Windows.Forms.Timer _statusTimer = new() { Interval = 3000 };

    public MainForm(bool setupMode)
    {
        _setupMode = setupMode;
        SuspendLayout();
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        Text = Title + " – Konfiguration";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(960, 760);
        MinimumSize = new Size(820, 620);
        LoadIcon();

        BuildLayout();
        ResumeLayout(true);

        Load += OnLoad;
        FormClosing += OnFormClosing;
        _statusTimer.Tick += async (_, _) => await RefreshStatusAsync();
    }

    // ------------------------------------------------------------------ Aufbau

    private void LoadIcon()
    {
        using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("LstMail.Config.lstmail.ico");
        if (stream != null)
            Icon = new Icon(stream);
    }

    private void BuildLayout()
    {
        var header = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Color.FromArgb(198, 40, 40) };
        header.Controls.Add(new Label
        {
            Text = Title,
            ForeColor = Color.White,
            Font = new Font(DefaultFont.FontFamily, 15f, FontStyle.Bold),
            AutoSize = true,
            Location = new Point(14, 6),
        });
        header.Controls.Add(new Label
        {
            Text = $"Alarmdepeschen der Rettungsleitstelle per Mail empfangen, drucken und ablegen  ·  Version {AppPaths.ProductVersion}",
            ForeColor = Color.White,
            AutoSize = true,
            Location = new Point(16, 32),
        });

        var welcome = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = false,
            Height = 46,
            Padding = new Padding(10, 6, 10, 6),
            BackColor = Color.FromArgb(255, 248, 225),
            Text = "Willkommen! Bitte die Einstellungen auf allen Registerkarten ausfüllen und mit „Verbindung testen“ " +
                   "bzw. „Testseite drucken“ prüfen. Mit „Speichern“ wird die Konfiguration übernommen und der Dienst gestartet.",
            Visible = false,
            Name = "welcome",
        };

        _tabs.TabPages.Add(BuildMailboxPage());
        _tabs.TabPages.Add(BuildAlarmPage());
        _tabs.TabPages.Add(BuildPrinterPage());
        _tabs.TabPages.Add(BuildStoragePage());
        _tabs.TabPages.Add(BuildOptionsPage());
        _tabs.TabPages.Add(BuildStatusPage());
        _tabs.SelectedIndexChanged += async (_, _) =>
        {
            if (_tabs.SelectedTab?.Text == "Status & Ereignisse")
                await LoadEventsAsync();
        };

        var saveButton = Button("Speichern und Dienst neu starten", async (_, _) => await SaveAsync());
        saveButton.Font = new Font(saveButton.Font, FontStyle.Bold);
        var closeButton = Button("Schließen", (_, _) => Close());
        var bottom = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(8),
        };
        bottom.Controls.Add(closeButton);
        bottom.Controls.Add(saveButton);
        AcceptButton = null;

        var strip = new StatusStrip();
        strip.Items.Add(_stripService);
        strip.Items.Add(new ToolStripSeparator());
        strip.Items.Add(_stripMail);

        Controls.Add(_tabs);
        Controls.Add(welcome);
        Controls.Add(header);
        Controls.Add(bottom);
        Controls.Add(strip);
    }

    private TabPage BuildMailboxPage()
    {
        var grid = FieldGrid();
        Field(grid, "Protokoll:", _protocol);
        Field(grid, "Mailserver:", _host);
        Field(grid, "Verschlüsselung:", _security);
        Field(grid, "Port:", _port);
        Field(grid, "Benutzername:", _user);
        Field(grid, "Passwort:", Inline(_password, _showPassword));
        Field(grid, "IMAP-Ordner:", _folder);
        Field(grid, "Push:", _useIdle);
        Field(grid, "Abrufintervall (Sek.):", _pollInterval);
        Field(grid, "Zertifikate:", _acceptInvalidCerts);

        _protocol.SelectedIndexChanged += (_, _) => OnProtocolOrSecurityChanged();
        _security.SelectedIndexChanged += (_, _) => OnProtocolOrSecurityChanged();
        _showPassword.CheckedChanged += (_, _) => _password.UseSystemPasswordChar = !_showPassword.Checked;

        _testMailButton = Button("Verbindung testen", async (_, _) => await TestMailAsync());
        var adopt = Button("Markierten Absender als vertrauenswürdig übernehmen", (_, _) => AdoptSender());

        _recentMails.Columns.Add("Eingang", 120);
        _recentMails.Columns.Add("Absender", 260);
        _recentMails.Columns.Add("Betreff", 280);
        _recentMails.Columns.Add("ZIP", 50);
        _recentMails.Columns.Add("Vertrauenswürdig", 110);
        _recentMails.DoubleClick += (_, _) => AdoptSender();

        var results = SideBySide(
            Column((Heading("Testergebnis"), false), (_mailLog, true)),
            38,
            Column((Heading("Letzte Nachrichten im Postfach"), false), (_recentMails, true), (Buttons(adopt), false)));
        results.MinimumSize = new Size(0, 170);

        return Page("Postfach",
            (grid, false),
            (Hint("Hinweis: Microsoft 365 / Exchange Online erlaubt keine Anmeldung per Passwort. Bei Gmail, GMX, web.de u. a. " +
                  "muss IMAP/POP3 im Webmailer aktiviert sein, ggf. ist ein App-Passwort erforderlich."), false),
            (Buttons(_testMailButton), false),
            (results, true));
    }

    private TabPage BuildAlarmPage()
    {
        var grid = FieldGrid();
        Field(grid, "Vertrauenswürdige Absender:", _senders);
        Field(grid, null, Hint("Eine Adresse pro Zeile, z. B. alarm@leitstelle.de – oder @leitstelle.de für alle Absender dieser Domain. " +
                               "Mails anderer Absender werden nicht verarbeitet."));
        Field(grid, "ZIP-Passwort:", Inline(_zipPassword, _showZipPassword));
        Field(grid, "Nicht drucken, wenn älter als:", Row(_maxAge, new Label { Text = "Minuten  (0 = immer drucken)", AutoSize = true, Margin = new Padding(6, 6, 3, 3) }));
        Field(grid, null, Hint("Verhindert, dass nach einem Stromausfall oder Neustart längst vergangene Alarme gedruckt werden. " +
                               "Ältere Alarmdepeschen werden trotzdem abgelegt."));
        Field(grid, "Fremde Absender:", _deleteForeign);
        _showZipPassword.CheckedChanged += (_, _) => _zipPassword.UseSystemPasswordChar = !_showZipPassword.Checked;

        var rules = Hint("Verarbeitung: Erfolgreich verarbeitete Alarm-Mails werden vom Mailserver gelöscht, damit das Postfach nicht vollläuft. " +
                         "Mails ohne ZIP-Anhang, mit nicht passwortgeschütztem ZIP oder falschem Passwort werden als Fehler im " +
                         "Windows-Ereignisprotokoll gemeldet und ebenfalls verworfen (gelöscht).");
        rules.ForeColor = SystemColors.ControlText;

        var test = Button("ZIP- oder Mail-Datei (.eml) prüfen ...", async (_, _) => await TestZipAsync());
        return Page("Alarm-Mails",
            (grid, false),
            (rules, false),
            (Heading("Test mit einer gespeicherten Alarmdepesche"), false),
            (Hint("Prüft eine ZIP-Datei oder eine als .eml gespeicherte Alarm-Mail mit dem oben eingetragenen Passwort " +
                  "und druckt die Depesche auf Wunsch testweise."), false),
            (Buttons(test), false),
            (_zipLog, true));
    }

    private TabPage BuildPrinterPage()
    {
        _printers.Columns.AddRange(_colEnabled, _colPrinter, _colCopies);
        _printers.DataError += (_, e) => e.ThrowException = false;
        _printers.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_printers.IsCurrentCellDirty && _printers.CurrentCell is DataGridViewCheckBoxCell or DataGridViewComboBoxCell)
                _printers.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _printers.CellValidating += (_, e) =>
        {
            if (e.ColumnIndex != _colCopies.Index)
                return;
            var text = e.FormattedValue?.ToString();
            if (!int.TryParse(text, out var copies) || copies < 1 || copies > 99)
            {
                _printers.Rows[e.RowIndex].ErrorText = "Bitte eine Anzahl zwischen 1 und 99 eingeben.";
                e.Cancel = true;
            }
            else
            {
                _printers.Rows[e.RowIndex].ErrorText = "";
            }
        };

        var add = Button("Drucker hinzufügen", (_, _) => AddPrinterRow(true, _knownPrinters.FirstOrDefault() ?? "", 1));
        var remove = Button("Entfernen", (_, _) =>
        {
            if (_printers.CurrentRow != null)
                _printers.Rows.Remove(_printers.CurrentRow);
        });
        var refresh = Button("Druckerliste aktualisieren", async (_, _) => await LoadPrintersAsync());
        var testSelected = Button("Testseite auf markiertem Drucker", async (_, _) => await TestPrintAsync(selectedOnly: true, pdfPath: null));
        var testAll = Button("Testseite auf allen aktiven Druckern", async (_, _) => await TestPrintAsync(selectedOnly: false, pdfPath: null));
        var testPdf = Button("PDF-Datei testweise drucken ...", async (_, _) =>
        {
            using var dialog = new OpenFileDialog { Filter = "PDF-Dateien (*.pdf)|*.pdf", Title = "PDF für Testdruck auswählen" };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                await TestPrintAsync(selectedOnly: false, pdfPath: dialog.FileName);
        });

        return Page("Drucker",
            (Hint("Die Alarmdepesche wird auf allen aktiven Druckern in der jeweils angegebenen Anzahl gedruckt."), false),
            (_printers, true),
            (Buttons(add, remove, refresh), false),
            (_printerSource, false),
            (Heading("Druck-Test"), false),
            (Hint("Der Testdruck wird – wie bei einem echten Alarm – vom LstMail-Dienst ausgeführt. Die Testseite ist deutlich " +
                  "als „TESTDRUCK – KEIN EINSATZ“ gekennzeichnet. Es werden die oben eingestellten (auch noch nicht gespeicherten) Drucker verwendet."), false),
            (Buttons(testSelected, testAll, testPdf), false),
            (_printLog, false));
    }

    private TabPage BuildStoragePage()
    {
        foreach (var hours in ArchiveHours)
            _archiveAfter.Items.Add(new ArchiveOption(hours));

        var grid = FieldGrid();
        Field(grid, "Ablageordner:", Inline(_alarmFolder,
            Button("Durchsuchen ...", (_, _) => BrowseFolder(_alarmFolder, "Ordner für neue Alarmdepeschen wählen")),
            Button("Öffnen", (_, _) => OpenFolder(_alarmFolder.Text))));
        Field(grid, null, Hint("Hier wird jede Alarmdepesche als „Datum_Uhrzeit_Name.pdf“ abgelegt."));
        Field(grid, "Archivierung:", _archiveEnabled);
        Field(grid, "Archivieren nach:", _archiveAfter);
        Field(grid, "Archivordner:", Inline(_archiveFolder,
            Button("Durchsuchen ...", (_, _) => BrowseFolder(_archiveFolder, "Archivordner wählen")),
            Button("Unterordner „Archiv“", (_, _) =>
            {
                if (!string.IsNullOrWhiteSpace(_alarmFolder.Text))
                    _archiveFolder.Text = Path.Combine(_alarmFolder.Text.Trim(), "Archiv");
            })));
        Field(grid, null, Hint("Der Archivordner darf ein Unterordner des Ablageordners sein. Archiviert werden nur PDF-Dateien, " +
                               "die direkt im Ablageordner liegen und älter als die eingestellte Zeit sind."));
        _archiveEnabled.CheckedChanged += (_, _) =>
        {
            _archiveAfter.Enabled = _archiveEnabled.Checked;
            _archiveFolder.Enabled = _archiveEnabled.Checked;
        };

        return Page("Ablage & Archiv", (grid, false), (new Panel(), true));
    }

    private TabPage BuildOptionsPage()
    {
        var grid = FieldGrid();
        Field(grid, "Energie:", _preventStandby);
        Field(grid, null, Hint("Der Dienst meldet Windows, dass das System benötigt wird. Der PC wechselt dann bei Leerlauf nicht " +
                               "in den Standby, sodass Alarm-Mails jederzeit empfangen werden. Der Bildschirm darf weiterhin abschalten. " +
                               "Ein manuelles Herunterfahren oder Zuklappen eines Laptops wird dadurch nicht verhindert. " +
                               "Prüfen mit: powercfg /requests"));
        Field(grid, "Dienstkonto:", _accountInfo);
        Field(grid, "Datenverzeichnis:", new Label { Text = AppPaths.DataDirectory, AutoSize = true, Margin = new Padding(3, 6, 3, 3) });
        Field(grid, "Über LstMail:", new Label
        {
            Text = $"LstMail – Leitstellen-Mail, Version {AppPaths.ProductVersion}\n" +
                   "Idee: Moritz Klein  ·  Umsetzung: Opus 5.5\n" +
                   "Open Source unter der MIT-Lizenz. Ohne Gewähr – LstMail ergänzt die primäre Alarmierung, ersetzt sie aber nicht.",
            AutoSize = true,
            Margin = new Padding(3, 6, 3, 3),
        });
        return Page("Optionen", (grid, false), (new Panel(), true));
    }

    private TabPage BuildStatusPage()
    {
        _startButton = Button("Dienst starten", async (_, _) => await ControlServiceAsync("start"));
        _stopButton = Button("Dienst stoppen", async (_, _) => await ControlServiceAsync("stop"));
        _restartButton = Button("Dienst neu starten", async (_, _) => await ControlServiceAsync("restart"));
        _checkNowButton = Button("Postfach jetzt prüfen", async (_, _) =>
        {
            try
            {
                await ControlClient.SendAsync(new ControlRequest { Command = ControlCommands.CheckNow }, TimeSpan.FromSeconds(5));
            }
            catch (Exception ex)
            {
                ShowWarning("Der Dienst ist nicht erreichbar: " + ex.Message);
            }
        });

        _events.Columns.Add("Zeit", 135);
        _events.Columns.Add("Typ", 85);
        _events.Columns.Add("ID", 50);
        _events.Columns.Add("Meldung", 600);
        _events.DoubleClick += (_, _) =>
        {
            if (_events.SelectedItems.Count == 1 && _events.SelectedItems[0].Tag is EventEntry entry)
            {
                MessageBox.Show(this, entry.Message, $"{entry.Level} {entry.Id} – {entry.Time:dd.MM.yyyy HH:mm:ss}",
                    MessageBoxButtons.OK, entry.Level == "Fehler" ? MessageBoxIcon.Error :
                    entry.Level == "Warnung" ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            }
        };

        var refresh = Button("Ereignisse aktualisieren", async (_, _) => await LoadEventsAsync());
        var viewer = Button("Windows-Ereignisanzeige öffnen", (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo("eventvwr.msc") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                ShowWarning(ex.Message);
            }
        });

        return Page("Status & Ereignisse",
            (_serviceState, false),
            (Buttons(_startButton, _stopButton, _restartButton, _checkNowButton), false),
            (_statusDetails, false),
            (Heading("Letzte Ereignisse (Windows-Ereignisprotokoll „Anwendung“, Quelle „LstMail“)"), false),
            (_events, true),
            (Buttons(refresh, viewer), false));
    }

    // ------------------------------------------------------------------ Laden / Speichern

    private async void OnLoad(object? sender, EventArgs e)
    {
        AppConfig config;
        var firstRun = !_store.Exists;
        try
        {
            config = _store.Load(out var warnings);
            if (warnings.Count > 0)
                ShowWarning(string.Join("\n\n", warnings));
        }
        catch (Exception ex)
        {
            ShowWarning($"Die vorhandene Konfiguration konnte nicht gelesen werden und wird durch Standardwerte ersetzt.\n\n{ex.Message}");
            config = new AppConfig();
            firstRun = true;
        }

        if (_setupMode || firstRun)
            Controls.Find("welcome", false).FirstOrDefault()?.Show();

        if (firstRun && config.Printers.Count == 0)
        {
            var defaultPrinter = PdfPrinter.GetDefaultPrinter();
            if (defaultPrinter != null)
                config.Printers.Add(new PrinterTarget { PrinterName = defaultPrinter, Copies = 1 });
        }

        ApplyToUi(config);
        _savedSnapshot = firstRun ? "" : Snapshot(ReadFromUi());

        var account = ServiceTools.GetServiceAccount();
        _accountInfo.Text = (account ?? "(Dienst nicht installiert)") + "\n" +
                            "Der Dienst druckt mit den Rechten dieses Kontos. Drucker müssen daher für alle Benutzer installiert sein " +
                            "(lokaler Drucker oder Standard-TCP/IP-Port). Freigegebene Netzwerkdrucker (\\\\server\\drucker) sieht " +
                            "das Konto „LocalSystem“ nicht; diese bitte lokal über die IP-Adresse einrichten.";
        _accountInfo.ForeColor = SystemColors.ControlText;

        await LoadPrintersAsync();
        await RefreshStatusAsync();
        _statusTimer.Start();

        // Entwicklerhilfe: Bildschirmfotos aller Registerkarten (fuer Dokumentation)
        var screenshotDir = Environment.GetEnvironmentVariable("LSTMAIL_SCREENSHOT_DIR");
        if (!string.IsNullOrWhiteSpace(screenshotDir))
            await CaptureScreenshotsAsync(screenshotDir);
    }

    private async Task CaptureScreenshotsAsync(string directory)
    {
        Directory.CreateDirectory(directory);
        for (var i = 0; i < _tabs.TabCount; i++)
        {
            _tabs.SelectedIndex = i;
            await Task.Delay(700);
            using var bitmap = new Bitmap(Width, Height);
            DrawToBitmap(bitmap, new Rectangle(0, 0, Width, Height));
            bitmap.Save(Path.Combine(directory, $"{i + 1}-{_tabs.TabPages[i].Text.Split(' ')[0]}.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        _closeConfirmed = true;
        Close();
    }

    private void ApplyToUi(AppConfig c)
    {
        _protocol.SelectedIndex = c.Mailbox.Protocol == MailProtocol.Pop3 ? 1 : 0;
        _security.SelectedIndex = (int)c.Mailbox.Security;
        _lastProtocol = c.Mailbox.Protocol;
        _lastSecurity = c.Mailbox.Security;
        _host.Text = c.Mailbox.Host;
        _port.Value = Math.Clamp(c.Mailbox.Port, 1, 65535);
        _user.Text = c.Mailbox.UserName;
        _password.Text = c.Mailbox.Password;
        _folder.Text = string.IsNullOrWhiteSpace(c.Mailbox.Folder) ? "INBOX" : c.Mailbox.Folder;
        _useIdle.Checked = c.Mailbox.UseIdle;
        _pollInterval.Value = Math.Clamp(c.Mailbox.PollIntervalSeconds, 10, 3600);
        _acceptInvalidCerts.Checked = c.Mailbox.AcceptInvalidCertificates;
        UpdateProtocolDependentControls();

        _senders.Lines = c.Alarm.TrustedSenders.ToArray();
        _zipPassword.Text = c.Alarm.ZipPassword;
        _maxAge.Value = Math.Clamp(c.Alarm.MaxAlarmAgeMinutes, 0, 10080);
        _deleteForeign.Checked = c.Alarm.DeleteForeignMails;

        _printers.Rows.Clear();
        EnsurePrinterItems(c.Printers.Select(p => p.PrinterName));
        foreach (var p in c.Printers)
            AddPrinterRow(p.Enabled, p.PrinterName, p.Copies);

        _alarmFolder.Text = c.Storage.AlarmFolder;
        _archiveEnabled.Checked = c.Storage.ArchiveEnabled;
        var option = _archiveAfter.Items.OfType<ArchiveOption>().FirstOrDefault(o => o.Hours == c.Storage.ArchiveAfterHours);
        if (option == null)
        {
            option = new ArchiveOption(Math.Max(1, c.Storage.ArchiveAfterHours));
            _archiveAfter.Items.Add(option);
        }
        _archiveAfter.SelectedItem = option;
        _archiveFolder.Text = c.Storage.ArchiveFolder;
        _archiveAfter.Enabled = _archiveFolder.Enabled = c.Storage.ArchiveEnabled;

        _preventStandby.Checked = c.General.PreventStandby;
    }

    private AppConfig ReadFromUi()
    {
        _printers.EndEdit();
        var c = new AppConfig();
        c.Mailbox.Protocol = _protocol.SelectedIndex == 1 ? MailProtocol.Pop3 : MailProtocol.Imap;
        c.Mailbox.Host = _host.Text.Trim();
        c.Mailbox.Port = (int)_port.Value;
        c.Mailbox.Security = (MailSecurity)Math.Max(0, _security.SelectedIndex);
        c.Mailbox.UserName = _user.Text.Trim();
        c.Mailbox.Password = _password.Text;
        c.Mailbox.Folder = string.IsNullOrWhiteSpace(_folder.Text) ? "INBOX" : _folder.Text.Trim();
        c.Mailbox.UseIdle = _useIdle.Checked;
        c.Mailbox.PollIntervalSeconds = (int)_pollInterval.Value;
        c.Mailbox.AcceptInvalidCertificates = _acceptInvalidCerts.Checked;

        c.Alarm.TrustedSenders = _senders.Lines.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        c.Alarm.ZipPassword = _zipPassword.Text;
        c.Alarm.MaxAlarmAgeMinutes = (int)_maxAge.Value;
        c.Alarm.DeleteForeignMails = _deleteForeign.Checked;

        c.Printers = ReadPrinterRows(selectedOnly: false, includeDisabled: true);

        c.Storage.AlarmFolder = _alarmFolder.Text.Trim();
        c.Storage.ArchiveEnabled = _archiveEnabled.Checked;
        c.Storage.ArchiveAfterHours = (_archiveAfter.SelectedItem as ArchiveOption)?.Hours ?? 24;
        c.Storage.ArchiveFolder = _archiveFolder.Text.Trim();

        c.General.PreventStandby = _preventStandby.Checked;
        return c;
    }

    private static string Snapshot(AppConfig c) =>
        JsonSerializer.Serialize(new { c, MailPassword = c.Mailbox.Password, ZipPassword = c.Alarm.ZipPassword });

    private bool IsDirty => Snapshot(ReadFromUi()) != _savedSnapshot;

    private async Task<bool> SaveAsync()
    {
        var config = ReadFromUi();
        var problems = config.Validate();
        if (problems.Count > 0)
        {
            var answer = MessageBox.Show(this,
                "Die Konfiguration ist noch unvollständig:\n\n• " + string.Join("\n• ", problems) + "\n\nTrotzdem speichern?",
                Title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes)
                return false;
        }

        if (!string.IsNullOrWhiteSpace(config.Storage.AlarmFolder) && !Directory.Exists(config.Storage.AlarmFolder))
        {
            try
            {
                Directory.CreateDirectory(config.Storage.AlarmFolder);
            }
            catch (Exception ex)
            {
                ShowWarning($"Der Ablageordner konnte nicht angelegt werden: {ex.Message}\nDer Dienst versucht es beim ersten Alarm erneut.");
            }
        }

        try
        {
            var account = ServiceTools.GetServiceAccount();
            ConfigStore.EnsureSecureDirectory(AppPaths.DataDirectory, ServiceTools.IsBuiltinAccount(account) ? null : account);
            _store.Save(config);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Die Konfiguration konnte nicht gespeichert werden:\n\n" + ex.Message, Title,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }

        _savedSnapshot = Snapshot(config);
        new EventLogWriter().Info(EventIds.ConfigurationChanged,
            $"Konfiguration geändert von {Environment.UserDomainName}\\{Environment.UserName} auf {Environment.MachineName}.");

        var status = ServiceTools.GetStatus();
        if (status == null)
        {
            MessageBox.Show(this, "Die Konfiguration wurde gespeichert.\n\nDer Dienst „LstMail“ ist nicht installiert – bitte LstMail neu installieren.",
                Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return true;
        }

        UseWaitCursor = true;
        try
        {
            await Task.Run(() => ServiceTools.Restart(TimeSpan.FromSeconds(45)));
            await Task.Delay(1500);
            await RefreshStatusAsync();
            Controls.Find("welcome", false).FirstOrDefault()?.Hide();
            MessageBox.Show(this, "Die Konfiguration wurde gespeichert und der Dienst neu gestartet.\n\n" +
                                  "Den Verbindungsstatus sehen Sie unten in der Statusleiste und auf der Registerkarte „Status & Ereignisse“.",
                Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Die Konfiguration wurde gespeichert, aber der Dienst konnte nicht neu gestartet werden:\n\n" + ex.Message,
                Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            UseWaitCursor = false;
        }
        return true;
    }

    private async void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_closeConfirmed || e.CloseReason != CloseReason.UserClosing || !IsDirty)
            return;

        var answer = MessageBox.Show(this, "Die Änderungen wurden noch nicht gespeichert. Jetzt speichern?", Title,
            MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
        if (answer == DialogResult.No)
            return;

        e.Cancel = true;
        if (answer == DialogResult.Yes && await SaveAsync())
        {
            _closeConfirmed = true;
            Close();
        }
    }

    // ------------------------------------------------------------------ Postfach

    private void OnProtocolOrSecurityChanged()
    {
        var protocol = _protocol.SelectedIndex == 1 ? MailProtocol.Pop3 : MailProtocol.Imap;
        var security = (MailSecurity)Math.Max(0, _security.SelectedIndex);
        var oldDefault = MailboxSettings.DefaultPort(_lastProtocol, _lastSecurity);
        if ((int)_port.Value == oldDefault || _port.Value == 0)
            _port.Value = MailboxSettings.DefaultPort(protocol, security);
        _lastProtocol = protocol;
        _lastSecurity = security;
        UpdateProtocolDependentControls();
    }

    private void UpdateProtocolDependentControls()
    {
        var imap = _protocol.SelectedIndex != 1;
        _folder.Enabled = imap;
        _useIdle.Enabled = imap;
    }

    private async Task TestMailAsync()
    {
        var config = ReadFromUi();
        if (string.IsNullOrWhiteSpace(config.Mailbox.Host) || string.IsNullOrWhiteSpace(config.Mailbox.UserName))
        {
            ShowWarning("Bitte Mailserver, Benutzername und Passwort eintragen.");
            return;
        }

        _testMailButton.Enabled = false;
        UseWaitCursor = true;
        _mailLog.Text = "Verbindung wird getestet ...";
        _recentMails.Items.Clear();
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var result = await MailConnectionTester.TestAsync(config.Mailbox, config.Alarm.TrustedSenders, cts.Token);
            _mailLog.Text = string.Join(Environment.NewLine, result.Log);
            _mailLog.ForeColor = result.Success ? Color.DarkGreen : Color.DarkRed;
            foreach (var m in result.RecentMessages)
            {
                var item = new ListViewItem(m.Date?.LocalDateTime.ToString("dd.MM.yyyy HH:mm") ?? "")
                {
                    Tag = m,
                };
                item.SubItems.Add(m.FromDisplay);
                item.SubItems.Add(m.Subject);
                item.SubItems.Add(m.HasZip switch { true => "ja", false => "nein", null => "?" });
                item.SubItems.Add(m.Trusted ? "ja" : "nein");
                if (m.Trusted)
                    item.ForeColor = Color.DarkGreen;
                _recentMails.Items.Add(item);
            }
        }
        finally
        {
            UseWaitCursor = false;
            _testMailButton.Enabled = true;
        }
    }

    private void AdoptSender()
    {
        if (_recentMails.SelectedItems.Count != 1 || _recentMails.SelectedItems[0].Tag is not MailPreview preview ||
            string.IsNullOrWhiteSpace(preview.FromAddress))
        {
            ShowWarning("Bitte zuerst eine Nachricht in der Liste markieren.");
            return;
        }

        var existing = _senders.Lines.Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (!existing.Contains(preview.FromAddress, StringComparer.OrdinalIgnoreCase))
        {
            existing.Add(preview.FromAddress);
            _senders.Lines = existing.ToArray();
        }
        MessageBox.Show(this, $"„{preview.FromAddress}“ ist jetzt als vertrauenswürdiger Absender eingetragen (Registerkarte „Alarm-Mails“).",
            Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    // ------------------------------------------------------------------ ZIP-Test

    private async Task TestZipAsync()
    {
        using var dialog = new OpenFileDialog
        {
            Filter = "Alarmdepesche (*.zip;*.eml)|*.zip;*.eml|Alle Dateien (*.*)|*.*",
            Title = "ZIP-Datei oder gespeicherte Alarm-Mail auswählen",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;

        var config = ReadFromUi();
        var log = new StringBuilder();
        List<AlarmDocument> documents;
        try
        {
            if (dialog.FileName.EndsWith(".eml", StringComparison.OrdinalIgnoreCase))
            {
                var message = await MimeMessage.LoadAsync(dialog.FileName);
                var trusted = new SenderFilter(config.Alarm.TrustedSenders).IsTrusted(message.From);
                log.AppendLine($"Mail von {SenderFilter.DescribeAddresses(message.From)} – Betreff: {message.Subject}");
                log.AppendLine(trusted
                    ? "Absender ist als vertrauenswürdig eingetragen."
                    : "ACHTUNG: Absender ist NICHT als vertrauenswürdig eingetragen – der Dienst würde diese Mail ignorieren.");
                documents = AlarmExtractor.Extract(message, config.Alarm.ZipPassword);
            }
            else
            {
                await using var stream = File.OpenRead(dialog.FileName);
                documents = AlarmExtractor.ExtractZip(stream, Path.GetFileName(dialog.FileName), config.Alarm.ZipPassword);
            }
        }
        catch (AlarmRejectedException ex)
        {
            log.AppendLine("FEHLER: " + ex.Message);
            log.AppendLine("Der Dienst würde diese Mail als Fehler protokollieren und verwerfen.");
            _zipLog.ForeColor = Color.DarkRed;
            _zipLog.Text = log.ToString();
            return;
        }
        catch (Exception ex)
        {
            _zipLog.ForeColor = Color.DarkRed;
            _zipLog.Text = log + "FEHLER: " + ex.Message;
            return;
        }

        log.AppendLine($"OK: Passwort korrekt, {documents.Count} Alarmdepesche(n) gefunden:");
        foreach (var doc in documents)
        {
            string pages;
            try
            {
                pages = $"{PdfRasterizer.CountPages(doc.Content)} Seite(n)";
            }
            catch (Exception ex)
            {
                pages = "PDF nicht lesbar: " + ex.Message;
            }
            log.AppendLine($"  • {doc.FileName} ({doc.Content.Length / 1024} KB, {pages})");
        }
        _zipLog.ForeColor = Color.DarkGreen;
        _zipLog.Text = log.ToString();

        var answer = MessageBox.Show(this,
            "Die Alarmdepesche ist in Ordnung.\n\nJetzt testweise auf allen aktiven Druckern (mit der eingestellten Anzahl) drucken?",
            Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes)
            return;

        foreach (var doc in documents)
        {
            Directory.CreateDirectory(AppPaths.TestFolder);
            var path = Path.Combine(AppPaths.TestFolder, $"test-{Guid.NewGuid():N}.pdf");
            await File.WriteAllBytesAsync(path, doc.Content);
            try
            {
                var result = await PrintAsync(ReadPrinterRows(selectedOnly: false, includeDisabled: false), path);
                if (result != null)
                    _zipLog.AppendText(Environment.NewLine + result);
            }
            finally
            {
                TryDelete(path);
            }
        }
    }

    // ------------------------------------------------------------------ Drucker

    private void AddPrinterRow(bool enabled, string printerName, int copies)
    {
        EnsurePrinterItems(new[] { printerName });
        var index = _printers.Rows.Add(new object[] { enabled, printerName, copies.ToString() });
        if (string.IsNullOrEmpty(printerName))
            _printers.Rows[index].Cells[_colPrinter.Index].Value = null;
        _printers.CurrentCell = _printers.Rows[index].Cells[_colPrinter.Index];
    }

    private void EnsurePrinterItems(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            if (!string.IsNullOrWhiteSpace(name) && !_colPrinter.Items.Contains(name))
                _colPrinter.Items.Add(name);
        }
    }

    private List<PrinterTarget> ReadPrinterRows(bool selectedOnly, bool includeDisabled)
    {
        _printers.EndEdit();
        var rows = selectedOnly
            ? (_printers.CurrentRow != null ? new[] { _printers.CurrentRow } : Array.Empty<DataGridViewRow>())
            : _printers.Rows.Cast<DataGridViewRow>().ToArray();
        var list = new List<PrinterTarget>();
        foreach (var row in rows)
        {
            var name = row.Cells[_colPrinter.Index].Value as string;
            if (string.IsNullOrWhiteSpace(name))
                continue;
            var enabled = row.Cells[_colEnabled.Index].Value is true;
            if (!enabled && !includeDisabled && !selectedOnly)
                continue;
            var copies = int.TryParse(row.Cells[_colCopies.Index].Value?.ToString(), out var n) ? Math.Clamp(n, 1, 99) : 1;
            list.Add(new PrinterTarget { Enabled = enabled, PrinterName = name, Copies = copies });
        }
        return list;
    }

    private async Task LoadPrintersAsync()
    {
        List<string>? printers = null;
        string? defaultPrinter = null;
        try
        {
            var response = await ControlClient.SendAsync(new ControlRequest { Command = ControlCommands.Printers }, TimeSpan.FromSeconds(10));
            if (response.Ok && response.Printers != null)
            {
                printers = response.Printers;
                defaultPrinter = response.Message;
            }
        }
        catch
        {
            // Dienst nicht erreichbar
        }

        if (printers != null)
        {
            var account = ServiceTools.GetServiceAccount() ?? "LocalSystem";
            _printerSource.Text = $"Druckerliste aus Sicht des LstMail-Dienstes (Konto: {account}) – genau diese Drucker kann der Dienst verwenden.";
            _printerSource.ForeColor = SystemColors.GrayText;
        }
        else
        {
            printers = PdfPrinter.GetInstalledPrinters().ToList();
            defaultPrinter = PdfPrinter.GetDefaultPrinter();
            _printerSource.Text = "Der Dienst ist nicht erreichbar – angezeigt werden die Drucker Ihres Benutzerkontos. " +
                                  "Der Dienst sieht ggf. nicht alle davon (z. B. keine freigegebenen Netzwerkdrucker).";
            _printerSource.ForeColor = Color.DarkOrange;
        }

        _knownPrinters = defaultPrinter != null
            ? printers.OrderByDescending(p => p == defaultPrinter).ToList()
            : printers;
        EnsurePrinterItems(printers);

        // Konfigurierte, aber nicht (mehr) vorhandene Drucker markieren
        foreach (DataGridViewRow row in _printers.Rows)
        {
            var name = row.Cells[_colPrinter.Index].Value as string;
            row.Cells[_colPrinter.Index].Style.ForeColor = name != null && !printers.Contains(name) ? Color.Red : Color.Empty;
            row.Cells[_colPrinter.Index].ToolTipText = name != null && !printers.Contains(name)
                ? "Dieser Drucker ist für den Dienst nicht sichtbar!"
                : "";
        }
    }

    private async Task TestPrintAsync(bool selectedOnly, string? pdfPath)
    {
        var targets = ReadPrinterRows(selectedOnly, includeDisabled: false);
        if (targets.Count == 0)
        {
            ShowWarning(selectedOnly ? "Bitte zuerst einen Drucker in der Liste markieren." : "Es ist kein aktiver Drucker eingetragen.");
            return;
        }

        string? tempCopy = null;
        try
        {
            if (pdfPath != null)
            {
                // Kopie im Datenverzeichnis, damit der Dienst (SYSTEM) sie sicher lesen kann
                Directory.CreateDirectory(AppPaths.TestFolder);
                tempCopy = Path.Combine(AppPaths.TestFolder, $"test-{Guid.NewGuid():N}.pdf");
                File.Copy(pdfPath, tempCopy);
            }

            var result = await PrintAsync(targets, tempCopy);
            if (result != null)
                _printLog.Text = result;
        }
        catch (Exception ex)
        {
            _printLog.ForeColor = Color.DarkRed;
            _printLog.Text = "FEHLER: " + ex.Message;
        }
        finally
        {
            if (tempCopy != null)
                TryDelete(tempCopy);
        }
    }

    /// <summary>Druckt ueber den Dienst; ist dieser nicht erreichbar, optional lokal.</summary>
    private async Task<string?> PrintAsync(List<PrinterTarget> targets, string? pdfPath)
    {
        _printLog.ForeColor = SystemColors.ControlText;
        _printLog.Text = "Druckauftrag wird an den Dienst übergeben ...";
        UseWaitCursor = true;
        try
        {
            ControlResponse? response = null;
            try
            {
                response = await ControlClient.SendAsync(new ControlRequest
                {
                    Command = ControlCommands.Print,
                    Targets = targets,
                    PdfPath = pdfPath,
                    RequestedBy = $"{Environment.UserDomainName}\\{Environment.UserName}",
                }, TimeSpan.FromMinutes(3));
            }
            catch (Exception ex) when (ex is System.TimeoutException or IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                response = null;
            }

            string text;
            bool ok;
            if (response != null)
            {
                ok = response.Ok;
                text = "Testdruck durch den LstMail-Dienst:" + Environment.NewLine + (response.Message ?? "").Replace("\n", Environment.NewLine);
            }
            else
            {
                var answer = MessageBox.Show(this,
                    "Der LstMail-Dienst ist nicht erreichbar (nicht gestartet?).\n\n" +
                    "Soll der Testdruck stattdessen direkt aus diesem Programm mit Ihrem Benutzerkonto erfolgen?\n" +
                    "Hinweis: Das prüft Drucker und PDF-Darstellung, aber nicht die Druckerrechte des Dienstes.",
                    Title, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (answer != DialogResult.Yes)
                {
                    _printLog.Text = "Testdruck abgebrochen.";
                    return null;
                }

                var pdf = pdfPath != null ? await File.ReadAllBytesAsync(pdfPath) : null;
                var lines = await Task.Run(() =>
                {
                    var printer = new GdiAlarmPrinter();
                    var output = new List<string>();
                    foreach (var target in targets)
                    {
                        var document = pdf ?? TestPdf.Create(target.PrinterName, target.Copies, "Konfigurationsprogramm (lokal)");
                        var (_, error) = printer.Print(document, new[] { target }, "LstMail Testseite")[0];
                        output.Add(error == null
                            ? $"OK      {target.PrinterName} ({target.Copies} Exemplar(e))"
                            : $"FEHLER  {target.PrinterName}: {error.Message}");
                    }
                    return output;
                });
                ok = lines.All(l => l.StartsWith("OK", StringComparison.Ordinal));
                text = "Testdruck direkt aus dem Konfigurationsprogramm:" + Environment.NewLine + string.Join(Environment.NewLine, lines);
            }

            _printLog.ForeColor = ok ? Color.DarkGreen : Color.DarkRed;
            _printLog.Text = text;
            return text;
        }
        finally
        {
            UseWaitCursor = false;
        }
    }

    // ------------------------------------------------------------------ Status

    private async Task RefreshStatusAsync()
    {
        if (_statusBusy)
            return;
        _statusBusy = true;
        try
        {
            var service = await Task.Run(ServiceTools.GetStatus);
            StatusInfo? info = null;
            if (service == ServiceControllerStatus.Running)
            {
                try
                {
                    var response = await ControlClient.SendAsync(new ControlRequest { Command = ControlCommands.Status }, TimeSpan.FromSeconds(4));
                    info = response.Status;
                }
                catch
                {
                    // Dienst startet gerade o. ae.
                }
            }

            var serviceText = ServiceTools.Describe(service);
            _stripService.Text = "Dienst: " + serviceText;
            _stripService.ForeColor = service == ServiceControllerStatus.Running ? Color.DarkGreen : Color.DarkRed;
            _serviceState.Text = "Dienst „LstMail“: " + serviceText;
            _serviceState.ForeColor = _stripService.ForeColor;

            if (info != null)
            {
                _stripMail.Text = "Postfach: " + info.MailState;
                _stripMail.ForeColor = info.MailConnected ? Color.DarkGreen : (info.Configured ? Color.DarkRed : Color.DarkOrange);
                var sb = new StringBuilder();
                sb.AppendLine($"Version:            {info.Version}");
                sb.AppendLine($"Dienstkonto:        {info.ServiceAccount}");
                sb.AppendLine($"Gestartet:          {info.StartedUtc.ToLocalTime():dd.MM.yyyy HH:mm:ss}");
                sb.AppendLine($"Postfach:           {info.MailState}");
                sb.AppendLine($"Letzte Prüfung:     {Format(info.LastMailCheckUtc)}");
                sb.AppendLine($"Letzter Alarm:      {Format(info.LastAlarmUtc)}{(info.LastAlarmFile != null ? "  " + info.LastAlarmFile : "")}");
                sb.AppendLine($"Alarme seit Start:  {info.AlarmsSinceStart}   (verworfen: {info.RejectedSinceStart})");
                sb.Append($"Standby verhindert: {(info.StandbyBlocked ? "ja" : "nein")}");
                _statusDetails.Text = sb.ToString();
            }
            else
            {
                _stripMail.Text = service == ServiceControllerStatus.Running ? "Postfach: Status wird abgefragt ..." : "Postfach: kein Empfang (Dienst läuft nicht)";
                _stripMail.ForeColor = Color.DarkRed;
                _statusDetails.Text = service == null
                    ? "Der Dienst ist nicht installiert."
                    : "Keine Statusinformationen verfügbar.";
            }

            _startButton.Enabled = service is ServiceControllerStatus.Stopped;
            _stopButton.Enabled = service is ServiceControllerStatus.Running;
            _restartButton.Enabled = service is ServiceControllerStatus.Running;
            _checkNowButton.Enabled = info != null;
        }
        finally
        {
            _statusBusy = false;
        }
    }

    private static string Format(DateTime? utc) => utc?.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss") ?? "–";

    private async Task ControlServiceAsync(string action)
    {
        UseWaitCursor = true;
        try
        {
            var timeout = TimeSpan.FromSeconds(45);
            await Task.Run(() =>
            {
                switch (action)
                {
                    case "start": ServiceTools.Start(timeout); break;
                    case "stop": ServiceTools.Stop(timeout); break;
                    default: ServiceTools.Restart(timeout); break;
                }
            });
        }
        catch (Exception ex)
        {
            ShowWarning("Aktion fehlgeschlagen: " + ex.Message);
        }
        finally
        {
            UseWaitCursor = false;
        }
        await Task.Delay(1000);
        await RefreshStatusAsync();
        await LoadEventsAsync();
    }

    private async Task LoadEventsAsync()
    {
        List<EventEntry> entries;
        try
        {
            entries = await Task.Run(() => EventReader.ReadLatest(300));
        }
        catch (Exception ex)
        {
            _events.Items.Clear();
            _events.Items.Add(new ListViewItem(new[] { "", "", "", "Ereignisprotokoll nicht lesbar: " + ex.Message }));
            return;
        }

        _events.BeginUpdate();
        _events.Items.Clear();
        foreach (var entry in entries)
        {
            var firstLine = entry.Message.Split('\n')[0].Trim();
            var item = new ListViewItem(new[] { entry.Time?.ToString("dd.MM.yyyy HH:mm:ss") ?? "", entry.Level, entry.Id.ToString(), firstLine })
            {
                Tag = entry,
                ForeColor = entry.Level switch
                {
                    "Fehler" or "Kritisch" => Color.DarkRed,
                    "Warnung" => Color.DarkOrange,
                    _ => SystemColors.WindowText,
                },
            };
            _events.Items.Add(item);
        }
        _events.EndUpdate();
    }

    // ------------------------------------------------------------------ Hilfen

    private void BrowseFolder(TextBox target, string description)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = description,
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
            SelectedPath = Directory.Exists(target.Text) ? target.Text : "",
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            target.Text = dialog.SelectedPath;
    }

    private void OpenFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowWarning(ex.Message);
        }
    }

    private void ShowWarning(string text) =>
        MessageBox.Show(this, text, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch
        {
            // ignorieren
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _statusTimer.Dispose();
        base.Dispose(disposing);
    }

    private sealed class ArchiveOption
    {
        public ArchiveOption(int hours) => Hours = hours;

        public int Hours { get; }

        public override string ToString() => Hours % 24 == 0 && Hours >= 72 ? $"{Hours / 24} Tagen" : $"{Hours} Stunden";
    }
}
