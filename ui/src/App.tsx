import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import {
  AlertTriangle,
  Archive,
  BookOpen,
  Check,
  ChevronDown,
  Coffee,
  Compass,
  FolderDown,
  Gamepad2,
  Globe,
  HelpCircle,
  Layers,
  Library as LibraryIcon,
  Package,
  Play,
  Plus,
  Puzzle,
  Radar,
  RefreshCw,
  Rocket,
  Save,
  ScanSearch,
  Search,
  Settings as SettingsIcon,
  ShieldAlert,
  Sparkles,
  Tag,
  Target,
  Terminal,
  UserRound
} from "lucide-react";
import { call, hasHost, on } from "./bridge";
import { banane } from "./banane";
import type { AppState, AppUpdateInfo, CatalogPayload, CatalogSearchRequest, GameFields, GameInfo, GameLogLine, GameStatus, GlobalSearchItem, InstallProgress, InstalledItem, InstalledPayload, LaunchResult, McWorld, NexusNxmInstaller, NexusNxmResult, PageId, PriceWatchState, ScanCandidatesPayload, ScanProgress, UpdatesPayload } from "./types";
import CatalogPage from "./CatalogPage";
import GameConsole from "./GameConsole";
import GuidePage from "./GuidePage";
import LibraryPage from "./LibraryPage";
import WebPage from "./WebPage";
import { GamesCatalogPage, InstalledPage, JavaPage, LocalPage, ModulesSettingsCard, ProfilesPage, SettingsPage } from "./Panels";
import { PriceSettingsCard } from "./PricePanel";
import { PromotionsPage } from "./PromotionsPage";
import { GlobalSearchModal, WorldsModal } from "./ToolModals";
import { CommandPalette, ConfirmModal, GameEditModal, ProgressCard, PromptModal, ScanModal, Toasts, type PaletteItem, type ScanUiState, type ToastItem } from "./Dialogs";
import { EmptyState, Markdown, Modal, PoseImg, Spinner, cn, external, fmtNum, fmtSize, modKey } from "./lib";

function applyAppearance() {
  try {
    const a = JSON.parse(localStorage.getItem("kiwihub.appearance") || "{}");
    const root = document.documentElement;
    root.dataset.theme = a.theme === "light" ? "light" : "dark";
    root.dataset.font = a.fontSize || "normal";
    root.dataset.density = a.density || "normal";
    root.style.fontSize = a.fontSize === "small" ? "12.5px" : a.fontSize === "large" ? "15px" : "13.5px";
  } catch { }
}
applyAppearance();
window.addEventListener("kiwihub-appearance", applyAppearance);
external.open = (url: string) => {
  void call("openUrl", { url }).catch(() => {});
};

const PAGES: { id: PageId; label: string; icon: ReactNode }[] = [
  { id: "discover", label: "Découvrir", icon: <Compass size={17} /> },
  { id: "library", label: "Bibliothèque", icon: <Gamepad2 size={17} /> },
  { id: "games", label: "Catalogue de jeux", icon: <LibraryIcon size={17} /> },
  { id: "installed", label: "Mods installés", icon: <Package size={17} /> },
  { id: "profiles", label: "Profils", icon: <Layers size={17} /> },
  { id: "local", label: "Mods locaux", icon: <FolderDown size={17} /> },
  { id: "java", label: "Java", icon: <Coffee size={17} /> },
  { id: "guides", label: "Guide", icon: <BookOpen size={17} /> },
  { id: "settings", label: "Réglages", icon: <SettingsIcon size={17} /> }
];

function moduleIcon(name: string): ReactNode {
  if (name === "globe") return <Globe size={17} />;
  return <Puzzle size={17} />;
}

function Menu({ trigger, children, width = 300, align = "right" }: { trigger: (open: boolean) => ReactNode; children: (close: () => void) => ReactNode; width?: number; align?: "left" | "right" }) {
  const [open, setOpen] = useState(false);
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (!open) return;
    const onDoc = (e: MouseEvent) => {
      if (ref.current && !ref.current.contains(e.target as Node)) setOpen(false);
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
  return (
    <div className="relative shrink-0" ref={ref}>
      <button type="button" className="focus-ring rounded-[12px]" onClick={() => setOpen((v) => !v)}>
        {trigger(open)}
      </button>
      {open && (
        <div
          className={cn("absolute top-[calc(100%+8px)] z-40 rounded-[15px] border border-line-strong bg-[#141922] shadow-2xl shadow-black/60 p-1.5 anim-pop max-h-[70vh] overflow-y-auto", align === "right" ? "right-0" : "left-0")}
          style={{ width }}
        >
          {children(() => setOpen(false))}
        </div>
      )}
    </div>
  );
}

function MenuItem({ icon, title, detail, active, onClick }: { icon?: ReactNode; title: string; detail?: string; active?: boolean; onClick: () => void }) {
  return (
    <button
      type="button"
      onClick={onClick}
      className={cn("w-full flex items-center gap-2.5 px-2.5 py-2 rounded-[10px] text-left transition-colors", active ? "bg-kiwi/[0.1]" : "hover:bg-white/[0.05]")}
    >
      {icon && (
        <span className={cn("w-8 h-8 rounded-[9px] border flex items-center justify-center shrink-0", active ? "border-kiwi/25 bg-kiwi/10 text-kiwi" : "border-line bg-white/[0.03] text-muted")}>{icon}</span>
      )}
      <span className="min-w-0 flex-1">
        <span className="block text-[12.5px] font-semibold truncate">{title}</span>
        {detail && <span className="block text-[11px] text-faint truncate mt-0.5">{detail}</span>}
      </span>
      {active && <Check size={14} className="text-kiwi shrink-0" />}
    </button>
  );
}

function fullFields(g: GameInfo): GameFields {
  return {
    key: g.key,
    name: g.name,
    kind: g.kind,
    loaderId: g.loaderId,
    exe: g.exe,
    community: g.community,
    minecraftLoader: g.minecraftLoader,
    minecraftVersion: g.minecraftVersion,
    minecraftLaunchVersion: g.minecraftLaunchVersion ?? "",
    minecraftUsername: g.minecraftUsername ?? "",
    minecraftMemoryMb: g.minecraftMemoryMb ?? 0,
    minecraftJavaPath: g.minecraftJavaPath ?? "",
    minecraftJvmArgs: g.minecraftJvmArgs ?? "",
    modrinthProjectType: g.modrinthProjectType,
    nexusGameDomain: g.nexusGameDomain ?? "",
    curseForgeGameId: g.curseForgeGameId,
    curseForgeClassId: g.curseForgeClassId,
    steamAppId: g.steamAppId,
    steamMode: g.steamMode,
    launchModdedArgs: g.launchModdedArgs,
    launchVanillaArgs: g.launchVanillaArgs,
    profileRoot: g.profileRoot,
    origin: g.origin,
    engine: g.engine,
    antiCheat: g.antiCheat
  };
}

const GAME_ICON_COLORS = ["from-[#a8ee7c] to-[#3fbf8f]", "from-[#ffd23f] to-[#ff9f43]", "from-[#6cb6ff] to-[#7c6cff]", "from-[#ff8fb1] to-[#ff6b6b]", "from-[#5eead4] to-[#38bdf8]", "from-[#c4b5fd] to-[#8b5cf6]"];

function GameTile({ name, size = 34 }: { name: string; size?: number }) {
  let h = 0;
  for (let i = 0; i < name.length; i++) h = (h * 31 + name.charCodeAt(i)) >>> 0;
  return (
    <span className={`inline-flex items-center justify-center rounded-[10px] bg-gradient-to-br ${GAME_ICON_COLORS[h % GAME_ICON_COLORS.length]} text-black/70 font-extrabold shrink-0`} style={{ width: size, height: size, fontSize: Math.round(size * 0.44) }}>
      {(name || "?").trim().charAt(0).toUpperCase()}
    </span>
  );
}

function copyText(text: string): Promise<void> {
  if (navigator.clipboard?.writeText) {
    return navigator.clipboard.writeText(text).catch(() => fallbackCopy(text));
  }
  fallbackCopy(text);
  return Promise.resolve();
}

function fallbackCopy(text: string): void {
  try {
    const ta = document.createElement("textarea");
    ta.value = text;
    ta.style.position = "fixed";
    ta.style.opacity = "0";
    document.body.appendChild(ta);
    ta.select();
    document.execCommand("copy");
    document.body.removeChild(ta);
  } catch {
    /* ignore */
  }
}

export default function App() {
  const [state, setState] = useState<AppState | null>(null);
  const [localTick, setLocalTick] = useState(0);
  const [bootError, setBootError] = useState<string | null>(null);
  const [page, setPage] = useState<PageId>("discover");
  const [promoWatch, setPromoWatch] = useState<PriceWatchState | null>(null);
  const promoCheckStarted = useRef(false);
  const pages = useMemo(() => {
    const mods = (state?.modules ?? [])
      .filter((m) => m.enabled && m.menu && m.entry && !PAGES.some((p) => p.id === m.entry))
      .sort((a, b) => (a.menu?.order ?? 100) - (b.menu?.order ?? 100));
    const promo = state?.settings.priceEnabled ? [{ id: "promotions" as PageId, label: "Promotions", icon: <Tag size={17} /> }] : [];
    if (mods.length === 0 && promo.length === 0) return PAGES;
    const extra = mods.map((m) => ({ id: m.entry as PageId, label: m.menu?.label ?? m.name, icon: moduleIcon(m.menu?.icon ?? "globe") }));
    const idx = PAGES.findIndex((p) => p.id === "discover");
    return [...PAGES.slice(0, idx + 1), ...promo, ...extra, ...PAGES.slice(idx + 1)];
  }, [state?.modules, state?.settings.priceEnabled]);
  useEffect(() => {
    if (!state) return;
    if (!pages.some((p) => p.id === page)) setPage("discover");
  }, [state, page, pages]);
  useEffect(() => {
    if (!state) return;
    if (!state.settings.priceEnabled) {
      promoCheckStarted.current = false;
      setPromoWatch(null);
      return;
    }
    if (promoCheckStarted.current) return;
    promoCheckStarted.current = true;
    let alive = true;
    void call<PriceWatchState>("promotionsWatchCheck")
      .then((w) => { if (alive) setPromoWatch(w); })
      .catch(() => { if (alive) promoCheckStarted.current = false; });
    return () => { alive = false; };
  }, [state?.settings.priceEnabled]);
  const [toasts, setToasts] = useState<ToastItem[]>([]);
  const toastSeq = useRef(0);
  const [confirm, setConfirm] = useState<{ title: string; message: string; confirmLabel?: string; cancelLabel?: string; danger?: boolean; action: () => Promise<void> | void } | null>(null);
  const [mcProgress, setMcProgress] = useState<{ active: boolean; title?: string; step?: string } | null>(null);
  const [confirmBusy, setConfirmBusy] = useState(false);
  const [prompt, setPrompt] = useState<{ title: string; label: string; initial?: string; hint?: string; confirmLabel?: string; onSubmit: (v: string) => Promise<void> } | null>(null);
  const [scan, setScan] = useState<ScanUiState>({ running: false, progress: null, result: null, error: null, open: false });
  const [gameEdit, setGameEdit] = useState<{ game: GameInfo | null; prefill?: { name: string; community: string } | null; focusNexus?: boolean } | null>(null);
  const [paletteOpen, setPaletteOpen] = useState(false);
  const [progress, setProgress] = useState<InstallProgress | null>(null);
  const [updatesProgress, setUpdatesProgress] = useState<{ active: boolean; text?: string } | null>(null);
  const [gameStatus, setGameStatus] = useState<GameStatus | null>(null);
  const [gameLines, setGameLines] = useState<GameLogLine[]>([]);
  const [consoleOpen, setConsoleOpen] = useState(false);
  const [globalOpen, setGlobalOpen] = useState(false);
  const [mcWorlds, setMcWorlds] = useState<McWorld[]>([]);
  const [worldsOpen, setWorldsOpen] = useState(false);
  const [onboarding, setOnboarding] = useState(false);
  const [appUpdate, setAppUpdate] = useState<AppUpdateInfo | null>(null);
  const [showAppNotes, setShowAppNotes] = useState(false);
  const [showUpdateNotes, setShowUpdateNotes] = useState(false);
  const [showInstallUpdate, setShowInstallUpdate] = useState(false);
  const [nxmInstaller, setNxmInstaller] = useState<NexusNxmInstaller | null>(null);
  const [updateBusy, setUpdateBusy] = useState(false);
  const [updateError, setUpdateError] = useState<string | null>(null);
  const stoppingRef = useRef(false);
  const lastExitRef = useRef<number | null>(null);

  const [catalog, setCatalog] = useState<CatalogPayload | null>(null);
  const [catalogLoading, setCatalogLoading] = useState(false);
  const [catalogError, setCatalogError] = useState<string | null>(null);
  const [sourceIdCmd, setSourceIdCmd] = useState("");
  const [openModId, setOpenModId] = useState<string | null>(null);
  const [searchSignal, setSearchSignal] = useState(0);
  const catalogReq = useRef(0);
  const catalogKeyRef = useRef("");

  const [installed, setInstalled] = useState<InstalledPayload | null>(null);
  const [installedLoading, setInstalledLoading] = useState(false);
  const [updates, setUpdates] = useState<UpdatesPayload | null>(null);
  const [updatesChecking, setUpdatesChecking] = useState(false);
  const [installing, setInstalling] = useState(false);
  const [updating, setUpdating] = useState(false);
  const installedReq = useRef(0);

  const scanRunning = useRef(false);
  const scanHidden = useRef(false);
  const acceptProgress = useRef(false);
  const acceptUpdates = useRef(false);
  const autoCheckedRef = useRef(false);

  const game = state ? state.games.find((g) => g.key === state.activeGameKey) ?? null : null;
  const activeProfile = game?.activeProfile ?? null;

  const toast = useCallback((kind: ToastItem["kind"], title: string, message?: string) => {
    const id = ++toastSeq.current;
    setToasts((prev) => [...prev.slice(-3), { id, kind, title, message }]);
    window.setTimeout(() => setToasts((prev) => prev.filter((t) => t.id !== id)), kind === "error" ? 7000 : 4500);
  }, []);

  // -----------------------------------------------------------------------
  // Scan
  // -----------------------------------------------------------------------

  const startScan = useCallback(
    async (force: boolean, showModal: boolean) => {
      if (scanRunning.current) {
        scanHidden.current = false;
        if (showModal) setScan((prev) => ({ ...prev, open: true }));
        return;
      }
      scanRunning.current = true;
      scanHidden.current = false;
      setScan({ running: true, progress: { phase: "start", text: force ? "Recherche des launchers et analyse des disques…" : "Recherche des launchers…" }, result: null, error: null, open: showModal });
      try {
        const result = await call<ScanCandidatesPayload>("scanGames", { force });
        scanRunning.current = false;
        setScan((prev) => ({
          running: false,
          progress: null,
          result,
          error: null,
          open: result.candidates.length > 0 ? !scanHidden.current : prev.open
        }));
      } catch (e: any) {
        scanRunning.current = false;
        setScan({ running: false, progress: null, result: null, error: e?.message ?? "Erreur", open: true });
      }
    },
    []
  );

  // -----------------------------------------------------------------------
  // Chargements (catalogue, installes)
  // -----------------------------------------------------------------------

  const activeSource = useMemo(() => {
    if (!game || game.sources.length === 0) return "";
    return game.sources.some((s) => s.id === sourceIdCmd) ? sourceIdCmd : game.sources[0].id;
  }, [game, sourceIdCmd]);

  const loadCatalog = useCallback(async (force: boolean, key: string, src: string, search?: CatalogSearchRequest, append = false) => {
    const req = ++catalogReq.current;
    setCatalogLoading(true);
    setCatalogError(null);
    try {
      const payload = await call<CatalogPayload>("loadCatalog", { sourceId: src, force, search: search ? JSON.stringify(search) : "" });
      if (req !== catalogReq.current) return;
      if (append && !force) {
        setCatalog((prev) => {
          if (!prev || prev.sourceId !== src) return payload;
          const seen = new Set(prev.mods.map((m) => m.id));
          return { ...payload, mods: [...prev.mods, ...payload.mods.filter((m) => !seen.has(m.id))] };
        });
      } else setCatalog(payload);
    } catch (e: any) {
      if (req !== catalogReq.current) return;
      const msg = e?.message ?? "Erreur";
      if (msg.startsWith("Opération annulée")) return;
      setCatalog(null);
      setCatalogError(msg);
    } finally {
      if (req === catalogReq.current) setCatalogLoading(false);
    }
  }, []);

  useEffect(() => {
    const key = game && activeSource ? game.key + "|" + activeSource + (game.isMinecraft ? "|" + game.minecraftLoader + "|" + game.minecraftVersion + "|" + game.modrinthProjectType : "") : "";
    catalogReq.current++;
    setCatalog(null);
    setCatalogError(null);
    setCatalogLoading(false);
    setOpenModId(null);
    if (key && key !== catalogKeyRef.current) {
      catalogKeyRef.current = key;
      void loadCatalog(false, game!.key, activeSource);
    } else if (!key) {
      catalogKeyRef.current = "";
    }
  }, [game?.key, activeSource, game?.minecraftLoader, game?.minecraftVersion, game?.modrinthProjectType, loadCatalog]);

  const loadInstalled = useCallback(async (showLoading = true) => {
    const req = ++installedReq.current;
    if (showLoading) setInstalledLoading(true);
    try {
      const payload = await call<InstalledPayload>("installed");
      if (req !== installedReq.current) return;
      setInstalled(payload);
    } catch {
      if (req === installedReq.current) setInstalled(null);
    } finally {
      if (req === installedReq.current) setInstalledLoading(false);
    }
  }, []);

  useEffect(() => {
    installedReq.current++;
    setInstalled(null);
    setUpdates(null);
    setUpdatesChecking(false);
    if (game) void loadInstalled();
  }, [game?.key, activeProfile, loadInstalled]);

  const checkUpdates = useCallback(async (silent = false) => {
    setUpdatesChecking(true);
    acceptUpdates.current = !silent;
    try {
      const res = await call<UpdatesPayload>("checkUpdates");
      setUpdates(res);
    } catch {
      setUpdates({ updates: [], checked: 0, errors: [] });
    } finally {
      acceptUpdates.current = false;
      setUpdatesProgress(null);
      setUpdatesChecking(false);
    }
  }, []);

  useEffect(() => {
    if (!state || autoCheckedRef.current) return;
    autoCheckedRef.current = true;
    if (state.settings.autoCheckUpdates && state.activeGameKey && state.activeProfile) void checkUpdates(true);
  }, [state, checkUpdates]);

  // -----------------------------------------------------------------------
  // Initialisation + evenements + raccourcis
  // -----------------------------------------------------------------------

  const startScanRef = useRef(startScan);
  startScanRef.current = startScan;

  useEffect(() => {
    if (!hasHost()) {
      setBootError("Interface lancee hors de KiwiHub (ouvre KiwiHub.exe).");
      return;
    }
    let cancelled = false;
    call<AppState>("init")
      .then((s) => {
        if (cancelled) return;
        setState(s);
        if (s.settings.autoScan) void startScanRef.current(false, false);
        if (s.releaseNotes && s.settings.lastSeenAppNotesVersion !== s.version) setShowAppNotes(true);
        if (s.settings.autoCheckAppUpdates) {
          void call<AppUpdateInfo>("checkAppUpdate", { auto: true })
            .then((u) => {
              if (!cancelled && u?.available) setAppUpdate(u);
            })
            .catch(() => {});
        }
        try {
          if (!window.localStorage.getItem("kiwi.onboarded.v1")) setOnboarding(true);
        } catch {
          /* ignore */
        }
        call<GameStatus>("gameStatus")
          .then((gs) => {
            if (cancelled) return;
            if (gs.running || (gs.tail && gs.tail.length > 0)) {
              setGameStatus(gs);
              setGameLines(gs.tail ?? []);
            }
          })
          .catch(() => {});
        void call("nexusUiReady").catch(() => {});
      })
      .catch((e) => {
        if (!cancelled) setBootError(e?.message ?? String(e));
      });
    const off1 = on("scanProgress", (p: ScanProgress) => setScan((prev) => (prev.running ? { ...prev, progress: p } : prev)));
    const off2 = on("installProgress", (p: InstallProgress) => {
      if (!p.active) {
        setProgress(null);
        return;
      }
      if (acceptProgress.current) setProgress(p);
    });
    const off3 = on("updatesProgress", (p: { active: boolean; text?: string }) => {
      if (!p.active) {
        setUpdatesProgress(null);
        return;
      }
      if (acceptUpdates.current) setUpdatesProgress(p);
    });
    const off4 = on("mcProgress", (p: { active: boolean; title?: string; step?: string }) => setMcProgress(p.active ? p : null));
    const off5 = on("gameStatus", (p: GameStatus) => {
      setGameStatus(p);
      if (p.running) {
        stoppingRef.current = false;
        lastExitRef.current = null;
        setGameLines([]);
        setConsoleOpen(true);
      } else if (p.exitCode != null) {
        const code = p.exitCode;
        if (lastExitRef.current !== code) {
          lastExitRef.current = code;
          if (code !== 0 && !stoppingRef.current && p.game) {
            toast("error", "Le jeu s'est arrêté", `Code de sortie ${code}. Ouvre « Crash » dans Mods installés pour analyser les journaux.`);
          }
        }
      }
    });
    const off6 = on("gameLog", (p: { lines: GameLogLine[] }) => {
      if (!p.lines || p.lines.length === 0) return;
      setGameLines((prev) => {
        const next = prev.concat(p.lines);
        return next.length > 2500 ? next.slice(next.length - 2500) : next;
      });
    });
    const off7 = on("nexusNxmResult", (r: NexusNxmResult) => {
      if (r.state) setState(r.state);
      if (r.installer) {
        setNxmInstaller(r.installer);
        return;
      }
      if (r.ok) {
        toast("success", "Mod Nexus installé", r.message);
        void loadInstalled(false);
        setPage("installed");
      } else {
        const title = r.errorKind === "invalid" ? "Téléchargement invalide" : r.errorKind === "format" ? "Format non pris en charge" : "Lien nxm:// refusé";
        toast("error", title, r.message);
      }
    });
    return () => {
      cancelled = true;
      off1();
      off2();
      off3();
      off4();
      off5();
      off6();
      off7();
    };
  }, []);

  const overlayOpen = paletteOpen || !!gameEdit || !!prompt || !!confirm || scan.open;

  const reloadCurrent = useCallback(() => {
    if (page === "discover" && game && activeSource) void loadCatalog(true, game.key, activeSource);
    else if (page === "installed") {
      void loadInstalled(false);
      setUpdates(null);
    }
  }, [page, game, activeSource, loadCatalog, loadInstalled]);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      const ctrl = e.ctrlKey || e.metaKey;
      if (ctrl && e.key.toLowerCase() === "k") {
        e.preventDefault();
        if (paletteOpen) setPaletteOpen(false);
        else if (!gameEdit && !prompt && !confirm && !scan.open) setPaletteOpen(true);
        return;
      }
      if (ctrl && e.key.toLowerCase() === "f") {
        e.preventDefault();
        if (overlayOpen) return;
        setPage("discover");
        setOpenModId(null);
        setSearchSignal((s) => s + 1);
        return;
      }
      if (e.key === "F5" || (ctrl && e.key.toLowerCase() === "r")) {
        e.preventDefault();
        if (!overlayOpen) reloadCurrent();
        return;
      }
      if (e.key === "Escape" && !overlayOpen && page === "discover" && openModId) {
        setOpenModId(null);
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [overlayOpen, paletteOpen, gameEdit, prompt, confirm, scan.open, page, openModId, reloadCurrent]);

  // -----------------------------------------------------------------------
  // Actions
  // -----------------------------------------------------------------------

  const selectGame = useCallback(
    async (key: string) => {
      if (key === state?.activeGameKey) return;
      try {
        const s = await call<AppState>("selectGame", { key });
        setState(s);
        setSourceIdCmd("");
      } catch (e: any) {
        toast("error", "Changement de jeu impossible", e?.message);
      }
    },
    [state?.activeGameKey, toast]
  );

  const selectProfile = useCallback(
    async (profile: string) => {
      try {
        const s = await call<AppState>("selectProfile", { profile });
        setState(s);
      } catch (e: any) {
        toast("error", "Profil introuvable", e?.message);
      }
    },
    [toast]
  );

  const doInstall = useCallback(
    async (src: string, modIds: string[]) => {
      setInstalling(true);
      acceptProgress.current = true;
      try {
        const res = await call<{ installed: string[]; errors: string[]; state: AppState }>("install", { sourceId: src, modIds });
        acceptProgress.current = false;
        setProgress(null);
        setState(res.state);
        if (res.errors.length > 0) toast("error", `${res.installed.length} installé(s), ${res.errors.length} erreur(s)`, res.errors.join("\n"));
        else toast("success", "Installation terminée", res.installed.join(", "));
        setUpdates(null);
        await loadInstalled(false);
      } catch (e: any) {
        acceptProgress.current = false;
        setProgress(null);
        toast("error", "Installation impossible", e?.message);
      } finally {
        acceptProgress.current = false;
        setProgress(null);
        setInstalling(false);
      }
    },
    [toast, loadInstalled]
  );

  const install = useCallback(
    async (src: string, modIds: string[]) => {
      if (installing) return;
      if (modIds.length > 1) {
        setConfirm({
          title: "Installer la sélection",
          message: `Installer ${modIds.length} mods (et leurs dépendances) dans le profil « ${activeProfile ?? "default"} » ?`,
          confirmLabel: "Installer",
          action: async () => {
            await doInstall(src, modIds);
          }
        });
        return;
      }
      await doInstall(src, modIds);
    },
    [installing, activeProfile, doInstall]
  );

  const installVersion = useCallback(
    async (src: string, modId: string, version: string) => {
      if (installing) return;
      setInstalling(true);
      acceptProgress.current = true;
      try {
        const res = await call<{ installed: string[]; errors: string[]; state: AppState }>("installVersion", { sourceId: src, modId, version });
        acceptProgress.current = false;
        setProgress(null);
        setState(res.state);
        if (res.errors.length > 0) toast("error", `${res.installed.length} installé(s), ${res.errors.length} erreur(s)`, res.errors.join("\n"));
        else toast("success", "Version installée", res.installed.join(", "));
        setUpdates(null);
        await loadInstalled(false);
      } catch (e: any) {
        acceptProgress.current = false;
        setProgress(null);
        toast("error", "Installation impossible", e?.message);
      } finally {
        acceptProgress.current = false;
        setProgress(null);
        setInstalling(false);
      }
    },
    [installing, toast, loadInstalled]
  );

  const toggleFavorite = useCallback(
    async (src: string, modId: string) => {
      const k = modKey(src, modId);
      const isFav = state?.favorites.some((f) => f.toLowerCase() === k) ?? false;
      try {
        const s = await call<AppState>("setFavorite", { sourceId: src, modId, favorite: !isFav });
        setState(s);
      } catch (e: any) {
        toast("error", "Favori non enregistré", e?.message);
      }
    },
    [state?.favorites, toast]
  );

  const setEnabled = useCallback(
    async (mods: InstalledItem[], enabled: boolean) => {
      try {
        const s = await call<AppState>("setEnabled", { mods: mods.map((m) => ({ source: m.source, projectId: m.projectId })), enabled });
        setState(s);
        await loadInstalled(false);
      } catch (e: any) {
        toast("error", "Action impossible", e?.message);
      }
    },
    [toast, loadInstalled]
  );

  const setPinned = useCallback(
    async (mods: InstalledItem[], pinned: boolean) => {
      if (mods.length === 0) return;
      try {
        const payload = await call<InstalledPayload>("setPinned", { mods: mods.map((m) => ({ source: m.source, projectId: m.projectId })), pinned });
        setInstalled(payload);
        setUpdates(null);
        toast("info", pinned ? (mods.length === 1 ? `Verrouillé : ${mods[0].name}` : `${mods.length} mods verrouillés`) : mods.length === 1 ? `Déverrouillé : ${mods[0].name}` : `${mods.length} mods déverrouillés`, pinned ? "Ignoré par les vérifications et mises à jour." : undefined);
      } catch (e: any) {
        toast("error", "Action impossible", e?.message);
      }
    },
    [toast]
  );

  const refreshAll = useCallback(async () => {
    try {
      setState(await call<AppState>("init"));
      await loadInstalled(false);
    } catch {
      /* ignore */
    }
  }, [loadInstalled]);

  useEffect(() => {
    const hasFiles = (e: DragEvent) => Array.from(e.dataTransfer?.types ?? []).includes("Files");
    const onOver = (e: DragEvent) => {
      if (hasFiles(e)) {
        e.preventDefault();
        if (e.dataTransfer) e.dataTransfer.dropEffect = "copy";
      }
    };
    const blobToBase64 = (b: Blob) =>
      new Promise<string>((resolve, reject) => {
        const r = new FileReader();
        r.onload = () => {
          const s = String(r.result || "");
          resolve(s.slice(s.indexOf(",") + 1));
        };
        r.onerror = () => reject(new Error("Lecture impossible"));
        r.readAsDataURL(b);
      });
    const entryFile = (entry: FileSystemEntry) =>
      new Promise<File | null>((resolve) => {
        if (!entry.isFile) {
          resolve(null);
          return;
        }
        (entry as FileSystemFileEntry).file(
          (f) => resolve(f),
          () => resolve(null)
        );
      });
    const readBatch = (reader: FileSystemDirectoryReader) =>
      new Promise<FileSystemEntry[]>((resolve) => reader.readEntries((batch) => resolve(batch), () => resolve([])));
    const collectDirectory = async (dir: FileSystemDirectoryEntry, prefix: string, out: { path: string; file: File }[], depth: number): Promise<boolean> => {
      if (depth > 8) return false;
      const reader = dir.createReader();
      while (true) {
        const batch = await readBatch(reader);
        if (batch.length === 0) break;
        for (const child of batch) {
          if (child.isDirectory) {
            if (!(await collectDirectory(child as FileSystemDirectoryEntry, prefix + child.name + "/", out, depth + 1))) return false;
          } else if (child.isFile) {
            if (out.length >= 300) return false;
            const f = await entryFile(child);
            if (!f) return false;
            out.push({ path: prefix + child.name, file: f });
          }
        }
      }
      return true;
    };
    const onDrop = async (e: DragEvent) => {
      if (!hasFiles(e)) return;
      e.preventDefault();
      const dt = e.dataTransfer;
      if (!dt) return;
      const entries: FileSystemEntry[] = [];
      for (const it of Array.from(dt.items ?? [])) {
        if (it.kind !== "file") continue;
        const en = it.webkitGetAsEntry?.();
        if (en) entries.push(en);
      }
      const handleFile = async (f: File) => {
        try {
          if (f.size > 128 * 1024 * 1024) {
            toast("error", "Fichier trop volumineux", f.name + " dépasse 128 Mo.");
            return;
          }
          const b64 = await blobToBase64(f);
          const res = await call<{ imported: string[]; error?: string | null; state: AppState }>("importDropped", { name: f.name, dataBase64: b64 });
          if (res.state) setState(res.state);
          if (res.imported.length > 0) {
            toast("success", res.imported.length === 1 ? "Mod importé" : `${res.imported.length} mods importés`, res.imported.join(", "));
            if (res.error) toast("warning", "Import partiel", res.error);
            await loadInstalled(false);
            setLocalTick((t) => t + 1);
          } else if (res.error) {
            toast("error", "Import impossible", res.error);
          }
        } catch (err: any) {
          toast("error", "Import impossible", f.name + " : " + (err?.message ?? "erreur"));
        }
      };
      if (entries.length === 0) {
        const files = Array.from(dt.files ?? []);
        if (files.length > 5) toast("warning", "Trop de fichiers déposés", "5 fichiers maximum à la fois (ou dépose un dossier).");
        for (const f of files.slice(0, 5)) await handleFile(f);
        return;
      }
      let fileCount = 0;
      for (const entry of entries) {
        if (entry.isDirectory) {
          const dir = entry as FileSystemDirectoryEntry;
          const out: { path: string; file: File }[] = [];
          const ok = await collectDirectory(dir, "", out, 0);
          if (!ok) {
            toast("error", "Dossier trop volumineux", `${dir.name} dépasse les limites du glisser-déposer (300 fichiers, 8 niveaux). Utilise « Importer un dossier ».`);
            continue;
          }
          if (out.length === 0) {
            toast("warning", "Dossier vide", dir.name);
            continue;
          }
          let total = 0;
          for (const item of out) total += item.file.size;
          if (total > 64 * 1024 * 1024) {
            toast("error", "Dossier trop volumineux", `${dir.name} dépasse 64 Mo (glisser-déposer). Utilise « Importer un dossier ».`);
            continue;
          }
          try {
            const files: { path: string; dataBase64: string }[] = [];
            for (const item of out) files.push({ path: item.path, dataBase64: await blobToBase64(item.file) });
            const res = await call<{ imported: string[]; error?: string | null; state: AppState }>("importDroppedFolder", { name: dir.name, files });
            if (res.state) setState(res.state);
            if (res.imported.length > 0) {
              toast("success", `Dossier importé : ${dir.name}`, res.imported.join(", "));
              if (res.error) toast("warning", "Import partiel", res.error);
              await loadInstalled(false);
              setLocalTick((t) => t + 1);
            } else if (res.error) {
              toast("error", "Import impossible", res.error);
            }
          } catch (err: any) {
            toast("error", "Import impossible", dir.name + " : " + (err?.message ?? "erreur"));
          }
        } else if (entry.isFile) {
          if (fileCount >= 5) {
            toast("warning", "Trop de fichiers déposés", "5 fichiers maximum à la fois (ou dépose un dossier).");
            break;
          }
          fileCount++;
          const f = await entryFile(entry);
          if (f) await handleFile(f);
        }
      }
    };
    window.addEventListener("dragover", onOver);
    window.addEventListener("drop", onDrop);
    return () => {
      window.removeEventListener("dragover", onOver);
      window.removeEventListener("drop", onDrop);
    };
  }, [toast, loadInstalled]);

  const uninstall = useCallback(
    (mods: InstalledItem[]) => {
      if (mods.length === 0) return;
      setConfirm({
        title: mods.length === 1 ? "Désinstaller le mod" : "Désinstaller les mods",
        message:
          mods.length === 1
            ? `Désinstaller « ${mods[0].name} » du profil ?\nSes fichiers sont retirés du profil et placés dans la corbeille KiwiHub (restaurables 7 jours).`
            : `Désinstaller ${mods.length} mods du profil ?\nLeurs fichiers sont retirés du profil et placés dans la corbeille KiwiHub (restaurables 7 jours).`,
        confirmLabel: "Désinstaller",
        danger: true,
        action: async () => {
          const s = await call<AppState>("uninstall", { mods: mods.map((m) => ({ source: m.source, projectId: m.projectId })) });
          setState(s);
          setUpdates(null);
          await loadInstalled(false);
          toast("info", mods.length === 1 ? `Désinstallé : ${mods[0].name}` : `${mods.length} mods désinstallés`);
        }
      });
    },
    [toast, loadInstalled]
  );

  const updateAll = useCallback(async () => {
    if (updating) return;
    setUpdating(true);
    acceptProgress.current = true;
    try {
      const res = await call<{ updated: number; errors: string[]; state: AppState }>("updateAll");
      acceptProgress.current = false;
      setProgress(null);
      setState(res.state);
      if (res.errors.length > 0) toast("error", `${res.updated} mis à jour, ${res.errors.length} erreur(s)`, res.errors.join("\n"));
      else toast("success", res.updated === 0 ? "Tout est à jour" : `${res.updated} mod(s) mis à jour`);
      setUpdates(null);
      await loadInstalled(false);
    } catch (e: any) {
      toast("error", "Mise à jour impossible", e?.message);
    } finally {
      acceptProgress.current = false;
      setProgress(null);
      setUpdating(false);
    }
  }, [updating, toast, loadInstalled]);

  const runConfirm = useCallback(async () => {
    if (!confirm) return;
    setConfirmBusy(true);
    try {
      await confirm.action();
      setConfirm(null);
    } catch (e: any) {
      toast("error", "Erreur", e?.message);
    } finally {
      setConfirmBusy(false);
    }
  }, [confirm, toast]);

  // Profils
  const promptCreateProfile = useCallback(() => {
    setPrompt({
      title: "Nouveau profil",
      label: "Nom du profil :",
      initial: "Nouveau",
      confirmLabel: "Créer",
      hint: "Lettres, chiffres, espaces, - et _ (64 caractères max).",
      onSubmit: async (v) => {
        const s = await call<AppState>("createProfile", { name: v });
        setState(s);
        setPrompt(null);
        toast("success", "Profil créé", `« ${v.trim()} » est actif.`);
      }
    });
  }, [toast]);

  const promptDuplicateProfile = useCallback(
    (name: string) => {
      setPrompt({
        title: "Dupliquer le profil",
        label: "Nom du nouveau profil :",
        initial: `${name} - copie`,
        confirmLabel: "Dupliquer",
        onSubmit: async (v) => {
          const s = await call<AppState>("duplicateProfile", { source: name, name: v });
          setState(s);
          setPrompt(null);
          toast("success", "Profil dupliqué", `« ${v.trim()} » est actif.`);
        }
      });
    },
    [toast]
  );

  const promptRenameProfile = useCallback(
    (name: string) => {
      setPrompt({
        title: "Renommer le profil",
        label: "Nouveau nom :",
        initial: name,
        confirmLabel: "Renommer",
        onSubmit: async (v) => {
          const s = await call<AppState>("renameProfile", { source: name, target: v });
          setState(s);
          setPrompt(null);
          toast("success", "Profil renommé", `« ${name} » s'appelle maintenant « ${v.trim()} ».`);
        }
      });
    },
    [toast]
  );

  const deleteProfile = useCallback(
    (name: string) => {
      const info = game?.profiles.find((p) => p.name === name);
      setConfirm({
        title: "Supprimer le profil",
        message: `Supprimer définitivement le profil « ${name} »${info && info.mods > 0 ? ` et ses ${info.mods} mod(s)` : ""} ?\nLes fichiers du jeu ne sont pas touchés.`,
        confirmLabel: "Supprimer",
        danger: true,
        action: async () => {
          const s = await call<AppState>("deleteProfile", { name });
          setState(s);
          toast("info", "Profil supprimé", `« ${name} » a été supprimé.`);
        }
      });
    },
    [game, toast]
  );

  const exportProfile = useCallback(
    async (name: string) => {
      try {
        const r = await call<{ ok: boolean; message: string }>("exportProfile", { name });
        if (r.ok) toast("success", "Profil exporté", r.message);
      } catch (e: any) {
        toast("error", "Export impossible", e?.message);
      }
    },
    [toast]
  );

  const importProfile = useCallback(async () => {
    try {
      const pick = await call<{ ok: boolean; message: string }>("pickProfileZip");
      if (!pick.ok) return;
      const suggested = pick.message.split(/[\\/]/).pop()!.replace(/\.zip$/i, "");
      setPrompt({
        title: "Importer un profil",
        label: "Nom du nouveau profil :",
        initial: suggested,
        confirmLabel: "Importer",
        onSubmit: async (v) => {
          const s = await call<AppState>("importProfile", { path: pick.message, name: v });
          setState(s);
          setPrompt(null);
          toast("success", "Profil importé", `« ${v.trim()} » est actif.`);
        }
      });
    } catch (e: any) {
      toast("error", "Import impossible", e?.message);
    }
  }, [toast]);

  const openProfileFolder = useCallback((name: string) => {
    void call("openProfileFolder", { name }).catch(() => {});
  }, []);

  // Mods locaux
  const importLocal = useCallback(
    async (folder: boolean) => {
      try {
        const r = await call<{ imported: string[]; error?: string | null; state: AppState }>(folder ? "importLocalFolder" : "importLocalFile");
        setState(r.state);
        if (r.imported.length > 0) {
          toast("success", r.imported.length === 1 ? "Mod importé" : `${r.imported.length} mods importés`, r.imported.join(", "));
          await loadInstalled(false);
          setLocalTick((t) => t + 1);
        }
        if (r.error) toast(r.imported.length > 0 ? "warning" : "error", r.imported.length > 0 ? "Import partiel" : "Import impossible", r.error);
      } catch (e: any) {
        toast("error", "Import impossible", e?.message);
      }
    },
    [toast, loadInstalled]
  );

  // Reglages — modules internes
  const setModuleEnabled = useCallback(
    async (id: string, enabled: boolean) => {
      try {
        const s = await call<AppState>("setModuleEnabled", { id, enabled });
        setState(s);
        if (enabled) toast("success", "Module activé");
        else toast("info", "Module désactivé", "Ses fonctions ne chargent plus rien tant qu'il reste désactivé.");
      } catch (e: any) {
        toast("error", "Réglage du module impossible", e?.message);
        throw e;
      }
    },
    [toast]
  );

  const saveWebPrivacy = useCallback(
    async (trackingLevel: string, adBlockEnabled: boolean, keepWebPageInBackground: boolean) => {
      try {
        const s = await call<AppState>("saveWebPrivacy", { trackingLevel, adBlockEnabled, keepWebPageInBackground });
        setState(s);
        toast("success", "Confidentialité Web enregistrée", "Préférences du module Web prises en compte.");
      } catch (e: any) {
        toast("error", "Enregistrement impossible", e?.message);
        throw e;
      }
    },
    [toast]
  );

  const openModDownloads = useCallback(async () => {
    try {
      await call("openModDownloadsFolder");
    } catch (e: any) {
      toast("error", "Ouverture impossible", e?.message);
    }
  }, [toast]);

  const launchInstaller = useCallback(async () => {
    try {
      const res = await call<{ ok: boolean; message: string }>("runPendingInstaller");
      if (res.ok) {
        toast("success", "Installeur lancé", res.message);
        setNxmInstaller(null);
      } else {
        toast("info", "Lancement annulé", res.message);
      }
    } catch (e: any) {
      toast("error", "Lancement impossible", e?.message);
    }
  }, [toast]);

  const setWebFavoriteGame = useCallback(
    async (key: string, favorite: boolean) => {
      try {
        const s = await call<AppState>("webSetFavoriteGame", { key, favorite });
        setState(s);
      } catch (e: any) {
        toast("error", "Favori non enregistré", e?.message);
      }
    },
    [toast]
  );

  const setLibraryFavoriteGame = useCallback(
    async (key: string, favorite: boolean) => {
      try {
        const s = await call<AppState>("librarySetFavorite", { key, favorite });
        setState(s);
      } catch (e: any) {
        toast("error", "Favori non enregistré", e?.message);
      }
    },
    [toast]
  );

  // Reglages
  const saveGeneral = useCallback(
    async (autoScan: boolean, cfKey?: string, autoCheckUpdates?: boolean, autoCheckAppUpdates?: boolean) => {
      const args: any = { autoScan };
      if (cfKey !== undefined) args.curseForgeKey = cfKey;
      if (autoCheckUpdates !== undefined) args.autoCheckUpdates = autoCheckUpdates;
      if (autoCheckAppUpdates !== undefined) args.autoCheckAppUpdates = autoCheckAppUpdates;
      try {
        const s = await call<AppState>("saveSettings", args);
        setState(s);
        if (cfKey !== undefined) toast("success", cfKey.length > 0 ? "Clé CurseForge enregistrée" : "Clé CurseForge supprimée");
      } catch (e: any) {
        toast("error", "Enregistrement impossible", e?.message);
        throw e;
      }
    },
    [toast]
  );

  const closeAppNotes = useCallback(async () => {
    setShowAppNotes(false);
    try {
      const s = await call<AppState>("markAppNotesSeen");
      setState(s);
    } catch {
      /* la modale reste fermee ; elle sera reproposee au prochain lancement */
    }
  }, []);

  const downloadAppUpdate = useCallback(async () => {
    if (updateBusy) return;
    setUpdateBusy(true);
    setUpdateError(null);
    try {
      const u = await call<AppUpdateInfo>("downloadAppUpdate");
      setAppUpdate(u);
      setShowInstallUpdate(true);
    } catch (e: any) {
      const msg = e?.message ?? String(e);
      setUpdateError(msg);
      toast("error", "Mise à jour non téléchargée", msg);
    } finally {
      setUpdateBusy(false);
    }
  }, [toast, updateBusy]);

  const installAppUpdate = useCallback(async () => {
    if (updateBusy) return;
    setUpdateBusy(true);
    try {
      await call("applyAppUpdate");
      toast("info", "Installation en cours", "KiwiHub va se fermer puis redémarrer.");
    } catch (e: any) {
      setShowInstallUpdate(false);
      setUpdateError(e?.message ?? String(e));
      toast("error", "Installation impossible", e?.message);
    } finally {
      setUpdateBusy(false);
    }
  }, [toast, updateBusy]);

  const saveGameAdvanced = useCallback(
    async (fields: { launchModdedArgs: string; launchVanillaArgs: string; steamAppId: number | null; steamMode: number; profileRoot: string }): Promise<boolean> => {
      if (!game) return false;
      try {
        const full: GameFields = { ...fullFields(game), steamAppId: fields.steamAppId, steamMode: fields.steamMode, launchModdedArgs: fields.launchModdedArgs, launchVanillaArgs: fields.launchVanillaArgs, profileRoot: fields.profileRoot };
        const s = await call<AppState>("saveGame", { originalKey: game.key, game: full });
        setState(s);
        toast("success", "Réglages enregistrés");
        return true;
      } catch (e: any) {
        toast("error", "Enregistrement impossible", e?.message);
        return false;
      }
    },
    [game, toast]
  );

  const saveMinecraft = useCallback(
    async (mc: { minecraftLaunchVersion: string; minecraftUsername: string; minecraftMemoryMb: number; minecraftJavaPath: string; minecraftJvmArgs: string }): Promise<boolean> => {
      if (!game) return false;
      try {
        const full: GameFields = { ...fullFields(game), minecraftLaunchVersion: mc.minecraftLaunchVersion, minecraftUsername: mc.minecraftUsername, minecraftMemoryMb: mc.minecraftMemoryMb, minecraftJavaPath: mc.minecraftJavaPath, minecraftJvmArgs: mc.minecraftJvmArgs };
        const s = await call<AppState>("saveGame", { originalKey: game.key, game: full });
        setState(s);
        toast("success", "Réglages Minecraft enregistrés", mc.minecraftLaunchVersion ? `Version lancée : ${mc.minecraftLaunchVersion}` : "Aucune version sélectionnée.");
        return true;
      } catch (e: any) {
        toast("error", "Enregistrement impossible", e?.message);
        return false;
      }
    },
    [game, toast]
  );

  const browseFolder = useCallback(async (): Promise<string | null> => {
    try {
      const r = await call<{ ok: boolean; message: string }>("pickFile", { start: "" });
      return r.ok ? r.message : null;
    } catch {
      return null;
    }
  }, []);

  const restoreInjection = useCallback(() => {
    setConfirm({
      title: "Restaurer le dossier du jeu",
      message: `Retirer l'injection KiwiHub du dossier de « ${game?.name ?? ""} » et restaurer les fichiers d'origine sauvegardés ?\nLes fichiers du jeu reviennent à leur état d'avant l'injection.`,
      confirmLabel: "Restaurer",
      danger: true,
      action: async () => {
        const r = await call<{ ok: boolean; count: number; message: string }>("restoreInjection");
        toast(r.ok ? "success" : "info", r.ok ? "Dossier du jeu restauré" : "Rien à restaurer", r.message);
      }
    });
  }, [game?.name, toast]);

  const cleanInterop = useCallback(async () => {
    try {
      const r = await call<{ ok: boolean; message: string }>("cleanInterop");
      toast(r.ok ? "success" : "info", r.ok ? "Interop supprimé" : "Rien à faire", r.message);
    } catch (e: any) {
      toast("error", "Erreur", e?.message);
    }
  }, [toast]);

  // Lancement
  const doLaunch = useCallback(
    async (vanilla: boolean, force = false, world = "") => {
      if (installing || updating) {
        toast("info", "Opération en cours", "Attends la fin de l'installation ou de la mise à jour avant de lancer le jeu.");
        return;
      }
      try {
        const res = await call<LaunchResult>("launch", { vanilla: !vanilla ? false : true, force, world });
        if (res.launched) {
          toast("success", "C'est parti !", world ? `Reprise de la sauvegarde « ${world} »` : vanilla ? "Lancement sans mods" : "Lancement avec mods");
          return;
        }
        if (res.blocking && res.error) {
          const isJava = /Java \d+/.test(res.error);
          setConfirm({
            title: "Lancement impossible",
            message: res.error + "\n\n" + (isJava ? "L'onglet Java permet d'installer le runtime officiel Mojang en un clic." : "Vérifie les réglages de lancement (version, Java, chemins) puis réessaie."),
            confirmLabel: isJava ? "Ouvrir l'onglet Java" : "Ouvrir les réglages",
            cancelLabel: "Fermer",
            action: async () => {
              setPage(isJava ? "java" : "settings");
            }
          });
          return;
        }
        if (res.problems && res.problems.length > 0) {
          setConfirm({
            title: vanilla ? "Lancer sans mods" : "Lancer avec mods",
            message: res.problems.map((p) => "• " + p).join("\n") + "\n\nLancer quand même ?",
            confirmLabel: "Lancer",
            cancelLabel: "Annuler",
            action: async () => {
              await doLaunch(vanilla, true, world);
            }
          });
          return;
        }
        toast("error", "Lancement impossible", res.error ?? "Erreur inconnue");
      } catch (e: any) {
        toast("error", "Lancement impossible", e?.message);
      }
    },
    [toast, installing, updating]
  );

  const loadWorlds = useCallback(async () => {
    if (!game?.isMinecraft || !activeProfile) {
      setMcWorlds([]);
      return;
    }
    try {
      setMcWorlds(await call<McWorld[]>("mcWorlds"));
    } catch {
      setMcWorlds([]);
    }
  }, [game?.key, game?.isMinecraft, activeProfile]);

  useEffect(() => {
    void loadWorlds();
  }, [loadWorlds, gameStatus?.running]);

  const stopGame = useCallback(() => {
    if (!gameStatus?.running) return;
    setConfirm({
      title: "Arrêter le jeu ?",
      message: `Le processus de « ${gameStatus.game ?? "jeu"} » sera fermé de force. Les mondes en cours risquent de ne pas être sauvegardés.`,
      confirmLabel: "Arrêter",
      danger: true,
      action: async () => {
        stoppingRef.current = true;
        await call("gameStop");
        toast("info", "Jeu arrêté");
      }
    });
  }, [gameStatus, toast]);

  const openGlobalResult = useCallback(
    async (item: GlobalSearchItem) => {
      setGlobalOpen(false);
      if (item.kind === "installed") {
        setPage("installed");
        return;
      }
      try {
        if (item.gameKey && item.gameKey !== state?.activeGameKey) {
          const s = await call<AppState>("selectGame", { key: item.gameKey });
          setState(s);
        }
        if (item.sourceId) setSourceIdCmd(item.sourceId);
        setPage("discover");
        setOpenModId(item.id);
      } catch (e: any) {
        toast("error", "Ouverture impossible", e?.message);
      }
    },
    [state?.activeGameKey, toast]
  );

  const saveCollection = useCallback(
    (ids: string[]) => {
      if (!game || !activeSource || ids.length === 0) return;
      const items = ids.map((id) => ({ sourceId: activeSource, modId: id, name: catalog?.mods.find((m) => m.id === id)?.name ?? id }));
      setPrompt({
        title: "Nouvelle collection",
        label: "Nom de la collection (ex. Essentiels, PvP, Performance)",
        hint: `${items.length} mod(s) seront enregistrés pour ${game.name}. Tu pourras les réinstaller en un clic depuis Mods locaux.`,
        confirmLabel: "Enregistrer",
        onSubmit: async (name) => {
          try {
            await call("collectionSave", { name, sourceId: activeSource, items });
            toast("success", "Collection enregistrée", `« ${name.trim()} » (${items.length} mod(s)). Applique-la depuis Mods locaux → Collections.`);
          } catch (e: any) {
            toast("error", "Collection non enregistrée", e?.message);
          }
        }
      });
    },
    [game, activeSource, catalog, toast]
  );

  const preloadMods = useCallback(
    async (ids: string[]) => {
      if (!activeSource || ids.length === 0) return;
      acceptProgress.current = true;
      try {
        const res = await call<{ files: number; bytes: number; errors: string[]; message: string }>("predownload", { sourceId: activeSource, modIds: ids });
        acceptProgress.current = false;
        setProgress(null);
        if (res.errors.length > 0) toast("error", `${res.files} fichier(s) prêt(s), ${res.errors.length} erreur(s)`, res.message + "\n" + res.errors.slice(0, 3).join("\n"));
        else toast("success", "Prêt pour le hors-ligne", res.message);
      } catch (e: any) {
        toast("error", "Téléchargement impossible", e?.message);
      } finally {
        acceptProgress.current = false;
        setProgress(null);
      }
    },
    [activeSource, toast]
  );

  const applyImported = useCallback(
    (s: AppState, inst: InstalledPayload) => {
      setState(s);
      setInstalled(inst);
      setUpdates(null);
      setLocalTick((t) => t + 1);
    },
    []
  );

  const showCommand = useCallback(
    async (vanilla: boolean) => {
      try {
        const res = await call<LaunchResult>("describe", { vanilla });
        const cmd = res.command ?? "";
        const problems = res.problems ?? [];
        setConfirm({
          title: vanilla ? "Commande — lancement sans mods" : "Commande — lancement moddé",
          message: (problems.length > 0 ? "À vérifier :\n" + problems.map((p) => "• " + p).join("\n") + "\n\n" : "") + (cmd || "(aucune commande)"),
          confirmLabel: "Copier",
          action: async () => {
            await copyText(cmd);
            toast("success", "Commande copiée");
          }
        });
      } catch (e: any) {
        toast("error", "Commande indisponible", e?.message);
      }
    },
    [toast]
  );

  // -----------------------------------------------------------------------
  // Palette de commandes
  // -----------------------------------------------------------------------

  const paletteItems = useMemo<PaletteItem[]>(() => {
    const items: PaletteItem[] = [];
    const add = (category: string, title: string, detail: string, search: string, run: () => void, icon?: ReactNode) =>
      items.push({ id: category + "|" + title, category, title, detail, search: (category + " " + title + " " + detail + " " + search).toLowerCase(), icon, run });

    for (const p of pages) add("Page", p.label, "", p.id, () => setPage(p.id), p.icon);
    if (game) {
      add("Action", "Lancer moddé", game.name, "launch lancer modde", () => void doLaunch(false), <Rocket size={15} />);
      add("Action", "Lancer sans mods", game.name, "launch lancer vanilla sans mods", () => void doLaunch(true), <Play size={15} />);
      add("Action", "Voir la commande", game.name, "commande dry-run copier", () => void showCommand(false), <Terminal size={15} />);
      add("Action", "Nouveau profil", game.name, "profil creer nouveau", () => promptCreateProfile(), <Plus size={15} />);
      add("Action", "Rafraîchir le catalogue", game.name, "rafraichir catalogue refresh", () => { setPage("discover"); if (activeSource) void loadCatalog(true, game.key, activeSource); }, <RefreshCw size={15} />);
    }
    add("Action", "Rechercher les jeux", "Scan des launchers et des disques", "scan rechercher jeux detecter", () => void startScan(true, true), <ScanSearch size={15} />);
    add("Action", "Ajouter un jeu", "Ajout manuel", "ajouter jeu manuel", () => setGameEdit({ game: null }), <Plus size={15} />);
    add("Action", "Recherche universelle", "Tous les catalogues (Modrinth, Thunderstore, installés)", "recherche universelle globale search", () => setGlobalOpen(true), <Radar size={15} />);
    add("Action", "Assistant de démarrage", "Revoir les 3 étapes de prise en main", "onboarding assistant bienvenue aide", () => setOnboarding(true), <HelpCircle size={15} />);
    add("Action", "Ouvrir le journal", "kiwihub.log", "journal log ouvrir", () => void call("openLog").catch(() => {}), <BookOpen size={15} />);

    for (const g of state?.games ?? []) {
      add("Jeu", g.name, g.community || g.loaderName, g.key + " " + g.exe, () => void selectGame(g.key), <Gamepad2 size={15} />);
    }
    for (const p of game?.profiles ?? []) {
      add("Profil", p.name, `${p.mods} mod${p.mods > 1 ? "s" : ""} · ${game?.name ?? ""}`, "profil " + p.name, () => void selectProfile(p.name), <UserRound size={15} />);
    }
    for (const m of (catalog?.mods ?? []).slice(0, 900)) {
      const fav = state?.favorites.some((f) => f.toLowerCase() === modKey(m.sourceId, m.id));
      add("Mod", m.name, m.author + (fav ? " · ★" : ""), m.id + " " + m.author + " " + m.summary, () => { setPage("discover"); setOpenModId(m.id); }, <Sparkles size={15} />);
    }
    for (const m of installed?.mods ?? []) {
      add("Installé", m.name, `v${m.version} · ${m.sourceName}`, m.projectId + " " + m.fullName, () => setPage("installed"), <Package size={15} />);
    }
    return items;
  }, [state, game, installed, catalog, activeProfile, pages, doLaunch, showCommand, promptCreateProfile, selectGame, selectProfile, startScan, loadCatalog, activeSource]);

  const runPalette = (item: PaletteItem) => {
    setPaletteOpen(false);
    window.setTimeout(() => item.run(), 0);
  };

  // -----------------------------------------------------------------------
  // Rendu
  // -----------------------------------------------------------------------

  if (bootError) {
    return (
      <div className="h-full w-full flex items-center justify-center bg-bg">
        <div className="card max-w-[460px] p-6 text-center">
          <div className="flex justify-center mb-3">
            <PoseImg pose={6} size={92} />
          </div>
          <div className="text-[16px] font-bold">Impossible de charger KiwiHub</div>
          <div className="text-[13px] text-muted mt-2 leading-relaxed">{bootError}</div>
          <button className="btn btn-primary mt-4" onClick={() => window.location.reload()}>
            Réessayer
          </button>
        </div>
      </div>
    );
  }

  if (!state) {
    return (
      <div className="h-full w-full flex flex-col items-center justify-center bg-bg gap-4">
        <div className="w-[92px] h-[92px] rounded-[26px] bg-gradient-to-b from-white/[0.07] to-transparent border border-line flex items-center justify-center">
          <PoseImg pose={5} size={70} />
        </div>
        <div className="flex items-center gap-2 text-[13px] text-muted">
          <Spinner size={15} className="text-kiwi" /> Chargement de KiwiHub…
        </div>
      </div>
    );
  }

  const pageTitle = pages.find((p) => p.id === page)?.label ?? "";
  const pageSubtitle =
    page === "discover"
      ? game
        ? `${game.name} · ${game.isMinecraft ? `Minecraft ${game.minecraftLoader}` : "Thunderstore " + (game.community || "—")}`
        : "Aucun jeu sélectionné"
      : page === "promotions"
        ? "Offres du moment, recherche par titre et suivi de prix."
      : page === "library"
        ? "Vos jeux détectés, sélectionnés et lancés depuis un seul endroit."
      : page === "installed"
        ? game
          ? `Profil « ${activeProfile ?? "aucun"} » · ${game.name}`
          : "Aucun jeu sélectionné"
        : page === "games"
          ? "Tous les jeux avec catalogue Thunderstore, à ajouter à KiwiHub en un clic."
        : page === "profiles"
          ? "Un dossier isolé par profil : mods, configs et loader."
          : page === "local"
            ? "Importe tes propres mods et partage tes profils."
            : page === "java"
              ? "Runtimes Java officiels Mojang, détectés et installés selon les versions de Minecraft."
              : page === "guides"
                ? "Guide complet : prise en main, jeux, Minecraft, mods, profils, outils et dépannage."
                : page === "web"
                  ? "Sites de mods dans un navigateur isolé (Nexus Mods, Thunderstore, Modrinth, CurseForge)."
                  : "Jeu sélectionné, lancement, général et outils.";

  const activeProfileInfo = game?.profiles.find((p) => p.name === activeProfile);
  const installedCount = activeProfileInfo?.mods ?? 0;
  const updCount = updates?.updates.length ?? 0;

  const noGame = (
    <div className="card">
      <EmptyState pose={3} title="Aucun jeu dans KiwiHub" text="Lance une recherche pour détecter automatiquement les jeux moddables installés sur ce PC (Steam, Epic, Ubisoft, disques…), ou ajoute un jeu manuellement.">
        <button className="btn btn-primary" onClick={() => void startScan(true, true)}>
          <ScanSearch size={15} /> Rechercher les jeux
        </button>
        <button className="btn" onClick={() => setGameEdit({ game: null })}>
          <Plus size={15} /> Ajouter un jeu
        </button>
      </EmptyState>
    </div>
  );

  return (
    <div className="h-full w-full flex bg-bg text-ink overflow-hidden">
      {/* Barre laterale */}
      <aside className="w-[236px] shrink-0 border-r border-line bg-[#0b0e14] flex flex-col relative overflow-hidden kh-sidebar">
        <div className="absolute -top-24 -left-16 w-[260px] h-[260px] rounded-full bg-kiwi/[0.07] blur-[70px] pointer-events-none" />
        <div className="relative px-4 pt-4 pb-3 flex items-center gap-2.5">
          <img src="mascot/badge.png" alt="" className="w-[38px] h-[38px] rounded-[11px] shadow-lg shadow-black/40 shrink-0 object-contain" draggable={false} />
          <div className="min-w-0">
            <div className="text-[17px] font-extrabold tracking-tight leading-none">KiwiHub</div>
            <div className="text-[10.5px] text-faint mt-1.5 font-medium whitespace-nowrap">Mods · profils · jeux</div>
          </div>
        </div>

        <nav className="relative px-3 pt-2 flex flex-col gap-1">
          {pages.map((p) => {
            const active = page === p.id;
            return (
              <button key={p.id} className={cn("sidebar-item", active && "sidebar-item-active")} onClick={() => setPage(p.id)}>
                {p.icon}
                <span className="flex-1 text-left">{p.label}</span>
                {p.id === "installed" && installedCount > 0 && (
                  <span className="badge bg-white/[0.06] text-muted border border-line min-w-[22px] justify-center">{installedCount}</span>
                )}
                {p.id === "installed" && updCount > 0 && (
                  <span className="badge bg-warn/12 text-warn border border-warn/25 min-w-[22px] justify-center" data-updates-badge title={`${updCount} mise${updCount > 1 ? "s" : ""} à jour disponible${updCount > 1 ? "s" : ""}`}>
                    <AlertTriangle size={11} /> {updCount}
                  </span>
                )}
                {p.id === "profiles" && (game?.profiles.length ?? 0) > 0 && (
                  <span className="badge bg-white/[0.06] text-muted border border-line min-w-[22px] justify-center">{game?.profiles.length}</span>
                )}
                {p.id === "promotions" && (promoWatch?.badgeCount ?? 0) > 0 && (
                  <span className="badge bg-kiwi/12 text-kiwi border border-kiwi/25 min-w-[22px] justify-center" data-promo-badge title={`${promoWatch!.badgeCount} jeu${promoWatch!.badgeCount > 1 ? "x" : ""} sous le prix cible`}>
                    <Target size={11} /> {promoWatch!.badgeCount}
                  </span>
                )}
              </button>
            );
          })}
        </nav>

        <div className="flex-1" />

        <div className="relative m-3 rounded-[16px] border border-line bg-gradient-to-b from-white/[0.04] to-transparent p-3.5 flex flex-col items-center text-center">
          <PoseImg pose={scan.running ? 2 : 4} size={64} className="-mt-1" />
          {scan.running ? (
            <div className="mt-1.5 flex items-center gap-1.5 text-[11.5px] text-kiwi font-semibold">
              <Radar size={13} className="anim-pulse" /> Recherche de jeux…
            </div>
          ) : (
            <div className="mt-1.5 text-[11.5px] text-muted font-medium">
              {state.games.length} jeu{state.games.length > 1 ? "x" : ""} · {fmtNum(state.settings.scanCacheCount)} détecté{state.settings.scanCacheCount > 1 ? "s" : ""}
            </div>
          )}
          <div className="text-[10.5px] text-faint mt-1 leading-relaxed">Les sauvegardes du jeu ne sont jamais touchées.</div>
        </div>
      </aside>

      {/* Zone principale */}
      <div className="flex-1 min-w-0 flex flex-col">
        <header className="h-[66px] shrink-0 px-6 flex items-center gap-3 border-b border-line bg-bg/70 backdrop-blur relative z-30 kh-topbar">
          <div className="min-w-0 flex-1">
            <div className="kh-topbar-title text-[19px] font-extrabold tracking-tight leading-tight truncate">{pageTitle}</div>
            <div className="kh-topbar-sub text-[12px] text-muted truncate mt-0.5">{pageSubtitle}</div>
          </div>

          {/* Les sélecteurs jeu/profil ne s'appliquent pas au catalogue Promotions : masqués sur cette page. */}
          {page !== "promotions" && (<>
          {/* Selecteur de jeu */}
          <Menu
            width={310}
            trigger={(open) => (
              <span className={cn("h-10 pl-2 pr-2.5 rounded-[12px] border bg-white/[0.025] flex items-center gap-2.5 transition-colors max-w-[230px]", open ? "border-kiwi/40 bg-white/[0.05]" : "border-line hover:border-line-strong")}>
                {game ? <GameTile name={game.name} size={28} /> : <span className="w-7 h-7 rounded-[9px] bg-white/[0.05] border border-line flex items-center justify-center text-faint"><Gamepad2 size={14} /></span>}
                <span className="min-w-0 text-left flex-1">
                  <span className="block text-[12.5px] font-bold leading-tight truncate">{game?.name ?? "Aucun jeu"}</span>
                  <span className="block text-[10.5px] text-faint leading-tight truncate mt-0.5">{game ? game.loaderName : "Choisir un jeu"}</span>
                </span>
                <ChevronDown size={14} className="text-faint shrink-0" />
              </span>
            )}
          >
            {(close) => (
              <>
                <div className="px-2.5 pt-1 pb-1.5 text-[10.5px] font-bold uppercase tracking-[0.08em] text-faint">Jeux ({state.games.length})</div>
                {state.games.map((g) => (
                  <MenuItem
                    key={g.key}
                    icon={<GameTile name={g.name} size={26} />}
                    title={g.name}
                    detail={g.isMinecraft ? `Minecraft ${g.minecraftLoader}` : g.community ? `Thunderstore · ${g.community}` : `${g.loaderName} · ${g.originLabel}`}
                    active={g.key === state.activeGameKey}
                    onClick={() => {
                      close();
                      void selectGame(g.key);
                    }}
                  />
                ))}
                <div className="h-px bg-line my-1.5" />
                <MenuItem
                  icon={<ScanSearch size={15} />}
                  title="Rechercher les jeux"
                  detail="Launchers + scan des disques"
                  onClick={() => {
                    close();
                    void startScan(true, true);
                  }}
                />
                <MenuItem
                  icon={<Plus size={15} />}
                  title="Ajouter un jeu"
                  detail="Ajout manuel"
                  onClick={() => {
                    close();
                    setGameEdit({ game: null });
                  }}
                />
              </>
            )}
          </Menu>

          {/* Selecteur de profil */}
          {game && (
            <Menu
              width={280}
              trigger={(open) => (
                <span className={cn("h-10 pl-2 pr-2.5 rounded-[12px] border bg-white/[0.025] flex items-center gap-2.5 transition-colors max-w-[190px]", open ? "border-kiwi/40 bg-white/[0.05]" : "border-line hover:border-line-strong")}>
                  <span className={cn("w-7 h-7 rounded-[9px] flex items-center justify-center text-[12px] font-extrabold shrink-0 border", activeProfile ? "bg-kiwi/15 border-kiwi/25 text-kiwi" : "bg-white/[0.04] border-line text-faint")}>
                    {activeProfile ? activeProfile.charAt(0).toUpperCase() : <UserRound size={13} />}
                  </span>
                  <span className="min-w-0 text-left flex-1">
                    <span className="block text-[12.5px] font-bold leading-tight truncate">{activeProfile ?? "Aucun profil"}</span>
                    <span className="block text-[10.5px] text-faint leading-tight truncate mt-0.5">{activeProfile ? `${installedCount} mod${installedCount > 1 ? "s" : ""}` : "Créer un profil"}</span>
                  </span>
                  <ChevronDown size={14} className="text-faint shrink-0" />
                </span>
              )}
            >
              {(close) => (
                <>
                  <div className="px-2.5 pt-1 pb-1.5 text-[10.5px] font-bold uppercase tracking-[0.08em] text-faint">Profil actif — {game.name}</div>
                  {game.profiles.length === 0 && <div className="px-2.5 py-2 text-[12px] text-muted">Aucun profil. Crée-en un pour installer des mods.</div>}
                  {game.profiles.map((p) => (
                    <MenuItem
                      key={p.name}
                      icon={<span className="text-[12px] font-extrabold">{p.name.charAt(0).toUpperCase()}</span>}
                      title={p.name}
                      detail={`${p.mods} mod${p.mods > 1 ? "s" : ""} · ${p.enabled} actif${p.enabled > 1 ? "s" : ""}`}
                      active={p.name === activeProfile}
                      onClick={() => {
                        close();
                        void selectProfile(p.name);
                      }}
                    />
                  ))}
                  <div className="h-px bg-line my-1.5" />
                  <MenuItem
                    icon={<Plus size={15} />}
                    title="Nouveau profil"
                    onClick={() => {
                      close();
                      promptCreateProfile();
                    }}
                  />
                  <MenuItem
                    icon={<Layers size={15} />}
                    title="Gérer les profils"
                    detail="Dupliquer, renommer, exporter, supprimer"
                    onClick={() => {
                      close();
                      setPage("profiles");
                    }}
                  />
                </>
              )}
            </Menu>
          )}
          </>)}

          <button className="btn h-10 !px-2.5" onClick={() => setGlobalOpen(true)} title="Recherche universelle (tous les catalogues)">
            <Radar size={16} className="text-muted" />
          </button>

          <button className="btn h-10 !px-2.5" onClick={() => setPage("guides")} title="Guide complet et aide">
            <HelpCircle size={16} className="text-muted" />
          </button>

          <button className="btn h-10 !px-2.5 gap-2" onClick={() => setPaletteOpen(true)} title="Palette de commandes (Ctrl+K)">
            <Search size={15} className="text-muted" />
            <span className="text-[12px] text-muted hidden 2xl:inline">Rechercher…</span>
            <span className="hidden xl:inline-flex items-center gap-1">
              <span className="kbd">Ctrl</span>
              <span className="kbd">K</span>
            </span>
          </button>
        </header>

        <main className="kh-content flex-1 min-h-0 overflow-y-auto px-6 py-[18px]">
          {appUpdate?.available && (
            <div data-update-banner className="mb-4 flex flex-wrap items-center gap-3 rounded-xl border border-line bg-card px-4 py-2.5 text-[12.5px]">
              <img src={banane.badgeEclair} alt="" draggable={false} data-asset="update-badge" className="w-[24px] h-[24px] object-contain shrink-0 select-none" />
              <span className="font-semibold whitespace-nowrap">Version {appUpdate.latestVersion} disponible</span>
              {!appUpdate.downloadable && appUpdate.message && <span className="text-muted min-w-0 flex-1">{appUpdate.message}</span>}
              <span className="flex-1" />
              <button type="button" className="btn btn-ghost !py-1 !px-2.5" data-action="update-notes" onClick={() => setShowUpdateNotes(true)}>
                Voir les notes
              </button>
              <button
                type="button"
                className="btn btn-primary !py-1 !px-2.5"
                data-action="download-update"
                disabled={updateBusy || !appUpdate.downloadable}
                onClick={() => void downloadAppUpdate()}
              >
                {updateBusy ? "Traitement…" : "Télécharger et installer"}
              </button>
            </div>
          )}
          {updateError && (
            <div data-update-error className="mb-4 rounded-xl border border-danger/40 bg-danger/10 px-4 py-2.5 text-[12px] text-danger">
              {updateError}
            </div>
          )}
          {page === "discover" &&
            (game ? (
              <>
                <LaunchBar
                  game={game}
                  profile={activeProfile}
                  mods={installedCount}
                  updates={updCount}
                  worlds={mcWorlds}
                  onLaunch={(v) => void doLaunch(v)}
                  onLaunchWorld={(folder) => void doLaunch(false, false, folder)}
                  onCommand={(v) => void showCommand(v)}
                  onWorlds={() => setWorldsOpen(true)}
                />
                <CatalogHint game={game} onOpenSettings={() => setPage("settings")} onOpenNexusEdit={() => setGameEdit({ game, focusNexus: true })} />
                <CatalogPage
                  game={game}
                  profile={activeProfile}
                  installed={installed?.mods ?? []}
                  updates={updates?.updates ?? []}
                  favorites={state.favorites}
                  catalog={catalog}
                  loading={catalogLoading}
                  error={catalogError}
                  sourceId={activeSource}
                  installing={installing}
                  selectedModId={openModId}
                  onSelectMod={setOpenModId}
                  focusSearchSignal={searchSignal}
                  onSourceChange={(id) => setSourceIdCmd(id)}
                  onReload={(force) => game && activeSource && void loadCatalog(force, game.key, activeSource)}
                  onSearch={(req, append) => game && activeSource && void loadCatalog(false, game.key, activeSource, req, append)}
                  onOpenSettings={() => setPage("settings")}
                  onToggleFavorite={(src, id) => void toggleFavorite(src, id)}
                  onInstall={install}
                  onInstallVersion={installVersion}
                  onSaveCollection={saveCollection}
                  onPreload={(ids) => void preloadMods(ids)}
                  onOpenGameEdit={() => setGameEdit({ game })}
                  onGoInstalled={() => setPage("installed")}
                />
              </>
            ) : (
              noGame
            ))}

          {page === "promotions" && state.settings.priceEnabled && (
            <PromotionsPage state={state} onToast={toast} initialWatchState={promoWatch} onWatchStateChange={setPromoWatch} />
          )}

          {page === "library" && <LibraryPage state={state} onToast={toast} onSetFavorite={setLibraryFavoriteGame} />}

          {page === "games" && (
            <GamesCatalogPage
              configuredGames={state.games}
              onAdd={(prefill) => setGameEdit({ game: null, prefill })}
              onEdit={(key) => {
                const g = state.games.find((x) => x.key === key);
                if (g) setGameEdit({ game: g });
              }}
            />
          )}

          {page === "installed" &&
            (game ? (
              <InstalledPage
                game={game}
                profile={activeProfile}
                installed={installed}
                loading={installedLoading}
                updates={updates}
                updatesChecking={updatesChecking}
                updating={updating}
                onSetEnabled={(mods, enabled) => void setEnabled(mods, enabled)}
                onSetPinned={(mods, pinned) => void setPinned(mods, pinned)}
                onUninstall={uninstall}
                onCheckUpdates={() => void checkUpdates()}
                onUpdateAll={() => void updateAll()}
                onRefresh={reloadCurrent}
                onGoDiscover={() => setPage("discover")}
                onOpenFolder={() => void call("openProfileFolder", { name: activeProfile ?? "" }).catch(() => {})}
                onCreateProfile={promptCreateProfile}
                onToast={toast}
                onChanged={() => void refreshAll()}
              />
            ) : (
              noGame
            ))}

          {page === "profiles" &&
            (game ? (
              <ProfilesPage
                game={game}
                onSelect={(name) => void selectProfile(name)}
                onCreate={promptCreateProfile}
                onDuplicate={promptDuplicateProfile}
                onRename={promptRenameProfile}
                onDelete={deleteProfile}
                onExport={(name) => void exportProfile(name)}
                onImport={() => void importProfile()}
                onOpenFolder={openProfileFolder}
                onToast={toast}
                onChanged={() => void refreshAll()}
              />
            ) : (
              noGame
            ))}

          {page === "local" &&
            (game ? (
              <LocalPage
                game={game}
                profile={activeProfile}
                installed={installed}
                refreshTick={localTick}
                onImportFile={() => void importLocal(false)}
                onImportFolder={() => void importLocal(true)}
                onExportProfile={() => activeProfile && void exportProfile(activeProfile)}
                onImportProfile={() => void importProfile()}
                onUninstall={uninstall}
                onRefresh={() => {
                  void loadInstalled(false);
                  setLocalTick((t) => t + 1);
                }}
                onToast={toast}
                onImported={applyImported}
                onStateChanged={() => void refreshAll()}
              />
            ) : (
              noGame
            ))}

          {page === "java" && <JavaPage onToast={toast} />}

          {page === "guides" && <GuidePage game={game} onNavigate={(p) => setPage(p as PageId)} />}

          {page === "web" && <WebPage state={state} onToast={toast} onConfigureNexus={(g) => setGameEdit({ game: g, focusNexus: true })} onSetFavorite={setWebFavoriteGame} />}

          {page === "settings" &&
            (game ? (
              <SettingsPage
                game={game}
                settings={state.settings}
                modules={state.modules}
                onSetModuleEnabled={setModuleEnabled}
                webPrefs={state.webPrefs}
                onSaveWebPrivacy={saveWebPrivacy}
                onEditGame={() => setGameEdit({ game })}
                onOpenGameFolder={() => void call("openGameFolder", { key: game.key }).catch(() => {})}
                onSaveGame={saveGameAdvanced}
                onSaveMinecraft={saveMinecraft}
                onToast={toast}
                onRefreshState={refreshAll}
                onSaveGeneral={saveGeneral}
                onRestoreInjection={restoreInjection}
                onCleanInterop={() => void cleanInterop()}
                onOpenLog={() => void call("openLog").catch(() => {})}
                onOpenDataFolder={() => void call("openDataFolder").catch(() => {})}
                onBrowseFolder={browseFolder}
              />
            ) : (
              <div className="space-y-4">
                {noGame}
                <PriceSettingsCard settings={state.settings} onToast={toast} onRefreshState={refreshAll} />
                <ModulesSettingsCard modules={state.modules} onSetModuleEnabled={setModuleEnabled} webPrefs={state.webPrefs} onSaveWebPrivacy={saveWebPrivacy} />
              </div>
            ))}
        </main>
      </div>

      {/* Surcouches */}
      <Toasts items={toasts} onDismiss={(id) => setToasts((prev) => prev.filter((t) => t.id !== id))} />
      <ProgressCard progress={progress ?? (mcProgress?.active ? { active: true, title: mcProgress.title || "Préparation de Minecraft", mod: mcProgress.step || "", step: "", percent: 0 } : null)} updates={updatesProgress} />
      <GameConsole status={gameStatus} lines={gameLines} open={consoleOpen} onToggle={() => setConsoleOpen((v) => !v)} onClear={() => setGameLines([])} onStop={stopGame} />

      {globalOpen && <GlobalSearchModal onClose={() => setGlobalOpen(false)} onPick={(it) => void openGlobalResult(it)} />}
      {worldsOpen && <WorldsModal profile={activeProfile} onClose={() => setWorldsOpen(false)} onToast={toast} onChanged={() => void loadWorlds()} />}

      {onboarding && (
        <OnboardingModal
          hasGames={state.games.length > 0}
          onClose={() => {
            try {
              window.localStorage.setItem("kiwi.onboarded.v1", "1");
            } catch {
              /* ignore */
            }
            setOnboarding(false);
          }}
          onScan={() => {
            setOnboarding(false);
            void startScan(true, true);
          }}
          onProfile={() => {
            setOnboarding(false);
            if (state.games.length > 0) promptCreateProfile();
            else setPage("profiles");
          }}
          onGuide={() => {
            setOnboarding(false);
            setPage("guides");
          }}
          onDiscover={() => {
            setOnboarding(false);
            setPage("discover");
          }}
        />
      )}

      {scan.open && (
        <ScanModal
          scan={scan}
          onClose={() => {
            scanHidden.current = true;
            setScan((prev) => ({ ...prev, open: false }));
          }}
          onRetry={() => void startScan(true, true)}
          onApply={async (add, ignore, duplicates) => {
            try {
              const s = await call<AppState>("applyScan", { add, ignore, duplicates });
              setState(s);
              setScan((prev) => ({ ...prev, open: false, result: null }));
              if (add.length > 0) toast("success", `${add.length} jeu(x) ajouté(s)`, "Le jeu ajouté est sélectionné.");
              else if (ignore.length > 0) toast("info", `${ignore.length} jeu(x) ignoré(s)`, "Ils ne seront plus proposés.");
            } catch (e: any) {
              toast("error", "Ajout impossible", e?.message);
            }
          }}
        />
      )}

      {gameEdit && (
        <GameEditModal
          existing={gameEdit.game}
          prefill={gameEdit.prefill}
          focusNexus={gameEdit.focusNexus}
          onClose={() => setGameEdit(null)}
          onToast={toast}
          onSaved={(s, name, isNew) => {
            setState(s);
            setGameEdit(null);
            setSourceIdCmd("");
            toast("success", isNew ? "Jeu ajouté" : "Jeu mis à jour", `« ${name} » ${isNew ? "est prêt." : "a été enregistré."}`);
          }}
        />
      )}

      {prompt && (
        <PromptModal
          title={prompt.title}
          label={prompt.label}
          initial={prompt.initial}
          hint={prompt.hint}
          confirmLabel={prompt.confirmLabel}
          onCancel={() => setPrompt(null)}
          onSubmit={prompt.onSubmit}
        />
      )}

      {confirm && (
        <ConfirmModal
          title={confirm.title}
          message={confirm.message}
          confirmLabel={confirm.confirmLabel}
          danger={confirm.danger}
          cancelLabel={confirm.cancelLabel}
          busy={confirmBusy}
          onCancel={() => !confirmBusy && setConfirm(null)}
          onConfirm={() => void runConfirm()}
        />
      )}

      {showAppNotes && state?.releaseNotes && (
        <Modal
          title={`Nouveautés de KiwiHub ${state.version}`}
          width={680}
          onClose={() => void closeAppNotes()}
          icon={<img src={banane.stickerIdee} alt="" draggable={false} data-asset="notes-idee" className="w-9 h-9 object-contain shrink-0 select-none" />}
          footer={
            <button type="button" className="btn btn-primary" data-action="close-app-notes" onClick={() => void closeAppNotes()}>
              Fermer
            </button>
          }
        >
          <div data-app-notes className="text-[12.5px] leading-relaxed max-h-[60vh] overflow-y-auto pr-1">
            <Markdown markdown={state.releaseNotes} />
          </div>
        </Modal>
      )}

      {showUpdateNotes && appUpdate && (
        <Modal
          title={`Nouveautés de KiwiHub ${appUpdate.latestVersion ?? ""}`}
          width={680}
          onClose={() => setShowUpdateNotes(false)}
          icon={<img src={banane.stickerIdee} alt="" draggable={false} data-asset="update-notes-idee" className="w-9 h-9 object-contain shrink-0 select-none" />}
          footer={
            <button type="button" className="btn btn-primary" onClick={() => setShowUpdateNotes(false)}>
              Fermer
            </button>
          }
        >
          <div data-update-notes className="text-[12.5px] leading-relaxed max-h-[60vh] overflow-y-auto pr-1">
            <Markdown markdown={appUpdate.notes || "Aucune note de version fournie."} />
          </div>
        </Modal>
      )}

      {showInstallUpdate && appUpdate && (
        <Modal
          title={`Installer KiwiHub ${appUpdate.latestVersion ?? ""}`}
          width={520}
          onClose={() => !updateBusy && setShowInstallUpdate(false)}
          footer={
            <>
              <button type="button" className="btn btn-ghost" disabled={updateBusy} onClick={() => setShowInstallUpdate(false)}>
                Plus tard
              </button>
              <button type="button" className="btn btn-primary" data-action="confirm-install-update" disabled={updateBusy} onClick={() => void installAppUpdate()}>
                {updateBusy ? "Installation…" : "Installer et redémarrer"}
              </button>
            </>
          }
        >
          <div data-install-update className="text-[12.5px] leading-relaxed space-y-2">
            <p>
              Le fichier <span className="font-mono">KiwiHub.exe</span> a été téléchargé et son empreinte SHA256 vérifiée.
            </p>
            <p className="text-muted">
              KiwiHub va se fermer, remplacer son exécutable (l'ancienne version est conservée dans <span className="font-mono">KiwiHub.exe.old</span>) puis redémarrer. Tes profils, tes mods et tes réglages ne sont pas modifiés.
            </p>
          </div>
        </Modal>
      )}

      {nxmInstaller && (
        <Modal
          title="Installeur détecté"
          width={600}
          onClose={() => setNxmInstaller(null)}
          footer={
            <>
              <button type="button" className="btn btn-ghost" data-action="close-installer-modal" onClick={() => setNxmInstaller(null)}>
                Fermer
              </button>
              <button type="button" className="btn btn-ghost" data-action="open-mod-downloads" onClick={() => void openModDownloads()}>
                Ouvrir le dossier
              </button>
              <button type="button" className="btn btn-primary" data-action="run-installer" onClick={() => void launchInstaller()}>
                Lancer l'installeur
              </button>
            </>
          }
        >
          <div data-installer-detected className="text-[12.5px] leading-relaxed space-y-3">
            <div className="rounded-[12px] border border-warn/30 bg-warn/10 px-3.5 py-3 text-warn flex items-start gap-2.5">
              <span className="shrink-0 mt-0.5">!</span>
              <div>
                <div className="font-semibold">Aucun lancement automatique.</div>
                <div className="text-[11.5px] mt-0.5">{nxmInstaller.message}</div>
              </div>
            </div>
            <div className="rounded-[12px] border border-line bg-white/[0.02] p-3.5 space-y-1.5">
              <div className="flex items-center justify-between gap-3">
                <span className="text-faint text-[11px]">Fichier</span>
                <span className="font-mono text-[11.5px] break-all text-right" data-testid="installer-file-name">{nxmInstaller.fileName}</span>
              </div>
              <div className="flex items-center justify-between gap-3">
                <span className="text-faint text-[11px]">Taille</span>
                <span className="font-mono text-[11.5px]" data-testid="installer-size">{fmtSize(nxmInstaller.sizeBytes)}</span>
              </div>
              <div className="pt-1">
                <div className="text-faint text-[11px] mb-1">SHA256</div>
                <div className="font-mono text-[11px] break-all text-ink-soft" data-testid="installer-sha256">{nxmInstaller.sha256}</div>
              </div>
            </div>
            <p className="text-muted">
              Le fichier est conservé dans le dossier de téléchargements de KiwiHub. Tu peux l'ouvrir dans l'Explorateur ou le lancer
              explicitement ; une confirmation KiwiHub est redemandée à chaque lancement. Les mods installés dans ton profil ne sont pas modifiés.
            </p>
          </div>
        </Modal>
      )}

      {paletteOpen && !gameEdit && !prompt && !confirm && !scan.open && <CommandPalette items={paletteItems} onClose={() => setPaletteOpen(false)} onRun={runPalette} />}
    </div>
  );
}

function LaunchBar({
  game,
  profile,
  mods,
  updates,
  worlds,
  onLaunch,
  onLaunchWorld,
  onCommand,
  onWorlds
}: {
  game: GameInfo;
  profile: string | null;
  mods: number;
  updates: number;
  worlds: McWorld[];
  onLaunch: (vanilla: boolean) => void;
  onLaunchWorld: (folder: string) => void;
  onCommand: (vanilla: boolean) => void;
  onWorlds: () => void;
}) {
  return (
    <div className="card px-4 py-3.5 mb-4 flex items-center gap-4">
      <GameTile name={game.name} size={44} />
      <div className="min-w-0 flex-1">
        <div className="flex items-center gap-2 flex-wrap">
          <span className="text-[15px] font-extrabold tracking-tight truncate">{game.name}</span>
          <span className="badge bg-white/[0.05] text-ink-soft border border-line">{game.loaderName}</span>
          {!game.exeExists && !game.isMinecraft && (
            <span className="badge bg-danger/12 text-danger border border-danger/25">
              <AlertTriangle size={11} /> Exécutable introuvable
            </span>
          )}
          {game.antiCheat && (
            <span className="badge bg-warn/12 text-warn border border-warn/25">
              <ShieldAlert size={11} /> Anti-triche : {game.antiCheat}
            </span>
          )}
          {updates > 0 && (
            <span className="badge bg-warn/12 text-warn border border-warn/25" data-updates-badge title="Mises à jour disponibles pour le profil actif">
              <AlertTriangle size={11} /> {updates} MAJ dispo
            </span>
          )}
        </div>
        <div className="text-[12px] text-muted mt-0.5 truncate">
          {profile
            ? `Profil « ${profile} » · ${mods} mod${mods > 1 ? "s" : ""}`
            : "Aucun profil — « Lancer moddé » en crée un (default) automatiquement."}
        </div>
      </div>
      <div className="flex items-center gap-2 shrink-0">
        {game.isMinecraft && profile && (
          <button className="btn h-10 !px-2.5" onClick={onWorlds} title="Mondes & sauvegardes du profil (archives zip, restauration)">
            <Archive size={15} />
          </button>
        )}
        {game.isMinecraft && worlds.length > 0 && (
          <Menu
            width={280}
            trigger={() => (
              <span className="btn h-10 px-3 gap-1.5" title="Reprendre directement une sauvegarde du profil (Minecraft 1.20+)">
                <Save size={14} /> Reprendre
                <ChevronDown size={13} className="text-faint" />
              </span>
            )}
          >
            {(close) => (
              <>
                <div className="px-2.5 pt-1 pb-1.5 text-[10.5px] font-bold uppercase tracking-[0.08em] text-faint">Reprendre une sauvegarde</div>
                {worlds.map((w) => (
                  <MenuItem
                    key={w.folder}
                    icon={<Save size={14} />}
                    title={w.name}
                    detail={`Modifié le ${new Date(w.modifiedUtc).toLocaleDateString("fr-FR")}`}
                    onClick={() => {
                      close();
                      onLaunchWorld(w.folder);
                    }}
                  />
                ))}
                <div className="px-2.5 pt-2 pb-1 text-[11px] text-faint">Lance le jeu directement dans ce monde (version 1.20 ou plus).</div>
              </>
            )}
          </Menu>
        )}
        <button className="btn btn-primary h-10 px-4" onClick={() => onLaunch(false)}>
          <Play size={15} /> Lancer moddé
        </button>
        <button className="btn h-10" onClick={() => onLaunch(true)}>
          Lancer sans mods
        </button>
        <button className="btn btn-icon h-10 w-10" title="Voir la commande" onClick={() => onCommand(false)}>
          <Terminal size={15} />
        </button>
      </div>
    </div>
  );
}

function OnboardingModal({
  hasGames,
  onClose,
  onScan,
  onProfile,
  onGuide,
  onDiscover
}: {
  hasGames: boolean;
  onClose: () => void;
  onScan: () => void;
  onProfile: () => void;
  onGuide: () => void;
  onDiscover: () => void;
}) {
  const steps: { n: number; title: string; text: string }[] = [
    { n: 1, title: "Ajoute tes jeux", text: "KiwiHub détecte les jeux moddables (Unity + Thunderstore, Minecraft) ou tu peux les ajouter depuis le Catalogue de jeux." },
    { n: 2, title: "Choisis un profil", text: "Un profil est un dossier isolé pour une partie : mods, configurations et loader. Tu peux en créer plusieurs par jeu." },
    { n: 3, title: "Installe et lance", text: "Dans Découvrir, installe des mods (dépendances et loader automatiques), vérifie avec Diagnostic puis clique sur « Lancer moddé »." }
  ];
  return (
    <Modal
      title="Bienvenue dans KiwiHub"
      subtitle="Trois étapes pour bien démarrer — ce guide reste disponible à tout moment via le bouton ? en haut à droite."
      width={620}
      onClose={onClose}
      icon={
        <div className="w-10 h-10 rounded-[12px] bg-kiwi/10 border border-kiwi/20 flex items-center justify-center shrink-0 overflow-hidden">
          <PoseImg pose={1} className="w-9 h-9 object-contain" />
        </div>
      }
      footer={
        <>
          <button className="btn btn-ghost" onClick={onClose}>
            Passer
          </button>
          <button className="btn" onClick={onGuide}>
            <BookOpen size={15} /> Ouvrir le guide
          </button>
          <button className="btn btn-primary" onClick={onScan}>
            <ScanSearch size={15} /> Rechercher mes jeux
          </button>
        </>
      }
    >
      <div className="flex flex-col gap-2.5">
        <img src={banane.banniere} alt="" draggable={false} data-asset="onboarding-banner" className="w-full h-auto max-h-[104px] object-contain rounded-[10px] border border-line/70 select-none" />
        {steps.map((s) => (
          <div key={s.n} className="rounded-[12px] border border-line bg-white/[0.02] px-3.5 py-3 flex items-start gap-3">
            <span className="w-[24px] h-[24px] rounded-full bg-kiwi/12 border border-kiwi/25 text-kiwi text-[12px] font-extrabold flex items-center justify-center shrink-0 mt-[1px]">{s.n}</span>
            <div className="min-w-0 flex-1">
              <div className="text-[13px] font-bold">{s.title}</div>
              <div className="text-[12px] text-muted leading-relaxed mt-0.5">{s.text}</div>
            </div>
          </div>
        ))}
        <div className="flex flex-wrap gap-2 pt-1">
          <button className="btn btn-sm" onClick={onProfile}>
            <UserRound size={13} /> {hasGames ? "Créer un profil" : "Voir les profils"}
          </button>
          <button className="btn btn-sm" onClick={onDiscover}>
            <Compass size={13} /> Aller à Découvrir
          </button>
          <button className="btn btn-sm btn-ghost" onClick={onClose}>
            Ne plus afficher au démarrage
          </button>
        </div>
      </div>
    </Modal>
  );
}

function CatalogHint({ game, onOpenSettings, onOpenNexusEdit }: { game: GameInfo; onOpenSettings: () => void; onOpenNexusEdit: () => void }) {
  const noCatalog = game.sources.length === 0;
  const nexusLinked = !!game.nexusGameDomain.trim() || game.sources.some((s) => s.id === "nexus");
  if (!noCatalog && nexusLinked) return null;
  return (
    <div className="mb-4 flex flex-col gap-2">
      {noCatalog && (
        <div className="rounded-[13px] border border-warn/25 bg-warn/[0.06] px-4 py-3 flex items-center gap-3">
          <Sparkles size={16} className="text-warn shrink-0" />
          <div className="text-[12.5px] text-ink-soft flex-1">
            Aucun catalogue associé à <span className="font-semibold">{game.name}</span> : ajoute la communauté Thunderstore du jeu pour voir ses mods ici.
          </div>
          <button className="btn btn-sm" onClick={onOpenSettings}>
            Réglages du jeu
          </button>
        </div>
      )}
      {!nexusLinked && (
        <div className="rounded-[12px] border border-line bg-white/[0.02] px-4 py-2.5 flex items-center gap-3" data-hint="nexus-link">
          <div className="text-[12px] text-muted flex-1">
            Nexus n'est pas disponible pour ce jeu. Ajoute son domaine Nexus pour voir aussi ses mods ici.
          </div>
          <button className="btn btn-sm" onClick={onOpenNexusEdit}>
            Relier à Nexus
          </button>
        </div>
      )}
    </div>
  );
}
