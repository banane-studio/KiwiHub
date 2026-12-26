namespace KiwiHub;

/// <summary>Confirmation des jeux detectes : cases a cocher, ajout de la selection ou ignorance definitive.</summary>
public sealed class ScanResultsDialog : Form
{
    private readonly KiwiListView _list = new();
    private readonly Label _status = new();
    private readonly Label _intro = new();
    private readonly KiwiButton _add = new();
    private readonly List<DetectedGame> _games;

    public List<DetectedGame> SelectedGames { get; private set; } = new();
    public bool IgnoreAll { get; private set; }

    public ScanResultsDialog(List<DetectedGame> games)
    {
        _games = games;
        Text = "Jeux détectés";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(940, 560);
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);
        Icon = Mascot.AppIcon;
        HandleCreated += (_, _) => Theme.DarkTitleBar(Handle);

        _intro.Location = new Point(18, 12);
        _intro.Size = new Size(904, 38);
        _intro.ForeColor = Theme.SoftText;
        _intro.BackColor = Theme.Background;
        _intro.UseMnemonic = false;
        _intro.Text = $"{games.Count} nouveau(x) jeu(x) détecté(s). Coche ceux à ajouter à KiwiHub ; les autres seront ignorés et ne seront plus proposés :";
        Controls.Add(_intro);

        _list.Location = new Point(18, 56);
        _list.Size = new Size(904, 404);
        _list.Checkboxes = true;
        _list.Columns.Add("Jeu", 200);
        _list.Columns.Add("Source", 110);
        _list.Columns.Add("Moteur", 110);
        _list.Columns.Add("Loader", 124);
        _list.Columns.Add("Catalogue", 110);
        _list.Columns.Add("Chemin", 210);
        _list.SelectedIndexChanged += (_, _) => UpdateStatus();
        _list.CheckedChanged += (_, _) => UpdateAdd();
        _list.DoubleClick += (_, _) => ToggleSelected();
        Controls.Add(_list);

        _status.Location = new Point(18, 468);
        _status.Size = new Size(904, 32);
        _status.ForeColor = Theme.Muted;
        _status.BackColor = Theme.Background;
        _status.AutoEllipsis = true;
        _status.UseMnemonic = false;
        Controls.Add(_status);

        var all = new KiwiButton { Text = "Tout cocher / décocher", Location = new Point(18, 508), Size = new Size(190, 36) };
        all.Click += (_, _) => _list.ToggleAllChecked();
        Controls.Add(all);

        var ignore = new KiwiButton { Text = "Tout ignorer", Location = new Point(516, 508), Size = new Size(122, 36) };
        ignore.Click += (_, _) => { IgnoreAll = true; DialogResult = DialogResult.Cancel; };
        Controls.Add(ignore);

        var later = new KiwiButton { Text = "Plus tard", Location = new Point(646, 508), Size = new Size(112, 36), DialogResult = DialogResult.Cancel };
        Controls.Add(later);

        _add.Text = "Ajouter la sélection";
        _add.Location = new Point(766, 508);
        _add.Size = new Size(156, 36);
        _add.Tag = "accent";
        _add.Click += (_, _) => Accept();
        Controls.Add(_add);

        AcceptButton = _add;
        CancelButton = later;

        foreach (var g in games)
        {
            var row = new KiwiRow(g.Name, g.OriginLabel, g.EngineLabel, LoaderShort(g), g.Community.Length > 0 ? g.Community : "—", g.Exe)
            {
                Tag = g,
                Checked = true
            };
            _list.Items.Add(row);
        }
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        UpdateStatus();
        UpdateAdd();
    }

    private static string LoaderShort(DetectedGame g)
    {
        if (g.IsMinecraft) return "Minecraft (mods/)";
        var layout = Loaders.Get(g.SuggestedLoader);
        return layout.Id == Loaders.None.Id ? "—" : layout.DisplayName;
    }

    private void ToggleSelected()
    {
        if (_list.SelectedRow is { } row)
        {
            row.Checked = !row.Checked;
            _list.Invalidate();
            UpdateAdd();
        }
    }

    private void UpdateStatus()
    {
        if (_list.SelectedRow?.Tag is DetectedGame g)
        {
            var detail = $"{g.ModdingStatus}  ·  {g.InstallDir}";
            _status.Text = detail;
            _intro.Text = $"{_games.Count} nouveau(x) jeu(x) détecté(s). Coche ceux à ajouter à KiwiHub ; les autres seront ignorés et ne seront plus proposés :";
        }
        else
        {
            _status.Text = "";
        }
    }

    private void UpdateAdd()
    {
        int n = _list.CheckedRows.Count;
        _add.Text = $"Ajouter la sélection ({n})";
        _add.Enabled = n > 0;
    }

    private void Accept()
    {
        var selected = _list.CheckedRows.Select(r => r.Tag).OfType<DetectedGame>().ToList();
        if (selected.Count == 0) return;
        SelectedGames = selected;
        DialogResult = DialogResult.OK;
    }
}

public sealed class PaletteItem
{
    public string Category { get; set; } = "";
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public string SearchText { get; set; } = "";
    public Action? Run { get; set; }
}

/// <summary>Palette de commandes (Ctrl+K) : jeux, profils, mods du catalogue, actions.</summary>
public sealed class CommandPaletteDialog : Form
{
    private readonly TextBox _search = new();
    private readonly KiwiListView _list = new();
    private readonly Label _status = new();
    private readonly List<PaletteItem> _all;

    public PaletteItem? Selected { get; private set; }

    public CommandPaletteDialog(List<PaletteItem> items)
    {
        _all = items;
        Text = "Palette de commandes";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(640, 480);
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);
        Icon = Mascot.AppIcon;
        HandleCreated += (_, _) => Theme.DarkTitleBar(Handle);

        _search.Location = new Point(16, 14);
        _search.Size = new Size(608, 30);
        _search.BackColor = Theme.Input;
        _search.ForeColor = Theme.Text;
        _search.BorderStyle = BorderStyle.FixedSingle;
        _search.PlaceholderText = "Rechercher un jeu, un profil, un mod, une action…";
        _search.TextChanged += (_, _) => Populate();
        Controls.Add(_search);

        _list.Location = new Point(16, 54);
        _list.Size = new Size(608, 366);
        _list.Columns.Add("Type", 116);
        _list.Columns.Add("Nom", 250);
        _list.Columns.Add("Détail", 220);
        _list.SelectedIndexChanged += (_, _) => UpdateStatus();
        _list.DoubleClick += (_, _) => Accept();
        Controls.Add(_list);

        _status.Location = new Point(16, 428);
        _status.Size = new Size(608, 40);
        _status.ForeColor = Theme.Muted;
        _status.BackColor = Theme.Background;
        _status.UseMnemonic = false;
        _status.AutoEllipsis = true;
        Controls.Add(_status);

        Shown += (_, _) => _search.Focus();
    }

    private static string Fold(string? s)
    {
        var t = (s ?? "").Trim().ToLowerInvariant();
        try { t = t.Normalize(System.Text.NormalizationForm.FormD); } catch { }
        var sb = new System.Text.StringBuilder(t.Length);
        foreach (var ch in t)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            sb.Append(ch);
        }
        return sb.ToString();
    }

    private void Populate()
    {
        var q = Fold(_search.Text);
        var terms = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        IEnumerable<PaletteItem> items = _all;
        foreach (var t in terms)
            items = items.Where(i => i.SearchText.Contains(t, StringComparison.OrdinalIgnoreCase));
        var list = items.Take(400).ToList();

        _list.BeginUpdate();
        try
        {
            _list.Items.Clear();
            foreach (var it in list)
                _list.Items.Add(new KiwiRow(it.Category, it.Title, it.Detail) { Tag = it });
            _list.SelectedIndex = _list.Items.Count > 0 ? 0 : -1;
        }
        finally { _list.EndUpdate(); _list.FillLastColumn(); }
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (_list.Items.Count == 0)
        {
            _status.Text = "Aucun résultat.";
            return;
        }
        var detail = _list.SelectedRow?.Tag is PaletteItem it && it.Detail.Length > 0 ? "  ·  " + it.Detail : "";
        _status.Text = $"{_list.Items.Count} résultat(s){detail}   —   Entrée : ouvrir · Échap : fermer";
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Close(); return true; }
        if (keyData == Keys.Enter) { Accept(); return true; }
        if (keyData == Keys.Down)
        {
            if (_list.Items.Count > 0) _list.SelectedIndex = Math.Min(_list.Items.Count - 1, _list.SelectedIndex + 1);
            return true;
        }
        if (keyData == Keys.Up)
        {
            if (_list.Items.Count > 0) _list.SelectedIndex = Math.Max(0, _list.SelectedIndex - 1);
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void Accept()
    {
        if (_list.SelectedRow?.Tag is PaletteItem it)
        {
            Selected = it;
            DialogResult = DialogResult.OK;
        }
    }
}
