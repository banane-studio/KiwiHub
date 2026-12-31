import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { AlertTriangle, Archive, ArrowRight, Check, Copy, Download, FileText, FolderOpen, History, Info, RefreshCw, RotateCcw, Search, Share2, ShieldAlert, Stethoscope, Trash2, Upload, Wand2, X } from "lucide-react";
import { call, on } from "./bridge";
import { ConfirmModal } from "./Dialogs";
import { Modal, ModIcon, SourceBadge, Spinner, cn, Fold, fmtDateShort, fmtSize } from "./lib";
import type { AppState, ConfigContent, ConfigList, CrashReport, ExternalProfile, GameInfo, InstalledItem, InstalledPayload, LoaderInstall, LoaderVersions, MigrationCreate, MigrationPreview, MinecraftVersionsDto, ProfileCompare, ProfileMerge, ProfileShareExport, ProfileShareImport, ProfileSharePreview, GlobalSearchItem, GlobalSearchResult, WorldBackupActionResult, WorldsData } from "./types";

type ToastFn = (kind: "success" | "error" | "info", title: string, message?: string) => void;

// ---------------------------------------------------------------------------
// Recherche universelle
// ---------------------------------------------------------------------------

export function GlobalSearchModal({ onClose, onPick }: { onClose: () => void; onPick: (item: GlobalSearchItem) => void }) {
  const [q, setQ] = useState("");
  const [res, setRes] = useState<GlobalSearchResult | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const seq = useRef(0);
  const [history, setHistory] = useState<string[]>(() => { try { return JSON.parse(localStorage.getItem("kiwihub.globalSearchHistory") || "[]"); } catch { return []; } });

  useEffect(() => {
    const query = q.trim();
    if (query.length < 2) {
      setRes(null);
      setLoading(false);
      setError(null);
      return;
    }
    const req = ++seq.current;
    setLoading(true);
    const t = window.setTimeout(async () => {
      try {
        const r = await call<GlobalSearchResult>("globalSearch", { q: query });
        if (req !== seq.current) return;
        setRes(r);
        setHistory((prev) => { const next = [query, ...prev.filter((x) => x.toLowerCase() !== query.toLowerCase())].slice(0, 8); try { localStorage.setItem("kiwihub.globalSearchHistory", JSON.stringify(next)); } catch { } return next; });
        setError(null);
      } catch (e: any) {
        if (req === seq.current) setError(e?.message ?? "Erreur");
      } finally {
        if (req === seq.current) setLoading(false);
      }
    }, 380);
    return () => window.clearTimeout(t);
  }, [q]);

  const total = res?.groups.reduce((n, g) => n + g.items.length, 0) ?? 0;

  return (
    <Modal title="Recherche universelle" subtitle="Cherche dans Modrinth, les catalogues Thunderstore de tes jeux et tes mods installés." width={680} onClose={onClose}>
      <div className="relative mb-3">
        <Search size={15} className="absolute left-3 top-1/2 -translate-y-1/2 text-faint pointer-events-none" />
        <input autoFocus value={q} onChange={(e) => setQ(e.target.value)} placeholder="Nom d'un mod, d'un auteur… (ex. Sodium, RaftAdminMenu, Ferrite)" className="input pl-9 pr-9" spellCheck={false} />
        {q.length > 0 && (
          <button className="absolute right-2.5 top-1/2 -translate-y-1/2 text-faint hover:text-ink" onClick={() => setQ("")} title="Effacer">
            <X size={14} />
          </button>
        )}
      </div>
      {error && <div className="text-[12.5px] text-danger mb-2">{error}</div>}
      {q.trim().length < 2 ? (
        <div className="text-center py-6 text-[12.5px] text-muted">
          <div>Tape au moins 2 lettres pour lancer la recherche.</div>
          {history.length > 0 && <div className="mt-4 text-left"><div className="text-[11px] font-bold uppercase tracking-[0.08em] text-faint mb-2">Recherches récentes</div><div className="flex flex-wrap gap-1.5">{history.map((h) => <button key={h} className="chip h-7 text-[11.5px]" onClick={() => setQ(h)}>{h}</button>)}<button className="btn btn-ghost btn-sm h-7" onClick={() => { setHistory([]); try { localStorage.removeItem("kiwihub.globalSearchHistory"); } catch { } }}>Effacer</button></div></div>}
        </div>
      ) : loading && !res ? (
        <div className="flex items-center justify-center gap-2 text-[12.5px] text-muted py-6">
          <Spinner size={14} /> Recherche en cours…
        </div>
      ) : res && total === 0 ? (
        <div className="text-[12.5px] text-muted text-center py-6">Aucun résultat pour « {res.query} ».</div>
      ) : res ? (
        <div className="flex flex-col gap-4 max-h-[56vh] overflow-y-auto pr-1">
          {res.groups.map((g) => (
            <div key={g.label}>
              <div className="text-[11px] font-bold uppercase tracking-[0.08em] text-faint mb-1.5">{g.label}</div>
              <div className="flex flex-col gap-1.5">
                {g.items.map((it) => (
                  <button key={it.kind + it.sourceId + it.id} className="row-item flex items-center gap-3 px-3 py-2 text-left hover:border-kiwi/35" onClick={() => onPick(it)}>
                    <ModIcon name={it.name} iconUrl={it.iconUrl} size={34} rounded="rounded-[9px]" />
                    <div className="min-w-0 flex-1">
                      <div className="text-[12.5px] font-semibold truncate">
                        {it.name} <span className="text-faint font-normal">· {it.author}</span>
                      </div>
                      <div className="text-[11px] text-faint truncate mt-0.5">{it.summary}</div>
                    </div>
                    <span className="badge bg-white/[0.05] text-ink-soft border border-line shrink-0 h-[22px] px-2">{it.kind === "installed" ? "Installé" : it.sourceName}</span>
                    <ArrowRight size={14} className="text-faint shrink-0" />
                  </button>
                ))}
              </div>
            </div>
          ))}
          {res.errors.length > 0 && <div className="text-[11px] text-faint">Certaines sources n'ont pas répondu : {res.errors.slice(0, 2).join(" · ")}</div>}
        </div>
      ) : null}
    </Modal>
  );
}

// ---------------------------------------------------------------------------
// Profils externes (TMM, r2modman, Gale, Prism/MultiMC, CurseForge)
// ---------------------------------------------------------------------------

export function ExternalProfilesModal({
  games,
  activeGame,
  onClose,
  onImported,
  onToast
}: {
  games: GameInfo[];
  activeGame: GameInfo | null;
  onClose: () => void;
  onImported: (state: AppState, installed: InstalledPayload) => void;
  onToast: ToastFn;
}) {
  const [list, setList] = useState<ExternalProfile[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);

  const load = useCallback(async () => {
    setList(null);
    setError(null);
    try {
      setList(await call<ExternalProfile[]>("scanExternalProfiles"));
    } catch (e: any) {
      setError(e?.message ?? "Erreur");
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const mcGames = games.filter((g) => g.isMinecraft);
  const targetFor = (p: ExternalProfile): string | null => {
    if (p.matchedGameKey) return p.matchedGameKey;
    if (p.isMinecraft) return activeGame?.isMinecraft ? activeGame.key : mcGames[0]?.key ?? null;
    return null;
  };

  const importOne = async (p: ExternalProfile) => {
    const target = targetFor(p);
    if (!target) {
      onToast("info", "Jeu non configuré", "Ajoute d'abord ce jeu dans KiwiHub (Catalogue de jeux) puis reviens importer le profil.");
      return;
    }
    setBusy(p.path);
    try {
      const r = await call<{ ok: boolean; message: string; state: AppState; installed: InstalledPayload; errors: string[] }>("importExternalProfile", { path: p.path, gameKey: target });
      onToast(r.errors?.length ? "error" : "success", "Profil importé", r.message + (r.errors?.length ? "\n" + r.errors.slice(0, 3).join("\n") : ""));
      onImported(r.state, r.installed);
      await load();
    } catch (e: any) {
      onToast("error", "Import impossible", e?.message);
    } finally {
      setBusy(null);
    }
  };

  return (
    <Modal
      title="Importer un profil existant"
      subtitle="Profils détectés sur ce PC : Thunderstore Mod Manager, r2modman, Gale, Prism/MultiMC et CurseForge. Le profil est copié dans KiwiHub (l'original n'est pas modifié)."
      width={720}
      onClose={onClose}
      footer={
        <>
          <button className="btn" onClick={() => void load()} disabled={busy != null}>
            <RefreshCw size={14} /> Actualiser
          </button>
          <button className="btn" onClick={onClose}>
            Fermer
          </button>
        </>
      }
    >
      {error && <div className="text-[12.5px] text-danger">{error}</div>}
      {!list && !error && (
        <div className="flex items-center gap-2 text-[12.5px] text-muted py-4">
          <Spinner size={14} /> Analyse des profils installés sur le PC…
        </div>
      )}
      {list && list.length === 0 && <div className="text-[12.5px] text-muted text-center py-6">Aucun profil externe détecté (Thunderstore Mod Manager, r2modman, Gale, Prism/MultiMC, CurseForge).</div>}
      {list && list.length > 0 && (
        <div className="flex flex-col gap-2 max-h-[56vh] overflow-y-auto pr-1">
          {list.map((p) => {
            const target = targetFor(p);
            const targetGame = games.find((g) => g.key === target);
            return (
              <div key={p.path} className="rounded-[12px] border border-line bg-white/[0.02] px-3.5 py-2.5 flex items-center gap-3">
                <span className="badge bg-white/[0.05] text-ink-soft border border-line h-6 px-2 shrink-0">{p.sourceLabel}</span>
                <div className="min-w-0 flex-1">
                  <div className="text-[12.5px] font-semibold truncate">
                    {p.name} <span className="text-faint font-normal">· {p.gameGuess}</span>
                  </div>
                  <div className="text-[11px] text-faint truncate mt-0.5" title={p.path}>
                    {p.modCount} mod{p.modCount > 1 ? "s" : ""} · {p.path}
                  </div>
                  <div className={cn("text-[11px] mt-0.5", target ? "text-kiwi" : "text-warn")}>
                    {target ? `Sera importé dans : ${targetGame?.name ?? target}` : "Jeu non configuré dans KiwiHub : ajoute-le d'abord (Catalogue de jeux)"}
                  </div>
                </div>
                <button className="btn btn-primary btn-sm shrink-0" disabled={busy != null} onClick={() => void importOne(p)} title={target ? "Copier ce profil dans KiwiHub" : "Jeu cible à ajouter d'abord"}>
                  {busy === p.path ? <Spinner size={13} /> : <Download size={13} />} Importer
                </button>
              </div>
            );
          })}
        </div>
      )}
    </Modal>
  );
}

// ---------------------------------------------------------------------------
// Comparateur / fusion de profils
// ---------------------------------------------------------------------------

export function ProfileCompareModal({ game, onClose, onChanged, onToast }: { game: GameInfo; onClose: () => void; onChanged: () => void; onToast: ToastFn }) {
  const names = game.profiles.map((p) => p.name);
  const [a, setA] = useState(names.find((n) => n !== game.activeProfile) ?? names[0] ?? "");
  const [b, setB] = useState(game.activeProfile ?? names[1] ?? names[0] ?? "");
  const [cmp, setCmp] = useState<ProfileCompare | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [result, setResult] = useState<{ messages: string[]; errors: string[] } | null>(null);
  const [confirmMerge, setConfirmMerge] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const compare = async () => {
    setBusy("compare");
    setError(null);
    setResult(null);
    try {
      setCmp(await call<ProfileCompare>("profileCompare", { a, b }));
    } catch (e: any) {
      setError(e?.message ?? "Erreur");
    } finally {
      setBusy(null);
    }
  };

  const merge = async () => {
    setConfirmMerge(false);
    setBusy("merge");
    setError(null);
    try {
      const r = await call<ProfileMerge>("profileMerge", { from: b, to: a });
      setCmp(r.compare);
      setResult({ messages: r.messages, errors: r.errors });
      onChanged();
      if (r.errors.length === 0) onToast("success", "Profils alignés", r.messages.slice(0, 2).join(" · "));
    } catch (e: any) {
      setError(e?.message ?? "Erreur");
    } finally {
      setBusy(null);
    }
  };

  const diffCount = cmp ? cmp.onlyA.length + cmp.onlyB.length + cmp.versionDiff.length : 0;

  return (
    <>
      <Modal
        title="Comparer deux profils"
        subtitle={`${game.name} — choisis une référence (A) et un profil à aligner (B). Rien n'est modifié avant « Aligner B sur A ».`}
        width={720}
        onClose={onClose}
        footer={
          <>
            <button className="btn" onClick={onClose}>
              Fermer
            </button>
            {cmp && diffCount > 0 && (
              <button className="btn btn-primary" disabled={busy != null} onClick={() => setConfirmMerge(true)}>
                {busy === "merge" ? <Spinner size={14} /> : <Wand2 size={14} />} Aligner « {b} » sur « {a} »
              </button>
            )}
          </>
        }
      >
        {names.length < 2 ? (
          <div className="text-[12.5px] text-muted text-center py-6">Il faut au moins deux profils dans ce jeu pour comparer.</div>
        ) : (
          <div className="flex flex-col gap-3">
            <div className="grid grid-cols-2 gap-3">
              <label className="block">
                <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">A — Référence</div>
                <select className="input" value={a} onChange={(e) => { setA(e.target.value); setCmp(null); }}>
                  {names.map((n) => (
                    <option key={n} value={n}>
                      {n}
                    </option>
                  ))}
                </select>
              </label>
              <label className="block">
                <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">B — À aligner sur A</div>
                <select className="input" value={b} onChange={(e) => { setB(e.target.value); setCmp(null); }}>
                  {names.map((n) => (
                    <option key={n} value={n}>
                      {n}
                    </option>
                  ))}
                </select>
              </label>
            </div>
            <div>
              <button className="btn btn-primary" onClick={() => void compare()} disabled={busy != null || a === b || a.length === 0 || b.length === 0}>
                {busy === "compare" ? <Spinner size={14} /> : <Search size={14} />} Comparer
              </button>
              {a === b && <span className="text-[11.5px] text-warn ml-2">Choisis deux profils différents.</span>}
            </div>
            {error && <div className="text-[12.5px] text-danger">{error}</div>}
            {cmp && (
              <>
                <div className="flex items-center gap-2 flex-wrap">
                  <span className="badge bg-white/[0.05] text-ink-soft border border-line h-7 px-2.5">{cmp.common} mod{cmp.common > 1 ? "s" : ""} identique{cmp.common > 1 ? "s" : ""}</span>
                  {cmp.onlyA.length > 0 && <span className="badge bg-kiwi/10 text-kiwi border border-kiwi/20 h-7 px-2.5">{cmp.onlyA.length} seulement dans A</span>}
                  {cmp.onlyB.length > 0 && <span className="badge bg-info/12 text-info border border-info/25 h-7 px-2.5">{cmp.onlyB.length} seulement dans B</span>}
                  {cmp.versionDiff.length > 0 && <span className="badge bg-warn/10 text-warn border border-warn/25 h-7 px-2.5">{cmp.versionDiff.length} version{cmp.versionDiff.length > 1 ? "s" : ""} différente{cmp.versionDiff.length > 1 ? "s" : ""}</span>}
                </div>
                {diffCount === 0 ? (
                  <div className="rounded-[11px] border border-kiwi/25 bg-kiwi/[0.05] px-3.5 py-2.5 text-[12.5px] text-ink-soft flex items-center gap-2">
                    <Check size={14} className="text-kiwi" /> Les deux profils ont exactement les mêmes mods et versions.
                  </div>
                ) : (
                  <div className="flex flex-col gap-2 max-h-[34vh] overflow-y-auto pr-1">
                    {cmp.onlyA.map((d) => (
                      <div key={"a" + d.source + d.projectId} className="rounded-[10px] border border-kiwi/20 bg-kiwi/[0.03] px-3 py-2 text-[12px] flex items-center gap-2">
                        <span className="badge bg-kiwi/10 text-kiwi border border-kiwi/20 h-[20px] px-1.5 shrink-0">+ A</span>
                        <span className="font-semibold truncate">{d.name}</span>
                        <span className="text-faint truncate">v{d.version}</span>
                        <span className="ml-auto text-[11px] text-faint shrink-0">à ajouter dans B</span>
                      </div>
                    ))}
                    {cmp.versionDiff.map((d) => (
                      <div key={"v" + d.source + d.projectId} className="rounded-[10px] border border-warn/20 bg-warn/[0.03] px-3 py-2 text-[12px] flex items-center gap-2">
                        <span className="badge bg-warn/10 text-warn border border-warn/25 h-[20px] px-1.5 shrink-0">≠</span>
                        <span className="font-semibold truncate">{d.name}</span>
                        <span className="text-faint truncate">A : v{d.version} → B : v{d.otherVersion}</span>
                        <span className="ml-auto text-[11px] text-faint shrink-0">B passera en v{d.version}</span>
                      </div>
                    ))}
                    {cmp.onlyB.map((d) => (
                      <div key={"b" + d.source + d.projectId} className="rounded-[10px] border border-info/20 bg-info/[0.03] px-3 py-2 text-[12px] flex items-center gap-2">
                        <span className="badge bg-info/12 text-info border border-info/25 h-[20px] px-1.5 shrink-0">− B</span>
                        <span className="font-semibold truncate">{d.name}</span>
                        <span className="text-faint truncate">v{d.version}</span>
                        <span className="ml-auto text-[11px] text-faint shrink-0">à retirer de B (corbeille)</span>
                      </div>
                    ))}
                  </div>
                )}
                {result && (
                  <div className="rounded-[11px] border border-line bg-white/[0.02] px-3.5 py-2.5 text-[12px] max-h-[20vh] overflow-y-auto">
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
                <div className="text-[11.5px] text-faint leading-relaxed">« Aligner B sur A » installe dans B les mods présents seulement dans A, aligne les versions sur celles de A et retire de B les mods absents de A (ils partent dans la corbeille KiwiHub, 7 jours). Les mods locaux ne sont pas copiés automatiquement.</div>
              </>
            )}
          </div>
        )}
      </Modal>
      {confirmMerge && (
        <ConfirmModal
          title={`Aligner « ${b} » sur « ${a} » ?`}
          message={`Le profil « ${b} » sera modifié pour correspondre à « ${a} » : ${cmp?.onlyA.length ?? 0} ajout(s), ${cmp?.versionDiff.length ?? 0} changement(s) de version, ${cmp?.onlyB.length ?? 0} retrait(s) vers la corbeille.\n\nLe profil « ${a} » n'est pas modifié.`}
          confirmLabel="Aligner"
          onCancel={() => setConfirmMerge(false)}
          onConfirm={() => void merge()}
        />
      )}
    </>
  );
}

// ---------------------------------------------------------------------------
// Assistant de crash
// ---------------------------------------------------------------------------

export function CrashModal({ mods, onClose, onDisable }: { mods: InstalledItem[]; onClose: () => void; onDisable: (mod: InstalledItem) => void }) {
  const [rep, setRep] = useState<CrashReport | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);

  const load = useCallback(async () => {
    setError(null);
    try {
      setRep(await call<CrashReport>("crashAnalyze"));
    } catch (e: any) {
      setError(e?.message ?? "Erreur");
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const disable = async (s: CrashReport["suspects"][number]) => {
    const mod = mods.find((m) => m.source.toLowerCase() === s.source.toLowerCase() && m.projectId.toLowerCase() === s.projectId.toLowerCase());
    if (!mod) return;
    setBusy(mod.projectId);
    try {
      onDisable(mod);
      await new Promise((r) => setTimeout(r, 500));
      await load();
    } finally {
      setBusy(null);
    }
  };

  return (
    <Modal
      title="Assistant de crash"
      subtitle="Analyse les journaux du profil actif (latest.log, crash-reports, BepInEx, MelonLoader) et rapproche les erreurs des mods installés."
      width={700}
      onClose={onClose}
      footer={
        <>
          <button className="btn" onClick={() => void load()} disabled={busy != null}>
            <RefreshCw size={14} /> Ré-analyser
          </button>
          <button className="btn" onClick={onClose}>
            Fermer
          </button>
        </>
      }
    >
      {error && <div className="text-[12.5px] text-danger">{error}</div>}
      {!rep && !error && (
        <div className="flex items-center gap-2 text-[12.5px] text-muted py-4">
          <Spinner size={14} /> Lecture des journaux…
        </div>
      )}
      {rep && (
        <div className="flex flex-col gap-3">
          <div className={cn("rounded-[12px] border px-3.5 py-3", rep.found ? "border-warn/25 bg-warn/[0.05]" : "border-kiwi/25 bg-kiwi/[0.05]")}>
            <div className="flex items-start gap-2.5">
              <span className={cn("mt-0.5 shrink-0", rep.found ? "text-warn" : "text-kiwi")}>{rep.found ? <AlertTriangle size={16} /> : <Check size={16} />}</span>
              <div className="min-w-0 flex-1">
                <div className="text-[12.5px] font-bold">{rep.found ? "Problème détecté dans les journaux" : rep.message || "Journaux analysés"}</div>
                {rep.summary && <div className="text-[12px] text-ink-soft mt-1 leading-relaxed break-words font-mono">{rep.summary}</div>}
                {rep.found && rep.message && <div className="text-[12px] text-muted mt-1">{rep.message}</div>}
              </div>
            </div>
          </div>

          {rep.suspects.length > 0 && (
            <div>
              <div className="text-[11px] font-bold uppercase tracking-[0.08em] text-faint mb-1.5">Mods liés aux journaux</div>
              <div className="flex flex-col gap-1.5">
                {rep.suspects.map((s) => (
                  <div key={s.source + s.projectId} className={cn("rounded-[11px] border px-3 py-2.5 flex items-center gap-3", s.inError ? "border-danger/30 bg-danger/[0.05]" : "border-line bg-white/[0.02]")}>
                    <span className={cn("shrink-0", s.inError ? "text-danger" : "text-faint")}>{s.inError ? <ShieldAlert size={15} /> : <History size={15} />}</span>
                    <div className="min-w-0 flex-1">
                      <div className="text-[12.5px] font-semibold truncate">
                        {s.name} <span className="text-faint font-normal">v{s.version}</span>{" "}
                        {s.inError && <span className="badge bg-danger/12 text-danger border border-danger/25 h-[19px] px-1.5 text-[10.5px] ml-1">cité dans une erreur</span>}
                      </div>
                      <div className="text-[11px] text-faint truncate">
                        {s.hits} occurrence{s.hits > 1 ? "s" : ""} · {s.source} · {s.files[0] ?? ""}
                      </div>
                    </div>
                    <button className="btn btn-sm shrink-0" disabled={busy != null} onClick={() => void disable(s)} title="Désactiver ce mod dans le profil (interrupteur de Mods installés)">
                      {busy === s.projectId ? <Spinner size={13} /> : <AlertTriangle size={13} />} Désactiver
                    </button>
                  </div>
                ))}
              </div>
            </div>
          )}

          {rep.errors.length > 0 && (
            <div>
              <div className="text-[11px] font-bold uppercase tracking-[0.08em] text-faint mb-1.5">Extraits d'erreurs ({rep.errors.length})</div>
              <div className="rounded-[11px] border border-line bg-[#0d1016] px-3 py-2 max-h-[22vh] overflow-y-auto">
                {rep.errors.map((l, i) => (
                  <div key={i} className="text-[11px] font-mono text-danger/90 whitespace-pre-wrap break-all leading-relaxed">
                    {l}
                  </div>
                ))}
              </div>
            </div>
          )}

          {rep.notes.length > 0 && (
            <div className="rounded-[11px] border border-line bg-white/[0.02] px-3.5 py-2.5 text-[12px] text-ink-soft leading-relaxed flex flex-col gap-1">
              {rep.notes.map((n, i) => (
                <div key={i}>• {n}</div>
              ))}
            </div>
          )}

          {rep.logs.length > 0 && (
            <div className="text-[11px] text-faint">
              Journaux analysés :{" "}
              {rep.logs.map((l) => `${l.name} (${fmtSize(l.size)})`).join(" · ")}
            </div>
          )}
        </div>
      )}
    </Modal>
  );
}

// ---------------------------------------------------------------------------
// Editeur de configuration
// ---------------------------------------------------------------------------

export function ConfigEditorModal({ onClose }: { onClose: () => void }) {
  const [list, setList] = useState<ConfigList | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [q, setQ] = useState("");
  const [sel, setSel] = useState("");
  const [text, setText] = useState("");
  const [original, setOriginal] = useState("");
  const [hasBackup, setHasBackup] = useState(false);
  const [status, setStatus] = useState("");
  const [busy, setBusy] = useState<string | null>(null);
  const [loadingFile, setLoadingFile] = useState(false);

  const loadList = useCallback(async () => {
    setError(null);
    try {
      const l = await call<ConfigList>("configList");
      setList(l);
    } catch (e: any) {
      setError(e?.message ?? "Erreur");
    }
  }, []);

  const openFile = useCallback(async (rel: string) => {
    if (!rel) return;
    setLoadingFile(true);
    setStatus("");
    try {
      const c = await call<ConfigContent>("configRead", { rel });
      setSel(rel);
      setText(c.text);
      setOriginal(c.text);
      setHasBackup(c.hasBackup);
    } catch (e: any) {
      setStatus(e?.message ?? "Erreur");
    } finally {
      setLoadingFile(false);
    }
  }, []);

  useEffect(() => {
    void (async () => {
      await loadList();
      try {
        const l = await call<ConfigList>("configList");
        if (l.files.length > 0) await openFile(l.files[0].rel);
      } catch {
        /* ignore */
      }
    })();
  }, [loadList, openFile]);

  const save = async () => {
    if (!sel || busy) return;
    setBusy("save");
    setStatus("");
    try {
      const c = await call<ConfigContent>("configSave", { rel: sel, text });
      setOriginal(text);
      setHasBackup(c.hasBackup);
      setStatus(c.message);
      await loadList();
    } catch (e: any) {
      setStatus(e?.message ?? "Erreur");
    } finally {
      setBusy(null);
    }
  };

  const restore = async () => {
    if (!sel || busy) return;
    setBusy("restore");
    setStatus("");
    try {
      const c = await call<ConfigContent>("configRestore", { rel: sel });
      setText(c.text);
      setOriginal(c.text);
      setHasBackup(c.hasBackup);
      setStatus(c.message);
    } catch (e: any) {
      setStatus(e?.message ?? "Erreur");
    } finally {
      setBusy(null);
    }
  };

  const files = useMemo(() => {
    const t = Fold(q).trim();
    return (list?.files ?? []).filter((f) => !t || Fold(f.rel).includes(t));
  }, [list, q]);
  const dirty = text !== original;

  return (
    <Modal
      title="Configurations du profil"
      subtitle={list ? `Fichiers de configuration (${list.label}) — édition avec sauvegarde .bak automatique. Le jeu doit être fermé pour que les changements soient pris en compte.` : "Lecture des configurations…"}
      width={940}
      onClose={onClose}
      footer={
        <>
          {status && <span className="text-[11.5px] text-muted mr-auto truncate max-w-[46%]">{status}</span>}
          <button className="btn" onClick={() => void loadList()} disabled={busy != null}>
            <RefreshCw size={14} />
          </button>
          <button className="btn" onClick={onClose}>
            Fermer
          </button>
          <button className="btn" onClick={() => sel && void openFile(sel)} disabled={!sel || busy != null || loadingFile}>
            Recharger
          </button>
          <button className="btn" onClick={() => void restore()} disabled={!sel || !hasBackup || busy != null} title="Remettre la version précédente (.bak)">
            Restaurer .bak
          </button>
          <button className="btn btn-primary" onClick={() => void save()} disabled={!sel || !dirty || busy != null}>
            {busy === "save" ? <Spinner size={14} /> : <Check size={14} />} Enregistrer
          </button>
        </>
      }
    >
      {error && <div className="text-[12.5px] text-danger">{error}</div>}
      {!list && !error && (
        <div className="flex items-center gap-2 text-[12.5px] text-muted py-4">
          <Spinner size={14} /> Lecture des configurations…
        </div>
      )}
      {list && list.files.length === 0 && <div className="text-[12.5px] text-muted text-center py-6">{list.message || "Aucun fichier de configuration dans ce profil."}</div>}
      {list && list.files.length > 0 && (
        <div className="grid grid-cols-1 md:grid-cols-[250px_minmax(0,1fr)] gap-3 items-start">
          <div className="flex flex-col gap-2">
            <div className="relative">
              <Search size={13} className="absolute left-2.5 top-1/2 -translate-y-1/2 text-faint pointer-events-none" />
              <input value={q} onChange={(e) => setQ(e.target.value)} placeholder="Filtrer les fichiers…" className="input h-8 pl-8 pr-2 text-[12px]" spellCheck={false} />
            </div>
            <div className="flex flex-col gap-0.5 max-h-[52vh] overflow-y-auto pr-1">
              {files.map((f) => (
                <button
                  key={f.rel}
                  onClick={() => void openFile(f.rel)}
                  className={cn("text-left px-2.5 py-1.5 rounded-[8px] text-[12px] transition-colors flex items-center gap-2", sel === f.rel ? "bg-kiwi/[0.1] text-ink font-semibold" : "text-muted hover:bg-white/[0.04] hover:text-ink-soft")}
                  title={`${f.rel} · ${fmtSize(f.size)}`}
                >
                  <span className="truncate flex-1 font-mono text-[11px]">{f.rel}</span>
                  {f.hasBackup && <span className="w-[6px] h-[6px] rounded-full bg-kiwi shrink-0" title="Sauvegarde .bak disponible" />}
                </button>
              ))}
              {files.length === 0 && <div className="text-[11.5px] text-faint px-2 py-2">Aucun fichier ne correspond.</div>}
            </div>
          </div>
          <div className="min-w-0">
            {!sel ? (
              <div className="text-[12.5px] text-muted text-center py-6">{loadingFile ? "Chargement…" : "Choisis un fichier de configuration à gauche."}</div>
            ) : (
              <>
                <div className="flex items-center gap-2 mb-2 min-w-0">
                  <span className="text-[12px] font-mono text-ink-soft truncate flex-1" title={sel}>
                    {sel}
                  </span>
                  {dirty ? <span className="badge bg-warn/10 text-warn border border-warn/25 h-[22px] px-2 shrink-0">modifié</span> : <span className="badge bg-kiwi/10 text-kiwi border border-kiwi/20 h-[22px] px-2 shrink-0">à jour</span>}
                </div>
                <textarea
                  className="input font-mono text-[12px] leading-relaxed w-full h-[52vh] resize-none whitespace-pre overflow-auto"
                  value={text}
                  onChange={(e) => setText(e.target.value)}
                  spellCheck={false}
                  wrap="off"
                />
              </>
            )}
          </div>
        </div>
      )}
    </Modal>
  );
}

// ---------------------------------------------------------------------------
// Installeur de loader (Forge / NeoForge / Fabric / Quilt)
// ---------------------------------------------------------------------------

export function LoaderModal({ mcInfo, onClose, onInstalled, onToast }: { mcInfo: MinecraftVersionsDto; onClose: () => void; onInstalled: () => Promise<void> | void; onToast: ToastFn }) {
  const mcChoices = useMemo(() => {
    const seen = new Set<string>();
    const out: string[] = [];
    for (const v of mcInfo.versions) {
      const mc = (v.mcVersion || "").trim();
      if (!mc || /^\d{2}w\d{2}[a-z]$/i.test(mc) || seen.has(mc)) continue;
      seen.add(mc);
      out.push(mc);
    }
    return out.sort((a, b) => b.localeCompare(a, "fr", { numeric: true })).slice(0, 40);
  }, [mcInfo]);
  const [mcSel, setMcSel] = useState("");
  const [loader, setLoader] = useState("Fabric");
  const [vers, setVers] = useState<LoaderVersions | null>(null);
  const [verSel, setVerSel] = useState("");
  const [loadingVers, setLoadingVers] = useState(false);
  const [installing, setInstalling] = useState(false);
  const [step, setStep] = useState("");
  const [result, setResult] = useState<LoaderInstall | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (mcSel) return;
    const pref = mcInfo.versions.find((v) => v.mcVersion && mcInfo.versions.some((x) => x.isModded && x.mcVersion === v.mcVersion))?.mcVersion ?? mcChoices[0] ?? "";
    setMcSel(pref);
  }, [mcInfo, mcChoices, mcSel]);

  useEffect(() => {
    const off = on("installProgress", (p: { active: boolean; step?: string; title?: string }) => {
      if (p.active && p.title === "Installation du loader" && p.step) setStep(p.step);
    });
    return off;
  }, []);

  const fetchVersions = useCallback(async (ld: string, mc: string) => {
    if (!mc) return;
    setLoadingVers(true);
    setVers(null);
    setVerSel("");
    setError(null);
    try {
      const r = await call<LoaderVersions>("loaderVersions", { loader: ld, mcVersion: mc });
      setVers(r);
      setVerSel(r.versions[0] ?? "");
    } catch (e: any) {
      setError(e?.message ?? "Erreur");
    } finally {
      setLoadingVers(false);
    }
  }, []);

  useEffect(() => {
    if (mcSel) void fetchVersions(loader, mcSel);
  }, [mcSel, loader, fetchVersions]);

  const install = async () => {
    if (installing || !verSel) return;
    setInstalling(true);
    setResult(null);
    setError(null);
    setStep("Préparation…");
    try {
      const r = await call<LoaderInstall>("loaderInstall", { loader, mcVersion: mcSel, loaderVersion: verSel });
      setResult(r);
      onToast(r.ok ? "success" : "info", r.ok ? "Loader installé" : "Installation terminée", r.message);
      await onInstalled();
    } catch (e: any) {
      setError(e?.message ?? "Erreur");
      onToast("error", "Installation du loader impossible", e?.message);
    } finally {
      setInstalling(false);
    }
  };

  return (
    <Modal
      title="Installer un loader Minecraft"
      subtitle="Crée une version moddée (Forge, NeoForge, Fabric ou Quilt) à partir des sources officielles, à côté de tes versions existantes dans .minecraft\versions."
      width={620}
      onClose={onClose}
      hideClose={installing}
      footer={
        <>
          <button className="btn" onClick={onClose} disabled={installing}>
            Fermer
          </button>
          <button className="btn btn-primary" onClick={() => void install()} disabled={installing || loadingVers || !verSel || mcSel.length === 0}>
            {installing ? <Spinner size={14} /> : <Download size={14} />} Installer {loader} {verSel || ""}
          </button>
        </>
      }
    >
      <div className="flex flex-col gap-3">
        <div className="grid grid-cols-1 md:grid-cols-3 gap-3">
          <label className="block">
            <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Version Minecraft</div>
            <select className="input" value={mcSel} onChange={(e) => { setMcSel(e.target.value); setResult(null); }} disabled={installing}>
              {mcChoices.map((m) => (
                <option key={m} value={m}>
                  {m}
                </option>
              ))}
            </select>
          </label>
          <label className="block">
            <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Loader</div>
            <select className="input" value={loader} onChange={(e) => { setLoader(e.target.value); setResult(null); }} disabled={installing}>
              <option value="Fabric">Fabric</option>
              <option value="Forge">Forge</option>
              <option value="NeoForge">NeoForge</option>
              <option value="Quilt">Quilt</option>
            </select>
          </label>
          <label className="block">
            <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Version du loader</div>
            <select className="input" value={verSel} onChange={(e) => setVerSel(e.target.value)} disabled={installing || loadingVers || !vers || vers.versions.length === 0}>
              {loadingVers && <option value="">Chargement…</option>}
              {!loadingVers && vers && vers.versions.length === 0 && <option value="">Aucune version</option>}
              {!loadingVers && vers?.versions.map((v, i) => (
                <option key={v} value={v}>
                  {v}
                  {i === 0 ? " (dernière)" : ""}
                </option>
              ))}
            </select>
          </label>
        </div>
        {vers?.error && <div className="text-[12px] text-warn">{vers.error}</div>}
        <div className="text-[11.5px] text-faint leading-relaxed">
          Forge/NeoForge : l'installeur officiel est lancé en mode « installClient » avec le Java requis. Fabric/Quilt : le profil officiel est récupéré depuis l'API du loader et ses bibliothèques seront téléchargées au premier lancement. Java {"requis"} est vérifié automatiquement (installe-le depuis l'onglet Java si besoin).
        </div>
        {installing && (
          <div className="rounded-[11px] border border-kiwi/25 bg-kiwi/[0.05] px-3.5 py-2.5 text-[12px] text-ink-soft flex items-center gap-2.5">
            <Spinner size={14} className="text-kiwi" />
            <span className="truncate flex-1">{step || "Installation en cours…"}</span>
          </div>
        )}
        {error && <div className="text-[12.5px] text-danger leading-relaxed">{error}</div>}
        {result && (
          <div className={cn("rounded-[11px] border px-3.5 py-2.5 text-[12px] leading-relaxed", result.ok ? "border-kiwi/25 bg-kiwi/[0.05] text-ink-soft" : "border-warn/25 bg-warn/[0.05] text-warn")}>
            {result.message}
          </div>
        )}
      </div>
    </Modal>
  );
}

// ---------------------------------------------------------------------------
// Migration de profil
// ---------------------------------------------------------------------------

function catalogLoader(loader: string): string {
  switch (loader) {
    case "Forge":
    case "Forge (legacy)":
      return "Forge";
    case "NeoForge":
      return "NeoForge";
    case "Fabric":
      return "Fabric";
    case "Quilt":
      return "Quilt";
    default:
      return loader;
  }
}

export function MigrationModal({
  mcInfo,
  game,
  onClose,
  onCreated,
  onToast
}: {
  mcInfo: MinecraftVersionsDto;
  game: GameInfo;
  onClose: () => void;
  onCreated: (state: AppState) => Promise<void> | void;
  onToast: ToastFn;
}) {
  const targets = useMemo(() => mcInfo.versions.filter((v) => v.isModded), [mcInfo]);
  const [targetId, setTargetId] = useState(targets[0]?.id ?? "");
  const [preview, setPreview] = useState<MigrationPreview | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [name, setName] = useState("");
  const [result, setResult] = useState<MigrationCreate | null>(null);
  const [error, setError] = useState<string | null>(null);
  const target = targets.find((v) => v.id === targetId);
  const current = game.minecraftLaunchVersion ?? "";

  const analyze = async () => {
    if (!target || !game.activeProfile) return;
    setBusy("preview");
    setError(null);
    setPreview(null);
    try {
      setPreview(await call<MigrationPreview>("migratePreview", { targetMc: target.mcVersion, targetLoader: catalogLoader(target.loader), targetLaunchVersion: target.id }));
    } catch (e: any) {
      setError(e?.message ?? "Erreur");
    } finally {
      setBusy(null);
    }
  };

  const create = async () => {
    if (!target || !game.activeProfile || !preview) return;
    setBusy("create");
    setError(null);
    try {
      const r = await call<MigrationCreate>("migrateCreate", { sourceProfile: game.activeProfile, targetMc: target.mcVersion, targetLoader: catalogLoader(target.loader), targetLaunchVersion: target.id, name: name.trim() });
      setResult(r);
      onToast(r.ok ? "success" : "error", "Profil migré", r.message);
      await onCreated(r.state);
    } catch (e: any) {
      setError(e?.message ?? "Erreur");
    } finally {
      setBusy(null);
    }
  };

  return (
    <Modal
      title="Migrer le profil vers une autre version"
      subtitle={`Crée une copie du profil « ${game.activeProfile ?? "—"} » avec les mêmes mods dans leur version compatible avec la cible. Le profil d'origine n'est pas modifié.`}
      width={700}
      onClose={onClose}
      hideClose={busy != null}
      footer={
        <>
          <button className="btn" onClick={onClose} disabled={busy != null}>
            Fermer
          </button>
          <button className="btn" onClick={() => void analyze()} disabled={busy != null || !target || !game.activeProfile}>
            {busy === "preview" ? <Spinner size={14} /> : <Search size={14} />} Analyser
          </button>
          <button className="btn btn-primary" onClick={() => void create()} disabled={busy != null || !preview || preview.compatible.length === 0}>
            {busy === "create" ? <Spinner size={14} /> : <Wand2 size={14} />} Créer le profil migré
          </button>
        </>
      }
    >
      <div className="flex flex-col gap-3">
        {!game.activeProfile && <div className="text-[12.5px] text-warn">Aucun profil actif : crée ou choisis un profil d'abord.</div>}
        <div className="grid grid-cols-1 md:grid-cols-2 gap-3">
          <label className="block">
            <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Version + loader cibles (versions installées)</div>
            <select className="input" value={targetId} onChange={(e) => { setTargetId(e.target.value); setPreview(null); setResult(null); }} disabled={busy != null}>
              {targets.map((v) => (
                <option key={v.id} value={v.id}>
                  {v.id} — MC {v.mcVersion || "?"} ({v.loader}){v.id === current ? " · actuelle" : ""}
                </option>
              ))}
            </select>
          </label>
          <label className="block">
            <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Nom du nouveau profil (optionnel)</div>
            <input className="input" value={name} onChange={(e) => setName(e.target.value)} placeholder={target ? `${game.activeProfile ?? "Profil"} ${target.mcVersion}` : ""} maxLength={60} />
          </label>
        </div>
        {targets.length === 0 && <div className="text-[12px] text-warn">Aucune version moddée installée : installe d'abord une version (launcher officiel ou « Installer un loader »).</div>}
        {error && <div className="text-[12.5px] text-danger">{error}</div>}
        {preview && (
          <>
            <div className="flex items-center gap-2 flex-wrap">
              <span className="badge bg-kiwi/10 text-kiwi border border-kiwi/20 h-7 px-2.5">
                <Check size={12} /> {preview.compatible.length} compatible{preview.compatible.length > 1 ? "s" : ""}
              </span>
              <span className={cn("badge border h-7 px-2.5", preview.incompatible.length > 0 ? "bg-warn/10 text-warn border-warn/25" : "bg-white/[0.04] text-faint border-line")}>
                <AlertTriangle size={12} /> {preview.incompatible.length} incompatible{preview.incompatible.length > 1 ? "s" : ""}
              </span>
              <span className="badge bg-white/[0.04] text-faint border border-line h-7 px-2.5">{preview.local.length} local(aux) non migré(s)</span>
            </div>
            {preview.compatible.length > 0 && (
              <div>
                <div className="text-[11px] font-bold uppercase tracking-[0.08em] text-faint mb-1.5">Seront installés dans la version cible</div>
                <div className="flex flex-wrap gap-1.5">
                  {preview.compatible.map((m) => (
                    <span key={m.source + m.projectId} className="badge bg-white/[0.05] text-ink-soft border border-line h-[24px] px-2 normal-case font-medium">
                      {m.name} <span className="text-faint">v{m.version}</span>
                    </span>
                  ))}
                </div>
              </div>
            )}
            {preview.incompatible.length > 0 && (
              <div>
                <div className="text-[11px] font-bold uppercase tracking-[0.08em] text-faint mb-1.5">Ne suivront pas (à remplacer ou retirer)</div>
                <div className="flex flex-col gap-1.5 max-h-[24vh] overflow-y-auto pr-1">
                  {preview.incompatible.map((m) => (
                    <div key={m.source + m.projectId} className="rounded-[10px] border border-warn/20 bg-warn/[0.03] px-3 py-2 text-[12px]">
                      <span className="font-semibold">{m.name}</span> <span className="text-faint">v{m.version}</span>
                      <div className="text-[11px] text-warn/90 mt-0.5">{m.reason || "incompatible"}</div>
                    </div>
                  ))}
                </div>
              </div>
            )}
            {preview.local.length > 0 && <div className="text-[11.5px] text-faint">Mods locaux non migrés automatiquement : {preview.local.join(", ")}.</div>}
            {preview.compatible.length === 0 && <div className="text-[12px] text-warn">Aucun mod n'est compatible avec cette cible : la migration créerait un profil vide.</div>}
          </>
        )}
        {result && (
          <div className={cn("rounded-[11px] border px-3.5 py-2.5 text-[12px] leading-relaxed", result.ok ? "border-kiwi/25 bg-kiwi/[0.05] text-ink-soft" : "border-warn/25 bg-warn/[0.05] text-warn")}>
            {result.message}
            {result.errors.length > 0 && (
              <div className="mt-1 text-danger">
                {result.errors.slice(0, 4).map((e, i) => (
                  <div key={i}>• {e}</div>
                ))}
              </div>
            )}
          </div>
        )}
      </div>
    </Modal>
  );
}

// ---------------------------------------------------------------------------
// Mondes & sauvegardes (Minecraft)
// ---------------------------------------------------------------------------

export function WorldsModal({ profile, onClose, onToast, onChanged }: { profile: string | null; onClose: () => void; onToast: ToastFn; onChanged?: () => void }) {
  const [data, setData] = useState<WorldsData | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [auto, setAuto] = useState(true);
  const [keep, setKeep] = useState(5);
  const [maxMb, setMaxMb] = useState(500);
  const [confirmRestore, setConfirmRestore] = useState<{ world: string; name: string; createdUtc: string } | null>(null);
  const [confirmDelete, setConfirmDelete] = useState<{ world: string; name: string } | null>(null);

  const apply = (d: WorldsData) => {
    setData(d);
    setAuto(d.autoBackup);
    setKeep(d.keep);
    setMaxMb(d.maxMb);
  };
  const load = useCallback(async () => {
    try {
      apply(await call<WorldsData>("worldsBackups"));
      setError(null);
    } catch (e: any) {
      setError(e?.message ?? "Erreur");
    }
  }, []);
  useEffect(() => {
    void load();
  }, [load]);

  const backupNow = async (world?: string) => {
    if (busy) return;
    setBusy(world ? "w:" + world : "all");
    try {
      const r = await call<WorldBackupActionResult>("worldBackupNow", world ? { world } : {});
      apply(r.data);
      onChanged?.();
      onToast(r.errors.length > 0 ? (r.created > 0 ? "info" : "error") : "success", "Sauvegarde des mondes", r.message);
    } catch (e: any) {
      onToast("error", "Sauvegarde impossible", e?.message);
    } finally {
      setBusy(null);
    }
  };
  const restore = async () => {
    if (!confirmRestore || busy) return;
    const target = confirmRestore;
    setConfirmRestore(null);
    setBusy("restore");
    try {
      const r = await call<WorldBackupActionResult>("worldBackupRestore", { world: target.world, name: target.name });
      apply(r.data);
      onChanged?.();
      onToast("success", "Monde restauré", r.message);
    } catch (e: any) {
      onToast("error", "Restauration impossible", e?.message);
    } finally {
      setBusy(null);
    }
  };
  const removeBackup = async () => {
    if (!confirmDelete || busy) return;
    const target = confirmDelete;
    setConfirmDelete(null);
    setBusy("del");
    try {
      const r = await call<WorldBackupActionResult>("worldBackupDelete", { world: target.world, name: target.name });
      apply(r.data);
      onToast("info", "Sauvegarde supprimée", r.message);
    } catch (e: any) {
      onToast("error", "Suppression impossible", e?.message);
    } finally {
      setBusy(null);
    }
  };
  const saveSettings = async () => {
    if (busy) return;
    setBusy("settings");
    try {
      await call("saveSettings", { worldBackups: auto, worldBackupKeep: keep, worldBackupMaxMb: maxMb });
      await load();
      onToast("success", "Réglages de sauvegarde enregistrés", `Sauvegarde auto ${auto ? "activée" : "désactivée"} · ${keep} archive(s) par monde · limite ${maxMb} Mo`);
    } catch (e: any) {
      onToast("error", "Enregistrement impossible", e?.message);
    } finally {
      setBusy(null);
    }
  };

  return (
    <>
      <Modal
        title="Mondes & sauvegardes"
        subtitle={`Archives zip des mondes du profil ${profile ? `« ${profile} »` : "actif"}, stockées hors du profil (backups\\worlds) avec rotation. Restaurer sauvegarde d'abord le monde actuel.`}
        width={780}
        onClose={onClose}
        hideClose={busy != null}
        footer={
          <>
            <button className="btn" onClick={onClose} disabled={busy != null}>
              Fermer
            </button>
            <button className="btn" onClick={() => void call("worldsOpenFolder").catch(() => {})} disabled={!data} title="Ouvrir le dossier des sauvegardes du profil">
              <FolderOpen size={14} /> Dossier des sauvegardes
            </button>
            <button className="btn btn-primary" onClick={() => void backupNow()} disabled={!data || busy != null || !data.worlds?.length} title="Sauvegarder tous les mondes maintenant (même inchangés)">
              {busy === "all" ? <Spinner size={14} /> : <Archive size={14} />} Sauvegarder maintenant
            </button>
          </>
        }
      >
        <div className="flex flex-col gap-3">
          {error && <div className="text-[12.5px] text-danger">{error}</div>}
          <div className="rounded-[12px] border border-line bg-white/[0.02] px-3.5 py-3 flex flex-col gap-2">
            <label className="flex items-center gap-2 text-[12.5px] text-ink-soft cursor-pointer">
              <input type="checkbox" checked={auto} onChange={(e) => setAuto(e.target.checked)} />
              Sauvegarde automatique avant chaque lancement moddé (uniquement les mondes modifiés depuis la dernière archive)
            </label>
            <div className="flex items-center gap-2 flex-wrap text-[12px] text-muted">
              <span>Conserver</span>
              <input type="number" min={1} max={30} className="input h-8 w-[70px]" value={keep} onChange={(e) => setKeep(Number(e.target.value) || 1)} />
              <span>archive(s) par monde</span>
              <span className="mx-1">·</span>
              <span>Limite</span>
              <input type="number" min={0} max={20000} className="input h-8 w-[86px]" value={maxMb} onChange={(e) => setMaxMb(Math.max(0, Number(e.target.value) || 0))} />
              <span>Mo par monde (0 = illimité)</span>
              <button className="btn btn-sm ml-auto" onClick={() => void saveSettings()} disabled={busy != null}>
                {busy === "settings" ? <Spinner size={13} /> : <Check size={13} />} Enregistrer
              </button>
            </div>
            {data && (
              <div className="text-[11px] text-faint">
                {data.worlds.length} monde(s) · {data.worlds.reduce((n, w) => n + w.backupCount, 0)} sauvegarde(s) · {fmtSize(data.backupBytes)} dans{" "}
                <span className="font-mono">{data.backupsRoot}</span>
              </div>
            )}
          </div>
          {!data && !error && (
            <div className="flex items-center gap-2 text-[12.5px] text-muted py-3">
              <Spinner size={14} /> Lecture des mondes…
            </div>
          )}
          {data && data.worlds.length === 0 && <div className="text-[12.5px] text-muted text-center py-4">{data.message || "Aucun monde dans ce profil."}</div>}
          {data && data.worlds.length > 0 && (
            <div className="flex flex-col gap-2.5 max-h-[48vh] overflow-y-auto pr-1">
              {data.worlds.map((w) => (
                <div key={w.folder} className="rounded-[12px] border border-line bg-white/[0.02] px-3.5 py-3 flex flex-col gap-2">
                  <div className="flex items-center gap-2.5 flex-wrap">
                    <div className="min-w-0 flex-1">
                      <div className="flex items-center gap-2 flex-wrap">
                        <span className="text-[13px] font-semibold truncate">{w.name}</span>
                        {w.modifiedSinceBackup ? (
                          <span className="badge bg-warn/10 text-warn border border-warn/25 h-[20px] px-1.5 text-[10.5px] normal-case font-medium">modifié depuis la dernière sauvegarde</span>
                        ) : (
                          <span className="badge bg-kiwi/10 text-kiwi border border-kiwi/20 h-[20px] px-1.5 text-[10.5px] normal-case font-medium">à jour</span>
                        )}
                      </div>
                      <div className="text-[11px] text-faint mt-0.5">
                        {fmtSize(w.size)} · modifié le {fmtDateShort(w.modifiedUtc)} · {w.backupCount} sauvegarde(s) ({fmtSize(w.backupBytes)})
                      </div>
                    </div>
                    <button className="btn btn-sm shrink-0" onClick={() => void backupNow(w.folder)} disabled={busy != null} title="Créer une sauvegarde zip de ce monde">
                      {busy === "w:" + w.folder ? <Spinner size={13} /> : <Archive size={13} />} Sauvegarder
                    </button>
                  </div>
                  {w.backups.length > 0 && (
                    <div className="flex flex-col gap-1 border-t border-line pt-2">
                      {w.backups.map((b) => (
                        <div key={b.name} className="flex items-center gap-2 rounded-[8px] px-1.5 py-1 hover:bg-white/[0.03] text-[12px]">
                          <History size={13} className="text-faint shrink-0" />
                          <span className="truncate flex-1">
                            {new Date(b.createdUtc).toLocaleString("fr-FR")}
                            <span className="text-faint"> · {b.name}</span>
                          </span>
                          <span className="text-[11px] text-faint shrink-0">{fmtSize(b.size)}</span>
                          <button className="btn btn-sm h-7 px-2 text-[11px]" onClick={() => setConfirmRestore({ world: w.folder, name: b.name, createdUtc: b.createdUtc })} disabled={busy != null} title="Restaurer ce monde">
                            <RotateCcw size={12} /> Restaurer
                          </button>
                          <button className="btn btn-ghost btn-icon hover:!text-danger h-7 w-7 shrink-0" onClick={() => setConfirmDelete({ world: w.folder, name: b.name })} disabled={busy != null} title="Supprimer cette sauvegarde">
                            <Trash2 size={13} />
                          </button>
                        </div>
                      ))}
                    </div>
                  )}
                </div>
              ))}
            </div>
          )}
          <div className="text-[11.5px] text-faint leading-relaxed">
            Les sauvegardes contiennent le dossier du monde (sans session.lock). La restauration remplace le monde actuel après en avoir créé une copie de sécurité. Les sauvegardes restent dans %APPDATA%\KiwiHub\backups\worlds même si le profil est supprimé.
          </div>
        </div>
      </Modal>
      {confirmRestore && (
        <ConfirmModal
          title={`Restaurer le monde « ${confirmRestore.world} » ?`}
          message={`Le monde actuel sera d'abord sauvegardé, puis remplacé par la sauvegarde du ${new Date(confirmRestore.createdUtc).toLocaleString("fr-FR")}.\n\nNe lance pas le jeu pendant la restauration.`}
          confirmLabel="Restaurer"
          onCancel={() => setConfirmRestore(null)}
          onConfirm={() => void restore()}
        />
      )}
      {confirmDelete && (
        <ConfirmModal
          title="Supprimer cette sauvegarde ?"
          message={`La sauvegarde « ${confirmDelete.name} » du monde « ${confirmDelete.world} » sera supprimée définitivement. Le monde actuel n'est pas touché.`}
          confirmLabel="Supprimer"
          danger
          onCancel={() => setConfirmDelete(null)}
          onConfirm={() => void removeBackup()}
        />
      )}
    </>
  );
}

// ---------------------------------------------------------------------------
// Partage leger de profil : code KH1: ou fichier .kiwiprofile
// ---------------------------------------------------------------------------

async function copyShareText(text: string): Promise<boolean> {
  try {
    await navigator.clipboard.writeText(text);
    return true;
  } catch {
    try {
      const ta = document.createElement("textarea");
      ta.value = text;
      ta.style.position = "fixed";
      ta.style.opacity = "0";
      document.body.appendChild(ta);
      ta.select();
      const ok = document.execCommand("copy");
      document.body.removeChild(ta);
      return ok;
    } catch {
      return false;
    }
  }
}

export function ShareProfileModal({
  game,
  profile,
  initialMode = "export",
  onClose,
  onToast,
  onImported,
  onChanged
}: {
  game: GameInfo;
  profile: string | null;
  initialMode?: "export" | "import";
  onClose: () => void;
  onToast: ToastFn;
  onImported: (state: AppState, installed: InstalledPayload) => void;
  onChanged?: () => void;
}) {
  const [mode, setMode] = useState<"export" | "import">(initialMode);
  const [expInclude, setExpInclude] = useState(true);
  const [exporting, setExporting] = useState(false);
  const [exp, setExp] = useState<ProfileShareExport | null>(null);
  const [code, setCode] = useState("");
  const [filePath, setFilePath] = useState("");
  const [impInclude, setImpInclude] = useState(true);
  const [preview, setPreview] = useState<ProfileSharePreview | null>(null);
  const [name, setName] = useState("");
  const [analyzing, setAnalyzing] = useState(false);
  const [importing, setImporting] = useState(false);
  const [progress, setProgress] = useState("");
  const [result, setResult] = useState<ProfileShareImport | null>(null);

  useEffect(
    () =>
      on("installProgress", (p: { active: boolean; step?: string; title?: string; percent?: number }) => {
        if (p.active && p.title === "Import du partage" && p.step) setProgress(p.step);
      }),
    []
  );

  const doExport = async () => {
    if (exporting) return;
    setExporting(true);
    try {
      const r = await call<ProfileShareExport>("profileShareExport", { includeConfigs: expInclude });
      setExp(r);
    } catch (e: any) {
      onToast("error", "Partage impossible", e?.message);
    } finally {
      setExporting(false);
    }
  };
  const saveFile = async () => {
    if (exporting) return;
    setExporting(true);
    try {
      const r = await call<ProfileShareExport>("profileShareExport", { includeConfigs: expInclude, saveFile: true });
      if (r.ok && r.filePath) {
        setExp(r);
        onToast("success", "Fichier enregistré", r.filePath);
      }
    } catch (e: any) {
      onToast("error", "Enregistrement impossible", e?.message);
    } finally {
      setExporting(false);
    }
  };
  const copyCode = async () => {
    if (!exp?.code) return;
    if (await copyShareText(exp.code)) onToast("success", "Code copié", "Colle-le dans Discord ou un message pour le partager.");
    else onToast("error", "Copie impossible", "Sélectionne le code puis Ctrl+C.");
  };
  const pickFile = async () => {
    try {
      const r = await call<{ ok: boolean; message: string }>("pickShareFile");
      if (r.ok && r.message) {
        setFilePath(r.message);
        setCode("");
        setPreview(null);
        setResult(null);
      }
    } catch (e: any) {
      onToast("error", "Fichier impossible", e?.message);
    }
  };
  const analyze = async () => {
    if (analyzing) return;
    setAnalyzing(true);
    setPreview(null);
    setResult(null);
    try {
      const p = await call<ProfileSharePreview>("profileSharePreview", { code: code.trim(), path: filePath });
      setPreview(p);
      setName(p.suggestedName || "Profil partagé");
      setImpInclude(p.configs > 0);
    } catch (e: any) {
      onToast("error", "Analyse impossible", e?.message);
    } finally {
      setAnalyzing(false);
    }
  };
  const doImport = async () => {
    if (importing || !preview) return;
    setImporting(true);
    setProgress("Préparation…");
    try {
      const r = await call<ProfileShareImport>("profileShareImport", { code: code.trim(), path: filePath, name: name.trim(), includeConfigs: impInclude });
      setResult(r);
      onImported(r.state, r.installedPayload);
      onChanged?.();
      onToast(r.errors.length > 0 ? "error" : "success", r.errors.length > 0 ? "Import partiel" : "Profil importé", r.message + (r.errors.length ? "\n" + r.errors.slice(0, 3).join("\n") : ""));
    } catch (e: any) {
      onToast("error", "Import impossible", e?.message);
    } finally {
      setImporting(false);
      setProgress("");
    }
  };

  const statusBadge = (m: { status: string; reason: string }) => {
    if (m.status === "ok") return <span className="badge bg-kiwi/10 text-kiwi border border-kiwi/20 h-[20px] px-1.5 text-[10.5px] normal-case font-medium shrink-0">prêt</span>;
    const label = m.status === "missing" ? "introuvable" : m.status === "incompatible" ? "incompatible" : m.status === "blocked" ? "jeu incompatible" : "erreur";
    return (
      <span className="badge bg-warn/10 text-warn border border-warn/25 h-[20px] px-1.5 text-[10.5px] normal-case font-medium shrink-0" title={m.reason}>
        {label}
      </span>
    );
  };

  return (
    <Modal
      title="Partager un profil (code ou fichier léger)"
      subtitle="Le code KH1: et le fichier .kiwiprofile contiennent uniquement la liste des mods (source + version exacte) et, en option, les petits fichiers texte de configuration. Aucun binaire, aucun chemin, aucune clé."
      width={760}
      onClose={onClose}
      hideClose={exporting || importing}
      footer={
        mode === "export" ? (
          <>
            <button className="btn" onClick={onClose} disabled={exporting}>
              Fermer
            </button>
            <button className="btn" onClick={() => void saveFile()} disabled={exporting || !profile} title="Enregistrer le profil partagé dans un fichier .kiwiprofile">
              {exporting ? <Spinner size={14} /> : <FileText size={14} />} Enregistrer le fichier .kiwiprofile
            </button>
            <button className="btn btn-primary" onClick={() => void doExport()} disabled={exporting || !profile} title="Générer le code de partage">
              {exporting ? <Spinner size={14} /> : <Share2 size={14} />} Générer le partage
            </button>
          </>
        ) : (
          <>
            <button className="btn" onClick={onClose} disabled={importing}>
              Fermer
            </button>
            <button className="btn" onClick={() => void analyze()} disabled={analyzing || importing || (code.trim().length === 0 && filePath.length === 0)}>
              {analyzing ? <Spinner size={14} /> : <Search size={14} />} Analyser
            </button>
            <button className="btn btn-primary" onClick={() => void doImport()} disabled={importing || !preview || !preview.compatible || (preview.resolvable === 0 && preview.configs === 0)}>
              {importing ? <Spinner size={14} /> : <Download size={14} />} Importer dans un nouveau profil
            </button>
          </>
        )
      }
    >
      <div className="flex flex-col gap-3">
        <div className="flex items-center gap-1.5 rounded-[11px] border border-line bg-white/[0.02] p-1 w-fit">
          <button className={cn("btn btn-sm h-7 px-3", mode === "export" ? "btn-primary" : "btn-ghost")} onClick={() => setMode("export")} disabled={exporting || importing}>
            <Share2 size={13} /> Partager le profil actif
          </button>
          <button className={cn("btn btn-sm h-7 px-3", mode === "import" ? "btn-primary" : "btn-ghost")} onClick={() => setMode("import")} disabled={exporting || importing}>
            <Upload size={13} /> Importer un code ou un fichier
          </button>
        </div>

        {mode === "export" && (
          <>
            {!profile && <div className="text-[12.5px] text-warn">Aucun profil actif : active un profil dans {game.name} puis réessaie.</div>}
            {profile && (
              <div className="rounded-[12px] border border-line bg-white/[0.02] px-3.5 py-3 text-[12.5px] text-muted leading-relaxed">
                Profil actif : <span className="text-ink font-semibold">{profile}</span> — {game.name}. Les mods locaux (importés à la main, instances, packs CurseForge) ne peuvent pas être partagés par liste : ils sont signalés et ignorés. Le loader (BepInExPack, MelonLoader) est inclus s'il est installé.
              </div>
            )}
            <label className="flex items-center gap-2 text-[12.5px] text-ink-soft cursor-pointer">
              <input type="checkbox" checked={expInclude} onChange={(e) => { setExpInclude(e.target.checked); setExp(null); }} />
              Inclure les configurations (petits fichiers texte de config\ / BepInEx\config\, 256 Ko max)
            </label>
            {exp && (
              <>
                <div className="rounded-[11px] border border-line bg-white/[0.02] px-3.5 py-2.5 text-[12px] text-ink-soft flex items-center gap-2">
                  <Info size={14} className="text-kiwi shrink-0" /> {exp.message}
                </div>
                {exp.codeUsable ? (
                  <div>
                    <div className="text-[11px] font-bold uppercase tracking-[0.08em] text-faint mb-1.5">Code de partage ({exp.codeLength} caractères)</div>
                    <textarea readOnly value={exp.code} rows={4} onFocus={(e) => e.currentTarget.select()} className="input font-mono text-[11px] leading-relaxed resize-none w-full break-all" spellCheck={false} />
                    <div className="flex items-center gap-2 mt-2">
                      <button className="btn btn-sm" onClick={() => void copyCode()}>
                        <Copy size={13} /> Copier le code
                      </button>
                      <span className="text-[11px] text-faint">À coller dans Discord ou un message : le destinataire l'importe dans KiwiHub (même sans fichier).</span>
                    </div>
                  </div>
                ) : (
                  <div className="rounded-[11px] border border-warn/25 bg-warn/[0.05] px-3.5 py-2.5 text-[12px] text-warn">
                    Liste trop longue pour un code ({exp.codeLength} caractères, limite 2400) : utilise le bouton « Enregistrer le fichier .kiwiprofile ».
                  </div>
                )}
                {exp.filePath && (
                  <div className="text-[11.5px] text-ink-soft">
                    Fichier enregistré : <span className="font-mono break-all">{exp.filePath}</span>
                  </div>
                )}
              </>
            )}
          </>
        )}

        {mode === "import" && (
          <>
            <div>
              <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Code de partage</div>
              <textarea value={code} onChange={(e) => { setCode(e.target.value); setFilePath(""); setPreview(null); setResult(null); }} rows={3} placeholder="Colle ici un code KH1:…" className="input font-mono text-[11px] leading-relaxed resize-none w-full break-all" spellCheck={false} />
            </div>
            <div className="flex items-center gap-2 flex-wrap">
              <button className="btn btn-sm" onClick={() => void pickFile()}>
                <FolderOpen size={13} /> Choisir un fichier .kiwiprofile
              </button>
              {filePath && (
                <span className="text-[11.5px] text-ink-soft inline-flex items-center gap-1.5 min-w-0">
                  <FileText size={13} className="shrink-0" /> <span className="font-mono truncate">{filePath}</span>
                  <button className="text-faint hover:text-ink" onClick={() => { setFilePath(""); setPreview(null); setResult(null); }} title="Retirer le fichier">
                    <X size={13} />
                  </button>
                </span>
              )}
            </div>
            {preview && (
              <>
                {!preview.compatible ? (
                  <div className="rounded-[11px] border border-warn/25 bg-warn/[0.06] px-3.5 py-2.5 text-[12.5px] text-warn">{preview.error || "Ce profil partagé n'est pas compatible avec le jeu actif."}</div>
                ) : (
                  <>
                    <div className="flex items-center gap-2 flex-wrap">
                      <span className="badge bg-kiwi/10 text-kiwi border border-kiwi/20 h-7 px-2.5">
                        <Check size={12} /> {preview.resolvable} prêt{preview.resolvable > 1 ? "s" : ""}
                      </span>
                      {preview.unresolved > 0 && (
                        <span className="badge bg-warn/10 text-warn border border-warn/25 h-7 px-2.5">
                          <AlertTriangle size={12} /> {preview.unresolved} problème{preview.unresolved > 1 ? "s" : ""}
                        </span>
                      )}
                      <span className="badge bg-white/[0.04] text-faint border border-line h-7 px-2.5">{preview.configs} config(s)</span>
                      {preview.loader && <span className="badge bg-white/[0.04] text-faint border border-line h-7 px-2.5">Loader : {preview.loader}</span>}
                      {preview.mcVersion && <span className="badge bg-white/[0.04] text-faint border border-line h-7 px-2.5">MC {preview.mcVersion}</span>}
                    </div>
                    <div className="text-[11.5px] text-faint">
                      Profil d'origine : <span className="text-ink-soft">{preview.profile || "—"}</span> · {preview.gameName}
                      {preview.launchVersion ? ` · lancement : ${preview.launchVersion}` : ""}
                    </div>
                    {preview.mods.length > 0 && (
                      <div className="flex flex-col gap-1.5 max-h-[26vh] overflow-y-auto pr-1">
                        {preview.mods.map((m) => (
                          <div key={m.source + m.projectId + m.version} className="rounded-[10px] border border-line bg-white/[0.02] px-3 py-2 text-[12px] flex items-center gap-2">
                            <span className="badge bg-white/[0.05] text-ink-soft border border-line h-[20px] px-1.5 text-[10.5px] normal-case font-medium shrink-0">{m.source}</span>
                            <span className="font-semibold truncate">{m.name}</span>
                            <span className="text-faint truncate">v{m.version}</span>
                            {m.reason && <span className="text-[11px] text-warn truncate ml-auto" title={m.reason}>{m.reason}</span>}
                            {statusBadge(m)}
                          </div>
                        ))}
                      </div>
                    )}
                    {preview.configPaths.length > 0 && <div className="text-[11.5px] text-faint">Configurations : {preview.configPaths.slice(0, 5).join(", ")}{preview.configPaths.length > 5 ? "…" : ""}</div>}
                    <div className="grid grid-cols-1 md:grid-cols-2 gap-3 items-end">
                      <label className="block">
                        <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Nom du nouveau profil</div>
                        <input className="input" value={name} onChange={(e) => setName(e.target.value)} maxLength={60} placeholder={preview.suggestedName} disabled={importing} />
                      </label>
                      {preview.configs > 0 && (
                        <label className="flex items-center gap-2 text-[12.5px] text-ink-soft cursor-pointer pb-2">
                          <input type="checkbox" checked={impInclude} onChange={(e) => setImpInclude(e.target.checked)} disabled={importing} />
                          Inclure les {preview.configs} configuration(s)
                        </label>
                      )}
                    </div>
                    <div className="text-[11.5px] text-faint leading-relaxed">Les mods sont téléchargés depuis leurs sources officielles (versions exactes), les dépendances manquantes sont ajoutées. Le profil existant n'est jamais modifié.</div>
                  </>
                )}
              </>
            )}
            {progress && (
              <div className="flex items-center gap-2 text-[12px] text-muted">
                <Spinner size={13} /> {progress}
              </div>
            )}
            {result && (
              <div className={cn("rounded-[11px] border px-3.5 py-2.5 text-[12px] leading-relaxed", result.ok ? "border-kiwi/25 bg-kiwi/[0.05] text-ink-soft" : "border-warn/25 bg-warn/[0.05] text-warn")}>
                {result.message}
                {result.errors.length > 0 && (
                  <div className="mt-1 text-danger">
                    {result.errors.slice(0, 5).map((e, i) => (
                      <div key={i}>• {e}</div>
                    ))}
                  </div>
                )}
              </div>
            )}
          </>
        )}
      </div>
    </Modal>
  );
}
