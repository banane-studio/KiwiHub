using System.Diagnostics;

namespace KiwiHub;

public sealed partial class MainForm
{
    private CatalogResult? _catalogResult;
    private string? _catalogSourceId;
    private string? _catalogGameKey;
    private bool _busy;
    private bool _syncingSource;
    private readonly Dictionary<string, CatalogVersion?> _latestCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _fetchingLatest = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Task> _versionLoads = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _detailsCts;
    private int _detailsLoadId;
    private readonly System.Windows.Forms.Timer _searchTimer = new() { Interval = 250 };

    private readonly TextBox _catSearch = new();
    private readonly KiwiDropDown _catSourceCombo = new();
    private readonly KiwiDropDown _catSort = new();
    private readonly KiwiDropDown _catCategory = new();
    private readonly KiwiDropDown _catVersion = new();
    private readonly KiwiDropDown _catStatusFilter = new();
    private readonly KiwiDropDown _catAuthor = new();
    private readonly KiwiButton _catHideDeprecated = new();
    private readonly KiwiButton _catHideNsfw = new();
    private readonly KiwiButton _catHideIncompat = new();
    private readonly KiwiButton _catFavBtn = new();
    private readonly KiwiButton _catInstallSelBtn = new();
    private readonly KiwiProgressBar _catProgress = new();
    private readonly KiwiProgressBar _instProgress = new();
    private readonly KiwiListView _catList = new();
    private readonly Label _catDetails = new();
    private readonly ImageGallery _catGallery = new();
    private readonly MarkdownView _catMarkdown = new();
    private readonly KiwiButton _catInstallBtn = new();
    private readonly Label _catStatus = new();
    private readonly KiwiListView _instList = new();
    private readonly KiwiButton _instToggleBtn = new();
    private readonly KiwiButton _instUninstallBtn = new();
    private readonly KiwiButton _instSelectAllBtn = new();
    private readonly Label _instStatus = new();
    private readonly Label _localStatus = new();
    private bool _hideDeprecated = true, _hideNsfw = true, _hideIncompat = true;
    private bool _syncingFilters;
    private bool _syncingCatalog;
    private CancellationTokenSource? _catalogCts;
    private int _catalogLoadId;
    private readonly HashSet<string> _catChecked = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _instChecked = new(StringComparer.OrdinalIgnoreCase);

    private const string AllCategories = "Toutes catégories";
    private const string AllVersions = "Toutes versions";
    private const string AllStatus = "Tous les mods";
    private const string AllAuthors = "Tous auteurs";
    private const string StatusInstalled = "Installés";
    private const string StatusNotInstalled = "Non installés";
    private const string StatusUpdates = "Mises à jour";
    private const string StatusFavorites = "Favoris";
    private const int TabGames = 0, TabProfiles = 1, TabCatalog = 2, TabInstalled = 3, TabLocal = 4, TabSettings = 5;
    private const int MaxCatalogRows = 2000;

    private static string Key(string source, string id) => source + "|" + id;

    private static KiwiButton Btn(string text, int x, int y, int w, int h, Action click, bool accent = false)
    {
        var b = new KiwiButton { Text = text, Location = new Point(x, y), Size = new Size(w, h) };
        if (accent) b.Tag = "accent";
        b.Click += (_, _) => click();
        return b;
    }

    private Panel BuildCatalogPage()
    {
        var page = NewPage("Catalogue");

        _catSearch.Location = new Point(0, 6);
        _catSearch.Size = new Size(230, 30);
        _catSearch.PlaceholderText = "Rechercher un mod…";
        _catSearch.TextChanged += (_, _) => { if (_syncingCatalog) return; _searchTimer.Stop(); _searchTimer.Start(); };
        page.Controls.Add(_catSearch);
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); PopulateCatalog(); };

        _catSourceCombo.Location = new Point(240, 7);
        _catSourceCombo.Size = new Size(140, 32);
        _catSourceCombo.SelectedIndexChanged += (_, _) => { if (!_syncingSource) _ = LoadCatalogAsync(false); };
        page.Controls.Add(_catSourceCombo);

        _catSort.Location = new Point(388, 7);
        _catSort.Size = new Size(156, 32);
        _catSort.Items.AddRange(new object[] { "Téléchargements", "Nom", "Mis à jour", "Nouveautés" });
        _catSort.SelectedIndex = 0;
        _catSort.SelectedIndexChanged += (_, _) => PopulateCatalog();
        page.Controls.Add(_catSort);

        page.Controls.Add(Btn("Rafraîchir", 552, 5, 100, 34, () => _ = LoadCatalogAsync(true)));

        _catStatus.Location = new Point(660, 11);
        _catStatus.Size = new Size(300, 24);
        _catStatus.ForeColor = Theme.Muted;
        _catStatus.BackColor = Theme.Background;
        _catStatus.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _catStatus.Text = "Catalogue non chargé.";
        _catStatus.AutoEllipsis = true;
        _catStatus.UseMnemonic = false;
        page.Controls.Add(_catStatus);

        // Ligne 2 : filtres (categorie, version, statut, auteur, masquer deplies / NSFW / incompatibles)
        _catCategory.Location = new Point(0, 48);
        _catCategory.Size = new Size(140, 32);
        _catCategory.Items.Add(AllCategories);
        _catCategory.SelectedIndex = 0;
        _catCategory.SelectedIndexChanged += (_, _) => { if (!_syncingFilters) PopulateCatalog(); };
        page.Controls.Add(_catCategory);

        _catVersion.Location = new Point(146, 48);
        _catVersion.Size = new Size(110, 32);
        _catVersion.Items.Add(AllVersions);
        _catVersion.SelectedIndex = 0;
        _catVersion.SelectedIndexChanged += (_, _) => { if (!_syncingFilters) PopulateCatalog(); };
        page.Controls.Add(_catVersion);

        _catStatusFilter.Location = new Point(262, 48);
        _catStatusFilter.Size = new Size(150, 32);
        _catStatusFilter.Items.AddRange(new object[] { AllStatus, StatusInstalled, StatusNotInstalled, StatusUpdates, StatusFavorites });
        _catStatusFilter.SelectedIndex = 0;
        _catStatusFilter.SelectedIndexChanged += (_, _) => { if (!_syncingFilters) PopulateCatalog(); };
        page.Controls.Add(_catStatusFilter);

        _catAuthor.Location = new Point(418, 48);
        _catAuthor.Size = new Size(140, 32);
        _catAuthor.Items.Add(AllAuthors);
        _catAuthor.SelectedIndex = 0;
        _catAuthor.SelectedIndexChanged += (_, _) => { if (!_syncingFilters) PopulateCatalog(); };
        page.Controls.Add(_catAuthor);

        _catHideDeprecated.Location = new Point(564, 48);
        _catHideDeprecated.Size = new Size(118, 32);
        _catHideDeprecated.Font = new Font("Segoe UI Semibold", 8.5f);
        _catHideDeprecated.Click += (_, _) => { _hideDeprecated = !_hideDeprecated; UpdateFilterButtons(); PopulateCatalog(); };
        page.Controls.Add(_catHideDeprecated);

        _catHideNsfw.Location = new Point(688, 48);
        _catHideNsfw.Size = new Size(102, 32);
        _catHideNsfw.Font = new Font("Segoe UI Semibold", 8.5f);
        _catHideNsfw.Click += (_, _) => { _hideNsfw = !_hideNsfw; UpdateFilterButtons(); PopulateCatalog(); };
        page.Controls.Add(_catHideNsfw);

        _catHideIncompat.Location = new Point(796, 48);
        _catHideIncompat.Size = new Size(138, 32);
        _catHideIncompat.Font = new Font("Segoe UI Semibold", 8.5f);
        _catHideIncompat.Click += (_, _) => { _hideIncompat = !_hideIncompat; UpdateFilterButtons(); PopulateCatalog(); };
        page.Controls.Add(_catHideIncompat);
        UpdateFilterButtons();

        var listCard = NewCard(0, 90, 580, 592, anchor: AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right);
        _catList.Location = new Point(10, 12);
        _catList.Size = new Size(560, 568);
        _catList.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _catList.Checkboxes = true;
        _catList.Columns.Add("Mod", 232);
        _catList.Columns.Add("Auteur", 110);
        _catList.Columns.Add("Version", 84);
        _catList.Columns.Add("Téléch.", 80, HorizontalAlignment.Right);
        _catList.SelectedIndexChanged += (_, _) => UpdateCatalogDetails();
        _catList.DoubleClick += (_, _) => _ = InstallSelectedAsync();
        _catList.CheckedChanged += (_, _) => SyncCatalogChecked();
        listCard.Controls.Add(_catList);
        page.Controls.Add(listCard);

        var detailsCard = NewCard(596, 90, 364, 464, "Détails", anchor: AnchorStyles.Top | AnchorStyles.Right | AnchorStyles.Bottom);
        _catFavBtn.Text = "☆";
        _catFavBtn.Location = new Point(316, 8);
        _catFavBtn.Size = new Size(34, 28);
        _catFavBtn.Font = new Font("Segoe UI", 12f);
        _catFavBtn.Enabled = false;
        _catFavBtn.Click += (_, _) => ToggleFavorite();
        detailsCard.Controls.Add(_catFavBtn);
        _catDetails.Location = new Point(20, 46);
        _catDetails.Size = new Size(324, 84);
        _catDetails.ForeColor = Theme.Text;
        _catDetails.BackColor = Theme.Panel;
        _catDetails.Font = new Font("Segoe UI", 9f);
        _catDetails.AutoEllipsis = true;
        _catDetails.UseMnemonic = false;
        _catDetails.Text = "Sélectionne un mod.";
        detailsCard.Controls.Add(_catDetails);

        _catGallery.Location = new Point(14, 134);
        _catGallery.Size = new Size(336, 146);
        _catGallery.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        detailsCard.Controls.Add(_catGallery);

        _catMarkdown.Location = new Point(14, 136);
        _catMarkdown.Size = new Size(336, 316);
        _catMarkdown.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        detailsCard.Controls.Add(_catMarkdown);
        page.Controls.Add(detailsCard);

        _catInstallBtn.Text = "Installer";
        _catInstallBtn.Location = new Point(596, 564);
        _catInstallBtn.Size = new Size(364, 44);
        _catInstallBtn.Tag = "accent";
        _catInstallBtn.Font = new Font("Segoe UI Semibold", 10f);
        _catInstallBtn.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        _catInstallBtn.Enabled = false;
        _catInstallBtn.Click += (_, _) => _ = InstallSelectedAsync();
        page.Controls.Add(_catInstallBtn);

        _catProgress.Location = new Point(596, 612);
        _catProgress.Size = new Size(364, 8);
        _catProgress.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        page.Controls.Add(_catProgress);

        var updateAll = Btn("Tout MAJ", 596, 624, 108, 36, () => _ = UpdateAllAsync());
        updateAll.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        page.Controls.Add(updateAll);

        var openPage = Btn("Page source", 710, 624, 104, 36, () =>
        {
            if (_catList.SelectedRow?.Tag is CatalogMod m && !string.IsNullOrWhiteSpace(m.PageUrl))
                OpenUrl(m.PageUrl);
        });
        openPage.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        page.Controls.Add(openPage);

        _catInstallSelBtn.Text = "Installer (0)";
        _catInstallSelBtn.Location = new Point(820, 624);
        _catInstallSelBtn.Size = new Size(140, 36);
        _catInstallSelBtn.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        _catInstallSelBtn.Click += (_, _) => _ = InstallCheckedAsync();
        page.Controls.Add(_catInstallSelBtn);

        return page;
    }

    private void UpdateFilterButtons()
    {
        _catHideDeprecated.Text = _hideDeprecated ? "Dépréciés ✓" : "Dépréciés";
        _catHideDeprecated.Tag = _hideDeprecated ? "accent" : null;
        _catHideDeprecated.Invalidate();
        _catHideNsfw.Text = _hideNsfw ? "NSFW ✓" : "NSFW";
        _catHideNsfw.Tag = _hideNsfw ? "accent" : null;
        _catHideNsfw.Invalidate();
        _catHideIncompat.Text = _hideIncompat ? "Incompatibles ✓" : "Incompatibles";
        _catHideIncompat.Tag = _hideIncompat ? "accent" : null;
        _catHideIncompat.Invalidate();
    }

    private static int CompareGameVersions(string a, string b)
    {
        bool na = char.IsDigit(a.FirstOrDefault()), nb = char.IsDigit(b.FirstOrDefault());
        if (na != nb) return na ? -1 : 1;
        var pa = a.Split('.');
        var pb = b.Split('.');
        for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            var sa = i < pa.Length ? pa[i] : "0";
            var sb = i < pb.Length ? pb[i] : "0";
            int c = int.TryParse(sa, out var ia) && int.TryParse(sb, out var ib)
                ? ib.CompareTo(ia)
                : string.Compare(sb, sa, StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;
        }
        return string.Compare(b, a, StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshFilterOptions()
    {
        _syncingFilters = true;
        try
        {
            var prevCat = _catCategory.SelectedItem as string;
            var prevVer = _catVersion.SelectedItem as string;
            var prevAuthor = _catAuthor.SelectedItem as string;
            _catCategory.Items.Clear();
            _catCategory.Items.Add(AllCategories);
            if (_catalogResult != null)
                foreach (var c in _catalogResult.Mods.SelectMany(m => m.Categories)
                             .Where(c => !string.IsNullOrWhiteSpace(c))
                             .Distinct(StringComparer.OrdinalIgnoreCase)
                             .OrderBy(c => c, StringComparer.OrdinalIgnoreCase))
                    _catCategory.Items.Add(c);
            var ci = _catCategory.Items.IndexOf(prevCat);
            _catCategory.SelectedIndex = ci >= 0 ? ci : 0;

            _catVersion.Items.Clear();
            _catVersion.Items.Add(AllVersions);
            if (_catalogResult != null)
                foreach (var v in _catalogResult.Mods.SelectMany(m => m.GameVersions)
                             .Where(v => !string.IsNullOrWhiteSpace(v))
                             .Distinct(StringComparer.OrdinalIgnoreCase)
                             .OrderBy(v => v, Comparer<string>.Create(CompareGameVersions)))
                    _catVersion.Items.Add(v);
            var vi = _catVersion.Items.IndexOf(prevVer);
            _catVersion.SelectedIndex = vi >= 0 ? vi : 0;
            _catVersion.Enabled = _catVersion.Items.Count > 1;

            _catAuthor.Items.Clear();
            _catAuthor.Items.Add(AllAuthors);
            if (_catalogResult != null)
                foreach (var a in _catalogResult.Mods.Select(m => m.Author)
                             .Where(a => !string.IsNullOrWhiteSpace(a))
                             .Distinct(StringComparer.OrdinalIgnoreCase)
                             .OrderBy(a => a, StringComparer.OrdinalIgnoreCase))
                    _catAuthor.Items.Add(a);
            var ai = _catAuthor.Items.IndexOf(prevAuthor);
            _catAuthor.SelectedIndex = ai >= 0 ? ai : 0;
            _catAuthor.Enabled = _catAuthor.Items.Count > 1;
        }
        finally { _syncingFilters = false; }
    }

    private Panel BuildInstalledPage()
    {
        var page = NewPage("Installés");

        var listCard = NewCard(0, 0, 700, 682, anchor: AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right);
        _instList.Location = new Point(10, 12);
        _instList.Size = new Size(680, 658);
        _instList.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _instList.Checkboxes = true;
        _instList.Columns.Add("Mod", 236);
        _instList.Columns.Add("Version", 90);
        _instList.Columns.Add("Dernière", 90);
        _instList.Columns.Add("Actif", 62);
        _instList.Columns.Add("Source", 110);
        _instList.SelectedIndexChanged += (_, _) => UpdateInstalledButtons();
        _instList.CheckedChanged += (_, _) => { SyncInstalledChecked(); UpdateInstalledButtons(); };
        listCard.Controls.Add(_instList);
        page.Controls.Add(listCard);

        _instToggleBtn.Text = "Désactiver";
        _instToggleBtn.Location = new Point(716, 0);
        _instToggleBtn.Size = new Size(244, 42);
        _instToggleBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _instToggleBtn.Click += (_, _) => ToggleSelected();
        page.Controls.Add(_instToggleBtn);

        _instUninstallBtn.Text = "Désinstaller";
        _instUninstallBtn.Location = new Point(716, 50);
        _instUninstallBtn.Size = new Size(244, 42);
        _instUninstallBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _instUninstallBtn.Click += (_, _) => UninstallSelected();
        page.Controls.Add(_instUninstallBtn);

        var update = Btn("Tout mettre à jour", 716, 100, 244, 42, () => _ = UpdateAllAsync(), true);
        update.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        page.Controls.Add(update);

        var openPlugins = Btn("Ouvrir le dossier des mods", 716, 150, 244, 42, () =>
        {
            var dir = SelectedProfileDir();
            if (dir == null || Game is not { } game) return;
            var layout = Loaders.For(game);
            OpenFolder(Path.Combine(dir, layout.PluginDir));
        });
        openPlugins.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        page.Controls.Add(openPlugins);

        _instSelectAllBtn.Text = "Tout sélectionner";
        _instSelectAllBtn.Location = new Point(716, 200);
        _instSelectAllBtn.Size = new Size(244, 34);
        _instSelectAllBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _instSelectAllBtn.Click += (_, _) => { _instList.ToggleAllChecked(); };
        page.Controls.Add(_instSelectAllBtn);

        _instProgress.Location = new Point(716, 244);
        _instProgress.Size = new Size(244, 8);
        _instProgress.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        page.Controls.Add(_instProgress);

        _instStatus.Location = new Point(716, 262);
        _instStatus.Size = new Size(244, 126);
        _instStatus.ForeColor = Theme.Muted;
        _instStatus.BackColor = Theme.Background;
        _instStatus.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _instStatus.UseMnemonic = false;
        page.Controls.Add(_instStatus);

        return page;
    }

    private Panel BuildLocalPage()
    {
        var page = NewPage("Mods locaux");

        var importCard = NewCard(0, 0, 580, 214, "Importer un mod", anchor: AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right);
        importCard.Controls.Add(CardLabel(
            "Importe un mod maison : glisse un .zip, un .dll (ou .jar pour Minecraft) ou un dossier n'importe où sur la fenêtre, ou utilise les boutons ci-dessous. Le mod est copié dans le profil sélectionné (dossier plugins du loader), sans dépendances. Pour un zip, structure attendue : BepInEx\\plugins\\... (sinon les .dll sont rangées dans le dossier plugins du loader).",
            22, 48, 536, 86, Theme.Muted, 9f));

        var impFile = Btn("Importer un fichier (.zip / .dll / .jar)", 22, 140, 258, 42, ImportLocalFile, true);
        impFile.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        importCard.Controls.Add(impFile);

        var impFolder = Btn("Importer un dossier", 292, 140, 200, 42, ImportLocalFolder);
        impFolder.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        importCard.Controls.Add(impFolder);
        page.Controls.Add(importCard);

        var shareCard = NewCard(0, 230, 580, 156, "Partager un profil", anchor: AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right);
        shareCard.Controls.Add(CardLabel("Exporte ou importe un profil complet (.zip) :", 22, 48, 536, 22, Theme.Muted, 9f));
        var export = Btn("Exporter le profil (.zip)", 22, 86, 258, 40, ExportProfile);
        export.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        shareCard.Controls.Add(export);
        var import = Btn("Importer un profil (.zip)", 292, 86, 200, 40, ImportProfile);
        import.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        shareCard.Controls.Add(import);
        page.Controls.Add(shareCard);

        var logCard = NewCard(0, 402, 580, 280, "Journal", anchor: AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right);
        _localStatus.Location = new Point(22, 48);
        _localStatus.Size = new Size(536, 214);
        _localStatus.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _localStatus.ForeColor = Theme.SoftText;
        _localStatus.BackColor = Theme.Panel;
        _localStatus.UseMnemonic = false;
        _localStatus.Text = "Prêt.";
        logCard.Controls.Add(_localStatus);
        page.Controls.Add(logCard);

        var mascot = new MascotPanel
        {
            Location = new Point(596, 0),
            Size = new Size(364, 682),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };
        mascot.SetPose(MascotPose.Wow,
            "Glisse un .zip, un .dll ou un dossier n'importe où dans la fenêtre pour l'ajouter au profil actif. Les mods maison sont copiés dans le dossier plugins du loader, sans dépendances.",
            "Glisse-dépose !");
        page.Controls.Add(mascot);

        return page;
    }

    private async Task OnTabChanged(int index)
    {
        if (index == TabCatalog) await LoadCatalogAsync(false);
        else if (index == TabInstalled) RefreshInstalled();
    }

    private void ResetCatalogForGame()
    {
        // Annule tout chargement en cours (catalogue, details) et vide recherche + filtres.
        _catalogCts?.Cancel();
        _catalogLoadId++;
        _searchTimer.Stop();
        _detailsLoadId++;
        _detailsCts?.Cancel();
        _catalogResult = null;
        _catalogSourceId = null;
        _catalogGameKey = null;
        _latestCache.Clear();
        _fetchingLatest.Clear();
        _versionLoads.Clear();
        _depNames.Clear();

        _syncingCatalog = true;
        _syncingFilters = true;
        try
        {
            _catSearch.Text = "";
            _catStatusFilter.SelectedIndex = 0;
            _syncingSource = true;
            _catSourceCombo.Items.Clear();
            _syncingSource = false;
            _catCategory.Items.Clear();
            _catCategory.Items.Add(AllCategories);
            _catCategory.SelectedIndex = 0;
            _catVersion.Items.Clear();
            _catVersion.Items.Add(AllVersions);
            _catVersion.SelectedIndex = 0;
            _catAuthor.Items.Clear();
            _catAuthor.Items.Add(AllAuthors);
            _catAuthor.SelectedIndex = 0;
            _catAuthor.Enabled = false;
            _catVersion.Enabled = false;
        }
        finally
        {
            _syncingFilters = false;
            _syncingCatalog = false;
        }

        _catChecked.Clear();
        _catList.BeginUpdate();
        try { _catList.Items.Clear(); }
        finally { _catList.EndUpdate(); _catList.FillLastColumn(); }
        _catDetails.Text = "Sélectionne un mod.";
        _catGallery.Clear();
        UpdateDetailsLayout();
        _catMarkdown.Clear("");
        _catInstallBtn.Text = "Installer";
        _catInstallBtn.Enabled = false;
        _catStatus.Text = "Catalogue non chargé.";
        _catFavBtn.Text = "☆";
        _catFavBtn.Tag = null;
        _catFavBtn.Enabled = false;
        _catFavBtn.Invalidate();
        RefreshFilterOptions();
        UpdateBulkButtons();
    }

    private void UpdateDetailsLayout()
    {
        bool gallery = _catGallery.Visible;
        _catMarkdown.Location = new Point(14, gallery ? 286 : 136);
        _catMarkdown.Size = new Size(336, gallery ? 166 : 316);
    }

    private CatalogVersion? LatestFor(CatalogMod mod)
    {
        if (mod.Latest != null) return mod.Latest;
        return _latestCache.TryGetValue(Key(mod.SourceId, mod.Id), out var v) ? v : null;
    }

    private async Task LoadCatalogAsync(bool force)
    {
        if (Game is not { } game) { ResetCatalogForGame(); return; }
        var sources = ModSources.ForGame(game);
        if (sources.Count == 0)
        {
            ResetCatalogForGame();
            _catStatus.Text = "Ce jeu n'a pas de source de mods configurée (communauté Thunderstore ou type Minecraft).";
            return;
        }

        var wantedId = (_catSourceCombo.SelectedItem as IModSource)?.Id ?? _catalogSourceId ?? sources[0].Id;
        if (!sources.Any(s => s.Id == wantedId)) wantedId = sources[0].Id;
        var chosen = sources.First(s => s.Id == wantedId);

        _syncingSource = true;
        bool sameItems = _catSourceCombo.Items.Count == sources.Count;
        if (sameItems)
            for (int i = 0; i < sources.Count; i++)
                if (!ReferenceEquals(_catSourceCombo.Items[i], sources[i])) { sameItems = false; break; }
        if (!sameItems)
        {
            _catSourceCombo.Items.Clear();
            foreach (var s in sources) _catSourceCombo.Items.Add(s);
        }
        _catSourceCombo.SelectedItem = chosen;
        _syncingSource = false;

        if (!force && _catalogResult != null && _catalogGameKey == game.Key && _catalogSourceId == chosen.Id)
        {
            PopulateCatalog();
            return;
        }

        // Un seul chargement a la fois : le nouveau remplace le precedent (jeton d'annulation + generation).
        _catalogCts?.Cancel();
        _catalogCts?.Dispose();
        _catalogCts = new CancellationTokenSource();
        var ct = _catalogCts.Token;
        int loadId = ++_catalogLoadId;

        try
        {
            _catStatus.Text = $"Chargement du catalogue {chosen.DisplayName}…";
            var result = await chosen.GetCatalogAsync(game, force, ct);
            if (loadId != _catalogLoadId || ct.IsCancellationRequested || IsDisposed) return;
            if (Game?.Key != game.Key) return;
            _catalogResult = result;
            _catalogSourceId = chosen.Id;
            _catalogGameKey = game.Key;
            RefreshFilterOptions();
            PopulateCatalog();
            RefreshInstalled();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (loadId != _catalogLoadId || IsDisposed) return;
            AppPaths.Log("Catalogue : " + ex);
            _catalogResult = null;
            _catalogSourceId = chosen.Id;
            _catalogGameKey = game.Key;
            RefreshFilterOptions();
            _catList.BeginUpdate();
            try { _catList.Items.Clear(); }
            finally { _catList.EndUpdate(); _catList.FillLastColumn(); }
            _catDetails.Text = ex.Message;
            _catMarkdown.Clear("");
            _catInstallBtn.Enabled = false;
            _catStatus.Text = ex.Message.StartsWith("Cle API CurseForge absente", StringComparison.OrdinalIgnoreCase)
                ? "Cle API CurseForge absente (Reglages)."
                : "Erreur catalogue : " + ex.Message;
        }
    }

    private void PopulateCatalog()
    {
        _catList.BeginUpdate();
        try
        {
            var selected = (_catList.SelectedRow?.Tag as CatalogMod)?.Id;
            _catList.Items.Clear();
            if (_catalogResult == null)
            {
                _catStatus.Text = "Catalogue non chargé.";
                return;
            }

            // Nettoie la selection en lot des mods qui n'existent plus dans ce catalogue.
            if (_catChecked.Count > 0)
                _catChecked.RemoveWhere(k => !_catalogResult.Mods.Any(m => Key(m.SourceId, m.Id).Equals(k, StringComparison.OrdinalIgnoreCase)));

            var q = _catSearch.Text.Trim();
            IEnumerable<CatalogMod> items = _catalogResult.Mods;
            int totalBeforeFilters = _catalogResult.Mods.Count;
            if (q.Length > 0)
            {
                var terms = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                items = items.Where(m => terms.All(t =>
                    m.Name.Contains(t, StringComparison.OrdinalIgnoreCase)
                    || m.Id.Contains(t, StringComparison.OrdinalIgnoreCase)
                    || m.Author.Contains(t, StringComparison.OrdinalIgnoreCase)
                    || m.Summary.Contains(t, StringComparison.OrdinalIgnoreCase)
                    || m.Categories.Any(c => c.Contains(t, StringComparison.OrdinalIgnoreCase))));
            }

            if (_hideDeprecated) items = items.Where(m => !m.Deprecated);
            if (_hideNsfw) items = items.Where(m => !m.Nsfw);
            if (_catCategory.SelectedItem is string cat && cat.Length > 0 && cat != AllCategories)
                items = items.Where(m => m.Categories.Any(c => c.Equals(cat, StringComparison.OrdinalIgnoreCase)));
            if (_catVersion.SelectedItem is string ver && ver.Length > 0 && ver != AllVersions)
                items = items.Where(m => m.GameVersions.Any(v => v.Equals(ver, StringComparison.OrdinalIgnoreCase)));
            if (_catAuthor.SelectedItem is string author && author.Length > 0 && author != AllAuthors)
                items = items.Where(m => m.Author.Equals(author, StringComparison.OrdinalIgnoreCase));

            var source = _catalogSourceId != null ? ModSources.Get(_catalogSourceId) : null;
            if (_hideIncompat && source != null && Game is { } compatGame)
                items = items.Where(m => source.CompatibilityError(compatGame, m, LatestFor(m) ?? m.Latest) == null);

            var installed = CurrentInstalled();
            string statusFilter = _catStatusFilter.SelectedItem as string ?? AllStatus;
            if (statusFilter == StatusInstalled)
                items = items.Where(m => installed.Any(i => i.Matches(m)));
            else if (statusFilter == StatusNotInstalled)
                items = items.Where(m => !installed.Any(i => i.Matches(m)));
            else if (statusFilter == StatusUpdates)
                items = items.Where(m =>
                {
                    var inst = installed.FirstOrDefault(i => i.Matches(m));
                    var latest = LatestFor(m);
                    return inst != null && latest != null && SemVer.Compare(latest.Version, inst.VersionNumber) > 0;
                });
            else if (statusFilter == StatusFavorites)
                items = items.Where(IsFavorite);

            items = _catSort.SelectedIndex switch
            {
                1 => items.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase),
                2 => items.OrderByDescending(m => m.Updated),
                3 => items.OrderByDescending(m => m.Created),
                _ => items.OrderByDescending(m => m.Downloads)
            };

            var list = items.ToList();
            int selectIndex = -1;
            foreach (var m in list.Take(MaxCatalogRows))
            {
                var inst = installed.FirstOrDefault(i => i.Matches(m));
                var latest = LatestFor(m);
                var versionText = latest?.Version ?? m.DisplayVersion;
                var state = inst == null ? "" : (latest != null && SemVer.Compare(latest.Version, inst.VersionNumber) > 0 ? "  ↑ MAJ" : "  ✓ installé");
                var star = IsFavorite(m) ? "★ " : "";
                var row = new KiwiRow(star + m.Name + state, m.Author, versionText, m.Downloads.ToString("N0"))
                {
                    Tag = m,
                    Checked = _catChecked.Contains(Key(m.SourceId, m.Id))
                };
                _catList.Items.Add(row);
                if (m.Id == selected) selectIndex = _catList.Items.Count - 1;
            }
            _catList.SelectedIndex = selectIndex >= 0 ? selectIndex : (_catList.Items.Count > 0 ? 0 : -1);

            int updates = 0;
            foreach (var m in installed)
            {
                var key = Key(m.Source, m.EffectiveProjectId);
                CatalogVersion? latest = _latestCache.TryGetValue(key, out var cached)
                    ? cached
                    : _catalogResult.Mods.FirstOrDefault(x => x.SourceId.Equals(m.Source, StringComparison.OrdinalIgnoreCase)
                                                              && x.Id.Equals(m.EffectiveProjectId, StringComparison.OrdinalIgnoreCase))?.Latest;
                if (latest != null && SemVer.Compare(latest.Version, m.VersionNumber) > 0) updates++;
            }

            var status = _catalogResult.Message;
            if (_catalogResult.Offline) status += " · hors-ligne";
            if (list.Count != totalBeforeFilters) status += $" · {list.Count}/{totalBeforeFilters} mods";
            if (updates > 0) status += $" · {updates} MAJ dispo";
            if (list.Count > MaxCatalogRows) status += $" · {list.Count} résultats, {MaxCatalogRows} affichés (affine la recherche)";
            _catStatus.Text = status;
        }
        finally { _catList.EndUpdate(); _catList.FillLastColumn(); UpdateCatalogDetails(); UpdateBulkButtons(); }
    }

    private void UpdateCatalogDetails()
    {
        if (_catList.SelectedRow?.Tag is not CatalogMod mod || _catalogResult == null || Game is not { } game)
        {
            _detailsLoadId++;
            _detailsCts?.Cancel();
            _catDetails.Text = "Sélectionne un mod.";
            _catGallery.Clear();
            UpdateDetailsLayout();
            _catMarkdown.Clear("");
            _catInstallBtn.Text = "Installer";
            _catInstallBtn.Enabled = false;
            UpdateFavButton();
            return;
        }

        var source = ModSources.Get(mod.SourceId);
        var latest = LatestFor(mod);
        UpdateFavButton();
        UpdateCatalogHeader(mod, source, latest);

        if (source == null)
        {
            _catGallery.Clear();
            UpdateDetailsLayout();
            _catMarkdown.Clear("Source inconnue.");
            return;
        }

        _detailsCts?.Cancel();
        _detailsCts?.Dispose();
        _detailsCts = new CancellationTokenSource();
        int loadId = ++_detailsLoadId;
        _catGallery.Clear();
        UpdateDetailsLayout();
        _catMarkdown.Clear("Chargement de la description officielle…");
        _ = LoadCatalogDetailsAsync(source, game, mod, latest, loadId, _detailsCts.Token);
    }

    private void UpdateCatalogHeader(CatalogMod mod, IModSource? source, CatalogVersion? latest)
    {
        var installed = CurrentInstalled().FirstOrDefault(m => m.Matches(mod));
        var state = installed == null ? "non installé" : (latest != null && installed.VersionNumber == latest.Version ? "installé ✓" : $"installé en {installed.VersionNumber}");

        var catalog = _catalogResult?.Mods ?? new List<CatalogMod>();
        string deps = "aucune";
        if (latest != null && latest.Dependencies.Count > 0)
        {
            var names = latest.Dependencies.Take(6).Select(d =>
            {
                var id = source?.ResolveDependencyId(catalog, d) ?? d;
                var depMod = catalog.FirstOrDefault(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                if (depMod != null) return depMod.Name;
                if (source?.Id == "thunderstore") return d;
                if (source != null && _depNames.TryGetValue(source.Id + "|" + id, out var dn)) return dn;
                return "#" + id;
            }).ToList();
            deps = string.Join(", ", names);
            if (latest.Dependencies.Count > 6) deps += $" (+{latest.Dependencies.Count - 6})";
        }

        var versionText = latest?.Version ?? (mod.Versions.Count > 0 ? mod.DisplayVersion : "…");
        var compat = latest != null && source != null && Game is { } g ? source.CompatibilityError(g, mod, latest) : null;
        var lines = new List<string>
        {
            $"{mod.Name} — par {(mod.Author.Length > 0 ? mod.Author : "?")}",
            $"Version {versionText} · {state} · {mod.Downloads:N0} téléch.",
            "Dépendances : " + deps
        };
        if (compat != null) lines.Add("⚠ " + compat);
        else if (!string.IsNullOrWhiteSpace(mod.Summary)) lines.Add(mod.Summary.Trim());
        _catDetails.Text = string.Join("\n", lines);

        if (compat != null)
        {
            _catInstallBtn.Text = "Incompatible avec ce jeu";
            _catInstallBtn.Enabled = false;
        }
        else
        {
            _catInstallBtn.Enabled = true;
            _catInstallBtn.Text = installed == null ? "Installer" : (latest != null && installed.VersionNumber == latest.Version ? "Réinstaller" : "Mettre à jour");
        }
    }

    private async Task LoadCatalogDetailsAsync(IModSource source, GameConfig game, CatalogMod mod, CatalogVersion? latest, int loadId, CancellationToken ct)
    {
        try
        {
            if (latest == null && mod.Latest == null)
            {
                // Modrinth / CurseForge : les versions ne sont pas dans le listing, on les charge a la selection.
                await EnsureVersionsAsync(mod, source, game);
                if (loadId != _detailsLoadId || ct.IsCancellationRequested || IsDisposed) return;
                latest = LatestFor(mod);
                UpdateCatalogRow(mod);
                UpdateCatalogHeader(mod, source, latest);
            }
            if (latest != null && latest.Dependencies.Count > 0 && source.Id != "thunderstore")
                await ResolveDependencyNamesAsync(source, game, mod, latest, loadId);
            if (loadId != _detailsLoadId || ct.IsCancellationRequested || IsDisposed) return;
            var details = await source.GetDetailsAsync(game, mod, latest, ct);
            if (loadId != _detailsLoadId || ct.IsCancellationRequested || IsDisposed) return;
            _catGallery.SetImages(details.Images);
            UpdateDetailsLayout();
            await _catMarkdown.LoadAsync(_ => Task.FromResult(details.Markdown ?? ""), "");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (loadId != _detailsLoadId || IsDisposed) return;
            AppPaths.Log($"Description {mod.SourceId}/{mod.Id} : {ex.Message}");
            var fallback = string.IsNullOrWhiteSpace(mod.Summary) ? "Description indisponible : " + ex.Message : mod.Summary;
            await _catMarkdown.LoadAsync(_ => Task.FromResult(fallback), "");
        }
    }

    private readonly Dictionary<string, string> _depNames = new(StringComparer.OrdinalIgnoreCase);

    private async Task ResolveDependencyNamesAsync(IModSource source, GameConfig game, CatalogMod mod, CatalogVersion latest, int loadId)
    {
        var catalog = _catalogResult?.Mods ?? new List<CatalogMod>();
        bool changed = false;
        foreach (var raw in latest.Dependencies.Take(6))
        {
            var id = source.ResolveDependencyId(catalog, raw);
            if (catalog.Any(x => x.Id.Equals(id, StringComparison.OrdinalIgnoreCase))) continue;
            var k = source.Id + "|" + id;
            if (_depNames.ContainsKey(k)) continue;
            string? name = null;
            try
            {
                // Identifiant de dependance direct (CurseForge) : on demande le nom du mod.
                name = !string.IsNullOrEmpty(id) && id.All(char.IsDigit) ? (await source.GetModAsync(game, id))?.Name : null;
            }
            catch (Exception ex) { AppPaths.Log("Dependance " + id + " : " + ex.Message); }
            if (loadId != _detailsLoadId || IsDisposed) return;
            _depNames[k] = string.IsNullOrWhiteSpace(name) ? "#" + id : name!;
            changed = true;
        }
        if (changed) UpdateCatalogHeader(mod, source, LatestFor(mod));
    }

    private Task EnsureVersionsAsync(CatalogMod mod, IModSource source, GameConfig game)
    {
        if (mod.Versions.Count > 0 || mod.Latest != null) return Task.CompletedTask;
        var k = Key(mod.SourceId, mod.Id);
        if (_latestCache.ContainsKey(k)) return Task.CompletedTask;
        if (_versionLoads.TryGetValue(k, out var running)) return running;
        var task = FetchVersionsAsync(mod, source, game, k);
        _versionLoads[k] = task;
        return task;
    }

    private async Task FetchVersionsAsync(CatalogMod mod, IModSource source, GameConfig game, string k)
    {
        try
        {
            await source.GetVersionsAsync(game, mod, CancellationToken.None);
            _latestCache[k] = mod.Latest;
        }
        catch (Exception ex)
        {
            AppPaths.Log($"Versions {mod.SourceId}/{mod.Id} : {ex.Message}");
            _latestCache[k] = null;
        }
        finally { _versionLoads.Remove(k); }
    }

    private void UpdateCatalogRow(CatalogMod mod)
    {
        var installed = CurrentInstalled().FirstOrDefault(i => i.Matches(mod));
        var latest = LatestFor(mod);
        var versionText = latest?.Version ?? mod.DisplayVersion;
        var state = installed == null ? "" : (latest != null && SemVer.Compare(latest.Version, installed.VersionNumber) > 0 ? "  ↑ MAJ" : "  ✓ installé");
        for (int i = 0; i < _catList.Items.Count; i++)
        {
            var row = _catList.Items[i];
            if (!ReferenceEquals(row.Tag, mod)) continue;
            if (row.Cells.Length > 2)
            {
                row.Cells[0] = mod.Name + state;
                row.Cells[2] = versionText;
            }
            break;
        }
        _catList.Invalidate();
    }

    // ---- Favoris, selection en lot ----

    private static string FavKey(CatalogMod m) => Key(m.SourceId, m.Id);

    private bool IsFavorite(CatalogMod m) => _settings.Favorites.Contains(FavKey(m), StringComparer.OrdinalIgnoreCase);

    private void UpdateFavButton()
    {
        var selectedMod = _catList.SelectedRow?.Tag as CatalogMod;
        bool fav = selectedMod != null && IsFavorite(selectedMod);
        _catFavBtn.Enabled = selectedMod != null;
        _catFavBtn.Text = fav ? "★" : "☆";
        _catFavBtn.Tag = fav ? "accent" : null;
        _catFavBtn.Invalidate();
    }

    private void ToggleFavorite()
    {
        if (_catList.SelectedRow?.Tag is not CatalogMod mod) return;
        var key = FavKey(mod);
        int idx = _settings.Favorites.FindIndex(f => f.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) _settings.Favorites.RemoveAt(idx);
        else _settings.Favorites.Add(key);
        SettingsStore.Save(_settings);
        PopulateCatalog();
    }

    private void SyncCatalogChecked()
    {
        _catChecked.Clear();
        foreach (var r in _catList.CheckedRows)
            if (r.Tag is CatalogMod m) _catChecked.Add(Key(m.SourceId, m.Id));
        UpdateBulkButtons();
    }

    private void UpdateBulkButtons()
    {
        bool has = _catChecked.Count > 0;
        _catInstallSelBtn.Text = $"Installer ({_catChecked.Count})";
        _catInstallSelBtn.Enabled = has;
        _catInstallSelBtn.Tag = has ? "accent" : null;
        _catInstallSelBtn.Invalidate();
    }

    private void SelectCatalogMod(CatalogMod mod)
    {
        SelectPage(TabCatalog);
        for (int i = 0; i < _catList.Items.Count; i++)
        {
            if (_catList.Items[i].Tag is CatalogMod m && m.SourceId.Equals(mod.SourceId, StringComparison.OrdinalIgnoreCase) && m.Id.Equals(mod.Id, StringComparison.OrdinalIgnoreCase))
            {
                _catList.SelectedIndex = i;
                break;
            }
        }
    }

    private void SelectInstalledMod(InstalledMod mod)
    {
        SelectPage(TabInstalled);
        for (int i = 0; i < _instList.Items.Count; i++)
        {
            if (_instList.Items[i].Tag is InstalledMod m && m.Source.Equals(mod.Source, StringComparison.OrdinalIgnoreCase) && m.FullName.Equals(mod.FullName, StringComparison.OrdinalIgnoreCase))
            {
                _instList.SelectedIndex = i;
                break;
            }
        }
    }

    private async Task InstallCheckedAsync()
    {
        if (_busy || Game is not { } game || _catalogResult == null) return;
        var mods = _catalogResult.Mods.Where(m => _catChecked.Contains(Key(m.SourceId, m.Id))).ToList();
        if (mods.Count == 0) return;
        var profileDir = EnsureProfileDir();
        if (profileDir == null) { _catStatus.Text = "Choisis un profil d'abord."; return; }
        if (mods.Count > 1 && !ConfirmDialog.Show(this, "Installer la sélection",
                $"Installer {mods.Count} mods (et leurs dépendances) dans le profil « {Path.GetFileName(profileDir)} » ?", "Installer"))
            return;

        try
        {
            _busy = true;
            var catalogMods = _catalogResult.Mods;
            var progress = new Progress<string>(s => { if (_busy) _catStatus.Text = s; });
            var percent = new Progress<double>(p => SetInstallProgress(p));
            _catProgress.Value = 0; _catProgress.Visible = true;
            _instProgress.Value = 0; _instProgress.Visible = true;
            var errors = new List<string>();
            int ok = 0;
            foreach (var mod in mods)
            {
                try
                {
                    var source = ModSources.Get(mod.SourceId);
                    if (source == null) continue;
                    var compat = source.CompatibilityError(game, mod, mod.Latest);
                    if (compat != null) { errors.Add($"{mod.Name} : {compat}"); continue; }
                    _catStatus.Text = $"Installation de {mod.Name}…";
                    await ModManager.InstallAsync(game, profileDir, source, catalogMods, mod, progress, default, percent);
                    ok++;
                }
                catch (Exception ex)
                {
                    errors.Add($"{mod.Name} : {ex.Message}");
                    AppPaths.Log("Installation lot : " + ex);
                }
            }
            if (errors.Count > 0) ConfirmDialog.Message(this, "Installation partielle", string.Join("\n", errors));
            PopulateCatalog();
            RefreshInstalled();
            UpdateCatalogDetails();
            // Message final apres le rafraichissement du catalogue (qui reecrit le statut).
            _catStatus.Text = errors.Count == 0
                ? $"Installation terminée : {ok} mod(s)."
                : $"{ok} installé(s), {errors.Count} erreur(s) : " + string.Join(" | ", errors);
        }
        finally
        {
            _busy = false;
            _catProgress.Visible = false;
            _instProgress.Visible = false;
        }
    }

    private async Task InstallSelectedAsync()
    {
        if (_busy || Game is not { } game) return;
        if (_catalogResult == null || _catList.SelectedRow?.Tag is not CatalogMod mod) return;
        var source = ModSources.Get(mod.SourceId);
        if (source == null) return;
        var profileDir = EnsureProfileDir();
        if (profileDir == null) { _catStatus.Text = "Choisis un profil d'abord."; return; }

        try
        {
            _busy = true;
            var catalogMods = _catalogResult.Mods;
            if (mod.Latest == null)
            {
                _catStatus.Text = $"Récupération des versions de {mod.Name}…";
                _latestCache.Remove(Key(mod.SourceId, mod.Id));
                await EnsureVersionsAsync(mod, source, game);
                if (mod.Latest != null) _latestCache[Key(mod.SourceId, mod.Id)] = mod.Latest;
                UpdateCatalogRow(mod);
            }
            var latest = LatestFor(mod);
            if (latest == null) { _catStatus.Text = $"Aucune version compatible trouvée pour {mod.Name}."; return; }
            var compat = latest != null ? source.CompatibilityError(game, mod, latest) : null;
            if (compat != null) { _catStatus.Text = compat; return; }
            var progress = new Progress<string>(s => { if (_busy) _catStatus.Text = s; });
            var percent = new Progress<double>(p => SetInstallProgress(p));
            _catProgress.Value = 0; _catProgress.Visible = true;
            _instProgress.Value = 0; _instProgress.Visible = true;
            var done = await ModManager.InstallAsync(game, profileDir, source, catalogMods, mod, progress, default, percent);
            PopulateCatalog();
            RefreshInstalled();
            UpdateCatalogDetails();
            _catStatus.Text = "Installé : " + string.Join(", ", done);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Installation : " + ex);
            _catStatus.Text = "Erreur : " + ex.Message;
            ConfirmDialog.Message(this, "Installation impossible", ex.Message);
        }
        finally
        {
            _busy = false;
            _catProgress.Visible = false;
            _instProgress.Visible = false;
        }
    }

    private void SetInstallProgress(double p)
    {
        _catProgress.Value = p;
        _instProgress.Value = p;
    }

    private async Task UpdateAllAsync()
    {
        if (_busy || Game is not { } game) return;
        var profileDir = EnsureProfileDir();
        if (profileDir == null) { _instStatus.Text = "Choisis un profil d'abord."; return; }

        // Charge le catalogue s'il ne l'est pas deja (necessaire pour connaitre les dernieres versions Thunderstore).
        if (_catalogResult == null || _catalogGameKey != game.Key)
        {
            var sources = ModSources.ForGame(game);
            if (sources.Count > 0) await LoadCatalogAsync(false);
        }

        try
        {
            _busy = true;
            _instStatus.Text = "Recherche des mises à jour…";
            var installed = InstalledStore.Load(profileDir);
            var targets = new List<(InstalledMod Mod, IModSource Source, CatalogMod CatalogMod)>();
            foreach (var m in installed)
            {
                if (m.Source == "local") continue;
                var src = ModSources.Get(m.Source);
                if (src == null || !src.Supports(game)) continue;
                var catalogMod = _catalogResult != null && _catalogSourceId == src.Id
                    ? _catalogResult.Mods.FirstOrDefault(x => x.Id.Equals(m.EffectiveProjectId, StringComparison.OrdinalIgnoreCase))
                    : null;
                catalogMod ??= await src.GetModAsync(game, m.EffectiveProjectId);
                if (catalogMod == null) continue;
                var latest = await src.GetLatestVersionAsync(game, catalogMod);
                if (latest == null) continue;
                _latestCache[Key(src.Id, catalogMod.Id)] = latest;
                if (SemVer.Compare(latest.Version, m.VersionNumber) > 0) targets.Add((m, src, catalogMod));
            }
            if (targets.Count == 0) { _instStatus.Text = "Tout est à jour."; return; }

            var progress = new Progress<string>(s => { if (_busy) _instStatus.Text = s; });
            var percent = new Progress<double>(p => SetInstallProgress(p));
            _catProgress.Value = 0; _catProgress.Visible = true;
            _instProgress.Value = 0; _instProgress.Visible = true;
            var errors = new List<string>();
            foreach (var (mod, src, catalogMod) in targets)
            {
                try
                {
                    var list = _catalogResult != null && _catalogSourceId == src.Id ? _catalogResult.Mods : new List<CatalogMod> { catalogMod };
                    await ModManager.InstallAsync(game, profileDir, src, list, catalogMod, progress, default, percent);
                }
                catch (Exception ex) { errors.Add($"{mod.Name}: {ex.Message}"); AppPaths.Log("MàJ : " + ex); }
            }
            _instStatus.Text = errors.Count == 0 ? $"Mise à jour terminée ({targets.Count})." : "Erreurs : " + string.Join(" | ", errors);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Mise à jour : " + ex);
            _instStatus.Text = "Erreur : " + ex.Message;
        }
        finally
        {
            _busy = false;
            _catProgress.Visible = false;
            _instProgress.Visible = false;
            RefreshInstalled();
            PopulateCatalog();
        }
    }

    private List<InstalledMod> CurrentInstalled()
    {
        var dir = SelectedProfileDir();
        return dir == null ? new() : InstalledStore.Load(dir);
    }

    private void RefreshInstalled()
    {
        var dir = SelectedProfileDir();
        _instList.BeginUpdate();
        try
        {
            var selected = _instList.SelectedRow?.Tag as InstalledMod;
            _instList.Items.Clear();
            if (dir == null)
            {
                _instStatus.Text = "Aucun profil sélectionné.";
                return;
            }

            var mods = InstalledStore.Load(dir);
            if (_catalogResult != null && _catalogSourceId != null)
            {
                foreach (var m in mods)
                {
                    if (!m.Source.Equals(_catalogSourceId, StringComparison.OrdinalIgnoreCase)) continue;
                    var cm = _catalogResult.Mods.FirstOrDefault(x => x.Id.Equals(m.EffectiveProjectId, StringComparison.OrdinalIgnoreCase));
                    if (cm?.Latest != null) _latestCache[Key(m.Source, m.EffectiveProjectId)] = cm.Latest;
                }
            }

            // Nettoie la selection en lot des mods qui ne sont plus installes.
            var present = new HashSet<string>(mods.Select(m => Key(m.Source, m.EffectiveProjectId)), StringComparer.OrdinalIgnoreCase);
            _instChecked.RemoveWhere(k => !present.Contains(k));

            var pending = new List<(IModSource Source, InstalledMod Mod, CatalogMod CatalogMod)>();
            int selectIndex = -1;
            foreach (var m in mods.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase))
            {
                string latestText;
                if (m.Source == "local") latestText = "-";
                else
                {
                    var k = Key(m.Source, m.EffectiveProjectId);
                    if (_latestCache.TryGetValue(k, out var latest))
                    {
                        if (latest == null) latestText = "?";
                        else latestText = SemVer.Compare(latest.Version, m.VersionNumber) > 0 ? latest.Version + " ↑" : "à jour";
                    }
                    else
                    {
                        latestText = "…";
                        var src = ModSources.Get(m.Source);
                        if (src != null && Game is { } g && src.Supports(g) && _fetchingLatest.Add(k))
                        {
                            var catalogMod = _catalogResult != null && _catalogSourceId == src.Id
                                ? _catalogResult.Mods.FirstOrDefault(x => x.Id.Equals(m.EffectiveProjectId, StringComparison.OrdinalIgnoreCase))
                                : null;
                            if (catalogMod == null && src.Id != "thunderstore")
                                catalogMod = new CatalogMod { SourceId = src.Id, Id = m.EffectiveProjectId, Name = m.Name };
                            if (catalogMod != null) pending.Add((src, m, catalogMod));
                            else { _latestCache[k] = null; _fetchingLatest.Remove(k); latestText = "?"; }
                        }
                    }
                }
                _instList.Items.Add(new KiwiRow(m.Name, m.VersionNumber, latestText, m.Enabled ? "Oui" : "Non", ModSources.DisplayName(m.Source))
                {
                    Tag = m,
                    Checked = _instChecked.Contains(Key(m.Source, m.EffectiveProjectId))
                });
                if (selected != null && m.FullName == selected.FullName && m.Source == selected.Source) selectIndex = _instList.Items.Count - 1;
            }
            _instList.SelectedIndex = selectIndex;
            _instStatus.Text = mods.Count == 0
                ? "Aucun mod installé dans ce profil. Utilise l'onglet Catalogue ou Mods locaux."
                : $"{mods.Count} mod(s) dans le profil — {mods.Count(m => m.Enabled)} actif(s).";
            if (pending.Count > 0) _ = FetchLatestAsync(pending, dir);
        }
        finally { _instList.EndUpdate(); _instList.FillLastColumn(); UpdateInstalledButtons(); }
    }

    private async Task FetchLatestAsync(List<(IModSource Source, InstalledMod Mod, CatalogMod CatalogMod)> pending, string profileDir)
    {
        if (Game is not { } game) return;
        foreach (var (src, mod, catalogMod) in pending)
        {
            var k = Key(src.Id, mod.EffectiveProjectId);
            try
            {
                var latest = await src.GetLatestVersionAsync(game, catalogMod);
                _latestCache[k] = latest;
            }
            catch (Exception ex)
            {
                AppPaths.Log("Derniere version " + mod.Name + " : " + ex.Message);
                _latestCache[k] = null;
            }
            finally { _fetchingLatest.Remove(k); }
        }
        if (!IsDisposed && SelectedProfileDir() == profileDir) RefreshInstalled();
    }

    private void SyncInstalledChecked()
    {
        _instChecked.Clear();
        foreach (var r in _instList.CheckedRows)
            if (r.Tag is InstalledMod m) _instChecked.Add(Key(m.Source, m.EffectiveProjectId));
    }

    /// <summary>Cibles des actions : lignes cochees si il y en a, sinon la ligne selectionnee.</summary>
    private List<InstalledMod> InstalledTargets()
    {
        var checkedMods = _instList.CheckedRows.Select(r => r.Tag).OfType<InstalledMod>().ToList();
        if (checkedMods.Count > 0) return checkedMods;
        return SelectedInstalled() is { } one ? new List<InstalledMod> { one } : new List<InstalledMod>();
    }

    private void UpdateInstalledButtons()
    {
        var targets = InstalledTargets();
        int n = targets.Count;
        bool allEnabled = n > 0 && targets.All(m => m.Enabled);
        _instToggleBtn.Enabled = n > 0;
        _instToggleBtn.Text = n > 1
            ? (allEnabled ? $"Désactiver la sélection ({n})" : $"Activer la sélection ({n})")
            : (n == 1 && !targets[0].Enabled ? "Activer" : "Désactiver");
        _instUninstallBtn.Enabled = n > 0;
        _instUninstallBtn.Text = n > 1 ? $"Désinstaller la sélection ({n})" : "Désinstaller";
        _instSelectAllBtn.Text = _instList.Items.Count > 0 && _instList.CheckedRows.Count == _instList.Items.Count
            ? "Tout désélectionner"
            : "Tout sélectionner";
        _instSelectAllBtn.Enabled = _instList.Items.Count > 0;
    }

    private InstalledMod? SelectedInstalled() => _instList.SelectedRow?.Tag as InstalledMod;

    private void ToggleSelected()
    {
        var dir = SelectedProfileDir();
        var targets = InstalledTargets();
        if (dir == null || targets.Count == 0) return;
        try
        {
            bool newState = !targets.All(m => m.Enabled); // tout actif -> desactiver ; sinon activer
            foreach (var mod in targets) ModManager.SetEnabled(dir, mod, newState);
            var label = targets.Count == 1 ? targets[0].Name : $"{targets.Count} mods";
            RefreshInstalled();
            _instStatus.Text = newState ? $"Activé : {label}" : $"Désactivé : {label}";
        }
        catch (Exception ex) { _instStatus.Text = "Erreur : " + ex.Message; }
    }

    private void UninstallSelected()
    {
        var dir = SelectedProfileDir();
        var targets = InstalledTargets();
        if (dir == null || targets.Count == 0) return;
        var message = targets.Count == 1
            ? $"Désinstaller « {targets[0].Name} » du profil ?\nSes fichiers seront supprimés du profil."
            : $"Désinstaller {targets.Count} mods du profil ?\nLeurs fichiers seront supprimés du profil.";
        if (!ConfirmDialog.Show(this, "Désinstaller", message, "Désinstaller", danger: true)) return;
        try
        {
            var errors = new List<string>();
            foreach (var mod in targets)
            {
                try { ModManager.Uninstall(dir, mod); }
                catch (Exception ex) { errors.Add($"{mod.Name} : {ex.Message}"); }
            }
            foreach (var key in targets.Select(m => Key(m.Source, m.EffectiveProjectId))) _instChecked.Remove(key);
            RefreshInstalled();
            PopulateCatalog();
            _instStatus.Text = errors.Count == 0
                ? (targets.Count == 1 ? $"Désinstallé : {targets[0].Name}" : $"{targets.Count} mods désinstallés.")
                : "Erreur : " + string.Join(" | ", errors);
        }
        catch (Exception ex) { _instStatus.Text = "Erreur : " + ex.Message; }
    }

    private void ImportLocalFile()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Importer un mod local",
            Filter = "Mods (*.zip;*.dll;*.jar)|*.zip;*.dll;*.jar|Tous les fichiers|*.*"
        };
        if (dialog.ShowDialog(this) == DialogResult.OK) ImportLocalPaths(new[] { dialog.FileName });
    }

    private void ImportLocalFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "Dossier du mod (contenant BepInEx\\, mods\\ ou les .dll)" };
        if (dialog.ShowDialog(this) == DialogResult.OK) ImportLocalPaths(new[] { dialog.SelectedPath });
    }

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private void OnDragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths) ImportLocalPaths(paths);
    }

    private async void ImportLocalPaths(IEnumerable<string> paths)
    {
        if (_busy) return;
        var dir = EnsureProfileDir();
        if (dir == null || Game is not { } game) { _localStatus.Text = "Choisis un profil d'abord."; return; }

        try
        {
            _busy = true;
            var layout = Loaders.For(game);
            var results = new List<string>();
            foreach (var path in paths)
            {
                _localStatus.Text = "Import de " + Path.GetFileName(path) + "…";
                var mod = await Task.Run(() => ModManager.ImportLocal(dir, path, layout));
                results.Add($"{mod.Name} ({mod.Files.Count} fichier(s))");
            }
            _localStatus.Text = "Importé : " + string.Join(", ", results);
        }
        catch (Exception ex)
        {
            AppPaths.Log("Import local : " + ex);
            _localStatus.Text = "Erreur : " + ex.Message;
        }
        finally
        {
            _busy = false;
            RefreshInstalled();
        }
    }

    private void ExportProfile()
    {
        var dir = SelectedProfileDir();
        if (dir == null) { _localStatus.Text = "Choisis un profil d'abord."; return; }
        using var dialog = new SaveFileDialog
        {
            Title = "Exporter le profil",
            Filter = "Archive zip|*.zip",
            FileName = (Game?.Key ?? "profil") + "-" + Path.GetFileName(dir) + ".zip"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            ModManager.ExportProfile(dir, dialog.FileName);
            _localStatus.Text = "Profil exporté : " + dialog.FileName;
        }
        catch (Exception ex) { _localStatus.Text = "Erreur : " + ex.Message; }
    }

    private void ImportProfile()
    {
        if (Game is not { } game) return;
        using var dialog = new OpenFileDialog { Title = "Importer un profil", Filter = "Archive zip|*.zip" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        var suggested = Path.GetFileNameWithoutExtension(dialog.FileName);
        var name = Prompt.Show("Importer un profil", "Nom du nouveau profil :", suggested);
        if (name == null) return;
        name = name.Trim();
        var error = ProfileManager.ValidateName(name);
        if (error != null) { _localStatus.Text = error; ConfirmDialog.Message(this, "Nom de profil invalide", error); return; }
        if (Directory.Exists(ProfileManager.Dir(game, name))) { _localStatus.Text = "Ce profil existe déjà."; return; }

        try
        {
            ModManager.ImportProfile(dialog.FileName, ProfileManager.Dir(game, name));
            game.LastProfile = name;
            SettingsStore.Save(_settings);
            RefreshProfiles();
            _localStatus.Text = "Profil importé : " + name;
        }
        catch (Exception ex) { _localStatus.Text = "Erreur : " + ex.Message; }
    }

    private void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }); } catch { }
    }
}
