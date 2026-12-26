import { useEffect, useRef } from "react";
import { ChevronDown, Monitor, Square, Trash2 } from "lucide-react";
import type { GameLogLine, GameStatus } from "./types";
import { cn } from "./lib";

export default function GameConsole({
  status,
  lines,
  open,
  onToggle,
  onClear,
  onStop
}: {
  status: GameStatus | null;
  lines: GameLogLine[];
  open: boolean;
  onToggle: () => void;
  onClear: () => void;
  onStop: () => void;
}) {
  const boxRef = useRef<HTMLDivElement>(null);
  const stick = useRef(true);
  const running = !!status?.running;

  useEffect(() => {
    const el = boxRef.current;
    if (el && stick.current) el.scrollTop = el.scrollHeight;
  }, [lines, open]);

  const onScroll = () => {
    const el = boxRef.current;
    if (!el) return;
    stick.current = el.scrollHeight - el.scrollTop - el.clientHeight < 40;
  };

  if (!open) {
    if (!running && lines.length === 0) return null;
    return (
      <button
        className="fixed bottom-5 right-5 z-[66] h-10 pl-3 pr-4 rounded-full border border-line-strong bg-[#141922]/95 backdrop-blur shadow-2xl shadow-black/50 flex items-center gap-2 hover:border-kiwi/40 anim-pop"
        onClick={onToggle}
        title="Ouvrir la console du jeu"
      >
        <Monitor size={15} className="text-muted" />
        <span className="text-[12px] font-semibold">{status?.game || "Jeu"}</span>
        <span className={cn("w-2 h-2 rounded-full", running ? "bg-kiwi animate-pulse" : "bg-faint")} />
        <span className="text-[11.5px] text-faint">{running ? "En cours" : "Terminé"}</span>
      </button>
    );
  }

  return (
    <div className="fixed bottom-5 right-5 z-[68] w-[480px] max-w-[94vw] rounded-[15px] border border-line-strong bg-[#0d1016]/97 backdrop-blur shadow-2xl shadow-black/60 overflow-hidden anim-pop">
      <div className="flex items-center gap-2.5 px-3.5 py-2.5 border-b border-line bg-[#141922]/80">
        <Monitor size={15} className="text-muted shrink-0" />
        <div className="min-w-0 flex-1">
          <div className="text-[12.5px] font-bold truncate">
            Console — {status?.game || "jeu"}
            {status?.profile ? <span className="text-faint font-normal"> · {status.profile}</span> : ""}
          </div>
          <div className="text-[11px] text-faint flex items-center gap-1.5">
            <span className={cn("w-1.5 h-1.5 rounded-full", running ? "bg-kiwi" : "bg-faint")} />
            {running ? "En cours d'exécution" : status?.exitCode != null ? `Terminé (code ${status.exitCode})` : "Arrêté"}
            {!status?.hasConsole && running ? " · journal suivi" : ""}
          </div>
        </div>
        {running && (
          <button className="btn btn-sm btn-danger h-7" onClick={onStop} title="Arrêter le jeu">
            <Square size={12} /> Arrêter
          </button>
        )}
        <button className="btn btn-ghost btn-icon h-7 w-7" onClick={onClear} title="Effacer l'affichage">
          <Trash2 size={14} />
        </button>
        <button className="btn btn-ghost btn-icon h-7 w-7" onClick={onToggle} title="Réduire la console">
          <ChevronDown size={15} />
        </button>
      </div>
      <div ref={boxRef} onScroll={onScroll} className="h-[260px] overflow-y-auto px-3.5 py-2.5 font-mono text-[11px] leading-[1.55]">
        {lines.length === 0 ? (
          <div className="text-faint text-center pt-6 leading-relaxed">
            En attente des journaux du jeu…
            <div className="text-[10.5px] mt-1">Les lignes apparaissent dès que le jeu écrit dans son journal (latest.log, BepInEx, MelonLoader).</div>
          </div>
        ) : (
          lines.map((l) => (
            <div key={l.n} className={cn("whitespace-pre-wrap break-words", l.level === "error" ? "text-danger" : l.level === "warn" ? "text-warn" : "text-ink-soft/90")}>
              {l.text}
            </div>
          ))
        )}
      </div>
    </div>
  );
}
