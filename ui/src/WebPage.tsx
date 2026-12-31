import { useCallback, useEffect, useMemo, useRef, useState, type FormEvent } from "react";
import {
  ArrowLeft,
  ArrowRight,
  BookOpen,
  ExternalLink,
  Gamepad2,
  Globe,
  Home,
  Loader2,
  Lock,
  RotateCw,
  ShieldCheck
} from "lucide-react";
import { call, on } from "./bridge";
import type { AppState, GameInfo, WebState } from "./types";

const EMPTY_STATE: WebState = {
  enabled: true,
  created: false,
  visible: false,
  url: "",
  title: "",
  canGoBack: false,
  canGoForward: false,
  loading: false,
  error: ""
};

type LinkCard = {
  title: string;
  subtitle: string;
  url: string;
  tag: string;
  icon: "nexus" | "thunderstore" | "modrinth" | "curseforge" | "doc";
};

function hostOf(url: string): string {
  try {
    return new URL(url).hostname.replace(/^www\./, "");
  } catch {
    return "";
  }
}

function GameLinkIcon({ kind }: { kind: LinkCard["icon"] }) {
  const letter = kind === "nexus" ? "N" : kind === "thunderstore" ? "T" : kind === "modrinth" ? "M" : kind === "curseforge" ? "C" : "?";
  return (
    <span className="w-9 h-9 rounded-[12px] bg-kiwi/12 border border-kiwi/25 text-kiwi font-extrabold text-[15px] flex items-center justify-center shrink-0">
      {kind === "doc" ? <BookOpen size={17} /> : letter}
    </span>
  );
}

function cardsForGame(game: GameInfo | null): LinkCard[] {
  const domain = (game?.nexusGameDomain ?? "").trim().replace(/[^a-zA-Z0-9_-]/g, "");
  const community = (game?.community ?? "").trim();
  const nexusUrl = domain ? `https://www.nexusmods.com/${encodeURIComponent(domain)}` : "https://www.nexusmods.com/";
  const thunderstoreUrl = community ? `https://thunderstore.io/c/${encodeURIComponent(community)}/` : "https://thunderstore.io/";
  const curseForgeUrl = game?.isMinecraft ? "https://www.curseforge.com/minecraft" : "https://www.curseforge.com/";
  const gameLabel = game?.name ?? "";
  return [
    {
      title: "Nexus Mods",
      subtitle: domain ? `Domaine du jeu : ${domain}` : game ? "Domaine du jeu non renseigné (Réglages > Jeu)" : "Catalogue général Nexus Mods",
      url: nexusUrl,
      tag: domain ? "domaine du jeu" : "général",
      icon: "nexus"
    },
    {
      title: "Thunderstore",
      subtitle: community ? `Communauté : ${community}` : "Catalogue général Thunderstore",
      url: thunderstoreUrl,
      tag: community ? "communauté du jeu" : "général",
      icon: "thunderstore"
    },
    {
      title: "Modrinth",
      subtitle: gameLabel ? `Mods, ressources et modpacks • ${gameLabel}` : "Mods, ressources et modpacks",
      url: "https://modrinth.com/",
      tag: game ? "jeu actif" : "général",
      icon: "modrinth"
    },
    {
      title: "CurseForge",
      subtitle: game?.isMinecraft ? "Mods, packs et ressources Minecraft" : gameLabel ? `Mods et packs • ${gameLabel}` : "Mods et packs de jeux",
      url: curseForgeUrl,
      tag: game?.isMinecraft ? "Minecraft" : "général",
      icon: "curseforge"
    }
  ];
}

const FIXED_LINKS: LinkCard[] = [
  { title: "Nexus Mods", subtitle: "Accueil du site", url: "https://www.nexusmods.com/", tag: "site de mods", icon: "nexus" },
  { title: "Thunderstore", subtitle: "Accueil du site", url: "https://thunderstore.io/", tag: "site de mods", icon: "thunderstore" },
  { title: "Modrinth", subtitle: "Accueil du site", url: "https://modrinth.com/", tag: "site de mods", icon: "modrinth" },
  { title: "CurseForge", subtitle: "Accueil du site", url: "https://www.curseforge.com/", tag: "site de mods", icon: "curseforge" },
  { title: "Documentation Modrinth", subtitle: "docs.modrinth.com", url: "https://docs.modrinth.com/", tag: "documentation", icon: "doc" },
  { title: "Support CurseForge", subtitle: "support.curseforge.com", url: "https://support.curseforge.com/", tag: "aide", icon: "doc" }
];

export default function WebPage({ state, onToast }: { state: AppState; onToast: (kind: "success" | "error" | "info", title: string, message?: string) => void }) {
  const [web, setWeb] = useState<WebState>(EMPTY_STATE);
  const [addr, setAddr] = useState("");
  const [busy, setBusy] = useState(false);
  const placeholderRef = useRef<HTMLDivElement>(null);

  const activeGame = state.games.find((g) => g.key === state.activeGameKey) ?? state.games[0] ?? null;
  const gameGroups = useMemo(() => {
    if (state.games.length === 0) return [{ key: "general", game: null as GameInfo | null }];
    return state.games.map((g) => ({ key: g.key, game: g as GameInfo | null }));
  }, [state.games]);

  useEffect(() => {
    let alive = true;
    call<WebState>("webState")
      .then((s) => {
        if (alive) setWeb(s);
      })
      .catch(() => {});
    const off = on("webState", (s: WebState) => setWeb(s));
    return () => {
      alive = false;
      off();
      void call("webHide").catch(() => {});
    };
  }, []);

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
        setWeb(s);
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
    [busy, onToast]
  );

  const submitAddress = async (ev: FormEvent) => {
    ev.preventDefault();
    const raw = addr.trim();
    if (!raw || busy) return;
    setBusy(true);
    try {
      const s = await call<WebState>("webNavigate", { url: raw });
      setWeb(s);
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
      setWeb(s);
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
      const s = await call<WebState>("webHide");
      setWeb(s);
      setAddr("");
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

  const renderCard = (c: LinkCard) => (
    <button
      key={c.url + c.title}
      type="button"
      disabled={busy}
      onClick={() => void openLink(c.url)}
      data-web-link={c.url}
      className="card card-hover rounded-[18px] p-4 text-left flex flex-col gap-2.5 group disabled:opacity-60"
    >
      <div className="flex items-start gap-3">
        <GameLinkIcon kind={c.icon} />
        <div className="min-w-0 flex-1">
          <div className="text-[13.5px] font-bold leading-tight group-hover:text-kiwi transition-colors">{c.title}</div>
          <div className="text-[11px] text-faint mt-0.5 truncate">{hostOf(c.url)}</div>
        </div>
        <span className="badge bg-kiwi/10 text-kiwi border border-kiwi/25 text-[10px] shrink-0">{c.tag}</span>
      </div>
      <div className="text-[11.5px] text-muted leading-snug">{c.subtitle}</div>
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
      ) : (
        <div className="flex-1 min-h-0 overflow-y-auto pr-1 space-y-5" data-testid="web-home">
          {/* Bandeau d'accueil */}
          <div className="rounded-[22px] border border-kiwi/20 bg-gradient-to-br from-kiwi/[0.10] via-panel to-panel p-5 flex items-start gap-4">
            <div className="w-11 h-11 rounded-[15px] bg-kiwi/15 border border-kiwi/30 text-kiwi flex items-center justify-center shrink-0">
              <Globe size={22} />
            </div>
            <div className="min-w-0">
              <div className="text-[16px] font-extrabold tracking-tight">Web — trouver des mods sans quitter KiwiHub</div>
              <div className="text-[12px] text-muted mt-1 leading-relaxed">
                Ouvre les sites de mods dans un navigateur intégré séparé et isolé. Les cookies de session restent dans son profil dédié pour rester connecté à Nexus Mods ; mots de passe et remplissage automatique sont désactivés.
              </div>
              <div className="text-[11.5px] text-faint mt-2 flex items-center gap-2 flex-wrap">
                <span className="inline-flex items-center gap-1"><Gamepad2 size={12} /> Jeu actif : <span className="text-ink-soft font-semibold">{activeGame?.name ?? "aucun"}</span></span>
                <span>•</span>
                <span>Les liens nxm:// sont transmis au flux Nexus de KiwiHub.</span>
              </div>
            </div>
          </div>

          {/* Cartes par jeu */}
          {gameGroups.map(({ key, game }) => (
            <section key={key} data-web-section={key} className="space-y-2.5">
              <div className="flex items-center justify-between gap-2 px-0.5">
                <div className="flex items-center gap-2 min-w-0">
                  <span className="w-1.5 h-1.5 rounded-full bg-kiwi" />
                  <h3 className="text-[12px] font-bold uppercase tracking-[0.08em] text-ink-soft truncate">{game ? game.name : "Sites de mods"}</h3>
                  {game && <span className="badge bg-white/[0.05] text-muted border border-line text-[10px]">{game.isMinecraft ? "Minecraft" : game.community || "jeu"}</span>}
                </div>
                {game && !game.nexusGameDomain?.trim() && (
                  <span className="text-[10.5px] text-faint hidden sm:inline">Domaine Nexus à renseigner dans Réglages &gt; Jeu</span>
                )}
              </div>
              <div className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-4 gap-3">{cardsForGame(game).map(renderCard)}</div>
            </section>
          ))}

          {/* Liens fixes utiles */}
          <section data-web-section="fixed" className="space-y-2.5">
            <div className="flex items-center gap-2 px-0.5">
              <span className="w-1.5 h-1.5 rounded-full bg-kiwi" />
              <h3 className="text-[12px] font-bold uppercase tracking-[0.08em] text-ink-soft">Liens fixes utiles</h3>
            </div>
            <div className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-3 gap-3">{FIXED_LINKS.map(renderCard)}</div>
          </section>

          {/* Rappel sécurité */}
          <div className="rounded-[18px] border border-line bg-white/[0.02] p-4 flex items-start gap-3" data-testid="web-security-note">
            <ShieldCheck size={17} className="text-kiwi shrink-0 mt-0.5" />
            <div className="text-[11.5px] text-muted leading-relaxed">
              <span className="text-ink-soft font-semibold">Navigateur isolé :</span> le module Web utilise un second WebView2 sans aucun accès au pont AppBridge (aucun message, aucun objet hôte, aucun script injecté). Ni cookies, ni mots de passe, ni paramètres des liens nxm:// ne sont lus, enregistrés ou journalisés par KiwiHub. Les téléchargements, popups, permissions et outils de développement y sont bloqués ; les liens hors liste blanche s'ouvrent dans votre navigateur par défaut.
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
