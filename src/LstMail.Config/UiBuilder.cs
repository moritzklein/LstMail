namespace LstMail.Config;

/// <summary>Hilfsfunktionen fuer das Layout der (im Code aufgebauten) Oberflaeche.</summary>
internal static class UiBuilder
{
    public static TableLayoutPanel FieldGrid()
    {
        var grid = new TableLayoutPanel
        {
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 0, 0, 6),
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return grid;
    }

    public static void Field(TableLayoutPanel grid, string? label, Control control)
    {
        var row = grid.RowCount++;
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        if (label != null)
        {
            grid.Controls.Add(new Label
            {
                Text = label,
                AutoSize = true,
                Anchor = control is TextBox { Multiline: true } ? AnchorStyles.Top | AnchorStyles.Left : AnchorStyles.Left,
                Margin = new Padding(3, 6, 14, 3),
            }, 0, row);
        }

        if (control is TextBox { Multiline: false } or ComboBox or TableLayoutPanel)
            control.Dock = DockStyle.Fill;
        else if (control is TextBox)
            control.Dock = DockStyle.Fill;
        else
            control.Anchor = AnchorStyles.Left;
        grid.Controls.Add(control, 1, row);
    }

    /// <summary>Ein dehnbares Steuerelement mit festen Elementen (z. B. Buttons) rechts daneben.</summary>
    public static TableLayoutPanel Inline(Control stretch, params Control[] fixedControls)
    {
        var panel = new TableLayoutPanel
        {
            ColumnCount = 1 + fixedControls.Length,
            RowCount = 1,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Margin = Padding.Empty,
        };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var _ in fixedControls)
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        stretch.Dock = DockStyle.Fill;
        panel.Controls.Add(stretch, 0, 0);
        for (var i = 0; i < fixedControls.Length; i++)
        {
            fixedControls[i].Anchor = AnchorStyles.Left;
            panel.Controls.Add(fixedControls[i], i + 1, 0);
        }
        return panel;
    }

    public static FlowLayoutPanel Buttons(params Control[] controls)
    {
        var flow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Dock = DockStyle.Top,
            Margin = new Padding(0, 2, 0, 4),
        };
        flow.Controls.AddRange(controls);
        return flow;
    }

    public static TabPage Page(string title, params (Control Control, bool Stretch)[] parts)
    {
        var root = Column(parts);
        root.Padding = new Padding(10);
        var page = new TabPage(title) { UseVisualStyleBackColor = true };
        page.Controls.Add(root);
        return page;
    }

    /// <summary>Senkrechter Stapel; Elemente mit Stretch teilen sich den restlichen Platz.</summary>
    public static TableLayoutPanel Column(params (Control Control, bool Stretch)[] parts)
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            Margin = Padding.Empty,
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var (control, stretch) in parts)
        {
            var row = root.RowCount++;
            root.RowStyles.Add(stretch ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            control.Dock = DockStyle.Fill;
            root.Controls.Add(control, 0, row);
        }
        return root;
    }

    /// <summary>Zwei Bereiche nebeneinander (Breiten in Prozent).</summary>
    public static TableLayoutPanel SideBySide(Control left, float leftPercent, Control right)
    {
        var panel = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, leftPercent));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100 - leftPercent));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        left.Dock = DockStyle.Fill;
        right.Dock = DockStyle.Fill;
        panel.Controls.Add(left, 0, 0);
        panel.Controls.Add(right, 1, 0);
        return panel;
    }

    /// <summary>Steuerelemente in einer Zeile ohne Dehnung.</summary>
    public static FlowLayoutPanel Row(params Control[] controls)
    {
        var flow = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, Margin = Padding.Empty };
        flow.Controls.AddRange(controls);
        return flow;
    }

    public static Label Hint(string text) => new()
    {
        Text = text,
        AutoSize = true,
        MaximumSize = new Size(820, 0),
        ForeColor = SystemColors.GrayText,
        Margin = new Padding(3, 2, 3, 8),
    };

    public static Label Heading(string text) => new()
    {
        Text = text,
        AutoSize = true,
        Font = new Font(SystemFonts.MessageBoxFont ?? Control.DefaultFont, FontStyle.Bold),
        Margin = new Padding(3, 8, 3, 4),
    };

    public static TextBox LogBox(int height = 110) => new()
    {
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Height = height,
        BackColor = SystemColors.Window,
        Font = new Font(FontFamily.GenericMonospace, 9f),
        WordWrap = true,
    };

    public static ComboBox DropDown(params string[] items)
    {
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        combo.Items.AddRange(items);
        return combo;
    }

    public static Button Button(string text, EventHandler onClick)
    {
        var button = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(6, 2, 6, 2) };
        button.Click += onClick;
        return button;
    }
}
