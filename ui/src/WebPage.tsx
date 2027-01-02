import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent } from "react";
import {
  ArrowLeft,
  ArrowRight,
  BookOpen,
  ExternalLink,
  Gamepad2,
  Globe,
  History,
  Home,
  Layers,
  Loader2,
  Lock,
  RotateCw,
  Search,
  Settings2,
  ShieldCheck,
  Star
} from "lucide-react";
import { call, on } from "./bridge";
import { PricePanel } from "./PricePanel";
import type { AppState, GameInfo, WebState } from "./types";
import charQuestion from "./assets/mascot/char-question.png";
import charSalut from "./assets/mascot/char-salut.png";
import emoteReflexion from "./assets/mascot/emote-reflexion.png";
import avatarFallback01 from "./assets/mascot/avatar-fallback-01.png";
import avatarFallback02 from "./assets/mascot/avatar-fallback-02.png";
import avatarFallback03 from "./assets/mascot/avatar-fallback-03.png";
import avatarFallback04 from "./assets/mascot/avatar-fallback-04.png";

const AVATAR_FALLBACKS = [avatarFallback01, avatarFallback02, avatarFallback03, avatarFallback04];

const EMPTY_STATE: WebState = {
  enabled: true,
  created: false,
  visible: false,
  url: "",
  title: "",
  canGoBack: false,
  canGoForward: false,
  loading: false,
  error: "",
  blockedRequests: 0,
  recent: []
};

type ProviderIcon = "nexus" | "thunderstore" | "modrinth" | "curseforge" | "doc";

type FixedLink = {
  title: string;
  subtitle: string;
  url: string;
  icon: ProviderIcon;
};

const FIXED_LINKS: FixedLink[] = [
  { title: "Nexus Mods", subtitle: "Accueil du site", url: "https://www.nexusmods.com/", icon: "nexus" },
  { title: "Thunderstore", subtitle: "Accueil du site", url: "https://thunderstore.io/", icon: "thunderstore" },
  { title: "Modrinth", subtitle: "Accueil du site", url: "https://modrinth.com/", icon: "modrinth" },
  { title: "CurseForge", subtitle: "Accueil du site", url: "https://www.curseforge.com/", icon: "curseforge" },
  { title: "Documentation Modrinth", subtitle: "docs.modrinth.com", url: "https://docs.modrinth.com/", icon: "doc" },
  { title: "Support CurseForge", subtitle: "support.curseforge.com", url: "https://support.curseforge.com/", icon: "doc" }
];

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

function stableColor(key: string): [string, string] {
  let hash = 0;
  for (let i = 0; i < key.length; i++) hash = (hash * 31 + key.charCodeAt(i)) | 0;
  return FALLBACK_COLORS[Math.abs(hash) % FALLBACK_COLORS.length];
}

function stableAvatar(key: string): string {
  let hash = 0;
  for (let i = 0; i < key.length; i++) hash = (hash * 31 + key.charCodeAt(i)) | 0;
  return AVATAR_FALLBACKS[Math.abs(hash) % AVATAR_FALLBACKS.length];
}

function initialsOf(name: string): string {
  const words = name.trim().split(/\s+/).filter(Boolean);
  if (words.length === 0) return "?";
  if (words.length === 1) return words[0].slice(0, 2).toUpperCase();
  return (words[0][0] + words[1][0]).toUpperCase();
}

function hostOf(url: string): string {
  try {
    return new URL(url).hostname.replace(/^www\./, "");
  } catch {
    return "";
  }
}

function ProviderIcon({ kind }: { kind: ProviderIcon }) {
  const letter = kind === "nexus" ? "N" : kind === "thunderstore" ? "T" : kind === "modrinth" ? "M" : kind === "curseforge" ? "C" : "?";
  return (
    <span className="w-9 h-9 rounded-[12px] bg-kiwi/12 border border-kiwi/25 text-kiwi font-extrabold text-[15px] flex items-center justify-center shrink-0">
      {kind === "doc" ? <BookOpen size={17} /> : letter}
    </span>
  );
}

function GameArtwork({ game, size }: { game: GameInfo; size: "card" | "banner" }) {
  const [broken, setBroken] = useState(false);
  useEffect(() => setBroken(false), [game.artworkDataUrl]);
  const [from, to] = stableColor(game.key || game.name);
  const box = size === "banner" ? "w-[148px] h-[148px] rounded-[20px]" : "w-full aspect-[16/10] rounded-[14px]";
  const avatarClass = size === "banner" ? "w-[112px] h-[112px]" : "w-[68px] h-[68px]";
  if (game.artworkDataUrl && !broken) {
    return (
      <div className={`${box} overflow-hidden bg-white/[0.04] border border-line shrink-0`}>
        <img src={game.artworkDataUrl} alt={`Illustration de ${game.name}`} className="w-full h-full object-cover" onError={() => setBroken(true)} />
      </div>
    );
  }
  return (
    <div
      className={`${box} border border-white/10 shrink-0 flex items-center justify-center relative overflow-hidden select-none`}
      style={{ background: `linear-gradient(140deg, ${from}, ${to})` }}
      aria-hidden="true"
    >
      <img src={stableAvatar(game.key || game.name)} alt="" className={`${avatarClass} object-contain drop-shadow-lg`} draggable={false} />
    </div>
  );
}

function profileFor(game: GameInfo) {
  return game.profiles.find((p) => p.active) ?? (game.activeProfile ? game.profiles.find((p) => p.name === game.activeProfile) : undefined) ?? null;
}

function providerLinks(game: GameInfo) {
  const domain = (game.nexusGameDomain ?? "").trim().replace(/[^a-zA-Z0-9_-]/g, "");
  const community = (game.community ?? "").trim();
  return {
    domain,
    links: [
      {
        id: "nexus" as const,
        title: domain ? "Nexus Mods" : "Configurer le domaine",
        subtitle: domain ? `Domaine : ${domain}` : "Domaine Nexus non renseigné",
        url: domain ? `https://www.nexusmods.com/${encodeURIComponent(domain)}` : "",
        requiresNexusConfig: !domain
      },
      {
        id: "thunderstore" as const,
        title: "Thunderstore",
        subtitle: community ? `Communauté : ${community}` : "Catalogue général",
        url: community ? `https://thunderstore.io/c/${encodeURIComponent(community)}/` : "https://thunderstore.io/",
        requiresNexusConfig: false
      },
      {
        id: "modrinth" as const,
        title: "Modrinth",
        subtitle: "Mods, ressources et modpacks",
        url: "https://modrinth.com/",
        requiresNexusConfig: false
      },
      {
        id: "curseforge" as const,
        title: "CurseForge",
        subtitle: game.isMinecraft ? "Mods, packs et ressources Minecraft" : "Mods et packs de jeux",
        url: game.isMinecraft ? "https://www.curseforge.com/minecraft" : "https://www.curseforge.com/",
        requiresNexusConfig: false
      }
    ]
  };
}

export default function WebPage({
  state,
  onToast,
  onConfigureNexus,
  onSetFavorite
}: {
  state: AppState;
  onToast: (kind: "success" | "error" | "info", title: string, message?: string) => void;
  onConfigureNexus: (game: GameInfo) => void;
  onSetFavorite: (key: string, favorite: boolean) => Promise<void> | void;
}) {
  const [web, setWeb] = useState<WebState>(EMPTY_STATE);
  const [addr, setAddr] = useState("");
  const [busy, setBusy] = useState(false);
  const [query, setQuery] = useState("");
  const [selectedKey, setSelectedKey] = useState<string | null>(null);
  const placeholderRef = useRef<HTMLDivElement>(null);

  const applyWebState = useCallback((s: WebState) => {
    setWeb({
      ...EMPTY_STATE,
      ...s,
      blockedRequests: Math.max(0, Number(s.blockedRequests) || 0),
      recent: Array.isArray(s.recent) ? s.recent : []
    });
  }, []);

  const activeGame = state.games.find((g) => g.key === state.activeGameKey) ?? state.games[0] ?? null;
  const favorites = state.webPrefs?.favoriteGames ?? [];
  const favoriteSet = useMemo(() => new Set(favorites), [favorites]);

  const selectedGame = useMemo(() => {
    if (!selectedKey) return null;
    return state.games.find((g) => g.key === selectedKey) ?? null;
  }, [selectedKey, state.games]);

  useEffect(() => {
    if (selectedKey && !selectedGame) setSelectedKey(null);
  }, [selectedKey, selectedGame]);

  const sortedGames = useMemo(() => {
    const needle = query.trim().toLowerCase();
    const filtered = needle
      ? state.games.filter((g) =>
          [g.name, g.key, g.community, g.loaderName, g.nexusGameDomain].some((v) => (v ?? "").toLowerCase().includes(needle))
        )
      : state.games;
    return [...filtered].sort((a, b) => {
      const fa = favoriteSet.has(a.key) ? 0 : 1;
      const fb = favoriteSet.has(b.key) ? 0 : 1;
      if (fa !== fb) return fa - fb;
      if (fa === 0) {
        const ia = favorites.indexOf(a.key);
        const ib = favorites.indexOf(b.key);
        if (activeGame && a.key === activeGame.key) return -1;
        if (activeGame && b.key === activeGame.key) return 1;
        return ia - ib;
      }
      if (activeGame && a.key === activeGame.key) return -1;
      if (activeGame && b.key === activeGame.key) return 1;
      return 0;
    });
  }, [state.games, query, favoriteSet, favorites, activeGame]);

  useEffect(() => {
    let alive = true;
    const keep = state.webPrefs?.keepWebPageInBackground !== false;
    void (async () => {
      try {
        const s = await call<WebState>("webState");
        if (!alive) return;
        if (keep && s.created && s.url) {
          // Page conservee en arriere-plan : la reafficher sans la recharger.
          const shown = await call<WebState>("webShow");
          if (!alive) return;
          applyWebState(shown);
          setAddr(shown.url || "");
        } else {
          applyWebState(s);
          setAddr(s.url || "");
        }
      } catch {
        /* etat initial indisponible */
      }
    })();
    const off = on("webState", (s: WebState) => applyWebState(s));
    return () => {
      alive = false;
      off();
      void call("webHide").catch(() => {});
    };
  }, [applyWebState, state.webPrefs?.keepWebPageInBackground]);

  useEffect(() => {
    if (!web.visible) setAddr("");
    else if (web.url) setAddr(web.url);
  }, [web.url, web.visible]);

  const reportBounds = useCallback(() => {
    const el = placeholderRef.current;
    if (!el) return;
    const r = el.getBoundingClientRect();
    void call("webSetBounds", {
      x: r.left,
      y: r.top,
      width: r.width,
      height: r.height,
      scale: window.devicePixelRatio || 1
    }).catch(() => {});
  }, []);

  useEffect(() => {
    if (!web.visible) return;
    const el = placeholderRef.current;
    reportBounds();
    const ro = new ResizeObserver(reportBounds);
    if (el) ro.observe(el);
    window.addEventListener("resize", reportBounds);
    const t = window.setTimeout(reportBounds, 120);
    return () => {
      ro.disconnect();
      window.removeEventListener("resize", reportBounds);
      window.clearTimeout(t);
    };
  }, [web.visible, reportBounds]);

  const openLink = useCallback(
    async (url: string) => {
      if (busy) return;
      setBusy(true);
      try {
        const s = await call<WebState>("webOpen", { url });
        applyWebState(s);
        setAddr(s.url || "");
        if (url.toLowerCase().startsWith("nxm://")) {
          onToast("info", "Lien nxm:// transmis", "Le flux Nexus habituel de KiwiHub prend le relais.");
        }
      } catch (e: any) {
        onToast("error", "Ouverture impossible", e?.message || "URL refusée.");
      } finally {
        setBusy(false);
      }
    },
    [busy, onToast, applyWebState]
  );

  const submitAddress = async (ev: FormEvent) => {
    ev.preventDefault();
    const raw = addr.trim();
    if (!raw || busy) return;
    setBusy(true);
    try {
      const s = await call<WebState>("webNavigate", { url: raw });
      applyWebState(s);
      setAddr(s.url || "");
      if (raw.toLowerCase().startsWith("nxm://")) onToast("info", "Lien nxm:// transmis", "Le flux Nexus habituel de KiwiHub prend le relais.");
    } catch (e: any) {
      onToast("error", "Navigation refusée", e?.message || "URL refusée par la politique du module Web.");
      setAddr(web.url || "");
    } finally {
      setBusy(false);
    }
  };

  const run = async (cmd: "webBack" | "webForward" | "webReload") => {
    if (busy || !web.visible) return;
    setBusy(true);
    try {
      const s = await call<WebState>(cmd);
      applyWebState(s);
      if (!s.visible) setAddr(s.url || "");
    } catch (e: any) {
      onToast("error", "Navigation", e?.message || "Action impossible.");
    } finally {
      setBusy(false);
    }
  };

  const goHome = async () => {
    if (busy) return;
    setBusy(true);
    try {
      const s = await call<WebState>("webGoHome");
      applyWebState(s);
      setAddr("");
      setSelectedKey(null);
    } catch (e: any) {
      onToast("error", "Accueil", e?.message || "Action impossible.");
    } finally {
      setBusy(false);
    }
  };

  const openDefault = () => {
    if (!web.url) return;
    void call("openUrl", { url: web.url }).catch((e: any) => onToast("error", "Ouverture impossible", e?.message || "URL refusée."));
  };

  const toggleFavorite = (game: GameInfo) => {
    void Promise.resolve(onSetFavorite(game.key, !favoriteSet.has(game.key)));
  };

  const blockedLabel = web.blockedRequests > 1 ? `${web.blockedRequests} requêtes bloquées` : `${web.blockedRequests} requête bloquée`;

  const renderFixedLink = (c: FixedLink) => (
    <button
      key={c.url + c.title}
      type="button"
      disabled={busy}
      onClick={() => void openLink(c.url)}
      data-web-link={c.url}
      className="rounded-[13px] border border-line bg-white/[0.02] hover:border-kiwi/35 hover:bg-kiwi/[0.06] transition-colors px-3 py-2.5 text-left flex items-center gap-2.5 disabled:opacity-60"
    >
      <ProviderIcon kind={c.icon} />
      <span className="min-w-0 flex-1">
        <span className="block text-[12px] font-semibold truncate">{c.title}</span>
        <span className="block text-[10.5px] text-faint truncate">{c.subtitle}</span>
      </span>
    </button>
  );

  return (
    <div className="h-full min-h-0 flex flex-col gap-4" data-testid="web-module">
      {/* Barre de navigation */}
      <div className="card rounded-[20px] p-3 flex flex-col gap-2.5">
        <div className="flex items-center gap-2">
          <div className="flex items-center gap-1.5">
            <button type="button" className="btn btn-sm !px-2.5" title="Précédent" aria-label="Précédent" data-action="web-back" disabled={!web.visible || !web.canGoBack || busy} onClick={() => void run("webBack")}>
              <ArrowLeft size={15} />
            </button>
            <button type="button" className="btn btn-sm !px-2.5" title="Suivant" aria-label="Suivant" data-action="web-forward" disabled={!web.visible || !web.canGoForward || busy} onClick={() => void run("webForward")}>
              <ArrowRight size={15} />
            </button>
            <button type="button" className="btn btn-sm !px-2.5" title="Recharger" aria-label="Recharger" data-action="web-reload" disabled={!web.visible || !web.created || busy} onClick={() => void run("webReload")}>
              {busy ? <Loader2 size={15} className="animate-spin" /> : <RotateCw size={15} />}
            </button>
          </div>
          <form className="flex-1 min-w-0 flex items-center gap-2" onSubmit={(e) => void submitAddress(e)} data-testid="web-address-form">
            <div className="relative flex-1 min-w-0">
              <span className="absolute left-3 top-1/2 -translate-y-1/2 text-kiwi/80 pointer-events-none">
                <Lock size={13} />
              </span>
              <input
                className="input h-9 pl-8 font-mono text-[12px]"
                placeholder="Adresse https:// ou lien nxm://"
                value={addr}
                onChange={(e) => setAddr(e.target.value)}
                spellCheck={false}
                autoComplete="off"
                data-testid="web-address"
                aria-label="Adresse"
              />
            </div>
            <button type="submit" className="btn btn-primary h-9" disabled={busy || !addr.trim()} data-action="web-go">
              <Globe size={14} /> Aller
            </button>
          </form>
          <div className="flex items-center gap-1.5">
            <button type="button" className="btn btn-sm" title="Accueil du module Web" data-action="web-home" disabled={busy} onClick={() => void goHome()}>
              <Home size={14} /> Accueil
            </button>
            <button type="button" className="btn btn-sm" title="Ouvrir la page dans le navigateur par défaut" data-action="web-open-external" disabled={!web.visible || !web.url || busy} onClick={openDefault}>
              <ExternalLink size={14} /> Ouvrir dans le navigateur par défaut
            </button>
          </div>
        </div>
        <div className="flex items-center gap-2 text-[11px] text-faint flex-wrap">
          <span className="inline-flex items-center gap-1 text-kiwi">
            <ShieldCheck size={12} /> Navigateur isolé (sans pont KiwiHub)
          </span>
          <span>•</span>
          <span>Domaines autorisés : nexusmods.com, thunderstore.io, modrinth.com, curseforge.com et leurs sous-domaines.</span>
          <span>•</span>
          <span className="inline-flex items-center gap-1" data-testid="web-blocked-count" title="Requêtes publicitaires ou de traqueur bloquées depuis l'ouverture du module">
            <ShieldCheck size={12} /> {blockedLabel}
          </span>
          {web.visible && web.title && (
            <>
              <span>•</span>
              <span className="text-muted truncate max-w-[360px]">{web.title}</span>
            </>
          )}
        </div>
      </div>

      {web.error && (
        <div className="rounded-[14px] border border-warn/30 bg-warn/10 px-4 py-2.5 text-[12px] text-warn" data-testid="web-error">
          {web.error}
        </div>
      )}

      {web.visible ? (
        <div className="relative flex-1 min-h-0">
          <div ref={placeholderRef} className="absolute inset-0 rounded-[20px] border border-line bg-[#0b0e14] flex items-center justify-center text-muted overflow-hidden" data-testid="web-viewport">
            <div className="flex flex-col items-center gap-2 text-[12px]">
              {web.loading ? <Loader2 size={22} className="animate-spin text-kiwi" /> : <Globe size={22} className="text-kiwi/70" />}
              <span>{web.loading ? "Chargement de la page…" : "Page affichée dans le navigateur isolé"}</span>
            </div>
          </div>
        </div>
      ) : selectedGame ? (
        <div className="flex-1 min-h-0 overflow-y-auto pr-1 space-y-5" data-testid="web-profile" data-game-key={selectedGame.key}>
          <div className="flex items-center justify-between gap-2">
            <button
              type="button"
              className="btn btn-sm"
              data-testid="web-profile-back"
              data-action="web-profile-back"
              disabled={busy}
              onClick={() => setSelectedKey(null)}
            >
              <ArrowLeft size={14} /> Retour à la grille
            </button>
            <button
              type="button"
              className={`btn btn-sm ${favoriteSet.has(selectedGame.key) ? "!border-banana/40 !text-banana" : ""}`}
              data-testid="web-profile-favorite"
              aria-pressed={favoriteSet.has(selectedGame.key)}
              onClick={() => toggleFavorite(selectedGame)}
            >
              <Star size={14} fill={favoriteSet.has(selectedGame.key) ? "currentColor" : "none"} /> {favoriteSet.has(selectedGame.key) ? "Épinglé" : "Épingler"}
            </button>
          </div>

          {/* Bandeau du jeu */}
          <div className="rounded-[22px] border border-kiwi/20 bg-gradient-to-br from-kiwi/[0.09] via-panel to-panel p-5 flex flex-col sm:flex-row items-start gap-5">
            <GameArtwork game={selectedGame} size="banner" />
            <div className="min-w-0 flex-1">
              <div className="flex items-center gap-2 flex-wrap">
                <h2 className="text-[20px] font-extrabold tracking-tight">{selectedGame.name}</h2>
                {activeGame?.key === selectedGame.key && (
                  <span className="badge bg-kiwi/15 text-kiwi border border-kiwi/30 text-[10px]">Jeu actif</span>
                )}
                {favoriteSet.has(selectedGame.key) && (
                  <span className="badge bg-banana/12 text-banana border border-banana/30 text-[10px]">Épinglé</span>
                )}
                <span className="badge bg-white/[0.05] text-muted border border-line text-[10px]">
                  {selectedGame.isMinecraft ? "Minecraft" : selectedGame.community || "jeu"}
                </span>
              </div>
              <div className="text-[12px] text-muted mt-2 leading-relaxed">
                Sélectionne un site de mods pour l'ouvrir dans le navigateur isolé du module Web. Les liens des quatre domaines autorisés s'affichent ici ; les autres restent accessibles via la barre d'adresse ou le navigateur par défaut.
              </div>
              <div className="flex items-center gap-2 flex-wrap mt-3 text-[11px]">
                <span className="inline-flex items-center gap-1.5 rounded-full border border-line bg-white/[0.03] px-2.5 py-1 text-ink-soft">
                  <Layers size={12} className="text-kiwi" /> {selectedGame.loaderName || "Loader non défini"}
                </span>
                <span className="inline-flex items-center gap-1.5 rounded-full border border-line bg-white/[0.03] px-2.5 py-1 text-ink-soft">
                  <Gamepad2 size={12} className="text-kiwi" /> Profil actif : <span className="font-semibold">{selectedGame.activeProfile || "aucun"}</span>
                </span>
                <span className="inline-flex items-center gap-1.5 rounded-full border border-line bg-white/[0.03] px-2.5 py-1 text-ink-soft">
                  {(() => {
                    const p = profileFor(selectedGame);
                    const count = p?.mods ?? 0;
                    return `${count} mod${count > 1 ? "s" : ""} installé${count > 1 ? "s" : ""}`;
                  })()}
                </span>
              </div>
            </div>
          </div>

          <PricePanel
            settings={state.settings}
            target={{ key: selectedGame.key, name: selectedGame.name, steamAppId: selectedGame.steamAppId ?? null }}
            variant="full"
            onToast={onToast}
          />

          {/* Boutons fournisseurs */}
          <section className="space-y-2.5">
            <div className="flex items-center gap-2 px-0.5">
              <span className="w-1.5 h-1.5 rounded-full bg-kiwi" />
              <h3 className="text-[12px] font-bold uppercase tracking-[0.08em] text-ink-soft">Sites de mods</h3>
            </div>
            <div className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-4 gap-3">
              {providerLinks(selectedGame).links.map((l) => {
                const isConfig = l.requiresNexusConfig;
                return (
                  <button
                    key={l.id}
                    type="button"
                    disabled={busy}
                    onClick={() => {
                      if (isConfig) onConfigureNexus(selectedGame);
                      else void openLink(l.url);
                    }}
                    data-web-provider={isConfig ? "nexus-configure" : l.id}
                    data-testid={isConfig ? "web-configure-nexus" : undefined}
                    data-web-link={isConfig ? undefined : l.url}
                    title={isConfig ? "Ouvrir Réglages > Jeu pour renseigner le domaine Nexus" : `Ouvrir ${l.title} dans le navigateur isolé`}
                    className={`card card-hover rounded-[18px] p-4 text-left flex flex-col gap-2.5 group disabled:opacity-60 ${isConfig ? "!border-warn/30 hover:!border-warn/50" : ""}`}
                  >
                    <div className="flex items-start gap-3">
                      {isConfig ? (
                        <span className="w-9 h-9 rounded-[12px] bg-warn/12 border border-warn/30 text-warn flex items-center justify-center shrink-0">
                          <Settings2 size={17} />
                        </span>
                      ) : (
                        <ProviderIcon kind={l.id} />
                      )}
                      <div className="min-w-0 flex-1">
                        <div className="text-[13.5px] font-bold leading-tight group-hover:text-kiwi transition-colors flex items-center gap-1.5">
                          {l.title}
                          {isConfig && <Settings2 size={12} className="text-warn shrink-0" />}
                        </div>
                        <div className="text-[11px] text-faint mt-0.5 truncate">{!isConfig ? hostOf(l.url) : "Réglages > Jeu"}</div>
                      </div>
                    </div>
                    <div className="text-[11.5px] text-muted leading-snug">{l.subtitle}</div>
                  </button>
                );
              })}
            </div>
          </section>

          <div className="rounded-[18px] border border-line bg-white/[0.02] p-4 flex items-start gap-3">
            <ShieldCheck size={17} className="text-kiwi shrink-0 mt-0.5" />
            <div className="text-[11.5px] text-muted leading-relaxed">
              <span className="text-ink-soft font-semibold">Navigateur isolé :</span> les liens ci-dessus s'ouvrent dans le navigateur intégré du module, sans accès au pont KiwiHub. Les publicités et traqueurs connus peuvent être filtrés selon les réglages de confidentialité (Réglages &gt; Modules &gt; Web) ; les domaines autorisés et la connexion Nexus ne sont jamais bloqués.
            </div>
          </div>
        </div>
      ) : (
        <div className="flex-1 min-h-0 overflow-y-auto pr-1 space-y-5" data-testid="web-home">
          {/* Bandeau d'accueil */}
          <div className="rounded-[22px] border border-kiwi/20 bg-gradient-to-br from-kiwi/[0.10] via-panel to-panel p-5 flex items-start gap-4">
            <div className="w-11 h-11 rounded-[15px] bg-kiwi/15 border border-kiwi/30 text-kiwi flex items-center justify-center shrink-0">
              <Globe size={22} />
            </div>
            <div className="min-w-0 flex-1">
              <div className="text-[16px] font-extrabold tracking-tight">Web — profils de jeux et sites de mods</div>
              <div className="text-[12px] text-muted mt-1 leading-relaxed">
                Choisis un jeu pour retrouver ses liens Nexus Mods, Thunderstore, Modrinth et CurseForge dans un navigateur intégré séparé et isolé. Les cookies de session restent dans son profil dédié pour rester connecté à Nexus Mods ; mots de passe et remplissage automatique sont désactivés.
              </div>
              <div className="text-[11.5px] text-faint mt-2 flex items-center gap-2 flex-wrap">
                <span className="inline-flex items-center gap-1"><Gamepad2 size={12} /> Jeu actif : <span className="text-ink-soft font-semibold">{activeGame?.name ?? "aucun"}</span></span>
                <span>•</span>
                <span>Les liens nxm:// sont transmis au flux Nexus de KiwiHub.</span>
              </div>
            </div>
            <img src={charSalut} alt="" className="hidden sm:block w-[98px] h-[98px] object-contain shrink-0 self-center -my-2 -mr-1 drop-shadow-lg" draggable={false} data-asset="char-salut" />
          </div>

          {/* Recherche + grille de jeux */}
          <section className="space-y-3" data-testid="web-game-grid">
            <div className="flex items-center justify-between gap-3 flex-wrap px-0.5">
              <div className="flex items-center gap-2">
                <span className="w-1.5 h-1.5 rounded-full bg-kiwi" />
                <h3 className="text-[12px] font-bold uppercase tracking-[0.08em] text-ink-soft">Profils de jeux</h3>
                <span className="badge bg-white/[0.05] text-muted border border-line text-[10px]">{sortedGames.length} / {state.games.length}</span>
              </div>
              <div className="relative w-full sm:w-[300px]">
                <span className="absolute left-3 top-1/2 -translate-y-1/2 text-faint pointer-events-none">
                  <Search size={14} />
                </span>
                <input
                  className="input h-9 pl-9 text-[12.5px]"
                  type="search"
                  placeholder="Rechercher un jeu…"
                  value={query}
                  onChange={(e) => setQuery(e.target.value)}
                  data-testid="web-game-search"
                  aria-label="Rechercher un jeu"
                  spellCheck={false}
                  autoComplete="off"
                />
              </div>
            </div>

            {state.games.length === 0 ? (
              <div className="rounded-[18px] border border-dashed border-line bg-white/[0.02] p-8 text-center" data-testid="web-no-game-empty">
                <img src={charQuestion} alt="" className="w-[88px] h-[88px] mx-auto mb-2 object-contain" draggable={false} />
                <div className="text-[13px] font-semibold text-ink-soft">Aucun jeu configuré</div>
                <div className="text-[11.5px] text-muted mt-1">Ajoute un jeu pour retrouver ici ses liens de mods et son profil actif. Les liens fixes restent disponibles plus bas.</div>
              </div>
            ) : sortedGames.length === 0 ? (
              <div className="rounded-[18px] border border-dashed border-line bg-white/[0.02] p-8 text-center" data-testid="web-game-search-empty">
                <img src={emoteReflexion} alt="" className="w-[64px] h-[64px] mx-auto mb-1 object-contain" draggable={false} />
                <div className="text-[13px] font-semibold text-ink-soft">Aucun jeu ne correspond à « {query.trim()} »</div>
                <div className="text-[11.5px] text-muted mt-1">Essaie un autre nom de jeu, de loader ou de communauté.</div>
              </div>
            ) : (
              <div className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-3 2xl:grid-cols-4 gap-3.5">
                {sortedGames.map((g) => {
                  const isFav = favoriteSet.has(g.key);
                  const isActive = activeGame?.key === g.key;
                  const profile = profileFor(g);
                  const mods = profile?.mods ?? 0;
                  return (
                    <div
                      key={g.key}
                      role="button"
                      tabIndex={0}
                      data-testid="web-game-card"
                      data-game-key={g.key}
                      data-game-active={isActive ? "true" : "false"}
                      data-game-favorite={isFav ? "true" : "false"}
                      onClick={() => setSelectedKey(g.key)}
                      onKeyDown={(e) => {
                        if (e.key === "Enter" || e.key === " ") {
                          e.preventDefault();
                          setSelectedKey(g.key);
                        }
                      }}
                      className={`card card-hover rounded-[18px] p-3.5 text-left flex flex-col gap-3 group cursor-pointer focus-ring ${isActive ? "!border-kiwi/40" : ""}`}
                    >
                      <div className="relative">
                        <GameArtwork game={g} size="card" />
                        <button
                          type="button"
                          data-testid="web-game-favorite"
                          aria-label={isFav ? `Retirer ${g.name} des favoris` : `Épingler ${g.name} dans les favoris`}
                          aria-pressed={isFav}
                          title={isFav ? "Retirer des favoris épinglés" : "Épingler dans les favoris"}
                          onClick={(e) => {
                            e.stopPropagation();
                            toggleFavorite(g);
                          }}
                          className={`absolute top-2 right-2 w-8 h-8 rounded-[10px] border backdrop-blur flex items-center justify-center transition-colors focus-ring ${
                            isFav ? "bg-banana/20 border-banana/50 text-banana" : "bg-black/45 border-white/15 text-white/75 hover:text-banana hover:border-banana/40"
                          }`}
                        >
                          <Star size={15} fill={isFav ? "currentColor" : "none"} />
                        </button>
                        <div className="absolute top-2 left-2 flex flex-col gap-1 items-start">
                          {isActive && <span className="badge bg-kiwi/90 text-kiwi-ink border border-kiwi text-[9.5px] shadow">Jeu actif</span>}
                          {isFav && <span className="badge bg-black/55 text-banana border border-banana/40 text-[9.5px] backdrop-blur">Épinglé</span>}
                        </div>
                      </div>
                      <div className="min-w-0">
                        <div className="text-[13.5px] font-bold leading-tight truncate group-hover:text-kiwi transition-colors" title={g.name}>{g.name}</div>
                        <div className="flex items-center gap-2 flex-wrap mt-2 text-[10.5px]">
                          <span className="inline-flex items-center gap-1 rounded-full border border-line bg-white/[0.04] px-2 py-0.5 text-ink-soft">
                            <Layers size={10.5} className="text-kiwi" /> {mods} mod{mods > 1 ? "s" : ""}
                          </span>
                          <span className="inline-flex items-center gap-1 rounded-full border border-line bg-white/[0.04] px-2 py-0.5 text-muted truncate max-w-[150px]" title={g.loaderName}>
                            {g.loaderName || "Loader ?"}
                          </span>
                        </div>
                        <div className="text-[10.5px] text-faint mt-2 truncate">
                          Profil actif : <span className="text-ink-soft font-semibold">{g.activeProfile || "aucun"}</span>
                        </div>
                      </div>
                    </div>
                  );
                })}
              </div>
            )}
          </section>

          {/* Pages recentes de la session */}
          {web.recent.length > 0 && (
            <section data-testid="web-recent" className="space-y-2.5">
              <div className="flex items-center justify-between gap-2 px-0.5">
                <div className="flex items-center gap-2">
                  <span className="w-1.5 h-1.5 rounded-full bg-kiwi" />
                  <h3 className="text-[12px] font-bold uppercase tracking-[0.08em] text-ink-soft">Pages récentes</h3>
                  <span className="badge bg-white/[0.05] text-muted border border-line text-[10px]">{web.recent.length} / 20</span>
                </div>
                <span className="text-[10.5px] text-faint">Historique de session en mémoire, vidé avec le navigateur intégré.</span>
              </div>
              <div className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-3 gap-2.5">
                {web.recent.map((r) => (
                  <button
                    key={r.url}
                    type="button"
                    disabled={busy}
                    onClick={() => void openLink(r.url)}
                    data-testid="web-recent-item"
                    data-recent-domain={r.domain}
                    title={`Rouvrir ${r.domain}`}
                    className="rounded-[13px] border border-line bg-white/[0.02] hover:border-kiwi/35 hover:bg-kiwi/[0.06] transition-colors px-3 py-2.5 text-left flex items-center gap-2.5 disabled:opacity-60"
                  >
                    <span className="w-8 h-8 rounded-[10px] bg-kiwi/10 border border-kiwi/20 text-kiwi flex items-center justify-center shrink-0">
                      <History size={15} />
                    </span>
                    <span className="min-w-0 flex-1">
                      <span className="block text-[12px] font-semibold truncate">{r.title || r.domain}</span>
                      <span className="block text-[10.5px] text-faint truncate">{r.domain}</span>
                    </span>
                  </button>
                ))}
              </div>
            </section>
          )}

          {/* Liens fixes utiles */}
          <section data-web-section="fixed" className="space-y-2.5">
            <div className="flex items-center gap-2 px-0.5">
              <span className="w-1.5 h-1.5 rounded-full bg-kiwi" />
              <h3 className="text-[12px] font-bold uppercase tracking-[0.08em] text-ink-soft">Liens fixes utiles</h3>
            </div>
            <div className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-3 gap-2.5">{FIXED_LINKS.map(renderFixedLink)}</div>
          </section>

          {/* Rappel sécurité */}
          <div className="rounded-[18px] border border-line bg-white/[0.02] p-4 flex items-start gap-3" data-testid="web-security-note">
            <ShieldCheck size={17} className="text-kiwi shrink-0 mt-0.5" />
            <div className="text-[11.5px] text-muted leading-relaxed">
              <span className="text-ink-soft font-semibold">Navigateur isolé :</span> le module Web utilise un second WebView2 sans aucun accès au pont AppBridge (aucun message, aucun objet hôte, aucun script injecté). Ni cookies, ni mots de passe, ni paramètres des liens nxm:// ne sont lus, enregistrés ou journalisés par KiwiHub. Les téléchargements, popups, permissions et outils de développement y sont bloqués ; les liens hors liste blanche s'ouvrent dans votre navigateur par défaut. La protection contre les traqueurs et le bloqueur de publicités se règlent dans Réglages &gt; Modules &gt; Web.
            </div>
          </div>

          <div className="text-[11px] text-faint pb-1">
            Module interne <span className="font-mono">web</span> {state.modules.find((m) => m.id === "web")?.version ?? ""} — désactivable dans Réglages &gt; Modules (aucune WebView2 ni requête n'est alors chargée).
          </div>
        </div>
      )}
    </div>
  );
}
