using System.Diagnostics;
using Sql2Pg.Core;

namespace Sql2Pg.App;

internal sealed class MainForm : Form
{
    // Source
    private readonly TextBox _server = Box("localhost"), _sourceDb = Box(), _sourceUser = Box(), _sourcePassword = Box(password: true);
    private readonly TextBox _sourcePort = new() { Width = 90, PlaceholderText = "1433" };
    private readonly CheckBox _windowsAuth = Check("Windows authentication", false), _encrypt = Check("Encrypt", true),
        _trustCertificate = Check("Trust server certificate", false);
    // Target
    private readonly TextBox _host = Box("localhost"), _targetDb = Box(), _targetUser = Box(), _targetPassword = Box(password: true);
    private readonly NumericUpDown _port = new() { Minimum = 1, Maximum = 65535, Value = 5432, Width = 90 };
    private readonly ComboBox _sslMode = Combo("Prefer", "Require", "VerifyCA", "VerifyFull", "Disable");
    // Options
    private readonly ComboBox _existing = Combo("Stop if a table exists", "Truncate and reload", "Drop and recreate");
    private readonly ComboBox _consistency = Combo("Auto", "Snapshot (required)", "Read committed");
    private readonly TextBox _publicSchema = Box("public");
    private readonly NumericUpDown _parallelism = new() { Minimum = 1, Maximum = 16, Value = 1, Width = 90 };
    private readonly CheckBox _lowercase = Check("Lower case names", true), _indexes = Check("Indexes", true),
        _foreignKeys = Check("Foreign keys", true), _defaults = Check("Defaults", true), _checks = Check("Check constraints", true),
        _analyze = Check("ANALYZE", true), _stripNul = Check("Strip NUL characters", false);
    // Tables and progress
    private readonly TextBox _filter = new() { Width = 260, PlaceholderText = "Filter by schema or table name" };
    private readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        BackgroundColor = SystemColors.Window
    };
    private readonly TextBox _log = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false };
    private readonly ProgressBar _progressBar = new() { Width = 260 };
    private readonly Label _elapsed = new() { AutoSize = true, Margin = new Padding(8, 7, 3, 0) };
    private readonly Stopwatch _stopwatch = new();
    private readonly System.Windows.Forms.Timer _clock = new() { Interval = 500 };
    private readonly Button _load = Button("Connect && load tables"), _testTarget = Button("Test target"),
        _testSource = Button("Test source"),
        _preview = Button("Preview SQL (dry run)"), _migrate = Button("Migrate"), _cancel = Button("Cancel"),
        _openOutput = Button("Open output folder");
    private readonly List<Control> _inputs = [];

    private CancellationTokenSource? _running;
    private string? _lastOutput;
    private string _loadedFrom = "";

    public MainForm()
    {
        Text = "SQL2PGmigrator - SQL Server to PostgreSQL";
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(1100, 850);
        MinimumSize = new Size(900, 650);
        StartPosition = FormStartPosition.CenterScreen;

        var connections = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
        connections.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        connections.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        connections.Controls.Add(Group("Source: SQL Server",
            ("Server", _server), ("Port", _sourcePort), ("Database", _sourceDb), ("", _windowsAuth), ("User", _sourceUser),
            ("Password", _sourcePassword), ("", Flow(_encrypt, _trustCertificate)), ("", Flow(_testSource, _load))), 0, 0);
        connections.Controls.Add(Group("Target: PostgreSQL",
            ("Host", _host), ("Port", _port), ("Database", _targetDb), ("User", _targetUser),
            ("Password", _targetPassword), ("SSL mode", _sslMode), ("", _testTarget)), 1, 0);

        var options = Flow(
            Labeled("Existing tables", _existing), Labeled("Consistency", _consistency),
            Labeled("Schema for dbo", _publicSchema), Labeled("Parallel tables", _parallelism),
            _lowercase, _indexes, _foreignKeys, _defaults, _checks, _analyze, _stripNul);
        options.Dock = DockStyle.Top;

        _grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Selected", HeaderText = "", FillWeight = 5 });
        foreach (var (name, header, weight) in new[] { ("Schema", "Schema", 18f), ("Table", "Table", 40f), ("Approx", "Rows (approx.)", 13f), ("Status", "Status", 10f), ("Copied", "Rows copied", 13f) })
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = name, HeaderText = header, FillWeight = weight, ReadOnly = true });
        _grid.CurrentCellDirtyStateChanged += (_, _) => { if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };

        var all = Button("Select all");
        var none = Button("Select none");
        all.Click += (_, _) => SelectVisible(true);
        none.Click += (_, _) => SelectVisible(false);
        _filter.TextChanged += (_, _) => ApplyFilter();
        var tableTools = Flow(_filter, all, none);
        tableTools.Dock = DockStyle.Top;

        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal };
        split.Panel1.Controls.Add(_grid);
        split.Panel1.Controls.Add(tableTools);
        split.Panel2.Controls.Add(_log);

        var actions = Flow(_preview, _migrate, _cancel, _openOutput, _progressBar, _elapsed);
        actions.Dock = DockStyle.Bottom;

        Controls.Add(split);
        Controls.Add(options);
        Controls.Add(connections);
        Controls.Add(actions);
        Controls.Add(Footer()); // Added last so that it docks at the very bottom.

        _inputs.AddRange([connections, options, tableTools, _preview, _migrate]);
        _cancel.Enabled = _openOutput.Enabled = false;
        _clock.Tick += (_, _) => ShowElapsed();
        _windowsAuth.CheckedChanged += (_, _) => _sourceUser.Enabled = _sourcePassword.Enabled = !_windowsAuth.Checked;
        _load.Click += async (_, _) => await GuardAsync(LoadTablesAsync);
        _testSource.Click += async (_, _) => await GuardAsync(TestSourceAsync);
        _testTarget.Click += async (_, _) => await GuardAsync(TestTargetAsync);
        _preview.Click += async (_, _) => await GuardAsync(ct => MigrateAsync(true, ct));
        _migrate.Click += async (_, _) => await GuardAsync(ct => MigrateAsync(false, ct));
        _cancel.Click += (_, _) => { _cancel.Enabled = false; Log("Cancelling..."); _running?.Cancel(); };
        _openOutput.Click += (_, _) => Process.Start(new ProcessStartInfo(_lastOutput!) { UseShellExecute = true });
        Shown += (_, _) => split.SplitterDistance = split.Height * 2 / 3;
        FormClosing += (_, e) =>
        {
            if (_running == null) return;
            e.Cancel = true;
            MessageBox.Show(this, "An operation is running. Press Cancel and wait for it to stop.", Text);
        };
    }

    private static TableLayoutPanel Footer()
    {
        var footer = new TableLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, ColumnCount = 2, BackColor = Color.White };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        using var stream = typeof(MainForm).Assembly.GetManifestResourceStream("logo.png")!;
        var logo = new PictureBox
        {
            // Copied so that the image does not depend on the stream after it is closed.
            Image = new Bitmap(stream), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(147, 44),
            Cursor = Cursors.Hand, AccessibleName = "postgresql.az"
        };
        logo.Click += (_, _) => Process.Start(new ProcessStartInfo("https://postgresql.az") { UseShellExecute = true });

        var copyright = new Label
        {
            Text = "\u00A9 2026 valeh.agayev@gmail.com  |  postgresql.az", AutoSize = true, Anchor = AnchorStyles.Right
        };
        footer.Controls.Add(logo, 0, 0);
        footer.Controls.Add(copyright, 1, 0);
        return footer;
    }

    private SourceSettings Source(bool requireDatabase = true) => new()
    {
        Server = Required(_server, "SQL Server name"),
        Port = _sourcePort.Text.Trim() is not { Length: > 0 } port ? null
            : int.TryParse(port, out var number) ? number : throw new InvalidOperationException("The SQL Server port must be a number."),
        Database = requireDatabase ? Required(_sourceDb, "source database") : _sourceDb.Text.Trim(),
        IntegratedSecurity = _windowsAuth.Checked,
        User = _sourceUser.Text.Trim(),
        Password = _sourcePassword.Text,
        Encrypt = _encrypt.Checked,
        TrustServerCertificate = _trustCertificate.Checked
    };

    private TargetSettings Target() => new()
    {
        Host = Required(_host, "PostgreSQL host"),
        Port = (int)_port.Value,
        Database = Required(_targetDb, "target database"),
        User = Required(_targetUser, "PostgreSQL user"),
        Password = _targetPassword.Text,
        SslMode = _sslMode.Text
    };

    private MigrationOptions Options(bool dryRun) => new()
    {
        ExistingTables = (ExistingTableMode)_existing.SelectedIndex,
        Consistency = (ConsistencyMode)_consistency.SelectedIndex,
        SchemaMap = new(StringComparer.OrdinalIgnoreCase) { ["dbo"] = Required(_publicSchema, "target schema for dbo") },
        Parallelism = (int)_parallelism.Value,
        LowercaseNames = _lowercase.Checked,
        Indexes = _indexes.Checked,
        ForeignKeys = _foreignKeys.Checked,
        Defaults = _defaults.Checked,
        CheckConstraints = _checks.Checked,
        Analyze = _analyze.Checked,
        StripNulCharacters = _stripNul.Checked,
        DryRun = dryRun,
        OutputDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "SQL2PGmigrator")
    };

    private async Task LoadTablesAsync(CancellationToken ct)
    {
        var source = Source();
        _grid.Rows.Clear();
        _loadedFrom = "";
        var tables = await Task.Run(() => SqlServerCatalog.ListTablesAsync(source, ct), ct);
        foreach (var t in tables)
        {
            var row = _grid.Rows[_grid.Rows.Add(false, t.Table.Schema, t.Table.Name, t.ApproximateRows.ToString("N0"), "", "")];
            row.Tag = t.Table;
        }
        _loadedFrom = $"{source.DataSource}|{source.Database}";
        ApplyFilter();
        Log($"{tables.Count} tables found in {source.Database}.");
    }

    /// <summary>The database may be left empty to check only the server and the login.</summary>
    private async Task TestSourceAsync(CancellationToken ct)
    {
        var source = Source(requireDatabase: false);
        var info = await Task.Run(() => SqlServerCatalog.TestConnectionAsync(source, ct), ct);
        var message = $"Source connection OK.\n\nSQL Server {info.Version}\nDatabase: {info.Database}\nLogin: {info.Login}";
        Log(message.Replace("\n\n", " ").Replace("\n", ", "));
        MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task TestTargetAsync(CancellationToken ct)
    {
        await using var cn = new Npgsql.NpgsqlConnection(Target().ToConnectionString());
        await cn.OpenAsync(ct);
        var message = $"Target connection OK, PostgreSQL {cn.PostgreSqlVersion}.";
        Log(message);
        MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private async Task MigrateAsync(bool dryRun, CancellationToken ct)
    {
        var source = Source();
        var target = Target();
        var options = Options(dryRun);
        if (_loadedFrom != $"{source.DataSource}|{source.Database}")
            throw new InvalidOperationException("Load the table list of this source database first.");

        _grid.EndEdit();
        var rows = _grid.Rows.Cast<DataGridViewRow>().Where(r => r.Cells["Selected"].Value is true)
            .ToDictionary(r => (TableRef)r.Tag!);
        if (rows.Count == 0) throw new InvalidOperationException("Select at least one table.");

        if (!dryRun && !Confirm(target, options.ExistingTables, rows.Count)) return;

        foreach (var row in rows.Values) row.Cells["Status"].Value = row.Cells["Copied"].Value = "";
        _progressBar.Maximum = rows.Count;
        _progressBar.Value = 0;

        // Progress<T> marshals the callbacks back to the UI thread.
        var progress = new Progress<MigrationEvent>(e =>
        {
            if (e.Message.Length > 0) Log($"[{e.Severity}] {e.Message}");
            if (e.Table is not { } table || !rows.TryGetValue(table, out var row)) return;
            if (e.Status != null) row.Cells["Status"].Value = e.Status;
            if (e.Rows != null) row.Cells["Copied"].Value = e.Rows.Value.ToString("N0");
            if (e.Status is "Done" or "Failed") _progressBar.Value = Math.Min(_progressBar.Value + 1, _progressBar.Maximum);
        });

        var migrator = new Migrator(source, target, options, progress);
        _stopwatch.Restart();
        ShowElapsed();
        _clock.Start();
        MigrationResult result;
        try
        {
            result = await Task.Run(() => migrator.RunAsync(rows.Keys.ToList(), ct), CancellationToken.None);
        }
        finally
        {
            // The final time stays visible until the next run.
            _stopwatch.Stop();
            _clock.Stop();
            ShowElapsed();
        }
        _lastOutput = result.Directory;
        _openOutput.Enabled = true;
        Log($"Report, scripts and log: {result.Directory}");

        var failed = result.Tables.Count(t => !t.Success);
        var summary = result.Cancelled ? "Migration was cancelled."
            : dryRun ? "Dry run finished. Review schema.sql and report.md."
            : $"{result.Tables.Count - failed} table(s) migrated, {failed} failed, {result.Warnings.Count} warning(s). See report.md.";
        summary += $"\n\nDuration: {result.Duration:hh\\:mm\\:ss}";
        MessageBox.Show(this, summary, Text, MessageBoxButtons.OK,
            result.Success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    /// <summary>Anything that deletes target data requires typing the database name.</summary>
    private bool Confirm(TargetSettings target, ExistingTableMode mode, int count)
    {
        var where = $"{target.Host}:{target.Port}/{target.Database}";
        if (mode == ExistingTableMode.Fail)
            return MessageBox.Show(this, $"Migrate {count} table(s) to {where}?", Text,
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK;

        var action = mode == ExistingTableMode.Truncate ? "TRUNCATE (delete all rows of)" : "DROP and recreate";
        using var dialog = new Form
        {
            Text = "Confirm data deletion", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, AutoScaleMode = AutoScaleMode.Dpi
        };
        var answer = new TextBox { Width = 320 };
        var ok = Button("Delete and migrate");
        var no = Button("Cancel");
        ok.Enabled = false;
        ok.DialogResult = DialogResult.OK;
        no.DialogResult = DialogResult.Cancel;
        answer.TextChanged += (_, _) => ok.Enabled = answer.Text == target.Database;
        var layout = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Padding = new Padding(12), WrapContents = false };
        layout.Controls.Add(new Label
        {
            AutoSize = true, MaximumSize = new Size(480, 0),
            Text = $"This will {action} existing target tables among the {count} selected, on {where}.\n\n" +
                   "The deleted data cannot be restored by this tool. Make sure you have a backup.\n\n" +
                   $"Type the database name ({target.Database}) to continue:"
        });
        layout.Controls.Add(answer);
        layout.Controls.Add(Flow(ok, no));
        dialog.Controls.Add(layout);
        dialog.CancelButton = no;
        return dialog.ShowDialog(this) == DialogResult.OK;
    }

    private async Task GuardAsync(Func<CancellationToken, Task> action)
    {
        if (_running != null) return;
        _running = new CancellationTokenSource();
        foreach (var c in _inputs) c.Enabled = false;
        _cancel.Enabled = true;
        try
        {
            await action(_running.Token);
        }
        catch (Exception e)
        {
            Log($"[Error] {e.Message}");
            if (!_running.IsCancellationRequested)
                MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _running.Dispose();
            _running = null;
            foreach (var c in _inputs) c.Enabled = true;
            _cancel.Enabled = false;
        }
    }

    private void ShowElapsed() => _elapsed.Text = $"Elapsed: {_stopwatch.Elapsed:hh\\:mm\\:ss}";

    private void Log(string message) => _log.AppendText($"{DateTime.Now:HH:mm:ss} {message}{Environment.NewLine}");

    private void ApplyFilter()
    {
        _grid.CurrentCell = null;
        foreach (DataGridViewRow row in _grid.Rows)
            row.Visible = ((TableRef)row.Tag!).ToString().Contains(_filter.Text.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private void SelectVisible(bool selected)
    {
        _grid.EndEdit();
        foreach (DataGridViewRow row in _grid.Rows)
            if (row.Visible) row.Cells["Selected"].Value = selected;
    }

    private static string Required(TextBox box, string what) =>
        box.Text.Trim() is { Length: > 0 } value ? value : throw new InvalidOperationException($"Enter the {what}.");

    private static TextBox Box(string text = "", bool password = false) =>
        new() { Text = text, UseSystemPasswordChar = password, Dock = DockStyle.Fill };

    private static CheckBox Check(string text, bool value) => new() { Text = text, Checked = value, AutoSize = true };

    private static Button Button(string text) => new() { Text = text, AutoSize = true, Padding = new Padding(8, 2, 8, 2) };

    private static ComboBox Combo(params string[] items)
    {
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
        combo.Items.AddRange(items);
        combo.SelectedIndex = 0;
        return combo;
    }

    private static FlowLayoutPanel Flow(params Control[] controls)
    {
        var panel = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0) };
        panel.Controls.AddRange(controls);
        return panel;
    }

    private static FlowLayoutPanel Labeled(string label, Control control) =>
        Flow(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 0, 0) }, control);

    private static GroupBox Group(string title, params (string Label, Control Control)[] rows)
    {
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var i = 0; i < rows.Length; i++)
        {
            layout.Controls.Add(new Label { Text = rows[i].Label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, i);
            layout.Controls.Add(rows[i].Control, 1, i);
        }
        var group = new GroupBox { Text = title, Dock = DockStyle.Fill, AutoSize = true };
        group.Controls.Add(layout);
        return group;
    }
}
