import { useCallback, useEffect, useRef, useState } from "react";
import { ArrowDown, ArrowUp, ExternalLink, Eye, EyeOff, Save, Tag, Trash2, TriangleAlert } from "lucide-react";
import { call } from "./bridge";
import { Spinner, cn } from "./lib";
import type { AppState, PriceOffer, PriceResult, SettingsInfo } from "./types";

const PROVIDER_META: Record<string, { label: string; detail: string }> = {
  cheapshark: { label: "CheapShark", detail: "Sans clé · prix en USD" },
  steam: { label: "Steam", detail: "Identifiant Steam requis" },
  itad: { label: "IsThereAnyDeal", detail: "Clé personnelle requise" }
};

export const PRICE_COUNTRIES: { code: string; label: string }[] = [
  { code: "FR", label: "France" },
  { code: "BE", label: "Belgique" },
  { code: "CH", label: "Suisse" },
  { code: "CA", label: "Canada" },
  { code: "LU", label: "Luxembourg" },
  { code: "DE", label: "Allemagne" },
  { code: "ES", label: "Espagne" },
  { code: "IT", label: "Italie" },
  { code: "GB", label: "Royaume-Uni" },
  { code: "US", label: "États-Unis" },
  { code: "NL", label: "Pays-Bas" },
  { code: "PT", label: "Portugal" },
  { code: "AT", label: "Autriche" },
  { code: "IE", label: "Irlande" },
  { code: "AU", label: "Australie" },
  { code: "JP", label: "Japon" },
  { code: "BR", label: "Brésil" },
  { code: "PL", label: "Pologne" },
  { code: "SE", label: "Suède" },
  { code: "DK", label: "Danemark" },
  { code: "NO", label: "Norvège" },
  { code: "FI", label: "Finlande" },
  { code: "CZ", label: "Tchéquie" },
  { code: "SK", label: "Slovaquie" }
];

export function normalizePriceOrder(order?: string[] | null): string[] {
  const known = ["cheapshark", "steam", "itad"];
  const result: string[] = [];
  for (const id of order ?? []) {
    const v = (id ?? "").trim().toLowerCase();
    if (known.includes(v) && !result.includes(v)) result.push(v);
  }
  for (const id of known) if (!result.includes(id)) result.push(id);
  return result;
}

export function formatPrice(value: number, currency?: string): string {
  const code = /^[A-Z]{3}$/.test((currency ?? "").toUpperCase()) ? (currency ?? "").toUpperCase() : "EUR";
  try {
    return new Intl.NumberFormat("fr-FR", { style: "currency", currency: code }).format(value);
  } catch {
    return `${value.toFixed(2)} ${code}`;
  }
}

const MESSAGE_BY_STATUS: Record<string, string> = {
  disabled: "Prix et promotions désactivés",
  not_found: "Jeu non trouvé",
  no_key: "Clé IsThereAnyDeal non renseignée",
  no_offer: "Aucune offre disponible",
  unavailable: "Prix indisponible pour le moment"
};

type PriceTarget = { key: string; name: string; steamAppId?: number | null };

export function PricePanel(props: {
  settings: SettingsInfo;
  target: PriceTarget;
  variant: "full" | "compact";
  autoLoad?: boolean;
  onToast?: (kind: "success" | "error" | "info", title: string, message?: string) => void;
}) {
  const { settings, target, variant } = props;
  const enabled = !!settings.priceEnabled;
  const auto = props.autoLoad ?? variant === "full";
  const orderKey = normalizePriceOrder(settings.priceProviderOrder).join(",");
  const [result, setResult] = useState<PriceResult | null>(null);
  const [loading, setLoading] = useState(false);
  const [started, setStarted] = useState(false);
  const [opening, setOpening] = useState(false);
  const [openError, setOpenError] = useState("");
  const seq = useRef(0);

  const load = useCallback(async () => {
    const mySeq = ++seq.current;
    setStarted(true);
    setLoading(true);
    setOpenError("");
    try {
      const r = await call<PriceResult>("priceGet", {
        key: target.key,
        name: target.name,
        steamAppId: target.steamAppId ?? null
      });
      if (seq.current === mySeq) setResult(r);
    } catch {
      if (seq.current === mySeq) {
        setResult({
          status: "unavailable",
          message: "Prix indisponible pour le moment",
          provider: "",
          providerLabel: "",
          attribution: "",
          gameTitle: "",
          currency: "",
          historicalLow: null,
          historicalLowCurrency: "",
          offers: [],
          fromCache: false,
          fetchedAtUtc: ""
        });
      }
    } finally {
      if (seq.current === mySeq) setLoading(false);
    }
  }, [target.key, target.name, target.steamAppId]);

  useEffect(() => {
    seq.current += 1;
    setResult(null);
    setStarted(false);
    setLoading(false);
    setOpenError("");
  }, [target.key, target.name, target.steamAppId, enabled, orderKey, settings.priceCountry, settings.priceSteamEnabled, settings.itadKeySet]);

  useEffect(() => {
    if (!enabled || !auto) return;
    void load();
  }, [enabled, auto, load, orderKey, settings.priceCountry, settings.priceSteamEnabled, settings.itadKeySet]);

  const viewOffer = useCallback(
    async (offer: PriceOffer, provider: string) => {
      if (!offer.url || opening) return;
      setOpening(true);
      setOpenError("");
      try {
        await call("priceOpenOffer", { url: offer.url, provider });
      } catch (e: any) {
        setOpenError(e?.message || "Lien d'offre indisponible.");
      } finally {
        setOpening(false);
      }
    },
    [opening]
  );

  if (!enabled) {
    if (variant === "compact") return null;
    return (
      <div className="rounded-[15px] border border-line bg-white/[0.02] px-4 py-2.5 text-[11.5px] text-faint" data-testid="price-disabled">
        Prix et promotions désactivés. Activez-les dans Réglages &gt; Prix et promotions.
      </div>
    );
  }

  if (variant === "compact" && !started) {
    return (
      <button
        type="button"
        className="mt-2 inline-flex items-center justify-center gap-1.5 rounded-full border border-line bg-white/[0.03] px-2.5 py-1 text-[10.5px] font-semibold text-muted hover:text-kiwi hover:border-kiwi/40 transition-colors focus-ring"
        data-testid="price-load"
        onClick={() => void load()}
      >
        <Tag size={11} /> Afficher le prix
      </button>
    );
  }

  const status = loading && !result ? "loading" : result?.status ?? "loading";
  const message = result?.message || MESSAGE_BY_STATUS[status] || "";
  const offers = result?.offers ?? [];
  const best = offers[0];
  const currency = result?.currency || best?.currency || "";
  const attribution = result?.attribution || "";
  const compact = variant === "compact";

  return (
    <div
      className={cn(
        "min-w-0",
        compact
          ? "mt-2 rounded-[12px] border border-kiwi/20 bg-kiwi/[0.05] px-2.5 py-2"
          : "rounded-[18px] border border-kiwi/20 bg-gradient-to-br from-kiwi/[0.06] via-panel to-panel p-4"
      )}
      data-testid="price-panel"
      data-price-status={status}
      data-price-provider={result?.provider ?? ""}
    >
      {!compact && (
        <div className="flex items-center justify-between gap-2 mb-2.5">
          <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-ink-soft flex items-center gap-2">
            <Tag size={13} className="text-kiwi" /> Prix et promotions
          </div>
          {result?.fromCache && <span className="text-[10.5px] text-faint">cache 6 h</span>}
        </div>
      )}

      {status === "loading" ? (
        <div className={cn("flex items-center gap-2 text-muted", compact ? "text-[10.5px]" : "text-[12px]")} data-testid="price-loading">
          <Spinner size={compact ? 11 : 14} /> Recherche des prix…
        </div>
      ) : status === "ok" && best ? (
        <div className="min-w-0" data-testid="price-result">
          <div className={cn("flex items-center gap-2 flex-wrap", compact && "gap-1.5")}>
            <span className={cn("font-extrabold text-kiwi tabular-nums", compact ? "text-[14px]" : "text-[21px]")} data-testid="price-best-price">
              {formatPrice(best.price, currency)}
            </span>
            {best.discountPercent > 0 && (
              <span
                className={cn(
                  "rounded-full bg-kiwi/15 text-kiwi border border-kiwi/30 font-bold tabular-nums",
                  compact ? "px-1.5 py-0 text-[9.5px]" : "px-2 py-0.5 text-[11px]"
                )}
                data-testid="price-best-discount"
              >
                -{best.discountPercent} %
              </span>
            )}
            <span className={cn("font-semibold text-ink-soft truncate", compact ? "text-[10.5px]" : "text-[12.5px]")} data-testid="price-best-store">
              {best.store}
            </span>
            {best.regularPrice > best.price && (
              <span className={cn("line-through text-faint tabular-nums", compact ? "text-[9.5px]" : "text-[11px]")}>
                {formatPrice(best.regularPrice, best.currency || currency)}
              </span>
            )}
            {best.url && (
              <button
                type="button"
                className={cn(
                  "btn btn-primary btn-sm",
                  compact ? "!h-6 !px-2 !text-[10px] ml-auto" : "ml-auto"
                )}
                data-testid="price-view-offer"
                disabled={opening}
                onClick={() => void viewOffer(best, result?.provider ?? "")}
                title="Ouvrir l'offre dans le navigateur par défaut"
              >
                {opening ? <Spinner size={12} /> : <ExternalLink size={12} />} Voir l'offre
              </button>
            )}
          </div>

          {result?.historicalLow != null && (
            <div className={cn("text-faint mt-1.5", compact ? "text-[9.5px]" : "text-[11px]")} data-testid="price-historical-low">
              Plus bas historique : <span className="text-ink-soft font-semibold">{formatPrice(result.historicalLow, result.historicalLowCurrency || currency)}</span>
            </div>
          )}

          {!compact && offers.length > 1 && (
            <div className="mt-3 pt-2.5 border-t border-line space-y-1.5" data-testid="price-offers">
              <div className="text-[10.5px] font-semibold uppercase tracking-[0.06em] text-faint">Autres offres</div>
              {offers.slice(1).map((o, idx) => (
                <div key={`${o.store}-${idx}`} className="flex items-center gap-2 flex-wrap text-[11.5px]" data-testid="price-offer">
                  <span className="font-semibold text-ink-soft truncate" data-testid="price-offer-store">{o.store}</span>
                  {o.discountPercent > 0 && <span className="rounded-full bg-kiwi/12 text-kiwi border border-kiwi/25 px-1.5 py-0 text-[10px] font-bold tabular-nums">-{o.discountPercent} %</span>}
                  <span className="tabular-nums text-kiwi font-bold" data-testid="price-offer-price">{formatPrice(o.price, o.currency || currency)}</span>
                  {o.regularPrice > o.price && <span className="line-through text-faint tabular-nums text-[10.5px]">{formatPrice(o.regularPrice, o.currency || currency)}</span>}
                  {o.url && (
                    <button
                      type="button"
                      className="btn btn-sm ml-auto !h-6 !px-2 !text-[10.5px]"
                      data-testid="price-offer-open"
                      disabled={opening}
                      onClick={() => void viewOffer(o, result?.provider ?? "")}
                    >
                      <ExternalLink size={11} /> Voir l'offre
                    </button>
                  )}
                </div>
              ))}
            </div>
          )}

          {openError && (
            <div className="text-[10.5px] text-warn mt-1.5 flex items-center gap-1" data-testid="price-open-error">
              <TriangleAlert size={11} /> {openError}
            </div>
          )}
        </div>
      ) : (
        <div className={cn("flex items-center gap-1.5 text-muted", compact ? "text-[10.5px]" : "text-[12px]")} data-testid="price-message" data-price-status={status}>
          {status === "not_found" && <span data-testid="price-not-found">Jeu non trouvé</span>}
          {status === "no_key" && <span data-testid="price-no-key">Clé IsThereAnyDeal non renseignée</span>}
          {status !== "not_found" && status !== "no_key" && <span>{message}</span>}
        </div>
      )}

      {attribution && (
        <div className={cn("text-faint", compact ? "text-[9px] mt-1" : "text-[10.5px] mt-2.5")} data-testid="price-attribution">
          {attribution}
        </div>
      )}
    </div>
  );
}

export function PriceSettingsCard(props: {
  settings: SettingsInfo;
  onToast: (kind: "success" | "error" | "info", title: string, message?: string) => void;
  onRefreshState: () => Promise<void>;
}) {
  const { settings } = props;
  const [busy, setBusy] = useState<string | null>(null);
  const [keyInput, setKeyInput] = useState("");
  const [showKey, setShowKey] = useState(false);
  const order = normalizePriceOrder(settings.priceProviderOrder);

  const save = useCallback(
    async (what: string, args: Record<string, unknown>, toastTitle?: string): Promise<boolean> => {
      setBusy(what);
      try {
        await call<AppState>("saveSettings", args);
        await props.onRefreshState();
        if (toastTitle) props.onToast("success", toastTitle);
        return true;
      } catch (e: any) {
        props.onToast("error", "Réglages des prix non enregistrés", e?.message);
        return false;
      } finally {
        setBusy(null);
      }
    },
    [props.onRefreshState, props.onToast]
  );

  const moveProvider = (index: number, delta: number) => {
    const nextIndex = index + delta;
    if (nextIndex < 0 || nextIndex >= order.length) return;
    const next = [...order];
    [next[index], next[nextIndex]] = [next[nextIndex], next[index]];
    void save("order", { priceProviderOrder: next });
  };

  const saveItadKey = async () => {
    const value = keyInput.trim();
    if (value.length === 0) return;
    const ok = await save("itad-key", { itadKey: value }, "Clé API IsThereAnyDeal enregistrée");
    if (ok) setKeyInput("");
  };

  const deleteItadKey = async () => {
    await save("itad-key", { itadKey: "" }, "Clé API IsThereAnyDeal supprimée");
  };

  const clearCache = async () => {
    setBusy("cache");
    try {
      await call("priceClearCache");
      props.onToast("success", "Cache des prix vidé");
    } catch (e: any) {
      props.onToast("error", "Nettoyage du cache des prix impossible", e?.message);
    } finally {
      setBusy(null);
    }
  };

  return (
    <div className="card p-5" data-testid="price-settings-card" data-setting="prices">
      <div className="flex items-start justify-between gap-4">
        <div>
          <div className="text-[12px] font-bold uppercase tracking-[0.08em] text-faint flex items-center gap-2">
            <Tag size={13} className="text-kiwi" /> Prix et promotions
          </div>
          <div className="text-[12.5px] font-semibold mt-1.5">Afficher le meilleur prix courant des jeux</div>
          <div className="text-[11.5px] text-muted mt-0.5 leading-relaxed">
            Désactivé par défaut. Recherche à la demande sur la fiche d'un jeu et la grille de bibliothèque, sans compte ni clé obligatoire.
          </div>
        </div>
        <button
          type="button"
          role="switch"
          aria-checked={!!settings.priceEnabled}
          aria-label="Activer les prix et promotions"
          data-testid="price-enabled-toggle"
          disabled={busy != null}
          onClick={() => void save("enabled", { priceEnabled: !settings.priceEnabled }, settings.priceEnabled ? "Prix et promotions désactivés" : "Prix et promotions activés")}
          className={cn("relative w-[38px] h-[22px] rounded-full transition-colors shrink-0 focus-ring", settings.priceEnabled ? "bg-kiwi" : "bg-white/10", busy != null && "opacity-50")}
        >
          <span className={cn("absolute top-[3px] w-4 h-4 rounded-full bg-white shadow-md transition-all duration-150", settings.priceEnabled ? "left-[19px]" : "left-[3px]")} />
        </button>
      </div>

      <div className="grid grid-cols-1 md:grid-cols-2 gap-3 mt-4">
        <label className="block">
          <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Pays pour les prix</div>
          <select
            className="input h-8 text-[12px]"
            data-testid="price-country"
            value={settings.priceCountry || "FR"}
            disabled={busy != null}
            onChange={(e) => void save("country", { priceCountry: e.target.value })}
          >
            {PRICE_COUNTRIES.map((c) => (
              <option key={c.code} value={c.code}>
                {c.label} ({c.code})
              </option>
            ))}
          </select>
          <div className="text-[10.5px] text-faint mt-1">Utilisé par Steam et IsThereAnyDeal ; CheapShark publie ses prix en USD.</div>
        </label>
        <div>
          <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Steam (fournisseur secondaire)</div>
          <div className="flex items-center justify-between gap-3 rounded-[11px] border border-line bg-white/[0.02] px-3 py-1.5">
            <div className="text-[11.5px] text-muted leading-snug">Utiliser le prix Steam quand l'identifiant Steam du jeu est connu.</div>
            <button
              type="button"
              role="switch"
              aria-checked={!!settings.priceSteamEnabled}
              aria-label="Activer le fournisseur Steam"
              data-testid="price-steam-toggle"
              disabled={busy != null}
              onClick={() => void save("steam", { priceSteamEnabled: !settings.priceSteamEnabled })}
              className={cn("relative w-[38px] h-[22px] rounded-full transition-colors shrink-0 focus-ring", settings.priceSteamEnabled ? "bg-kiwi" : "bg-white/10", busy != null && "opacity-50")}
            >
              <span className={cn("absolute top-[3px] w-4 h-4 rounded-full bg-white shadow-md transition-all duration-150", settings.priceSteamEnabled ? "left-[19px]" : "left-[3px]")} />
            </button>
          </div>
        </div>
      </div>

      <div className="mt-4">
        <div className="text-[11.5px] font-semibold text-ink-soft mb-1.5">Priorité des fournisseurs</div>
        <div className="text-[10.5px] text-faint mb-2 leading-relaxed">
          Un seul fournisseur est interrogé par recherche : le premier actif dans cet ordre. Aucune fusion d'offres entre sources.
        </div>
        <div className="space-y-1.5" data-testid="price-priority-list">
          {order.map((id, index) => {
            const meta = PROVIDER_META[id] ?? { label: id, detail: "" };
            return (
              <div key={id} className="flex items-center gap-2 rounded-[11px] border border-line bg-white/[0.02] px-3 py-1.5" data-testid={`price-priority-${id}`}>
                <span className="w-5 h-5 rounded-full bg-white/[0.05] border border-line text-[10px] font-bold text-muted flex items-center justify-center shrink-0">{index + 1}</span>
                <span className="text-[12px] font-semibold text-ink-soft">{meta.label}</span>
                <span className="text-[10.5px] text-faint truncate">{meta.detail}</span>
                {id === "itad" && !settings.itadKeySet && <span className="badge bg-warn/10 text-warn border border-warn/25 text-[9.5px] ml-auto">Clé non renseignée</span>}
                <div className={cn("flex items-center gap-1", id === "itad" && !settings.itadKeySet ? "ml-1" : "ml-auto")}>
                  <button
                    type="button"
                    className="w-6 h-6 rounded-[8px] border border-line bg-white/[0.03] text-muted hover:text-kiwi disabled:opacity-30 flex items-center justify-center"
                    data-testid={`price-move-up-${id}`}
                    aria-label={`Monter ${meta.label}`}
                    disabled={index === 0 || busy != null}
                    onClick={() => moveProvider(index, -1)}
                  >
                    <ArrowUp size={12} />
                  </button>
                  <button
                    type="button"
                    className="w-6 h-6 rounded-[8px] border border-line bg-white/[0.03] text-muted hover:text-kiwi disabled:opacity-30 flex items-center justify-center"
                    data-testid={`price-move-down-${id}`}
                    aria-label={`Descendre ${meta.label}`}
                    disabled={index === order.length - 1 || busy != null}
                    onClick={() => moveProvider(index, 1)}
                  >
                    <ArrowDown size={12} />
                  </button>
                </div>
              </div>
            );
          })}
        </div>
      </div>

      <div className="border-t border-line my-3.5" />

      <div>
        <div className="text-[12.5px] font-semibold flex items-center gap-1.5">
          <span>Clé API IsThereAnyDeal</span>
          <span className="text-[10px] font-normal text-faint">(optionnelle)</span>
        </div>
        <div className="text-[11.5px] text-muted mt-1 leading-relaxed">
          Chiffrée par DPAPI (utilisateur Windows) dans <span className="font-mono text-[11px] text-ink-soft">secrets\isthereanydeal.dpapi</span>, jamais en clair dans settings.json, l'état ou les logs.{" "}
          <span data-testid="price-itad-status" className={settings.itadKeySet ? "text-kiwi font-semibold" : "text-warn font-semibold"}>
            {settings.itadKeySet ? "Une clé est enregistrée." : "Clé IsThereAnyDeal non renseignée"}
          </span>
        </div>
        <div className="flex gap-2 mt-3 flex-wrap">
          <div className="relative flex-1 min-w-[180px]">
            <input
              type={showKey ? "text" : "password"}
              className="input pr-9 font-mono text-[12px] h-9"
              data-testid="price-itad-key"
              value={keyInput}
              onChange={(e) => setKeyInput(e.target.value)}
              placeholder={settings.itadKeySet ? "•••••• (clé enregistrée)" : "Colle ta clé API IsThereAnyDeal ici"}
              spellCheck={false}
              autoComplete="off"
            />
            <button type="button" className="absolute right-2.5 top-1/2 -translate-y-1/2 text-faint hover:text-ink" onClick={() => setShowKey((v) => !v)} title={showKey ? "Masquer" : "Afficher"}>
              {showKey ? <EyeOff size={14} /> : <Eye size={14} />}
            </button>
          </div>
          <button
            type="button"
            className="btn btn-primary h-9"
            data-testid="price-itad-save"
            disabled={keyInput.trim().length === 0 || busy != null}
            onClick={() => void saveItadKey()}
          >
            {busy === "itad-key" ? <Spinner size={14} /> : <Save size={14} />} Enregistrer
          </button>
          {settings.itadKeySet && (
            <button type="button" className="btn btn-danger h-9" data-testid="price-itad-delete" disabled={busy != null} onClick={() => void deleteItadKey()}>
              Supprimer
            </button>
          )}
        </div>
        <div className="text-[10.5px] text-faint mt-1.5 leading-relaxed">
          L'enregistrement de nouvelles applications IsThereAnyDeal est en pause : une clé existante reste nécessaire pour activer ce fournisseur.
        </div>
      </div>

      <div className="border-t border-line my-3.5" />

      <div className="flex items-start justify-between gap-3 flex-wrap">
        <div className="text-[11px] text-faint leading-relaxed" data-testid="price-settings-attribution">
          Prix fournis par CheapShark · Prix fournis par Steam · Prix fournis par IsThereAnyDeal selon le fournisseur actif.
          <br />
          Cache local des prix : 6 h dans <span className="font-mono text-[10.5px] text-ink-soft">price-cache\</span> (dossier des données KiwiHub, jamais settings.json). Requêtes espacées par fournisseur.
        </div>
        <button type="button" className="btn btn-sm shrink-0" data-testid="price-clear-cache" disabled={busy != null} onClick={() => void clearCache()}>
          {busy === "cache" ? <Spinner size={13} /> : <Trash2 size={13} />} Vider le cache des prix
        </button>
      </div>
    </div>
  );
}
