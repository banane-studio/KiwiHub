import { useEffect, useMemo, useRef, useState } from "react";
import {
  AlertCircle,
  AlertTriangle,
  Check,
  ChevronDown,
  Command,
  Download,
  FolderOpen,
  HelpCircle,
  Loader2,
  Plus,
  Radar,
  Search,
  Sparkles,
  X
} from "lucide-react";
import { banane } from "./banane";
import { call } from "./bridge";
import type { AppState, CommunityOption, DetectedGameInfo, GameFields, GameInfo, InstallProgress, NexusGamesPayload, ScanCandidatesPayload, ScanProgress, SourceInfo } from "./types";
import { Checkbox, EmptyState, Field, ModIcon, Modal, PoseImg, Spinner, cn, Fold, fmtDate, fmtDateShort, fmtNum, sourceStyle } from "./lib";

// ---------------------------------------------------------------------------
// Toasts + progression
// ---------------------------------------------------------------------------

export interface ToastItem {
  id: number;
  kind: "success" | "error" | "info" | "warning";
  title: string;
  message?: string;
}

export function Toasts({ items, onDismiss }: { items: ToastItem[]; onDismiss: (id: number) => void }) {
  return (
    <div className="fixed top-4 right-4 z-[90] flex flex-col gap-2 w-[340px] pointer-events-none">
      {items.map((t) => (
        <div
          key={t.id}
          className={cn(
            "anim-toast pointer-events-auto rounded-[13px] border px-3.5 py-3 flex items-start gap-2.5 shadow-2xl shadow-black/50 backdrop-blur",
            t.kind === "success" ? "border-kiwi/30" : t.kind === "error" ? "border-danger/35" : t.kind === "warning" ? "border-warn/35" : "border-line",
            "bg-[#151a24]/95"
          )}
        >
          <img
            src={t.kind === "success" ? banane.inappCheck : t.kind === "error" ? banane.inappCroix : t.kind === "warning" ? banane.stickerGene : banane.inappCloche}
            alt=""
            draggable={false}
            data-asset={`toast-${t.kind}`}
            className="w-[24px] h-[24px] object-contain shrink-0 -mt-0.5 select-none"
          />
          <div className="min-w-0 flex-1">
            <div className="text-[12.5px] font-bold leading-snug">{t.title}</div>
            {t.message && <div className="text-[12px] text-muted mt-0.5 leading-relaxed break-words whitespace-pre-line">{t.message}</div>}
          </div>
          <button className="text-faint hover:text-ink -mr-1 -mt-0.5" onClick={() => onDismiss(t.id)}>
            <X size={14} />
          </button>
        </div>
      ))}
    </div>
  );
}

export function ProgressCard({ progress, updates }: { progress: InstallProgress | null; updates: { active: boolean; text?: string } | null }) {
  const showInstall = !!progress?.active;
  const showUpdates = !showInstall && !!updates?.active;
  if (!showInstall && !showUpdates) return null;
  return (
    <div className="fixed bottom-5 right-5 z-[70] w-[330px] rounded-[15px] border border-line bg-[#141922]/95 backdrop-blur p-4 shadow-2xl shadow-black/55 anim-pop">
      {showInstall ? (
        <>
          <div className="flex items-center gap-2.5">
            <Spinner size={15} className="text-kiwi" />
            <div className="min-w-0 flex-1">
              <div className="text-[12.5px] font-bold truncate">{progress?.title || "Installation"}</div>
              <div className="text-[11.5px] text-muted truncate">{progress?.mod}</div>
            </div>
            <span className="text-[12px] font-bold text-kiwi tabular-nums">{Math.round(progress?.percent ?? 0)} %</span>
          </div>
          <div className="h-1.5 rounded-full bg-white/[0.07] mt-3 overflow-hidden">
            <div
              className="h-full rounded-full bg-gradient-to-r from-[#86e05d] to-[#c9f7a3] transition-all duration-200"
              style={{ width: `${Math.max(4, Math.min(100, progress?.percent ?? 0))}%` }}
            />
          </div>
          <div className="text-[11.5px] text-faint mt-2 truncate">{progress?.step}</div>
        </>
      ) : (
        <div className="flex items-center gap-2.5 text-[12.5px]">
          <Spinner size={15} className="text-kiwi" />
          <span className="truncate">{updates?.text || "Vérification des mises à jour…"}</span>
        </div>
      )}
    </div>
  );
}

// ---------------------------------------------------------------------------
// Confirmations / saisie
// ---------------------------------------------------------------------------

export function ConfirmModal({
  title,
  message,
  confirmLabel = "Confirmer",
  cancelLabel = "Annuler",
  danger,
  busy,
  onCancel,
  onConfirm
}: {
  title: string;
  message: string;
  confirmLabel?: string;
  cancelLabel?: string;
  danger?: boolean;
  busy?: boolean;
  onCancel: () => void;
  onConfirm: () => void;
}) {
  return (
    <Modal
      title={title}
      width={480}
      onClose={onCancel}
      hideClose={busy}
      icon={
        <div className={cn("w-9 h-9 rounded-[11px] flex items-center justify-center shrink-0 border", danger ? "bg-danger/10 border-danger/25 text-danger" : "bg-kiwi/10 border-kiwi/20 text-kiwi")}>
          {danger ? <AlertTriangle size={17} /> : <HelpCircle size={17} />}
        </div>
      }
      footer={
        <>
          <button className="btn" onClick={onCancel} disabled={busy}>
            {cancelLabel}
          </button>
          <button className={cn("btn", danger ? "btn-danger" : "btn-primary")} onClick={onConfirm} disabled={busy}>
            {busy && <Spinner size={14} />}
            {confirmLabel}
          </button>
        </>
      }
    >
      <div className="text-[13px] text-ink-soft leading-relaxed whitespace-pre-line break-words">{message}</div>
    </Modal>
  );
}

export function PromptModal({
  title,
  label,
  initial = "",
  hint,
  confirmLabel = "Valider",
  onCancel,
  onSubmit
}: {
  title: string;
  label: string;
  initial?: string;
  hint?: string;
  confirmLabel?: string;
  onCancel: () => void;
  onSubmit: (value: string) => Promise<void> | void;
}) {
  const [value, setValue] = useState(initial);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const inputRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    const t = setTimeout(() => {
      inputRef.current?.focus();
      inputRef.current?.select();
    }, 40);
    return () => clearTimeout(t);
  }, []);

  const submit = async () => {
    if (busy) return;
    setBusy(true);
    setError(null);
    try {
      await onSubmit(value);
    } catch (e: any) {
      setError(e?.message ?? "Erreur");
    } finally {
      setBusy(false);
    }
  };

  return (
    <Modal
      title={title}
      width={440}
      onClose={onCancel}
      hideClose={busy}
      footer={
        <>
          <button className="btn" onClick={onCancel} disabled={busy}>
            Annuler
          </button>
          <button className="btn btn-primary" onClick={submit} disabled={busy || value.trim().length === 0}>
            {busy && <Spinner size={14} />}
            {confirmLabel}
          </button>
        </>
      }
    >
      <div className="text-[12.5px] text-ink-soft mb-2 font-semibold">{label}</div>
      <input
        ref={inputRef}
        className="input"
        value={value}
        onChange={(e) => {
          setValue(e.target.value);
          setError(null);
        }}
        onKeyDown={(e) => {
          if (e.key === "Enter") void submit();
        }}
        spellCheck={false}
      />
      {error && <div className="text-[12px] text-danger mt-2">{error}</div>}
      {hint && <div className="text-[11.5px] text-faint mt-2 leading-relaxed">{hint}</div>}
    </Modal>
  );
}

// ---------------------------------------------------------------------------
// Scan des jeux
// ---------------------------------------------------------------------------

export interface ScanUiState {
  running: boolean;
  progress: ScanProgress | null;
  result: ScanCandidatesPayload | null;
  error: string | null;
  open: boolean;
}

export function ScanModal({
  scan,
  onClose,
  onApply,
  onRetry
}: {
  scan: ScanUiState;
  onClose: () => void;
  onApply: (add: string[], ignore: string[], duplicates: string[]) => Promise<void>;
  onRetry: () => void;
}) {
  const result = scan.result;
  const candidates = result?.candidates ?? [];
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    if (result) setSelected(new Set(result.candidates.map((c) => c.exe)));
  }, [result]);

  const toggle = (exe: string, v: boolean) =>
    setSelected((prev) => {
      const n = new Set(prev);
      if (v) n.add(exe);
      else n.delete(exe);
      return n;
    });

  const apply = async (add: string[], ignore: string[]) => {
    if (busy) return;
    setBusy(true);
    try {
      const duplicates = candidates.flatMap((c) => c.duplicates);
      await onApply(add, ignore, duplicates);
    } finally {
      setBusy(false);
    }
  };

  if (scan.running) {
    const p = scan.progress;
    return (
      <Modal title="Recherche de jeux" subtitle="Launchers (Steam, Epic, Ubisoft, Rockstar, GOG, EA, Xbox, Minecraft) et scan des disques." width={520} onClose={onClose} hideClose>
        <div className="flex flex-col items-center py-6 text-center">
          <div className="relative w-[96px] h-[96px] rounded-[28px] bg-gradient-to-b from-kiwi/15 to-transparent border border-kiwi/20 flex items-center justify-center mb-5">
            <Radar size={40} className="text-kiwi anim-pulse" />
          </div>
          <div className="text-[14px] font-bold">{p?.text || "Recherche des jeux en cours…"}</div>
          <div className="text-[12px] text-muted mt-1.5">
            {p?.phase === "catalog"
              ? "Validation des catalogues Thunderstore (loader conseillé)"
              : p && p.dirs
                ? `${fmtNum(p.dirs)} dossiers analysés · ${p.found} jeu(x) repéré(s)`
                : "Préparation du scan…"}
          </div>
          <div className="w-full h-1.5 rounded-full bg-white/[0.06] mt-5 overflow-hidden">
            <div className="h-full w-1/2 rounded-full bg-gradient-to-r from-transparent via-kiwi to-transparent anim-pulse" />
          </div>
          <div className="text-[11.5px] text-faint mt-4">Tu peux fermer cette fenêtre : la recherche continue en arrière-plan.</div>
        </div>
        <div className="flex justify-center">
          <button className="btn" onClick={onClose}>
            Masquer
          </button>
        </div>
      </Modal>
    );
  }

  if (scan.error) {
    return (
      <Modal
        title="Recherche de jeux"
        width={480}
        onClose={onClose}
        footer={
          <>
            <button className="btn" onClick={onClose}>
              Fermer
            </button>
            <button className="btn btn-primary" onClick={onRetry}>
              Réessayer
            </button>
          </>
        }
      >
        <div className="flex items-start gap-3 text-[13px] text-ink-soft">
          <AlertTriangle className="text-danger mt-0.5 shrink-0" size={17} />
          <span>{scan.error}</span>
        </div>
      </Modal>
    );
  }

  if (!result) {
    return (
      <Modal title="Recherche de jeux" width={480} onClose={onClose}>
        <div className="text-[13px] text-muted">Prêt à rechercher les jeux.</div>
      </Modal>
    );
  }

  if (candidates.length === 0) {
    return (
      <Modal title="Recherche de jeux terminée" width={520} onClose={onClose} footer={<button className="btn btn-primary" onClick={onClose}>Fermer</button>}>
        <EmptyState
          pose={4}
          title="Aucun nouveau jeu moddable"
          text={`${result.totalFound} jeu(x) analysé(s) en ${result.durationSeconds.toFixed(1).replace(".", ",")} s : rien de nouveau à ajouter. Seuls les jeux Unity (BepInEx / MelonLoader) et Minecraft avec catalogue sont proposés.`}
        />
      </Modal>
    );
  }

  const allSelected = selected.size === candidates.length;

  return (
    <Modal
      title="Jeux détectés"
      subtitle={`${candidates.length} jeu(x) moddable(s) — coche ceux à ajouter à KiwiHub ; les autres seront ignorés et ne seront plus proposés.`}
      icon={
        <div className="w-9 h-9 rounded-[11px] bg-kiwi/10 border border-kiwi/20 text-kiwi flex items-center justify-center shrink-0">
          <Sparkles size={17} />
        </div>
      }
      width={860}
      onClose={onClose}
      hideClose={busy}
      footer={
        <>
          <button className="btn btn-ghost mr-auto" disabled={busy} onClick={() => void apply([], candidates.map((c) => c.exe))}>
            Tout ignorer
          </button>
          <button className="btn" onClick={onClose} disabled={busy}>
            Plus tard
          </button>
          <button className="btn btn-primary" disabled={busy || selected.size === 0} onClick={() => void apply(Array.from(selected), candidates.filter((c) => !selected.has(c.exe)).map((c) => c.exe))}>
            {busy ? <Spinner size={14} /> : <Plus size={15} />}
            Ajouter la sélection ({selected.size})
          </button>
        </>
      }
    >
      <div className="flex items-center gap-2.5 mb-2.5">
        <Checkbox
          checked={allSelected}
          indeterminate={selected.size > 0 && !allSelected}
          onChange={(v) => setSelected(v ? new Set(candidates.map((c) => c.exe)) : new Set())}
        />
        <span className="text-[12px] text-muted">
          Tout cocher / décocher · {result.totalFound} jeu(x) analysé(s) en {result.durationSeconds.toFixed(1).replace(".", ",")} s
        </span>
      </div>
      <div className="flex flex-col gap-2">
        {candidates.map((c) => (
          <CandidateRow key={c.exe} c={c} checked={selected.has(c.exe)} onToggle={(v) => toggle(c.exe, v)} />
        ))}
      </div>
    </Modal>
  );
}

function CandidateRow({ c, checked, onToggle }: { c: DetectedGameInfo; checked: boolean; onToggle: (v: boolean) => void }) {
  const st = sourceStyle("thunderstore");
  return (
    <div className={cn("row-item flex items-center gap-3 px-3.5 py-2.5 cursor-pointer", checked && "border-kiwi/35 bg-kiwi/[0.04]")} onClick={() => onToggle(!checked)}>
      <Checkbox checked={checked} onChange={onToggle} />
      <ModIcon name={c.name} size={38} rounded="rounded-[10px]" />
      <div className="min-w-0 flex-1">
        <div className="flex items-center gap-2 flex-wrap">
          <span className="font-bold text-[13px] truncate">{c.name}</span>
          <span className={cn("badge", st.className)}>{c.kind === "minecraft" ? "Minecraft" : c.originLabel}</span>
          <span className="badge bg-white/[0.05] text-ink-soft border border-line">{c.engineLabel}</span>
          {c.community && (
            <span className="badge bg-white/[0.05] text-ink-soft border border-line">
              <Download size={10} /> {c.loaderName}
            </span>
          )}
          {c.duplicates.length > 0 && (
            <span className="badge bg-white/[0.05] text-faint border border-line" title={c.duplicates.join("\n")}>
              +{c.duplicates.length} copie{c.duplicates.length > 1 ? "s" : ""} ignorée{c.duplicates.length > 1 ? "s" : ""}
            </span>
          )}
        </div>
        <div className="text-[11.5px] text-faint font-mono truncate mt-1" title={c.exe}>
          {c.exe}
        </div>
      </div>
      <div className="text-right shrink-0 hidden md:block">
        <div className="text-[11.5px] text-muted">{c.engineLabel}</div>
        <div className="text-[11.5px] text-kiwi font-semibold">{c.community || (c.kind === "minecraft" ? "Minecraft" : "—")}</div>
      </div>
    </div>
  );
}

// ---------------------------------------------------------------------------
// Edition d'un jeu
// ---------------------------------------------------------------------------

interface DetectExeResult {
  exists: boolean;
  name: string;
  engine: string;
  engineLabel: string;
  backend: string;
  unityVersion: string;
  suggestedLoader: string;
  suggestedLoaderName: string;
  hasSteamApi: boolean;
  steamAppId: number | null;
  antiCheat: string;
}

interface VerifyCommunityResult {
  ok: boolean;
  count: number;
  message: string;
  suggestedLoader?: string | null;
  suggestedLoaderName?: string | null;
}

const LOADERS: { id: string; name: string }[] = [
  { id: "BepInExIL2CPP", name: "BepInEx 6 IL2CPP" },
  { id: "BepInExMono", name: "BepInEx 5 Mono" },
  { id: "MelonLoader", name: "MelonLoader" },
  { id: "None", name: "Aucun (catalogue / fichiers seulement)" }
];

export function GameEditModal({
  existing,
  prefill,
  focusNexus,
  onClose,
  onSaved,
  onToast
}: {
  existing: GameInfo | null;
  prefill?: { name: string; community: string } | null;
  focusNexus?: boolean;
  onClose: () => void;
  onSaved: (state: AppState, name: string, isNew: boolean) => void;
  onToast: (kind: "success" | "error" | "info", title: string, message?: string) => void;
}) {
  const isNew = existing === null;
  const [name, setName] = useState(existing?.name ?? prefill?.name ?? "");
  const [kind, setKind] = useState<"thunderstore" | "minecraft">(existing?.kind ?? "thunderstore");
  const [loaderId, setLoaderId] = useState(existing?.loaderId ?? "BepInExIL2CPP");
  const [exe, setExe] = useState(existing?.exe ?? "");
  const [community, setCommunity] = useState(existing?.community ?? prefill?.community ?? "");
  const [mcLoader, setMcLoader] = useState(existing?.minecraftLoader ?? "Fabric");
  const [mcVersion, setMcVersion] = useState(existing?.minecraftVersion ?? "");
  const [mcProject, setMcProject] = useState(existing?.modrinthProjectType ?? "mod");
  const [cfGame, setCfGame] = useState(existing?.curseForgeGameId?.toString() ?? "432");
  const [cfClass, setCfClass] = useState(existing?.curseForgeClassId?.toString() ?? "6");
  const [steamId, setSteamId] = useState(existing?.steamAppId?.toString() ?? "");
  const [steamMode, setSteamMode] = useState(existing?.steamMode ?? 0);
  const [moddedArgs, setModdedArgs] = useState(existing?.launchModdedArgs ?? "");
  const [vanillaArgs, setVanillaArgs] = useState(existing?.launchVanillaArgs ?? "");
  const [profileRoot, setProfileRoot] = useState(existing?.profileRoot ?? "");
  const [nexusGameDomain, setNexusGameDomain] = useState(existing?.nexusGameDomain ?? "");
  const [nexusGames, setNexusGames] = useState<NexusGamesPayload | null>(null);
  const [nexusGamesLoading, setNexusGamesLoading] = useState(false);
  const [detect, setDetect] = useState<DetectExeResult | null>(null);
  const [detecting, setDetecting] = useState(false);
  const [verify, setVerify] = useState<VerifyCommunityResult | null>(null);
  const [verifying, setVerifying] = useState(false);
  const [pickerOpen, setPickerOpen] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [showAdvanced, setShowAdvanced] = useState(false);
  const [nexusSpotlight, setNexusSpotlight] = useState(false);
  const nexusFieldRef = useRef<HTMLDivElement>(null);
  const nexusInputRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    if (exe.trim().length > 0) void runDetect(exe);
    else if (isNew && prefill?.community) void verifyCommunity();
  }, []);

  useEffect(() => {
    if (!focusNexus) return;
    const scrollTimer = window.setTimeout(() => {
      nexusFieldRef.current?.scrollIntoView({ block: "center", behavior: "smooth" });
      nexusInputRef.current?.focus({ preventScroll: true });
      setNexusSpotlight(true);
    }, 80);
    const spotlightTimer = window.setTimeout(() => setNexusSpotlight(false), 2400);
    return () => {
      window.clearTimeout(scrollTimer);
      window.clearTimeout(spotlightTimer);
    };
  }, [focusNexus]);

  async function runDetect(path: string) {
    setDetecting(true);
    try {
      const d = await call<DetectExeResult>("detectExe", { exe: path });
      setDetect(d);
      if (d.exists && isNew) {
        if (d.suggestedLoader !== "None" && LOADERS.some((l) => l.id === d.suggestedLoader)) setLoaderId(d.suggestedLoader);
        if (d.steamAppId && steamId.trim().length === 0) setSteamId(String(d.steamAppId));
      }
    } catch {
      setDetect(null);
    } finally {
      setDetecting(false);
    }
  }

  async function browseExe() {
    try {
      const r = await call<{ ok: boolean; message: string }>("browseExe", { current: exe });
      if (r.ok && r.message) {
        setExe(r.message);
        if (name.trim().length === 0) setName(r.message.split(/[\\/]/).pop()!.replace(/\.exe$/i, ""));
        void runDetect(r.message);
      }
    } catch (e: any) {
      setError(e?.message ?? "Erreur");
    }
  }

  async function browseRoot() {
    try {
      const r = await call<{ ok: boolean; message: string }>("pickFile", { start: profileRoot });
      if (r.ok) setProfileRoot(r.message);
    } catch {
      /* ignore */
    }
  }

  async function loadNexusGames() {
    setNexusGamesLoading(true);
    try {
      const r = await call<NexusGamesPayload>("nexusGames");
      setNexusGames(r);
      if (r.ok && nexusGameDomain.trim().length === 0) {
        const byName = r.games.find((g) => Fold(g.name) === Fold(name.trim()) && g.name.trim().length > 0);
        if (byName) setNexusGameDomain(byName.domainName);
      }
    } catch (e: any) {
      setNexusGames({ ok: false, error: e?.message ?? "Liste des jeux Nexus indisponible.", games: [] });
    } finally {
      setNexusGamesLoading(false);
    }
  }

  async function verifyCommunity() {
    const slug = community.trim().toLowerCase();
    if (!slug) {
      setVerify({ ok: false, count: 0, message: "Nom vide." });
      return;
    }
    setVerifying(true);
    setVerify(null);
    try {
      const v = await call<VerifyCommunityResult>("verifyCommunity", { slug });
      setVerify(v);
      if (v.ok && v.suggestedLoader && isNew && LOADERS.some((l) => l.id === v.suggestedLoader)) {
        const suggested = v.suggestedLoader;
        if (LOADERS.some((l) => l.id === suggested)) setLoaderId(suggested);
      }
    } catch (e: any) {
      setVerify({ ok: false, count: 0, message: e?.message ?? "Erreur réseau" });
    } finally {
      setVerifying(false);
    }
  }

  async function save() {
    if (saving) return;
    setError(null);
    if (name.trim().length === 0) {
      setError("Le nom du jeu est obligatoire.");
      return;
    }
    if (kind !== "minecraft" && exe.trim().length === 0) {
      setError("Choisis l'exécutable du jeu.");
      return;
    }
    setSaving(true);
    try {
      const fields: GameFields = {
        key: existing?.key ?? null,
        name: name.trim(),
        kind,
        loaderId: kind === "minecraft" ? "MinecraftMods" : loaderId,
        exe: exe.trim(),
        community: kind === "minecraft" ? "" : community.trim().toLowerCase(),
        minecraftLoader: mcLoader,
        minecraftVersion: mcVersion.trim(),
        minecraftLaunchVersion: existing?.minecraftLaunchVersion ?? "",
        minecraftUsername: existing?.minecraftUsername ?? "",
        minecraftMemoryMb: existing?.minecraftMemoryMb ?? 0,
        minecraftJavaPath: existing?.minecraftJavaPath ?? "",
        minecraftJvmArgs: existing?.minecraftJvmArgs ?? "",
        modrinthProjectType: mcProject,
        nexusGameDomain: nexusGameDomain.trim().toLowerCase(),
        curseForgeGameId: parseInt(cfGame, 10) > 0 ? parseInt(cfGame, 10) : null,
        curseForgeClassId: parseInt(cfClass, 10) > 0 ? parseInt(cfClass, 10) : null,
        steamAppId: parseInt(steamId, 10) > 0 ? parseInt(steamId, 10) : null,
        steamMode,
        launchModdedArgs: moddedArgs.trim(),
        launchVanillaArgs: vanillaArgs.trim(),
        profileRoot: profileRoot.trim(),
        origin: existing?.origin ?? "",
        engine: existing?.engine ?? "",
        antiCheat: existing?.antiCheat ?? ""
      };
      const state = await call<AppState>("saveGame", { originalKey: existing?.key ?? null, game: fields });
      onSaved(state, name.trim(), isNew);
    } catch (e: any) {
      setError(e?.message ?? "Erreur");
      onToast("error", "Enregistrement impossible", e?.message);
    } finally {
      setSaving(false);
    }
  }

  return (
    <>
      <Modal
        title={isNew ? "Ajouter un jeu" : `Modifier ${existing?.name ?? "le jeu"}`}
        subtitle={isNew ? "Le jeu est ajouté à KiwiHub sans modifier ses fichiers." : "Les réglages du jeu sont mis à jour ; ses fichiers ne sont pas modifiés."}
        width={740}
        onClose={onClose}
        hideClose={saving}
        footer={
          <>
            <button className="btn" onClick={onClose} disabled={saving}>
              Annuler
            </button>
            <button className="btn btn-primary" onClick={save} disabled={saving}>
              {saving && <Spinner size={14} />}
              {isNew ? "Ajouter le jeu" : "Enregistrer"}
            </button>
          </>
        }
      >
        <div className="grid grid-cols-1 md:grid-cols-[minmax(0,1fr)_172px_200px] gap-3">
          <Field label="Nom du jeu">
            <input className="input" value={name} onChange={(e) => setName(e.target.value)} placeholder="ex. Schedule I" />
          </Field>
          <Field label="Type">
            <select
              className="input"
              value={kind}
              onChange={(e) => {
                const k = e.target.value as "thunderstore" | "minecraft";
                setKind(k);
                if (k === "minecraft") setLoaderId("MinecraftMods");
                else if (loaderId === "MinecraftMods") setLoaderId("BepInExIL2CPP");
              }}
            >
              <option value="thunderstore">Thunderstore (Unity)</option>
              <option value="minecraft">Minecraft (Java)</option>
            </select>
          </Field>
          <Field label="Outil de mods (loader)">
            <select className="input" value={loaderId} onChange={(e) => setLoaderId(e.target.value)} disabled={kind === "minecraft"}>
              {LOADERS.map((l) => (
                <option key={l.id} value={l.id}>
                  {l.name}
                </option>
              ))}
            </select>
          </Field>
        </div>

        <Field label={kind === "minecraft" ? "Exécutable du jeu (optionnel pour Minecraft)" : "Exécutable du jeu"} className="mt-3">
          <div className="flex gap-2">
            <input className="input font-mono text-[12px] flex-1" value={exe} onChange={(e) => setExe(e.target.value)} onBlur={(e) => void runDetect(e.target.value)} placeholder={kind === "minecraft" ? "Optionnel — KiwiHub lance Minecraft directement en Java" : "Chemin vers le .exe du jeu"} spellCheck={false} />
            <button className="btn" onClick={browseExe}>
              <FolderOpen size={15} /> Parcourir…
            </button>
          </div>
        </Field>

        {(detecting || detect) && (
          <div className="mt-2.5 rounded-[11px] border border-line bg-white/[0.025] px-3.5 py-2.5 text-[12px] text-muted flex items-center gap-2 flex-wrap min-h-[38px]">
            {detecting ? (
              <>
                <Spinner size={13} /> Analyse de l'exécutable…
              </>
            ) : detect && detect.exists ? (
              <>
                <span className="text-ink-soft font-semibold">{detect.engineLabel}</span>
                {detect.unityVersion && <span>Unity {detect.unityVersion}</span>}
                <span>· outil conseillé : <span className="text-ink-soft">{detect.suggestedLoaderName}</span></span>
                <span>· {detect.hasSteamApi ? "steam_api présent" : "pas de steam_api"}</span>
                {detect.steamAppId && <span>· appid {detect.steamAppId}</span>}
                {detect.antiCheat && <span className="text-warn">· anti-triche : {detect.antiCheat}</span>}
              </>
            ) : (
              <span className="text-warn">Exécutable introuvable : {exe}</span>
            )}
          </div>
        )}

        {kind === "thunderstore" ? (
          <Field label="Catalogue Thunderstore (nom du jeu)" className="mt-3">
            <div className="flex gap-2">
              <input className="input flex-1" value={community} onChange={(e) => { setCommunity(e.target.value); setVerify(null); }} placeholder="ex. schedule-i" spellCheck={false} />
              <button className="btn" onClick={() => setPickerOpen(true)}>
                Choisir…
              </button>
              <button className="btn" onClick={verifyCommunity} disabled={verifying}>
                {verifying ? <Spinner size={14} /> : <Search size={14} />}
                Vérifier
              </button>
            </div>
            {verify && (
              <div className={cn("text-[11.5px] mt-1.5 flex items-center gap-1.5", verify.ok ? "text-kiwi" : "text-danger")}>
                {verify.ok ? <Check size={12} /> : <AlertCircle size={12} />}
                {verify.message}
                {verify.ok && verify.suggestedLoaderName ? ` · outil conseillé : ${verify.suggestedLoaderName}` : ""}
              </div>
            )}
          </Field>
        ) : (
          <div className="grid grid-cols-2 md:grid-cols-5 gap-3 mt-3">
            <Field label="Loader Minecraft">
              <select className="input" value={mcLoader} onChange={(e) => setMcLoader(e.target.value)}>
                {["Fabric", "Forge", "NeoForge", "Quilt"].map((l) => (
                  <option key={l}>{l}</option>
                ))}
              </select>
            </Field>
            <Field label="Version MC">
              <input className="input" value={mcVersion} onChange={(e) => setMcVersion(e.target.value)} placeholder="1.21.1" />
            </Field>
            <Field label="Projet Modrinth">
              <select className="input" value={mcProject} onChange={(e) => setMcProject(e.target.value)}>
                {["mod", "modpack", "resourcepack", "shader", "datapack"].map((l) => (
                  <option key={l}>{l}</option>
                ))}
              </select>
            </Field>
            <Field label="CF gameId">
              <input className="input" value={cfGame} onChange={(e) => setCfGame(e.target.value.replace(/[^\d]/g, ""))} />
            </Field>
            <Field label="CF classId">
              <input className="input" value={cfClass} onChange={(e) => setCfClass(e.target.value.replace(/[^\d]/g, ""))} />
            </Field>
          </div>
        )}

        <div
          ref={nexusFieldRef}
          data-field="nexus"
          className={cn("mt-3 rounded-[12px] transition-all duration-300", nexusSpotlight && "-mx-2 px-2 py-1 ring-2 ring-kiwi/45 bg-kiwi/[0.04]")}
        >
        <Field label="Jeu Nexus Mods (optionnel)" className={cn(nexusSpotlight && "mt-1")} hint="Domaine officiel nexusmods.com (ex. skyrimspecialedition). Saisie manuelle toujours possible si la liste GraphQL est indisponible.">
          <div className="flex gap-2">
            <input
              ref={nexusInputRef}
              className="input font-mono text-[12px] flex-1"
              value={nexusGameDomain}
              onChange={(e) => setNexusGameDomain(e.target.value.toLowerCase().replace(/[^a-z0-9_-]/g, ""))}
              placeholder="ex. skyrimspecialedition"
              list="nexus-games-list"
              spellCheck={false}
            />
            <button className="btn" onClick={loadNexusGames} disabled={nexusGamesLoading} type="button">
              {nexusGamesLoading ? <Spinner size={14} /> : <Search size={14} />}
              Charger les jeux Nexus
            </button>
          </div>
          {nexusGames && nexusGames.ok && (
            <datalist id="nexus-games-list">
              {nexusGames.games.map((g) => (
                <option key={g.domainName} value={g.domainName}>
                  {g.name}{g.matchedGameName ? ` — associé à ${g.matchedGameName}` : ""}
                </option>
              ))}
            </datalist>
          )}
          {nexusGames && !nexusGames.ok && (
            <div className="text-[11.5px] text-warn mt-1.5">{nexusGames.error} Tu peux saisir le game_domain à la main ci-dessus.</div>
          )}
          {nexusGames && nexusGames.ok && nexusGameDomain.trim().length > 0 && (() => {
            const found = nexusGames.games.find((g) => g.domainName === nexusGameDomain.trim().toLowerCase());
            return (
              <div className="text-[11.5px] text-muted mt-1.5">
                {found ? `${found.name}${found.matchedGameName ? ` — associé à ${found.matchedGameName}` : ""}` : "Domaine saisi manuellement (non trouvé dans la liste chargée)."}
              </div>
            );
          })()}
        </Field>
        <div className="text-[11.5px] text-faint mt-1.5 leading-relaxed">Nom du jeu dans l'adresse nexusmods.com/..., par exemple sonsoftheforest</div>
        </div>

        <div className="grid grid-cols-1 md:grid-cols-2 gap-3 mt-3">
          <Field label="Steam">
            <select className="input" value={steamMode} onChange={(e) => setSteamMode(parseInt(e.target.value, 10))}>
              <option value={0}>Auto (détection automatique)</option>
              <option value={1}>Toujours démarrer Steam</option>
              <option value={2}>Jamais</option>
            </select>
          </Field>
          <Field label="Identifiant Steam (optionnel)">
            <input className="input" value={steamId} onChange={(e) => setSteamId(e.target.value.replace(/[^\d]/g, ""))} placeholder="ex. 1326470" />
          </Field>
        </div>

        <button className="mt-3.5 text-[12px] font-semibold text-muted hover:text-ink inline-flex items-center gap-1.5" onClick={() => setShowAdvanced((v) => !v)}>
          <ChevronDown size={14} className={cn("transition-transform", showAdvanced && "rotate-180")} />
          Options avancées
        </button>
        {showAdvanced && (
          <div className="mt-2.5 anim-fade">
            <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
              <Field label="Options de lancement avec mods ({profile} = dossier du profil)">
                <input className="input font-mono text-[12px]" value={moddedArgs} onChange={(e) => setModdedArgs(e.target.value)} placeholder="Auto (défaut du loader)" spellCheck={false} />
              </Field>
              <Field label="Options de lancement sans mods">
                <input className="input font-mono text-[12px]" value={vanillaArgs} onChange={(e) => setVanillaArgs(e.target.value)} placeholder="Auto (défaut du loader)" spellCheck={false} />
              </Field>
            </div>
            <Field label="Dossier des profils (vide = %APPDATA%\KiwiHub\profiles\<jeu>)" className="mt-3">
              <div className="flex gap-2">
                <input className="input font-mono text-[12px] flex-1" value={profileRoot} onChange={(e) => setProfileRoot(e.target.value)} placeholder="Par défaut" spellCheck={false} />
                <button className="btn" onClick={browseRoot}>
                  Parcourir…
                </button>
              </div>
            </Field>
          </div>
        )}

        {error && (
          <div className="mt-3 rounded-[11px] border border-danger/30 bg-danger/[0.08] px-3.5 py-2.5 text-[12.5px] text-[#ffb3b3] flex items-start gap-2">
            <AlertTriangle size={15} className="mt-0.5 shrink-0" /> {error}
          </div>
        )}
      </Modal>

      {pickerOpen && (
        <CommunityPickerModal
          onClose={() => setPickerOpen(false)}
          onPick={(c) => {
            setCommunity(c.identifier);
            setVerify(null);
            setPickerOpen(false);
          }}
        />
      )}
    </>
  );
}

function CommunityPickerModal({ onClose, onPick }: { onClose: () => void; onPick: (c: CommunityOption) => void }) {
  const [all, setAll] = useState<CommunityOption[] | null>(null);
  const [q, setQ] = useState("");
  const [error, setError] = useState<string | null>(null);
  const inputRef = useRef<HTMLInputElement>(null);

  useEffect(() => {
    call<CommunityOption[]>("communities")
      .then((list) => setAll(list))
      .catch((e) => setError(e?.message ?? "Erreur"));
    const t = setTimeout(() => inputRef.current?.focus(), 50);
    return () => clearTimeout(t);
  }, []);

  const filtered = useMemo(() => {
    if (!all) return [];
    const t = Fold(q).trim();
    const list = t ? all.filter((c) => Fold(c.name).includes(t) || c.identifier.includes(t)) : all;
    return list.slice(0, 300);
  }, [all, q]);

  return (
    <Modal
      title="Communautés Thunderstore"
      subtitle="Choisis le catalogue correspondant au jeu."
      width={600}
      onClose={onClose}
      footer={
        <button className="btn" onClick={onClose}>
          Fermer
        </button>
      }
    >
      <div className="relative mb-3">
        <Search size={15} className="absolute left-3 top-1/2 -translate-y-1/2 text-faint" />
        <input ref={inputRef} className="input pl-9" placeholder="Filtrer par nom ou identifiant…" value={q} onChange={(e) => setQ(e.target.value)} spellCheck={false} />
      </div>
      {error ? (
        <div className="text-[12.5px] text-danger">{error}</div>
      ) : !all ? (
        <div className="flex items-center gap-2 text-[12.5px] text-muted py-6 justify-center">
          <Spinner size={15} /> Chargement des communautés…
        </div>
      ) : filtered.length === 0 ? (
        <div className="text-[12.5px] text-muted py-6 text-center">Aucune communauté trouvée.</div>
      ) : (
        <div className="flex flex-col gap-1 max-h-[46vh] overflow-y-auto -mx-1 px-1">
          {filtered.map((c) => (
            <button key={c.identifier} className="row-item flex items-center gap-3 px-3 py-2 text-left" onClick={() => onPick(c)}>
              <div className="min-w-0 flex-1">
                <div className="text-[12.5px] font-semibold truncate">{c.name}</div>
                <div className="text-[11px] text-faint font-mono">{c.identifier}</div>
              </div>
              <Plus size={15} className="text-faint" />
            </button>
          ))}
        </div>
      )}
      <div className="text-[11.5px] text-faint mt-2.5">{all ? `${filtered.length} / ${all.length} communauté(s)` : ""}</div>
    </Modal>
  );
}

// ---------------------------------------------------------------------------
// Palette de commandes (Ctrl+K)
// ---------------------------------------------------------------------------

export interface PaletteItem {
  id: string;
  category: string;
  title: string;
  detail?: string;
  search: string;
  icon?: React.ReactNode;
  run: () => void;
}

export function CommandPalette({ items, onClose, onRun }: { items: PaletteItem[]; onClose: () => void; onRun: (item: PaletteItem) => void }) {
  const [q, setQ] = useState("");
  const [index, setIndex] = useState(0);
  const inputRef = useRef<HTMLInputElement>(null);
  const listRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const t = setTimeout(() => inputRef.current?.focus(), 30);
    return () => clearTimeout(t);
  }, []);

  const filtered = useMemo(() => {
    const terms = Fold(q).split(/\s+/).filter(Boolean);
    if (terms.length === 0) return items.slice(0, 80);
    return items.filter((it) => terms.every((t) => it.search.includes(t))).slice(0, 80);
  }, [items, q]);

  useEffect(() => {
    setIndex(0);
  }, [q]);

  useEffect(() => {
    const el = listRef.current?.querySelector<HTMLElement>(`[data-idx="${index}"]`);
    el?.scrollIntoView({ block: "nearest" });
  }, [index]);

  const onKeyDown = (e: React.KeyboardEvent) => {
    if (e.key === "Escape") {
      e.preventDefault();
      onClose();
    } else if (e.key === "ArrowDown") {
      e.preventDefault();
      setIndex((i) => Math.min(filtered.length - 1, i + 1));
    } else if (e.key === "ArrowUp") {
      e.preventDefault();
      setIndex((i) => Math.max(0, i - 1));
    } else if (e.key === "Enter") {
      e.preventDefault();
      const it = filtered[index];
      if (it) onRun(it);
    }
  };

  return (
    <div className="fixed inset-0 z-[60] flex items-start justify-center pt-[11vh] px-6 anim-fade" onMouseDown={(e) => e.target === e.currentTarget && onClose()}>
      <div className="absolute inset-0 bg-black/60 backdrop-blur-[5px]" onMouseDown={onClose} />
      <div className="relative w-full max-w-[640px] rounded-[18px] border border-line-strong bg-[#12161f] shadow-2xl shadow-black/60 anim-pop overflow-hidden" onKeyDown={onKeyDown}>
        <div className="flex items-center gap-2.5 px-4 border-b border-line">
          <Command size={16} className="text-faint shrink-0" />
          <input
            ref={inputRef}
            className="flex-1 h-[52px] bg-transparent outline-none text-[14px] placeholder:text-faint"
            placeholder="Rechercher un jeu, un profil, un mod, une action…"
            value={q}
            onChange={(e) => setQ(e.target.value)}
            spellCheck={false}
          />
          <span className="kbd">Échap</span>
        </div>
        <div ref={listRef} className="max-h-[52vh] overflow-y-auto p-2">
          {filtered.length === 0 ? (
            <div className="py-10 text-center text-[13px] text-muted">Aucun résultat pour « {q} ».</div>
          ) : (
            filtered.map((it, i) => (
              <button
                key={it.id}
                data-idx={i}
                className={cn(
                  "w-full flex items-center gap-3 px-3 py-2 rounded-[11px] text-left transition-colors",
                  i === index ? "bg-kiwi/[0.12] border border-kiwi/25" : "border border-transparent hover:bg-white/[0.04]"
                )}
                onMouseEnter={() => setIndex(i)}
                onClick={() => onRun(it)}
              >
                <span className={cn("w-8 h-8 rounded-[9px] border flex items-center justify-center shrink-0", i === index ? "bg-kiwi/15 border-kiwi/25 text-kiwi" : "bg-white/[0.04] border-line text-muted")}>
                  {it.icon ?? <Sparkles size={15} />}
                </span>
                <span className="min-w-0 flex-1">
                  <span className="flex items-center gap-2">
                    <span className="text-[13px] font-semibold truncate">{it.title}</span>
                    <span className="badge bg-white/[0.05] text-faint border border-line shrink-0">{it.category}</span>
                  </span>
                  {it.detail && <span className="block text-[11.5px] text-muted truncate mt-0.5">{it.detail}</span>}
                </span>
                <span className="kbd shrink-0">↵</span>
              </button>
            ))
          )}
        </div>
        <div className="px-4 py-2.5 border-t border-line text-[11.5px] text-faint flex items-center gap-3">
          <span className="inline-flex items-center gap-1">
            <span className="kbd">↑</span>
            <span className="kbd">↓</span> naviguer
          </span>
          <span className="inline-flex items-center gap-1">
            <span className="kbd">Entrée</span> ouvrir
          </span>
          <span className="ml-auto">{filtered.length} résultat{filtered.length > 1 ? "s" : ""}</span>
        </div>
      </div>
    </div>
  );
}
