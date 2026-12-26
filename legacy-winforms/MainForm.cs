using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace KiwiHub;

public sealed partial class MainForm : Form
{
    private readonly AppSettings _settings;

    private readonly KiwiListBox _gameList = new();
    private readonly TextBox _exeBox = new();
    private readonly Label _gameInfoLabel = new();
    private readonly KiwiDropDown _profileCombo = new();
    private readonly Label _status = new();
    private readonly KiwiListBox _profileList = new();
    private readonly Label _profilesRootLabel = new();
    private readonly TextBox _profileRootBox = new();
    private readonly TextBox _moddedArgsBox = new();
    private readonly TextBox _vanillaArgsBox = new();
    private readonly TextBox _steamIdBox = new();
    private readonly KiwiDropDown _steamModeCombo = new();
    private readonly TextBox _cfKeyBox = new();
    private readonly CheckBox _cfKeyShow = new();
    private readonly CheckBox _autoScanCheck = new();
    private readonly Label _scanStatus = new();
    private readonly KiwiButton _scanBtn = new();
    private CancellationTokenSource? _scanCts;
    private bool _scanning;
    private bool _scanDialogOpen;

    private readonly List<Panel> _pages = new();
    private readonly List<NavButton> _navButtons = new();
    private readonly Pill _headerPill = new();
    private readonly KiwiDropDown _headerGameCombo = new();
    private bool _syncingHeader;
    private Label _pageTitle = new();
    private Label _pageSubtitle = new();
    private Panel? _pillHost;
    private MascotPanel _gameMascot = new();
    private int _activePage = -1;

    private static readonly (string Title, string Subtitle, MascotPose Icon)[] PageMeta =
    {
        ("Lancer un jeu", "Choisis ton profil puis lance le jeu avec ou sans mods.", MascotPose.Ok),
        ("Profils", "Un dossier = un environnement de mods isolé (BepInEx, plugins, config).", MascotPose.Proud),
        ("Catalogue", "Parcours, installe et mets à jour les mods de la communauté.", MascotPose.Wow),
        ("Mods installés", "Active, désactive, mets à jour ou désinstalle les mods du profil.", MascotPose.Grumpy),
        ("Mods locaux", "Glisse-dépose tes propres mods et partage tes profils.", MascotPose.Joy),
        ("Réglages", "Chemins, arguments de lancement et outils de maintenance.", MascotPose.Thinking),
    };

    public MainForm(AppSettings settings)
    {
        _settings = settings;
        CurseForgeSource.SetApiKey(_settings.CurseForgeApiKey);
        BuildUi();
        LoadGames();
        Shown += (_, _) =>
        {
            if (_settings.AutoScan) _ = RunGameScanAsync(false);
        };
    }

    private GameConfig? Game => _gameList.SelectedItem as GameConfig;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.DarkTitleBar(Handle);
    }

    private void BuildUi()
    {
        Text = "KiwiHub — Gestionnaire de mods";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1240, 780);
        MinimumSize = new Size(1100, 720);
        BackColor = Theme.Background;
        ForeColor = Theme.Text;
        Font = new Font("Segoe UI", 9.5f);
        Icon = Mascot.AppIcon;
        DoubleBuffered = true;

        // ---------- Barre laterale ----------
        var sidebar = new Panel { Dock = DockStyle.Left, Width = 224, BackColor = Theme.Sidebar };
        sidebar.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(31, 35, 43));
            e.Graphics.DrawLine(pen, sidebar.Width - 1, 0, sidebar.Width - 1, sidebar.Height);
        };

        var brand = new Panel { Dock = DockStyle.Top, Height = 98, BackColor = Theme.Sidebar };
        brand.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            var badge = Mascot.Badge;
            if (badge != null) g.DrawImage(badge, new Rectangle(18, 22, 54, 54));
            using var f = new Font("Segoe UI", 16f, FontStyle.Bold);
            TextRenderer.DrawText(g, "KiwiHub", f, new Point(82, 22), Theme.Banana, TextFormatFlags.NoPrefix);
            using var sf = new Font("Segoe UI", 8.5f);
            TextRenderer.DrawText(g, "Gestionnaire de mods", sf, new Point(83, 52), Theme.Muted, TextFormatFlags.NoPrefix);
            using var pen = new Pen(Color.FromArgb(31, 35, 43));
            g.DrawLine(pen, 18, 94, brand.Width - 18, 94);
        };

        var navHost = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Sidebar };
        string[] navLabels = { "Jeux", "Profils", "Catalogue", "Installés", "Mods locaux", "Réglages" };
        for (int i = 0; i < navLabels.Length; i++)
        {
            int index = i;
            var nav = new NavButton(navLabels[i], Mascot.Get(PageMeta[i].Icon))
            {
                Location = new Point(16, 14 + i * 50),
                Size = new Size(192, 44)
            };
            nav.Click += (_, _) => SelectPage(index);
            _navButtons.Add(nav);
            navHost.Controls.Add(nav);
        }

        var footer = new Panel { Dock = DockStyle.Bottom, Height = 224, BackColor = Theme.Sidebar };
        var footMascot = new MascotPanel { Location = new Point(16, 10), Size = new Size(192, 196) };
        footMascot.SetPose(MascotPose.Ok, "KiwiHub 0.6", "Bon modding !");
        footer.Controls.Add(footMascot);

        sidebar.Controls.Add(navHost);
        sidebar.Controls.Add(footer);
        sidebar.Controls.Add(brand);

        // ---------- Zone de contenu ----------
        var content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background, Padding = new Padding(28, 14, 28, 16) };

        _pages.Add(BuildGamesPage());
        _pages.Add(BuildProfilesPage());
        _pages.Add(BuildCatalogPage());
        _pages.Add(BuildInstalledPage());
        _pages.Add(BuildLocalPage());
        _pages.Add(BuildSettingsPage());
        foreach (var page in _pages)
        {
            page.Dock = DockStyle.Fill;
            page.Visible = false;
            content.Controls.Add(page);
        }

        var header = new Panel { Dock = DockStyle.Top, Height = 66, BackColor = Theme.Background };
        _pageTitle = new Label
        {
            Location = new Point(0, 0),
            Size = new Size(600, 32),
            Font = new Font("Segoe UI Semibold", 16f),
            ForeColor = Theme.Text,
            BackColor = Theme.Background,
            UseMnemonic = false
        };
        _pageSubtitle = new Label
        {
            Location = new Point(2, 34),
            Size = new Size(590, 22),
            Font = new Font("Segoe UI", 9.5f),
            ForeColor = Theme.Muted,
            BackColor = Theme.Background,
            UseMnemonic = false
        };
        header.Controls.Add(_pageTitle);
        header.Controls.Add(_pageSubtitle);

        _pillHost = new Panel { Dock = DockStyle.Right, Width = 360, BackColor = Theme.Background };
        _headerGameCombo.Size = new Size(250, 30);
        _headerGameCombo.Font = new Font("Segoe UI", 9f);
        _headerGameCombo.SelectedIndexChanged += (_, _) => OnHeaderGameChanged();
        _pillHost.Controls.Add(_headerGameCombo);
        _pillHost.Controls.Add(_headerPill);
        _pillHost.Resize += (_, _) => PositionPill();
        header.Controls.Add(_pillHost);
        content.Controls.Add(header);

        Controls.Add(content);
        Controls.Add(sidebar);

        AllowDrop = true;
        DragEnter += OnDragEnter;
        DragDrop += OnDragDrop;

        Theme.Apply(this);
        SelectPage(TabGames);
    }

    private void SelectPage(int index)
    {
        if (index < 0 || index >= _pages.Count) return;
        _activePage = index;
        for (int i = 0; i < _pages.Count; i++) _pages[i].Visible = i == index;
        for (int i = 0; i < _navButtons.Count; i++)
        {
            _navButtons[i].Active = i == index;
            _navButtons[i].Invalidate();
        }
        _pageTitle.Text = PageMeta[index].Title;
        _pageSubtitle.Text = PageMeta[index].Subtitle;
        UpdateHeaderPill();
        _ = OnTabChanged(index);
    }

    private void PositionPill()
    {
        if (_pillHost == null) return;
        _headerGameCombo.Location = new Point(Math.Max(0, _pillHost.ClientSize.Width - _headerGameCombo.Width), 0);
        _headerPill.Location = new Point(Math.Max(0, _pillHost.ClientSize.Width - _headerPill.Width), 33);
    }

    private void UpdateHeaderPill()
    {
        var game = Game;
        var profile = _profileCombo.SelectedItem as string ?? game?.LastProfile;
        if (game == null) _headerPill.Text = "Aucun jeu";
        else _headerPill.Text = (profile != null ? "Profil : " + profile + "  ·  " : "") + game.Name;

        _syncingHeader = true;
        try
        {
            bool same = _headerGameCombo.Items.Count == _settings.Games.Count;
            if (same)
                for (int i = 0; i < _settings.Games.Count; i++)
                    if (!ReferenceEquals(_headerGameCombo.Items[i], _settings.Games[i])) { same = false; break; }
            if (!same)
            {
                _headerGameCombo.Items.Clear();
                foreach (var g in _settings.Games) _headerGameCombo.Items.Add(g);
            }
            _headerGameCombo.SelectedItem = game;
        }
        finally { _syncingHeader = false; }
        PositionPill();
    }

    private void OnHeaderGameChanged()
    {
        if (_syncingHeader) return;
        if (_headerGameCombo.SelectedItem is GameConfig g && !ReferenceEquals(g, Game))
            _gameList.SelectedItem = g;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData >= (Keys.Control | Keys.D1) && keyData <= (Keys.Control | Keys.D6))
        {
            SelectPage((int)(keyData - (Keys.Control | Keys.D1)));
            return true;
        }
        if (keyData == Keys.F5 || keyData == (Keys.Control | Keys.R))
        {
            if (_activePage == TabCatalog) _ = LoadCatalogAsync(true);
            else if (_activePage == TabInstalled) RefreshInstalled();
            return true;
        }
        if (keyData == (Keys.Control | Keys.F))
        {
            SelectPage(TabCatalog);
            _catSearch.Focus();
            _catSearch.SelectAll();
            return true;
        }
        if (keyData == (Keys.Control | Keys.K))
        {
            ShowCommandPalette();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private static Panel NewPage(string title) => new()
    {
        Name = title,
        Size = new Size(960, 682),
        BackColor = Theme.Background,
        ForeColor = Theme.Text,
        Visible = false
    };

    private static Card NewCard(int x, int y, int w, int h, string title = "", string subtitle = "",
        AnchorStyles anchor = AnchorStyles.Top | AnchorStyles.Left)
        => new()
        {
            Location = new Point(x, y),
            Size = new Size(w, h),
            Title = title,
            Subtitle = subtitle,
            Anchor = anchor
        };

    private static Label CardLabel(string text, int x, int y, int w, int h, Color? color = null, float size = 9.5f, bool bold = false)
        => new()
        {
            Text = text,
            Location = new Point(x, y),
            Size = new Size(w, h),
            ForeColor = color ?? Theme.Text,
            BackColor = Theme.Panel,
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
            UseMnemonic = false
        };

    private Panel BuildGamesPage()
    {
        var page = NewPage("Jeux");

        var left = NewCard(0, 0, 250, 682, "Mes jeux", anchor: AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left);
        _gameList.Location = new Point(10, 48);
        _gameList.Size = new Size(230, 470);
        _gameList.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _gameList.DisplayMember = nameof(GameConfig.Name);
        _gameList.SelectedIndexChanged += (_, _) => OnGameChanged();
        left.Controls.Add(_gameList);

        var addGame = new KiwiButton { Text = "Ajouter", Location = new Point(10, 530), Size = new Size(72, 36), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        addGame.Click += (_, _) => AddGame();
        left.Controls.Add(addGame);
        var editGame = new KiwiButton { Text = "Modifier", Location = new Point(86, 530), Size = new Size(72, 36), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        editGame.Click += (_, _) => EditGame();
        left.Controls.Add(editGame);
        var delGame = new KiwiButton { Text = "Retirer", Location = new Point(162, 530), Size = new Size(78, 36), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        delGame.Click += (_, _) => DeleteGame();
        left.Controls.Add(delGame);

        _scanBtn.Text = "Rechercher les jeux";
        _scanBtn.Location = new Point(10, 576);
        _scanBtn.Size = new Size(230, 36);
        _scanBtn.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
        _scanBtn.Tag = "accent";
        _scanBtn.Click += (_, _) => _ = RunGameScanAsync(true);
        left.Controls.Add(_scanBtn);

        _scanStatus.Location = new Point(12, 620);
        _scanStatus.Size = new Size(228, 52);
        _scanStatus.ForeColor = Theme.Muted;
        _scanStatus.BackColor = Theme.Panel;
        _scanStatus.Font = new Font("Segoe UI", 8f);
        _scanStatus.UseMnemonic = false;
        _scanStatus.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _scanStatus.Text = "Scan auto au démarrage : ajout des jeux après confirmation.";
        left.Controls.Add(_scanStatus);
        page.Controls.Add(left);

        var launch = NewCard(268, 0, 692, 308, "Lancement", anchor: AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right);

        launch.Controls.Add(CardLabel("Exécutable du jeu", 22, 50, 220, 20, Theme.Muted, 9f));
        _exeBox.Location = new Point(22, 72);
        _exeBox.Size = new Size(536, 30);
        _exeBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _exeBox.ReadOnly = true;
        launch.Controls.Add(_exeBox);

        var browse = new KiwiButton
        {
            Text = "Parcourir…",
            Location = new Point(570, 71),
            Size = new Size(100, 32),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        browse.Click += (_, _) => BrowseExe();
        launch.Controls.Add(browse);

        _gameInfoLabel.Location = new Point(22, 106);
        _gameInfoLabel.Size = new Size(648, 18);
        _gameInfoLabel.ForeColor = Theme.Muted;
        _gameInfoLabel.BackColor = Theme.Panel;
        _gameInfoLabel.Font = new Font("Segoe UI", 8.5f);
        _gameInfoLabel.AutoEllipsis = true;
        _gameInfoLabel.UseMnemonic = false;
        _gameInfoLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        launch.Controls.Add(_gameInfoLabel);

        launch.Controls.Add(CardLabel("Profil", 22, 128, 220, 20, Theme.Muted, 9f));
        _profileCombo.Location = new Point(22, 150);
        _profileCombo.Size = new Size(320, 32);
        _profileCombo.SelectedIndexChanged += (_, _) => OnProfileChanged();
        launch.Controls.Add(_profileCombo);

        var refresh = new KiwiButton { Text = "Rafraîchir", Location = new Point(354, 148), Size = new Size(112, 34) };
        refresh.Click += (_, _) => RefreshProfiles();
        launch.Controls.Add(refresh);

        var launchModded = new KiwiButton
        {
            Text = "▶  Lancer moddé",
            Location = new Point(22, 200),
            Size = new Size(176, 44),
            Tag = "accent"
        };
        launchModded.Click += (_, _) => Launch(false);
        launch.Controls.Add(launchModded);

        var launchVanilla = new KiwiButton { Text = "Lancer sans mods", Location = new Point(210, 200), Size = new Size(146, 44) };
        launchVanilla.Click += (_, _) => Launch(true);
        launch.Controls.Add(launchVanilla);

        var dryRun = new KiwiButton { Text = "Voir la commande", Location = new Point(368, 200), Size = new Size(128, 44) };
        dryRun.Click += (_, _) => DryRun();
        launch.Controls.Add(dryRun);

        var openGame = new KiwiButton { Text = "Dossier du jeu", Location = new Point(508, 200), Size = new Size(150, 44) };
        openGame.Click += (_, _) => OpenFolder(Game?.Exe is { } exe ? Path.GetDirectoryName(exe) : null);
        launch.Controls.Add(openGame);

        launch.Controls.Add(CardLabel("Astuce : « Voir la commande » affiche la commande complète sans lancer le jeu.", 22, 262, 640, 22, Theme.Muted, 9f));
        page.Controls.Add(launch);

        var output = NewCard(268, 326, 404, 356, "Sortie", anchor: AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left);
        _status.Location = new Point(20, 48);
        _status.Size = new Size(364, 290);
        _status.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _status.ForeColor = Theme.SoftText;
        _status.BackColor = Theme.Panel;
        _status.Font = new Font("Segoe UI", 9.25f);
        _status.UseMnemonic = false;
        _status.Text = "Prêt.";
        output.Controls.Add(_status);
        page.Controls.Add(output);

        _gameMascot.Location = new Point(688, 326);
        _gameMascot.Size = new Size(272, 356);
        _gameMascot.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Right;
        _gameMascot.SetPose(MascotPose.Ok, "Choisis ton profil puis lance le jeu.", "Prêt à jouer");
        page.Controls.Add(_gameMascot);

        return page;
    }

    private Panel BuildProfilesPage()
    {
        var page = NewPage("Profils");

        var left = NewCard(0, 0, 250, 682, "Profils disponibles", anchor: AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left);
        _profileList.Location = new Point(10, 48);
        _profileList.Size = new Size(230, 622);
        _profileList.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        left.Controls.Add(_profileList);
        page.Controls.Add(left);

        var dirCard = NewCard(268, 0, 692, 170, "Dossier des profils", anchor: AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right);
        _profilesRootLabel.Location = new Point(22, 48);
        _profilesRootLabel.Size = new Size(648, 42);
        _profilesRootLabel.ForeColor = Theme.Text;
        _profilesRootLabel.BackColor = Theme.Panel;
        _profilesRootLabel.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _profilesRootLabel.UseMnemonic = false;
        dirCard.Controls.Add(_profilesRootLabel);
        dirCard.Controls.Add(CardLabel(
            "Un profil = un dossier isolé avec tes mods et tes réglages (BepInEx, MelonLoader…).\nTu peux réutiliser les profils Thunderstore Mod Manager dans Réglages (ou via Modifier le jeu).",
            22, 100, 648, 52, Theme.Muted, 9f));
        page.Controls.Add(dirCard);

        var actions = NewCard(268, 184, 692, 152, "Actions");
        var create = new KiwiButton { Text = "Nouveau", Location = new Point(22, 48), Size = new Size(150, 40) };
        create.Click += (_, _) => CreateProfile();
        actions.Controls.Add(create);

        var duplicate = new KiwiButton { Text = "Dupliquer", Location = new Point(184, 48), Size = new Size(150, 40) };
        duplicate.Click += (_, _) => DuplicateProfile();
        actions.Controls.Add(duplicate);

        var rename = new KiwiButton { Text = "Renommer", Location = new Point(346, 48), Size = new Size(150, 40) };
        rename.Click += (_, _) => RenameProfile();
        actions.Controls.Add(rename);

        var delete = new KiwiButton { Text = "Supprimer", Location = new Point(508, 48), Size = new Size(150, 40) };
        delete.Click += (_, _) => DeleteProfile();
        actions.Controls.Add(delete);

        var open = new KiwiButton { Text = "Ouvrir le dossier", Location = new Point(22, 98), Size = new Size(190, 38) };
        open.Click += (_, _) => OpenProfileFolder();
        actions.Controls.Add(open);
        page.Controls.Add(actions);

        var mascot = new MascotPanel
        {
            Location = new Point(268, 350),
            Size = new Size(692, 332),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };
        mascot.SetPose(MascotPose.Proud,
            "Chaque profil est un dossier isolé : ses plugins, ses configs, sa version de BepInEx. Duplique-le pour tester un pack de mods, exporte-le en .zip pour le partager, ou importe le profil d'un ami.",
            "Une config, mille îles");
        page.Controls.Add(mascot);

        return page;
    }

    private Panel BuildSettingsPage()
    {
        var page = NewPage("Réglages");

        var general = NewCard(0, 0, 960, 396, "Réglages du jeu sélectionné", anchor: AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right);
        general.Controls.Add(CardLabel("Dossier des profils (vide = %APPDATA%\\KiwiHub\\profiles\\<jeu>)", 22, 48, 600, 20, Theme.Muted, 9f));

        _profileRootBox.Location = new Point(22, 70);
        _profileRootBox.Size = new Size(782, 30);
        _profileRootBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        general.Controls.Add(_profileRootBox);

        var browseRoot = new KiwiButton
        {
            Text = "Parcourir…",
            Location = new Point(816, 69),
            Size = new Size(122, 32),
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        browseRoot.Click += (_, _) => BrowseProfileRoot();
        general.Controls.Add(browseRoot);

        general.Controls.Add(CardLabel("Options avancées — lancement avec mods ({profile} = dossier du profil)", 22, 114, 700, 20, Theme.Muted, 9f));
        _moddedArgsBox.Location = new Point(22, 136);
        _moddedArgsBox.Size = new Size(916, 30);
        _moddedArgsBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        general.Controls.Add(_moddedArgsBox);

        general.Controls.Add(CardLabel("Options avancées — lancement sans mods", 22, 176, 600, 20, Theme.Muted, 9f));
        _vanillaArgsBox.Location = new Point(22, 198);
        _vanillaArgsBox.Size = new Size(916, 30);
        _vanillaArgsBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        general.Controls.Add(_vanillaArgsBox);

        general.Controls.Add(CardLabel("Identifiant Steam (optionnel)", 22, 240, 120, 20, Theme.Muted, 9f));
        _steamIdBox.Location = new Point(22, 262);
        _steamIdBox.Size = new Size(120, 30);
        general.Controls.Add(_steamIdBox);

        general.Controls.Add(CardLabel("Steam", 160, 240, 180, 20, Theme.Muted, 9f));
        _steamModeCombo.Location = new Point(160, 261);
        _steamModeCombo.Size = new Size(268, 32);
        _steamModeCombo.Items.AddRange(new object[] { "Auto (détection automatique)", "Toujours démarrer Steam", "Jamais" });
        general.Controls.Add(_steamModeCombo);

        general.Controls.Add(CardLabel("Clé API CurseForge (masquée, stockée uniquement dans settings.json)", 458, 240, 420, 20, Theme.Muted, 9f));
        _cfKeyBox.Location = new Point(458, 262);
        _cfKeyBox.Size = new Size(370, 30);
        _cfKeyBox.UseSystemPasswordChar = true;
        _cfKeyBox.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        general.Controls.Add(_cfKeyBox);

        _cfKeyShow.Text = "Afficher";
        _cfKeyShow.Location = new Point(838, 265);
        _cfKeyShow.Size = new Size(96, 24);
        _cfKeyShow.ForeColor = Theme.Muted;
        _cfKeyShow.BackColor = Theme.Panel;
        _cfKeyShow.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _cfKeyShow.CheckedChanged += (_, _) => _cfKeyBox.UseSystemPasswordChar = !_cfKeyShow.Checked;
        general.Controls.Add(_cfKeyShow);

        var save = new KiwiButton
        {
            Text = "Enregistrer",
            Location = new Point(22, 326),
            Size = new Size(160, 40),
            Tag = "accent"
        };
        save.Click += (_, _) => SaveSettingsFromUi();
        general.Controls.Add(save);

        general.Controls.Add(CardLabel("La clé CurseForge est globale ; les autres champs s'appliquent au jeu sélectionné.", 196, 337, 384, 22, Theme.Muted, 9f));

        _autoScanCheck.Text = "Rechercher les jeux au démarrage";
        _autoScanCheck.Location = new Point(592, 333);
        _autoScanCheck.Size = new Size(292, 24);
        _autoScanCheck.ForeColor = Theme.SoftText;
        _autoScanCheck.BackColor = Theme.Panel;
        _autoScanCheck.UseMnemonic = false;
        _autoScanCheck.Checked = _settings.AutoScan;
        general.Controls.Add(_autoScanCheck);
        page.Controls.Add(general);

        var tools = NewCard(0, 410, 960, 128, "Outils & sauvegardes", anchor: AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right);
        var cleanInterop = new KiwiButton { Text = "Supprimer BepInEx\\interop", Location = new Point(22, 48), Size = new Size(214, 38) };
        cleanInterop.Click += (_, _) => CleanInterop();
        tools.Controls.Add(cleanInterop);

        var restoreInjection = new KiwiButton { Text = "Restaurer le dossier du jeu", Location = new Point(246, 48), Size = new Size(214, 38) };
        restoreInjection.Click += (_, _) => RestoreInjectionUi();
        tools.Controls.Add(restoreInjection);

        var openLog = new KiwiButton { Text = "Ouvrir le journal", Location = new Point(470, 48), Size = new Size(120, 38) };
        openLog.Click += (_, _) => OpenFile(AppPaths.LogFile);
        tools.Controls.Add(openLog);

        var openData = new KiwiButton { Text = "Dossier des données", Location = new Point(600, 48), Size = new Size(160, 38) };
        openData.Click += (_, _) => OpenFolder(AppPaths.Root);
        tools.Controls.Add(openData);

        tools.Controls.Add(CardLabel("Raccourcis : Ctrl+1…6 pages · Ctrl+F recherche · Ctrl+K palette · F5 rafraîchir. Mode portable : portable.txt à côté de KiwiHub.exe (données dans KiwiHubData\\).\nLes écritures dans le dossier du jeu sont sauvegardées (manifeste) et réversibles via « Restaurer le dossier du jeu ».",
            22, 90, 916, 36, Theme.Muted, 9f));
        page.Controls.Add(tools);

        var mascot = new MascotPanel
        {
            Location = new Point(0, 550),
            Size = new Size(960, 132),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };
        mascot.SetPose(MascotPose.Proud,
            "Chaque jeu a son loader (BepInEx 6 IL2CPP, BepInEx 5 Mono, Minecraft mods/) et ses arguments. Les sauvegardes du jeu ne sont jamais touchées.",
            "KiwiHub 0.6 — multi-jeux");
        page.Controls.Add(mascot);

        return page;
    }

    private void SetGameStatus(string text, Color? color = null, MascotPose? pose = null, string? mascotTitle = null, string? mascotMessage = null)
    {
        _status.Text = text;
        _status.ForeColor = color ?? Theme.SoftText;
        if (pose is { } p) _gameMascot.SetPose(p, mascotMessage, mascotTitle);
    }

    private void LoadGames()
    {
        _gameList.Items.Clear();
        foreach (var game in _settings.Games)
            _gameList.Items.Add(game);

        if (_gameList.Items.Count == 0)
        {
            OnGameChanged();
            return;
        }

        var index = _settings.Games.FindIndex(g => g.Key == _settings.LastGameKey);
        _gameList.SelectedIndex = index >= 0 ? index : 0;
    }

    private void OnGameChanged()
    {
        if (Game is not { } game)
        {
            _exeBox.Text = "";
            _gameInfoLabel.Text = "";
            _profileRootBox.Text = "";
            _moddedArgsBox.Text = "";
            _vanillaArgsBox.Text = "";
            _steamIdBox.Text = "";
            _steamModeCombo.SelectedIndex = 0;
            _cfKeyBox.Text = _settings.CurseForgeApiKey ?? "";
            ResetCatalogForGame();
            RefreshProfiles();
            UpdateHeaderPill();
            return;
        }

        _settings.LastGameKey = game.Key;
        _exeBox.Text = game.Exe;
        _profileRootBox.Text = game.ProfileRoot ?? "";
        _moddedArgsBox.Text = game.LaunchModdedArgs;
        _vanillaArgsBox.Text = game.LaunchVanillaArgs;
        _steamIdBox.Text = game.SteamAppId?.ToString() ?? "";
        _steamModeCombo.SelectedIndex = (int)game.SteamMode;
        _cfKeyBox.Text = _settings.CurseForgeApiKey ?? "";
        UpdateGameInfoLabel(game);

        ResetCatalogForGame();
        RefreshProfiles();
        SettingsStore.Save(_settings);
        // Si l'onglet Catalogue est ouvert, on recharge tout de suite le catalogue du nouveau jeu.
        if (_activePage == TabCatalog) _ = LoadCatalogAsync(false);
    }

    private void UpdateGameInfoLabel(GameConfig game)
    {
        var layout = Loaders.For(game);
        var source = game.IsMinecraft
            ? $"Minecraft {game.MinecraftLoader} {(game.MinecraftVersion.Length > 0 ? game.MinecraftVersion : "(version non definie)")}"
            : "Catalogue : " + (string.IsNullOrWhiteSpace(game.Community) ? "(aucun)" : game.Community);
        var steam = game.SteamMode switch
        {
            SteamMode.Never => "Jamais",
            SteamMode.Always => "Toujours",
            _ => "Auto"
        } + (game.SteamAppId is int id ? $" ({id})" : "");
        var parts = new List<string> { "Loader : " + layout.DisplayName, "Origine : " + GameSources.OriginLabel(game.Origin) };
        if (!string.IsNullOrWhiteSpace(game.Engine)) parts.Add("Moteur : " + game.Engine);
        var anti = !string.IsNullOrWhiteSpace(game.AntiCheat) ? game.AntiCheat : GameDetector.DetectAntiCheat(Path.GetDirectoryName(game.Exe) ?? "");
        if (anti.Length > 0) parts.Add("⚠ Anti-triche : " + anti);
        parts.Add(source);
        parts.Add("Steam : " + steam);
        _gameInfoLabel.Text = string.Join("  ·  ", parts);
    }

    private void RefreshProfiles()
    {
        if (Game is not { } game)
        {
            _profileCombo.Items.Clear();
            _profileList.Items.Clear();
            _profilesRootLabel.Text = "Aucun jeu sélectionné.";
            UpdateHeaderPill();
            RefreshInstalled();
            return;
        }

        var profiles = ProfileManager.List(game);
        _profileCombo.Items.Clear();
        _profileList.Items.Clear();

        foreach (var profile in profiles)
        {
            _profileCombo.Items.Add(profile);
            _profileList.Items.Add(profile);
        }

        _profilesRootLabel.Text = "Dossier : " + ProfileManager.RootFor(game);

        if (game.LastProfile != null && profiles.Contains(game.LastProfile))
        {
            _profileCombo.SelectedItem = game.LastProfile;
            _profileList.SelectedItem = game.LastProfile;
        }
        else if (profiles.Count > 0)
        {
            _profileCombo.SelectedIndex = 0;
            _profileList.SelectedIndex = 0;
        }

        if (profiles.Count == 0)
            SetGameStatus("Aucun profil trouvé. Onglet Profils → Nouveau, ou renseigne le dossier des profils dans Réglages.",
                Theme.Muted, MascotPose.Thinking, "Aucun profil", "Crée un profil dans l'onglet Profils pour commencer.");
        else
            SetGameStatus("Prêt.", Theme.SoftText, MascotPose.Ok, "Prêt à jouer",
                $"Profil « {_profileCombo.SelectedItem as string ?? game.LastProfile} » sélectionné. Lance le jeu en mode moddé ou vanilla.");

        UpdateHeaderPill();
        RefreshInstalled();
    }

    private void OnProfileChanged()
    {
        if (Game is not { } game) return;
        if (_profileCombo.SelectedItem is not string profile) return;

        game.LastProfile = profile;
        _profileList.SelectedItem = profile;
        SettingsStore.Save(_settings);
        UpdateHeaderPill();
        RefreshInstalled();
        SetGameStatus("Prêt.", Theme.SoftText, MascotPose.Ok, "Prêt à jouer",
            $"Profil « {profile} » sélectionné. Lance le jeu en mode moddé ou vanilla.");
    }

    private string? SelectedProfileDir()
    {
        if (Game is not { } game) return null;
        var profile = _profileCombo.SelectedItem as string ?? game.LastProfile;
        if (profile == null) return null;
        try { return ProfileManager.Dir(game, profile); }
        catch { return null; }
    }

    /// <summary>Dossier du profil selectionne ; s'il n'existe pas encore, cree un profil "default" et le selectionne.</summary>
    private string? EnsureProfileDir()
    {
        if (Game is not { } game) return null;
        var dir = SelectedProfileDir();
        if (dir != null && Directory.Exists(dir)) return dir;
        try
        {
            var existing = ProfileManager.List(game);
            var name = existing.Count > 0 ? existing[0] : "default";
            if (existing.Count == 0) ProfileManager.Create(game, name);
            game.LastProfile = name;
            SettingsStore.Save(_settings);
            RefreshProfiles();
            _profileCombo.SelectedItem = name;
            return ProfileManager.Dir(game, name);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Profil par defaut : " + ex.Message);
            return SelectedProfileDir();
        }
    }

    private void Launch(bool vanilla)
    {
        if (Game is not { } game) return;

        if (!File.Exists(game.Exe))
        {
            SetGameStatus("Exécutable introuvable : renseigne-le avec Parcourir…", Theme.Danger,
                MascotPose.Cry, "Introuvable", "Renseigne l'exécutable du jeu avec « Parcourir… ».");
            return;
        }

        var profileDir = vanilla ? SelectedProfileDir() : EnsureProfileDir();
        if (!vanilla && profileDir == null)
        {
            SetGameStatus("Choisis un profil d'abord.", Theme.Danger,
                MascotPose.Grumpy, "Quel profil ?", "Choisis un profil dans la liste avant de lancer.");
            return;
        }

        // Pre-verification : loader present, mods actifs, fichiers presents, anti-triche.
        var problems = LaunchCheck.Problems(game, profileDir ?? SelectedProfileDir(), vanilla);
        if (problems.Count > 0)
        {
            var msg = string.Join("\n", problems.Select(p => "• " + p)) + "\n\nLancer quand même ?";
            if (!ConfirmDialog.Show(this, vanilla ? "Lancer sans mods" : "Lancer avec mods", msg, "Lancer"))
            {
                SetGameStatus("Lancement annulé." + Environment.NewLine + string.Join(Environment.NewLine, problems),
                    Theme.Muted, MascotPose.Thinking, "Lancement annulé", "Corrige le profil ou lance sans mods.");
                return;
            }
        }

        try
        {
            var command = Launcher.Describe(game, profileDir ?? "", vanilla);
            Launcher.Launch(game, profileDir ?? "", vanilla);
            SetGameStatus("Lancé :" + Environment.NewLine + command, Theme.Success,
                MascotPose.Joy, "C'est parti !", "Le jeu démarre. Bonne exploration !");
        }
        catch (Exception ex)
        {
            AppPaths.Log(ex.ToString());
            SetGameStatus("Erreur : " + ex.Message, Theme.Danger,
                MascotPose.Cry, "Oups…", "Le lancement a échoué. Vérifie l'exécutable et le profil.");
        }
    }

    private void DryRun()
    {
        if (Game is not { } game) return;

        var profileDir = EnsureProfileDir();
        if (profileDir == null)
        {
            SetGameStatus("Choisis un profil d'abord.", Theme.Danger,
                MascotPose.Grumpy, "Quel profil ?", "Choisis un profil dans la liste avant de lancer.");
            return;
        }

        var command = Launcher.Describe(game, profileDir, false);
        AppPaths.Log("Dry-run : " + command);
        SetGameStatus("Commande (non lancée) :" + Environment.NewLine + command, Theme.SoftText,
            MascotPose.Ok, "Commande", "Aucun jeu lancé : voici la commande complète.");
    }

    private void BrowseExe()
    {
        if (Game is not { } game) return;

        using var dialog = new OpenFileDialog
        {
            Title = "Choisir l'exécutable du jeu",
            Filter = "Exécutable (*.exe)|*.exe",
            FileName = File.Exists(game.Exe) ? game.Exe : ""
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        game.Exe = dialog.FileName;
        _exeBox.Text = game.Exe;
        UpdateGameInfoLabel(game);
        SettingsStore.Save(_settings);
        SetGameStatus("Exécutable mis à jour.", Theme.Success,
            MascotPose.Ok, "Exécutable OK", "Le nouvel exécutable est enregistré.");
    }

    private void BrowseProfileRoot()
    {
        if (Game is not { } game) return;

        using var dialog = new FolderBrowserDialog
        {
            Description = "Dossier contenant les profils",
            SelectedPath = Directory.Exists(game.ProfileRoot) ? game.ProfileRoot : ""
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        game.ProfileRoot = dialog.SelectedPath;
        _profileRootBox.Text = game.ProfileRoot;
        SettingsStore.Save(_settings);
        RefreshProfiles();
    }

    private void SaveSettingsFromUi()
    {
        var key = _cfKeyBox.Text.Trim();
        _settings.CurseForgeApiKey = key.Length == 0 ? null : key;
        CurseForgeSource.SetApiKey(_settings.CurseForgeApiKey);
        _settings.AutoScan = _autoScanCheck.Checked;

        if (Game is not { } game)
        {
            SettingsStore.Save(_settings);
            SetGameStatus("Réglages enregistrés.", Theme.Success, MascotPose.Ok, "Enregistré !", "Les réglages sont sauvegardés.");
            return;
        }

        game.ProfileRoot = string.IsNullOrWhiteSpace(_profileRootBox.Text) ? null : _profileRootBox.Text.Trim();
        game.LaunchModdedArgs = _moddedArgsBox.Text.Trim();
        game.LaunchVanillaArgs = _vanillaArgsBox.Text.Trim();

        if (int.TryParse(_steamIdBox.Text.Trim(), out var appId) && appId > 0)
            game.SteamAppId = appId;
        else
            game.SteamAppId = null;
        game.SteamMode = (SteamMode)Math.Clamp(_steamModeCombo.SelectedIndex, 0, 2);

        SettingsStore.Save(_settings);
        UpdateGameInfoLabel(game);
        RefreshProfiles();
        SetGameStatus("Réglages enregistrés.", Theme.Success,
            MascotPose.Ok, "Enregistré !", "Les réglages sont sauvegardés.");
    }

    private void CleanInterop()
    {
        var profileDir = SelectedProfileDir();
        if (profileDir == null)
        {
            SetGameStatus("Choisis un profil d'abord.", Theme.Danger,
                MascotPose.Grumpy, "Quel profil ?", "Choisis un profil dans la liste.");
            return;
        }

        if (Game is not { } game) return;
        var layout = Loaders.For(game);
        if (string.IsNullOrWhiteSpace(layout.InteropDir))
        {
            SetGameStatus("Ce loader n'utilise pas de dossier interop.", Theme.Muted,
                MascotPose.Thinking, "Rien à faire", "Seul BepInEx 6 IL2CPP utilise BepInEx\\interop.");
            return;
        }

        var interop = Path.Combine(profileDir, layout.InteropDir);
        if (!Directory.Exists(interop))
        {
            SetGameStatus("Pas de dossier interop dans ce profil (rien à faire).", Theme.Muted,
                MascotPose.Thinking, "Rien à faire", "Ce profil n'a pas de dossier BepInEx\\interop.");
            return;
        }

        try
        {
            Directory.Delete(interop, true);
            SetGameStatus("Dossier interop supprimé. Il sera régénéré au prochain lancement.", Theme.Success,
                MascotPose.Ok, "Interop nettoyé", "Il sera régénéré au prochain lancement.");
        }
        catch (Exception ex)
        {
            SetGameStatus("Erreur : " + ex.Message, Theme.Danger,
                MascotPose.Cry, "Oups…", "Impossible de supprimer le dossier interop.");
        }
    }

    private void RestoreInjectionUi()
    {
        if (Game is not { } game) return;
        var manifest = InjectionManager.LoadManifest(game);
        if (manifest == null)
        {
            SetGameStatus("Aucune injection KiwiHub à retirer pour ce jeu.", Theme.Muted,
                MascotPose.Thinking, "Rien à faire", "Le dossier du jeu n'a pas d'injection KiwiHub active.");
            return;
        }
        if (!ConfirmDialog.Show(this, "Restaurer le dossier du jeu",
                $"Retirer l'injection Doorstop du dossier de « {game.Name} » et restaurer les fichiers d'origine sauvegardés ?\n{manifest.Entries.Count} élément(s) suivi(s).",
                "Restaurer", danger: true))
            return;
        try
        {
            var count = InjectionManager.RestoreInjection(game);
            SetGameStatus($"Dossier du jeu restauré ({count} élément(s)).", Theme.Success,
                MascotPose.Ok, "Restauré", "Le dossier du jeu a retrouvé son état d'origine.");
        }
        catch (Exception ex)
        {
            AppPaths.Log("Restauration injection : " + ex);
            SetGameStatus("Erreur : " + ex.Message, Theme.Danger, MascotPose.Cry, "Oups…", "La restauration a échoué.");
        }
    }

    // ---- CRUD jeux ----

    private void AddGame()
    {
        using var dialog = new GameEditDialog(null, _settings.Games, true);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Result == null) return;
        _settings.Games.Add(dialog.Result);
        _settings.LastGameKey = dialog.Result.Key;
        SettingsStore.Save(_settings);
        LoadGames();
        SetGameStatus("Jeu ajouté : " + dialog.Result.Name, Theme.Success, MascotPose.Joy, "Nouveau jeu",
            $"« {dialog.Result.Name} » est prêt. Crée ou choisis un profil pour installer des mods.");
    }

    private void EditGame()
    {
        if (Game is not { } current) return;
        var index = _settings.Games.IndexOf(current);
        using var dialog = new GameEditDialog(current, _settings.Games.Where(g => !ReferenceEquals(g, current)), false);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.Result == null) return;
        dialog.Result.Key = current.Key;
        _settings.Games[index] = dialog.Result;
        _settings.LastGameKey = dialog.Result.Key;
        SettingsStore.Save(_settings);
        LoadGames();
        OnGameChanged();
        SetGameStatus("Jeu mis à jour : " + dialog.Result.Name, Theme.Success, MascotPose.Ok, "Enregistré !", "Les réglages du jeu sont à jour.");
    }

    private void DeleteGame()
    {
        if (Game is not { } current) return;
        if (!ConfirmDialog.Show(this, "Retirer le jeu",
                $"Retirer « {current.Name} » de KiwiHub ?\nLes fichiers du jeu et les profils ne sont pas supprimés.",
                "Retirer", danger: true))
            return;
        _settings.Games.Remove(current);
        if (_settings.LastGameKey == current.Key) _settings.LastGameKey = _settings.Games.FirstOrDefault()?.Key;
        SettingsStore.Save(_settings);
        LoadGames();
        SetGameStatus("Jeu retiré : " + current.Name, Theme.Muted, MascotPose.Thinking, "Jeu retiré", $"« {current.Name} » a été retiré de la liste.");
    }

    // ---- Scan des jeux (launchers + disques) ----

    private bool NeedsDeepScan() =>
        _settings.LastDeepScanUtc == null || DateTime.UtcNow - _settings.LastDeepScanUtc.Value > TimeSpan.FromHours(24);

    private static string ShortPath(string dir, int max = 40)
    {
        if (string.IsNullOrEmpty(dir) || dir.Length <= max) return dir;
        return "…" + dir[^max..];
    }

    private async Task RunGameScanAsync(bool manual)
    {
        if (_scanning)
        {
            if (manual) _scanCts?.Cancel();
            return;
        }
        if (_scanDialogOpen) return;

        _scanning = true;
        _scanStatus.ForeColor = Theme.Muted;
        _scanStatus.Text = "Recherche des launchers…";
        _scanBtn.Text = "Annuler la recherche";
        _scanCts?.Dispose();
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;
        var progress = new Progress<ScanProgress>(p =>
        {
            if (IsDisposed) return;
            _scanStatus.Text = p.CurrentDir.Length > 0
                ? $"Analyse : {ShortPath(p.CurrentDir)}\n{p.Dirs:N0} dossiers · {p.Found} jeu(x)"
                : $"Analyse terminée : {p.Dirs:N0} dossiers · {p.Found} jeu(x)";
        });

        try
        {
            bool deep = manual || NeedsDeepScan();
            var cached = _settings.ScanCache.ToList();
            var result = await Task.Run(() => GameScanner.Scan(new GameScanner.Options
            {
                IncludeDeep = deep,
                Cached = cached,
                Progress = progress
            }, ct), ct);
            ct.ThrowIfCancellationRequested();

            var candidates = GameScanner.MergeCandidates(result.All, _settings.Games, _settings.ScanIgnored);
            if (candidates.Count > 0)
            {
                _scanStatus.Text = "Vérification des catalogues Thunderstore…";
                await GameScanner.PrepareCandidatesAsync(candidates, msg =>
                {
                    if (IsDisposed) return;
                    try
                    {
                        if (InvokeRequired) BeginInvoke(new Action(() => { if (!IsDisposed) _scanStatus.Text = msg; }));
                        else _scanStatus.Text = msg;
                    }
                    catch { }
                }, ct);
                ct.ThrowIfCancellationRequested();
            }

            if (result.DeepScanned) _settings.LastDeepScanUtc = DateTime.UtcNow;
            _settings.ScanCache = result.All;
            SettingsStore.Save(_settings);
            AppPaths.Log($"Scan jeux : {result.All.Count} detecte(s), {candidates.Count} nouveau(x), {result.DirsScanned} dossiers, {result.Duration.TotalSeconds:0.0}s{(result.DeepScanned ? " (profond)" : "")}, favoris={_settings.Favorites.Count}");

            if (candidates.Count == 0)
            {
                _scanStatus.Text = $"Aucun nouveau jeu ({result.All.Count} détecté(s)).";
                return;
            }
            ShowScanResults(candidates);
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed) _scanStatus.Text = "Recherche annulée.";
        }
        catch (Exception ex)
        {
            AppPaths.Log("Scan jeux : " + ex);
            if (!IsDisposed) _scanStatus.Text = "Erreur : " + ex.Message;
        }
        finally
        {
            _scanning = false;
            if (!IsDisposed) _scanBtn.Text = "Rechercher les jeux";
        }
    }

    private void ShowScanResults(List<DetectedGame> candidates)
    {
        _scanDialogOpen = true;
        try
        {
            using var dlg = new ScanResultsDialog(candidates);
            var result = dlg.ShowDialog(this);
            var selected = result == DialogResult.OK ? dlg.SelectedGames : new List<DetectedGame>();
            bool ignoreAll = dlg.IgnoreAll;
            if (result != DialogResult.OK && !ignoreAll)
            {
                _scanStatus.Text = $"{candidates.Count} jeu(x) en attente — relance « Rechercher les jeux ».";
                return;
            }

            var selectedKeys = new HashSet<string>(selected.Select(g => GameSources.NormalizeExe(g.Exe)), StringComparer.OrdinalIgnoreCase);
            int ignored = 0;
            foreach (var c in candidates)
            {
                var key = GameSources.NormalizeExe(c.Exe);
                if (selectedKeys.Contains(key)) continue;
                if (!_settings.ScanIgnored.Contains(key, StringComparer.OrdinalIgnoreCase))
                {
                    _settings.ScanIgnored.Add(key);
                    ignored++;
                }
            }

            int added = 0;
            string firstKey = "";
            foreach (var g in selected)
            {
                if (_settings.Games.Any(x => GameSources.NormalizeExe(x.Exe).Equals(GameSources.NormalizeExe(g.Exe), StringComparison.OrdinalIgnoreCase))) continue;
                var cfg = SettingsStore.FromDetected(g, _settings.Games);
                _settings.Games.Add(cfg);
                if (firstKey.Length == 0) firstKey = cfg.Key;
                added++;
            }
            if (added > 0 && firstKey.Length > 0) _settings.LastGameKey = firstKey;
            SettingsStore.Save(_settings);
            if (added > 0)
            {
                LoadGames();
                OnGameChanged();
            }
            _scanStatus.ForeColor = added > 0 ? Theme.Success : Theme.Muted;
            _scanStatus.Text = added > 0
                ? $"{added} jeu(x) ajouté(s){(ignored > 0 ? $", {ignored} ignoré(s)" : "")}."
                : $"Aucun jeu ajouté{(ignored > 0 ? $", {ignored} ignoré(s)" : "")}.";
        }
        finally { _scanDialogOpen = false; }
    }

    // ---- Palette de commandes (Ctrl+K) ----

    private void ShowCommandPalette()
    {
        var items = new List<PaletteItem>();
        void Add(string cat, string title, string detail, string search, Action run) =>
            items.Add(new PaletteItem { Category = cat, Title = title, Detail = detail, SearchText = (cat + " " + title + " " + detail + " " + search).ToLowerInvariant(), Run = run });

        Add("Page", "Lancer un jeu", "Profil, lancer moddé ou sans mods", "jeux lancer game", () => SelectPage(TabGames));
        Add("Page", "Profils", "Créer, dupliquer, renommer", "profils", () => SelectPage(TabProfiles));
        Add("Page", "Catalogue", "Parcourir les mods", "catalogue mods", () => SelectPage(TabCatalog));
        Add("Page", "Mods installés", "Activer, mettre à jour, désinstaller", "installes installed", () => SelectPage(TabInstalled));
        Add("Page", "Mods locaux", "Importer, exporter un profil", "locaux local", () => SelectPage(TabLocal));
        Add("Page", "Réglages", "Chemins, arguments, clé API", "reglages settings", () => SelectPage(TabSettings));

        if (Game is { } g)
        {
            Add("Action", "Lancer moddé", g.Name, "lancer modde launch", () => Launch(false));
            Add("Action", "Lancer sans mods", g.Name, "lancer vanilla sans mods", () => Launch(true));
            Add("Action", "Voir la commande", g.Name, "commande dry-run", () => DryRun());
        }
        Add("Action", "Rechercher les jeux", "Scan des launchers et des disques", "scan rechercher jeux detecter", () => _ = RunGameScanAsync(true));
        Add("Action", "Nouveau profil", Game?.Name ?? "", "profil nouveau creer", () => CreateProfile());
        Add("Action", "Rafraîchir le catalogue", Game?.Name ?? "", "rafraichir catalogue f5", () => { SelectPage(TabCatalog); _ = LoadCatalogAsync(true); });
        Add("Action", "Ouvrir le journal", AppPaths.LogFile, "journal log", () => OpenFile(AppPaths.LogFile));

        foreach (var game in _settings.Games)
        {
            var target = game;
            Add("Jeu", target.Name, target.Community.Length > 0 ? target.Community : GameSources.OriginLabel(target.Origin), target.Key + " " + target.Exe,
                () => { if (_activePage != TabCatalog) SelectPage(TabGames); _gameList.SelectedItem = target; });
        }

        if (Game is { } current)
        {
            foreach (var profile in ProfileManager.List(current))
            {
                var p = profile;
                Add("Profil", p, current.Name, "profil " + p, () =>
                {
                    _profileCombo.SelectedItem = p;
                    _profileList.SelectedItem = p;
                    SelectPage(TabGames);
                });
            }
        }

        if (_catalogResult != null && _catalogGameKey == Game?.Key)
        {
            foreach (var mod in _catalogResult.Mods.Take(1500))
            {
                var m = mod;
                Add("Mod", m.Name, m.Author + (IsFavorite(m) ? " · ★" : ""), m.Id + " " + m.Author + " " + m.Summary, () => SelectCatalogMod(m));
            }
        }

        var profileDir = SelectedProfileDir();
        if (profileDir != null)
        {
            foreach (var mod in InstalledStore.Load(profileDir))
            {
                var m = mod;
                Add("Installé", m.Name, m.VersionNumber + " · " + ModSources.DisplayName(m.Source), m.FullName + " " + m.EffectiveProjectId, () => SelectInstalledMod(m));
            }
        }

        using var dlg = new CommandPaletteDialog(items);
        if (dlg.ShowDialog(this) == DialogResult.OK) dlg.Selected?.Run?.Invoke();
    }

    // ---- Profils ----

    private string? AskProfileName(string title, string label, string initial)
    {
        var name = Prompt.Show(title, label, initial);
        if (name == null) return null;
        var error = ProfileManager.ValidateName(name);
        if (error != null)
        {
            ConfirmDialog.Message(this, "Nom de profil invalide", error);
            return null;
        }
        return name.Trim();
    }

    private void CreateProfile()
    {
        if (Game is not { } game) return;

        var name = AskProfileName("Nouveau profil", "Nom du profil :", "Nouveau");
        if (name == null) return;

        if (Directory.Exists(ProfileManager.Dir(game, name)))
        {
            SetGameStatus("Ce profil existe déjà.", Theme.Danger, MascotPose.Grumpy);
            return;
        }

        ProfileManager.Create(game, name);
        game.LastProfile = name;
        SettingsStore.Save(_settings);
        RefreshProfiles();
        SetGameStatus("Profil créé : " + name, Theme.Success, MascotPose.Joy, "Nouveau profil !", $"Le profil « {name} » est prêt.");
    }

    private void DuplicateProfile()
    {
        if (Game is not { } game) return;

        var source = _profileList.SelectedItem as string;
        if (source == null)
        {
            SetGameStatus("Sélectionne un profil à dupliquer.", Theme.Danger, MascotPose.Thinking);
            return;
        }

        var name = AskProfileName("Dupliquer le profil", "Nouveau nom :", source + " - copie");
        if (name == null) return;

        if (Directory.Exists(ProfileManager.Dir(game, name)))
        {
            SetGameStatus("Ce profil existe déjà.", Theme.Danger, MascotPose.Grumpy);
            return;
        }

        try
        {
            ProfileManager.Duplicate(game, source, name);
            game.LastProfile = name;
            SettingsStore.Save(_settings);
            RefreshProfiles();
            SetGameStatus("Profil dupliqué : " + name, Theme.Success, MascotPose.Joy, "Profil dupliqué", $"« {name} » est une copie de « {source} ».");
        }
        catch (Exception ex)
        {
            SetGameStatus("Erreur : " + ex.Message, Theme.Danger, MascotPose.Cry);
        }
    }

    private void RenameProfile()
    {
        if (Game is not { } game) return;

        var source = _profileList.SelectedItem as string;
        if (source == null)
        {
            SetGameStatus("Sélectionne un profil à renommer.", Theme.Danger, MascotPose.Thinking);
            return;
        }

        var name = AskProfileName("Renommer le profil", "Nouveau nom :", source);
        if (name == null || name == source) return;

        if (Directory.Exists(ProfileManager.Dir(game, name)))
        {
            SetGameStatus("Ce profil existe déjà.", Theme.Danger, MascotPose.Grumpy);
            return;
        }

        try
        {
            ProfileManager.Rename(game, source, name);
            game.LastProfile = name;
            SettingsStore.Save(_settings);
            RefreshProfiles();
            SetGameStatus("Profil renommé : " + name, Theme.Success, MascotPose.Ok, "Profil renommé", $"« {source} » s'appelle maintenant « {name} ».");
        }
        catch (Exception ex)
        {
            SetGameStatus("Erreur : " + ex.Message, Theme.Danger, MascotPose.Cry);
        }
    }

    private void DeleteProfile()
    {
        if (Game is not { } game) return;

        var source = _profileList.SelectedItem as string;
        if (source == null)
        {
            SetGameStatus("Sélectionne un profil à supprimer.", Theme.Danger, MascotPose.Thinking);
            return;
        }

        if (!ConfirmDialog.Show(this, "Supprimer le profil",
                $"Supprimer le profil « {source} » et tout son contenu ?\nCette action est irréversible.",
                "Supprimer", danger: true))
            return;

        try
        {
            ProfileManager.Delete(game, source);
            if (game.LastProfile == source) game.LastProfile = null;
            SettingsStore.Save(_settings);
            RefreshProfiles();
            SetGameStatus("Profil supprimé : " + source, Theme.Muted, MascotPose.Thinking, "Profil supprimé", $"« {source} » a été retiré.");
        }
        catch (Exception ex)
        {
            SetGameStatus("Erreur : " + ex.Message, Theme.Danger, MascotPose.Cry);
        }
    }

    private void OpenProfileFolder()
    {
        var dir = SelectedProfileDir();
        OpenFolder(dir);
    }

    private void OpenFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            if (Directory.Exists(path))
                Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"\"{path}\"", UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetGameStatus("Erreur : " + ex.Message, Theme.Danger);
        }
    }

    private void OpenFile(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                SetGameStatus("Fichier absent : " + path, Theme.Muted, MascotPose.Thinking);
                return;
            }

            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            SetGameStatus("Erreur : " + ex.Message, Theme.Danger);
        }
    }
}
