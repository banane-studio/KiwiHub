import { useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import {
  AlertTriangle,
  ArrowLeft,
  ArrowUpCircle,
  Check,
  ChevronDown,
  ChevronLeft,
  ChevronRight,
  Download,
  ExternalLink,
  FileText,
  History,
  Image as ImageIcon,
  PackageCheck,
  RefreshCw,
  Search,
  X
} from "lucide-react";
import { call } from "./bridge";
import type { CatalogCapabilities, CatalogCategoryOption, CatalogItem, CatalogPayload, CatalogSearchRequest, GameInfo, InstalledItem, ModDetailsPayload, UpdateInfo } from "./types";
import { Checkbox, EmptyState, Markdown, ModIcon, SourceBadge, Spinner, StarButton, cn, external, fmtDate, fmtDateShort, fmtNum, fmtSize, modKey, Fold } from "./lib";

export interface CatalogPageProps {
  game: GameInfo;
  profile: string | null;
  installed: InstalledItem[];
  updates: UpdateInfo[];
  favorites: string[];
  catalog: CatalogPayload | null;
  loading: boolean;
  error: string | null;
  sourceId: string;
  installing: boolean;
  selectedModId: string | null;
  onSelectMod: (id: string | null) => void;
  focusSearchSignal: number;
  onSourceChange: (id: string) => void;
  onReload: (force: boolean) => void;
  onToggleFavorite: (sourceId: string, modId: string) => void;
  onInstall: (sourceId: string, modIds: string[]) => Promise<void>;
  onInstallVersion: (sourceId: string, modId: string, version: string) => Promise<void>;
  onSaveCollection: (modIds: string[]) => void;
  onPreload: (modIds: string[]) => void;
  onOpenGameEdit: () => void;
  onGoInstalled: () => void;
  onSearch?: (req: CatalogSearchRequest, append?: boolean) => void;
  onOpenSettings?: () => void;
}

export default function CatalogPage(props: CatalogPageProps) {
  const { game, catalog, selectedModId } = props;
  const selected = selectedModId && catalog ? catalog.mods.find((m) => m.id.toLowerCase() === selectedModId.toLowerCase()) ?? null : null;

  if (game.sources.length === 0) {
    return (
      <div className="card">
        <EmptyState
          pose={2}
          title="Aucun catalogue pour ce jeu"
          text="Ce jeu n'a pas de communauté de mods associée. Ajoute une communauté Thunderstore dans les réglages du jeu, ou utilise les mods locaux."
        >
          <button className="btn btn-primary" onClick={props.onOpenGameEdit}>
            Modifier le jeu
          </button>
        </EmptyState>
      </div>
    );
  }

  if (selected) {
    return <ModDetail key={selected.sourceId + "|" + selected.id} {...props} mod={selected} onBack={() => props.onSelectMod(null)} />;
  }
  return <CatalogList {...props} onSelect={(m) => props.onSelectMod(m.id)} />;
}

const selectClass = "input h-8 text-[12.5px] rounded-[9px] cursor-pointer";

function CategoryMenu({
  options,
  selected,
  exclude,
  caps,
  onSelectedChange,
  onExcludeChange
}: {
  options: CatalogCategoryOption[];
  selected: string[];
  exclude: boolean;
  caps?: CatalogCapabilities;
  onSelectedChange: (values: string[]) => void;
  onExcludeChange: (value: boolean) => void;
}) {
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState("");
  const rootRef = useRef<HTMLDivElement>(null);
  const disabled = caps ? !caps.categories : false;
  const excludeDisabled = caps ? !caps.excludeCategories : false;
  const max = caps?.maxCategories ?? 0;
  const atLimit = max > 0 && selected.length >= max;

  useEffect(() => {
    if (!open) return;
    const onDoc = (e: MouseEvent) => {
      if (rootRef.current && !rootRef.current.contains(e.target as Node)) setOpen(false);
    };
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        e.stopPropagation();
        setOpen(false);
      }
    };
    document.addEventListener("mousedown", onDoc);
    window.addEventListener("keydown", onKey, true);
    return () => {
      document.removeEventListener("mousedown", onDoc);
      window.removeEventListener("keydown", onKey, true);
    };
  }, [open]);

  useEffect(() => {
    if (!open) setQuery("");
  }, [open]);

  const visibleOptions = useMemo(() => {
    const q = Fold(query.trim());
    if (!q) return options;
    return options.filter((o) => Fold(`${o.name} ${o.id}`).includes(q));
  }, [options, query]);

  const toggle = (id: string) => {
    if (selected.includes(id)) {
      onSelectedChange(selected.filter((x) => x !== id));
      return;
    }
    if (atLimit) return;
    onSelectedChange([...selected, id]);
  };

  const buttonTitle = disabled
    ? "Catégories non prises en charge par cette source"
    : max > 0
      ? `Catégories (max ${max})`
      : "Catégories";

  return (
    <div className="relative" ref={rootRef}>
      <button
        type="button"
        data-category-filter
        disabled={disabled}
        title={buttonTitle}
        onClick={() => setOpen((v) => !v)}
        className={cn(selectClass, "w-[178px] flex items-center justify-between gap-2 text-left", disabled && "opacity-45 cursor-default")}
      >
        <span className={cn("truncate", selected.length === 0 && "text-muted")}>
          {selected.length === 0 ? "Catégories" : `${selected.length} catégorie${selected.length > 1 ? "s" : ""}${exclude ? " exclue" : ""}${selected.length > 1 && exclude ? "s" : ""}`}
        </span>
        <ChevronDown size={14} className={cn("shrink-0 text-muted transition-transform", open && "rotate-180")} />
      </button>
      {open && (
        <div
          data-category-menu
          className="absolute left-0 top-[calc(100%+8px)] z-40 w-[292px] rounded-[15px] border border-line-strong bg-[#141922] shadow-2xl shadow-black/60 p-2 anim-pop"
        >
          {options.length > 10 && (
            <div className="relative mb-1.5">
              <Search size={13} className="absolute left-2.5 top-1/2 -translate-y-1/2 text-faint pointer-events-none" />
              <input
                data-category-search
                autoFocus
                value={query}
                onChange={(e) => setQuery(e.target.value)}
                placeholder="Rechercher une catégorie…"
                className="input h-8 pl-8 pr-2 text-[12px]"
                spellCheck={false}
              />
            </div>
          )}
          <div className="max-h-[232px] overflow-y-auto -mr-0.5 pr-0.5">
            {visibleOptions.length === 0 ? (
              <div className="px-2.5 py-3 text-[12px] text-faint text-center">Aucune catégorie trouvée</div>
            ) : (
              visibleOptions.map((o) => {
                const checked = selected.includes(o.id);
                const blocked = !checked && atLimit;
                return (
                  <button
                    key={o.id}
                    type="button"
                    role="menuitemcheckbox"
                    aria-checked={checked}
                    data-category-option={o.id}
                    disabled={blocked}
                    onClick={() => toggle(o.id)}
                    className={cn(
                      "w-full flex items-center gap-2.5 px-2 py-1.5 rounded-[9px] text-left text-[12px] transition-colors",
                      checked ? "bg-kiwi/[0.1] text-ink" : "text-ink-soft hover:bg-white/[0.05] hover:text-ink",
                      blocked && "opacity-40 cursor-default"
                    )}
                  >
                    <span className={cn(
                      "w-[16px] h-[16px] rounded-[5px] border flex items-center justify-center shrink-0 transition-colors",
                      checked ? "bg-kiwi border-kiwi text-kiwi-ink" : "border-line-strong bg-white/[0.04] text-transparent"
                    )}>
                      <Check size={11} strokeWidth={3.2} />
                    </span>
                    <span className="truncate flex-1">{o.name}</span>
                  </button>
                );
              })
            )}
          </div>
          {max > 0 && (
            <div className="text-[10.5px] text-faint px-2 pt-1.5">{selected.length}/{max} catégories maximum</div>
          )}
          <div className="mt-2 pt-2 border-t border-line">
            <button
              type="button"
              role="switch"
              aria-checked={exclude}
              data-category-exclude
              disabled={excludeDisabled}
              onClick={() => onExcludeChange(!exclude)}
              title={excludeDisabled ? "Exclusion non prise en charge par cette source" : "Exclure les catégories sélectionnées"}
              className={cn(
                "w-full flex items-start gap-2.5 px-2 py-1.5 rounded-[9px] text-left transition-colors hover:bg-white/[0.05]",
                excludeDisabled && "opacity-45 cursor-default"
              )}
            >
              <span className={cn(
                "mt-0.5 w-[16px] h-[16px] rounded-[5px] border flex items-center justify-center shrink-0 transition-colors",
                exclude ? "bg-kiwi border-kiwi text-kiwi-ink" : "border-line-strong bg-white/[0.04] text-transparent"
              )}>
                <Check size={11} strokeWidth={3.2} />
              </span>
              <span className="min-w-0 flex-1">
                <span className="block text-[12px] font-semibold text-ink">Exclure les catégories sélectionnées</span>
                <span className="block text-[10.5px] text-faint mt-0.5 leading-relaxed">
                  {excludeDisabled
                    ? "Non disponible pour cette source"
                    : exclude
                      ? "Les mods de ces catégories sont masqués."
                      : "Les mods de ces catégories sont inclus ; les autres restent visibles."}
                </span>
              </span>
            </button>
          </div>
          <div className="flex items-center justify-between mt-2 px-1">
            <button
              type="button"
              className="text-[11.5px] text-muted hover:text-ink disabled:opacity-40 disabled:cursor-default"
              disabled={selected.length === 0}
              onClick={() => onSelectedChange([])}
            >
              Tout décocher
            </button>
            <button type="button" className="btn btn-sm h-7" onClick={() => setOpen(false)}>Fermer</button>
          </div>
        </div>
      )}
    </div>
  );
}

function CatalogList(props: CatalogPageProps & { onSelect: (m: CatalogItem) => void }) {
  const { game, catalog, loading, error, installed, updates, favorites, sourceId, installing, onSourceChange, onReload, onToggleFavorite, onInstall, onSaveCollection, onPreload, onSelect, focusSearchSignal } = props;
  const searchRef = useRef<HTMLInputElement>(null);
  const [q, setQ] = useState("");
  const [onlyServer, setOnlyServer] = useState(false);
  const [previewMod, setPreviewMod] = useState<CatalogItem | null>(null);

  useEffect(() => {
    if (focusSearchSignal > 0) {
      searchRef.current?.focus();
      searchRef.current?.select();
    }
  }, [focusSearchSignal]);
  const [sort, setSort] = useState<"downloads" | "name" | "updated" | "newest">("downloads");
  const [category, setCategory] = useState("all");
  const [version, setVersion] = useState("all");
  const [author, setAuthor] = useState("all");
  const [status, setStatus] = useState<"all" | "installed" | "notInstalled" | "updates" | "favorites">("all");
  const [hideDeprecated, setHideDeprecated] = useState(true);
  const [hideNsfw, setHideNsfw] = useState(true);
  const [hideIncompat, setHideIncompat] = useState(true);
  const [checked, setChecked] = useState<Set<string>>(new Set());
  const [visible, setVisible] = useState(60);
  const [sortDesc, setSortDesc] = useState(true);
  const [multiCats, setMultiCats] = useState<string[]>([]);
  const [excludeCats, setExcludeCats] = useState(false);
  const [loader, setLoader] = useState("");
  const [contentType, setContentType] = useState("");
  const [minDownloads, setMinDownloads] = useState("");
  const [freshness, setFreshness] = useState("0");
  const [presetName, setPresetName] = useState("");
  const [presets, setPresets] = useState<Record<string, CatalogSearchRequest>>(() => { try { return JSON.parse(localStorage.getItem("kiwihub.discover.presets") || "{}"); } catch { return {}; } });
  const searchInit = useRef(false);
  const lastReq = useRef("");
  const scopeRef = useRef(`${game.key}|${sourceId}`);

  const mods = useMemo(() => catalog?.mods ?? [], [catalog]);
  const installedKeys = useMemo(() => new Set(installed.map((i) => modKey(i.source, i.projectId))), [installed]);
  const installedMap = useMemo(() => new Map(installed.map((i) => [modKey(i.source, i.projectId), i])), [installed]);
  const updateMap = useMemo(() => new Map(updates.map((u) => [modKey(u.source, u.projectId), u.latestVersion])), [updates]);
  const favoriteSet = useMemo(() => new Set(favorites.map((f) => f.toLowerCase())), [favorites]);

  const categories = useMemo(() => Array.from(new Set(mods.flatMap((m) => m.categories).filter(Boolean))).sort((a, b) => a.localeCompare(b, "fr")), [mods]);
  const versions = useMemo(() => Array.from(new Set(mods.flatMap((m) => m.gameVersions).filter(Boolean))).sort((a, b) => b.localeCompare(a, "fr", { numeric: true })), [mods]);
  const authors = useMemo(() => Array.from(new Set(mods.map((m) => m.author).filter(Boolean))).sort((a, b) => a.localeCompare(b, "fr")), [mods]);

  useEffect(() => {
    setChecked(new Set());
  }, [catalog]);

  useEffect(() => {
    setVisible(60);
  }, [q, sort, category, version, author, status, hideDeprecated, hideNsfw, hideIncompat, onlyServer, sourceId, game.key]);

  const catOptions = useMemo(() => catalog?.categoryOptions?.length ? catalog.categoryOptions : categories.map((n) => ({ id: n, name: n })), [catalog, categories]);
  const caps = catalog?.capabilities;
  useEffect(() => {
    if (caps && !caps.loaders) setLoader("");
    if (caps && !caps.contentTypes) setContentType("");
  }, [caps?.loaders, caps?.contentTypes]);
  const buildRequest = (page = 1): CatalogSearchRequest => {
    const vals = multiCats.map((id) => catOptions.find((o) => o.id === id)?.name ?? id);
    return {
      query: q.trim(), sort, descending: sortDesc,
      categories: excludeCats ? [] : (activeSource === "curseforge" ? multiCats : vals),
      excludeCategories: excludeCats ? vals : [],
      loaders: loader && (!caps || caps.loaders) ? [loader] : [],
      contentTypes: contentType && (!caps || caps.contentTypes) ? [contentType] : [],
      minDownloads: Number(minDownloads) > 0 ? Number(minDownloads) : 0,
      updatedWithinDays: Number(freshness) || 0,
      page, pageSize: 24
    };
  };

  useEffect(() => {
    const req = buildRequest(1);
    const sig = JSON.stringify(req);
    const scope = `${game.key}|${sourceId}`;
    if (scopeRef.current !== scope) { scopeRef.current = scope; lastReq.current = sig; return; }
    if (!searchInit.current) { searchInit.current = true; lastReq.current = sig; return; }
    if (sig === lastReq.current) return;
    lastReq.current = sig;
    const isDefault = !req.query && req.sort === "downloads" && req.descending && (req.categories?.length ?? 0) === 0 && (req.excludeCategories?.length ?? 0) === 0 && (req.loaders?.length ?? 0) === 0 && (req.contentTypes?.length ?? 0) === 0 && !req.minDownloads && !req.updatedWithinDays;
    if (isDefault) {
      // Retour aux filtres par defaut : on recharge le catalogue standard de la source.
      props.onReload?.(false);
      return;
    }
    try {
      const key = `kiwihub.discover.last.${game.key}.${sourceId}`;
      localStorage.setItem(key, sig);
    } catch { }
    const t = window.setTimeout(() => props.onSearch?.(req), q ? 350 : 160);
    return () => window.clearTimeout(t);
  }, [q, sort, sortDesc, multiCats, excludeCats, loader, contentType, minDownloads, freshness, sourceId, game.key]);

  const resetAll = () => {
    setQ(""); setSort("downloads"); setSortDesc(true); setCategory("all"); setVersion("all"); setAuthor("all"); setStatus("all");
    setHideDeprecated(true); setHideNsfw(true); setHideIncompat(true); setOnlyServer(false);
    setMultiCats([]); setExcludeCats(false); setLoader(""); setContentType(""); setMinDownloads(""); setFreshness("0");
  };
  const filtered = useMemo(() => {
    const terms = Fold(q).split(/\s+/).filter(Boolean);
    const list = mods.filter((m) => {
      if (hideDeprecated && m.deprecated) return false;
      if (hideNsfw && m.nsfw) return false;
      if (hideIncompat && m.incompatible) return false;
      if (onlyServer && m.serverUnsupported) return false;
      if (category !== "all" && !m.categories.some((c) => c.toLowerCase() === category.toLowerCase())) return false;
      if (version !== "all" && !m.gameVersions.some((v) => v.toLowerCase() === version.toLowerCase())) return false;
      if (author !== "all" && m.author.toLowerCase() !== author.toLowerCase()) return false;
      const k = modKey(m.sourceId, m.id);
      if (status === "installed" && !installedKeys.has(k)) return false;
      if (status === "notInstalled" && installedKeys.has(k)) return false;
      if (status === "updates" && !updateMap.has(k)) return false;
      if (status === "favorites" && !favoriteSet.has(k)) return false;
      if (terms.length > 0) {
        const hay = Fold(`${m.name} ${m.id} ${m.author} ${m.summary} ${m.categories.join(" ")}`);
        if (!terms.every((t) => hay.includes(t))) return false;
      }
      return true;
    });
    return [...list].sort((a, b) => {
      if (sort === "name") return a.name.localeCompare(b.name, "fr");
      if (sort === "updated") return new Date(b.updated).getTime() - new Date(a.updated).getTime();
      if (sort === "newest") return new Date(b.created).getTime() - new Date(a.created).getTime();
      return b.downloads - a.downloads;
    });
  }, [mods, q, sort, category, version, author, status, hideDeprecated, hideNsfw, hideIncompat, onlyServer, installedKeys, updateMap, favoriteSet]);

  const shown = filtered.slice(0, visible);
  const checkedVisible = shown.filter((m) => checked.has(m.id));
  const allShownChecked = shown.length > 0 && checkedVisible.length === shown.length;
  const someShownChecked = checkedVisible.length > 0 && !allShownChecked;

  const toggleChecked = (id: string, v: boolean) =>
    setChecked((prev) => {
      const n = new Set(prev);
      if (v) n.add(id);
      else n.delete(id);
      return n;
    });
  const toggleAllShown = () =>
    setChecked((prev) => {
      const n = new Set(prev);
      if (allShownChecked) shown.forEach((m) => n.delete(m.id));
      else shown.forEach((m) => n.add(m.id));
      return n;
    });

  const activeSource = catalog?.sourceId ?? sourceId ?? game.sources[0]?.id ?? "";
  const statusBits: string[] = [];
  if (catalog) {
    let msg = catalog.message;
    if (catalog.offline) msg += " · hors-ligne";
    statusBits.push(msg);
    if (filtered.length !== mods.length) statusBits.push(`${filtered.length}/${mods.length} affichés`);
    if (updates.length > 0) statusBits.push(`${updates.length} MAJ dispo`);
  }

  return (
    <div className="flex flex-col gap-4">
      {/* Barre de recherche + sources */}
      <div className="flex items-center gap-2.5 flex-wrap">
        <div className="relative flex-1 min-w-[260px]">
          <Search size={15} className="absolute left-3 top-1/2 -translate-y-1/2 text-faint pointer-events-none" />
          <input
            ref={searchRef}
            value={q}
            onChange={(e) => setQ(e.target.value)}
            placeholder={`Rechercher parmi ${mods.length || "les"} mods…`}
            className="input pl-9 pr-9"
            spellCheck={false}
          />
          {q.length > 0 && (
            <button className="absolute right-2.5 top-1/2 -translate-y-1/2 text-faint hover:text-ink" onClick={() => setQ("")} title="Effacer">
              <X size={14} />
            </button>
          )}
        </div>
        {game.sources.length > 1 && (
          <div className="flex items-center gap-1 p-1 rounded-[11px] border border-line bg-white/[0.025]">
            {game.sources.map((s) => (
              <button
                key={s.id}
                onClick={() => onSourceChange(s.id)}
                className={cn(
                  "h-7 px-3 rounded-[8px] text-[12px] font-semibold transition-colors",
                  s.id === activeSource ? "bg-kiwi text-kiwi-ink" : "text-muted hover:text-ink hover:bg-white/5"
                )}
              >
                {s.name}
              </button>
            ))}
          </div>
        )}
        <button className="btn btn-icon" onClick={() => onReload(true)} title="Rafraîchir le catalogue (F5)" disabled={loading}>
          <RefreshCw size={15} className={loading ? "anim-spin" : ""} />
        </button>
      </div>

      {/* Filtres */}
      <div className="flex items-center gap-2 flex-wrap">
        <select className={cn(selectClass, "w-[168px]")} value={category} onChange={(e) => setCategory(e.target.value)} title="Catégorie">
          <option value="all">Toutes catégories</option>
          {categories.map((c) => (
            <option key={c} value={c}>
              {c}
            </option>
          ))}
        </select>
        <select className={cn(selectClass, "w-[142px]")} value={version} onChange={(e) => setVersion(e.target.value)} title="Version du jeu">
          <option value="all">Toutes versions</option>
          {versions.map((v) => (
            <option key={v} value={v}>
              {v}
            </option>
          ))}
        </select>
        <select className={cn(selectClass, "w-[142px]")} value={author} onChange={(e) => setAuthor(e.target.value)} title="Auteur">
          <option value="all">Tous auteurs</option>
          {authors.map((a) => (
            <option key={a} value={a}>
              {a}
            </option>
          ))}
        </select>
        <select className={cn(selectClass, "w-[150px]")} value={status} onChange={(e) => setStatus(e.target.value as typeof status)} title="Statut">
          <option value="all">Tous les mods</option>
          <option value="installed">Installés</option>
          <option value="notInstalled">Non installés</option>
          <option value="updates">Mises à jour</option>
          <option value="favorites">Favoris</option>
        </select>
        <select className={cn(selectClass, "w-[142px]")} value={sort} onChange={(e) => setSort(e.target.value as typeof sort)} title="Tri">
          <option value="downloads">Popularité</option>
          <option value="name">Nom (A → Z)</option>
          <option value="updated">Mis à jour</option>
          <option value="newest">Nouveautés</option>
        </select>
        <button className={cn("btn btn-sm h-8", sortDesc && "btn-primary")} disabled={caps ? !caps.sortDirection : false} title={caps && !caps.sortDirection ? "Sens du tri non pris en charge par cette source" : (sortDesc ? "Tri décroissant" : "Tri croissant")} onClick={() => setSortDesc((v) => !v)}>
          {sortDesc ? "Décroissant" : "Croissant"}
        </button>
        {(!caps || caps.loaders) && (
          <select className={cn(selectClass, "w-[128px]")} value={loader} title="Loader" onChange={(e) => setLoader(e.target.value)}>
            <option value="">Tous loaders</option>
            {["fabric", "forge", "neoforge", "quilt", "bepinex", "melonloader"].map((l) => <option key={l} value={l}>{l}</option>)}
          </select>
        )}
        {(!caps || caps.contentTypes) && (
          <select className={cn(selectClass, "w-[126px]")} value={contentType} title="Type de contenu" onChange={(e) => setContentType(e.target.value)}>
            <option value="">Tous types</option>
            <option value="mod">Mod</option>
            <option value="modpack">Modpack</option>
            <option value="shader">Shader</option>
            <option value="resourcepack">Resource pack</option>
          </select>
        )}
        <input className={cn("input h-8 text-[12.5px] w-[108px]")} type="number" min={0} placeholder="Min. téléch." disabled={caps ? !caps.minDownloads : false} title={caps && !caps.minDownloads ? "Seuil de popularité non pris en charge par cette source" : "Téléchargements minimum"} value={minDownloads} onChange={(e) => setMinDownloads(e.target.value)} />
        <select className={cn(selectClass, "w-[136px]")} value={freshness} disabled={caps ? !caps.freshness : false} title={caps && !caps.freshness ? "Fraîcheur non prise en charge par cette source" : "Mis à jour depuis"} onChange={(e) => setFreshness(e.target.value)}>
          <option value="0">Toute ancienneté</option>
          <option value="30">30 jours</option>
          <option value="180">6 mois</option>
          <option value="365">1 an</option>
        </select>
        <CategoryMenu
          options={catOptions}
          selected={multiCats}
          exclude={excludeCats}
          caps={caps}
          onSelectedChange={(vals) => setMultiCats(caps?.maxCategories ? vals.slice(0, caps.maxCategories) : vals)}
          onExcludeChange={setExcludeCats}
        />
        <div className="flex items-center gap-1.5 ml-auto">
          <button className={cn("chip h-7 text-[11.5px]", hideDeprecated && "chip-on")} onClick={() => setHideDeprecated((v) => !v)}>
            Dépréciés
          </button>
          <button className={cn("chip h-7 text-[11.5px]", hideNsfw && "chip-on")} onClick={() => setHideNsfw((v) => !v)}>
            NSFW
          </button>
          <button className={cn("chip h-7 text-[11.5px]", hideIncompat && "chip-on")} onClick={() => setHideIncompat((v) => !v)} title="Masquer les mods incompatibles avec le loader du jeu">
            Incompatibles
          </button>
          <button className={cn("chip h-7 text-[11.5px]", onlyServer && "chip-on")} onClick={() => setOnlyServer((v) => !v)} title="Masquer les mods qui ne fonctionnent pas côté serveur (données Modrinth)">
            Compatible serveur
          </button>
        </div>
      </div>

      {(q || sort !== "downloads" || multiCats.length > 0 || (loader && (!caps || caps.loaders)) || (contentType && (!caps || caps.contentTypes)) || minDownloads || freshness !== "0" || category !== "all" || version !== "all" || author !== "all" || status !== "all" || !hideDeprecated || !hideNsfw || !hideIncompat || onlyServer || !sortDesc) && (
        <div className="flex items-center gap-1.5 flex-wrap">
          {q && <button className="chip chip-on h-7 text-[11.5px]" onClick={() => setQ("")} title="Retirer ce filtre">Recherche : {q} ×</button>}
          {multiCats.map((id) => <button key={id} className="chip chip-on h-7 text-[11.5px]" onClick={() => setMultiCats((prev) => prev.filter((x) => x !== id))} title="Retirer ce filtre">{excludeCats ? "Sans " : ""}{catOptions.find((o) => o.id === id)?.name ?? id} ×</button>)}
          {loader && (!caps || caps.loaders) && <button className="chip chip-on h-7 text-[11.5px]" onClick={() => setLoader("")}>Loader : {loader} ×</button>}
          {contentType && (!caps || caps.contentTypes) && <button className="chip chip-on h-7 text-[11.5px]" onClick={() => setContentType("")}>Type : {contentType} ×</button>}
          {!!Number(minDownloads) && <button className="chip chip-on h-7 text-[11.5px]" onClick={() => setMinDownloads("")}>≥ {minDownloads} téléch. ×</button>}
          {freshness !== "0" && <button className="chip chip-on h-7 text-[11.5px]" onClick={() => setFreshness("0")}>Depuis {freshness} j ×</button>}
          {!sortDesc && <button className="chip chip-on h-7 text-[11.5px]" onClick={() => setSortDesc(true)}>Tri croissant ×</button>}
          <button className="btn btn-ghost btn-sm h-7" onClick={resetAll}>Réinitialiser</button>
        </div>
      )}
      {/* Ligne d'etat + actions groupees */}
      <div className="flex items-center gap-3 min-h-[32px] flex-wrap">
        {checked.size > 0 ? (
          <div className="flex items-center gap-2 anim-fade">
            <Checkbox checked={allShownChecked} indeterminate={someShownChecked} onChange={toggleAllShown} title="Tout cocher / décocher (mods affichés)" />
            <span className="text-[12.5px] font-semibold">{checked.size} sélectionné{checked.size > 1 ? "s" : ""}</span>
            <button className="btn btn-primary btn-sm" disabled={installing} onClick={() => onInstall(activeSource, Array.from(checked))}>
              {installing ? <Spinner size={13} /> : <Download size={14} />}
              Installer la sélection
            </button>
            <button className="btn btn-sm" disabled={installing} onClick={() => onSaveCollection(Array.from(checked))} title="Enregistrer cette sélection comme collection réutilisable (Mods locaux → Collections)">
              <PackageCheck size={14} /> Collection
            </button>
            <button className="btn btn-sm" disabled={installing} onClick={() => onPreload(Array.from(checked))} title="Télécharger les mods sélectionnés et leurs dépendances dans le cache pour installer hors-ligne">
              <Download size={14} /> Hors-ligne
            </button>
            <button className="btn btn-ghost btn-sm" onClick={() => setChecked(new Set())}>
              Tout désélectionner
            </button>
          </div>
        ) : (
          <>
            {shown.length > 0 && (
              <button className="flex items-center gap-2 text-faint hover:text-ink transition-colors" onClick={toggleAllShown} title="Tout cocher">
                <Checkbox checked={false} onChange={toggleAllShown} />
              </button>
            )}
            <span className="text-[12px] text-muted">{statusBits.join("  ·  ")}</span>
          </>
        )}
      </div>

      {/* Liste */}
      {loading && !catalog && (
        <div className="grid grid-cols-1 xl:grid-cols-2 gap-3">
          {Array.from({ length: 8 }).map((_, i) => (
            <div key={i} className="row-item p-3.5 h-[118px] flex gap-3.5">
              <div className="skeleton w-[52px] h-[52px] rounded-[13px]" />
              <div className="flex-1 space-y-2 pt-1">
                <div className="skeleton h-3.5 w-1/2" />
                <div className="skeleton h-3 w-1/4" />
                <div className="skeleton h-3 w-5/6" />
                <div className="skeleton h-3 w-2/3" />
              </div>
            </div>
          ))}
        </div>
      )}

      {error && !catalog && (
        <div className="card">
          <EmptyState pose={6} title="Catalogue indisponible" text={error}>
            <button className="btn btn-primary" onClick={() => onReload(true)}>
              Réessayer
            </button>
          </EmptyState>
        </div>
      )}

      {catalog?.needsKey && (
        <div className="card">
          <EmptyState pose={2} title={`Clé API ${activeSource === "nexus" ? "Nexus Mods" : "CurseForge"} requise`} text={catalog.message}>
            <button className="btn btn-primary" onClick={() => props.onOpenSettings?.()}>Ouvrir les réglages</button>
          </EmptyState>
        </div>
      )}

      {catalog && !catalog.needsKey && shown.length === 0 && (
        <div className="card">
          <EmptyState
            pose={2}
            title="Aucun mod ne correspond"
            text="Essaie une autre recherche ou réinitialise les filtres pour voir tous les mods du catalogue."
          >
            <button
              className="btn"
              onClick={() => {
                setQ("");
                setCategory("all");
                setVersion("all");
                setAuthor("all");
                setStatus("all");
              }}
            >
              Réinitialiser les filtres
            </button>
          </EmptyState>
        </div>
      )}

      {shown.length > 0 && (
        <div className="grid grid-cols-1 xl:grid-cols-2 gap-3">
          {shown.map((m) => {
            const k = modKey(m.sourceId, m.id);
            const inst = installedMap.get(k);
            const upd = updateMap.get(k);
            const fav = favoriteSet.has(k);
            const isChecked = checked.has(m.id);
            return (
              <div key={m.id} className={cn("row-item p-3.5 flex gap-3.5 cursor-pointer group relative", isChecked && "border-kiwi/35 bg-kiwi/[0.04]")} onClick={() => onSelect(m)}>
                <div className="flex flex-col items-center gap-2 pt-0.5">
                  <Checkbox checked={isChecked} onChange={(v) => toggleChecked(m.id, v)} title="Sélectionner pour l'installation en lot" />
                </div>
                <ModIcon name={m.name} iconUrl={m.iconUrl} size={52} />
                <div className="min-w-0 flex-1">
                  <div className="flex items-start gap-2">
                    <div className="min-w-0 flex-1">
                      <div className="flex items-center gap-2 flex-wrap">
                        <span className="font-bold text-[14px] tracking-tight truncate max-w-full group-hover:text-kiwi transition-colors">{m.name}</span>
                        {m.deprecated && <span className="badge bg-warn/15 text-warn border border-warn/25">Déprécié</span>}
                        {m.nsfw && <span className="badge bg-danger/15 text-danger border border-danger/25">NSFW</span>}
                      </div>
                      <div className="text-[11.5px] text-muted mt-0.5 truncate">
                        par <span className="text-ink-soft font-medium">{m.author || "?"}</span> · v{m.version}
                      </div>
                    </div>
                    <StarButton active={fav} onClick={() => onToggleFavorite(m.sourceId, m.id)} className="-mt-1 -mr-1" />
                  </div>
                  <p className="text-[12.5px] text-ink-soft/80 leading-relaxed mt-1.5 line-clamp-2 min-h-[2.6em]">{m.summary || "Aucune description."}</p>
                  <div className="flex items-center gap-2 mt-2.5 flex-wrap">
                    {m.categories.slice(0, 2).map((c) => (
                      <span key={c} className="badge bg-white/[0.05] text-muted border border-line">
                        {c}
                      </span>
                    ))}
                    <span className="text-[11.5px] text-faint inline-flex items-center gap-1">
                      <Download size={12} /> {fmtNum(m.downloads)}
                    </span>
                    <span className="text-[11.5px] text-faint">· {fmtDate(m.updated)}</span>
                    <div className="ml-auto flex items-center gap-2">
                      {inst && !upd && (
                        <span className="badge bg-kiwi/12 text-kiwi border border-kiwi/25">
                          <Check size={11} /> Installé
                        </span>
                      )}
                      {upd && (
                        <span className="badge bg-info/12 text-info border border-info/25" title={`Version ${upd} disponible`}>
                          <ArrowUpCircle size={11} /> MAJ
                        </span>
                      )}
                      <button
                        className="btn btn-ghost btn-sm"
                        onClick={(e) => {
                          e.stopPropagation();
                          setPreviewMod(m);
                        }}
                        title="Apercu rapide sans quitter la liste"
                      >
                        Apercu
                      </button>
                      {m.incompatible ? (
                        <span className="badge bg-danger/10 text-danger border border-danger/25" title={m.compatibility}>
                          <AlertTriangle size={11} /> Incompatible
                        </span>
                      ) : (
                        <button
                          className={cn("btn btn-sm", inst ? "" : "btn-primary")}
                          disabled={installing}
                          onClick={(e) => {
                            e.stopPropagation();
                            void onInstall(m.sourceId, [m.id]);
                          }}
                          title={inst ? "Réinstaller ce mod (et ses dépendances)" : "Installer ce mod (dépendances incluses)"}
                        >
                          {inst ? "Réinstaller" : "Installer"}
                        </button>
                      )}
                    </div>
                  </div>
                </div>
              </div>
            );
          })}
        </div>
      )}

      {catalog && catalog.hasMore && (
        <div className="flex justify-center pt-1">
          <button className="btn" disabled={loading} onClick={() => props.onSearch?.(buildRequest((catalog.page ?? 1) + 1), true)}>
            {loading ? "Chargement..." : "Afficher plus"}
          </button>
        </div>
      )}
      {(!catalog || !catalog.hasMore) && filtered.length > visible && (
        <div className="flex justify-center pt-1">
          <button className="btn" onClick={() => setVisible((v) => v + 60)}>
            Afficher plus ({filtered.length - visible} restants)
          </button>
        </div>
      )}

      {previewMod && (() => {
        const pm = previewMod;
        const k = modKey(pm.sourceId, pm.id);
        const inst = installedMap.get(k);
        const upd = updateMap.get(k);
        const fav = favoriteSet.has(k);
        return (
          <div className="fixed inset-0 z-50 flex justify-end bg-black/40 anim-fade" onClick={() => setPreviewMod(null)}>
            <aside className="h-full w-full max-w-[420px] bg-panel border-l border-line overflow-y-auto p-5 anim-fade" data-e2e="quick-preview" onClick={(e) => e.stopPropagation()}>
              <div className="flex items-center justify-between gap-3 mb-4">
                <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-faint">Apercu rapide</div>
                <button className="btn btn-ghost btn-sm" onClick={() => setPreviewMod(null)} title="Fermer">Fermer</button>
              </div>
              <div className="flex items-start gap-3">
                <ModIcon name={pm.name} iconUrl={pm.iconUrl} size={56} />
                <div className="min-w-0 flex-1">
                  <div className="font-bold text-[16px] tracking-tight">{pm.name}</div>
                  <div className="text-[12px] text-muted mt-0.5">par <span className="text-ink-soft font-medium">{pm.author || "?"}</span> - v{pm.version}</div>
                  <div className="mt-1.5 flex items-center gap-2 flex-wrap">
                    <SourceBadge sourceId={pm.sourceId} />
                    {inst && !upd && <span className="badge bg-kiwi/12 text-kiwi border border-kiwi/25">Installe</span>}
                    {upd && <span className="badge bg-info/12 text-info border border-info/25">MAJ {upd}</span>}
                    {pm.incompatible && <span className="badge bg-danger/10 text-danger border border-danger/25" title={pm.compatibility}>Incompatible</span>}
                  </div>
                </div>
                <StarButton active={fav} onClick={() => onToggleFavorite(pm.sourceId, pm.id)} />
              </div>
              <p className="text-[13px] text-ink-soft leading-relaxed mt-4 whitespace-pre-line">{pm.summary || "Aucune description."}</p>
              <div className="grid grid-cols-2 gap-2 mt-4 text-[12px]">
                <div className="card p-2.5"><div className="text-faint text-[11px]">Telechargements</div><div className="font-semibold">{fmtNum(pm.downloads)}</div></div>
                <div className="card p-2.5"><div className="text-faint text-[11px]">Mis a jour</div><div className="font-semibold">{fmtDate(pm.updated)}</div></div>
                <div className="card p-2.5"><div className="text-faint text-[11px]">Taille</div><div className="font-semibold">{pm.fileSize ? fmtSize(pm.fileSize) : "-"}</div></div>
                <div className="card p-2.5"><div className="text-faint text-[11px]">Categories</div><div className="font-semibold truncate">{pm.categories.join(", ") || "-"}</div></div>
              </div>
              {pm.gameVersions.length > 0 && (
                <div className="mt-4">
                  <div className="text-[11px] font-bold uppercase tracking-[0.08em] text-faint mb-1.5">Versions de jeu</div>
                  <div className="flex flex-wrap gap-1.5">{pm.gameVersions.slice(0, 12).map((v) => <span key={v} className="badge bg-white/[0.05] text-muted border border-line">{v}</span>)}</div>
                </div>
              )}
              <div className="flex items-center gap-2 mt-5 flex-wrap">
                {!pm.incompatible && (
                  <button className={cn("btn btn-sm", inst ? "" : "btn-primary")} disabled={installing} onClick={() => void onInstall(pm.sourceId, [pm.id])}>
                    {inst ? "Reinstaller" : "Installer"}
                  </button>
                )}
                <button className="btn btn-sm" onClick={() => { const m = pm; setPreviewMod(null); onSelect(m); }}>Fiche complete</button>
                {pm.pageUrl && <button className="btn btn-ghost btn-sm" onClick={() => external.open(pm.pageUrl)}>Ouvrir la page <ExternalLink size={12} /></button>}
              </div>
            </aside>
          </div>
        );
      })()}
    </div>
  );
}

// ---------------------------------------------------------------------------
// Fiche detaillee d'un mod
// ---------------------------------------------------------------------------

function ModDetail(props: CatalogPageProps & { mod: CatalogItem; onBack: () => void }) {
  const { game, mod, installed, favorites, profile, onToggleFavorite, onInstall, onInstallVersion, installing, onBack } = props;
  const [details, setDetails] = useState<ModDetailsPayload | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [tab, setTab] = useState<"desc" | "images" | "versions">("desc");
  const noteKey = `kiwihub.modNotes.${mod.sourceId}.${mod.id}`;
  const [note, setNote] = useState(() => { try { return localStorage.getItem(noteKey) || ""; } catch { return ""; } });
  useEffect(() => { try { setNote(localStorage.getItem(noteKey) || ""); } catch { setNote(""); } }, [noteKey]);
  const [lightbox, setLightbox] = useState<number | null>(null);
  const scrollRef = useRef<HTMLDivElement | null>(null);

  const inst = installed.find((i) => modKey(i.source, i.projectId) === modKey(mod.sourceId, mod.id));
  const upd = props.updates.find((u) => modKey(u.source, u.projectId) === modKey(mod.sourceId, mod.id));
  const fav = favorites.some((f) => f.toLowerCase() === modKey(mod.sourceId, mod.id));
  const installedSignature = inst?.version ?? "";

  useEffect(() => {
    let alive = true;
    setLoading(true);
    setError(null);
    call<ModDetailsPayload>("loadDetails", { sourceId: mod.sourceId, modId: mod.id })
      .then((d) => {
        if (alive) setDetails(d);
      })
      .catch((e) => {
        if (alive) setError(e?.message ?? "Erreur");
      })
      .finally(() => {
        if (alive) setLoading(false);
      });
    return () => {
      alive = false;
    };
  }, [game.key, mod.sourceId, mod.id, installedSignature]);

  useEffect(() => {
    scrollRef.current?.scrollTo({ top: 0 });
  }, [mod.id]);

  const images = details?.images ?? [];
  const versions = details?.versions ?? [];
  const deps = details?.dependencies ?? [];

  const primaryLabel = !inst ? "Installer" : upd ? "Mettre à jour" : "Réinstaller";
  const compat = details ? details.compatibility : mod.compatibility;
  const incompatible = details ? !details.compatible : mod.incompatible;

  const tabs: { id: typeof tab; label: string; icon: ReactNode; count?: number }[] = [
    { id: "desc", label: "Description", icon: <FileText size={14} /> },
    { id: "images", label: "Images", icon: <ImageIcon size={14} />, count: images.length },
    { id: "versions", label: "Versions", icon: <History size={14} />, count: versions.length }
  ];

  return (
    <div className="flex flex-col gap-4 anim-fade">
      <div className="flex items-center gap-2">
        <button className="btn btn-ghost btn-sm -ml-2" onClick={onBack}>
          <ArrowLeft size={15} /> Retour au catalogue
        </button>
        <span className="text-faint text-xs">/</span>
        <span className="text-xs text-muted truncate">{mod.name}</span>
      </div>

      {/* En-tete du mod */}
      <div className="card p-5">
        <div className="flex gap-4 items-start">
          <ModIcon name={mod.name} iconUrl={mod.iconUrl} size={84} rounded="rounded-[20px]" />
          <div className="min-w-0 flex-1">
            <div className="flex items-center gap-2 flex-wrap">
              <h1 className="text-[22px] font-extrabold tracking-tight leading-tight">{mod.name}</h1>
              <SourceBadge sourceId={mod.sourceId} />
              {mod.deprecated && <span className="badge bg-warn/15 text-warn border border-warn/25">Déprécié</span>}
              {mod.nsfw && <span className="badge bg-danger/15 text-danger border border-danger/25">NSFW</span>}
            </div>
            <div className="text-[12.5px] text-muted mt-1.5 flex items-center gap-1.5 flex-wrap">
              <span>
                par <span className="text-ink-soft font-semibold">{mod.author || "?"}</span>
              </span>
              <span>·</span>
              <span>v{mod.version}</span>
              <span>·</span>
              <span className="inline-flex items-center gap-1">
                <Download size={12} /> {fmtNum(mod.downloads)} téléch.
              </span>
              <span>·</span>
              <span>MAJ {fmtDate(mod.updated)}</span>
              {mod.fileSize > 0 && (
                <>
                  <span>·</span>
                  <span>{fmtSize(mod.fileSize)}</span>
                </>
              )}
            </div>
            {mod.summary && <p className="text-[13px] text-ink-soft/90 leading-relaxed mt-2.5 max-w-[760px]">{mod.summary}</p>}
            <div className="flex items-center gap-2 mt-3.5 flex-wrap">
              {inst && (
                <span className="badge bg-kiwi/12 text-kiwi border border-kiwi/25 h-7 px-2.5">
                  <PackageCheck size={13} /> Installé · v{inst.version}
                </span>
              )}
              {upd && (
                <span className="badge bg-info/12 text-info border border-info/25 h-7 px-2.5">
                  <ArrowUpCircle size={13} /> Version {upd.latestVersion} disponible
                </span>
              )}
              {profile && <span className="text-[12px] text-faint">Profil « {profile} »</span>}
            </div>
          </div>
          <div className="flex flex-col items-end gap-2 shrink-0">
            <div className="flex items-center gap-1.5">
              <StarButton active={fav} onClick={() => onToggleFavorite(mod.sourceId, mod.id)} size={18} className="w-9 h-9" />
              {mod.pageUrl && (
                <button className="btn btn-icon w-9 h-9" title="Ouvrir la page source" onClick={() => external.open(mod.pageUrl)}>
                  <ExternalLink size={15} />
                </button>
              )}
              {mod.sourceId === "nexus" && mod.pageUrl && (
                <button className="btn h-9 px-3" title="Ouvrir la page du mod sur Nexus Mods" onClick={() => external.open(mod.pageUrl)}>
                  <ExternalLink size={14} /> Ouvrir sur Nexus
                </button>
              )}
            </div>
            {mod.sourceId === "nexus" && (
              <div className="text-[11px] text-faint text-right max-w-[230px] leading-snug">
                Téléchargement direct essayé d'abord ; si 403, utilise « Ouvrir sur Nexus » puis « Télécharger avec le gestionnaire de mods » (nxm://).
              </div>
            )}
            {incompatible ? (
              <span className="badge bg-danger/10 text-danger border border-danger/25 h-9 px-3 text-[12px]">
                <AlertTriangle size={13} /> Incompatible
              </span>
            ) : (
              <button className="btn btn-primary h-9 px-4" disabled={installing} onClick={() => void onInstall(mod.sourceId, [mod.id])}>
                {installing ? <Spinner size={14} /> : <Download size={15} />}
                {primaryLabel}
              </button>
            )}
          </div>
        </div>
        {incompatible && compat && (
          <div className="mt-4 flex items-start gap-2.5 rounded-[12px] border border-danger/25 bg-danger/[0.07] px-3.5 py-2.5 text-[12.5px] text-[#ffb3b3]">
            <AlertTriangle size={15} className="mt-0.5 shrink-0" />
            <span>{compat}</span>
          </div>
        )}
      </div>

      <div className="grid grid-cols-1 lg:grid-cols-[minmax(0,1fr)_300px] gap-4 items-start">
        {/* Contenu principal */}
        <div className="card overflow-hidden">
          <div className="flex items-center gap-1 px-3.5 pt-3 border-b border-line">
            {tabs.map((t) => (
              <button
                key={t.id}
                onClick={() => setTab(t.id)}
                className={cn(
                  "h-9 px-3 rounded-t-[9px] text-[12.5px] font-semibold inline-flex items-center gap-1.5 border-b-2 -mb-px transition-colors",
                  tab === t.id ? "text-ink border-kiwi" : "text-muted border-transparent hover:text-ink"
                )}
              >
                {t.icon}
                {t.label}
                {t.count !== undefined && t.count > 0 && <span className="text-faint font-medium">({t.count})</span>}
              </button>
            ))}
          </div>
          <div className="p-5 min-h-[320px]">
            {tab === "desc" && (
              <>
                {loading && !details ? (
                  <div className="space-y-3">
                    <div className="skeleton h-4 w-2/3" />
                    <div className="skeleton h-3 w-full" />
                    <div className="skeleton h-3 w-11/12" />
                    <div className="skeleton h-3 w-4/5" />
                    <div className="skeleton h-24 w-full mt-5" />
                    <div className="skeleton h-3 w-3/4" />
                    <div className="skeleton h-3 w-2/3" />
                  </div>
                ) : error ? (
                  <div className="text-[13px] text-danger">Description indisponible : {error}</div>
                ) : (
                  <Markdown markdown={details?.markdown ?? ""} baseUrl={mod.pageUrl || details?.pageUrl} />
                )}
              </>
            )}
            {tab === "images" && (
              <>
                {loading && !details ? (
                  <div className="grid grid-cols-2 gap-3">
                    <div className="skeleton h-40" />
                    <div className="skeleton h-40" />
                  </div>
                ) : images.length === 0 ? (
                  <EmptyState pose={2} title="Aucune image" text="Ce mod n'a pas de galerie d'images sur sa page officielle." />
                ) : (
                  <div className="grid grid-cols-2 gap-3">
                    {images.map((img, i) => (
                      <button key={i} className="group relative rounded-[12px] overflow-hidden border border-line bg-black/30" onClick={() => setLightbox(i)}>
                        <img src={img.url} alt={img.caption} className="w-full h-44 object-cover transition-transform duration-300 group-hover:scale-[1.03]" loading="lazy" />
                        {img.caption && <div className="absolute inset-x-0 bottom-0 bg-gradient-to-t from-black/80 to-transparent px-3 py-2 text-[11.5px] text-left text-ink-soft truncate">{img.caption}</div>}
                      </button>
                    ))}
                  </div>
                )}
              </>
            )}
            {tab === "versions" && (
              <>
                {loading && !details ? (
                  <div className="space-y-2">
                    {Array.from({ length: 5 }).map((_, i) => (
                      <div key={i} className="skeleton h-9 w-full" />
                    ))}
                  </div>
                ) : versions.length === 0 ? (
                  <div className="text-[13px] text-muted">Aucune version listée.</div>
                ) : (
                  <div className="divide-y divide-line">
                    {versions.map((v, i) => (
                      <div key={v.version + i} className="flex items-center gap-3 py-2.5 first:pt-0">
                        <span className={cn("badge", i === 0 ? "bg-kiwi/12 text-kiwi border border-kiwi/25" : "bg-white/[0.05] text-ink-soft border border-line")}>v{v.version}</span>
                        {i === 0 && <span className="text-[11.5px] text-faint">dernière</span>}
                        <span className="text-[12px] text-muted ml-auto">{fmtDateShort(v.date)}</span>
                        <span className="text-[12px] text-faint w-[64px] text-right">{fmtSize(v.size)}</span>
                        {inst && inst.version === v.version ? (
                          <span className="badge bg-kiwi/10 text-kiwi border border-kiwi/20 h-[26px] px-2 w-[126px] justify-center shrink-0">
                            <Check size={11} /> installée
                          </span>
                        ) : (
                          <button
                            className="btn btn-sm w-[126px] justify-center shrink-0"
                            disabled={installing || !profile}
                            title={!profile ? "Crée d'abord un profil" : "Installer cette version précise (désinstalle la version actuelle du mod)"}
                            onClick={() => void onInstallVersion(mod.sourceId, mod.id, v.version)}
                          >
                            <Download size={12} /> Cette version
                          </button>
                        )}
                      </div>
                    ))}
                  </div>
                )}
              </>
            )}
          </div>
        </div>

        {/* Colonne laterale */}
        <div className="flex flex-col gap-4">
          <div className="card p-4">
            <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-faint mb-3">Informations</div>
            <div className="space-y-2.5 text-[12.5px]">
              <InfoRow label="Source" value={<SourceBadge sourceId={mod.sourceId} />} />
              <InfoRow label={game.isMinecraft ? "Mod loader" : "Catalogue"} value={<span className="text-ink-soft">{game.isMinecraft ? game.minecraftLoader : game.community || "—"}</span>} />
              <InfoRow label="Dernière version" value={<span className="font-semibold">v{details?.latestVersion || mod.version}</span>} />
              <InfoRow label="Taille" value={fmtSize(mod.fileSize)} />
              <InfoRow label="Mis à jour" value={fmtDate(mod.updated)} />
              <InfoRow label="Créé le" value={fmtDate(mod.created)} />
              <InfoRow label="Téléchargements" value={fmtNum(mod.downloads)} />
            </div>
            {mod.categories.length > 0 && (
              <div className="flex flex-wrap gap-1.5 mt-3.5 pt-3.5 border-t border-line">
                {mod.categories.map((c) => (
                  <span key={c} className="badge bg-white/[0.05] text-muted border border-line">
                    {c}
                  </span>
                ))}
              </div>
            )}
          </div>

          <div className="card p-4">
            <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-faint mb-3">Dépendances</div>
            {loading && !details ? (
              <div className="space-y-2">
                <div className="skeleton h-4 w-2/3" />
                <div className="skeleton h-4 w-1/2" />
              </div>
            ) : deps.length === 0 ? (
              <div className="text-[12.5px] text-muted">Aucune dépendance : le mod s'installe seul.</div>
            ) : (
              <div className="space-y-2">
                {deps.map((d, i) => (
                  <div key={d.id + i} className="flex items-center gap-2 rounded-[10px] border border-line bg-white/[0.02] px-2.5 py-2">
                    <div className="min-w-0 flex-1">
                      <div className="text-[12.5px] font-semibold truncate">{d.name}</div>
                      <div className="text-[11px] text-faint truncate">{d.version ? "v" + d.version : "installé avec le mod"}</div>
                    </div>
                    {d.installed ? (
                      <span className="badge bg-kiwi/12 text-kiwi border border-kiwi/25 shrink-0">
                        <Check size={11} /> Installé
                      </span>
                    ) : (
                      <span className="badge bg-white/[0.05] text-muted border border-line shrink-0">Requis</span>
                    )}
                  </div>
                ))}
              </div>
            )}
            <div className="text-[11.5px] text-faint mt-3 leading-relaxed">Les dépendances sont installées automatiquement avec le mod.</div>
          </div>

          <div className="card p-4">
            <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-faint mb-2">Note personnelle</div>
            <textarea className="input min-h-[84px] text-[12.5px] resize-y" placeholder="Pense-bête local (ex. cause des crashs)…" value={note} onChange={(e) => { const v = e.target.value; setNote(v); try { if (v.trim()) localStorage.setItem(noteKey, v); else localStorage.removeItem(noteKey); } catch { } }} />
            <div className="text-[11px] text-faint mt-1.5">Enregistrée uniquement sur ce PC.</div>
          </div>
          {mod.gameVersions.length > 0 && (
            <div className="card p-4">
              <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-faint mb-2.5">Versions de jeu</div>
              <div className="flex flex-wrap gap-1.5">
                {mod.gameVersions.slice(0, 12).map((v) => (
                  <span key={v} className="badge bg-white/[0.05] text-ink-soft border border-line">
                    {v}
                  </span>
                ))}
              </div>
            </div>
          )}
        </div>
      </div>

      {/* Visionneuse d'images */}
      {lightbox !== null && images[lightbox] && (
        <div className="fixed inset-0 z-[60] bg-black/85 backdrop-blur-sm flex items-center justify-center p-10 anim-fade" onClick={() => setLightbox(null)}>
          <button className="absolute top-5 right-5 btn btn-icon" onClick={() => setLightbox(null)}>
            <X size={18} />
          </button>
          {images.length > 1 && (
            <>
              <button
                className="absolute left-5 btn btn-icon"
                onClick={(e) => {
                  e.stopPropagation();
                  setLightbox((lightbox - 1 + images.length) % images.length);
                }}
              >
                <ChevronLeft size={18} />
              </button>
              <button
                className="absolute right-5 btn btn-icon"
                onClick={(e) => {
                  e.stopPropagation();
                  setLightbox((lightbox + 1) % images.length);
                }}
              >
                <ChevronRight size={18} />
              </button>
            </>
          )}
          <div className="max-w-[90vw] max-h-[86vh] flex flex-col items-center gap-3" onClick={(e) => e.stopPropagation()}>
            <img src={images[lightbox].url} alt="" className="max-w-full max-h-[78vh] rounded-[14px] border border-line object-contain" />
            {images[lightbox].caption && <div className="text-[12.5px] text-muted text-center">{images[lightbox].caption}</div>}
          </div>
        </div>
      )}
    </div>
  );
}

function InfoRow({ label, value }: { label: string; value: ReactNode }) {
  return (
    <div className="flex items-center justify-between gap-3">
      <span className="text-muted">{label}</span>
      <span className="text-right text-ink-soft">{value}</span>
    </div>
  );
}
