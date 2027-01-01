import { useCallback, useEffect, useMemo, useState } from "react";
import {
  AlertTriangle,
  ArrowDown,
  ArrowUp,
  ChevronDown,
  ChevronRight,
  ClipboardCopy,
  Copy,
  File,
  FileArchive,
  FileCode,
  FileText,
  Folder,
  FolderOpen,
  FolderPlus,
  List,
  Move,
  Pencil,
  Plus,
  Power,
  PowerOff,
  RefreshCw,
  Search,
  Trash2,
  Upload
} from "lucide-react";
import { call } from "./bridge";
import type { AppState, GameInfo, LocalFileEntry, LocalFilesList, LocalFilesResult } from "./types";
import { Checkbox, EmptyState, Kbd, Modal, Spinner, cn, fmtDateShort, fmtSize } from "./lib";

type SortKey = "name" | "size" | "modified" | "kind";
type ManagerModal =
  | { kind: "mkdir"; parent: string }
  | { kind: "rename"; entry: LocalFileEntry }
  | { kind: "move" | "copy"; paths: string[]; names: string[] }
  | { kind: "delete"; entries: LocalFileEntry[] };

interface ConflictState {
  message: string;
  conflictPath: string;
  canReplace: boolean;
  retry: (mode: "replace" | "keepBoth") => Promise<void>;
}

export function LocalFilesManager(props: {
  game: GameInfo;
  profile: string | null;
  refreshTick?: number;
  onToast: (kind: "success" | "error" | "info" | "warning", title: string, message?: string) => void;
  onChanged: () => void;
  onRefreshState?: () => void;
}) {
  const { game, profile } = props;
  const [data, setData] = useState<LocalFilesList | null>(null);
  const [loading, setLoading] = useState(false);
  const [busy, setBusy] = useState<string | null>(null);
  const [view, setView] = useState<"flat" | "tree">("flat");
  const [query, setQuery] = useState("");
  const [typeFilter, setTypeFilter] = useState("all");
  const [stateFilter, setStateFilter] = useState("all");
  const [sortKey, setSortKey] = useState<SortKey>("name");
  const [sortDir, setSortDir] = useState<"asc" | "desc">("asc");
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [expanded, setExpanded] = useState<Set<string>>(new Set());
  const [modal, setModal] = useState<ManagerModal | null>(null);
  const [nameInput, setNameInput] = useState("");
  const [destDir, setDestDir] = useState("");
  const [conflict, setConflict] = useState<ConflictState | null>(null);

  const load = useCallback(
    async (silent = false) => {
      if (!profile) {
        setData(null);
        return;
      }
      if (!silent) setLoading(true);
      try {
        const r = await call<LocalFilesList>("localFilesList");
        setData(r);
        setSelected((prev) => {
          if (prev.size === 0) return prev;
          const alive = new Set(r.entries.map((e) => e.path));
          const next = new Set<string>();
          prev.forEach((p) => {
            if (alive.has(p)) next.add(p);
          });
          return next;
        });
      } catch (e: any) {
        props.onToast("error", "Dossier des mods illisible", e?.message);
        setData(null);
      } finally {
        if (!silent) setLoading(false);
      }
    },
    [props.onToast, profile]
  );

  useEffect(() => {
    setSelected(new Set());
    setExpanded(new Set());
    setQuery("");
    setModal(null);
    setConflict(null);
    setData(null);
    void load();
  }, [game.key, profile, load]);

  useEffect(() => {
    if (props.refreshTick) void load(true);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [props.refreshTick]);

  const allEntries = data?.entries ?? [];
  const entriesByPath = useMemo(() => {
    const m = new Map<string, LocalFileEntry>();
    for (const e of allEntries) m.set(e.path, e);
    return m;
  }, [allEntries]);

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase();
    const cmp = (a: LocalFileEntry, b: LocalFileEntry) => {
      let r = 0;
      if (sortKey === "name") r = a.name.localeCompare(b.name, "fr", { numeric: true, sensitivity: "base" });
      else if (sortKey === "size") r = (a.isDir ? 0 : a.size) - (b.isDir ? 0 : b.size);
      else if (sortKey === "modified") r = (a.modifiedUtc || "").localeCompare(b.modifiedUtc || "");
      else r = a.kind.localeCompare(b.kind) || a.name.localeCompare(b.name, "fr", { numeric: true, sensitivity: "base" });
      if (r === 0) r = a.path.localeCompare(b.path, "fr", { numeric: true, sensitivity: "base" });
      return sortDir === "asc" ? r : -r;
    };
    const match = (e: LocalFileEntry) => {
      if (typeFilter === "folder" && !(e.isDir && !e.isLink)) return false;
      if (typeFilter === "dll" && e.kind !== "dll") return false;
      if (typeFilter === "jar" && e.kind !== "jar") return false;
      if (typeFilter === "archive" && e.kind !== "archive") return false;
      if (typeFilter === "other" && (e.isDir || ["dll", "jar", "archive"].includes(e.kind))) return false;
      if (stateFilter === "enabled" && e.disabled) return false;
      if (stateFilter === "disabled" && !e.disabled) return false;
      if (q && !e.name.toLowerCase().includes(q) && !e.path.toLowerCase().includes(q)) return false;
      return true;
    };
    return allEntries.filter(match).sort(cmp);
  }, [allEntries, query, typeFilter, stateFilter, sortKey, sortDir]);

  const tree = useMemo(() => {
    const map = new Map<string, LocalFileEntry>();
    for (const e of filtered) map.set(e.path, e);
    for (const e of filtered) {
      let p = e.parent;
      while (p) {
        if (!map.has(p)) {
          const d = entriesByPath.get(p);
          if (d) map.set(p, d);
          else break;
        }
        p = entriesByPath.get(p)?.parent ?? "";
      }
    }
    const sorted = [...map.values()].sort((a, b) => {
      if (a.isDir !== b.isDir) return a.isDir ? -1 : 1;
      return a.name.localeCompare(b.name, "fr", { numeric: true, sensitivity: "base" });
    });
    const children = new Map<string, LocalFileEntry[]>();
    for (const e of sorted) {
      const arr = children.get(e.parent) ?? [];
      arr.push(e);
      children.set(e.parent, arr);
    }
    return { map, children };
  }, [filtered, entriesByPath]);

  const visibleEntries = view === "flat" ? filtered : [...tree.map.values()];
  const selectedEntries = useMemo(() => visibleEntries.filter((e) => selected.has(e.path)), [visibleEntries, selected]);
  const anyDisabled = selectedEntries.some((e) => e.disabled);
  const anyEnabled = selectedEntries.some((e) => !e.disabled);
  const allVisibleSelected = visibleEntries.length > 0 && visibleEntries.every((e) => selected.has(e.path));
  const someVisibleSelected = selectedEntries.length > 0 && !allVisibleSelected;

  const toggleOne = (path: string) => {
    setSelected((prev) => {
      const next = new Set(prev);
      if (next.has(path)) next.delete(path);
      else next.add(path);
      return next;
    });
  };
  const toggleAll = () => {
    setSelected((prev) => {
      const next = new Set(prev);
      if (allVisibleSelected) visibleEntries.forEach((e) => next.delete(e.path));
      else visibleEntries.forEach((e) => next.add(e.path));
      return next;
    });
  };
  const setSort = (k: SortKey) => {
    if (sortKey === k) setSortDir((d) => (d === "asc" ? "desc" : "asc"));
    else {
      setSortKey(k);
      setSortDir("asc");
    }
  };

  async function runResult(cmd: string, args: Record<string, unknown>): Promise<LocalFilesResult | null> {
    setBusy(cmd);
    try {
      const r = await call<LocalFilesResult>(cmd, args);
      if (r.conflict) {
        setConflict({
          message: r.message,
          conflictPath: r.conflictPath,
          canReplace: r.canReplace,
          retry: async (mode) => {
            setConflict(null);
            await runResult(cmd, { ...args, conflict: mode });
          }
        });
        return r;
      }
      if (!r.ok) props.onToast("error", "Action impossible", r.message);
      else if (r.affected === 0) props.onToast("info", r.message);
      else props.onToast("success", r.message);
      if (r.ok) {
        setSelected(new Set());
        await load(true);
        props.onChanged();
      }
      return r;
    } catch (e: any) {
      props.onToast("error", "Action impossible", e?.message);
      return null;
    } finally {
      setBusy(null);
    }
  }

  const pickAdd = async (mode: "files" | "folder") => {
    if (busy) return;
    setBusy("add-" + mode);
    try {
      const r = await call<{ imported: string[]; error?: string | null; state: AppState }>("localFilesPickAdd", { mode });
      if (r.imported?.length > 0) {
        props.onToast("success", r.imported.length === 1 ? "Mod importé" : `${r.imported.length} mods importés`, r.imported.join(", "));
        if (r.error) props.onToast("warning", "Import partiel", r.error);
        await load(true);
        props.onChanged();
        props.onRefreshState?.();
      } else if (r.error) {
        props.onToast("error", "Import impossible", r.error);
      }
    } catch (e: any) {
      props.onToast("error", "Ajout impossible", e?.message);
    } finally {
      setBusy(null);
    }
  };

  const reveal = async (path = "") => {
    try {
      await call("localFilesReveal", { path });
    } catch (e: any) {
      props.onToast("error", "Ouverture impossible", e?.message);
    }
  };

  const copyPath = async (text: string) => {
    try {
      if (navigator.clipboard?.writeText) await navigator.clipboard.writeText(text);
      else throw new Error("clipboard indisponible");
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
        if (!ok) throw new Error("copie refusée");
      } catch {
        props.onToast("warning", "Copie impossible", "Le presse-papiers n'est pas accessible.");
        return;
      }
    }
    props.onToast("success", "Chemin copié", text);
  };

  const copySelectedPath = () => {
    if (selectedEntries.length === 1) void copyPath(selectedEntries[0].path);
    else if (selectedEntries.length > 1) void copyPath(selectedEntries.map((e) => e.path).join("\n"));
    else void copyPath(data?.root ?? "");
  };

  const submitNameModal = async () => {
    if (!modal) return;
    if (modal.kind === "mkdir") {
      const name = nameInput;
      setModal(null);
      if (!name) return;
      await runResult("localFilesMkdir", { parent: modal.parent, name, conflict: "" });
    } else if (modal.kind === "rename") {
      const entry = modal.entry;
      const newName = nameInput;
      setModal(null);
      if (!newName || newName === entry.name) return;
      await runResult("localFilesRename", { path: entry.path, newName, conflict: "" });
    }
  };

  const submitMoveCopy = async () => {
    if (!modal || (modal.kind !== "move" && modal.kind !== "copy")) return;
    const m = modal;
    setModal(null);
    await runResult(m.kind === "move" ? "localFilesMove" : "localFilesCopy", { paths: m.paths, dest: destDir, conflict: "" });
  };

  const submitDelete = async () => {
    if (!modal || modal.kind !== "delete") return;
    const paths = modal.entries.map((e) => e.path);
    setModal(null);
    await runResult("localFilesDelete", { paths });
  };

  const openDelete = (entries: LocalFileEntry[]) => {
    if (entries.length === 0) return;
    setModal({ kind: "delete", entries });
  };
  const openRename = (entry: LocalFileEntry) => {
    setNameInput(entry.name);
    setModal({ kind: "rename", entry });
  };
  const openMoveCopy = (kind: "move" | "copy") => {
    if (selectedEntries.length === 0) return;
    if (kind === "move" && selectedEntries.length > 1) {
      // ok : deplacement multiple
    }
    setDestDir("");
    setModal({ kind, paths: selectedEntries.map((e) => e.path), names: selectedEntries.map((e) => e.name) });
  };

  // Clavier : Suppr, F2, Ctrl+A, Entree (jamais de lancement d'executable).
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (conflict || modal) return;
      const t = e.target as HTMLElement | null;
      if (t && (t.tagName === "INPUT" || t.tagName === "TEXTAREA" || t.tagName === "SELECT" || t.isContentEditable)) return;
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "a") {
        if (!data) return;
        e.preventDefault();
        toggleAll();
      } else if (e.key === "Delete") {
        if (selectedEntries.length === 0) return;
        e.preventDefault();
        openDelete(selectedEntries);
      } else if (e.key === "F2") {
        if (selectedEntries.length !== 1) return;
        e.preventDefault();
        openRename(selectedEntries[0]);
      } else if (e.key === "Enter") {
        if (document.querySelector("[data-local-files-modal]")) return;
        e.preventDefault();
        if (selectedEntries.length === 1 && selectedEntries[0].isDir && view === "tree") {
          setExpanded((prev) => {
            const next = new Set(prev);
            if (next.has(selectedEntries[0].path)) next.delete(selectedEntries[0].path);
            else next.add(selectedEntries[0].path);
            return next;
          });
        } else {
          void reveal(selectedEntries.length === 1 ? selectedEntries[0].path : "");
        }
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  });

  if (!profile) {
    return (
      <div className="card p-5 text-center text-[12.5px] text-muted">Sélectionne un profil pour gérer ses fichiers de mods.</div>
    );
  }

  const rootLabel = data?.root || (game.isMinecraft ? "mods" : game.loaderId === "MelonLoader" ? "Mods" : game.loaderId === "None" ? "plugins" : "BepInEx\\plugins");
  const dirs = allEntries.filter((e) => e.isDir && !e.isLink).sort((a, b) => a.path.localeCompare(b.path, "fr", { numeric: true, sensitivity: "base" }));
  const hasActiveFilter = query.trim().length > 0 || typeFilter !== "all" || stateFilter !== "all";

  const iconFor = (e: LocalFileEntry) => {
    if (e.isLink) return <AlertTriangle size={15} className="text-warn shrink-0" />;
    if (e.isDir) return e.disabled ? <Folder size={15} className="text-faint shrink-0" /> : <Folder size={15} className="text-kiwi shrink-0" />;
    if (e.kind === "dll") return <FileCode size={15} className={e.disabled ? "text-faint shrink-0" : "text-kiwi shrink-0"} />;
    if (e.kind === "jar") return <FileArchive size={15} className={e.disabled ? "text-faint shrink-0" : "text-[#f0b45a] shrink-0"} />;
    if (e.kind === "archive") return <FileArchive size={15} className="text-info shrink-0" />;
    if (e.kind === "exe") return <File size={15} className="text-danger shrink-0" />;
    return <FileText size={15} className={e.disabled ? "text-faint shrink-0" : "text-muted shrink-0"} />;
  };

  const rowActions = (e: LocalFileEntry) => (
    <div className="flex items-center gap-0.5 shrink-0" onClick={(ev) => ev.stopPropagation()}>
      <button
        className="btn btn-ghost btn-icon h-6 w-6"
        title={e.isLink ? "Lien ignoré" : e.disabled ? "Activer" : "Désactiver (suffixe .disabled)"}
        disabled={!!busy || e.isLink}
        onClick={() => void runResult("localFilesSetEnabled", { paths: [e.path], enabled: e.disabled, conflict: "" })}
      >
        {e.disabled ? <Power size={13} /> : <PowerOff size={13} />}
      </button>
      <button className="btn btn-ghost btn-icon h-6 w-6" title="Renommer (F2)" disabled={!!busy || e.isLink} onClick={() => openRename(e)}>
        <Pencil size={13} />
      </button>
      <button className="btn btn-ghost btn-icon h-6 w-6" title="Ouvrir le dossier dans l'Explorateur (Entrée)" onClick={() => void reveal(e.path)}>
        <FolderOpen size={13} />
      </button>
      <button className="btn btn-ghost btn-icon h-6 w-6 hover:!text-danger" title="Supprimer (Corbeille Windows)" disabled={!!busy || e.isLink} onClick={() => openDelete([e])}>
        <Trash2 size={13} />
      </button>
    </div>
  );

  const renderTree = (parent: string, depth: number) => {
    const list = tree.children.get(parent) ?? [];
    return list.map((e) => {
      const kids = tree.children.get(e.path) ?? [];
      const hasKids = e.isDir && kids.length > 0;
      const isOpen = hasKids && (query.trim().length > 0 || expanded.has(e.path));
      return (
        <div key={e.path}>
          <div
            className={cn(
              "flex items-center gap-2 rounded-[8px] px-2 py-1.5 cursor-default hover:bg-white/[0.035] border border-transparent",
              selected.has(e.path) && "bg-kiwi/[0.08] border-kiwi/20",
              e.disabled && "opacity-55"
            )}
            style={{ paddingLeft: 8 + depth * 18 }}
            onClick={(ev) => {
              if (ev.ctrlKey || ev.metaKey) toggleOne(e.path);
              else toggleOne(e.path);
            }}
            onDoubleClick={() => {
              if (e.isDir && !e.isLink && hasKids) {
                setExpanded((prev) => {
                  const next = new Set(prev);
                  if (next.has(e.path)) next.delete(e.path);
                  else next.add(e.path);
                  return next;
                });
              }
            }}
            data-file-path={e.path}
            data-file-kind={e.isDir ? "folder" : e.kind}
            data-file-disabled={e.disabled ? "1" : "0"}
          >
            <Checkbox checked={selected.has(e.path)} onChange={() => toggleOne(e.path)} />
            {e.isDir ? (
              <button
                className="w-4 h-4 flex items-center justify-center text-faint hover:text-ink shrink-0"
                title={isOpen ? "Réduire" : "Développer"}
                onClick={(ev) => {
                  ev.stopPropagation();
                  if (!hasKids) return;
                  setExpanded((prev) => {
                    const next = new Set(prev);
                    if (next.has(e.path)) next.delete(e.path);
                    else next.add(e.path);
                    return next;
                  });
                }}
              >
                {hasKids ? isOpen ? <ChevronDown size={13} /> : <ChevronRight size={13} /> : null}
              </button>
            ) : (
              <span className="w-4 shrink-0" />
            )}
            {iconFor(e)}
            <span className="text-[12px] font-medium truncate flex-1 min-w-0" title={e.path}>
              {e.name}
              {e.isLink ? " (lien ignoré)" : ""}
            </span>
            {e.disabled && <span className="badge bg-white/[0.05] text-faint border border-line h-[18px] px-1.5 text-[10px] normal-case">désactivé</span>}
            {!e.isDir && <span className="text-[11px] text-faint tabular-nums shrink-0 w-[62px] text-right">{fmtSize(e.size)}</span>}
            <span className="text-[11px] text-faint tabular-nums shrink-0 hidden xl:block w-[92px] text-right">{e.modifiedUtc ? fmtDateShort(e.modifiedUtc) : ""}</span>
            {rowActions(e)}
          </div>
          {isOpen && <div>{renderTree(e.path, depth + 1)}</div>}
        </div>
      );
    });
  };

  return (
    <div className="card overflow-hidden" data-local-files-root data-local-files-root-label={rootLabel}>
      <div className="px-4 pt-3.5 pb-3 border-b border-line flex items-start gap-3 flex-wrap">
        <div className="w-9 h-9 rounded-[11px] bg-kiwi/10 border border-kiwi/20 text-kiwi flex items-center justify-center shrink-0">
          <FolderOpen size={17} />
        </div>
        <div className="min-w-0 flex-1">
          <div className="text-[13px] font-bold tracking-tight">Gestionnaire de fichiers — dossier des mods</div>
          <div className="text-[11.5px] text-faint mt-0.5">
            Profil <span className="text-ink-soft font-semibold">{profile}</span> · racine <span className="font-mono text-ink-soft">{rootLabel}\</span>
            {data ? ` · ${allEntries.filter((e) => !e.isDir).length} fichier(s), ${allEntries.filter((e) => e.isDir).length} dossier(s)` : ""}
            {data?.truncated ? " · liste tronquée (4000 entrées max)" : ""}
          </div>
        </div>
        <div className="flex items-center gap-1.5 flex-wrap">
          <button className="btn btn-sm" data-lf-action="add-files" disabled={!!busy} onClick={() => void pickAdd("files")} title="Importer des mods locaux (ZIP, 7z, RAR, DLL, JAR Minecraft)">
            {busy === "add-files" ? <Spinner size={13} /> : <Upload size={13} />} Ajouter fichiers
          </button>
          <button className="btn btn-sm" data-lf-action="add-folder" disabled={!!busy} onClick={() => void pickAdd("folder")} title="Importer un dossier de mod">
            {busy === "add-folder" ? <Spinner size={13} /> : <FolderPlus size={13} />} Ajouter dossier
          </button>
          <button className="btn btn-sm" data-lf-action="mkdir" disabled={!!busy} title="Nouveau dossier" onClick={() => { setNameInput(""); setModal({ kind: "mkdir", parent: "" }); }}>
            <Plus size={13} /> Nouveau dossier
          </button>
          <button className="btn btn-sm" data-lf-action="reveal" onClick={() => void reveal(selectedEntries.length === 1 ? selectedEntries[0].path : "")} title="Ouvrir dans l'Explorateur">
            <FolderOpen size={13} /> Explorateur
          </button>
          <button className="btn btn-sm" data-lf-action="copy-path" onClick={copySelectedPath} title="Copier le chemin relatif">
            <ClipboardCopy size={13} /> Copier le chemin
          </button>
        </div>
      </div>

      <div className="px-4 py-2.5 border-b border-line flex items-center gap-2 flex-wrap bg-white/[0.015]">
        <div className="flex items-center rounded-[9px] border border-line overflow-hidden">
          <button className={cn("px-2 h-7 flex items-center gap-1 text-[11.5px] font-semibold", view === "flat" ? "bg-kiwi/15 text-kiwi" : "text-muted hover:text-ink")} data-lf-view="flat" onClick={() => setView("flat")} title="Vue liste">
            <List size={13} /> Liste
          </button>
          <button className={cn("px-2 h-7 flex items-center gap-1 text-[11.5px] font-semibold", view === "tree" ? "bg-kiwi/15 text-kiwi" : "text-muted hover:text-ink")} data-lf-view="tree" onClick={() => setView("tree")} title="Vue arborescence">
            <Folder size={13} /> Arborescence
          </button>
        </div>
        <div className="relative flex-1 min-w-[160px] max-w-[260px]">
          <Search size={13} className="absolute left-2.5 top-1/2 -translate-y-1/2 text-faint" />
          <input className="input h-7 pl-7 text-[12px]" placeholder="Rechercher…" value={query} onChange={(e) => setQuery(e.target.value)} data-lf-search />
        </div>
        <select className="input h-7 text-[11.5px] w-[118px]" value={typeFilter} onChange={(e) => setTypeFilter(e.target.value)} title="Filtrer par type" data-lf-filter-type>
          <option value="all">Tous types</option>
          <option value="folder">Dossiers</option>
          <option value="dll">DLL</option>
          <option value="jar">JAR</option>
          <option value="archive">Archives</option>
          <option value="other">Autres</option>
        </select>
        <select className="input h-7 text-[11.5px] w-[122px]" value={stateFilter} onChange={(e) => setStateFilter(e.target.value)} title="Filtrer par état" data-lf-filter-state>
          <option value="all">Tous états</option>
          <option value="enabled">Actifs</option>
          <option value="disabled">Désactivés</option>
        </select>
        <select className="input h-7 text-[11.5px] w-[122px]" value={sortKey} onChange={(e) => setSort(e.target.value as SortKey)} title="Trier par" data-lf-sort>
          <option value="name">Nom</option>
          <option value="size">Taille</option>
          <option value="modified">Modifié</option>
          <option value="kind">Type</option>
        </select>
        <button className="btn btn-ghost btn-icon h-7 w-7" onClick={() => setSortDir((d) => (d === "asc" ? "desc" : "asc"))} title={sortDir === "asc" ? "Ordre croissant" : "Ordre décroissant"}>
          {sortDir === "asc" ? <ArrowUp size={13} /> : <ArrowDown size={13} />}
        </button>
        <button className="btn btn-ghost btn-icon h-7 w-7" onClick={() => void load()} title="Actualiser la liste" data-lf-refresh>
          {loading ? <Spinner size={13} /> : <RefreshCw size={13} />}
        </button>
      </div>

      {selectedEntries.length > 0 && (
        <div className="px-4 py-2 border-b border-line flex items-center gap-2 flex-wrap bg-kiwi/[0.05]" data-lf-selection-bar>
          <span className="text-[12px] font-semibold">{selectedEntries.length} sélectionné{selectedEntries.length > 1 ? "s" : ""}</span>
          <button className="btn btn-sm" data-lf-action="enable" disabled={!!busy || !anyDisabled} onClick={() => void runResult("localFilesSetEnabled", { paths: selectedEntries.map((e) => e.path), enabled: true, conflict: "" })} title="Activer (retire le suffixe .disabled des .dll/.jar)">
            <Power size={13} /> Activer
          </button>
          <button className="btn btn-sm" data-lf-action="disable" disabled={!!busy || !anyEnabled} onClick={() => void runResult("localFilesSetEnabled", { paths: selectedEntries.map((e) => e.path), enabled: false, conflict: "" })} title="Désactiver (ajoute le suffixe .disabled aux .dll/.jar)">
            <PowerOff size={13} /> Désactiver
          </button>
          <button className="btn btn-sm" disabled={!!busy || selectedEntries.length !== 1} onClick={() => openRename(selectedEntries[0])} title="Renommer (F2)">
            <Pencil size={13} /> Renommer
          </button>
          <button className="btn btn-sm" data-lf-action="move" disabled={!!busy} onClick={() => openMoveCopy("move")} title="Déplacer vers un dossier du profil">
            <Move size={13} /> Déplacer
          </button>
          <button className="btn btn-sm" data-lf-action="copy" disabled={!!busy} onClick={() => openMoveCopy("copy")} title="Copier vers un dossier du profil">
            <Copy size={13} /> Copier
          </button>
          <button className="btn btn-sm hover:!text-danger" data-lf-action="delete" disabled={!!busy} onClick={() => openDelete(selectedEntries)} title="Supprimer (Suppr) — Corbeille Windows">
            <Trash2 size={13} /> Supprimer
          </button>
        </div>
      )}

      <div className="max-h-[430px] overflow-auto" data-local-files-body>
        {loading && !data ? (
          <div className="py-10 flex items-center justify-center gap-2 text-muted text-[12.5px]">
            <Spinner size={15} /> Lecture du dossier des mods…
          </div>
        ) : !data ? (
          <div className="py-10 text-center text-[12.5px] text-muted">Dossier des mods indisponible.</div>
        ) : !data.ok ? (
          <div className="px-5 py-6 text-center text-[12.5px] text-warn">{data.message || "Dossier des mods refusé."}</div>
        ) : !data.exists || allEntries.length === 0 ? (
          <EmptyState
            pose={5}
            title={data.exists ? "Dossier des mods vide" : "Dossier des mods pas encore créé"}
            text={`Dépose des archives ZIP, 7z, RAR, des DLL, des dossiers ou des JAR Minecraft ici, ou ajoute-les avec les boutons ci-dessus. Ils seront rangés dans ${rootLabel}\\.`}
          >
            <button className="btn btn-primary btn-sm" onClick={() => void pickAdd("files")} disabled={!!busy}>
              <Upload size={13} /> Ajouter des fichiers
            </button>
          </EmptyState>
        ) : filtered.length === 0 ? (
          <div className="py-10 px-5 text-center">
            <div className="text-[13px] font-semibold">Aucun résultat</div>
            <div className="text-[12px] text-muted mt-1">Aucun fichier ne correspond à la recherche ou aux filtres.</div>
            {hasActiveFilter && (
              <button className="btn btn-sm mt-3" onClick={() => { setQuery(""); setTypeFilter("all"); setStateFilter("all"); }}>
                Réinitialiser les filtres
              </button>
            )}
          </div>
        ) : view === "flat" ? (
          <table className="w-full text-left border-collapse" data-lf-table>
            <thead className="sticky top-0 bg-[#12161f] z-10">
              <tr className="text-[11px] text-faint uppercase tracking-[0.06em] border-b border-line">
                <th className="pl-4 pr-1 py-2 w-8">
                  <Checkbox checked={allVisibleSelected} indeterminate={someVisibleSelected} onChange={toggleAll} title="Tout sélectionner (Ctrl+A)" />
                </th>
                <th className="px-2 py-2 font-semibold">
                  <button className="inline-flex items-center gap-1 hover:text-ink" onClick={() => setSort("name")}>Nom {sortKey === "name" && (sortDir === "asc" ? <ArrowUp size={11} /> : <ArrowDown size={11} />)}</button>
                </th>
                <th className="px-2 py-2 font-semibold">Dossier</th>
                <th className="px-2 py-2 font-semibold text-right">
                  <button className="inline-flex items-center gap-1 hover:text-ink" onClick={() => setSort("size")}>Taille {sortKey === "size" && (sortDir === "asc" ? <ArrowUp size={11} /> : <ArrowDown size={11} />)}</button>
                </th>
                <th className="px-2 py-2 font-semibold hidden md:table-cell">
                  <button className="inline-flex items-center gap-1 hover:text-ink" onClick={() => setSort("modified")}>Modifié {sortKey === "modified" && (sortDir === "asc" ? <ArrowUp size={11} /> : <ArrowDown size={11} />)}</button>
                </th>
                <th className="px-2 py-2 font-semibold w-[74px]">État</th>
                <th className="pr-4 py-2 w-[136px]" />
              </tr>
            </thead>
            <tbody>
              {filtered.map((e) => (
                <tr
                  key={e.path}
                  className={cn("border-b border-line/50 last:border-0 cursor-default hover:bg-white/[0.03]", selected.has(e.path) && "bg-kiwi/[0.07]", e.disabled && "opacity-55")}
                  onClick={() => toggleOne(e.path)}
                  data-file-path={e.path}
                  data-file-kind={e.isDir ? "folder" : e.kind}
                  data-file-disabled={e.disabled ? "1" : "0"}
                >
                  <td className="pl-4 pr-1 py-1.5">
                    <Checkbox checked={selected.has(e.path)} onChange={() => toggleOne(e.path)} />
                  </td>
                  <td className="px-2 py-1.5 max-w-[280px]">
                    <div className="flex items-center gap-2 min-w-0">
                      {iconFor(e)}
                      <span className="text-[12px] font-medium truncate" title={e.path}>{e.name}{e.isLink ? " (lien ignoré)" : ""}</span>
                    </div>
                  </td>
                  <td className="px-2 py-1.5 text-[11px] text-faint truncate max-w-[160px]" title={e.parent ? rootLabel + "\\" + e.parent : rootLabel}>{e.parent || "\\"}</td>
                  <td className="px-2 py-1.5 text-[11.5px] text-ink-soft tabular-nums text-right whitespace-nowrap">{e.isDir ? "—" : fmtSize(e.size)}</td>
                  <td className="px-2 py-1.5 text-[11px] text-faint whitespace-nowrap hidden md:table-cell">{e.modifiedUtc ? fmtDateShort(e.modifiedUtc) : "—"}</td>
                  <td className="px-2 py-1.5">
                    {e.disabled ? (
                      <span className="badge bg-white/[0.05] text-faint border border-line h-[19px] px-1.5 text-[10px] normal-case">désactivé</span>
                    ) : e.isDir ? (
                      <span className="badge bg-white/[0.04] text-muted border border-line h-[19px] px-1.5 text-[10px] normal-case">dossier</span>
                    ) : (
                      <span className="badge bg-kiwi/10 text-kiwi border border-kiwi/20 h-[19px] px-1.5 text-[10px] normal-case">actif</span>
                    )}
                  </td>
                  <td className="pr-3 py-1.5">{rowActions(e)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        ) : (
          <div className="py-1.5">{renderTree("", 0)}</div>
        )}
      </div>

      <div className="px-4 py-2.5 border-t border-line text-[11px] text-faint flex items-center gap-x-3 gap-y-1 flex-wrap">
        <span><Kbd>Suppr</Kbd> Corbeille Windows</span>
        <span><Kbd>F2</Kbd> Renommer</span>
        <span><Kbd>Ctrl</Kbd>+<Kbd>A</Kbd> Tout sélectionner</span>
        <span><Kbd>Entrée</Kbd> Ouvrir le dossier dans l'Explorateur</span>
        <span className="ml-auto">Les .exe ne sont jamais lancés · opérations limitées à <span className="font-mono">{rootLabel}\</span></span>
      </div>

      {modal && (modal.kind === "mkdir" || modal.kind === "rename") && (
        <Modal
          title={modal.kind === "mkdir" ? "Nouveau dossier" : "Renommer"}
          subtitle={modal.kind === "mkdir" ? `Dans ${rootLabel}\\${modal.parent}` : `Dans ${rootLabel}\\${modal.entry.parent}`}
          width={440}
          onClose={() => setModal(null)}
          icon={<div className="w-9 h-9 rounded-[11px] bg-kiwi/10 border border-kiwi/20 text-kiwi flex items-center justify-center shrink-0">{modal.kind === "mkdir" ? <FolderPlus size={17} /> : <Pencil size={17} />}</div>}
          footer={
            <>
              <button className="btn" onClick={() => setModal(null)}>Annuler</button>
              <button className="btn btn-primary" data-lf-modal-confirm disabled={!nameInput || !!busy} onClick={() => void submitNameModal()}>
                {modal.kind === "mkdir" ? "Créer" : "Renommer"}
              </button>
            </>
          }
        >
          <div data-local-files-modal>
            <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Nom</div>
            <input
              className="input w-full"
              autoFocus
              value={nameInput}
              onChange={(e) => setNameInput(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === "Enter") {
                  e.preventDefault();
                  void submitNameModal();
                }
              }}
              placeholder={modal.kind === "mkdir" ? "Nom du dossier" : "Nouveau nom"}
              data-lf-name-input
            />
            <div className="text-[11px] text-faint mt-2">Noms réservés Windows et caractères \ / : * ? &quot; &lt; &gt; | interdits.</div>
          </div>
        </Modal>
      )}

      {modal && (modal.kind === "move" || modal.kind === "copy") && (
        <Modal
          title={modal.kind === "move" ? "Déplacer" : "Copier"}
          subtitle={`${modal.names.length} élément${modal.names.length > 1 ? "s" : ""} : ${modal.names.slice(0, 4).join(", ")}${modal.names.length > 4 ? "…" : ""}`}
          width={470}
          onClose={() => setModal(null)}
          icon={<div className="w-9 h-9 rounded-[11px] bg-kiwi/10 border border-kiwi/20 text-kiwi flex items-center justify-center shrink-0">{modal.kind === "move" ? <Move size={17} /> : <Copy size={17} />}</div>}
          footer={
            <>
              <button className="btn" onClick={() => setModal(null)}>Annuler</button>
              <button className="btn btn-primary" data-lf-modal-confirm disabled={!!busy} onClick={() => void submitMoveCopy()}>
                {modal.kind === "move" ? "Déplacer ici" : "Copier ici"}
              </button>
            </>
          }
        >
          <div data-local-files-modal>
            <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Dossier de destination</div>
            <select className="input w-full" value={destDir} onChange={(e) => setDestDir(e.target.value)} data-lf-dest>
              <option value="">{rootLabel}\ (racine)</option>
              {dirs.map((d) => (
                <option key={d.path} value={d.path}>{rootLabel}\{d.path}</option>
              ))}
            </select>
            <div className="text-[11px] text-faint mt-2">En cas de doublon, tu pourras choisir Remplacer, Conserver les deux ou Annuler.</div>
          </div>
        </Modal>
      )}

      {modal && modal.kind === "delete" && (
        <Modal
          title="Supprimer — Corbeille Windows"
          subtitle="Les éléments suivants seront envoyés dans la corbeille Windows (restaurables depuis le Bureau)."
          width={520}
          onClose={() => setModal(null)}
          icon={<div className="w-9 h-9 rounded-[11px] bg-danger/10 border border-danger/25 text-danger flex items-center justify-center shrink-0"><Trash2 size={17} /></div>}
          footer={
            <>
              <button className="btn" onClick={() => setModal(null)}>Annuler</button>
              <button className="btn btn-danger" data-lf-modal-confirm disabled={!!busy} onClick={() => void submitDelete()}>
                <Trash2 size={14} /> Envoyer à la corbeille ({modal.entries.length})
              </button>
            </>
          }
        >
          <div data-local-files-modal>
            <div className="rounded-[10px] border border-line bg-white/[0.02] max-h-[220px] overflow-auto p-2 flex flex-col gap-1">
              {modal.entries.slice(0, 40).map((e) => (
                <div key={e.path} className="flex items-center gap-2 text-[12px]">
                  {iconFor(e)}
                  <span className="truncate font-mono text-[11.5px] text-ink-soft">{e.path}</span>
                </div>
              ))}
              {modal.entries.length > 40 && <div className="text-[11.5px] text-faint px-1">… et {modal.entries.length - 40} autre(s)</div>}
            </div>
            <div className="text-[11.5px] text-muted mt-3 leading-relaxed">
              Les dossiers sont supprimés avec tout leur contenu. Si le jeu est en cours d'exécution ou si un fichier est verrouillé, la suppression sera refusée avec un message clair.
            </div>
          </div>
        </Modal>
      )}

      {conflict && (
        <Modal
          title="Conflit de nom"
          subtitle={`« ${conflict.conflictPath} » existe déjà dans ce dossier. Aucun fichier n'a été écrasé.`}
          width={500}
          onClose={() => setConflict(null)}
          icon={<div className="w-9 h-9 rounded-[11px] bg-warn/10 border border-warn/25 text-warn flex items-center justify-center shrink-0"><AlertTriangle size={17} /></div>}
          footer={
            <>
              <button className="btn" data-lf-conflict="cancel" onClick={() => setConflict(null)} disabled={!!busy}>Annuler</button>
              <button className="btn" data-lf-conflict="keepBoth" onClick={() => void conflict.retry("keepBoth")} disabled={!!busy}>Conserver les deux</button>
              <button className="btn btn-danger" data-lf-conflict="replace" onClick={() => void conflict.retry("replace")} disabled={!!busy || !conflict.canReplace} title={conflict.canReplace ? "Remplacer l'élément existant" : "Remplacement impossible pour cet élément"}>
                {busy ? <Spinner size={13} /> : null} Remplacer
              </button>
            </>
          }
        >
          <div data-local-files-modal className="text-[12.5px] text-muted leading-relaxed">
            <div className="text-ink-soft font-semibold mb-1">{conflict.message}</div>
            <ul className="list-disc pl-5 space-y-1 mt-2">
              <li><b>Remplacer</b> : l'élément existant est supprimé puis remplacé.</li>
              <li><b>Conserver les deux</b> : le nouvel élément est renommé avec un suffixe « (2) », « (3) »…</li>
              <li><b>Annuler</b> : rien n'est modifié.</li>
            </ul>
          </div>
        </Modal>
      )}
    </div>
  );
}
