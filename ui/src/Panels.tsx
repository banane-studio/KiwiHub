import { useCallback, useEffect, useMemo, useState } from "react";
import {
  AlertTriangle,
  ArchiveRestore,
  ArrowUpCircle,
  Bug,
  Check,
  Coffee,
  Copy,
  Cpu,
  Download,
  ExternalLink,
  Eye,
  EyeOff,
  FileArchive,
  FolderOpen,
  FolderPlus,
  Gamepad2,
  Globe,
  HardDrive,
  Info,
  KeyRound,
  Layers,
  Lock,
  LockOpen,
  History,
  Package,
  Pencil,
  Plus,
  Puzzle,
  RefreshCw,
  Rocket,
  RotateCcw,
  Save,
  Search,
  Settings2,
  Share2,
  ShieldAlert,
  Stethoscope,
  ToggleLeft,
  Trash2,
  Upload,
  UploadCloud,
  Wrench,
  X
} from "lucide-react";
import { call, on } from "./bridge";
import { ConfirmModal } from "./Dialogs";
import { LocalFilesManager } from "./LocalFilesManager";
import { ConfigEditorModal, CrashModal, ExternalProfilesModal, LoaderModal, MigrationModal, ProfileCompareModal, ShareProfileModal } from "./ToolModals";
import type { AdoptResult, AppState, CollectionInfo, DoctorFixResult, DoctorPayload, GameCatalogDto, GameCatalogItem, GameFields, GameInfo, InstallResult, InstalledItem, InstalledPayload, JavaListDto, JavaMajorInfo, JavaProgress, LooseModsPayload, MinecraftVersionsDto, ModuleInfo, NexusStatus, PackImportResult, PacksList, SettingsInfo, StatsInfo, TrashList, TrashModHistoryItem, TrashRestoreResult, UnityLoaderAction, UnityLoaderStatus, UnityLoaderVersions, UpdatesPayload, WebPrefs } from "./types";
import { EmptyState, Modal, ModIcon, SourceBadge, Spinner, Toggle, cn, Fold, fmtDate, fmtSize, modKey } from "./lib";
import { banane } from "./banane";
import { PriceSettingsCard } from "./PricePanel";

const JVM_PRESETS: { id: string; label: string; args: string; minJava?: number }[] = [
  { id: "default", label: "Par défaut (aucun argument en plus)", args: "" },
  { id: "g1gc", label: "G1GC — réglage simple", args: "-XX:+UseG1GC -XX:MaxGCPauseMillis=50" },
  { id: "aikar", label: "Aikar's flags — G1GC optimisé", args: "-XX:+UseG1GC -XX:+ParallelRefProcEnabled -XX:MaxGCPauseMillis=200 -XX:+UnlockExperimentalVMOptions -XX:+DisableExplicitGC -XX:+AlwaysPreTouch -XX:G1NewSizePercent=30 -XX:G1MaxNewSizePercent=40 -XX:G1HeapRegionSize=8M -XX:G1ReservePercent=20 -XX:G1HeapWastePercent=5 -XX:G1MixedGCCountTarget=4 -XX:G1MixedGCLiveThresholdPercent=90 -XX:G1RSetUpdatingPauseTimePercent=5 -XX:G1SATBBufferEnqueueingThresholdPercent=30 -XX:SurvivorRatio=32 -XX:+PerfDisableSharedMem -XX:MaxTenuringThreshold=1" },
  { id: "zgc", label: "ZGC générationnel (Java 21+)", args: "-XX:+UseZGC -XX:+ZGenerational", minJava: 21 }
];

function javaPathValid(path: string, list: { path: string }[]): boolean {
  return path.length > 0 && list.some((j) => j.path.toLowerCase() === path.toLowerCase());
}

// ---------------------------------------------------------------------------
// Java : runtimes Mojang 8 / 16 / 17 / 21 / 25
// ---------------------------------------------------------------------------

export function JavaPage({ onToast }: { onToast: (kind: "success" | "error" | "info", title: string, message?: string) => void }) {
  const [data, setData] = useState<JavaListDto | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<number | null>(null);
  const [prog, setProg] = useState<JavaProgress | null>(null);
  const [confirmUninstall, setConfirmUninstall] = useState<JavaMajorInfo | null>(null);

  const load = useCallback(async () => {
    try {
      setData(await call<JavaListDto>("javaList"));
      setError(null);
    } catch (e: any) {
      setError(e?.message ?? "Erreur");
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  useEffect(
    () =>
      on("javaProgress", (p: JavaProgress) => {
        if (p.major) setProg(p);
      }),
    []
  );

  const install = async (major: number) => {
    if (busy != null) return;
    setBusy(major);
    setProg({ active: true, major, component: "", step: "Préparation…", percent: 0, done: false });
    try {
      const r = await call<JavaListDto>("javaInstall", { major });
      setData(r);
      onToast("success", `Java ${major} installé`, "Runtime officiel Mojang prêt pour Minecraft.");
    } catch (e: any) {
      const msg = e?.message ?? "Erreur";
      onToast(msg.includes("annulée") ? "info" : "error", `Installation de Java ${major}`, msg);
      await load();
    } finally {
      setBusy(null);
      setProg(null);
    }
  };

  const installAll = async () => {
    if (!data || busy != null) return;
    for (const m of data.majors.filter((x) => x.required && !x.available)) await install(m.major);
  };

  const cancel = () => {
    void call("javaCancel").catch(() => {});
  };

  const doUninstall = async (m: JavaMajorInfo) => {
    try {
      const r = await call<JavaListDto>("javaUninstall", { major: m.major });
      setData(r);
      onToast("success", `Java ${m.major} désinstallé`);
    } catch (e: any) {
      onToast("error", "Désinstallation impossible", e?.message);
    } finally {
      setConfirmUninstall(null);
    }
  };

  const openFolder = (major: number) => {
    void call("javaOpenFolder", { major }).catch((e: any) => onToast("error", "Dossier introuvable", e?.message));
  };

  if (error && !data) {
    return (
      <div className="card">
        <EmptyState pose={6} title="Runtimes Java indisponibles" text={error} />
      </div>
    );
  }
  if (!data) {
    return (
      <div className="card p-5 flex items-center gap-2 text-[12.5px] text-muted">
        <Spinner size={14} /> Analyse des runtimes Java…
      </div>
    );
  }

  const required = data.majors.filter((m) => m.required);
  const missing = required.filter((m) => !m.available);
  const okCount = required.length - missing.length;

  return (
    <div className="flex flex-col gap-4">
      <div className="card px-4 py-3.5 flex items-center gap-3 flex-wrap">
        <div className="w-9 h-9 rounded-[11px] bg-kiwi/10 border border-kiwi/20 text-kiwi flex items-center justify-center shrink-0">
          <Coffee size={17} />
        </div>
        <div className="min-w-0 flex-1">
          <div className="text-[13px] font-semibold">Runtimes Java officiels pour Minecraft</div>
          <div className="text-[12px] text-muted mt-0.5 leading-relaxed">
            KiwiHub détecte le Java requis par chaque version (8, 16, 17, 21, 25) et installe en un clic le runtime officiel Mojang correspondant dans{" "}
            <span className="font-mono text-[11px] text-ink-soft">.minecraft\runtime</span> (SHA-1 vérifié, partagé avec le launcher officiel).
          </div>
        </div>
        <div className="flex items-center gap-2 shrink-0">
          <span className={cn("badge border h-7 px-2.5", missing.length === 0 ? "bg-kiwi/10 text-kiwi border-kiwi/20" : "bg-warn/10 text-warn border-warn/25")}>
            {missing.length === 0 ? <Check size={12} /> : <AlertTriangle size={12} />}
            {okCount}/{required.length} Java requis installés
          </span>
          {missing.length > 0 && (
            <button className="btn btn-primary h-8" onClick={() => void installAll()} disabled={busy != null}>
              {busy != null ? <Spinner size={13} /> : <Download size={14} />}
              Installer les manquants ({missing.length})
            </button>
          )}
        </div>
      </div>

      <div className="card overflow-hidden">
        <div className="px-4 pt-3.5 pb-3 flex items-center justify-between gap-3 border-b border-line flex-wrap">
          <div className="text-[13px] font-bold tracking-tight">Versions de Java</div>
          <span className="text-[11.5px] text-faint truncate">
            {data.mcVersions} version(s) Minecraft dans <span className="font-mono">{data.mcDir}</span>
            {data.systemRamMb > 0 ? ` · RAM système : ${Math.round(data.systemRamMb / 1024)} Go` : ""}
          </span>
        </div>
        <div className="p-2.5 flex flex-col gap-1.5">
          {data.majors.map((m) => {
            const isBusy = busy === m.major;
            const showProg = isBusy && prog && prog.major === m.major;
            return (
              <div key={m.major} className="rounded-[12px] px-3 py-2.5 hover:bg-white/[0.02]">
                <div className="flex items-center gap-3">
                  <span className={cn("w-10 h-10 rounded-[12px] border flex items-center justify-center text-[13px] font-extrabold shrink-0 tabular-nums", m.available ? "bg-kiwi/10 border-kiwi/25 text-kiwi" : m.required ? "bg-warn/10 border-warn/25 text-warn" : "bg-white/[0.03] border-line text-faint")}>
                    {m.major}
                  </span>
                  <div className="min-w-0 flex-1">
                    <div className="flex items-center gap-2 flex-wrap">
                      <span className="text-[13px] font-bold">Java {m.major}</span>
                      {m.component && <span className="text-[11px] font-mono text-faint">{m.component}</span>}
                      {m.available ? (
                        m.managed ? (
                          <span className="badge bg-kiwi/10 text-kiwi border border-kiwi/20 h-[20px] px-2">Installé par KiwiHub</span>
                        ) : (
                          <span className="badge bg-white/[0.05] text-muted border border-line h-[20px] px-2">Installé ({m.runtime?.source})</span>
                        )
                      ) : (
                        <span className="badge bg-warn/10 text-warn border border-warn/25 h-[20px] px-2">Manquant</span>
                      )}
                    </div>
                    <div className="text-[11.5px] text-muted mt-1 flex items-center gap-1.5 flex-wrap">
                      {m.required ? (
                        <>
                          <span>Requis par {m.versions.length} version{m.versions.length > 1 ? "s" : ""} :</span>
                          {m.versions.slice(0, 8).map((v) => (
                            <span key={v} className="badge bg-white/[0.04] text-ink-soft border border-line h-[19px] px-1.5 text-[10.5px] normal-case font-medium">
                              {v}
                            </span>
                          ))}
                          {m.versions.length > 8 && <span className="text-faint">+{m.versions.length - 8}</span>}
                        </>
                      ) : (
                        <span>Aucune de tes versions installées n'utilise Java {m.major}.</span>
                      )}
                    </div>
                    {m.available && m.runtime && (
                      <div className="text-[11px] text-faint mt-1 truncate" title={m.runtime.path}>
                        Java {m.runtime.version || "?"} · <span className="font-mono">{m.runtime.path}</span>
                      </div>
                    )}
                  </div>
                  <div className="flex items-center gap-1.5 shrink-0">
                    {m.available ? (
                      <>
                        <button className="btn btn-icon btn-sm" title="Ouvrir le dossier du runtime" onClick={() => openFolder(m.major)}>
                          <FolderOpen size={14} />
                        </button>
                        {m.managed && (
                          <button className="btn btn-ghost btn-sm hover:!text-danger" title="Désinstaller (installé par KiwiHub)" onClick={() => setConfirmUninstall(m)}>
                            <Trash2 size={14} />
                          </button>
                        )}
                      </>
                    ) : (
                      <button className="btn btn-primary btn-sm" onClick={() => void install(m.major)} disabled={busy != null}>
                        {isBusy ? <Spinner size={13} /> : <Download size={13} />}
                        Installer (Mojang)
                      </button>
                    )}
                  </div>
                </div>
                {showProg && (
                  <div className="mt-2.5 pl-[52px]">
                    <div className="h-1.5 rounded-full bg-white/[0.07] overflow-hidden">
                      <div className="h-full rounded-full bg-gradient-to-r from-[#86e05d] to-[#c9f7a3] transition-all duration-200" style={{ width: `${Math.max(4, Math.min(100, prog!.percent))}%` }} />
                    </div>
                    <div className="flex items-center justify-between gap-2 mt-1.5 text-[11px] text-muted">
                      <span className="truncate">{prog!.step}</span>
                      <span className="flex items-center gap-2 shrink-0">
                        <span className="font-semibold text-kiwi tabular-nums">{Math.round(prog!.percent)} %</span>
                        <button className="underline hover:text-ink" onClick={cancel}>
                          Annuler
                        </button>
                      </span>
                    </div>
                  </div>
                )}
              </div>
            );
          })}
        </div>
      </div>

      <div className="card overflow-hidden">
        <div className="px-4 pt-3.5 pb-3 flex items-center justify-between gap-3 border-b border-line">
          <div className="text-[13px] font-bold tracking-tight flex items-center gap-2">
            <HardDrive size={14} className="text-faint" /> Runtimes Java détectés sur ce PC
          </div>
          <span className="text-[11.5px] text-faint">
            {data.runtimes.length} runtime{data.runtimes.length > 1 ? "s" : ""} · {data.runtimes.filter((r) => r.managed).length} géré{data.runtimes.filter((r) => r.managed).length > 1 ? "s" : ""} par KiwiHub
          </span>
        </div>
        {data.runtimes.length === 0 ? (
          <div className="px-5 py-8 text-center text-[12.5px] text-muted">Aucun runtime Java détecté.</div>
        ) : (
          <div className="p-2.5 flex flex-col gap-1">
            {data.runtimes.map((r, i) => (
              <div key={r.path + i} className="flex items-center gap-3 rounded-[11px] px-2.5 py-2 hover:bg-white/[0.03]">
                <span className="badge bg-white/[0.05] text-ink-soft border border-line h-6 px-2 tabular-nums shrink-0">Java {r.major}</span>
                <div className="min-w-0 flex-1">
                  <div className="text-[12px] font-semibold truncate">
                    {r.version || "version inconnue"} <span className="text-faint font-normal">· {r.source}</span>
                    {r.managed && <span className="text-kiwi font-semibold"> · géré par KiwiHub</span>}
                    {r.component && <span className="text-faint font-mono text-[11px]"> · {r.component}</span>}
                  </div>
                  <div className="text-[11px] text-faint font-mono truncate" title={r.path}>
                    {r.path}
                  </div>
                </div>
              </div>
            ))}
          </div>
        )}
      </div>

      {confirmUninstall && (
        <ConfirmModal
          title={`Désinstaller Java ${confirmUninstall.major} ?`}
          message={`Le runtime ${confirmUninstall.component} (${confirmUninstall.runtime?.version || "Mojang"}) installé par KiwiHub dans .minecraft\\runtime sera supprimé.\n\nLes versions de Minecraft qui en ont besoin ne pourront plus être lancées tant que Java ${confirmUninstall.major} n'est pas réinstallé.`}
          confirmLabel="Désinstaller"
          danger
          onCancel={() => setConfirmUninstall(null)}
          onConfirm={() => void doUninstall(confirmUninstall)}
        />
      )}
    </div>
  );
}

// ---------------------------------------------------------------------------
// Mods installes
// ---------------------------------------------------------------------------

export function InstalledPage(props: {
  game: GameInfo;
  profile: string | null;
  installed: InstalledPayload | null;
  loading: boolean;
  updates: UpdatesPayload | null;
  updatesChecking: boolean;
  updating: boolean;
  onSetEnabled: (mods: InstalledItem[], enabled: boolean) => void;
  onSetPinned: (mods: InstalledItem[], pinned: boolean) => void;
  onUninstall: (mods: InstalledItem[]) => void;
  onCheckUpdates: () => void;
  onUpdateAll: () => void;
  onRefresh: () => void;
  onGoDiscover: () => void;
  onOpenFolder: () => void;
  onCreateProfile: () => void;
  onToast: (kind: "success" | "error" | "info", title: string, message?: string) => void;
  onChanged: () => void;
}) {
  const { game, profile, installed, loading, updates, updatesChecking, updating } = props;
  const [q, setQ] = useState("");
  const [checked, setChecked] = useState<Set<string>>(new Set());
  const [doctorOpen, setDoctorOpen] = useState(false);
  const [crashOpen, setCrashOpen] = useState(false);
  const [configOpen, setConfigOpen] = useState(false);
  const [loaderStatus, setLoaderStatus] = useState<UnityLoaderStatus | null>(null);
  const [loaderVersions, setLoaderVersions] = useState<UnityLoaderVersions | null>(null);
  const [loaderBusy, setLoaderBusy] = useState<string | null>(null);
  const [confirmLoader, setConfirmLoader] = useState<{ action: "repair" | "update" | "install"; version: string; title: string; message: string } | null>(null);
  const mods = installed?.mods ?? [];
  const keyOf = (m: InstalledItem) => modKey(m.source, m.projectId);
  const [history, setHistory] = useState<TrashModHistoryItem[]>([]);
  const [rollbackBusy, setRollbackBusy] = useState<string | null>(null);
  const loadHistory = useCallback(async () => {
    try {
      setHistory(await call<TrashModHistoryItem[]>("trashModHistory"));
    } catch {
      setHistory([]);
    }
  }, []);
  useEffect(() => {
    void loadHistory();
  }, [loadHistory, game.key, profile, installed]);
  const historyMap = useMemo(() => {
    const map = new Map<string, TrashModHistoryItem>();
    for (const h of history) {
      const k = modKey(h.source, h.projectId);
      if (!map.has(k)) map.set(k, h);
    }
    return map;
  }, [history]);
  const rollback = async (h: TrashModHistoryItem) => {
    if (rollbackBusy) return;
    setRollbackBusy(h.id);
    try {
      const r = await call<TrashRestoreResult>("trashRestore", { id: h.id });
      props.onToast("success", "Version precedente restauree", r?.message || `${h.name} ${h.version}`);
      await loadHistory();
      props.onChanged();
    } catch (e: any) {
      props.onToast("error", "Retour impossible", e?.message ?? "Erreur");
    } finally {
      setRollbackBusy(null);
    }
  };
  const updateMap = useMemo(() => new Map((updates?.updates ?? []).map((u) => [modKey(u.source, u.projectId), u.latestVersion])), [updates]);
  const filtered = useMemo(() => {
    const t = Fold(q).trim();
    return t ? mods.filter((m) => Fold(`${m.name} ${m.projectId} ${m.sourceName}`).includes(t)) : mods;
  }, [mods, q]);

  useEffect(() => {
    setChecked(new Set());
  }, [game.key, profile]);

  const loadLoader = useCallback(
    async (withVersions = true) => {
      if (game.isMinecraft || !profile) {
        setLoaderStatus(null);
        setLoaderVersions(null);
        return;
      }
      try {
        setLoaderStatus(await call<UnityLoaderStatus>("unityLoaderStatus"));
        if (withVersions) {
          try {
            setLoaderVersions(await call<UnityLoaderVersions>("unityLoaderVersions"));
          } catch {
            setLoaderVersions(null);
          }
        }
      } catch {
        setLoaderStatus(null);
        setLoaderVersions(null);
      }
    },
    [game.key, game.isMinecraft, profile]
  );
  useEffect(() => {
    void loadLoader();
  }, [loadLoader]);

  const runLoaderAction = async () => {
    if (!confirmLoader || loaderBusy) return;
    const c = confirmLoader;
    setConfirmLoader(null);
    setLoaderBusy(c.action);
    try {
      const r = await call<UnityLoaderAction>("unityLoaderInstall", { action: c.action, version: c.version });
      setLoaderStatus(r.status);
      try {
        setLoaderVersions(await call<UnityLoaderVersions>("unityLoaderVersions"));
      } catch {
        setLoaderVersions(null);
      }
      props.onChanged();
      props.onToast(r.errors.length > 0 ? "info" : "success", c.action === "update" ? "Loader mis à jour" : "Loader installé", r.message + (r.errors.length ? "\n" + r.errors.slice(0, 2).join("\n") : ""));
    } catch (e: any) {
      props.onToast("error", "Opération impossible", e?.message);
      void loadLoader();
    } finally {
      setLoaderBusy(null);
    }
  };

  const checkedMods = mods.filter((m) => checked.has(keyOf(m)));
  const activeCount = mods.filter((m) => m.enabled).length;
  const updCount = updates?.updates.length ?? 0;

  if (!profile) {
    return (
      <div className="card">
        <EmptyState pose={3} title="Aucun profil" text={`Crée un profil pour « ${game.name} » afin d'installer et d'organiser tes mods.`}>
          <button className="btn btn-primary" onClick={props.onCreateProfile}>
            <Plus size={15} /> Créer un profil
          </button>
          <button className="btn" onClick={props.onGoDiscover}>
            Découvrir des mods
          </button>
        </EmptyState>
      </div>
    );
  }

  if (loading && !installed) {
    return (
      <div className="flex flex-col gap-3">
        {Array.from({ length: 5 }).map((_, i) => (
          <div key={i} className="row-item h-[62px] flex items-center gap-3 px-4">
            <div className="skeleton w-[18px] h-[18px]" />
            <div className="skeleton w-10 h-10 rounded-[11px]" />
            <div className="skeleton h-3.5 w-48" />
          </div>
        ))}
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-4">
      <div className="flex items-center gap-2.5">
        <div className="relative flex-1">
          <Search size={15} className="absolute left-3 top-1/2 -translate-y-1/2 text-faint pointer-events-none" />
          <input value={q} onChange={(e) => setQ(e.target.value)} placeholder="Rechercher dans les mods installés…" className="input pl-9 pr-9" spellCheck={false} />
          {q.length > 0 && (
            <button className="absolute right-2.5 top-1/2 -translate-y-1/2 text-faint hover:text-ink" onClick={() => setQ("")} title="Effacer">
              <X size={14} />
            </button>
          )}
        </div>
        <button className="btn" onClick={() => setDoctorOpen(true)} title="Diagnostic du profil : Java, loader, fichiers, dépendances (Mod Doctor)">
          <Stethoscope size={15} /> Diagnostic
        </button>
        <button className="btn" onClick={() => setCrashOpen(true)} title="Assistant de crash : analyse les journaux du profil et désigne les mods suspects">
          <Bug size={15} /> Crash
        </button>
        <button className="btn" onClick={() => setConfigOpen(true)} title="Éditer les fichiers de configuration du profil (config\, BepInEx\config…)">
          <Settings2 size={15} /> Configs
        </button>
        <button className="btn btn-icon" onClick={props.onOpenFolder} title="Ouvrir le dossier des mods du profil">
          <FolderOpen size={15} />
        </button>
        <button className="btn btn-icon" onClick={props.onRefresh} title="Rafraîchir (F5)">
          <RefreshCw size={15} />
        </button>
      </div>

      {installed?.packName && (
        <div className="flex items-center gap-2 flex-wrap text-[11.5px] text-muted" data-pack-badges>
          <span className="badge bg-kiwi/10 text-kiwi border border-kiwi/20 h-[24px] px-2.5" data-pack-name>
            <Package size={11} /> Pack : {installed.packName}
          </span>
          {installed.packVersion && (
            <span data-pack-version>
              Version du pack : <span className="text-ink-soft font-semibold">{installed.packVersion}</span>
            </span>
          )}
          {installed.launchVersion && (
            <span data-pack-launch>
              Version à lancer : <span className="text-ink-soft font-semibold">{installed.launchVersion}</span>
            </span>
          )}
        </div>
      )}

      {!game.isMinecraft && profile && loaderStatus?.applicable && (
        <div className="card px-4 py-3 flex items-center gap-3 flex-wrap">
          <div className={cn("w-9 h-9 rounded-[11px] border flex items-center justify-center shrink-0", loaderStatus.status === "ok" ? "bg-kiwi/10 border-kiwi/20 text-kiwi" : "bg-warn/10 border-warn/25 text-warn")}>
            <Wrench size={16} />
          </div>
          <div className="min-w-0 flex-1">
            <div className="flex items-center gap-2 flex-wrap">
              <span className="text-[13px] font-semibold">Loader du profil — {loaderStatus.loaderName}</span>
              {loaderStatus.status === "ok" ? (
                <span className="badge bg-kiwi/10 text-kiwi border border-kiwi/20 h-[22px] px-2" data-loader-status="ok">
                  <Check size={11} /> Complet
                </span>
              ) : (
                <span className="badge bg-warn/10 text-warn border border-warn/25 h-[22px] px-2" data-loader-status={loaderStatus.status}>
                  <AlertTriangle size={11} /> {loaderStatus.status === "missing" ? "Absent" : loaderStatus.status === "mismatch" ? "Mauvais loader" : "Incomplet"}
                </span>
              )}
              {loaderVersions?.updateAvailable && (
                <span className="badge bg-info/12 text-info border border-info/25 h-[22px] px-2" data-loader-status="update">
                  <ArrowUpCircle size={11} /> Mise à jour {loaderVersions.latestVersion} disponible
                </span>
              )}
            </div>
            <div className="text-[11.5px] text-muted mt-0.5" data-loader-variant={loaderStatus.variant || "none"}>
              {loaderStatus.variantName ? (
                <>
                  Variante détectée : <span className="text-ink-soft font-semibold">{loaderStatus.variantName}</span> ·{" "}
                </>
              ) : null}
              {loaderStatus.installedVersion ? (
                <>
                  Version installée : <span className="text-ink-soft font-semibold">{loaderStatus.installedVersion}</span> ·{" "}
                </>
              ) : null}
              {loaderStatus.message}
            </div>
          </div>
          <div className="flex items-center gap-2 shrink-0">
            <button className="btn btn-ghost btn-icon h-8 w-8" title="Vérifier à nouveau le loader (fichiers du profil et dossier du jeu)" onClick={() => void loadLoader()} disabled={loaderBusy != null}>
              <RefreshCw size={14} />
            </button>
            <button
              className="btn btn-sm"
              data-loader-action="repair"
              disabled={loaderBusy != null || !loaderStatus.canRepair}
              title="Installer / réinstaller les fichiers officiels du loader sans toucher aux mods ni aux configs"
              onClick={() =>
                setConfirmLoader({
                  action: loaderStatus.status === "missing" ? "install" : "repair",
                  version: "",
                  title: loaderStatus.status === "missing" ? `Installer ${loaderStatus.loaderName} ?` : `Réparer ${loaderStatus.loaderName} ?`,
                  message: `Les fichiers officiels du pack loader (${loaderStatus.packageId || "Thunderstore"}) seront téléchargés puis extraits dans le profil « ${profile} » et injectés dans le dossier du jeu (avec sauvegarde). Les mods et les configurations ne sont pas modifiés.`
                })
              }
            >
              {loaderBusy === "repair" || loaderBusy === "install" ? <Spinner size={13} /> : <Wrench size={13} />} {loaderStatus.status === "missing" ? "Installer" : "Réparer"}
            </button>
            {loaderVersions?.updateAvailable && loaderVersions.latestVersion && (
              <button
                className="btn btn-primary btn-sm"
                data-loader-action="update"
                disabled={loaderBusy != null}
                title="Installer la dernière version officielle du loader"
                onClick={() =>
                  setConfirmLoader({
                    action: "update",
                    version: loaderVersions.latestVersion,
                    title: `Mettre à jour ${loaderStatus.loaderName} ?`,
                    message: `Le loader passera de ${loaderStatus.installedVersion || "?"} à ${loaderVersions.latestVersion} (pack officiel ${loaderVersions.packageId}). Les mods et les configurations sont conservés ; l'ancien loader est remplacé puis réinjecté dans le dossier du jeu (avec sauvegarde).`
                  })
                }
              >
                {loaderBusy === "update" ? <Spinner size={13} /> : <ArrowUpCircle size={13} />} Mettre à jour ({loaderVersions.latestVersion})
              </button>
            )}
          </div>
        </div>
      )}

      <div className="flex items-center gap-3 min-h-[34px] flex-wrap">
        {checkedMods.length > 0 ? (
          <div className="flex items-center gap-2 anim-fade">
            <span className="text-[12.5px] font-semibold">{checkedMods.length} sélectionné{checkedMods.length > 1 ? "s" : ""}</span>
            <button className="btn btn-sm" onClick={() => props.onSetEnabled(checkedMods, true)}>
              <ToggleLeft size={14} /> Activer
            </button>
            <button className="btn btn-sm" onClick={() => props.onSetEnabled(checkedMods, false)}>
              <ToggleLeft size={14} /> Désactiver
            </button>
            <button className="btn btn-sm btn-danger" onClick={() => props.onUninstall(checkedMods)}>
              <Trash2 size={14} /> Désinstaller
            </button>
            <button className="btn btn-ghost btn-sm" onClick={() => setChecked(new Set())}>
              Annuler
            </button>
          </div>
        ) : (
          <div className="flex items-center gap-2.5 text-[12.5px] text-muted flex-wrap">
            <span>
              <span className="text-ink font-semibold">{mods.length}</span> mod{mods.length > 1 ? "s" : ""} · <span className="text-ink font-semibold">{activeCount}</span> actif{activeCount > 1 ? "s" : ""}
            </span>
            {updatesChecking ? (
              <span className="inline-flex items-center gap-1.5 text-faint">
                <Spinner size={12} /> Vérification des mises à jour…
              </span>
            ) : updates ? (
              updCount > 0 ? (
                <span className="badge bg-info/12 text-info border border-info/25">
                  <ArrowUpCircle size={11} /> {updCount} mise{updCount > 1 ? "s" : ""} à jour
                </span>
              ) : (
                <span className="badge bg-kiwi/10 text-kiwi border border-kiwi/20">
                  <Check size={11} /> À jour
                </span>
              )
            ) : null}
          </div>
        )}
        <div className="ml-auto flex items-center gap-2">
          {updCount > 0 ? (
            <button className="btn btn-primary btn-sm" onClick={props.onUpdateAll} disabled={updating}>
              {updating ? <Spinner size={13} /> : <ArrowUpCircle size={14} />}
              Tout mettre à jour ({updCount})
            </button>
          ) : (
            <button className="btn btn-sm" onClick={props.onCheckUpdates} disabled={updatesChecking || mods.length === 0}>
              {updatesChecking ? <Spinner size={13} /> : <RefreshCw size={13} />}
              Vérifier les mises à jour
            </button>
          )}
        </div>
      </div>

      {mods.length === 0 ? (
        <div className="card">
          <EmptyState pose={8} title="Profil vide" text={`Aucun mod installé dans « ${profile} ». Parcours le catalogue pour trouver des mods pour ${game.name}, ou importe un mod local.`}>
            <button className="btn btn-primary" onClick={props.onGoDiscover}>
              <Download size={15} /> Découvrir des mods
            </button>
          </EmptyState>
        </div>
      ) : filtered.length === 0 ? (
        <div className="card">
          <EmptyState pose={7} title="Aucun résultat" text="Aucun mod installé ne correspond à cette recherche." />
        </div>
      ) : (
        <div className="flex flex-col gap-2">
          {filtered.map((m) => {
            const k = keyOf(m);
            const latest = updateMap.get(k);
            const isChecked = checked.has(k);
            return (
              <div key={k} className={cn("row-item flex items-center gap-3 px-3.5 py-2.5", isChecked && "border-kiwi/35 bg-kiwi/[0.04]", !m.enabled && "opacity-70")}>
                <button
                  className="flex items-center justify-center"
                  onClick={() => {
                    setChecked((prev) => {
                      const n = new Set(prev);
                      if (n.has(k)) n.delete(k);
                      else n.add(k);
                      return n;
                    });
                  }}
                  aria-label="Sélectionner"
                >
                  <span
                    className={cn(
                      "w-[18px] h-[18px] rounded-[6px] border flex items-center justify-center transition-all",
                      isChecked ? "bg-kiwi border-kiwi text-kiwi-ink" : "border-line-strong bg-white/[0.04] hover:border-white/35 text-transparent"
                    )}
                  >
                    <Check size={13} strokeWidth={3.4} />
                  </span>
                </button>
                <ModIcon name={m.name} size={40} rounded="rounded-[11px]" />
                <div className="min-w-0 flex-1">
                  <div className="flex items-center gap-2">
                    <span className="font-semibold text-[13.5px] truncate">{m.name}</span>
                    <SourceBadge sourceId={m.source} />
                    {m.source === "nexus" && m.author && <span className="text-[11.5px] text-muted truncate">par {m.author}</span>}
                    {m.source === "nexus" && m.pageUrl && (
                      <button className="text-faint hover:text-ink" title="Ouvrir la page Nexus" onClick={() => void call("openUrl", { url: m.pageUrl }).catch(() => {})}>
                        <ExternalLink size={12} />
                      </button>
                    )}
                    {latest && (
                      <span className="badge bg-info/12 text-info border border-info/25">
                        <ArrowUpCircle size={11} /> v{latest} dispo
                      </span>
                    )}
                    {m.pinned && (
                      <span className="badge bg-white/[0.05] text-ink-soft border border-line" title="Version verrouillée : ignorée par les mises à jour">
                        <Lock size={11} /> verrouillé
                      </span>
                    )}
                  </div>
                  <div className="text-[11.5px] text-faint truncate mt-0.5">
                    v{m.version} · {m.files.length} fichier{m.files.length > 1 ? "s" : ""} · installé le {fmtDate(m.installedAt)}
                    {!m.enabled && <span className="text-warn"> · désactivé</span>}
                  </div>
                </div>
                <button
                  className={cn("btn btn-ghost btn-icon", m.pinned ? "text-kiwi" : "hover:!text-ink")}
                  title={m.pinned ? "Déverrouiller (réautoriser les mises à jour)" : "Verrouiller la version (ignorée par les vérifications et mises à jour)"}
                  onClick={() => props.onSetPinned([m], !m.pinned)}
                >
                  {m.pinned ? <Lock size={15} /> : <LockOpen size={15} />}
                </button>
                <Toggle checked={m.enabled} onChange={(v) => props.onSetEnabled([m], v)} title={m.enabled ? "Désactiver le mod" : "Activer le mod"} />
                {historyMap.get(k) && (
                  <button
                    className="btn btn-ghost btn-sm h-8"
                    data-e2e="rollback-version"
                    disabled={rollbackBusy != null}
                    title={`Revenir a la version precedente ${historyMap.get(k)!.version} (sauvegarde dans la corbeille)`}
                    onClick={() => void rollback(historyMap.get(k)!)}
                  >
                    <History size={14} /> {rollbackBusy === historyMap.get(k)!.id ? "Retour..." : `v${historyMap.get(k)!.version}`}
                  </button>
                )}
                <button className="btn btn-ghost btn-icon hover:!text-danger" title="Désinstaller (placé dans la corbeille KiwiHub)" onClick={() => props.onUninstall([m])}>
                  <Trash2 size={15} />
                </button>
              </div>
            );
          })}
        </div>
      )}

      {doctorOpen && <DoctorModal gameName={game.name} profile={profile} onClose={() => setDoctorOpen(false)} onChanged={props.onChanged} />}
      {crashOpen && <CrashModal mods={mods} onDisable={(m) => props.onSetEnabled([m], false)} onClose={() => setCrashOpen(false)} />}
      {configOpen && <ConfigEditorModal onClose={() => setConfigOpen(false)} />}
      {confirmLoader && (
        <ConfirmModal title={confirmLoader.title} message={confirmLoader.message} confirmLabel={confirmLoader.action === "update" ? "Mettre à jour" : confirmLoader.action === "install" ? "Installer" : "Réparer"} onCancel={() => setConfirmLoader(null)} onConfirm={() => void runLoaderAction()} />
      )}
    </div>
  );
}

function DoctorModal({ gameName, profile, onClose, onChanged }: { gameName: string; profile: string; onClose: () => void; onChanged: () => void }) {
  const [doc, setDoc] = useState<DoctorPayload | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [result, setResult] = useState<{ messages: string[]; errors: string[] } | null>(null);

  const load = useCallback(async () => {
    try {
      setDoc(await call<DoctorPayload>("doctor"));
      setError(null);
    } catch (e: any) {
      setError(e?.message ?? "Erreur");
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const fix = async (actions: string[], key: string) => {
    if (busy) return;
    setBusy(key);
    setResult(null);
    try {
      const res = await call<DoctorFixResult>("doctorFix", { actions });
      setDoc(res.doctor);
      setResult({ messages: res.messages, errors: res.errors });
      onChanged();
    } catch (e: any) {
      setResult({ messages: [], errors: [e?.message ?? "Erreur"] });
    } finally {
      setBusy(null);
    }
  };

  const checks = doc?.checks ?? [];
  const fixable = checks.filter((c) => c.fix);
  const fixLabel = (c: { fix: string | null }) => (c.fix === "clean_missing" ? "Nettoyer" : c.fix === "enable_deps" ? "Réactiver" : "Installer");

  return (
    <Modal
      title="Diagnostic du profil"
      subtitle={`${gameName} · profil « ${profile} » — vérifie la version, Java, le loader, les fichiers et les dépendances avant de lancer.`}
      width={640}
      onClose={onClose}
      footer={
        <>
          <button className="btn" onClick={onClose}>
            Fermer
          </button>
          {fixable.length > 1 && (
            <button className="btn btn-primary" disabled={busy != null} onClick={() => void fix(fixable.map((c) => c.fix!), "__all__")}>
              {busy === "__all__" ? <Spinner size={14} /> : <Wrench size={14} />}
              Tout réparer ({fixable.length})
            </button>
          )}
        </>
      }
    >
      {error && !doc && <div className="text-[12.5px] text-danger">{error}</div>}
      {!doc && !error && (
        <div className="flex items-center gap-2 text-[12.5px] text-muted py-4">
          <Spinner size={14} /> Analyse du profil…
        </div>
      )}
      {doc && (
        <div className="flex flex-col gap-3">
          <div className="flex items-center gap-2 flex-wrap">
            <span className="badge bg-kiwi/10 text-kiwi border border-kiwi/20 h-7 px-2.5">
              <Check size={12} /> {doc.ok} OK
            </span>
            <span className={cn("badge border h-7 px-2.5", doc.warn > 0 ? "bg-warn/10 text-warn border-warn/25" : "bg-white/[0.04] text-faint border-line")}>
              <AlertTriangle size={12} /> {doc.warn} avertissement{doc.warn > 1 ? "s" : ""}
            </span>
            <span className={cn("badge border h-7 px-2.5", doc.error > 0 ? "bg-danger/12 text-danger border-danger/25" : "bg-white/[0.04] text-faint border-line")}>
              <X size={12} /> {doc.error} erreur{doc.error > 1 ? "s" : ""}
            </span>
          </div>

          <div className="flex flex-col gap-2">
            {checks.map((c) => (
              <div key={c.id} data-doctor-check={c.id} className={cn("rounded-[12px] border px-3.5 py-3", c.level === "error" ? "border-danger/25 bg-danger/[0.05]" : c.level === "warn" ? "border-warn/25 bg-warn/[0.04]" : "border-line bg-white/[0.02]")}>
                <div className="flex items-start gap-2.5">
                  <span className={cn("mt-0.5 shrink-0", c.level === "error" ? "text-danger" : c.level === "warn" ? "text-warn" : "text-kiwi")}>
                    {c.level === "ok" ? <Check size={15} /> : <AlertTriangle size={15} />}
                  </span>
                  <div className="min-w-0 flex-1">
                    <div className="text-[12.5px] font-bold">{c.title}</div>
                    {c.detail && <div className="text-[12px] text-muted mt-0.5 leading-relaxed break-words">{c.detail}</div>}
                    {c.items.length > 0 && (
                      <div className="flex flex-wrap gap-1.5 mt-1.5">
                        {c.items.slice(0, 12).map((it) => (
                          <span key={it} className="badge bg-white/[0.05] text-ink-soft border border-line h-[20px] px-1.5 text-[10.5px] normal-case font-medium">
                            {it}
                          </span>
                        ))}
                        {c.items.length > 12 && <span className="text-[11px] text-faint">+{c.items.length - 12}</span>}
                      </div>
                    )}
                    {c.actions && c.actions.length > 0 && (
                      <div className="flex flex-wrap gap-1.5 mt-2">
                        {c.actions.map((a) => {
                          const key = c.id + ":" + a.action;
                          return (
                            <button
                              key={a.action}
                              className="btn btn-sm"
                              disabled={busy != null}
                              data-doctor-action={a.action}
                              onClick={() => void fix([a.action], key)}
                            >
                              {busy === key ? <Spinner size={13} /> : <AlertTriangle size={13} />}
                              {a.label}
                            </button>
                          );
                        })}
                      </div>
                    )}
                  </div>
                  {c.fix && (
                    <button className="btn btn-sm shrink-0" disabled={busy != null} onClick={() => void fix([c.fix!], c.id)}>
                      {busy === c.id || busy === "__all__" ? <Spinner size={13} /> : <Wrench size={13} />}
                      {fixLabel(c)}
                    </button>
                  )}
                </div>
              </div>
            ))}
          </div>

          {result && (
            <div className="rounded-[12px] border border-line bg-white/[0.02] px-3.5 py-2.5 text-[12px]">
              {result.messages.map((m, i) => (
                <div key={i} className="text-ink-soft">
                  • {m}
                </div>
              ))}
              {result.errors.map((m, i) => (
                <div key={"e" + i} className="text-danger">
                  • {m}
                </div>
              ))}
            </div>
          )}

          <div className="text-[11.5px] text-faint">
            Le diagnostic ne modifie rien sans ton action : « Nettoyer » retire de la liste les entrées dont le fichier n'existe plus (le .jar manquant n'est pas recréé), « Réactiver » rallume les dépendances désactivées, « Installer » télécharge les dépendances manquantes depuis leur source officielle. En cas de conflit entre mods actifs (même fichier DLL/jar ou identifiant en double), KiwiHub propose de « Désactiver » l'un des deux : rien n'est fait automatiquement.
          </div>
        </div>
      )}
    </Modal>
  );
}

// ---------------------------------------------------------------------------
// Profils
// ---------------------------------------------------------------------------

export function ProfilesPage(props: {
  game: GameInfo;
  onSelect: (name: string) => void;
  onCreate: () => void;
  onDuplicate: (name: string) => void;
  onRename: (name: string) => void;
  onDelete: (name: string) => void;
  onExport: (name: string) => void;
  onImport: () => void;
  onOpenFolder: (name: string) => void;
  onToast: (kind: "success" | "error" | "info", title: string, message?: string) => void;
  onChanged: () => void;
}) {
  const { game } = props;
  const profiles = game.profiles;
  const active = game.activeProfile;
  const [compareOpen, setCompareOpen] = useState(false);
  const [shareMode, setShareMode] = useState<"export" | "import" | null>(null);
  const [shortcutBusy, setShortcutBusy] = useState(false);

  const makeShortcut = async () => {
    if (!active || shortcutBusy) return;
    setShortcutBusy(true);
    try {
      const r = await call<{ ok: boolean; message: string }>("createPlayShortcut", { profile: active });
      if (r.ok) props.onToast("success", "Raccourci Bureau créé", r.message);
    } catch (e: any) {
      props.onToast("error", "Raccourci impossible", e?.message);
    } finally {
      setShortcutBusy(false);
    }
  };

  return (
    <div className="flex flex-col gap-4">
      <div className="card px-4 py-3.5 flex items-center gap-3 flex-wrap">
        <div className="w-9 h-9 rounded-[11px] bg-kiwi/10 border border-kiwi/20 flex items-center justify-center text-kiwi shrink-0">
          <Layers size={17} />
        </div>
        <div className="min-w-0 flex-1">
          <div className="text-[13px] font-semibold">Un profil = un dossier isolé (mods, configs, loader)</div>
          <div className="text-[12px] text-muted mt-0.5">
            Le profil actif est utilisé pour le catalogue, les mods installés et le lancement. Dossier :{" "}
            <span className="font-mono text-[11.5px] text-ink-soft">{game.profileRoot || `%APPDATA%\\KiwiHub\\profiles\\${game.key}`}</span>
          </div>
        </div>
        <div className="flex items-center gap-2 shrink-0">
          <button className="btn btn-sm" onClick={() => setShareMode("export")} disabled={!active} title="Partager le profil actif par code KH1: ou fichier léger .kiwiprofile (liste des mods + versions, configs optionnelles)">
            <Share2 size={13} /> Partager
          </button>
          <button className="btn btn-sm" onClick={() => setCompareOpen(true)} disabled={profiles.length < 2} title="Comparer deux profils et aligner l'un sur l'autre">
            <Search size={13} /> Comparer
          </button>
          <button className="btn btn-sm" onClick={() => void makeShortcut()} disabled={!active || shortcutBusy} title="Créer un raccourci sur le Bureau pour lancer directement le jeu avec ce profil">
            {shortcutBusy ? <Spinner size={13} /> : <Rocket size={13} />} Raccourci Bureau
          </button>
        </div>
        {active && (
          <span className="badge bg-kiwi/12 text-kiwi border border-kiwi/25 h-7 px-2.5 shrink-0">
            <Check size={12} /> Actif : {active}
          </span>
        )}
      </div>

      {profiles.length === 0 ? (
        <div className="card">
          <EmptyState pose={8} title="Aucun profil pour ce jeu" text="Crée ton premier profil pour installer des mods et lancer le jeu. Tu peux aussi importer un profil exporté (.zip).">
            <button className="btn btn-primary" onClick={props.onCreate}>
              <Plus size={15} /> Nouveau profil
            </button>
            <button className="btn" onClick={props.onImport}>
              <Upload size={15} /> Importer un profil (.zip)
            </button>
          </EmptyState>
        </div>
      ) : (
        <div className="grid grid-cols-1 sm:grid-cols-2 xl:grid-cols-3 gap-3">
          {profiles.map((p) => (
            <div key={p.name} className={cn("card p-4 flex flex-col gap-3 transition-colors", p.active && "border-kiwi/35 bg-kiwi/[0.035]")}>
              <div className="flex items-start gap-3">
                <div className={cn("w-11 h-11 rounded-[13px] flex items-center justify-center font-extrabold text-[17px] shrink-0 border", p.active ? "bg-gradient-to-br from-[#a8ee7c] to-[#3fbf8f] text-black/70 border-transparent" : "bg-white/[0.05] text-ink-soft border-line")}>
                  {p.name.charAt(0).toUpperCase()}
                </div>
                <div className="min-w-0 flex-1">
                  <div className="flex items-center gap-2">
                    <span className="font-bold text-[14px] tracking-tight truncate">{p.name}</span>
                    {p.active && <span className="badge bg-kiwi/15 text-kiwi border border-kiwi/25 shrink-0">Actif</span>}
                  </div>
                  <div className="text-[12px] text-muted mt-0.5">
                    {p.mods} mod{p.mods > 1 ? "s" : ""} · {p.enabled} actif{p.enabled > 1 ? "s" : ""}
                  </div>
                </div>
              </div>
              <div className="flex items-center gap-1.5">
                {!p.active && (
                  <button className="btn btn-primary btn-sm mr-auto" onClick={() => props.onSelect(p.name)}>
                    <Check size={13} /> Activer
                  </button>
                )}
                <div className={cn("flex items-center gap-1", p.active && "ml-auto")}>
                  <button className="btn btn-ghost btn-icon" title="Ouvrir le dossier" onClick={() => props.onOpenFolder(p.name)}>
                    <FolderOpen size={15} />
                  </button>
                  <button className="btn btn-ghost btn-icon" title="Dupliquer" onClick={() => props.onDuplicate(p.name)}>
                    <Copy size={15} />
                  </button>
                  <button className="btn btn-ghost btn-icon" title="Renommer" onClick={() => props.onRename(p.name)}>
                    <Pencil size={15} />
                  </button>
                  <button className="btn btn-ghost btn-icon" title="Exporter (.zip)" onClick={() => props.onExport(p.name)}>
                    <FileArchive size={15} />
                  </button>
                  <button className="btn btn-ghost btn-icon hover:!text-danger" title="Supprimer" onClick={() => props.onDelete(p.name)}>
                    <Trash2 size={15} />
                  </button>
                </div>
              </div>
            </div>
          ))}
          <button
            className="rounded-[16px] border border-dashed border-line-strong/70 hover:border-kiwi/50 hover:bg-kiwi/[0.04] transition-colors p-4 min-h-[128px] flex flex-col items-center justify-center gap-2 text-muted hover:text-ink"
            onClick={props.onCreate}
          >
            <span className="w-10 h-10 rounded-full bg-white/[0.05] border border-line flex items-center justify-center">
              <Plus size={18} />
            </span>
            <span className="text-[12.5px] font-semibold">Nouveau profil</span>
          </button>
          <button
            className="rounded-[16px] border border-dashed border-line-strong/70 hover:border-kiwi/50 hover:bg-kiwi/[0.04] transition-colors p-4 min-h-[128px] flex flex-col items-center justify-center gap-2 text-muted hover:text-ink"
            onClick={props.onImport}
          >
            <span className="w-10 h-10 rounded-full bg-white/[0.05] border border-line flex items-center justify-center">
              <Upload size={17} />
            </span>
            <span className="text-[12.5px] font-semibold">Importer un profil (.zip)</span>
          </button>
          <button
            className="rounded-[16px] border border-dashed border-line-strong/70 hover:border-kiwi/50 hover:bg-kiwi/[0.04] transition-colors p-4 min-h-[128px] flex flex-col items-center justify-center gap-2 text-muted hover:text-ink"
            onClick={() => setShareMode("import")}
          >
            <span className="w-10 h-10 rounded-full bg-white/[0.05] border border-line flex items-center justify-center">
              <Share2 size={17} />
            </span>
            <span className="text-[12.5px] font-semibold">Importer un code / fichier</span>
          </button>
        </div>
      )}

      {compareOpen && <ProfileCompareModal game={game} onClose={() => setCompareOpen(false)} onChanged={props.onChanged} onToast={props.onToast} />}
      {shareMode && (
        <ShareProfileModal game={game} profile={active} initialMode={shareMode} onClose={() => setShareMode(null)} onToast={props.onToast} onImported={() => props.onChanged()} onChanged={() => props.onChanged()} />
      )}
    </div>
  );
}

// ---------------------------------------------------------------------------
// Mods locaux
// ---------------------------------------------------------------------------

export function LocalPage(props: {
  game: GameInfo;
  profile: string | null;
  installed: InstalledPayload | null;
  refreshTick?: number;
  onImportFile: () => void;
  onImportFolder: () => void;
  onExportProfile: () => void;
  onImportProfile: () => void;
  onUninstall: (mods: InstalledItem[]) => void;
  onRefresh: () => void;
  onToast: (kind: "success" | "error" | "info" | "warning", title: string, message?: string) => void;
  onImported: (state: AppState, installed: InstalledPayload) => void;
  onStateChanged: () => void;
}) {
  const { game, profile, installed } = props;
  const localMods = (installed?.mods ?? []).filter((m) => m.source === "local");
  const loaderDir = game.isMinecraft ? "mods/" : game.loaderId === "MelonLoader" ? "Mods/" : game.loaderId === "None" ? "plugins/" : "BepInEx/plugins/";
  const [loose, setLoose] = useState<LooseModsPayload | null>(null);
  const [adopting, setAdopting] = useState(false);
  const looseSig = `${game.key}|${profile}|${(installed?.mods ?? []).map((m) => m.projectId + ":" + m.files.join(",")).join("|")}`;
  const scanLoose = useCallback(async () => {
    if (!game.isMinecraft || !profile) {
      setLoose(null);
      return;
    }
    try {
      setLoose(await call<LooseModsPayload>("scanLooseMods"));
    } catch {
      setLoose(null);
    }
  }, [game.isMinecraft, game.key, profile]);
  useEffect(() => {
    void scanLoose();
  }, [scanLoose, looseSig]);

  const adopt = async (files: string[], all = false) => {
    if (adopting || files.length === 0) return;
    setAdopting(true);
    try {
      const res = await call<AdoptResult>("adoptLooseMods", { files });
      setLoose(res.loose);
      if (res.adopted.length > 0) props.onToast("success", all ? `${res.adopted.length} mod${res.adopted.length > 1 ? "s" : ""} ajouté${res.adopted.length > 1 ? "s" : ""} à KiwiHub` : "Mod ajouté à KiwiHub", res.adopted.join(", "));
      if (res.error) props.onToast("error", "Ajout partiel", res.error);
      props.onRefresh();
    } catch (e: any) {
      props.onToast("error", "Ajout impossible", e?.message);
    } finally {
      setAdopting(false);
    }
  };

  const [cols, setCols] = useState<CollectionInfo[]>([]);
  const [packs, setPacks] = useState<PacksList | null>(null);
  const [busyKind, setBusyKind] = useState<string | null>(null);
  const [extOpen, setExtOpen] = useState(false);
  const [shareOpen, setShareOpen] = useState(false);
  const [packBusy, setPackBusy] = useState<string | null>(null);
  const [confirmPack, setConfirmPack] = useState<{ kind: "resource" | "shader"; name: string } | null>(null);
  const [confirmCol, setConfirmCol] = useState<CollectionInfo | null>(null);
  const loadCols = useCallback(async () => {
    try {
      setCols(await call<CollectionInfo[]>("collectionsList"));
    } catch {
      setCols([]);
    }
  }, []);
  const loadPacks = useCallback(async () => {
    if (!game.isMinecraft || !profile) {
      setPacks(null);
      return;
    }
    try {
      setPacks(await call<PacksList>("packsList"));
    } catch {
      setPacks(null);
    }
  }, [game.isMinecraft, game.key, profile]);
  useEffect(() => {
    void loadCols();
    void loadPacks();
  }, [loadCols, loadPacks, looseSig]);
  useEffect(
    () =>
      on("installProgress", (p: { active: boolean; step?: string; title?: string }) => {
        if (p.active && p.title === "Import du modpack" && p.step) setPackBusy(p.step);
      }),
    []
  );

  const runMrpack = async () => {
    const pick = await call<{ ok: boolean; message: string }>("pickProfileZip");
    if (!pick.ok || !pick.message) return;
    setPackBusy("Préparation de l'import…");
    try {
      const r = await call<PackImportResult>("importMrpack", { path: pick.message });
      props.onToast(r.errors.length > 0 ? "error" : "success", "Modpack importé", r.message + (r.errors.length ? "\n" + r.errors.slice(0, 3).join("\n") : ""));
      props.onImported(r.state, r.installed);
    } catch (e: any) {
      props.onToast("error", "Import du modpack impossible", e?.message);
    } finally {
      setPackBusy(null);
    }
  };
  const runInstance = async () => {
    const pick = await call<{ ok: boolean; message: string }>("pickFolder", { start: "" });
    if (!pick.ok || !pick.message) return;
    setPackBusy("Import de l'instance…");
    try {
      const r = await call<PackImportResult>("importInstance", { path: pick.message });
      props.onToast(r.errors.length > 0 ? "error" : "success", "Instance importée", r.message + (r.errors.length ? "\n" + r.errors.slice(0, 3).join("\n") : ""));
      props.onImported(r.state, r.installed);
    } catch (e: any) {
      props.onToast("error", "Import de l'instance impossible", e?.message);
    } finally {
      setPackBusy(null);
    }
  };
  const exportPack = async () => {
    try {
      const r = await call<{ ok: boolean; message: string }>("exportMrpack");
      if (r.ok) props.onToast("success", "Modpack exporté (.mrpack)", r.message);
    } catch (e: any) {
      props.onToast("error", "Export impossible", e?.message);
    }
  };
  const exportServerPack = async () => {
    try {
      const r = await call<{ ok: boolean; message: string }>("exportServerPack");
      if (r.ok) props.onToast("success", "Pack serveur exporté (.mrpack)", r.message);
    } catch (e: any) {
      props.onToast("error", "Export impossible", e?.message);
    }
  };
  const runCfZip = async () => {
    const pick = await call<{ ok: boolean; message: string }>("pickProfileZip");
    if (!pick.ok || !pick.message) return;
    setPackBusy("Préparation de l'import…");
    try {
      const r = await call<PackImportResult>("importCurseForgeZip", { path: pick.message });
      props.onToast(r.errors.length > 0 ? "error" : "success", "Modpack CurseForge importé", r.message + (r.errors.length ? "\n" + r.errors.slice(0, 3).join("\n") : ""));
      props.onImported(r.state, r.installed);
    } catch (e: any) {
      props.onToast("error", "Import du modpack impossible", e?.message);
    } finally {
      setPackBusy(null);
    }
  };
  const applyCollection = async (c: CollectionInfo) => {
    if (busyKind) return;
    setBusyKind("col:" + c.name);
    try {
      const res = await call<InstallResult>("collectionApply", { name: c.name });
      props.onToast(res.errors.length > 0 ? "error" : "success", res.errors.length > 0 ? `${res.installed.length} installé(s), ${res.errors.length} erreur(s)` : `Collection « ${c.name} » installée`, res.errors.length > 0 ? res.errors.slice(0, 3).join("\n") : res.installed.join(", "));
      props.onStateChanged();
      props.onRefresh();
    } catch (e: any) {
      props.onToast("error", "Installation impossible", e?.message);
    } finally {
      setBusyKind(null);
    }
  };
  const deleteCollection = async (c: CollectionInfo) => {
    setConfirmCol(null);
    try {
      setCols(await call<CollectionInfo[]>("collectionDelete", { name: c.name }));
      props.onToast("info", `Collection « ${c.name} » supprimée`);
    } catch (e: any) {
      props.onToast("error", "Suppression impossible", e?.message);
    }
  };
  const importPackFile = async (kind: "resource" | "shader") => {
    try {
      setPacks(await call<PacksList>("packImport", { kind }));
    } catch (e: any) {
      props.onToast("error", "Import impossible", e?.message);
    }
  };
  const deletePack = async () => {
    if (!confirmPack) return;
    const cp = confirmPack;
    setConfirmPack(null);
    try {
      setPacks(await call<PacksList>("packDelete", { kind: cp.kind, name: cp.name }));
      props.onToast("info", "Pack supprimé");
    } catch (e: any) {
      props.onToast("error", "Suppression impossible", e?.message);
    }
  };

  return (
    <div className="flex flex-col gap-4">
    <div className="grid grid-cols-1 lg:grid-cols-[minmax(0,1.25fr)_minmax(0,1fr)] gap-4 items-start">
      <div className="flex flex-col gap-4">
        <div className="card p-5">
          <div className="flex items-start gap-4">
            <div className="w-12 h-12 rounded-[14px] bg-kiwi/10 border border-kiwi/20 text-kiwi flex items-center justify-center shrink-0">
              <UploadCloud size={22} />
            </div>
            <div className="min-w-0 flex-1">
              <div className="text-[15px] font-bold tracking-tight">Importer un mod maison</div>
              <p className="text-[12.5px] text-muted leading-relaxed mt-1">
                Ajoute un <span className="text-ink-soft">.zip</span>, <span className="text-ink-soft">.7z</span>, <span className="text-ink-soft">.rar</span>, un <span className="text-ink-soft">.dll</span>
                {game.isMinecraft ? " ou un .jar" : ""} ou un dossier de mod dans le profil actif{" "}
                {profile ? <span className="text-ink-soft">« {profile} »</span> : "(aucun profil pour l'instant)"}. Les fichiers sont copiés dans{" "}
                <span className="font-mono text-[11.5px] text-ink-soft">{loaderDir}</span>, sans résolution de dépendances. Les <span className="text-ink-soft">.exe</span> ne sont jamais lancés.
              </p>
              <div className="flex items-center gap-2 mt-4 flex-wrap">
                <button className="btn btn-primary" onClick={props.onImportFile}>
                  <Upload size={15} /> Importer un fichier (.zip / .7z / .rar / .dll{game.isMinecraft ? " / .jar" : ""})
                </button>
                <button className="btn" onClick={props.onImportFolder}>
                  <FolderPlus size={15} /> Importer un dossier
                </button>
              </div>
            </div>
          </div>
        </div>

        <div className="card overflow-hidden">
          <div className="px-4 pt-3.5 pb-3 flex items-center justify-between border-b border-line">
            <div className="text-[13px] font-bold tracking-tight">Mods locaux du profil</div>
            <span className="text-[11.5px] text-faint">{localMods.length} mod{localMods.length > 1 ? "s" : ""}</span>
          </div>
          {localMods.length === 0 ? (
            <div className="px-5 py-8 text-center text-[12.5px] text-muted">Aucun mod local importé pour l'instant.</div>
          ) : (
            <div className="p-2.5 flex flex-col gap-1.5">
              {localMods.map((m) => (
                <div key={modKey(m.source, m.projectId)} className="flex items-center gap-3 rounded-[11px] px-2.5 py-2 hover:bg-white/[0.03]">
                  <ModIcon name={m.name} size={34} rounded="rounded-[9px]" />
                  <div className="min-w-0 flex-1">
                    <div className="text-[12.5px] font-semibold truncate">{m.name}</div>
                    <div className="text-[11px] text-faint truncate">
                      {m.files.length} fichier{m.files.length > 1 ? "s" : ""} · {m.files[0] ?? ""}
                    </div>
                  </div>
                  <button className="btn btn-ghost btn-icon hover:!text-danger" title="Supprimer (placé dans la corbeille)" onClick={() => props.onUninstall([m])}>
                    <Trash2 size={15} />
                  </button>
                </div>
              ))}
            </div>
          )}
        </div>

        {game.isMinecraft && profile && loose && (
          <div className="card overflow-hidden">
            <div className="px-4 pt-3.5 pb-3 flex items-center justify-between border-b border-line gap-3">
              <div className="min-w-0">
                <div className="text-[13px] font-bold tracking-tight">Mods détectés dans mods\ (non gérés)</div>
                <div className="text-[11.5px] text-faint mt-0.5">
                  {loose.totalJars} fichier{loose.totalJars > 1 ? "s" : ""} .jar · {loose.tracked} suivi{loose.tracked > 1 ? "s" : ""} par KiwiHub · {loose.mods.length} détecté{loose.mods.length > 1 ? "s" : ""}
                </div>
              </div>
              <div className="flex items-center gap-2 shrink-0">
                <button className="btn btn-icon btn-sm" title="Actualiser la détection des .jar dans mods\" onClick={() => void scanLoose()}>
                  <RefreshCw size={13} />
                </button>
                {loose.mods.length > 0 && (
                  <button className="btn btn-primary btn-sm" disabled={adopting} onClick={() => void adopt(loose.mods.map((m) => m.fileName), true)}>
                    {adopting ? <Spinner size={13} /> : <Plus size={13} />} Tout ajouter ({loose.mods.length})
                  </button>
                )}
              </div>
            </div>
            {loose.mods.length === 0 ? (
              <div className="px-5 py-5 text-center text-[12.5px] text-muted">
                Aucun mod non géré dans <span className="font-mono text-[11.5px]">mods\</span> : tous les .jar présents sont suivis par KiwiHub.
              </div>
            ) : (
              <div className="p-2.5 flex flex-col gap-1.5">
                {loose.mods.map((m) => (
                  <div key={m.fileName} className="flex items-center gap-3 rounded-[11px] px-2.5 py-2 hover:bg-white/[0.03]">
                    <ModIcon name={m.name} size={34} rounded="rounded-[9px]" />
                    <div className="min-w-0 flex-1">
                      <div className="flex items-center gap-2 flex-wrap">
                        <span className="text-[12.5px] font-semibold truncate">{m.name}</span>
                        {m.version && <span className="badge bg-white/[0.05] text-ink-soft border border-line h-[19px] px-1.5 text-[10.5px] normal-case font-medium">v{m.version}</span>}
                        {m.loader && <span className="badge bg-white/[0.04] text-faint border border-line h-[19px] px-1.5 text-[10.5px] normal-case font-medium">{m.loader}</span>}
                      </div>
                      <div className="text-[11px] text-faint truncate mt-0.5" title={m.fileName}>
                        {m.fileName}
                        {m.authors ? ` · ${m.authors}` : ""} · {fmtSize(m.size)}
                        {m.dependencies.length > 0 ? ` · dépend de ${m.dependencies.slice(0, 4).join(", ")}${m.dependencies.length > 4 ? "…" : ""}` : ""}
                      </div>
                    </div>
                    <button className="btn btn-sm shrink-0" disabled={adopting} onClick={() => void adopt([m.fileName])} title="Ajouter ce mod à la liste KiwiHub (activer/désactiver, supprimer, diagnostic)">
                      <Plus size={13} /> Ajouter
                    </button>
                  </div>
                ))}
              </div>
            )}
          </div>
        )}
      </div>

      <div className="flex flex-col gap-4">
        <div className="card p-4">
          <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-faint mb-3">Partager un profil</div>
          <p className="text-[12.5px] text-muted leading-relaxed mb-3.5">
            Exporte le profil actif complet (mods, configs, loader) en .zip pour le partager, ou importe le profil d'un ami.
          </p>
          <div className="flex flex-col gap-2">
            <button className="btn justify-start" onClick={props.onExportProfile} disabled={!profile}>
              <FileArchive size={15} /> Exporter le profil actif (.zip)
            </button>
            <button className="btn justify-start" onClick={props.onImportProfile}>
              <Upload size={15} /> Importer un profil (.zip)
            </button>
            <button className="btn justify-start" onClick={() => setShareOpen(true)} title="Partager le profil actif par code ou fichier léger .kiwiprofile (liste des mods + versions exactes, configs optionnelles)">
              <Share2 size={15} /> Partager par code ou fichier léger
            </button>
            {game.isMinecraft && (
              <>
                <div className="h-px bg-line my-1.5" />
                <button className="btn justify-start" onClick={() => void exportPack()} disabled={!profile || packBusy != null} title="Exporter le profil en modpack Modrinth (.mrpack) : mods Modrinth + overrides (locaux, CurseForge, configs)">
                  <FileArchive size={15} /> Exporter en modpack (.mrpack)
                </button>
                <button className="btn justify-start" onClick={() => void runMrpack()} disabled={packBusy != null} title="Importer un modpack Modrinth (.mrpack) : crée un profil dédié, télécharge les mods (SHA vérifié) et reconnaît les mods">
                  <Upload size={15} /> <span className="truncate">{packBusy ? packBusy : "Importer un modpack (.mrpack)"}</span>
                </button>
                <button className="btn justify-start" onClick={() => void runCfZip()} disabled={packBusy != null} title="Importer un modpack CurseForge (.zip) : lit manifest.json, télécharge les mods via l'API CurseForge (clé requise), applique les overrides et crée un profil dédié">
                  <Upload size={15} /> Importer un modpack CurseForge (.zip)
                </button>
                <button className="btn justify-start" onClick={() => void runInstance()} disabled={packBusy != null} title="Importer une instance Prism Launcher, MultiMC ou CurseForge (dossier de l'instance)">
                  <FolderPlus size={15} /> Importer une instance (Prism / CurseForge)
                </button>
                <button className="btn justify-start" onClick={() => void exportServerPack()} disabled={!profile || packBusy != null} title="Exporter un pack serveur .mrpack (fichiers marqués requis côté serveur)">
                  <UploadCloud size={15} /> Exporter en pack serveur (.mrpack)
                </button>
              </>
            )}
            <div className="h-px bg-line my-1.5" />
            <button className="btn justify-start" onClick={() => setExtOpen(true)} title="Profils Thunderstore Mod Manager, r2modman, Gale, Prism/MultiMC, CurseForge détectés sur ce PC">
              <FolderOpen size={15} /> Importer un profil existant (TMM, r2modman, Gale…)
            </button>
          </div>
        </div>

        <div className="card p-4">
          <div className="flex items-center justify-between mb-3">
            <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-faint">Collections — {game.name}</div>
            <button className="btn btn-ghost btn-icon h-6 w-6" title="Actualiser" onClick={() => void loadCols()}>
              <RefreshCw size={13} />
            </button>
          </div>
          {cols.length === 0 ? (
            <div className="text-[12.5px] text-muted leading-relaxed">Aucune collection. Dans Découvrir, coche des mods puis « Collection » pour enregistrer une sélection réutilisable en un clic.</div>
          ) : (
            <div className="flex flex-col gap-2">
              {cols.map((c) => (
                <div key={c.name} className="rounded-[11px] border border-line bg-white/[0.02] px-3 py-2 flex items-center gap-2.5">
                  <div className="min-w-0 flex-1">
                    <div className="text-[12.5px] font-semibold truncate">{c.name}</div>
                    <div className="text-[11px] text-faint truncate">
                      {c.items.length} mod{c.items.length > 1 ? "s" : ""} · {c.items
                        .slice(0, 4)
                        .map((i) => i.name)
                        .join(", ")}
                      {c.items.length > 4 ? "…" : ""}
                    </div>
                  </div>
                  <button className="btn btn-sm shrink-0" disabled={busyKind != null || !profile} onClick={() => void applyCollection(c)} title="Installer tous les mods de cette collection dans le profil actif">
                    {busyKind === "col:" + c.name ? <Spinner size={13} /> : <Download size={13} />} Installer
                  </button>
                  <button className="btn btn-ghost btn-icon hover:!text-danger h-7 w-7 shrink-0" title="Supprimer la collection" onClick={() => setConfirmCol(c)}>
                    <Trash2 size={14} />
                  </button>
                </div>
              ))}
            </div>
          )}
        </div>

        {game.isMinecraft && profile && packs && (
          <div className="card p-4">
            <div className="flex items-center justify-between mb-3">
              <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-faint">Resource packs &amp; shaders</div>
              <button className="btn btn-ghost btn-icon h-6 w-6" title="Actualiser" onClick={() => void loadPacks()}>
                <RefreshCw size={13} />
              </button>
            </div>
            {([{ kind: "resource" as const, label: "Resource packs", dirLabel: "resourcepacks\\", list: packs.resourcepacks }, { kind: "shader" as const, label: "Shaders", dirLabel: "shaderpacks\\", list: packs.shaderpacks }]).map((sec) => (
              <div key={sec.kind} className="mb-3 last:mb-0">
                <div className="flex items-center gap-2 mb-1.5">
                  <span className="text-[12px] font-semibold">{sec.label}</span>
                  <span className="text-[11px] text-faint">({sec.list.length})</span>
                  <div className="ml-auto flex items-center gap-1">
                    <button className="btn btn-ghost btn-sm h-6 px-2 text-[11px]" onClick={() => void importPackFile(sec.kind)} title="Importer un fichier .zip">
                      <Upload size={12} /> Importer
                    </button>
                    <button className="btn btn-ghost btn-icon h-6 w-6" onClick={() => void call("packsOpenFolder", { kind: sec.kind }).catch(() => {})} title="Ouvrir le dossier">
                      <FolderOpen size={13} />
                    </button>
                  </div>
                </div>
                {sec.list.length === 0 ? (
                  <div className="text-[11.5px] text-faint">
                    Aucun pack dans <span className="font-mono">{sec.dirLabel}</span>.
                  </div>
                ) : (
                  <div className="flex flex-col gap-1">
                    {sec.list.map((f) => (
                      <div key={f.name} className="flex items-center gap-2 rounded-[8px] px-2 py-1.5 hover:bg-white/[0.03]">
                        <span className="text-[12px] truncate flex-1">{f.name}</span>
                        <span className="text-[11px] text-faint shrink-0">{f.isDir ? "dossier" : fmtSize(f.size)}</span>
                        <button className="btn btn-ghost btn-icon hover:!text-danger h-6 w-6 shrink-0" title="Supprimer" onClick={() => setConfirmPack({ kind: sec.kind, name: f.name })}>
                          <Trash2 size={13} />
                        </button>
                      </div>
                    ))}
                  </div>
                )}
              </div>
            ))}
            <div className="text-[11px] text-faint leading-relaxed">Les packs sont déposés dans le dossier du profil actif ; active-les dans les options de Minecraft.</div>
          </div>
        )}

        <div className="card p-4">
          <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-faint mb-3">Bon à savoir</div>
          <ul className="space-y-2.5 text-[12.5px] text-muted leading-relaxed">
            <li className="flex gap-2.5">
              <Info size={14} className="mt-0.5 shrink-0 text-kiwi" />
              <span>Un zip contenant <span className="font-mono text-[11.5px] text-ink-soft">BepInEx\plugins\…</span> est rangé automatiquement au bon endroit.</span>
            </li>
            <li className="flex gap-2.5">
              <Info size={14} className="mt-0.5 shrink-0 text-kiwi" />
              <span>Les mods locaux n'ont pas de dépendances résolues : utilise le catalogue pour ça.</span>
            </li>
            <li className="flex gap-2.5">
              <Info size={14} className="mt-0.5 shrink-0 text-kiwi" />
              <span>Les sauvegardes du jeu ne sont jamais touchées par KiwiHub.</span>
            </li>
          </ul>
        </div>
      </div>

      {extOpen && <ExternalProfilesModal games={[game]} activeGame={game} onClose={() => setExtOpen(false)} onImported={(s, i) => props.onImported(s, i)} onToast={props.onToast} />}
      {shareOpen && <ShareProfileModal game={game} profile={profile} initialMode="export" onClose={() => setShareOpen(false)} onToast={props.onToast} onImported={(s, i) => props.onImported(s, i)} onChanged={() => props.onRefresh()} />}
      {confirmPack && (
        <ConfirmModal
          title="Supprimer ce pack ?"
          message={`« ${confirmPack.name} » sera supprimé du dossier ${confirmPack.kind === "shader" ? "shaderpacks" : "resourcepacks"} du profil.`}
          confirmLabel="Supprimer"
          danger
          onCancel={() => setConfirmPack(null)}
          onConfirm={() => void deletePack()}
        />
      )}
      {confirmCol && (
        <ConfirmModal
          title="Supprimer la collection ?"
          message={`« ${confirmCol.name} » sera retirée de tes collections (les mods installés ne sont pas touchés).`}
          confirmLabel="Supprimer"
          danger
          onCancel={() => setConfirmCol(null)}
          onConfirm={() => void deleteCollection(confirmCol)}
        />
      )}
    </div>
    <LocalFilesManager
      game={game}
      profile={profile}
      refreshTick={props.refreshTick}
      onToast={props.onToast}
      onChanged={props.onRefresh}
      onRefreshState={props.onStateChanged}
    />
    </div>
  );
}

// ---------------------------------------------------------------------------
// Reglages
// ---------------------------------------------------------------------------

const PERMISSION_LABELS: Record<string, string> = {
  browser: "navigateur isolé",
  "external-open": "ouverture navigateur par défaut",
  "nxm-handoff": "transmission nxm://"
};

const TRACKING_LEVELS: { value: string; label: string }[] = [
  { value: "off", label: "Désactivée" },
  { value: "basic", label: "Basique" },
  { value: "balanced", label: "Équilibrée (défaut)" },
  { value: "strict", label: "Stricte" }
];

export function ModulesSettingsCard({ modules, onSetModuleEnabled, webPrefs, onSaveWebPrivacy }: { modules: ModuleInfo[]; onSetModuleEnabled: (id: string, enabled: boolean) => Promise<void>; webPrefs?: WebPrefs; onSaveWebPrivacy?: (trackingLevel: string, adBlockEnabled: boolean, keepWebPageInBackground: boolean) => Promise<void> }) {
  const [busy, setBusy] = useState<string | null>(null);
  const [privacyBusy, setPrivacyBusy] = useState(false);
  const toggle = async (id: string, enabled: boolean) => {
    if (busy) return;
    setBusy(id);
    try {
      await onSetModuleEnabled(id, enabled);
    } finally {
      setBusy(null);
    }
  };
  const savePrivacy = async (trackingLevel: string, adBlockEnabled: boolean, keepWebPageInBackground: boolean) => {
    if (!onSaveWebPrivacy || privacyBusy) return;
    setPrivacyBusy(true);
    try {
      await onSaveWebPrivacy(trackingLevel, adBlockEnabled, keepWebPageInBackground);
    } finally {
      setPrivacyBusy(false);
    }
  };
  return (
    <div className="card p-5" data-setting="modules" data-testid="modules-settings">
      <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-faint mb-3.5 flex items-center gap-2">
        <img src={banane.inappListe} alt="" draggable={false} data-asset="modules-icon" className="w-[18px] h-[18px] object-contain select-none" /> Modules
      </div>
      <div className="text-[11.5px] text-muted leading-relaxed mb-3.5">
        Les modules internes ajoutent des fonctions à KiwiHub (menu, réglages, permissions déclarées). Seuls les modules livrés avec KiwiHub existent : aucun module externe n'est découvert, téléchargé ou chargé. Un module désactivé ne charge rien (ni WebView2, ni requête).
      </div>
      {modules.length === 0 ? (
        <div className="text-[12.5px] text-muted">Aucun module disponible.</div>
      ) : (
        <div className="flex flex-col gap-3">
          {modules.map((m) => {
            const Icon = m.id === "web" ? Globe : Puzzle;
            return (
              <div key={m.id} className="rounded-[14px] border border-line bg-white/[0.02] p-3.5 flex items-start gap-3" data-module={m.id} data-module-enabled={m.enabled ? "true" : "false"}>
                <div className="w-9 h-9 rounded-[12px] bg-kiwi/12 border border-kiwi/25 text-kiwi flex items-center justify-center shrink-0">
                  <Icon size={17} />
                </div>
                <div className="min-w-0 flex-1">
                  <div className="flex items-center gap-2 flex-wrap">
                    <span className="text-[13px] font-bold">{m.name}</span>
                    <span className="badge bg-white/[0.06] text-muted border border-line text-[10px]">v{m.version}</span>
                    <span className="badge bg-kiwi/10 text-kiwi border border-kiwi/25 text-[10px]">{m.builtIn ? "livré avec KiwiHub" : "externe"}</span>
                  </div>
                  <div className="text-[11.5px] text-muted mt-1 leading-relaxed">{m.description}</div>
                  <div className="flex items-center gap-1.5 flex-wrap mt-2">
                    <span className="text-[10.5px] text-faint">Permissions :</span>
                    {m.permissions.length === 0 ? (
                      <span className="text-[10.5px] text-faint">aucune</span>
                    ) : (
                      m.permissions.map((p) => (
                        <span key={p} className="badge bg-white/[0.05] text-ink-soft border border-line text-[10px]" title={p}>
                          {PERMISSION_LABELS[p] ?? p}
                        </span>
                      ))
                    )}
                  </div>
                  {m.id === "web" && !m.enabled && (
                    <div className="text-[11px] text-warn mt-2">Module désactivé : aucune WebView2 ni requête n'est chargée pour le Web.</div>
                  )}
                </div>
                <Toggle checked={m.enabled} disabled={busy === m.id} title={m.enabled ? "Désactiver le module" : "Activer le module"} onChange={(v) => void toggle(m.id, v)} />
              </div>
            );
          })}
        </div>
      )}
      {modules.some((m) => m.id === "web") && webPrefs && onSaveWebPrivacy && (
        <div className="mt-3.5 rounded-[14px] border border-line bg-white/[0.02] p-3.5" data-testid="web-privacy-settings">
          <div className="flex items-center gap-2 mb-2">
            <Globe size={14} className="text-kiwi" />
            <span className="text-[12.5px] font-bold">Confidentialité du module Web</span>
          </div>
          <div className="text-[11.5px] text-muted leading-relaxed mb-3">
            Protection contre les traqueurs et bloqueur de publicités du navigateur intégré. Les réglages sont lus à la création ou au rechargement du WebView2 : un changement s'applique après rechargement de l'onglet Web. Les domaines autorisés et la connexion Nexus ne sont jamais bloqués.
          </div>
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
            <label className="flex flex-col gap-1.5">
              <span className="text-[11px] text-faint font-semibold">Protection contre les traqueurs</span>
              <select
                data-testid="web-tracking-level"
                className="input"
                disabled={privacyBusy}
                value={webPrefs.trackingLevel}
                onChange={(e) => void savePrivacy(e.target.value, webPrefs.adBlockEnabled, webPrefs.keepWebPageInBackground)}
              >
                {TRACKING_LEVELS.map((l) => (
                  <option key={l.value} value={l.value}>{l.label}</option>
                ))}
              </select>
            </label>
            <div className="flex items-center justify-between gap-3 rounded-[12px] border border-line bg-white/[0.02] px-3 py-2.5">
              <div className="min-w-0">
                <div className="text-[12px] font-semibold">Bloquer les publicités et traqueurs</div>
                <div className="text-[10.5px] text-faint mt-0.5">Liste courte embarquée (pubs, analytics) ; jamais les sites autorisés.</div>
              </div>
              <div data-testid="web-adblock-toggle">
                <Toggle
                  checked={webPrefs.adBlockEnabled}
                  disabled={privacyBusy}
                  title={webPrefs.adBlockEnabled ? "Désactiver le bloqueur de publicités" : "Activer le bloqueur de publicités"}
                  onChange={(v) => void savePrivacy(webPrefs.trackingLevel, v, webPrefs.keepWebPageInBackground)}
                />
              </div>
            </div>
          </div>
          <div className="flex items-center justify-between gap-3 rounded-[12px] border border-line bg-white/[0.02] px-3 py-2.5 mt-3" data-setting="keepWebPageInBackground">
            <div className="min-w-0">
              <div className="text-[12px] font-semibold">Conserver la page Web en arrière-plan</div>
              <div className="text-[10.5px] text-faint mt-0.5 leading-relaxed">
                Activé : la page, son historique et sa position restent en mémoire quand tu changes d'onglet. Désactivé : le navigateur intégré est libéré et le retour à l'onglet Web rouvre l'accueil.
              </div>
            </div>
            <div data-testid="web-keep-toggle">
              <Toggle
                checked={webPrefs.keepWebPageInBackground !== false}
                disabled={privacyBusy}
                title={webPrefs.keepWebPageInBackground !== false ? "Libérer la page Web en arrière-plan" : "Conserver la page Web en arrière-plan"}
                onChange={(v) => void savePrivacy(webPrefs.trackingLevel, webPrefs.adBlockEnabled, v)}
              />
            </div>
          </div>
          <div className="text-[10.5px] text-faint mt-2">Protection, bloqueur et conservation s'appliquent immédiatement ou après rechargement de l'onglet Web.</div>
        </div>
      )}
    </div>
  );
}

export function SettingsPage(props: {
  game: GameInfo;
  settings: SettingsInfo;
  modules?: ModuleInfo[];
  onSetModuleEnabled?: (id: string, enabled: boolean) => Promise<void>;
  webPrefs?: WebPrefs;
  onSaveWebPrivacy?: (trackingLevel: string, adBlockEnabled: boolean, keepWebPageInBackground: boolean) => Promise<void>;
  onEditGame: () => void;
  onOpenGameFolder: () => void;
  onSaveGame: (fields: { launchModdedArgs: string; launchVanillaArgs: string; steamAppId: number | null; steamMode: number; profileRoot: string }) => Promise<boolean>;
  onSaveMinecraft: (fields: { minecraftLaunchVersion: string; minecraftUsername: string; minecraftMemoryMb: number; minecraftJavaPath: string; minecraftJvmArgs: string }) => Promise<boolean>;
  onToast: (kind: "success" | "error" | "info", title: string, message?: string) => void;
  onRefreshState: () => Promise<void>;
  onSaveGeneral: (autoScan: boolean, cfKey?: string, autoCheckUpdates?: boolean, autoCheckAppUpdates?: boolean) => Promise<void>;
  onRestoreInjection: () => void;
  onCleanInterop: () => void;
  onOpenLog: () => void;
  onOpenDataFolder: () => void;
  onBrowseFolder: () => Promise<string | null>;
}) {
  const { game, settings } = props;
  const [modded, setModded] = useState(game.launchModdedArgs);
  const [vanilla, setVanilla] = useState(game.launchVanillaArgs);
  const [steamId, setSteamId] = useState(game.steamAppId?.toString() ?? "");
  const [steamMode, setSteamMode] = useState(game.steamMode);
  const [profileRoot, setProfileRoot] = useState(game.profileRoot);
  const [saving, setSaving] = useState(false);
  const [cfKey, setCfKey] = useState("");
  const [showKey, setShowKey] = useState(false);
  const [savingKey, setSavingKey] = useState(false);
  const [nexusKey, setNexusKey] = useState("");
  const [showNexusKey, setShowNexusKey] = useState(false);
  const [nexusBusy, setNexusBusy] = useState<string | null>(null);
  const [nexusStatus, setNexusStatus] = useState<NexusStatus | null>(null);
  const [appearance, setAppearance] = useState(() => { try { return JSON.parse(localStorage.getItem("kiwihub.appearance") || "{}"); } catch { return {}; } });
  const setApp = (patch: any) => { const next = { theme: "dark", fontSize: "normal", density: "normal", ...appearance, ...patch }; setAppearance(next); try { localStorage.setItem("kiwihub.appearance", JSON.stringify(next)); } catch { } window.dispatchEvent(new Event("kiwihub-appearance")); };

  const [mcInfo, setMcInfo] = useState<MinecraftVersionsDto | null>(null);
  const [mcError, setMcError] = useState<string | null>(null);
  const [mcLaunch, setMcLaunch] = useState(game.minecraftLaunchVersion ?? "");
  const [mcUser, setMcUser] = useState(game.minecraftUsername ?? "");
  const [mcMem, setMcMem] = useState(game.minecraftMemoryMb > 0 ? game.minecraftMemoryMb : 4096);
  const [mcJavaPath, setMcJavaPath] = useState(game.minecraftJavaPath ?? "");
  const [mcJvm, setMcJvm] = useState(game.minecraftJvmArgs ?? "");
  const [savingMc, setSavingMc] = useState(false);
  const [mcJavaInstalling, setMcJavaInstalling] = useState(false);
  const [mcJavaProg, setMcJavaProg] = useState<JavaProgress | null>(null);
  const [trashOpen, setTrashOpen] = useState(false);
  const [loaderOpen, setLoaderOpen] = useState(false);
  const [migrationOpen, setMigrationOpen] = useState(false);
  const [stats, setStats] = useState<StatsInfo | null>(null);
  const [busyClean, setBusyClean] = useState<string | null>(null);

  const loadStats = useCallback(async () => {
    try {
      setStats(await call<StatsInfo>("stats"));
    } catch {
      /* ignore */
    }
  }, []);

  useEffect(() => {
    void loadStats();
  }, [loadStats, game.key]);

  const refreshNexusStatus = useCallback(async () => {
    try {
      setNexusStatus(await call<NexusStatus>("nexusStatus"));
    } catch {
      /* ignore */
    }
  }, []);

  useEffect(() => {
    void refreshNexusStatus();
  }, [refreshNexusStatus, settings.nexusKeySet, settings.nexusKeyState]);

  const clean = async (what: "cache" | "trash" | "backups" | "webview2") => {
    if (busyClean) return;
    setBusyClean(what);
    try {
      const cmd = what === "cache" ? "cleanCache" : what === "trash" ? "cleanTrash" : what === "backups" ? "cleanBackups" : "cleanWebView2";
      const st = await call<StatsInfo>(cmd);
      setStats(st);
      props.onToast("success", what === "cache" ? "Cache des catalogues vidé" : what === "trash" ? "Corbeille vidée" : what === "backups" ? "Anciens backups supprimés" : "Cache WebView2 vidé");
    } catch (e: any) {
      props.onToast("error", "Nettoyage impossible", e?.message);
    } finally {
      setBusyClean(null);
    }
  };

  const exportDiag = async () => {
    try {
      const r = await call<{ ok: boolean; message: string }>("exportDiagnostic");
      if (r.ok) props.onToast("success", "Rapport de diagnostic créé", r.message);
    } catch (e: any) {
      props.onToast("error", "Rapport impossible", e?.message);
    }
  };

  const reloadMcInfo = () =>
    call<MinecraftVersionsDto>("minecraftVersions")
      .then((r) => setMcInfo(r))
      .catch((e) => setMcError(e?.message ?? "Erreur"));

  useEffect(() => {
    setModded(game.launchModdedArgs);
    setVanilla(game.launchVanillaArgs);
    setSteamId(game.steamAppId?.toString() ?? "");
    setSteamMode(game.steamMode);
    setProfileRoot(game.profileRoot);
    setMcLaunch(game.minecraftLaunchVersion ?? "");
    setMcUser(game.minecraftUsername ?? "");
    setMcMem(game.minecraftMemoryMb > 0 ? game.minecraftMemoryMb : 4096);
    setMcJavaPath(game.minecraftJavaPath ?? "");
    setMcJvm(game.minecraftJvmArgs ?? "");
    if (game.isMinecraft) {
      setMcInfo(null);
      setMcError(null);
      void reloadMcInfo();
    }
  }, [game.key]);

  useEffect(() => {
    if (!game.isMinecraft) return;
    return on("javaProgress", (p: JavaProgress) => {
      if (!p.major) return;
      setMcJavaProg(p);
      if (p.done || !p.active) {
        setMcJavaInstalling(false);
        void reloadMcInfo();
      }
    });
  }, [game.key, game.isMinecraft]);

  const installMcJava = async (major: number) => {
    if (mcJavaInstalling) return;
    setMcJavaInstalling(true);
    setMcJavaProg({ active: true, major, component: "", step: "Préparation…", percent: 0, done: false });
    try {
      await call<JavaListDto>("javaInstall", { major });
      props.onToast("success", `Java ${major} installé`, "Runtime officiel Mojang prêt pour Minecraft.");
      await reloadMcInfo();
    } catch (e: any) {
      props.onToast("error", `Installation de Java ${major} impossible`, e?.message);
      await reloadMcInfo();
    } finally {
      setMcJavaInstalling(false);
      setMcJavaProg(null);
    }
  };

  const cancelMcJava = () => {
    void call("javaCancel").catch(() => {});
  };

  const saveMc = async () => {
    setSavingMc(true);
    try {
      await props.onSaveMinecraft({ minecraftLaunchVersion: mcLaunch, minecraftUsername: mcUser.trim(), minecraftMemoryMb: mcMem, minecraftJavaPath: javaPathValid(mcJavaPath, mcJavas) ? mcJavaPath : "", minecraftJvmArgs: mcJvm.trim() });
    } finally {
      setSavingMc(false);
    }
  };

  const mcSel = mcInfo?.versions.find((v) => v.id === mcLaunch);
  const mcJavas = useMemo(() => {
    const seen = new Set<string>();
    return (mcInfo?.javaList ?? []).filter((j) => {
      const k = j.path.toLowerCase();
      if (seen.has(k)) return false;
      seen.add(k);
      return true;
    });
  }, [mcInfo]);
  const jvmPreset = JVM_PRESETS.find((p) => p.args === mcJvm.trim()) ?? (mcJvm.trim().length > 0 ? { id: "custom", label: "Personnalisé", args: "" } : JVM_PRESETS[0]);
  const ramWarn = !!mcInfo && mcInfo.systemRamMb > 0 && mcMem > mcInfo.systemRamMb;

  const saveGame = async () => {
    setSaving(true);
    try {
      await props.onSaveGame({
        launchModdedArgs: modded.trim(),
        launchVanillaArgs: vanilla.trim(),
        steamAppId: /^\d+$/.test(steamId.trim()) && parseInt(steamId.trim(), 10) > 0 ? parseInt(steamId.trim(), 10) : null,
        steamMode,
        profileRoot: profileRoot.trim()
      });
    } finally {
      setSaving(false);
    }
  };

  const saveKey = async (value: string) => {
    setSavingKey(true);
    try {
      await props.onSaveGeneral(settings.autoScan, value);
      setCfKey("");
    } finally {
      setSavingKey(false);
    }
  };

  const saveNexusKey = async (value: string) => {
    setNexusBusy("key");
    try {
      const st = await call<NexusStatus>("saveNexusKey", { key: value });
      setNexusStatus(st);
      setNexusKey("");
      await props.onRefreshState();
      props.onToast("success", value.trim().length > 0 ? "Clé API Nexus enregistrée" : "Clé API Nexus supprimée", st.message);
    } catch (e: any) {
      props.onToast("error", "Clé API Nexus refusée", e?.message);
      await refreshNexusStatus();
    } finally {
      setNexusBusy(null);
    }
  };

  const verifyNexusKey = async () => {
    setNexusBusy("verify");
    try {
      const st = await call<NexusStatus>("nexusVerifyKey");
      setNexusStatus(st);
      props.onToast("success", "Clé API Nexus valide", st.message);
    } catch (e: any) {
      props.onToast("error", "Clé API Nexus invalide", e?.message);
      await refreshNexusStatus();
    } finally {
      setNexusBusy(null);
    }
  };

  const registerNxm = async () => {
    setNexusBusy("protocol");
    try {
      const st = await call<NexusStatus>("nexusRegisterProtocol");
      setNexusStatus(st);
      if (st.protocol.isOurs) props.onToast("success", "Protocole nxm:// enregistré", st.message);
      else props.onToast("info", "Protocole nxm:// inchangé", st.message);
    } catch (e: any) {
      props.onToast("error", "Protocole nxm:// impossible", e?.message);
    } finally {
      setNexusBusy(null);
    }
  };

  const browse = async () => {
    const path = await props.onBrowseFolder();
    if (path !== null) setProfileRoot(path);
  };

  return (
    <div className="flex flex-col gap-4">
      {/* Jeu selectionne */}
      <div className="card p-5">
        <div className="flex items-start justify-between gap-4 mb-4">
          <div className="min-w-0">
            <div className="text-[14px] font-bold tracking-tight">{game.name}</div>
            <div className="text-[12px] text-muted mt-0.5 truncate font-mono" title={game.exe}>
              {game.exe}
            </div>
          </div>
          <div className="flex items-center gap-2 shrink-0">
            <button className="btn btn-sm" onClick={props.onOpenGameFolder}>
              <FolderOpen size={14} /> Dossier du jeu
            </button>
            <button className="btn btn-sm" onClick={props.onEditGame}>
              <Pencil size={14} /> Modifier le jeu
            </button>
          </div>
        </div>
        <div className="flex items-center gap-2 flex-wrap">
          <span className="badge bg-white/[0.05] text-ink-soft border border-line h-7 px-2.5">
            <Wrench size={12} /> {game.loaderName}
          </span>
          <span className="badge bg-white/[0.05] text-ink-soft border border-line h-7 px-2.5">Origine : {game.originLabel}</span>
          <span className="badge bg-white/[0.05] text-ink-soft border border-line h-7 px-2.5">Moteur : {game.engineLabel}</span>
          {game.community && (
            <span className="badge bg-white/[0.05] text-ink-soft border border-line h-7 px-2.5">
              {game.isMinecraft ? `Minecraft ${game.minecraftLoader} ${game.minecraftVersion}` : `Catalogue : ${game.community}`}
            </span>
          )}
          {!game.exeExists && (
            <span className="badge bg-danger/12 text-danger border border-danger/25 h-7 px-2.5">
              <AlertTriangle size={12} /> Exécutable introuvable
            </span>
          )}
          {game.antiCheat && (
            <span className="badge bg-warn/12 text-warn border border-warn/25 h-7 px-2.5">
              <ShieldAlert size={12} /> Anti-triche : {game.antiCheat}
            </span>
          )}
        </div>
      </div>

      <PriceSettingsCard settings={settings} onToast={props.onToast} onRefreshState={props.onRefreshState} />

      {game.isMinecraft && (
        <div className="card p-5">
          <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-faint mb-2 flex items-center gap-2">
            <Cpu size={13} /> Minecraft — lancement direct
          </div>
          <div className="text-[12px] text-muted leading-relaxed mb-4">
            KiwiHub lance Minecraft directement en Java avec la version choisie (Forge, NeoForge, Fabric, OptiFine ou vanilla). Le dossier du profil sert de dossier de jeu : les mods de{" "}
            <span className="font-mono text-[11px] text-ink-soft">mods/</span> sont chargés et les sauvegardes restent propres au profil.
          </div>
          {mcError && <div className="text-[12.5px] text-danger mb-2">{mcError}</div>}
          {!mcInfo ? (
            <div className="flex items-center gap-2 text-[12.5px] text-muted">
              <Spinner size={14} /> Lecture de .minecraft…
            </div>
          ) : (
            <>
              <div className="text-[11.5px] text-faint mb-3.5">
                Dossier : <span className="font-mono text-ink-soft">{mcInfo.mcDir}</span> · Java détecté : {mcInfo.javas.length > 0 ? mcInfo.javas.map((j) => "Java " + j).join(", ") : "aucun"}
                {mcInfo.systemRamMb > 0 ? ` · RAM système : ${Math.round(mcInfo.systemRamMb / 1024)} Go` : ""}
                {!mcInfo.mcDirExists && <span className="text-warn"> · versions introuvables (lance le launcher officiel au moins une fois)</span>}
              </div>
              <div className="grid grid-cols-1 md:grid-cols-[minmax(0,1fr)_150px_120px_auto] gap-3 items-end">
                <label className="block">
                  <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Version à lancer</div>
                  <select className="input" value={mcLaunch} onChange={(e) => setMcLaunch(e.target.value)}>
                    <option value="">— Choisir une version —</option>
                    {mcInfo.versions.some((v) => v.isModded) && (
                      <optgroup label="Versions moddées (Forge / NeoForge / Fabric / OptiFine)">
                        {mcInfo.versions
                          .filter((v) => v.isModded)
                          .map((v) => (
                            <option key={v.id} value={v.id}>
                              {v.id}
                              {v.mcVersion ? ` — MC ${v.mcVersion}` : ""}
                              {v.javaAvailable ? "" : ` (Java ${v.javaMajor} manquant)`}
                            </option>
                          ))}
                      </optgroup>
                    )}
                    <optgroup label="Versions vanilla">
                      {mcInfo.versions
                        .filter((v) => !v.isModded)
                        .map((v) => (
                          <option key={v.id} value={v.id}>
                            {v.id}
                            {v.javaAvailable ? "" : ` (Java ${v.javaMajor} manquant)`}
                          </option>
                        ))}
                    </optgroup>
                  </select>
                </label>
                <label className="block">
                  <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Pseudo (hors-ligne)</div>
                  <input className="input" value={mcUser} onChange={(e) => setMcUser(e.target.value)} placeholder={mcInfo.defaultUsername} maxLength={16} spellCheck={false} />
                </label>
                <label className="block">
                  <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Mémoire</div>
                  <select className="input" value={mcMem} onChange={(e) => setMcMem(parseInt(e.target.value, 10))}>
                    {Array.from(new Set([2048, 3072, 4096, 6144, 8192, 12288, 16384, mcMem])).sort((a, b) => a - b).map((m) => (
                      <option key={m} value={m}>
                        {m / 1024} Go
                      </option>
                    ))}
                  </select>
                </label>
                <button className="btn btn-primary h-9" onClick={() => void saveMc()} disabled={savingMc}>
                  {savingMc ? <Spinner size={14} /> : <Save size={14} />}
                  Enregistrer
                </button>
              </div>
              <div className="grid grid-cols-1 md:grid-cols-2 gap-3 mt-3 items-start">
                <label className="block">
                  <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Java utilisé</div>
                  <select className="input" value={javaPathValid(mcJavaPath, mcJavas) ? mcJavaPath : ""} onChange={(e) => setMcJavaPath(e.target.value)}>
                    <option value="">Automatique — Java requis par la version</option>
                    {mcJavas.map((j) => (
                      <option key={j.path} value={j.path}>
                        Java {j.major}
                        {j.version ? ` ${j.version}` : ""} — {j.source}
                        {j.managed ? " (KiwiHub)" : ""}
                      </option>
                    ))}
                  </select>
                </label>
                <div>
                  <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Arguments JVM (optionnel)</div>
                  <select
                    className="input"
                    value={jvmPreset.id}
                    onChange={(e) => {
                      const p = JVM_PRESETS.find((x) => x.id === e.target.value);
                      if (p) setMcJvm(p.args);
                    }}
                  >
                    {JVM_PRESETS.map((p) => (
                      <option key={p.id} value={p.id}>
                        {p.label}
                      </option>
                    ))}
                    {jvmPreset.id === "custom" && <option value="custom">Personnalisé</option>}
                  </select>
                  <input className="input font-mono text-[11.5px] mt-1.5" value={mcJvm} onChange={(e) => setMcJvm(e.target.value)} placeholder="ex. -XX:+UseG1GC -XX:MaxGCPauseMillis=50" spellCheck={false} />
                </div>
              </div>
              {ramWarn && (
                <div className="text-[11.5px] text-warn mt-2.5 flex items-center gap-1.5">
                  <AlertTriangle size={13} /> Mémoire demandée ({mcMem / 1024} Go) supérieure à la RAM système ({Math.round(mcInfo.systemRamMb / 1024)} Go) : réduis la mémoire.
                </div>
              )}
              {!mcLaunch ? (
                <div className="text-[11.5px] text-faint mt-3">
                  Sans version choisie, « Lancer moddé » te demandera d'en sélectionner une. Choisis une version Forge / NeoForge / Fabric / OptiFine pour charger les mods du profil.
                </div>
              ) : mcSel && !mcSel.javaAvailable ? (
                <div className="mt-3 rounded-[11px] border border-warn/25 bg-warn/[0.05] px-3 py-2.5 text-[11.5px] text-warn">
                  <div className="flex items-start gap-1.5">
                    <AlertTriangle size={13} className="mt-0.5 shrink-0" />
                    <span className="flex-1">
                      Java {mcSel.javaMajor} est requis pour « {mcSel.id} » et n'est pas installé (Java détecté : {mcInfo.javas.length > 0 ? mcInfo.javas.map((j) => "Java " + j).join(", ") : "aucun"}). Installe-le en un clic depuis le runtime officiel Mojang.
                    </span>
                    <button className="btn btn-primary btn-sm shrink-0" onClick={() => void installMcJava(mcSel.javaMajor)} disabled={mcJavaInstalling}>
                      {mcJavaInstalling ? <Spinner size={13} /> : <Coffee size={13} />}
                      Installer Java {mcSel.javaMajor} (Mojang)
                    </button>
                  </div>
                  {mcJavaInstalling && mcJavaProg && mcJavaProg.major === mcSel.javaMajor && (
                    <div className="mt-2.5">
                      <div className="h-1.5 rounded-full bg-white/[0.07] overflow-hidden">
                        <div className="h-full rounded-full bg-gradient-to-r from-[#86e05d] to-[#c9f7a3] transition-all duration-200" style={{ width: `${Math.max(4, Math.min(100, mcJavaProg.percent))}%` }} />
                      </div>
                      <div className="flex items-center justify-between gap-2 mt-1.5 text-[11px] text-muted">
                        <span className="truncate">{mcJavaProg.step}</span>
                        <span className="flex items-center gap-2 shrink-0">
                          <span className="font-semibold text-kiwi tabular-nums">{Math.round(mcJavaProg.percent)} %</span>
                          <button className="underline hover:text-ink" onClick={cancelMcJava}>Annuler</button>
                        </span>
                      </div>
                    </div>
                  )}
                </div>
              ) : mcSel && !mcSel.isModded ? (
                <div className="text-[11.5px] text-warn mt-3 flex items-start gap-1.5">
                  <AlertTriangle size={13} className="mt-0.5 shrink-0" />
                  « {mcSel.id} » est une version vanilla : les mods du profil ne seront pas chargés. Choisis une version moddée pour modder.
                </div>
              ) : mcSel ? (
                <div className="text-[11.5px] text-kiwi mt-3 flex items-center gap-1.5">
                  <Check size={13} /> {mcSel.loader}
                  {mcSel.mcVersion ? ` · MC ${mcSel.mcVersion}` : ""}
                  {game.minecraftVersion ? ` · catalogue filtré sur ${game.minecraftVersion}` : ""}. « Lancer sans mods » démarrera la version vanilla {mcSel.mcVersion || "correspondante"}.
                </div>
              ) : null}
              <div className="flex flex-wrap gap-2 mt-3.5 pt-3.5 border-t border-line">
                <button className="btn btn-sm" onClick={() => setLoaderOpen(true)} title="Installer Forge, NeoForge, Fabric ou Quilt pour une version de Minecraft (sources officielles)">
                  <Download size={13} /> Installer un loader…
                </button>
                <button className="btn btn-sm" onClick={() => setMigrationOpen(true)} disabled={!game.activeProfile} title="Créer une copie de ce profil avec les mêmes mods adaptés à une autre version de Minecraft / un autre loader">
                  <Layers size={13} /> Migrer ce profil…
                </button>
              </div>
              {!mcInfo.mcDirExists && <div className="text-[11.5px] text-faint mt-2">Astuce : « Installer un loader » nécessite au moins une version de Minecraft installée (lance le launcher officiel une fois).</div>}
            </>
          )}
        </div>
      )}

      <div className="grid grid-cols-1 xl:grid-cols-2 gap-4 items-start">
        {/* Lancement */}
        <div className="card p-5">
          <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-faint mb-3.5 flex items-center gap-2">
            <Rocket size={13} /> Lancement — {game.name}
          </div>
          {game.isMinecraft ? (
            <div className="text-[11.5px] text-faint mb-3 leading-relaxed">
              Minecraft est lancé directement en Java par KiwiHub : la version, Java, la mémoire et les arguments JVM se règlent dans la carte « Minecraft — lancement direct » ci-dessus. Steam et les options avancées du loader ne s'appliquent pas.
            </div>
          ) : (
            <>
              <div className="grid grid-cols-2 gap-3">
                <label className="block">
                  <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Steam</div>
                  <select className="input" value={steamMode} onChange={(e) => setSteamMode(parseInt(e.target.value, 10))}>
                    <option value={0}>Auto (détection automatique)</option>
                    <option value={1}>Toujours démarrer Steam</option>
                    <option value={2}>Jamais</option>
                  </select>
                </label>
                <label className="block">
                  <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Identifiant Steam (optionnel)</div>
                  <input className="input" value={steamId} onChange={(e) => setSteamId(e.target.value.replace(/[^\d]/g, ""))} placeholder="ex. 1326470" />
                </label>
              </div>
              <label className="block mt-3">
                <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Options avancées — lancement avec mods</div>
                <input className="input font-mono text-[12px]" value={modded} onChange={(e) => setModded(e.target.value)} placeholder="Auto (défaut du loader)" spellCheck={false} />
              </label>
              <label className="block mt-3">
                <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Options avancées — lancement sans mods</div>
                <input className="input font-mono text-[12px]" value={vanilla} onChange={(e) => setVanilla(e.target.value)} placeholder="Auto (défaut du loader)" spellCheck={false} />
              </label>
            </>
          )}
          <label className="block mt-3">
            <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Dossier des profils (vide = %APPDATA%\KiwiHub\profiles\&lt;jeu&gt;)</div>
            <div className="flex gap-2">
              <input className="input font-mono text-[12px] flex-1" value={profileRoot} onChange={(e) => setProfileRoot(e.target.value)} placeholder="Par défaut" spellCheck={false} />
              <button className="btn" onClick={browse}>
                Parcourir…
              </button>
            </div>
          </label>
          <div className="flex items-center justify-end mt-4">
            <button className="btn btn-primary" onClick={saveGame} disabled={saving}>
              {saving ? <Spinner size={14} /> : <Save size={15} />}
              Enregistrer ce jeu
            </button>
          </div>
        </div>

        <div className="flex flex-col gap-4">
          {/* Apparence */}
          <div className="card p-5" data-setting="appearance">
            <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-faint mb-3.5">Apparence</div>
            <div className="grid grid-cols-1 md:grid-cols-3 gap-3 text-[12.5px]">
              <label className="flex flex-col gap-1">Thème
                <select className="input h-8" value={appearance.theme || "dark"} onChange={(e) => setApp({ theme: e.target.value })}>
                  <option value="dark">Sombre</option><option value="light">Clair</option>
                </select>
              </label>
              <label className="flex flex-col gap-1">Taille du texte
                <select className="input h-8" value={appearance.fontSize || "normal"} onChange={(e) => setApp({ fontSize: e.target.value })}>
                  <option value="small">Petite</option><option value="normal">Normale</option><option value="large">Grande</option>
                </select>
              </label>
              <label className="flex flex-col gap-1">Densité de liste
                <select className="input h-8" value={appearance.density || "normal"} onChange={(e) => setApp({ density: e.target.value })}>
                  <option value="normal">Normale</option><option value="compact">Compacte</option>
                </select>
              </label>
            </div>
          </div>
          {/* General */}
          <div className="card p-5">
            <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-faint mb-3.5">Général</div>
            <div className="flex items-center justify-between gap-4 py-1.5">
              <div>
                <div className="text-[13px] font-semibold">Rechercher les jeux au démarrage</div>
                <div className="text-[11.5px] text-muted mt-0.5">Scan des launchers et des disques en arrière-plan ; les nouveaux jeux moddables sont proposés avant ajout.</div>
              </div>
              <Toggle checked={settings.autoScan} onChange={(v) => void props.onSaveGeneral(v)} />
            </div>
            <div className="border-t border-line my-3.5" />
            <div className="flex items-center justify-between gap-4 py-1.5" data-setting="autoCheckUpdates">
              <div>
                <div className="text-[13px] font-semibold">Vérifier les mises à jour au démarrage</div>
                <div className="text-[11.5px] text-muted mt-0.5">Vérification silencieuse des mises à jour du profil actif au démarrage ; aucun téléchargement ni installation automatique, aucune télémétrie.</div>
              </div>
              <Toggle checked={settings.autoCheckUpdates} onChange={(v) => void props.onSaveGeneral(settings.autoScan, undefined, v)} />
            </div>
            <div className="border-t border-line my-3.5" />
            <div className="flex items-center justify-between gap-4 py-1.5" data-setting="autoCheckAppUpdates">
              <div>
                <div className="text-[13px] font-semibold">Vérifier les mises à jour de KiwiHub au démarrage</div>
                <div className="text-[11.5px] text-muted mt-0.5">Recherche silencieuse sur les releases GitHub officielles (canal stable, sans jeton) au plus une fois par 24 h ; aucune installation automatique, aucune télémétrie.</div>
              </div>
              <Toggle checked={settings.autoCheckAppUpdates} onChange={(v) => void props.onSaveGeneral(settings.autoScan, undefined, undefined, v)} />
            </div>
            <div className="border-t border-line my-3.5" />
            <div className="text-[13px] font-semibold flex items-center gap-1.5">
              <KeyRound size={13} /> Clé API CurseForge
            </div>
            <div className="text-[11.5px] text-muted mt-1 leading-relaxed">
              Chiffrée par DPAPI (utilisateur Windows) dans <span className="font-mono text-[11px] text-ink-soft">secrets\curseforge.dpapi</span>, jamais en clair dans settings.json ni dans les logs.
              {settings.cfKeySet ? " Une clé est enregistrée." : " Aucune clé enregistrée."}
            </div>
            <div className="flex gap-2 mt-3">
              <div className="relative flex-1">
                <input
                  type={showKey ? "text" : "password"}
                  className="input pr-9 font-mono text-[12px]"
                  value={cfKey}
                  onChange={(e) => setCfKey(e.target.value)}
                  placeholder={settings.cfKeySet ? "•••••• (clé enregistrée)" : "Colle ta clé API ici"}
                  spellCheck={false}
                  autoComplete="off"
                />
                <button className="absolute right-2.5 top-1/2 -translate-y-1/2 text-faint hover:text-ink" onClick={() => setShowKey((v) => !v)} title={showKey ? "Masquer" : "Afficher"}>
                  {showKey ? <EyeOff size={14} /> : <Eye size={14} />}
                </button>
              </div>
              <button className="btn btn-primary" disabled={cfKey.trim().length === 0 || savingKey} onClick={() => void saveKey(cfKey.trim())}>
                {savingKey ? <Spinner size={14} /> : <Save size={14} />}
                Enregistrer
              </button>
              {settings.cfKeySet && (
                <button className="btn btn-danger" disabled={savingKey} onClick={() => void saveKey("")}>
                  Supprimer
                </button>
              )}
            </div>
          </div>

          {/* Nexus Mods */}
          <div className="card p-5" data-card="nexus">
            <div className="text-[13px] font-semibold flex items-center gap-1.5">
              <KeyRound size={13} /> Nexus Mods
            </div>
            <div className="text-[11.5px] text-muted mt-1 leading-relaxed">
              La clé API Nexus est chiffrée par DPAPI (utilisateur Windows) dans <span className="font-mono text-[11px] text-ink-soft">secrets\nexus.dpapi</span>, jamais en clair dans settings.json ni dans les logs.
              {settings.nexusKeySet || nexusStatus?.keySet ? " Une clé est enregistrée." : " Aucune clé enregistrée."}
            </div>
            {(nexusStatus?.message || settings.nexusKeyState === "valid" || settings.nexusKeyState === "invalid") && (
              <div className={cn("text-[11.5px] mt-1.5", settings.nexusKeyState === "invalid" || nexusStatus?.keyState === "invalid" ? "text-danger" : "text-kiwi")}>
                {nexusStatus?.message || (settings.nexusKeyState === "valid" ? "Clé API Nexus valide." : "Clé API Nexus invalide.")}
              </div>
            )}
            <div className="flex gap-2 mt-3">
              <div className="relative flex-1">
                <input
                  type={showNexusKey ? "text" : "password"}
                  className="input pr-9 font-mono text-[12px]"
                  value={nexusKey}
                  onChange={(e) => setNexusKey(e.target.value)}
                  placeholder={settings.nexusKeySet ? "(clé enregistrée)" : "Colle ta clé API Nexus ici"}
                  spellCheck={false}
                  autoComplete="off"
                />
                <button className="absolute right-2.5 top-1/2 -translate-y-1/2 text-faint hover:text-ink" onClick={() => setShowNexusKey((v) => !v)} title={showNexusKey ? "Masquer" : "Afficher"}>
                  {showNexusKey ? <EyeOff size={14} /> : <Eye size={14} />}
                </button>
              </div>
              <button className="btn btn-primary" disabled={nexusKey.trim().length === 0 || nexusBusy != null} onClick={() => void saveNexusKey(nexusKey.trim())}>
                {nexusBusy === "key" ? <Spinner size={14} /> : <Save size={14} />}
                Enregistrer
              </button>
              {settings.nexusKeySet && (
                <button className="btn btn-danger" disabled={nexusBusy != null} onClick={() => void saveNexusKey("")}>
                  Supprimer
                </button>
              )}
            </div>
            {settings.nexusKeySet && (
              <button className="btn btn-sm mt-2" disabled={nexusBusy != null} onClick={() => void verifyNexusKey()}>
                {nexusBusy === "verify" ? <Spinner size={13} /> : <ShieldAlert size={13} />}
                Vérifier la clé
              </button>
            )}
            <div className="text-[11.5px] text-muted mt-3 leading-relaxed">
              {nexusStatus?.downloadMode === "direct"
                ? "Téléchargement direct disponible lors du dernier essai (le statut Premium n'est pas affirmé : un fichier à téléchargement direct peut aussi fonctionner sans clé)."
                : nexusStatus?.downloadMode === "nxm"
                  ? "Téléchargement direct indisponible (403) : KiwiHub bascule sur les liens nxm://."
                  : "Téléchargement Nexus : essai sans clé au moment du téléchargement ; si 403, KiwiHub bascule sur nxm:// (aucun statut Premium affiché sans certitude)."}
            </div>
            <div className="border-t border-line my-3" />
            <div className="text-[11.5px] text-muted leading-relaxed">
              Protocole nxm:// : {nexusStatus?.protocol.isOurs
                ? "KiwiHub est enregistré comme gestionnaire."
                : nexusStatus?.protocol.registered
                  ? `Déjà utilisé par ${nexusStatus.protocol.handler} — KiwiHub ne le remplace pas sans confirmation native.`
                  : "aucun gestionnaire enregistré."}
            </div>
            <button className="btn btn-sm mt-2" disabled={nexusBusy != null || !!(nexusStatus?.protocol.isOurs)} onClick={() => void registerNxm()}>
              {nexusBusy === "protocol" ? <Spinner size={13} /> : <ExternalLink size={13} />}
              Utiliser KiwiHub pour les liens nxm://
            </button>
            {nexusStatus?.quota && (nexusStatus.quota.dailyRemaining != null || nexusStatus.quota.hourlyRemaining != null) && (
              <div className="text-[11px] text-faint mt-2.5">
                Quota Nexus : {nexusStatus.quota.dailyRemaining != null ? `${nexusStatus.quota.dailyRemaining} requêtes/jour restantes` : ""}
                {nexusStatus.quota.hourlyRemaining != null ? `${nexusStatus.quota.dailyRemaining != null ? " · " : ""}${nexusStatus.quota.hourlyRemaining} requêtes/heure restantes` : ""}
              </div>
            )}
          </div>

          {/* Outils */}
          <div className="card p-5">
            <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-faint mb-3.5 flex items-center gap-2">
              <img src={banane.inappEngrenage} alt="" draggable={false} data-asset="settings-tools" className="w-[18px] h-[18px] object-contain select-none" /> Outils & maintenance
            </div>
            <div className="grid grid-cols-2 gap-2">
              <button className="btn justify-start" onClick={props.onRestoreInjection} title="Retirer l'injection Doorstop du dossier du jeu et restaurer les fichiers d'origine">
                <RotateCcw size={15} /> Restaurer le dossier du jeu
              </button>
              <button className="btn justify-start" onClick={props.onCleanInterop} title="Supprimer BepInEx\interop du profil (régénéré au prochain lancement)">
                <Trash2 size={15} /> Supprimer BepInEx\interop
              </button>
              <button className="btn justify-start" onClick={props.onOpenLog}>
                <FileArchive size={15} /> Ouvrir le journal
              </button>
              <button className="btn justify-start" onClick={props.onOpenDataFolder}>
                <FolderOpen size={15} /> Dossier des données
              </button>
              <button className="btn justify-start" onClick={() => void exportDiag()} title="Créer un .zip : journal, réglages sans clé API, Java, versions et logs récents">
                <FileArchive size={15} /> Rapport de diagnostic
              </button>
              <button className="btn justify-start" onClick={() => setTrashOpen(true)} title="Restaurer un profil ou un mod supprimé (conservé 7 jours)">
                <ArchiveRestore size={15} /> Corbeille{stats && stats.trashCount > 0 ? ` (${stats.trashCount})` : ""}
              </button>
            </div>
            <div className="text-[11.5px] text-faint mt-3.5 leading-relaxed">
              Les écritures dans le dossier du jeu sont sauvegardées et réversibles via « Restaurer le dossier du jeu ». Les sauvegardes du jeu ne sont jamais touchées. Les mods et profils supprimés passent par la corbeille KiwiHub (7 jours).
            </div>
          </div>

          {/* Modules */}
          {props.modules && props.onSetModuleEnabled && (
            <ModulesSettingsCard modules={props.modules} onSetModuleEnabled={props.onSetModuleEnabled} webPrefs={props.webPrefs} onSaveWebPrivacy={props.onSaveWebPrivacy} />
          )}

          {/* Espace disque & entretien */}
          <div className="card p-5">
            <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-faint mb-3.5 flex items-center gap-2">
              <img src={banane.inappDossier} alt="" draggable={false} data-asset="settings-disk" className="w-[18px] h-[18px] object-contain select-none" /> Espace disque & entretien
            </div>
            {!stats ? (
              <div className="flex items-center gap-2 text-[12.5px] text-muted">
                <Spinner size={14} /> Analyse du stockage…
              </div>
            ) : (
              <>
                <div className="grid grid-cols-1 sm:grid-cols-2 gap-2 text-[12px]">
                  <StatRow label="Cache des catalogues" value={fmtSize(stats.catalogCacheBytes)} />
                  <StatRow label="Cache WebView2" value={fmtSize(stats.webView2Bytes ?? 0)} />
                  <StatRow label="Corbeille KiwiHub" value={`${stats.trashCount} élément${stats.trashCount > 1 ? "s" : ""} · ${fmtSize(stats.trashBytes)}`} />
                  <StatRow label="Backups d'injection" value={`${stats.oldBackups} ancien${stats.oldBackups > 1 ? "s" : ""} · ${fmtSize(stats.backupsBytes)}`} />
                  <StatRow label="Profils (mods + configs)" value={fmtSize(stats.profilesBytes)} />
                  <StatRow label="Journal" value={fmtSize(stats.logBytes)} />
                  <StatRow label="Contenu" value={`${stats.games} jeu(x) · ${stats.profiles} profil(s) · ${stats.installedMods} mod(s)`} />
                </div>
                <div className="flex flex-wrap gap-2 mt-3.5">
                  <button className="btn btn-sm" disabled={busyClean != null || stats.catalogCacheBytes === 0} onClick={() => void clean("cache")}>
                    {busyClean === "cache" ? <Spinner size={13} /> : <Trash2 size={13} />} Vider le cache des catalogues
                  </button>
                  <button className="btn btn-sm" disabled={busyClean != null || (stats.webView2Bytes ?? 0) === 0} onClick={() => void clean("webview2")} title="Supprime le cache disque du navigateur intégré (sans toucher aux réglages, profils ni localStorage)">
                    {busyClean === "webview2" ? <Spinner size={13} /> : <Trash2 size={13} />} Vider le cache WebView2
                  </button>
                  <button className="btn btn-sm" disabled={busyClean != null || stats.trashCount === 0} onClick={() => void clean("trash")}>
                    {busyClean === "trash" ? <Spinner size={13} /> : <Trash2 size={13} />} Vider la corbeille
                  </button>
                  <button className="btn btn-sm" disabled={busyClean != null || stats.oldBackups === 0} onClick={() => void clean("backups")} title="Supprime les anciens backups d'injection en gardant le plus récent par jeu">
                    {busyClean === "backups" ? <Spinner size={13} /> : <Trash2 size={13} />} Nettoyer les anciens backups
                  </button>
                </div>
                <div className="text-[11.5px] text-faint mt-3 leading-relaxed">
                  Le cache des catalogues et les anciens backups peuvent être supprimés sans risque (re-téléchargés ou recréés au besoin) ; le dernier backup par jeu est toujours conservé. Le cache WebView2 (navigateur intégré) est vidé sans redémarrer KiwiHub, sans toucher aux réglages, aux profils ni au localStorage.
                </div>
              </>
            )}
          </div>

          {/* A propos */}
          <div className="card p-5" data-about>
            <div className="flex items-start gap-4">
              <div className="flex items-center gap-3 shrink-0">
                <img src={banane.badgeBouclier} alt="" draggable={false} data-asset="about-badge" className="w-[46px] h-[46px] object-contain select-none" />
                <img src={banane.charSalut} alt="" draggable={false} data-asset="about-mascot" className="hidden sm:block w-[62px] h-[62px] object-contain select-none -my-1" />
              </div>
              <div className="min-w-0 flex-1">
                <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-faint mb-2 flex items-center gap-2">
                  KiwiHub {settings.version}
                  <img src={banane.miniBananes} alt="" draggable={false} data-asset="about-divider" className="h-[14px] w-auto object-contain opacity-90 select-none" />
                </div>
                <div className="text-[12.5px] text-muted leading-relaxed space-y-1.5">
                  <div>
                    Données : <span className="font-mono text-[11.5px] text-ink-soft">{settings.dataRoot}</span>
                  </div>
                  <div>
                    Moteur : C# .NET 10 + interface web embarquée (WebView2) · aucune donnée envoyée ailleurs que vers les API des catalogues.
                  </div>
                  <div className="flex items-center gap-2 flex-wrap pt-1">
                    <span className="kbd">Ctrl+K</span> palette de commandes
                    <span className="kbd ml-2">Ctrl+F</span> recherche
                    <span className="kbd ml-2">F5</span> rafraîchir
                    <span className="kbd ml-2">Échap</span> fermer
                  </div>
                </div>
              </div>
            </div>
          </div>
        </div>
      </div>

      {loaderOpen && mcInfo && <LoaderModal mcInfo={mcInfo} onClose={() => setLoaderOpen(false)} onInstalled={() => reloadMcInfo()} onToast={props.onToast} />}
      {migrationOpen && mcInfo && (
        <MigrationModal
          mcInfo={mcInfo}
          game={game}
          onClose={() => setMigrationOpen(false)}
          onCreated={async () => {
            await props.onRefreshState();
            await reloadMcInfo();
          }}
          onToast={props.onToast}
        />
      )}

      {trashOpen && (
        <TrashModal
          onClose={() => setTrashOpen(false)}
          onToast={props.onToast}
          onChanged={async () => {
            await props.onRefreshState();
            await loadStats();
          }}
        />
      )}
    </div>
  );
}

function StatRow({ label, value }: { label: string; value: string }) {
  return (
    <div className="rounded-[10px] border border-line bg-white/[0.02] px-3 py-2 flex items-center justify-between gap-2">
      <span className="text-muted truncate">{label}</span>
      <span className="font-semibold text-ink-soft tabular-nums text-right">{value}</span>
    </div>
  );
}

function TrashModal({ onClose, onToast, onChanged }: { onClose: () => void; onToast: (kind: "success" | "error" | "info", title: string, message?: string) => void; onChanged: () => Promise<void> | void }) {
  const [trash, setTrash] = useState<TrashList | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [confirmEmpty, setConfirmEmpty] = useState(false);

  const load = useCallback(async () => {
    try {
      setTrash(await call<TrashList>("trashList"));
    } catch (e: any) {
      onToast("error", "Corbeille indisponible", e?.message);
    }
  }, [onToast]);

  useEffect(() => {
    void load();
  }, [load]);

  const restore = async (id: string) => {
    if (busy) return;
    setBusy(id);
    try {
      const r = await call<TrashRestoreResult>("trashRestore", { id });
      setTrash(r.trash);
      onToast("success", "Restauré", r.message);
      await onChanged();
    } catch (e: any) {
      onToast("error", "Restauration impossible", e?.message);
    } finally {
      setBusy(null);
    }
  };

  const empty = async () => {
    setConfirmEmpty(false);
    try {
      setTrash(await call<TrashList>("trashEmpty"));
      onToast("info", "Corbeille vidée");
      await onChanged();
    } catch (e: any) {
      onToast("error", "Corbeille", e?.message);
    }
  };

  return (
    <>
      <Modal
        title="Corbeille KiwiHub"
        subtitle="Les profils et mods supprimés sont conservés 7 jours et restaurables en un clic."
        width={620}
        onClose={onClose}
        footer={
          <>
            <button className="btn" onClick={onClose}>
              Fermer
            </button>
            <button className="btn btn-danger" disabled={!trash || trash.entries.length === 0} onClick={() => setConfirmEmpty(true)}>
              <Trash2 size={14} /> Vider la corbeille
            </button>
          </>
        }
      >
        {!trash ? (
          <div className="flex items-center gap-2 text-[12.5px] text-muted py-4">
            <Spinner size={14} /> Lecture de la corbeille…
          </div>
        ) : trash.entries.length === 0 ? (
          <div className="text-[12.5px] text-muted text-center py-6">La corbeille est vide.</div>
        ) : (
          <div className="flex flex-col gap-2">
            {trash.entries.map((e) => (
              <div key={e.id} className="rounded-[12px] border border-line bg-white/[0.02] px-3.5 py-2.5 flex items-center gap-3">
                <span className={cn("badge border h-6 px-2 shrink-0", e.kind === "profile" ? "bg-info/12 text-info border-info/25" : "bg-kiwi/10 text-kiwi border-kiwi/20")}>{e.kind === "profile" ? "Profil" : "Mod"}</span>
                <div className="min-w-0 flex-1">
                  <div className="text-[12.5px] font-semibold truncate">{e.label}</div>
                  <div className="text-[11px] text-faint mt-0.5">
                    {fmtDate(e.createdAtUtc)} · {fmtSize(e.size)}
                  </div>
                </div>
                <button className="btn btn-sm shrink-0" disabled={busy != null} onClick={() => void restore(e.id)} title="Restaurer cet élément">
                  {busy === e.id ? <Spinner size={13} /> : <ArchiveRestore size={13} />} Restaurer
                </button>
              </div>
            ))}
          </div>
        )}
      </Modal>
      {confirmEmpty && (
        <ConfirmModal
          title="Vider la corbeille ?"
          message="Les profils et mods supprimés ne pourront plus être restaurés."
          confirmLabel="Vider"
          danger
          onCancel={() => setConfirmEmpty(false)}
          onConfirm={() => void empty()}
        />
      )}
    </>
  );
}

// ---------------------------------------------------------------------------
// Catalogue de jeux (communautes Thunderstore)
// ---------------------------------------------------------------------------

const GAME_COLORS = ["from-[#a8ee7c] to-[#3fbf8f]", "from-[#ffd23f] to-[#ff9f43]", "from-[#6cb6ff] to-[#7c6cff]", "from-[#ff8fb1] to-[#ff6b6b]", "from-[#5eead4] to-[#38bdf8]", "from-[#c4b5fd] to-[#8b5cf6]"];

function GameAvatar({ name, size = 42 }: { name: string; size?: number }) {
  let h = 0;
  for (let i = 0; i < name.length; i++) h = (h * 31 + name.charCodeAt(i)) >>> 0;
  return (
    <span className={`inline-flex items-center justify-center rounded-[12px] bg-gradient-to-br ${GAME_COLORS[h % GAME_COLORS.length]} text-black/70 font-extrabold shrink-0`} style={{ width: size, height: size, fontSize: Math.round(size * 0.42) }}>
      {(name || "?").trim().charAt(0).toUpperCase()}
    </span>
  );
}

export function GamesCatalogPage({ configuredGames, onAdd, onEdit }: { configuredGames: GameInfo[]; onAdd: (prefill: { name: string; community: string }) => void; onEdit: (key: string) => void }) {
  const [items, setItems] = useState<GameCatalogItem[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [q, setQ] = useState("");
  const [onlyAvailable, setOnlyAvailable] = useState(false);
  const [limit, setLimit] = useState(60);

  useEffect(() => {
    call<GameCatalogDto>("gameCatalog")
      .then((r) => setItems(r.items))
      .catch((e) => setError(e?.message ?? "Erreur"));
  }, []);

  const configuredByCommunity = useMemo(() => {
    const map = new Map<string, string>();
    for (const g of configuredGames) if (!g.isMinecraft && g.community) map.set(g.community.toLowerCase(), g.key);
    return map;
  }, [configuredGames]);

  const filtered = useMemo(() => {
    if (!items) return [];
    const t = Fold(q).trim();
    return items.filter((c) => {
      const key = configuredByCommunity.get(c.identifier.toLowerCase());
      if (onlyAvailable && !key) return false;
      if (t && !Fold(c.name).includes(t) && !c.identifier.includes(t)) return false;
      return true;
    });
  }, [items, q, onlyAvailable, configuredByCommunity]);

  useEffect(() => {
    setLimit(60);
  }, [q, onlyAvailable]);

  if (error) {
    return (
      <div className="card">
        <EmptyState pose={6} title="Catalogue de jeux indisponible" text={error} />
      </div>
    );
  }

  return (
    <div className="flex flex-col gap-4">
      <div className="card px-4 py-3.5 flex items-center gap-3">
        <div className="w-9 h-9 rounded-[11px] bg-kiwi/10 border border-kiwi/20 text-kiwi flex items-center justify-center shrink-0">
          <Gamepad2 size={17} />
        </div>
        <div className="min-w-0 flex-1">
          <div className="text-[13px] font-semibold">Tous les jeux couverts par Thunderstore</div>
          <div className="text-[12px] text-muted mt-0.5">
            Choisis un jeu pour l'ajouter à KiwiHub (nom et catalogue pré-remplis, il reste à indiquer l'exécutable) ou modifie-le s'il est déjà configuré.
          </div>
        </div>
        {items && (
          <span className="badge bg-white/[0.05] text-muted border border-line h-7 px-2.5 shrink-0">
            {filtered.length} / {items.length} jeux
          </span>
        )}
      </div>

      <div className="flex items-center gap-2.5 flex-wrap">
        <div className="relative flex-1 min-w-[260px]">
          <Search size={15} className="absolute left-3 top-1/2 -translate-y-1/2 text-faint pointer-events-none" />
          <input value={q} onChange={(e) => setQ(e.target.value)} placeholder="Rechercher un jeu (ex. Valheim, Lethal Company, Schedule I…)" className="input pl-9 pr-9" spellCheck={false} />
          {q.length > 0 && (
            <button className="absolute right-2.5 top-1/2 -translate-y-1/2 text-faint hover:text-ink" onClick={() => setQ("")} title="Effacer">
              <X size={14} />
            </button>
          )}
        </div>
        <button className={cn("chip h-8", onlyAvailable && "chip-on")} onClick={() => setOnlyAvailable((v) => !v)}>
          Déjà configurés
        </button>
      </div>

      {!items ? (
        <div className="grid grid-cols-1 md:grid-cols-2 xl:grid-cols-3 gap-3">
          {Array.from({ length: 9 }).map((_, i) => (
            <div key={i} className="row-item p-3.5 flex items-center gap-3 h-[86px]">
              <div className="skeleton w-[42px] h-[42px] rounded-[12px]" />
              <div className="flex-1 space-y-2">
                <div className="skeleton h-3.5 w-2/3" />
                <div className="skeleton h-3 w-1/3" />
              </div>
            </div>
          ))}
        </div>
      ) : filtered.length === 0 ? (
        <div className="card">
          <EmptyState pose={2} title="Aucun jeu trouvé" text="Essaie un autre nom ou désactive le filtre « Déjà configurés »." />
        </div>
      ) : (
        <>
          <div className="grid grid-cols-1 md:grid-cols-2 xl:grid-cols-3 gap-3">
            {filtered.slice(0, limit).map((c) => {
              const key = configuredByCommunity.get(c.identifier.toLowerCase());
              return (
                <div key={c.identifier} className={cn("card p-3.5 flex items-center gap-3 transition-colors", key && "border-kiwi/30 bg-kiwi/[0.03]")}>
                  <GameAvatar name={c.name} size={42} />
                  <div className="min-w-0 flex-1">
                    <div className="flex items-center gap-2">
                      <span className="text-[13px] font-bold truncate">{c.name}</span>
                      {key && <span className="badge bg-kiwi/15 text-kiwi border border-kiwi/25 shrink-0">Configuré</span>}
                    </div>
                    <div className="text-[11px] text-faint font-mono truncate mt-0.5">{c.identifier}</div>
                  </div>
                  {key ? (
                    <button className="btn btn-sm shrink-0" onClick={() => onEdit(key)}>
                      <Pencil size={13} /> Modifier
                    </button>
                  ) : (
                    <button className="btn btn-sm btn-primary shrink-0" onClick={() => onAdd({ name: c.name, community: c.identifier })}>
                      <Plus size={13} /> Ajouter
                    </button>
                  )}
                </div>
              );
            })}
          </div>
          {filtered.length > limit && (
            <div className="flex justify-center pt-1">
              <button className="btn" onClick={() => setLimit((v) => v + 60)}>
                Afficher plus ({filtered.length - limit} restants)
              </button>
            </div>
          )}
        </>
      )}
    </div>
  );
}

// Types importes pour eviter les avertissements d'export inutilise
export type { GameFields };
