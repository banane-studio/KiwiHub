import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import {
  BadgePercent, Bookmark, ChevronLeft, ChevronRight, ExternalLink, Library,
  RefreshCw, Search, Star, Tag, Target, Trash2
} from "lucide-react";
import { call } from "./bridge";
import { EmptyState, Modal, Spinner, cn } from "./lib";
import { formatPrice } from "./PricePanel";
import type {
  AppState, PriceOffer, PriceWatchItem, PriceWatchState, PromoCatalogResult,
  PromoDeal, PromoGameDetail, PromoStore
} from "./types";

type ToastFn = (kind: "success" | "error" | "info", title: string, message?: string) => void;

interface PromotionsPageProps {
  state: AppState;
  onToast: ToastFn;
  initialWatchState: PriceWatchState | null;
  onWatchStateChange: (state: PriceWatchState) => void;
}

const SORTS: { id: string; label: string }[] = [
  { id: "popularity", label: "Popularité" },
  { id: "price", label: "Prix croissant" },
  { id: "discount", label: "Réduction" },
  { id: "recent", label: "Récence" }
];

const PAGE_SIZE = 24;

function errorText(e: unknown): string {
  const raw = e instanceof Error ? e.message : String(e ?? "");
  return raw.trim() || "Erreur réseau";
}

function thumbUrl(raw: string): string {
  return /^https:\/\//i.test(raw) ? raw : "";
}

function ratingLabel(v: number | null): string {
  if (v == null || !Number.isFinite(v)) return "";
  return v.toFixed(1);
}

export function PromotionsPage({ state, onToast, initialWatchState, onWatchStateChange }: PromotionsPageProps) {
  const priceEnabled = !!state.settings.priceEnabled;
  const [tab, setTab] = useState<"deals" | "watch">("deals");
  const [queryInput, setQueryInput] = useState("");
  const [query, setQuery] = useState("");
  const [storeId, setStoreId] = useState("");
  const [maxPrice, setMaxPrice] = useState("");
  const [minDiscount, setMinDiscount] = useState("");
  const [minRating, setMinRating] = useState("");
  const [sort, setSort] = useState("popularity");
  const [page, setPage] = useState(0);
  const [reloadTick, setReloadTick] = useState(0);
  const [catalog, setCatalog] = useState<PromoCatalogResult | null>(null);
  const [stores, setStores] = useState<PromoStore[]>([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [watch, setWatch] = useState<PriceWatchState | null>(initialWatchState);
  const [detailId, setDetailId] = useState("");
  const [detail, setDetail] = useState<PromoGameDetail | null>(null);
  const [detailLoading, setDetailLoading] = useState(false);
  const [detailError, setDetailError] = useState("");
  const [offerError, setOfferError] = useState("");
  const [watchBusy, setWatchBusy] = useState("");
  const [targetInput, setTargetInput] = useState("");
  const catalogSeq = useRef(0);
  const detailSeq = useRef(0);

  const applyWatchState = useCallback((next: PriceWatchState) => {
    setWatch(next);
    onWatchStateChange(next);
  }, [onWatchStateChange]);

  useEffect(() => {
    if (initialWatchState) setWatch(initialWatchState);
  }, [initialWatchState]);

  // Verification a l'ouverture de la page (le pont limite a une fois par 6 h).
  useEffect(() => {
    if (!priceEnabled) return;
    let cancelled = false;
    (async () => {
      try {
        const next = await call<PriceWatchState>("promotionsWatchCheck");
        if (!cancelled) applyWatchState(next);
      } catch {
        // Etat de suivi conserve ; erreur silencieuse.
      }
    })();
    return () => { cancelled = true; };
  }, [priceEnabled, applyWatchState]);

  // Anti-rebond de la recherche (350 ms).
  useEffect(() => {
    const handle = window.setTimeout(() => {
      const clean = queryInput.trim().slice(0, 80);
      setQuery(clean);
      setPage(0);
    }, 350);
    return () => window.clearTimeout(handle);
  }, [queryInput]);

  const requestArgs = useMemo(() => {
    const max = maxPrice.trim() === "" ? null : Number(maxPrice);
    const disc = minDiscount.trim() === "" ? 0 : Number(minDiscount);
    const rate = minRating.trim() === "" ? 0 : Number(minRating);
    return {
      query,
      storeId,
      maxPrice: max != null && Number.isFinite(max) ? max : null,
      minDiscount: Number.isFinite(disc) ? Math.max(0, Math.min(100, Math.round(disc))) : 0,
      minRating: Number.isFinite(rate) ? Math.max(0, Math.min(10, rate)) : 0,
      sort,
      page,
      pageSize: PAGE_SIZE
    };
  }, [query, storeId, maxPrice, minDiscount, minRating, sort, page]);

  useEffect(() => {
    if (!priceEnabled) {
      setCatalog(null);
      setLoading(false);
      setError("");
      return;
    }
    const seq = ++catalogSeq.current;
    setLoading(true);
    setError("");
    (async () => {
      try {
        const res = await call<PromoCatalogResult>("promotionsCatalog", requestArgs);
        if (seq !== catalogSeq.current) return;
        setCatalog(res);
        if (res.status === "disabled") {
          setError("Prix et promotions désactivés");
        } else if (res.status === "unavailable") {
          setError(res.message || "Prix indisponible pour le moment");
        } else if (res.stores && res.stores.length > 0) {
          setStores(res.stores);
        }
      } catch (e) {
        if (seq !== catalogSeq.current) return;
        setError(errorText(e));
      } finally {
        if (seq === catalogSeq.current) setLoading(false);
      }
    })();
  }, [priceEnabled, requestArgs, reloadTick]);

  const openDetail = useCallback(async (gameId: string, watchTarget?: PriceWatchItem) => {
    if (!gameId) return;
    setDetailId(gameId);
    setDetail(null);
    setDetailError("");
    setOfferError("");
    if (watchTarget) setTargetInput(watchTarget.targetPrice != null ? String(watchTarget.targetPrice) : "");
    else {
      const existing = watch?.items.find((it) => it.gameId === gameId);
      setTargetInput(existing?.targetPrice != null ? String(existing.targetPrice) : "");
    }
    const seq = ++detailSeq.current;
    setDetailLoading(true);
    try {
      const res = await call<PromoGameDetail>("promotionsGame", { gameId });
      if (seq !== detailSeq.current) return;
      setDetail(res);
      if (res.status === "unavailable") setDetailError(res.message || "Prix indisponible pour le moment");
      else if (res.status === "not_found") setDetailError(res.message || "Jeu non trouvé");
      else if (res.status === "disabled") setDetailError("Prix et promotions désactivés");
    } catch (e) {
      if (seq !== detailSeq.current) return;
      setDetailError(errorText(e));
    } finally {
      if (seq === detailSeq.current) setDetailLoading(false);
    }
  }, [watch]);

  const closeDetail = () => {
    detailSeq.current++;
    setDetailId("");
    setDetail(null);
    setDetailError("");
    setOfferError("");
    setDetailLoading(false);
  };

  const viewOffer = async (offer: PriceOffer) => {
    if (!offer.url) return;
    setOfferError("");
    try {
      await call("priceOpenOffer", { url: offer.url, provider: "cheapshark" });
    } catch (e) {
      setOfferError(errorText(e) || "Lien d'offre refusé.");
    }
  };

  const refreshWatch = async (showToast = false) => {
    if (!priceEnabled) return;
    setWatchBusy("check");
    try {
      const next = await call<PriceWatchState>("promotionsWatchCheck");
      applyWatchState(next);
      if (showToast) onToast("info", "Liste de suivi vérifiée", next.checkedCount > 0 ? `${next.checkedCount} jeu(x) mis à jour.` : "Aucune nouvelle vérification nécessaire.");
    } catch (e) {
      onToast("error", "Vérification impossible", errorText(e));
    } finally {
      setWatchBusy("");
    }
  };

  const addWatch = async () => {
    const d = detail;
    if (!d || !d.gameId) return;
    const raw = targetInput.trim().replace(",", ".");
    let target: number | null = null;
    if (raw !== "") {
      const n = Number(raw);
      if (!Number.isFinite(n) || n < 0 || n > 100000) {
        onToast("error", "Prix cible invalide", "Saisis un montant positif ou laisse vide.");
        return;
      }
      target = Math.round(n * 100) / 100;
    }
    setWatchBusy("add");
    try {
      const next = await call<PriceWatchState>("promotionsWatchAdd", {
        gameId: d.gameId, title: d.title, steamAppId: d.steamAppId, thumb: d.thumb, targetPrice: target
      });
      applyWatchState(next);
      onToast("success", next.message || "Jeu ajouté à la liste de suivi.");
    } catch (e) {
      onToast("error", "Ajout impossible", errorText(e));
    } finally {
      setWatchBusy("");
    }
  };

  const removeWatch = async (gameId: string) => {
    if (!gameId) return;
    setWatchBusy("remove:" + gameId);
    try {
      const next = await call<PriceWatchState>("promotionsWatchRemove", { gameId });
      applyWatchState(next);
      onToast("success", next.message || "Jeu retiré de la liste de suivi.");
    } catch (e) {
      onToast("error", "Retrait impossible", errorText(e));
    } finally {
      setWatchBusy("");
    }
  };

  const watched = watch?.items ?? [];
  const watchedIds = useMemo(() => new Set(watched.map((it) => it.gameId)), [watched]);
  const currentWatchItem = detail ? watched.find((it) => it.gameId === detail.gameId) : undefined;
  const deals = catalog?.deals ?? [];
  const attribution = catalog?.attribution || "Prix fournis par CheapShark";
  const currency = catalog?.currency || "USD";
  const totalPages = catalog?.totalPages ?? 0;
  const currentPage = catalog?.page ?? page;
  const hasMore = !!catalog?.hasMore;

  if (!priceEnabled) {
    return (
      <div data-testid="promotions-page" className="space-y-4">
        <EmptyState pose={3} title="Prix et promotions désactivés" text="Active les prix et promotions dans Réglages > Prix et promotions pour afficher les offres du moment." />
      </div>
    );
  }

  return (
    <div data-testid="promotions-page" className="space-y-5">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <div className="flex items-center gap-2">
            <span className="inline-flex h-8 w-8 items-center justify-center rounded-[10px] bg-kiwi/12 text-kiwi"><BadgePercent size={18} /></span>
            <h2 className="text-[20px] font-semibold text-ink">Promotions</h2>
          </div>
          <p className="mt-1 text-[12.5px] text-muted">Offres du moment, recherche par titre et suivi de prix. Aucun achat dans KiwiHub, aucune recommandation de boutique.</p>
        </div>
        <div className="rounded-[12px] border border-kiwi/20 bg-kiwi/[0.06] px-3 py-2 text-[11.5px] text-ink-soft" data-testid="promo-attribution">
          <span className="text-kiwi font-medium">{attribution}</span>
          <span className="mx-1.5 text-faint">·</span>
          <span>Prix en {currency} (CheapShark)</span>
        </div>
      </div>

      <div className="flex flex-wrap items-center gap-2">
        <button className={cn("btn btn-sm", tab === "deals" ? "btn-primary" : "btn-ghost")} onClick={() => setTab("deals")} data-testid="promo-tab-deals">
          <Tag size={14} /> Offres du moment
        </button>
        <button className={cn("btn btn-sm", tab === "watch" ? "btn-primary" : "btn-ghost")} onClick={() => setTab("watch")} data-testid="promo-tab-watch">
          <Bookmark size={14} /> Ma liste de suivi
          {watched.length > 0 && <span className="badge ml-1">{watched.length}</span>}
          {(watch?.badgeCount ?? 0) > 0 && <span className="badge border border-kiwi/30 bg-kiwi/15 text-kiwi" data-promo-badge>{watch?.badgeCount}</span>}
        </button>
      </div>

      {tab === "deals" && (
        <>
          <div className="card space-y-3 p-4">
            <div className="flex flex-col gap-2 md:flex-row md:items-center">
              <div className="relative flex-1">
                <Search size={15} className="pointer-events-none absolute left-3 top-1/2 -translate-y-1/2 text-faint" />
                <input
                  className="input h-9 w-full pl-9 text-[13px]"
                  placeholder="Rechercher un jeu (titre)…"
                  value={queryInput}
                  onChange={(e) => setQueryInput(e.target.value)}
                  data-testid="promotions-search"
                  aria-label="Rechercher un jeu"
                />
              </div>
              <select className="input h-9 text-[12.5px] md:w-[190px]" value={storeId} onChange={(e) => { setStoreId(e.target.value); setPage(0); }} data-testid="promotions-store" aria-label="Boutique">
                <option value="">Toutes les boutiques</option>
                {stores.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
              </select>
              <select className="input h-9 text-[12.5px] md:w-[165px]" value={sort} onChange={(e) => { setSort(e.target.value); setPage(0); }} data-testid="promotions-sort" aria-label="Tri">
                {SORTS.map((s) => <option key={s.id} value={s.id}>{s.label}</option>)}
              </select>
            </div>
            <div className="grid grid-cols-2 gap-2 md:grid-cols-4">
              <label className="text-[11.5px] text-muted">
                Prix maximum (USD)
                <input type="number" min="0" step="0.01" className="input mt-1 h-8 w-full text-[12px]" placeholder="Sans limite" value={maxPrice} onChange={(e) => { setMaxPrice(e.target.value); setPage(0); }} data-testid="promotions-max-price" />
              </label>
              <label className="text-[11.5px] text-muted">
                Réduction minimale (%)
                <input type="number" min="0" max="100" step="5" className="input mt-1 h-8 w-full text-[12px]" placeholder="0" value={minDiscount} onChange={(e) => { setMinDiscount(e.target.value); setPage(0); }} data-testid="promotions-min-discount" />
              </label>
              <label className="text-[11.5px] text-muted">
                Note minimale (sur 10)
                <input type="number" min="0" max="10" step="0.5" className="input mt-1 h-8 w-full text-[12px]" placeholder="0" value={minRating} onChange={(e) => { setMinRating(e.target.value); setPage(0); }} data-testid="promotions-min-rating" />
              </label>
              <div className="flex items-end">
                <button className="btn btn-ghost btn-sm w-full" onClick={() => { setQueryInput(""); setStoreId(""); setMaxPrice(""); setMinDiscount(""); setMinRating(""); setSort("popularity"); setPage(0); }} data-testid="promotions-reset">
                  Réinitialiser
                </button>
              </div>
            </div>
          </div>

          <div className="flex flex-wrap items-center justify-between gap-2 text-[12px] text-muted">
            <span>
              {loading ? "Chargement des offres…" : error ? "Offres indisponibles" : `${deals.length} offre${deals.length > 1 ? "s" : ""} affichée${deals.length > 1 ? "s" : ""}${totalPages > 0 ? ` · page ${currentPage + 1} / ${totalPages}` : ""}`}
              {catalog?.fromCache && !loading && !error && <span className="ml-2 text-faint">· cache 6 h</span>}
            </span>
            <button className="btn btn-ghost btn-sm" onClick={() => setReloadTick((n) => n + 1)} disabled={loading} data-testid="promotions-refresh">
              <RefreshCw size={13} className={loading ? "animate-spin" : ""} /> Rafraîchir
            </button>
          </div>

          {error ? (
            <div data-testid="promotions-error">
              <EmptyState pose={6} title="Promotions indisponibles" text={error}>
                <button className="btn btn-primary btn-sm" onClick={() => setReloadTick((n) => n + 1)}><RefreshCw size={14} /> Réessayer</button>
              </EmptyState>
            </div>
          ) : loading && !catalog ? (
            <div className="card flex items-center justify-center gap-2 p-10 text-[13px] text-muted" data-testid="promotions-loading">
              <Spinner size={18} /> Chargement des promotions…
            </div>
          ) : deals.length === 0 ? (
            <div data-testid="promotions-empty">
              <EmptyState pose={4} title="Aucune promotion trouvée" text={query || storeId || maxPrice || minDiscount || minRating ? "Essaie d'élargir la recherche ou de retirer un filtre." : "Aucune offre n'est disponible pour le moment. Réessaie plus tard."} />
            </div>
          ) : (
            <div className={cn("grid gap-4 sm:grid-cols-2 xl:grid-cols-3", loading && "opacity-60")} data-testid="promotions-grid">
              {deals.map((deal) => (
                <DealCard
                  key={`${deal.gameId}-${deal.storeId}`}
                  deal={deal}
                  watched={watchedIds.has(deal.gameId)}
                  onOpen={() => openDetail(deal.gameId)}
                />
              ))}
            </div>
          )}

          {!error && (currentPage > 0 || hasMore) && (
            <div className="flex items-center justify-center gap-3">
              <button className="btn btn-ghost btn-sm" disabled={page <= 0 || loading} onClick={() => setPage((p) => Math.max(0, p - 1))} data-testid="promo-prev">
                <ChevronLeft size={15} /> Précédent
              </button>
              <span className="text-[12px] text-muted">Page {currentPage + 1}{totalPages > 0 ? ` / ${totalPages}` : ""}</span>
              <button className="btn btn-ghost btn-sm" disabled={!hasMore || loading} onClick={() => setPage((p) => p + 1)} data-testid="promo-next">
                Suivant <ChevronRight size={15} />
              </button>
            </div>
          )}
        </>
      )}

      {tab === "watch" && (
        <div className="space-y-4" data-testid="promo-watch-panel">
          <div className="card flex flex-wrap items-center justify-between gap-3 p-4">
            <div>
              <h3 className="text-[14px] font-semibold text-ink">Ma liste de suivi</h3>
              <p className="mt-1 text-[12px] text-muted">Vérifiée au démarrage et à l'ouverture de la page, au plus une fois par 6 h. Aucune tâche en arrière-plan, aucune notification système.</p>
            </div>
            <button className="btn btn-ghost btn-sm" onClick={() => refreshWatch(true)} disabled={watchBusy === "check"} data-testid="promo-watch-refresh">
              <RefreshCw size={13} className={watchBusy === "check" ? "animate-spin" : ""} /> Vérifier maintenant
            </button>
          </div>
          {watched.length === 0 ? (
            <div data-testid="promo-watch-empty">
              <EmptyState pose={4} title="Liste de suivi vide" text="Ouvre la fiche d'une offre et ajoute un jeu pour suivre son prix, avec un prix cible facultatif." />
            </div>
          ) : (
            <div className="space-y-2">
              {watched.map((item) => (
                <WatchRow
                  key={item.gameId}
                  item={item}
                  busy={watchBusy === "remove:" + item.gameId}
                  onOpen={() => openDetail(item.gameId, item)}
                  onRemove={() => removeWatch(item.gameId)}
                />
              ))}
            </div>
          )}
        </div>
      )}

      {detailId && (
        <Modal
          title={detail?.title || "Détail de l'offre"}
          subtitle={`Toutes les boutiques · prix en ${detail?.currency || "USD"}`}
          icon={<Tag size={18} />}
          width={760}
          onClose={closeDetail}
        >
          <div data-testid="promo-detail">
            {detailLoading ? (
              <div className="flex items-center justify-center gap-2 py-10 text-[13px] text-muted"><Spinner size={18} /> Chargement de la fiche…</div>
            ) : detailError ? (
              <EmptyState pose={6} title="Fiche indisponible" text={detailError} />
            ) : detail ? (
              <div className="space-y-4">
                <div className="flex flex-wrap items-start gap-3">
                  {thumbUrl(detail.thumb) ? (
                    <img src={thumbUrl(detail.thumb)} alt="" className="h-20 w-[136px] rounded-[10px] border border-line object-cover" referrerPolicy="no-referrer" />
                  ) : (
                    <div className="flex h-20 w-[136px] items-center justify-center rounded-[10px] border border-line bg-white/[0.04] text-[26px] font-semibold text-faint">{(detail.title || "?").slice(0, 1).toUpperCase()}</div>
                  )}
                  <div className="min-w-0 flex-1">
                    <div className="flex flex-wrap items-center gap-2">
                      <h3 className="text-[17px] font-semibold text-ink">{detail.title || "Jeu"}</h3>
                      {detail.inLibrary && <span className="badge border border-kiwi/30 bg-kiwi/12 text-kiwi" data-testid="promo-in-library"><Library size={11} /> Dans ma bibliothèque</span>}
                    </div>
                    <div className="mt-1 flex flex-wrap items-center gap-2 text-[12px] text-muted">
                      <span>{detail.attribution || "Prix fournis par CheapShark"}</span>
                      <span className="text-faint">·</span>
                      <span>Prix en {detail.currency || "USD"}</span>
                      {detail.fromCache && <><span className="text-faint">·</span><span>cache 6 h</span></>}
                    </div>
                    {detail.historicalLow != null && Number.isFinite(detail.historicalLow) && (
                      <p className="mt-2 text-[12.5px] text-ink-soft" data-testid="promo-historical-low">
                        Plus bas historique : <span className="font-semibold text-kiwi">{formatPrice(detail.historicalLow, detail.historicalLowCurrency || detail.currency || "USD")}</span>
                      </p>
                    )}
                  </div>
                </div>

                <div className="rounded-[14px] border border-line bg-white/[0.02] p-3" data-testid="promo-watch-box">
                  <div className="flex flex-wrap items-end gap-2">
                    <label className="text-[11.5px] text-muted">
                      Prix cible (USD, optionnel)
                      <input type="number" min="0" step="0.01" className="input mt-1 h-8 w-[150px] text-[12px]" placeholder="Ex. 9.99" value={targetInput} onChange={(e) => setTargetInput(e.target.value)} data-testid="promo-watch-target" />
                    </label>
                    <button className="btn btn-primary btn-sm" onClick={addWatch} disabled={!!watchBusy} data-testid="promo-watch-add">
                      <Bookmark size={13} /> {currentWatchItem ? "Mettre à jour le suivi" : "Ajouter à ma liste de suivi"}
                    </button>
                    {currentWatchItem && (
                      <button className="btn btn-ghost btn-sm text-red-300" onClick={() => removeWatch(detail.gameId)} disabled={!!watchBusy} data-testid="promo-watch-remove">
                        <Trash2 size={13} /> Retirer
                      </button>
                    )}
                  </div>
                  {currentWatchItem?.belowTarget && (
                    <p className="mt-2 text-[11.5px] font-medium text-kiwi" data-testid="promo-watch-below">
                      <Target size={12} className="inline" /> Prix actuel sous la cible : {currentWatchItem.lastPrice != null ? formatPrice(currentWatchItem.lastPrice, detail.currency || "USD") : "—"}
                    </p>
                  )}
                </div>

                <div>
                  <h4 className="mb-2 text-[12.5px] font-semibold uppercase tracking-wide text-muted">Toutes les boutiques</h4>
                  {detail.status === "no_offer" || detail.offers.length === 0 ? (
                    <div className="rounded-[12px] border border-line bg-white/[0.02] p-5 text-center text-[12.5px] text-muted" data-testid="promo-no-offer">
                      {detail.message || "Aucune offre disponible pour ce jeu."}
                    </div>
                  ) : (
                    <div className="space-y-2" data-testid="promo-offer-list">
                      {detail.offers.map((offer, idx) => (
                        <div key={`${offer.store}-${idx}`} className="flex flex-wrap items-center gap-3 rounded-[12px] border border-line bg-white/[0.02] px-3 py-2.5">
                          <div className="min-w-0 flex-1">
                            <div className="text-[13px] font-medium text-ink">{offer.store}</div>
                            <div className="mt-0.5 flex flex-wrap items-center gap-2 text-[11.5px] text-muted">
                              <span>{formatPrice(offer.price, offer.currency || "USD")}</span>
                              {offer.regularPrice > offer.price && <span className="line-through text-faint">{formatPrice(offer.regularPrice, offer.currency || "USD")}</span>}
                              {offer.discountPercent > 0 && <span className="badge border border-kiwi/25 bg-kiwi/10 text-kiwi">-{offer.discountPercent} %</span>}
                            </div>
                          </div>
                          {offer.url ? (
                            <button className="btn btn-primary btn-sm" onClick={() => viewOffer(offer)} data-testid="promo-view-offer">
                              Voir l'offre <ExternalLink size={13} />
                            </button>
                          ) : (
                            <span className="text-[11px] text-faint">Lien indisponible</span>
                          )}
                        </div>
                      ))}
                    </div>
                  )}
                  {offerError && <p className="mt-2 text-[12px] text-red-300" data-testid="promo-offer-error">{offerError}</p>}
                </div>
                <p className="text-[11px] text-faint">Prix indicatifs susceptibles de changer. « Voir l'offre » ouvre le navigateur par défaut après validation stricte du lien CheapShark.</p>
              </div>
            ) : null}
          </div>
        </Modal>
      )}
    </div>
  );
}

function DealCard({ deal, watched, onOpen }: { deal: PromoDeal; watched: boolean; onOpen: () => void }) {
  const thumb = thumbUrl(deal.thumb);
  const [imgFailed, setImgFailed] = useState(false);
  const initial = (deal.title || "?").trim().slice(0, 1).toUpperCase() || "?";
  return (
    <button
      type="button"
      onClick={onOpen}
      className="card group flex flex-col overflow-hidden rounded-[18px] border border-line bg-panel p-0 text-left transition hover:border-kiwi/35 hover:bg-white/[0.035]"
      data-testid="promo-deal"
      data-game-id={deal.gameId}
      data-store-id={deal.storeId}
      data-price={deal.price}
      data-discount={deal.discountPercent}
    >
      <div className="relative h-[124px] w-full overflow-hidden border-b border-line bg-white/[0.03]">
        {thumb && !imgFailed ? (
          <img src={thumb} alt="" className="h-full w-full object-cover transition duration-300 group-hover:scale-[1.02]" loading="lazy" referrerPolicy="no-referrer" onError={() => setImgFailed(true)} />
        ) : (
          <div className="flex h-full w-full items-center justify-center bg-gradient-to-br from-kiwi/15 to-transparent text-[34px] font-bold text-kiwi/70">{initial}</div>
        )}
        {deal.discountPercent > 0 && (
          <span className="absolute left-2 top-2 rounded-[8px] border border-kiwi/30 bg-[#10150f]/90 px-2 py-0.5 text-[11.5px] font-bold text-kiwi">-{deal.discountPercent} %</span>
        )}
        {deal.inLibrary && (
          <span className="absolute right-2 top-2 badge border border-kiwi/30 bg-[#10150f]/90 text-kiwi" data-testid="promo-in-library"><Library size={11} /> Dans ma bibliothèque</span>
        )}
      </div>
      <div className="flex flex-1 flex-col gap-2 p-3.5">
        <div className="flex items-start justify-between gap-2">
          <h3 className="line-clamp-2 text-[13.5px] font-semibold leading-snug text-ink" title={deal.title}>{deal.title || "Jeu"}</h3>
          {watched && <Bookmark size={14} className="mt-0.5 shrink-0 text-kiwi" aria-label="Dans ma liste de suivi" />}
        </div>
        <div className="mt-auto flex flex-wrap items-end justify-between gap-2">
          <div>
            <div className="flex items-baseline gap-2">
              <span className="text-[17px] font-bold text-kiwi">{formatPrice(deal.price, deal.currency || "USD")}</span>
              {deal.regularPrice > deal.price && <span className="text-[11.5px] line-through text-faint">{formatPrice(deal.regularPrice, deal.currency || "USD")}</span>}
            </div>
            <div className="mt-0.5 text-[11.5px] text-muted">{deal.store}</div>
          </div>
          <div className="flex flex-col items-end gap-1">
            {deal.rating != null && Number.isFinite(deal.rating) && (
              <span className="inline-flex items-center gap-1 text-[11px] text-muted" data-testid="promo-rating"><Star size={11} className="text-amber-300" /> {ratingLabel(deal.rating)}/10</span>
            )}
            <span className="text-[11px] font-medium text-kiwi/80">Voir la fiche →</span>
          </div>
        </div>
      </div>
    </button>
  );
}

function WatchRow({ item, busy, onOpen, onRemove }: { item: PriceWatchItem; busy: boolean; onOpen: () => void; onRemove: () => void }) {
  const thumb = thumbUrl(item.thumb);
  const [imgFailed, setImgFailed] = useState(false);
  const initial = (item.title || "?").trim().slice(0, 1).toUpperCase() || "?";
  return (
    <div className={cn("card flex flex-wrap items-center gap-3 rounded-[15px] border p-3", item.belowTarget ? "border-kiwi/35 bg-kiwi/[0.05]" : "border-line bg-white/[0.02]")} data-testid="promo-watch-item" data-game-id={item.gameId} data-below-target={item.belowTarget ? "true" : "false"}>
      <div className="h-[54px] w-[92px] shrink-0 overflow-hidden rounded-[9px] border border-line bg-white/[0.03]">
        {thumb && !imgFailed ? <img src={thumb} alt="" className="h-full w-full object-cover" referrerPolicy="no-referrer" onError={() => setImgFailed(true)} /> : <div className="flex h-full w-full items-center justify-center text-[20px] font-bold text-kiwi/70">{initial}</div>}
      </div>
      <div className="min-w-0 flex-1">
        <div className="flex flex-wrap items-center gap-2">
          <button className="truncate text-left text-[13.5px] font-semibold text-ink hover:text-kiwi" onClick={onOpen}>{item.title || "Jeu"}</button>
          {item.belowTarget && <span className="badge border border-kiwi/30 bg-kiwi/12 text-kiwi" data-testid="promo-watch-below"><Target size={11} /> Sous la cible</span>}
        </div>
        <div className="mt-1 flex flex-wrap items-center gap-x-3 gap-y-1 text-[11.5px] text-muted">
          <span>Prix actuel : <span className="font-semibold text-ink-soft">{item.lastPrice != null ? formatPrice(item.lastPrice, "USD") : "—"}</span></span>
          <span>Cible : <span className="text-ink-soft">{item.targetPrice != null ? formatPrice(item.targetPrice, "USD") : "libre"}</span></span>
          {item.store && <span>{item.store}</span>}
          {item.discountPercent != null && item.discountPercent > 0 && <span className="text-kiwi">-{item.discountPercent} %</span>}
          {item.lastCheckedUtc && <span className="text-faint">vérifié {new Date(item.lastCheckedUtc).toLocaleDateString("fr-FR")}</span>}
        </div>
      </div>
      <div className="flex items-center gap-2">
        <button className="btn btn-ghost btn-sm" onClick={onOpen}>Fiche</button>
        <button className="btn btn-ghost btn-sm text-red-300" onClick={onRemove} disabled={busy} data-testid="promo-watch-remove"><Trash2 size={13} /> Retirer</button>
      </div>
    </div>
  );
}
