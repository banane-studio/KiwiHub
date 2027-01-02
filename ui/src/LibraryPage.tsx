import { useCallback, useEffect, useMemo, useState } from "react";
import {
  AlertTriangle,
  Check,
  CheckCircle2,
  ChevronDown,
  CircleAlert,
  Download,
  ExternalLink,
  FolderOpen,
  Gamepad2,
  Layers,
  Loader2,
  Play,
  RefreshCw,
  Search,
  ShieldCheck,
  SlidersHorizontal,
  Star
} from "lucide-react";
import { call } from "./bridge";
import { PricePanel } from "./PricePanel";
import type { AppState, LibraryActionResult, LibraryEntry, LibraryPayload } from "./types";
import charSalut from "./assets/mascot/char-salut.png";
import charQuestion from "./assets/mascot/char-question.png";
import emoteReflexion from "./assets/mascot/emote-reflexion.png";
import avatarFallback01 from "./assets/mascot/avatar-fallback-01.png";
import avatarFallback02 from "./assets/mascot/avatar-fallback-02.png";
import avatarFallback03 from "./assets/mascot/avatar-fallback-03.png";
import avatarFallback04 from "./assets/mascot/avatar-fallback-04.png";

const AVATAR_FALLBACKS = [avatarFallback01, avatarFallback02, avatarFallback03, avatarFallback04];

const FALLBACK_COLORS: [string, string][] = [
  ["#2f9e6b", "#123d2e"],
  ["#3b82c4", "#162f54"],
  ["#c8843a", "#4b2d12"],
  ["#9a6ad0", "#32204f"],
  ["#c45c7c", "#4a1f31"],
  ["#3fa3a8", "#123c40"],
  ["#b7a13b", "#423a12"],
  ["#6f8f45", "#29381b"]
];

const LAUNCHER_COLORS: Record<string, string> = {
  steam: "#66c0f4",
  epic: "#c3c7d4",
  gog: "#c07ff2",
  ubisoft: "#6cb6ff",
  ea: "#ff9166",
  rockstar: "#f5b955",
  itch: "#fa6b6b",
  xbox: "#7ed957"
};

type SortId = "name" | "platform" | "state" | "mods";

const SORTS: { id: SortId; label: string }[] = [
  { id: "name", label: "Trier : Nom (A–Z)" },
  { id: "platform", label: "Trier : Plateforme" },
  { id: "state", label: "Trier : État" },
  { id: "mods", label: "Trier : Mods décroissants" }
];

function stableIndex(key: string, size: number): number {
  let hash = 0;
  for (let i = 0; i < key.length; i++) hash = (hash * 31 + key.charCodeAt(i)) | 0;
  return Math.abs(hash) % size;
}

function EntryArtwork({ entry }: { entry: LibraryEntry }) {
  const [broken, setBroken] = useState(false);
  useEffect(() => setBroken(false), [entry.artworkDataUrl]);
  if (entry.artworkDataUrl && !broken) {
    return (
      <img
        src={entry.artworkDataUrl}
        alt={`Illustration de ${entry.name}`}
        className="w-full h-full object-contain"
        onError={() => setBroken(true)}
      />
    );
  }
  const [from, to] = FALLBACK_COLORS[stableIndex(entry.key || entry.name, FALLBACK_COLORS.length)];
  const avatar = AVATAR_FALLBACKS[stableIndex(entry.key || entry.name, AVATAR_FALLBACKS.length)];
  return (
    <div
      className="kh-fallback-art"
      style={{ background: `linear-gradient(140deg, ${from}, ${to})` }}
      aria-hidden="true"
    >
      <img src={avatar} alt="" className="object-contain select-none" draggable={false} />
    </div>
  );
}

function stateOf(entry: LibraryEntry): { label: string; cls: string; danger: boolean; Icon: typeof CheckCircle2 } {
  if (entry.canLaunch) return { label: "Prêt", cls: "is-ready", danger: false, Icon: CheckCircle2 };
  if (entry.canInstall || /install/i.test(entry.launchReason || "")) {
    return { label: "Non installé", cls: "is-warn", danger: false, Icon: AlertTriangle };
  }
  if (!entry.isConfigured) return { label: "Non configuré", cls: "is-warn", danger: false, Icon: AlertTriangle };
  return { label: "Non pris en charge", cls: "is-danger", danger: true, Icon: CircleAlert };
}

const STATUS_LABEL: Record<string, string> = {
  launched: "Lancé",
  opened: "Ouvert",
  error: "Erreur",
  unsupported: "Non pris en charge"
};

function toastKind(status: string, ok: boolean): "success" | "error" | "info" | "warning" {
  if (ok) return "success";
  if (status === "unsupported") return "warning";
  return "error";
}

type Props = {
  state: AppState;
  onToast: (kind: "success" | "error" | "info" | "warning", title: string, message?: string) => void;
  onSetFavorite: (key: string, favorite: boolean) => Promise<void> | void;
};

export default function LibraryPage({ state, onToast, onSetFavorite }: Props) {
  const [payload, setPayload] = useState<LibraryPayload | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [filter, setFilter] = useState("all");
  const [query, setQuery] = useState("");
  const [sort, setSort] = useState<SortId>("name");
  const [selectedKey, setSelectedKey] = useState("");
  const [busyKey, setBusyKey] = useState<string | null>(null);
  const [statuses, setStatuses] = useState<Record<string, { status: string; message: string }>>({});

  const favoriteSet = useMemo(
    () => new Set((state.webPrefs?.favoriteGames ?? []).map((k) => k.toLowerCase())),
    [state.webPrefs?.favoriteGames]
  );

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const next = await call<LibraryPayload>("library");
      setPayload(next);
    } catch (e: any) {
      setError(e?.message || "Lecture de la bibliothèque impossible.");
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const entries = payload?.entries ?? [];
  const launchers = payload?.launchers ?? [];

  // La sélection initiale est purement visuelle : elle ne déclenche jamais de lancement.
  useEffect(() => {
    if (!payload) return;
    const list = payload.entries ?? [];
    if (list.length === 0) {
      setSelectedKey("");
      return;
    }
    setSelectedKey((prev) => (prev && list.some((e) => e.key === prev) ? prev : list[0].key));
  }, [payload]);

  const counts = useMemo(() => {
    const map: Record<string, number> = { all: entries.length };
    for (const e of entries) map[e.launcher] = (map[e.launcher] ?? 0) + 1;
    return map;
  }, [entries]);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    const list = entries.filter((e) => {
      if (filter !== "all" && e.launcher.toLowerCase() !== filter.toLowerCase()) return false;
      if (q.length === 0) return true;
      return e.name.toLowerCase().includes(q) || e.launcherLabel.toLowerCase().includes(q);
    });
    const stateRank = (e: LibraryEntry) => (e.canLaunch ? 0 : e.canInstall ? 1 : e.isConfigured ? 2 : 3);
    return [...list].sort((a, b) => {
      if (sort === "platform") return a.launcherLabel.localeCompare(b.launcherLabel, "fr") || a.name.localeCompare(b.name, "fr");
      if (sort === "state") return stateRank(a) - stateRank(b) || a.name.localeCompare(b.name, "fr");
      if (sort === "mods") return b.mods - a.mods || a.name.localeCompare(b.name, "fr");
      return a.name.localeCompare(b.name, "fr");
    });
  }, [entries, filter, query, sort]);

  const selected = useMemo(() => entries.find((e) => e.key === selectedKey) ?? null, [entries, selectedKey]);
  const selectedState = selected ? stateOf(selected) : null;
  const selectedFav = selected ? favoriteSet.has(selected.key.toLowerCase()) : false;
  const knownLauncherSelected = selected
    ? launchers.some((l) => l.id === selected.launcher.toLowerCase() && l.supported)
    : false;

  const runAction = useCallback(
    async (entry: LibraryEntry, cmd: string, extra?: Record<string, unknown>) => {
      if (busyKey) return;
      setBusyKey(entry.key);
      try {
        const res = await call<LibraryActionResult>(cmd, { key: entry.key, ...(extra ?? {}) });
        setStatuses((prev) => ({ ...prev, [entry.key]: { status: res.status, message: res.message } }));
        onToast(toastKind(res.status, res.ok), STATUS_LABEL[res.status] ?? (res.ok ? "Terminé" : "Erreur"), res.message);
      } catch (e: any) {
        const message = e?.message || "Action impossible.";
        setStatuses((prev) => ({ ...prev, [entry.key]: { status: "error", message } }));
        onToast("error", "Erreur", message);
      } finally {
        setBusyKey(null);
      }
    },
    [busyKey, onToast]
  );

  const launch = useCallback(
    (entry: LibraryEntry) => {
      if (!entry.canLaunch) {
        const message = entry.launchReason || "Lancement non pris en charge.";
        setStatuses((prev) => ({ ...prev, [entry.key]: { status: "unsupported", message } }));
        onToast("warning", "Non pris en charge", message);
        return;
      }
      void runAction(entry, "libraryLaunch");
    },
    [onToast, runAction]
  );

  const toggleFavorite = useCallback(
    (entry: LibraryEntry) => {
      const fav = favoriteSet.has(entry.key.toLowerCase());
      void onSetFavorite(entry.key, !fav);
    },
    [favoriteSet, onSetFavorite]
  );

  const selectedStatus = selected ? statuses[selected.key] : undefined;
  const selectedStatusText = selectedStatus
    ? STATUS_LABEL[selectedStatus.status] ?? (selectedStatus.status === "launched" ? "Lancé" : selectedStatus.status)
    : "";
  const selectedStatusRedundant = selectedStatus
    ? selectedStatus.message.toLowerCase().startsWith(selectedStatusText.toLowerCase())
    : false;

  return (
    <div className="kh-library-view" data-testid="library-page">
      {loading && !payload ? (
        <div className="kh-state-panel" role="status" aria-live="polite" data-testid="library-loading">
          <Loader2 size={30} className="animate-spin text-kiwi mb-3.5" />
          <h2 className="kh-state-title">Lecture de la bibliothèque…</h2>
          <p className="kh-state-text">
            Détection en lecture seule des jeux installés sur ce PC. Aucune sauvegarde ni configuration n’est modifiée.
          </p>
        </div>
      ) : error ? (
        <div className="kh-state-panel" role="alert" data-testid="library-error">
          <div className="kh-state-art"><img src={charQuestion} alt="" draggable={false} /></div>
          <h2 className="kh-state-title">Bibliothèque indisponible</h2>
          <p className="kh-state-text">{error}. Vos jeux, profils et sauvegardes ne sont pas modifiés.</p>
          <div className="kh-state-actions">
            <button type="button" className="kh-btn kh-btn-primary" onClick={() => void load()}>
              <RefreshCw /> Réessayer
            </button>
          </div>
        </div>
      ) : entries.length === 0 ? (
        <div className="kh-state-panel" data-testid="library-empty">
          <div className="kh-state-art"><img src={charSalut} alt="" draggable={false} /></div>
          <h2 className="kh-state-title">Aucun jeu détecté</h2>
          <p className="kh-state-text">
            Ajoute un jeu dans KiwiHub ou installe un jeu dans un lanceur pris en charge (Steam, Epic Games, Ubisoft Connect, Rockstar Games, EA), puis rafraîchis la bibliothèque.
          </p>
          <div className="kh-state-actions">
            <button type="button" className="kh-btn kh-btn-primary" onClick={() => void load()}>
              <RefreshCw /> Actualiser
            </button>
          </div>
        </div>
      ) : (
        <>
          {selected && selectedState && (
            <section className="kh-selected-panel" data-testid="library-selected" data-library-key={selected.key} aria-live="polite" aria-label="Jeu sélectionné">
              <div className="kh-selected-media">
                <EntryArtwork entry={selected} />
              </div>
              <div className="kh-selected-info">
                <div className="kh-selected-eyebrow"><Gamepad2 size={13} /> Jeu sélectionné</div>
                <h2 className="kh-selected-title">{selected.name}</h2>
                <div className="kh-selected-chips">
                  <span className="kh-chip">
                    <span className="kh-platform-dot" style={{ background: LAUNCHER_COLORS[selected.launcher.toLowerCase()] || "var(--kh-muted)" }} aria-hidden="true" />
                    {selected.launcherLabel || "Hors lanceur"}
                  </span>
                  <span className={`kh-chip ${selected.canLaunch ? "kh-chip-ready" : selectedState.danger ? "kh-chip-danger" : "kh-chip-warn"}`}>
                    <selectedState.Icon size={13} /> {selectedState.label}
                  </span>
                  {selected.isConfigured && <span className="kh-chip">KiwiHub</span>}
                  <span className="kh-chip"><Layers size={13} /> {selected.mods} mod{selected.mods > 1 ? "s" : ""}</span>
                  {selected.isMinecraft && <span className="kh-chip">Minecraft</span>}
                </div>
                <div className="kh-selected-meta">
                  <span>Profil actif : <strong>{selected.activeProfile || "aucun"}</strong></span>
                  <span className="kh-dot-sep" aria-hidden="true" />
                  <span>{selected.isConfigured ? "Configuré dans KiwiHub" : "Détecté sur ce PC"}</span>
                  {selected.steamAppId != null && (
                    <>
                      <span className="kh-dot-sep" aria-hidden="true" />
                      <span>Steam <strong>{selected.steamAppId}</strong></span>
                    </>
                  )}
                </div>
                {!selected.canLaunch && (
                  <div
                    id="library-launch-reason"
                    className={`kh-launch-reason${selectedState.danger ? " is-danger" : ""}`}
                    data-testid="library-reason"
                  >
                    <AlertTriangle />
                    <span>{selected.launchReason || "Lancement non pris en charge."}</span>
                  </div>
                )}
                <div className="kh-selected-actions">
                  <button
                    type="button"
                    data-testid="library-launch"
                    className="kh-btn kh-btn-primary kh-btn-launch"
                    disabled={!selected.canLaunch || busyKey !== null}
                    title={selected.canLaunch ? selected.launchReason : "Non pris en charge : " + selected.launchReason}
                    aria-describedby={!selected.canLaunch ? "library-launch-reason" : undefined}
                    onClick={() => launch(selected)}
                  >
                    {busyKey === selected.key ? <Loader2 className="animate-spin" /> : <Play />} Lancer
                  </button>
                  {selected.canInstall ? (
                    <button
                      type="button"
                      data-testid="library-install"
                      className="kh-btn"
                      disabled={busyKey !== null}
                      title={selected.installReason}
                      onClick={() => void runAction(selected, "libraryInstall")}
                    >
                      <Download /> Installer
                    </button>
                  ) : knownLauncherSelected ? (
                    <button
                      type="button"
                      data-testid="library-open-launcher"
                      className="kh-btn"
                      disabled={!selected.canOpenInLauncher || busyKey !== null}
                      title={selected.openInLauncherReason}
                      onClick={() => void runAction(selected, "libraryOpenInLauncher")}
                    >
                      <ExternalLink /> Ouvrir dans le lanceur
                    </button>
                  ) : null}
                  <button
                    type="button"
                    data-testid="library-open-folder"
                    className="kh-btn kh-btn-icon"
                    disabled={!selected.canOpenFolder || busyKey !== null}
                    title={selected.openFolderReason}
                    aria-label={`Ouvrir le dossier d'installation de ${selected.name}`}
                    onClick={() => void runAction(selected, "libraryOpenFolder")}
                  >
                    <FolderOpen />
                  </button>
                  <button
                    type="button"
                    data-testid="library-favorite-selected"
                    className="kh-btn kh-btn-ghost kh-btn-icon kh-btn-fav"
                    aria-label={selectedFav ? `Retirer ${selected.name} des favoris` : `Ajouter ${selected.name} aux favoris`}
                    aria-pressed={selectedFav}
                    title={selectedFav ? "Retirer des favoris" : "Ajouter aux favoris"}
                    disabled={busyKey !== null}
                    onClick={() => toggleFavorite(selected)}
                  >
                    <Star fill={selectedFav ? "currentColor" : "none"} />
                  </button>
                  <div className="kh-selected-price">
                    <PricePanel
                      settings={state.settings}
                      target={{ key: selected.key, name: selected.name, steamAppId: selected.steamAppId ?? null }}
                      variant="compact"
                      onToast={onToast}
                    />
                  </div>
                </div>
                {selectedStatus && (
                  <div
                    data-testid="library-status"
                    data-status={selectedStatus.status}
                    aria-live="polite"
                    className={`kh-selected-status ${
                      selectedStatus.status === "launched" || selectedStatus.status === "opened"
                        ? "is-ok"
                        : selectedStatus.status === "unsupported"
                          ? "is-warn"
                          : "is-error"
                    }`}
                  >
                    <strong>{selectedStatusText}</strong>
                    {!selectedStatusRedundant && selectedStatus.message ? <span> — {selectedStatus.message}</span> : null}
                  </div>
                )}
              </div>
            </section>
          )}

          <section className="kh-library-toolbar" aria-label="Recherche, filtres et tri de la bibliothèque">
            <div className="kh-toolbar-top">
              <label className="kh-search-field kh-toolbar-search">
                <Search />
                <span className="sr-only">Rechercher un jeu</span>
                <input
                  type="search"
                  maxLength={80}
                  placeholder="Rechercher un jeu…"
                  value={query}
                  onChange={(e) => setQuery(e.target.value)}
                  data-testid="library-search"
                  aria-label="Rechercher un jeu dans la bibliothèque"
                  spellCheck={false}
                  autoComplete="off"
                />
              </label>
              <div className="kh-select-wrap kh-toolbar-sort">
                <SlidersHorizontal className="kh-ico-leading" aria-hidden="true" />
                <select
                  className="kh-select"
                  value={sort}
                  onChange={(e) => setSort(e.target.value as SortId)}
                  data-testid="library-sort"
                  aria-label="Trier les jeux"
                >
                  {SORTS.map((s) => <option key={s.id} value={s.id}>{s.label}</option>)}
                </select>
                <ChevronDown className="kh-ico-chevron" aria-hidden="true" />
              </div>
              <button
                type="button"
                className="kh-btn kh-btn-soft kh-btn-icon"
                onClick={() => void load()}
                disabled={loading}
                data-testid="library-refresh"
                aria-label="Relire les lanceurs et actualiser la bibliothèque"
                title="Relire les lanceurs et actualiser la bibliothèque"
              >
                {loading ? <Loader2 className="animate-spin" /> : <RefreshCw />}
              </button>
            </div>
            <div className="kh-filter-row">
              <div className="kh-filter-pills" data-testid="library-filters" role="group" aria-label="Filtrer par plateforme">
                <button
                  type="button"
                  data-testid="library-filter-all"
                  aria-pressed={filter === "all"}
                  onClick={() => setFilter("all")}
                  className="kh-filter-pill"
                >
                  Tous <span className="kh-pill-count">{counts.all ?? 0}</span>
                </button>
                {launchers.map((l) => (
                  <button
                    key={l.id}
                    type="button"
                    data-testid={`library-filter-${l.id}`}
                    aria-pressed={filter === l.id}
                    title={l.note}
                    onClick={() => setFilter(l.id)}
                    className="kh-filter-pill"
                  >
                    <span className="kh-platform-dot" style={{ background: LAUNCHER_COLORS[l.id.toLowerCase()] || "var(--kh-muted)" }} aria-hidden="true" />
                    {l.label} <span className="kh-pill-count">{counts[l.id] ?? 0}</span>
                    {l.detected && <span className="kh-pill-detected" aria-hidden="true" title="Lanceur détecté" />}
                  </button>
                ))}
              </div>
              <span className="kh-result-count" aria-live="polite">
                {filtered.length} jeu{filtered.length > 1 ? "x" : ""}{filtered.length !== entries.length ? ` sur ${entries.length}` : ""}
              </span>
            </div>
          </section>

          {filtered.length === 0 ? (
            <div className="kh-state-panel" data-testid="library-filter-empty">
              <div className="kh-state-art is-small"><img src={emoteReflexion} alt="" draggable={false} /></div>
              <h2 className="kh-state-title">Aucun jeu ne correspond à ce filtre</h2>
              <p className="kh-state-text">Change de lanceur ou efface la recherche.</p>
            </div>
          ) : (
            <div className="kh-games-grid" data-testid="library-grid" aria-label="Jeux de la bibliothèque">
              {filtered.map((entry) => {
                const fav = favoriteSet.has(entry.key.toLowerCase());
                const st = stateOf(entry);
                const StateIcon = st.Icon;
                const isSelected = entry.key === selectedKey;
                const busy = busyKey === entry.key;
                return (
                  <div
                    key={entry.key}
                    role="button"
                    tabIndex={0}
                    aria-pressed={isSelected}
                    aria-label={`Sélectionner ${entry.name}${isSelected ? " (jeu sélectionné)" : ""}`}
                    data-testid="library-card"
                    data-library-key={entry.key}
                    data-launcher={entry.launcher}
                    data-configured={entry.isConfigured ? "true" : "false"}
                    data-can-launch={entry.canLaunch ? "true" : "false"}
                    className={`kh-game-card${isSelected ? " is-selected" : ""}`}
                    onClick={() => setSelectedKey(entry.key)}
                    onKeyDown={(e) => {
                      if (e.key === "Enter" || e.key === " ") {
                        e.preventDefault();
                        setSelectedKey(entry.key);
                      }
                    }}
                  >
                    <div className="kh-game-card-media">
                      <EntryArtwork entry={entry} />
                      {isSelected && (
                        <span className="kh-selected-flag"><Check /> Sélectionné</span>
                      )}
                      <button
                        type="button"
                        data-testid="library-favorite"
                        aria-label={fav ? `Retirer ${entry.name} des favoris` : `Ajouter ${entry.name} aux favoris`}
                        aria-pressed={fav}
                        title={fav ? "Retirer des favoris" : "Ajouter aux favoris"}
                        disabled={busyKey !== null}
                        onClick={(e) => {
                          e.stopPropagation();
                          toggleFavorite(entry);
                        }}
                        onKeyDown={(e) => e.stopPropagation()}
                        className="kh-fav-flag"
                      >
                        <Star fill={fav ? "currentColor" : "none"} />
                      </button>
                    </div>
                    <div className="kh-game-card-body">
                      <div className="kh-game-card-title" title={entry.name}>{entry.name}</div>
                      <div className="kh-game-card-meta">
                        <span className="kh-platform-tag" data-testid="library-launcher-badge">
                          <span className="kh-platform-dot" style={{ background: LAUNCHER_COLORS[entry.launcher.toLowerCase()] || "var(--kh-muted)" }} aria-hidden="true" />
                          {entry.launcherLabel || "Hors lanceur"}
                        </span>
                        <span
                          className={`kh-state-tag ${st.cls}`}
                          data-testid={!entry.canLaunch ? "library-unsupported-badge" : undefined}
                          title={!entry.canLaunch ? entry.launchReason : entry.launchReason || st.label}
                        >
                          <StateIcon /> {st.label}
                        </span>
                      </div>
                      <div className="kh-game-card-sub">
                        <span>{entry.mods} mod{entry.mods > 1 ? "s" : ""} · Profil : {entry.activeProfile || "aucun"}</span>
                        {busy && <Loader2 size={12} className="animate-spin shrink-0" />}
                      </div>
                    </div>
                  </div>
                );
              })}
            </div>
          )}

          <p className="kh-library-footnote">
            <ShieldCheck />
            <span>
              Détection en lecture seule : Steam (manifestes et bibliothèques), Epic Games (manifestes locaux), Ubisoft Connect, Rockstar Games et EA (clés d'installation standard). Aucun compte, cookie ou site de lanceur n'est consulté. Les protocoles EA et Rockstar ne sont pas activés faute de format vérifié : ces jeux utilisent l'exécutable direct lorsqu'il est trouvé. L'installation Steam n'apparaît que si la liste locale des jeux possédés est disponible.
            </span>
          </p>
        </>
      )}
    </div>
  );
}
