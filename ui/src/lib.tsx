import { useEffect, useMemo, useState, type MouseEvent as ReactMouseEvent, type ReactNode } from "react";
import { createPortal } from "react-dom";
import { Check, Loader2, Star, X } from "lucide-react";
import { marked } from "marked";
import DOMPurify from "dompurify";
import { POSE_ASSETS } from "./banane";

export function cn(...parts: (string | false | null | undefined)[]): string {
  return parts.filter(Boolean).join(" ");
}

export const external = {
  open: (url: string) => {
    void url;
  }
};

export function fmtNum(n: number): string {
  if (!Number.isFinite(n)) return "0";
  if (n >= 1_000_000) return (n / 1_000_000).toFixed(n >= 10_000_000 ? 0 : 1).replace(".", ",") + " M";
  if (n >= 1000) return (n / 1000).toFixed(n >= 100_000 ? 0 : 1).replace(".", ",") + " k";
  return String(n);
}

export function fmtDate(iso?: string | null): string {
  if (!iso) return "—";
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return "—";
  return d.toLocaleDateString("fr-FR", { day: "numeric", month: "short", year: "numeric" });
}

export function fmtDateShort(iso?: string | null): string {
  if (!iso) return "—";
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return "—";
  return d.toLocaleDateString("fr-FR", { day: "2-digit", month: "2-digit", year: "numeric" });
}

export function fmtSize(bytes: number): string {
  if (!bytes || bytes <= 0) return "—";
  if (bytes >= 1024 * 1024) return (bytes / (1024 * 1024)).toFixed(bytes >= 10 * 1024 * 1024 ? 0 : 1).replace(".", ",") + " Mo";
  if (bytes >= 1024) return Math.round(bytes / 1024) + " Ko";
  return bytes + " o";
}

export function Fold(s?: string | null): string {
  return (s ?? "")
    .normalize("NFD")
    .replace(/[\u0300-\u036f]/g, "")
    .toLowerCase();
}

export function modKey(source: string, projectId: string): string {
  return (source + "|" + projectId).toLowerCase();
}

const GRADIENTS = [
  "linear-gradient(135deg,#a8ee7c,#3fbf8f)",
  "linear-gradient(135deg,#ffd23f,#ff9f43)",
  "linear-gradient(135deg,#6cb6ff,#7c6cff)",
  "linear-gradient(135deg,#ff8fb1,#ff6b6b)",
  "linear-gradient(135deg,#5eead4,#38bdf8)",
  "linear-gradient(135deg,#c4b5fd,#8b5cf6)",
  "linear-gradient(135deg,#fca5a5,#f472b6)",
  "linear-gradient(135deg,#fde68a,#f59e0b)"
];

export function gradientFor(name: string): string {
  let h = 0;
  for (let i = 0; i < name.length; i++) h = (h * 31 + name.charCodeAt(i)) >>> 0;
  return GRADIENTS[h % GRADIENTS.length];
}

export interface SourceStyle {
  label: string;
  className: string;
}

export function sourceStyle(sourceId: string): SourceStyle {
  switch (sourceId) {
    case "thunderstore":
      return { label: "Thunderstore", className: "bg-indigo-400/10 text-indigo-300 border border-indigo-400/20" };
    case "modrinth":
      return { label: "Modrinth", className: "bg-emerald-400/10 text-emerald-300 border border-emerald-400/20" };
    case "curseforge":
      return { label: "CurseForge", className: "bg-orange-400/10 text-orange-300 border border-orange-400/20" };
    case "nexus":
      return { label: "Nexus Mods", className: "bg-amber-400/10 text-amber-300 border border-amber-400/20" };
    default:
      return { label: sourceId || "Local", className: "bg-white/5 text-ink-soft border border-line" };
  }
}

export function SourceBadge({ sourceId }: { sourceId: string }) {
  const st = sourceStyle(sourceId);
  return <span className={cn("badge", st.className)}>{st.label}</span>;
}

export function ModIcon({ name, iconUrl, size = 48, className, rounded = "rounded-[13px]" }: { name: string; iconUrl?: string; size?: number; className?: string; rounded?: string }) {
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    setFailed(false);
  }, [iconUrl]);
  const showImg = !!iconUrl && !failed;
  return (
    <div
      className={cn("relative shrink-0 overflow-hidden flex items-center justify-center border border-white/10 shadow-inner", rounded, className)}
      style={{ width: size, height: size, background: showImg ? "rgba(255,255,255,0.04)" : gradientFor(name || "?") }}
    >
      {showImg ? (
        <img src={iconUrl} alt="" className="w-full h-full object-cover" onError={() => setFailed(true)} draggable={false} />
      ) : (
        <span className="font-extrabold text-black/65 select-none leading-none" style={{ fontSize: Math.round(size * 0.42) }}>
          {(name || "?").trim().charAt(0).toUpperCase()}
        </span>
      )}
    </div>
  );
}

export function Checkbox({
  checked,
  onChange,
  className,
  title,
  disabled,
  indeterminate
}: {
  checked: boolean;
  onChange: (v: boolean) => void;
  className?: string;
  title?: string;
  disabled?: boolean;
  indeterminate?: boolean;
}) {
  return (
    <button
      type="button"
      title={title}
      disabled={disabled}
      aria-checked={indeterminate ? "mixed" : checked}
      role="checkbox"
      onClick={(e) => {
        e.stopPropagation();
        onChange(!checked);
      }}
      className={cn(
        "w-[18px] h-[18px] rounded-[6px] border flex items-center justify-center transition-all shrink-0 focus-ring",
        checked || indeterminate ? "bg-kiwi border-kiwi text-kiwi-ink" : "border-line-strong bg-white/[0.04] hover:border-white/35 text-transparent",
        disabled && "opacity-40 cursor-default",
        className
      )}
    >
      {indeterminate && !checked ? <span className="w-[8px] h-[2px] rounded-full bg-kiwi-ink" /> : <Check size={13} strokeWidth={3.4} />}
    </button>
  );
}

export function Toggle({ checked, onChange, disabled, title }: { checked: boolean; onChange: (v: boolean) => void; disabled?: boolean; title?: string }) {
  return (
    <button
      type="button"
      role="switch"
      aria-checked={checked}
      title={title}
      disabled={disabled}
      onClick={(e) => {
        e.stopPropagation();
        onChange(!checked);
      }}
      className={cn(
        "relative w-[38px] h-[22px] rounded-full transition-colors shrink-0 focus-ring",
        checked ? "bg-kiwi" : "bg-white/10",
        disabled && "opacity-40 cursor-default"
      )}
    >
      <span className={cn("absolute top-[3px] w-4 h-4 rounded-full bg-white shadow-md transition-all duration-150", checked ? "left-[19px]" : "left-[3px]")} />
    </button>
  );
}

export function StarButton({ active, onClick, size = 17, className, title }: { active: boolean; onClick: () => void; size?: number; className?: string; title?: string }) {
  return (
    <button
      type="button"
      title={title ?? (active ? "Retirer des favoris" : "Ajouter aux favoris")}
      onClick={(e) => {
        e.stopPropagation();
        onClick();
      }}
      className={cn(
        "w-8 h-8 rounded-[9px] flex items-center justify-center border transition-all focus-ring",
        active ? "bg-banana/15 border-banana/40 text-banana" : "border-transparent text-faint hover:text-banana hover:bg-white/5 hover:border-line",
        className
      )}
    >
      <Star size={size} fill={active ? "currentColor" : "none"} strokeWidth={1.9} />
    </button>
  );
}

export function Spinner({ size = 16, className }: { size?: number; className?: string }) {
  return <Loader2 size={size} className={cn("anim-spin", className)} />;
}

export function PoseImg({ pose, size = 84, className }: { pose: number; size?: number; className?: string }) {
  return (
    <img
      src={POSE_ASSETS[pose] ?? POSE_ASSETS[1]}
      alt=""
      draggable={false}
      data-asset={`banane-pose-${pose}`}
      className={cn("select-none object-contain drop-shadow-[0_10px_25px_rgba(0,0,0,0.45)]", className)}
      style={{ width: size, height: size }}
    />
  );
}

export function EmptyState({ pose = 3, title, text, children }: { pose?: number; title: string; text?: string; children?: ReactNode }) {
  return (
    <div className="flex flex-col items-center justify-center text-center py-14 px-6 anim-fade">
      <div className="w-[132px] h-[132px] rounded-[32px] bg-gradient-to-b from-white/[0.06] to-transparent border border-line flex items-center justify-center mb-5">
        <PoseImg pose={pose} size={96} />
      </div>
      <div className="text-[16px] font-bold tracking-tight">{title}</div>
      {text && <div className="text-[13px] text-muted mt-1.5 max-w-[420px] leading-relaxed">{text}</div>}
      {children && <div className="mt-5 flex items-center gap-2">{children}</div>}
    </div>
  );
}

export function Modal({
  title,
  subtitle,
  icon,
  width = 560,
  onClose,
  children,
  footer,
  bodyClass,
  hideClose
}: {
  title: ReactNode;
  subtitle?: ReactNode;
  icon?: ReactNode;
  width?: number;
  onClose: () => void;
  children: ReactNode;
  footer?: ReactNode;
  bodyClass?: string;
  hideClose?: boolean;
}) {
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === "Escape" && !hideClose) {
        e.stopPropagation();
        onClose();
      }
    };
    window.addEventListener("keydown", onKey, true);
    return () => window.removeEventListener("keydown", onKey, true);
  }, [onClose, hideClose]);

  return createPortal(
    <div className="fixed inset-0 z-50 flex items-center justify-center p-6 anim-fade">
      <div className="absolute inset-0 bg-black/65 backdrop-blur-[5px]" onMouseDown={() => !hideClose && onClose()} />
      <div
        className="relative w-full card shadow-2xl shadow-black/60 anim-pop flex flex-col max-h-[88vh]"
        style={{ maxWidth: width, background: "#12161f" }}
      >
        <div className="flex items-start gap-3 px-5 pt-4 pb-3.5 border-b border-line shrink-0">
          {icon}
          <div className="min-w-0 flex-1">
            <div className="text-[15px] font-bold tracking-tight leading-snug">{title}</div>
            {subtitle && <div className="text-[12px] text-muted mt-0.5 leading-relaxed">{subtitle}</div>}
          </div>
          {!hideClose && (
            <button className="btn btn-ghost btn-icon -mr-1.5 -mt-1" onClick={onClose} aria-label="Fermer">
              <X size={16} />
            </button>
          )}
        </div>
        <div className={cn("px-5 py-4 overflow-y-auto", bodyClass)}>{children}</div>
        {footer && <div className="px-5 py-3.5 border-t border-line flex items-center justify-end gap-2 shrink-0">{footer}</div>}
      </div>
    </div>,
    document.body
  );
}

function escapeHtml(s: string): string {
  return s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
}

export function Markdown({ markdown, baseUrl }: { markdown: string; baseUrl?: string }) {
  const html = useMemo(() => {
    if (!markdown) return "";
    let raw: string;
    try {
      raw = marked.parse(markdown, { async: false, gfm: true, breaks: false }) as string;
    } catch {
      raw = `<p>${escapeHtml(markdown)}</p>`;
    }
    let clean = DOMPurify.sanitize(raw, {
      ADD_ATTR: ["target", "rel"],
      FORBID_TAGS: ["style", "form", "input", "button", "iframe", "object", "embed"],
      FORBID_ATTR: ["style", "onerror", "onload"]
    });
    if (baseUrl) {
      try {
        const doc = new DOMParser().parseFromString(`<div id="r">${clean}</div>`, "text/html");
        doc.querySelectorAll("img").forEach((img) => {
          const src = img.getAttribute("src") || "";
          if (src && !/^(https?:|data:)/i.test(src)) {
            try {
              img.setAttribute("src", new URL(src, baseUrl).toString());
            } catch {
              /* ignore */
            }
          }
        });
        clean = doc.getElementById("r")?.innerHTML ?? clean;
      } catch {
        /* ignore */
      }
    }
    return clean;
  }, [markdown, baseUrl]);

  const onClick = (e: ReactMouseEvent) => {
    const a = (e.target as HTMLElement).closest("a");
    if (!a) return;
    const href = a.getAttribute("href") ?? "";
    e.preventDefault();
    if (/^https?:/i.test(href)) external.open(href);
  };

  if (!html) return <p className="text-muted italic text-[13px]">Aucune description fournie.</p>;
  return <div className="prose-kiwi" onClick={onClick} dangerouslySetInnerHTML={{ __html: html }} />;
}

export function Field({ label, hint, children, className }: { label: string; hint?: string; children: ReactNode; className?: string }) {
  return (
    <label className={cn("block", className)}>
      <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">{label}</div>
      {children}
      {hint && <div className="text-[11.5px] text-faint mt-1.5 leading-relaxed">{hint}</div>}
    </label>
  );
}

export function Kbd({ children }: { children: ReactNode }) {
  return <span className="kbd">{children}</span>;
}
