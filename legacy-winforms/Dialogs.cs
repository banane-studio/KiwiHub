using System.Text;
using System.Text.RegularExpressions;

namespace KiwiHub;

/// <summary>Dialogues sombres : confirmation, message et choix de communaute Thunderstore.</summary>
public static class ConfirmDialog
{
    public static bool Show(IWin32Window? owner, string title, string message, string okText = "Confirmer", bool danger = false)
    {
        using var form = CreateBase(title, 500, 230);
        var pose = new PictureBox
        {
            Image = Mascot.Get(danger ? MascotPose.Grumpy : MascotPose.Thinking),
            SizeMode = PictureBoxSizeMode.Zoom,
            Location = new Point(18, 62),
            Size = new Size(68, 68),
            BackColor = Theme.Background
        };
        var label = new Label
        {
            Text = message,
            Location = new Point(102, 24),
            Size = new Size(376, 122),
            ForeColor = Theme.Text,
            BackColor = Theme.Background,
            UseMnemonic = false
        };
        var ok = new KiwiButton
        {
            Text = okText,
            DialogResult = DialogResult.OK,
            Location = new Point(286, 170),
            Size = new Size(104, 38),
            Tag = "accent"
        };
        var cancel = new KiwiButton
        {
            Text = "Annuler",
            DialogResult = DialogResult.Cancel,
            Location = new Point(398, 170),
            Size = new Size(84, 38)
        };
        form.Controls.Add(pose);
        form.Controls.Add(label);
        form.Controls.Add(ok);
        form.Controls.Add(cancel);
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        return form.ShowDialog(owner) == DialogResult.OK;
    }

    public static void Message(IWin32Window? owner, string title, string message)
    {
        using var form = CreateBase(title, 520, 250);
        var pose = new PictureBox
        {
            Image = Mascot.Get(MascotPose.Grumpy),
            SizeMode = PictureBoxSizeMode.Zoom,
            Location = new Point(18, 70),
            Size = new Size(68, 68),
            BackColor = Theme.Background
        };
        var label = new Label
        {
            Text = message,
            Location = new Point(102, 22),
            Size = new Size(398, 148),
            ForeColor = Theme.Text,
            BackColor = Theme.Background,
            UseMnemonic = false
        };
        var ok = new KiwiButton
        {
            Text = "OK",
            DialogResult = DialogResult.OK,
            Location = new Point(392, 190),
            Size = new Size(110, 38),
            Tag = "accent"
        };
        form.Controls.Add(pose);
        form.Controls.Add(label);
        form.Controls.Add(ok);
        form.AcceptButton = ok;
        form.CancelButton = ok;
        form.ShowDialog(owner);
    }

    private static Form CreateBase(string title, int width, int height)
    {
        var form = new Form
        {
            Text = title,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(width, height),
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            BackColor = Theme.Background,
            ForeColor = Theme.Text,
            Font = new Font("Segoe UI", 9.5f),
            Icon = Mascot.AppIcon
        };
        form.HandleCreated += (_, _) => Theme.DarkTitleBar(form.Handle);
        return form;
    }
}

public sealed class CommunityPickerDialog : Form
{
    private readonly TextBox _search = new();
    private readonly KiwiListView _list = new();
    private readonly Label _status = new();
    private readonly KiwiButton _ok = new();
    private List<CommunityInfo> _all = new();

    public string? SelectedIdentifier { get; private set; }

    public CommunityPickerDialog()
    {
        Text = "Communautés Thunderstore";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(580, 560);
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);
        Icon = Mascot.AppIcon;
        HandleCreated += (_, _) => Theme.DarkTitleBar(Handle);

        _search.Location = new Point(18, 16);
        _search.Size = new Size(360, 30);
        _search.PlaceholderText = "Filtrer par nom ou identifiant…";
        _search.TextChanged += (_, _) => Populate();
        Controls.Add(_search);

        var reload = new KiwiButton { Text = "Actualiser", Location = new Point(454, 15), Size = new Size(108, 32) };
        reload.Click += (_, _) => _ = LoadAsync(true);
        Controls.Add(reload);

        _list.Location = new Point(18, 58);
        _list.Size = new Size(544, 440);
        _list.Columns.Add("Communauté", 260);
        _list.Columns.Add("Identifiant", 260);
        _list.SelectedIndexChanged += (_, _) => UpdateOk();
        _list.DoubleClick += (_, _) => Accept();
        Controls.Add(_list);

        _status.Location = new Point(18, 510);
        _status.Size = new Size(300, 30);
        _status.ForeColor = Theme.Muted;
        _status.BackColor = Theme.Background;
        _status.UseMnemonic = false;
        _status.Text = "Chargement…";
        Controls.Add(_status);

        _ok.Text = "Choisir";
        _ok.Location = new Point(356, 506);
        _ok.Size = new Size(100, 38);
        _ok.Tag = "accent";
        _ok.Enabled = false;
        _ok.Click += (_, _) => Accept();
        Controls.Add(_ok);

        var cancel = new KiwiButton { Text = "Annuler", Location = new Point(464, 506), Size = new Size(98, 38), DialogResult = DialogResult.Cancel };
        Controls.Add(cancel);
        CancelButton = cancel;

        Shown += (_, _) => _ = LoadAsync(false);
    }

    private async Task LoadAsync(bool force)
    {
        _status.Text = "Chargement des communautés Thunderstore…";
        try
        {
            _all = await ThunderstoreSource.GetCommunitiesAsync(force);
            Populate();
        }
        catch (Exception ex)
        {
            AppPaths.Log("Communautes Thunderstore : " + ex.Message);
            _status.Text = "Erreur : " + ex.Message;
        }
    }

    private void Populate()
    {
        var q = _search.Text.Trim();
        IEnumerable<CommunityInfo> items = _all;
        if (q.Length > 0)
            items = items.Where(c => c.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || c.Identifier.Contains(q, StringComparison.OrdinalIgnoreCase));
        var list = items.Take(3000).ToList();

        _list.BeginUpdate();
        try
        {
            _list.Items.Clear();
            foreach (var c in list)
                _list.Items.Add(new KiwiRow(c.Name, c.Identifier) { Tag = c });
            _list.SelectedIndex = _list.Items.Count > 0 ? 0 : -1;
        }
        finally { _list.EndUpdate(); _list.FillLastColumn(); }
        _status.Text = _all.Count == 0 ? "Aucune communauté." : $"{list.Count} / {_all.Count} communauté(s)";
        UpdateOk();
    }

    private void UpdateOk()
    {
        _ok.Enabled = _list.SelectedRow?.Tag is CommunityInfo;
    }

    private void Accept()
    {
        if (_list.SelectedRow?.Tag is CommunityInfo c)
        {
            SelectedIdentifier = c.Identifier;
            DialogResult = DialogResult.OK;
        }
    }
}

public sealed class GameEditDialog : Form
{
    private readonly GameConfig _game;
    private readonly bool _isNew;
    private readonly List<GameConfig> _others;

    private readonly TextBox _nameBox = new();
    private readonly KiwiDropDown _kindCombo = new();
    private readonly KiwiDropDown _loaderCombo = new();
    private readonly TextBox _exeBox = new();
    private readonly Panel _tsPanel = new();
    private readonly Panel _mcPanel = new();
    private readonly TextBox _communityBox = new();
    private readonly Label _communityStatus = new();
    private readonly KiwiButton _checkCommunityBtn = new();
    private readonly KiwiDropDown _mcLoaderCombo = new();
    private readonly TextBox _mcVersionBox = new();
    private readonly KiwiDropDown _mcProjectCombo = new();
    private readonly TextBox _cfGameBox = new();
    private readonly TextBox _cfClassBox = new();
    private readonly TextBox _steamIdBox = new();
    private readonly KiwiDropDown _steamModeCombo = new();
    private readonly TextBox _profileRootBox = new();
    private readonly TextBox _moddedArgsBox = new();
    private readonly TextBox _vanillaArgsBox = new();
    private readonly Label _detectionLabel = new();
    private bool _syncing;

    public GameConfig? Result { get; private set; }

    public GameEditDialog(GameConfig? existing, IEnumerable<GameConfig> others, bool isNew)
    {
        _isNew = isNew;
        _others = others.ToList();
        _game = existing?.Clone() ?? new GameConfig();
        BuildUi();
        LoadFromGame();
    }

    private static Label Lbl(string text, int x, int y, int w = 240, int h = 18, Color? color = null, float size = 9f)
        => new()
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(w, h),
            ForeColor = color ?? Theme.Muted,
            BackColor = Theme.Background,
            Font = new Font("Segoe UI", size),
            UseMnemonic = false
        };

    private static TextBox Box(int x, int y, int w, int h = 30)
        => new()
        {
            Location = new Point(x, y),
            Size = new Size(w, h),
            BackColor = Theme.Input,
            ForeColor = Theme.Text,
            BorderStyle = BorderStyle.FixedSingle
        };

    private void BuildUi()
    {
        Text = _isNew ? "Ajouter un jeu" : "Modifier le jeu";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(760, 634);
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);
        Icon = Mascot.AppIcon;
        HandleCreated += (_, _) => Theme.DarkTitleBar(Handle);

        // Ligne 1 : nom, type, loader
        Controls.Add(Lbl("Nom du jeu", 22, 14, 320));
        _nameBox.SetBounds(22, 36, 300, 30);
        _nameBox.BackColor = Theme.Input; _nameBox.ForeColor = Theme.Text; _nameBox.BorderStyle = BorderStyle.FixedSingle;
        Controls.Add(_nameBox);

        Controls.Add(Lbl("Type", 334, 14, 190));
        _kindCombo.Location = new Point(334, 36);
        _kindCombo.Size = new Size(190, 32);
        _kindCombo.Items.AddRange(new object[] { "Thunderstore (Unity)", "Minecraft (Java)" });
        _kindCombo.SelectedIndexChanged += (_, _) => OnKindChanged();
        Controls.Add(_kindCombo);

        Controls.Add(Lbl("Outil de mods (loader)", 536, 14, 202));
        _loaderCombo.Location = new Point(536, 36);
        _loaderCombo.Size = new Size(202, 32);
        foreach (var l in Loaders.All) _loaderCombo.Items.Add(l);
        _loaderCombo.SelectedIndexChanged += (_, _) => OnLoaderChanged();
        Controls.Add(_loaderCombo);

        // Ligne 2 : executable
        Controls.Add(Lbl("Exécutable du jeu", 22, 82, 590));
        _exeBox.SetBounds(22, 104, 590, 30);
        _exeBox.BackColor = Theme.Input; _exeBox.ForeColor = Theme.Text; _exeBox.BorderStyle = BorderStyle.FixedSingle;
        _exeBox.Leave += (_, _) => UpdateDetection(false);
        Controls.Add(_exeBox);

        var browseExe = new KiwiButton { Text = "Parcourir…", Location = new Point(622, 103), Size = new Size(116, 32) };
        browseExe.Click += (_, _) => BrowseExe();
        Controls.Add(browseExe);

        // Ligne 3 : Thunderstore ou Minecraft
        _tsPanel.Location = new Point(22, 148);
        _tsPanel.Size = new Size(716, 62);
        _tsPanel.BackColor = Theme.Background;
        _tsPanel.Controls.Add(Lbl("Catalogue Thunderstore (nom du jeu)", 0, 0, 300));
        _communityBox.SetBounds(0, 22, 300, 30);
        _communityBox.BackColor = Theme.Input; _communityBox.ForeColor = Theme.Text; _communityBox.BorderStyle = BorderStyle.FixedSingle;
        _tsPanel.Controls.Add(_communityBox);
        var chooseCommunity = new KiwiButton { Text = "Choisir…", Location = new Point(310, 21), Size = new Size(110, 32) };
        chooseCommunity.Click += (_, _) => ChooseCommunity();
        _tsPanel.Controls.Add(chooseCommunity);
        _checkCommunityBtn.Text = "Vérifier";
        _checkCommunityBtn.Location = new Point(430, 21);
        _checkCommunityBtn.Size = new Size(110, 32);
        _checkCommunityBtn.Click += (_, _) => CheckCommunity();
        _tsPanel.Controls.Add(_checkCommunityBtn);
        _communityStatus.Location = new Point(548, 27);
        _communityStatus.Size = new Size(168, 22);
        _communityStatus.ForeColor = Theme.Muted;
        _communityStatus.BackColor = Theme.Background;
        _communityStatus.AutoEllipsis = true;
        _communityStatus.UseMnemonic = false;
        _tsPanel.Controls.Add(_communityStatus);
        Controls.Add(_tsPanel);

        _mcPanel.Location = new Point(22, 148);
        _mcPanel.Size = new Size(716, 62);
        _mcPanel.BackColor = Theme.Background;
        _mcPanel.Visible = false;
        _mcPanel.Controls.Add(Lbl("Loader Minecraft", 0, 0, 140));
        _mcPanel.Controls.Add(Lbl("Version MC", 150, 0, 110));
        _mcPanel.Controls.Add(Lbl("Projet Modrinth", 270, 0, 140));
        _mcPanel.Controls.Add(Lbl("CF gameId", 420, 0, 80));
        _mcPanel.Controls.Add(Lbl("CF classId", 520, 0, 80));
        _mcLoaderCombo.Location = new Point(0, 22);
        _mcLoaderCombo.Size = new Size(140, 32);
        _mcLoaderCombo.Items.AddRange(new object[] { "Fabric", "Forge", "NeoForge", "Quilt" });
        _mcPanel.Controls.Add(_mcLoaderCombo);
        _mcVersionBox.SetBounds(150, 22, 110, 30);
        _mcVersionBox.BackColor = Theme.Input; _mcVersionBox.ForeColor = Theme.Text; _mcVersionBox.BorderStyle = BorderStyle.FixedSingle;
        _mcPanel.Controls.Add(_mcVersionBox);
        _mcProjectCombo.Location = new Point(270, 22);
        _mcProjectCombo.Size = new Size(140, 32);
        _mcProjectCombo.Items.AddRange(new object[] { "mod", "modpack", "resourcepack", "shader", "datapack" });
        _mcPanel.Controls.Add(_mcProjectCombo);
        _cfGameBox.SetBounds(420, 22, 80, 30);
        _cfGameBox.BackColor = Theme.Input; _cfGameBox.ForeColor = Theme.Text; _cfGameBox.BorderStyle = BorderStyle.FixedSingle;
        _mcPanel.Controls.Add(_cfGameBox);
        _cfClassBox.SetBounds(520, 22, 80, 30);
        _cfClassBox.BackColor = Theme.Input; _cfClassBox.ForeColor = Theme.Text; _cfClassBox.BorderStyle = BorderStyle.FixedSingle;
        _mcPanel.Controls.Add(_cfClassBox);
        Controls.Add(_mcPanel);

        // Ligne 4 : Steam
        Controls.Add(Lbl("Identifiant Steam (optionnel)", 22, 222, 170));
        _steamIdBox.SetBounds(22, 244, 110, 30);
        _steamIdBox.BackColor = Theme.Input; _steamIdBox.ForeColor = Theme.Text; _steamIdBox.BorderStyle = BorderStyle.FixedSingle;
        Controls.Add(_steamIdBox);
        Controls.Add(Lbl("Steam", 160, 222, 268));
        _steamModeCombo.Location = new Point(160, 244);
        _steamModeCombo.Size = new Size(268, 32);
        _steamModeCombo.Items.AddRange(new object[] { "Auto (détection automatique)", "Toujours démarrer Steam", "Jamais" });
        Controls.Add(_steamModeCombo);

        // Ligne 5 : dossier des profils
        Controls.Add(Lbl("Dossier des profils (vide = %APPDATA%\\KiwiHub\\profiles\\<jeu>)", 22, 294, 590));
        _profileRootBox.SetBounds(22, 316, 590, 30);
        _profileRootBox.BackColor = Theme.Input; _profileRootBox.ForeColor = Theme.Text; _profileRootBox.BorderStyle = BorderStyle.FixedSingle;
        Controls.Add(_profileRootBox);
        var browseRoot = new KiwiButton { Text = "Parcourir…", Location = new Point(622, 315), Size = new Size(116, 32) };
        browseRoot.Click += (_, _) => BrowseProfileRoot();
        Controls.Add(browseRoot);

        // Ligne 6 : arguments
        Controls.Add(Lbl("Options avancées — lancement avec mods ({profile} = dossier du profil)", 22, 360, 716));
        _moddedArgsBox.SetBounds(22, 382, 716, 30);
        _moddedArgsBox.BackColor = Theme.Input; _moddedArgsBox.ForeColor = Theme.Text; _moddedArgsBox.BorderStyle = BorderStyle.FixedSingle;
        Controls.Add(_moddedArgsBox);

        Controls.Add(Lbl("Options avancées — lancement sans mods", 22, 426, 716));
        _vanillaArgsBox.SetBounds(22, 448, 716, 30);
        _vanillaArgsBox.BackColor = Theme.Input; _vanillaArgsBox.ForeColor = Theme.Text; _vanillaArgsBox.BorderStyle = BorderStyle.FixedSingle;
        Controls.Add(_vanillaArgsBox);

        _detectionLabel.Location = new Point(22, 494);
        _detectionLabel.Size = new Size(716, 56);
        _detectionLabel.ForeColor = Theme.Muted;
        _detectionLabel.BackColor = Theme.Background;
        _detectionLabel.UseMnemonic = false;
        Controls.Add(_detectionLabel);

        var detect = new KiwiButton { Text = "Détecter", Location = new Point(22, 574), Size = new Size(150, 40) };
        detect.Click += (_, _) => UpdateDetection(true);
        Controls.Add(detect);

        var save = new KiwiButton { Text = "Enregistrer", Location = new Point(486, 574), Size = new Size(120, 40), Tag = "accent" };
        save.Click += (_, _) => OnSave();
        Controls.Add(save);

        var cancel = new KiwiButton { Text = "Annuler", Location = new Point(618, 574), Size = new Size(120, 40), DialogResult = DialogResult.Cancel };
        Controls.Add(cancel);
        AcceptButton = save;
        CancelButton = cancel;
    }

    private void LoadFromGame()
    {
        _nameBox.Text = _game.Name;
        _syncing = true;
        _kindCombo.SelectedIndex = _game.IsMinecraft ? 1 : 0;
        var layout = Loaders.For(_game);
        for (int i = 0; i < _loaderCombo.Items.Count; i++)
            if (ReferenceEquals(_loaderCombo.Items[i], layout)) { _loaderCombo.SelectedIndex = i; break; }
        if (_loaderCombo.SelectedIndex < 0) _loaderCombo.SelectedIndex = 0;
        _syncing = false;
        OnKindChanged();

        _exeBox.Text = _game.Exe;
        _communityBox.Text = _game.Community;
        _mcLoaderCombo.SelectedItem = string.IsNullOrWhiteSpace(_game.MinecraftLoader) ? "Fabric" : _game.MinecraftLoader;
        if (_mcLoaderCombo.SelectedIndex < 0) _mcLoaderCombo.SelectedIndex = 0;
        _mcVersionBox.Text = _game.MinecraftVersion;
        _mcProjectCombo.SelectedItem = string.IsNullOrWhiteSpace(_game.ModrinthProjectType) ? "mod" : _game.ModrinthProjectType;
        if (_mcProjectCombo.SelectedIndex < 0) _mcProjectCombo.SelectedIndex = 0;
        _cfGameBox.Text = (_game.CurseForgeGameId ?? 432).ToString();
        _cfClassBox.Text = (_game.CurseForgeClassId ?? 6).ToString();

        _steamIdBox.Text = _game.SteamAppId?.ToString() ?? "";
        _steamModeCombo.SelectedIndex = (int)_game.SteamMode;
        _profileRootBox.Text = _game.ProfileRoot ?? "";
        _moddedArgsBox.Text = _game.LaunchModdedArgs;
        _vanillaArgsBox.Text = _game.LaunchVanillaArgs;
        if (_isNew)
        {
            if (_moddedArgsBox.Text.Trim().Length == 0) _moddedArgsBox.Text = layout.DefaultModdedArgs;
            if (_vanillaArgsBox.Text.Trim().Length == 0) _vanillaArgsBox.Text = layout.DefaultVanillaArgs;
        }
        UpdateDetection(false);
    }

    private void OnKindChanged()
    {
        if (_syncing) return;
        _syncing = true;
        bool mc = _kindCombo.SelectedIndex == 1;
        if (mc)
        {
            for (int i = 0; i < _loaderCombo.Items.Count; i++)
                if (ReferenceEquals(_loaderCombo.Items[i], Loaders.MinecraftMods)) { _loaderCombo.SelectedIndex = i; break; }
            _loaderCombo.Enabled = false;
        }
        else
        {
            _loaderCombo.Enabled = true;
            if (ReferenceEquals(_loaderCombo.SelectedItem, Loaders.MinecraftMods)) _loaderCombo.SelectedIndex = 0;
        }
        _tsPanel.Visible = !mc;
        _mcPanel.Visible = mc;
        _syncing = false;
    }

    private void OnLoaderChanged()
    {
        if (_syncing) return;
        if (_loaderCombo.SelectedItem is not LoaderLayout layout) return;
        _syncing = true;
        if (layout.IsMinecraft && _kindCombo.SelectedIndex != 1)
        {
            _kindCombo.SelectedIndex = 1;
            _syncing = false;
            OnKindChanged();
            _syncing = true;
        }
        else if (!layout.IsMinecraft && _kindCombo.SelectedIndex == 1)
        {
            _kindCombo.SelectedIndex = 0;
            _syncing = false;
            OnKindChanged();
            _syncing = true;
        }
        _syncing = false;
        if (_isNew)
        {
            _moddedArgsBox.Text = layout.DefaultModdedArgs;
            _vanillaArgsBox.Text = layout.DefaultVanillaArgs;
        }
    }

    private void BrowseExe()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Choisir l'exécutable du jeu",
            Filter = "Exécutable (*.exe)|*.exe",
            FileName = File.Exists(_exeBox.Text.Trim()) ? _exeBox.Text.Trim() : ""
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _exeBox.Text = dialog.FileName;
        if (_nameBox.Text.Trim().Length == 0)
            _nameBox.Text = Path.GetFileNameWithoutExtension(dialog.FileName);
        UpdateDetection(_isNew);
    }

    private void BrowseProfileRoot()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Dossier contenant les profils",
            SelectedPath = Directory.Exists(_profileRootBox.Text.Trim()) ? _profileRootBox.Text.Trim() : ""
        };
        if (dialog.ShowDialog(this) == DialogResult.OK) _profileRootBox.Text = dialog.SelectedPath;
    }

    private void ChooseCommunity()
    {
        using var picker = new CommunityPickerDialog();
        if (picker.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(picker.SelectedIdentifier))
        {
            _communityBox.Text = picker.SelectedIdentifier!;
            _communityStatus.Text = "";
        }
    }

    private async void CheckCommunity()
    {
        var slug = _communityBox.Text.Trim().ToLowerInvariant();
        if (slug.Length == 0) { _communityStatus.Text = "Nom vide."; _communityStatus.ForeColor = Theme.Danger; return; }
        _checkCommunityBtn.Enabled = false;
        _communityStatus.Text = "Vérification…";
        _communityStatus.ForeColor = Theme.Muted;
        try
        {
            var (ok, count, message, suggested) = await ThunderstoreSource.ValidateCommunityAsync(slug);
            _communityStatus.Text = ok ? $"{count} paquets" : "Introuvable";
            _communityStatus.ForeColor = ok ? Theme.Success : Theme.Danger;
            AppPaths.Log("Validation communaute " + slug + " : " + message);
            if (ok && suggested != null && _isNew && _loaderCombo.SelectedItem is LoaderLayout current && current.Id != suggested)
            {
                var layout = Loaders.Get(suggested);
                for (int i = 0; i < _loaderCombo.Items.Count; i++)
                    if (ReferenceEquals(_loaderCombo.Items[i], layout)) { _loaderCombo.SelectedIndex = i; break; }
                _communityStatus.Text = $"{count} paquets · {layout.DisplayName}";
            }
        }
        catch (Exception ex)
        {
            _communityStatus.Text = "Erreur réseau";
            _communityStatus.ForeColor = Theme.Danger;
            AppPaths.Log("Validation communaute : " + ex.Message);
        }
        finally { _checkCommunityBtn.Enabled = true; }
    }

    private void UpdateDetection(bool apply)
    {
        var exe = _exeBox.Text.Trim();
        if (exe.Length == 0)
        {
            _detectionLabel.Text = "Choisis l'exécutable du jeu pour lancer la détection.";
            return;
        }
        if (!File.Exists(exe))
        {
            _detectionLabel.Text = "Exécutable introuvable : " + exe;
            return;
        }
        var det = GameDetector.DetectFromExe(exe);
        var loader = Loaders.Get(det.SuggestedLoader);
        var parts = new List<string>();
        if (det.Unity.IsUnity) parts.Add($"Unity {(det.Unity.Version.Length > 0 ? det.Unity.Version : "?")} · {det.Unity.Backend}");
        else parts.Add("Jeu non Unity détecté");
        parts.Add("outil conseillé : " + loader.DisplayName);
        parts.Add(det.HasSteamApi ? "steam_api présent" : "pas de steam_api");
        if (det.SteamAppId is int sid) parts.Add("appid " + sid);
        _detectionLabel.Text = "Détection : " + string.Join(" · ", parts);

        if (!apply) return;
        _syncing = true;
        _kindCombo.SelectedIndex = loader.IsMinecraft ? 1 : 0;
        for (int i = 0; i < _loaderCombo.Items.Count; i++)
            if (ReferenceEquals(_loaderCombo.Items[i], loader)) { _loaderCombo.SelectedIndex = i; break; }
        _syncing = false;
        OnKindChanged();
        _steamModeCombo.SelectedIndex = (int)det.SuggestedSteamMode;
        if (det.SteamAppId is int appId) _steamIdBox.Text = appId.ToString();
        if (_isNew || _moddedArgsBox.Text.Trim().Length == 0) _moddedArgsBox.Text = loader.DefaultModdedArgs;
        if (_isNew || _vanillaArgsBox.Text.Trim().Length == 0) _vanillaArgsBox.Text = loader.DefaultVanillaArgs;
    }

    private void OnSave()
    {
        var name = _nameBox.Text.Trim();
        if (name.Length == 0) { ConfirmDialog.Message(this, "Nom manquant", "Le nom du jeu est obligatoire."); return; }
        var exe = _exeBox.Text.Trim();
        if (exe.Length == 0) { ConfirmDialog.Message(this, "Exécutable manquant", "Choisis l'exécutable du jeu."); return; }
        if (!File.Exists(exe) &&
            !ConfirmDialog.Show(this, "Exécutable introuvable", $"Le fichier « {exe} » n'existe pas. Enregistrer quand même ?", "Enregistrer"))
            return;

        bool mc = _kindCombo.SelectedIndex == 1;
        var kind = mc ? "minecraft" : "thunderstore";
        var layout = mc ? Loaders.MinecraftMods : (_loaderCombo.SelectedItem as LoaderLayout ?? Loaders.BepInExIL2CPP);
        var community = _communityBox.Text.Trim().ToLowerInvariant();
        if (!mc)
        {
            if (community.Length == 0)
            {
                if (!ConfirmDialog.Show(this, "Catalogue vide", "Aucun catalogue Thunderstore associé : la liste des mods sera vide. Enregistrer quand même ?", "Enregistrer"))
                    return;
            }
            else if (!Regex.IsMatch(community, "^[a-z0-9][a-z0-9_-]{1,63}$"))
            {
                ConfirmDialog.Message(this, "Communauté invalide", "Nom Thunderstore invalide (minuscules, chiffres, - et _ uniquement).");
                return;
            }
        }

        int? steamAppId = int.TryParse(_steamIdBox.Text.Trim(), out var app) && app > 0 ? app : null;
        int? cfGame = int.TryParse(_cfGameBox.Text.Trim(), out var g) && g > 0 ? g : null;
        int? cfClass = int.TryParse(_cfClassBox.Text.Trim(), out var c) && c > 0 ? c : null;

        _game.Name = name;
        _game.Kind = kind;
        _game.Loader = layout.Id;
        _game.Exe = exe;
        _game.Community = community;
        _game.SteamAppId = steamAppId;
        _game.SteamMode = (SteamMode)Math.Clamp(_steamModeCombo.SelectedIndex, 0, 2);
        _game.ProfileRoot = string.IsNullOrWhiteSpace(_profileRootBox.Text) ? null : _profileRootBox.Text.Trim();
        _game.LaunchModdedArgs = _moddedArgsBox.Text.Trim();
        _game.LaunchVanillaArgs = _vanillaArgsBox.Text.Trim();
        if (_game.LaunchModdedArgs.Length == 0 && layout.DefaultModdedArgs.Length > 0) _game.LaunchModdedArgs = layout.DefaultModdedArgs;
        if (_game.LaunchVanillaArgs.Length == 0 && layout.DefaultVanillaArgs.Length > 0) _game.LaunchVanillaArgs = layout.DefaultVanillaArgs;
        if (_game.DoorstopFiles.Count == 0 && layout.DoorstopFiles.Length > 0) _game.DoorstopFiles = layout.DoorstopFiles.ToList();
        _game.MinecraftLoader = _mcLoaderCombo.SelectedItem as string ?? "Fabric";
        _game.MinecraftVersion = _mcVersionBox.Text.Trim();
        _game.ModrinthProjectType = _mcProjectCombo.SelectedItem as string ?? "mod";
        _game.CurseForgeGameId = cfGame;
        _game.CurseForgeClassId = cfClass;

        if (_isNew) _game.Key = MakeUniqueKey(Slugify(name));
        Result = _game;
        DialogResult = DialogResult.OK;
    }

    private static string Slugify(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in name.Trim().ToLowerInvariant())
        {
            if (ch < 128 && char.IsLetterOrDigit(ch)) sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var s = sb.ToString().Trim('-');
        if (s.Length == 0) s = "jeu";
        if (s.Length > 48) s = s[..48].Trim('-');
        return s;
    }

    private string MakeUniqueKey(string baseKey)
    {
        var key = baseKey;
        int n = 2;
        while (_others.Any(o => o.Key.Equals(key, StringComparison.OrdinalIgnoreCase)))
            key = baseKey + "-" + n++;
        return key;
    }
}
