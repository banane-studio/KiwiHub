import { useCallback, useEffect, useMemo, useState } from "react";
import {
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
      <div className="w-full aspect-[16/10] rounded-[14px] overflow-hidden bg-white/[0.04] border border-line shrink-0">
        <img src={entry.artworkDataUrl} alt={`Illustration de ${entry.name}`} className="w-full h-full object-cover" onError={() => setBroken(true)} />
      </div>
    );
  }
  const [from, to] = FALLBACK_COLORS[stableIndex(entry.key || entry.name, FALLBACK_COLORS.length)];
  const avatar = AVATAR_FALLBACKS[stableIndex(entry.key || entry.name, AVATAR_FALLBACKS.length)];
  return (
    <div
      className="w-full aspect-[16/10] rounded-[14px] border border-white/10 shrink-0 flex items-center justify-center relative overflow-hidden select-none"
      style={{ background: `linear-gradient(140deg, ${from}, ${to})` }}
      aria-hidden="true"
    >
      <img src={avatar} alt="" className="w-[68px] h-[68px] object-contain drop-shadow-lg" draggable={false} />
    </div>
  );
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
  const [busyKey, setBusyKey] = useState<string | null>(null);
  const [statuses, setStatuses] = useState<Record<string, { status: string; message: string }>>({});

  const favoriteSet = useMemo(() => new Set((state.webPrefs?.favoriteGames ?? []).map((k) => k.toLowerCase())), [state.webPrefs?.favoriteGames]);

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

  const counts = useMemo(() => {
    const map: Record<string, number> = { all: entries.length };
    for (const e of entries) map[e.launcher] = (map[e.launcher] ?? 0) + 1;
    return map;
  }, [entries]);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    return entries.filter((e) => {
      if (filter !== "all" && e.launcher.toLowerCase() !== filter.toLowerCase()) return false;
      if (q.length === 0) return true;
      return e.name.toLowerCase().includes(q) || e.launcherLabel.toLowerCase().includes(q);
    });
  }, [entries, filter, query]);

  const configuredCount = entries.filter((e) => e.isConfigured).length;
  const detectedCount = entries.length - configuredCount;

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

  return (
    <div className="space-y-4" data-testid="library-page">
      <div className="rounded-[22px] border border-kiwi/20 bg-gradient-to-br from-kiwi/[0.10] via-panel to-panel p-5 flex items-start gap-4">
        <div className="w-11 h-11 rounded-[15px] bg-kiwi/15 border border-kiwi/30 text-kiwi flex items-center justify-center shrink-0">
          <Gamepad2 size={22} />
        </div>
        <div className="min-w-0 flex-1">
          <div className="text-[16px] font-extrabold tracking-tight">Bibliothèque multi-lanceurs</div>
          <div className="text-[12px] text-muted mt-1 leading-relaxed">
            Tous tes jeux Steam, Epic Games, Ubisoft Connect, Rockstar Games et EA réunis dans une seule grille. La détection est en lecture seule : KiwiHub ne modifie jamais les dossiers des lanceurs et ne lit aucun compte ni identifiant.
          </div>
          <div className="text-[11.5px] text-faint mt-2 flex items-center gap-2 flex-wrap">
            <span className="inline-flex items-center gap-1.5"><Layers size={12} className="text-kiwi" /> {payload?.total ?? 0} jeu{((payload?.total ?? 0) > 1) ? "x" : ""} · {configuredCount} configuré{configuredCount > 1 ? "s" : ""} · {detectedCount} détecté{detectedCount > 1 ? "s" : ""}</span>
            <span>•</span>
            <span className="inline-flex items-center gap-1.5"><ShieldCheck size={12} className="text-kiwi" /> Aucune interaction avec les sites des lanceurs</span>
          </div>
        </div>
        <img src={charSalut} alt="" className="hidden sm:block w-[98px] h-[98px] object-contain shrink-0 self-center -my-2 -mr-1 drop-shadow-lg" draggable={false} />
      </div>

      <div className="flex items-center justify-between gap-3 flex-wrap">
        <div className="flex items-center gap-2 flex-wrap" data-testid="library-filters">
          <button
            type="button"
            data-testid="library-filter-all"
            aria-pressed={filter === "all"}
            onClick={() => setFilter("all")}
            className={`rounded-full border px-3 py-1.5 text-[11px] font-semibold transition-colors focus-ring ${filter === "all" ? "border-kiwi/40 bg-kiwi/15 text-kiwi" : "border-line bg-white/[0.03] text-muted hover:text-ink hover:border-line-strong"}`}
          >
            Tous <span className="opacity-70">{counts.all ?? 0}</span>
          </button>
          {launchers.map((l) => (
            <button
              key={l.id}
              type="button"
              data-testid={`library-filter-${l.id}`}
              aria-pressed={filter === l.id}
              title={l.note}
              onClick={() => setFilter(l.id)}
              className={`rounded-full border px-3 py-1.5 text-[11px] font-semibold transition-colors focus-ring inline-flex items-center gap-1.5 ${filter === l.id ? "border-kiwi/40 bg-kiwi/15 text-kiwi" : "border-line bg-white/[0.03] text-muted hover:text-ink hover:border-line-strong"}`}
            >
              {l.label} <span className="opacity-70">{counts[l.id] ?? 0}</span>
              {l.detected && <span className="w-1.5 h-1.5 rounded-full bg-kiwi" aria-hidden="true" />}
            </button>
          ))}
        </div>
        <div className="flex items-center gap-2">
          <div className="relative w-full sm:w-[260px]">
            <span className="absolute left-3 top-1/2 -translate-y-1/2 text-faint pointer-events-none">
              <Search size={14} />
            </span>
            <input
              className="input h-9 pl-9 text-[12.5px]"
              type="search"
              placeholder="Rechercher un jeu…"
              value={query}
              onChange={(e) => setQuery(e.target.value)}
              data-testid="library-search"
              aria-label="Rechercher un jeu dans la bibliothèque"
              spellCheck={false}
              autoComplete="off"
            />
          </div>
          <button type="button" className="btn h-9" onClick={() => void load()} disabled={loading} data-testid="library-refresh" title="Relire les lanceurs et actualiser la bibliothèque">
            {loading ? <Loader2 size={14} className="animate-spin" /> : <RefreshCw size={14} />} Rafraîchir
          </button>
        </div>
      </div>

      {loading && !payload ? (
        <div className="rounded-[18px] border border-line bg-white/[0.02] p-10 flex flex-col items-center justify-center gap-3 text-[12px] text-muted" data-testid="library-loading">
          <Loader2 size={22} className="animate-spin text-kiwi" />
          Lecture de la bibliothèque…
        </div>
      ) : error ? (
        <div className="rounded-[18px] border border-danger/40 bg-danger/10 p-6 text-center" data-testid="library-error">
          <img src={charQuestion} alt="" className="w-[72px] h-[72px] mx-auto mb-2 object-contain" draggable={false} />
          <div className="text-[13px] font-semibold text-ink-soft">Bibliothèque indisponible</div>
          <div className="text-[11.5px] text-muted mt-1">{error}</div>
          <button type="button" className="btn btn-sm mt-4" onClick={() => void load()}>
            <RefreshCw size={13} /> Réessayer
          </button>
        </div>
      ) : entries.length === 0 ? (
        <div className="rounded-[18px] border border-dashed border-line bg-white/[0.02] p-8 text-center" data-testid="library-empty">
          <img src={charQuestion} alt="" className="w-[88px] h-[88px] mx-auto mb-2 object-contain" draggable={false} />
          <div className="text-[13px] font-semibold text-ink-soft">Aucun jeu trouvé</div>
          <div className="text-[11.5px] text-muted mt-1">
            Ajoute un jeu dans KiwiHub ou installe un jeu dans un lanceur pris en charge (Steam, Epic Games, Ubisoft Connect, Rockstar Games, EA), puis rafraîchis la bibliothèque.
          </div>
        </div>
      ) : filtered.length === 0 ? (
        <div className="rounded-[18px] border border-dashed border-line bg-white/[0.02] p-8 text-center" data-testid="library-filter-empty">
          <img src={emoteReflexion} alt="" className="w-[64px] h-[64px] mx-auto mb-1 object-contain" draggable={false} />
          <div className="text-[13px] font-semibold text-ink-soft">Aucun jeu ne correspond à ce filtre</div>
          <div className="text-[11.5px] text-muted mt-1">Change de lanceur ou efface la recherche.</div>
        </div>
      ) : (
        <div className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-3 2xl:grid-cols-4 gap-3.5" data-testid="library-grid">
          {filtered.map((entry) => {
            const fav = favoriteSet.has(entry.key.toLowerCase());
            const busy = busyKey === entry.key;
            const status = statuses[entry.key];
            const statusText = status ? STATUS_LABEL[status.status] ?? (status.status === "launched" ? "Lancé" : status.status) : "";
            const redundant = status ? status.message.toLowerCase().startsWith(statusText.toLowerCase()) : false;
            const knownLauncher = launchers.some((l) => l.id === entry.launcher.toLowerCase() && l.supported);
            return (
              <div
                key={entry.key}
                data-testid="library-card"
                data-library-key={entry.key}
                data-launcher={entry.launcher}
                data-configured={entry.isConfigured ? "true" : "false"}
                data-can-launch={entry.canLaunch ? "true" : "false"}
                className={`card card-hover rounded-[18px] p-3.5 flex flex-col gap-3 group ${entry.isConfigured ? "!border-kiwi/25" : ""}`}
              >
                <div className="relative">
                  <EntryArtwork entry={entry} />
                  <button
                    type="button"
                    data-testid="library-favorite"
                    aria-label={fav ? `Retirer ${entry.name} des favoris` : `Ajouter ${entry.name} aux favoris`}
                    aria-pressed={fav}
                    title={fav ? "Retirer des favoris" : "Ajouter aux favoris"}
                    disabled={busyKey !== null}
                    onClick={() => toggleFavorite(entry)}
                    className={`absolute top-2 right-2 w-8 h-8 rounded-[10px] border backdrop-blur flex items-center justify-center transition-colors focus-ring ${fav ? "bg-banana/20 border-banana/50 text-banana" : "bg-black/45 border-white/15 text-white/75 hover:text-banana hover:border-banana/40"}`}
                  >
                    <Star size={15} fill={fav ? "currentColor" : "none"} />
                  </button>
                  <div className="absolute top-2 left-2 flex flex-wrap gap-1 items-start max-w-[75%]">
                    <span className="badge bg-black/60 text-ink-soft border border-white/15 text-[9.5px] backdrop-blur" data-testid="library-launcher-badge">{entry.launcherLabel || "Hors launcher"}</span>
                    {entry.isConfigured && <span className="badge bg-kiwi/90 text-kiwi-ink border border-kiwi text-[9.5px] shadow">KiwiHub</span>}
                    {!entry.canLaunch && <span className="badge bg-danger/80 text-white border border-danger text-[9.5px] shadow" data-testid="library-unsupported-badge">Non pris en charge</span>}
                  </div>
                </div>
                <div className="min-w-0">
                  <div className="text-[13.5px] font-bold leading-tight truncate group-hover:text-kiwi transition-colors" title={entry.name}>{entry.name}</div>
                  <div className="flex items-center gap-2 flex-wrap mt-2 text-[10.5px]">
                    <span className="inline-flex items-center gap-1 rounded-full border border-line bg-white/[0.04] px-2 py-0.5 text-ink-soft">
                      <Layers size={10.5} className="text-kiwi" /> {entry.mods} mod{entry.mods > 1 ? "s" : ""}
                    </span>
                    {entry.isMinecraft && <span className="inline-flex items-center rounded-full border border-line bg-white/[0.04] px-2 py-0.5 text-muted">Minecraft</span>}
                    {entry.isConfigured && <span className="inline-flex items-center rounded-full border border-line bg-white/[0.04] px-2 py-0.5 text-muted">Configuré</span>}
                  </div>
                  <div className="text-[10.5px] text-faint mt-2 truncate">
                    Profil actif : <span className="text-ink-soft font-semibold">{entry.activeProfile || "aucun"}</span>
                  </div>
                  {!entry.canLaunch && (
                    <div className="text-[10.5px] text-warn mt-1.5 leading-snug" data-testid="library-reason">{entry.launchReason}</div>
                  )}
                  <PricePanel
                    settings={state.settings}
                    target={{ key: entry.key, name: entry.name, steamAppId: entry.steamAppId ?? null }}
                    variant="compact"
                    onToast={onToast}
                  />
                </div>
                <div className="flex flex-col gap-2 mt-auto">
                  <div className="flex items-center gap-2 flex-wrap">
                    <button
                      type="button"
                      data-testid="library-launch"
                      className="btn btn-primary btn-sm flex-1 min-w-[86px]"
                      disabled={!entry.canLaunch || busyKey !== null}
                      title={entry.canLaunch ? entry.launchReason : "Non pris en charge : " + entry.launchReason}
                      onClick={() => launch(entry)}
                    >
                      {busy ? <Loader2 size={13} className="animate-spin" /> : <Play size={13} />} Lancer
                    </button>
                    {entry.canInstall ? (
                      <button
                        type="button"
                        data-testid="library-install"
                        className="btn btn-sm"
                        disabled={busyKey !== null}
                        title={entry.installReason}
                        onClick={() => void runAction(entry, "libraryInstall")}
                      >
                        <Download size={13} /> Installer
                      </button>
                    ) : knownLauncher ? (
                      <button
                        type="button"
                        data-testid="library-open-launcher"
                        className="btn btn-sm"
                        disabled={!entry.canOpenInLauncher || busyKey !== null}
                        title={entry.canOpenInLauncher ? entry.openInLauncherReason : entry.openInLauncherReason}
                        onClick={() => void runAction(entry, "libraryOpenInLauncher")}
                      >
                        <ExternalLink size={13} /> Ouvrir dans le lanceur
                      </button>
                    ) : null}
                    <button
                      type="button"
                      data-testid="library-open-folder"
                      className="btn btn-sm !px-2.5"
                      disabled={!entry.canOpenFolder || busyKey !== null}
                      title={entry.canOpenFolder ? entry.openFolderReason : entry.openFolderReason}
                      aria-label={`Ouvrir le dossier d'installation de ${entry.name}`}
                      onClick={() => void runAction(entry, "libraryOpenFolder")}
                    >
                      <FolderOpen size={14} />
                    </button>
                  </div>
                  {status && (
                    <div
                      data-testid="library-status"
                      data-status={status.status}
                      aria-live="polite"
                      className={`rounded-[10px] border px-2.5 py-1.5 text-[10.5px] leading-snug ${
                        status.status === "launched" || status.status === "opened"
                          ? "border-kiwi/30 bg-kiwi/10 text-kiwi"
                          : status.status === "unsupported"
                            ? "border-warn/30 bg-warn/10 text-warn"
                            : "border-danger/30 bg-danger/10 text-danger"
                      }`}
                    >
                      <span className="font-bold">{statusText}</span>
                      {!redundant && status.message ? <span> — {status.message}</span> : null}
                    </div>
                  )}
                </div>
              </div>
            );
          })}
        </div>
      )}

      <div className="rounded-[15px] border border-line bg-white/[0.02] px-4 py-3 text-[11px] text-faint leading-relaxed flex items-start gap-2.5">
        <ShieldCheck size={15} className="text-kiwi shrink-0 mt-0.5" />
        <span>
          Détection en lecture seule : Steam (manifestes et bibliothèques), Epic Games (manifestes locaux), Ubisoft Connect, Rockstar Games et EA (clés d'installation standard). Aucun compte, cookie ou site de lanceur n'est consulté. Les protocoles EA et Rockstar ne sont pas activés faute de format vérifié : ces jeux utilisent l'exécutable direct lorsqu'il est trouvé. L'installation Steam n'apparaît que si la liste locale des jeux possédés est disponible.
        </span>
      </div>
    </div>
  );
}
