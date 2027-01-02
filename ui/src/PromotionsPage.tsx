import { useCallback, useEffect, useMemo, useRef, useState, type KeyboardEvent as ReactKeyboardEvent } from "react";
import {
  Bookmark, ChevronDown, ChevronLeft, ChevronRight, Clock, ExternalLink,
  Info, Library, RefreshCw, Search, ShieldCheck, SlidersHorizontal, Star, Store, Tag,
  Target, Trash2, TrendingDown
} from "lucide-react";
import { call } from "./bridge";
import { Modal, PoseImg, Spinner, cn } from "./lib";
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
  const [filtersOpen, setFiltersOpen] = useState<boolean>(() => {
    if (typeof window === "undefined" || !window.matchMedia) return true;
    return window.matchMedia("(min-width: 1400px)").matches;
  });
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

  const openOffer = useCallback(async (url: string, onError?: (message: string) => void) => {
    if (!url) return;
    setOfferError("");
    try {
      await call("priceOpenOffer", { url, provider: "cheapshark" });
    } catch (e) {
      const message = errorText(e) || "Lien d'offre refusé.";
      if (onError) onError(message);
      else onToast("error", "Lien d’offre refusé", message);
    }
  }, [onToast]);

  const viewOffer = async (offer: PriceOffer) => {
    if (!offer.url) return;
    await openOffer(offer.url, setOfferError);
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
  const belowCount = watched.filter((it) => it.belowTarget).length;
  const currentWatchItem = detail ? watched.find((it) => it.gameId === detail.gameId) : undefined;
  const deals = catalog?.deals ?? [];
  const attribution = catalog?.attribution || "Prix fournis par CheapShark";
  const currency = catalog?.currency || "USD";
  const totalPages = catalog?.totalPages ?? 0;
  const currentPage = catalog?.page ?? page;
  const hasMore = !!catalog?.hasMore;
  const activeFilterCount = [maxPrice.trim(), minDiscount.trim(), minRating.trim()].filter(Boolean).length;

  const resetFilters = () => {
    setQueryInput("");
    setStoreId("");
    setMaxPrice("");
    setMinDiscount("");
    setMinRating("");
    setSort("popularity");
    setPage(0);
  };

  const onTabKeyDown = (event: ReactKeyboardEvent<HTMLButtonElement>, current: "deals" | "watch") => {
    if (event.key !== "ArrowLeft" && event.key !== "ArrowRight") return;
    event.preventDefault();
    const next = current === "deals" ? "watch" : "deals";
    setTab(next);
    window.setTimeout(() => {
      document.querySelector<HTMLButtonElement>(`[data-testid="promo-tab-${next}"]`)?.focus();
    }, 0);
  };

  if (!priceEnabled) {
    return (
      <div data-testid="promotions-page" className="kh-promo-view">
        <div className="kh-state-panel">
          <div className="kh-state-art"><PoseImg pose={3} size={78} /></div>
          <h2 className="kh-state-title">Prix et promotions désactivés</h2>
          <p className="kh-state-text">Active les prix et promotions dans Réglages &gt; Prix et promotions pour afficher les offres du moment.</p>
        </div>
      </div>
    );
  }

  return (
    <div data-testid="promotions-page" className="kh-promo-view">
      <div className="kh-promo-topline">
        <div className="kh-tabs" role="tablist" aria-label="Vues des promotions">
          <button
            type="button"
            role="tab"
            id="promo-tab-deals"
            aria-selected={tab === "deals"}
            aria-controls="promo-panel-deals"
            tabIndex={tab === "deals" ? 0 : -1}
            className="kh-tab"
            onClick={() => setTab("deals")}
            onKeyDown={(e) => onTabKeyDown(e, "deals")}
            data-testid="promo-tab-deals"
          >
            <Tag /> Offres du moment
          </button>
          <button
            type="button"
            role="tab"
            id="promo-tab-watch"
            aria-selected={tab === "watch"}
            aria-controls="promo-panel-watch"
            tabIndex={tab === "watch" ? 0 : -1}
            className="kh-tab"
            onClick={() => setTab("watch")}
            onKeyDown={(e) => onTabKeyDown(e, "watch")}
            data-testid="promo-tab-watch"
          >
            <Bookmark /> Ma liste de suivi
            {watched.length > 0 && <span className="kh-count-badge">{watched.length}</span>}
            {(watch?.badgeCount ?? 0) > 0 && (
              <span className="kh-below-badge" data-promo-badge>
                <TrendingDown /> {belowCount > 0 ? `${belowCount} sous cible` : watch?.badgeCount}
              </span>
            )}
          </button>
        </div>
        <div className="kh-attribution-group" data-testid="promo-attribution">
          <span className="kh-attribution-pill"><Info /> {attribution}</span>
          <span className="kh-currency-pill"><Tag /> Prix en {currency}, sans conversion</span>
        </div>
      </div>

      {tab === "deals" && (
        <div className="kh-promo-panel" id="promo-panel-deals" role="tabpanel" aria-labelledby="promo-tab-deals">
          <section className="kh-filter-panel" aria-label="Recherche et filtres des promotions">
            <div className="kh-filter-main">
              <label className="kh-search-field kh-filter-search">
                <Search />
                <span className="sr-only">Rechercher une promotion par titre</span>
                <input
                  type="search"
                  maxLength={80}
                  placeholder="Rechercher un jeu (titre)…"
                  value={queryInput}
                  onChange={(e) => setQueryInput(e.target.value)}
                  data-testid="promotions-search"
                  aria-label="Rechercher un jeu"
                  autoComplete="off"
                />
              </label>
              <div className="kh-select-wrap kh-filter-store">
                <Store className="kh-ico-leading" aria-hidden="true" />
                <select
                  className="kh-select"
                  value={storeId}
                  onChange={(e) => { setStoreId(e.target.value); setPage(0); }}
                  data-testid="promotions-store"
                  aria-label="Boutique"
                >
                  <option value="">Toutes les boutiques</option>
                  {stores.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
                </select>
                <ChevronDown className="kh-ico-chevron" aria-hidden="true" />
              </div>
              <div className="kh-select-wrap kh-filter-sort">
                <SlidersHorizontal className="kh-ico-leading" aria-hidden="true" />
                <select
                  className="kh-select"
                  value={sort}
                  onChange={(e) => { setSort(e.target.value); setPage(0); }}
                  data-testid="promotions-sort"
                  aria-label="Tri"
                >
                  {SORTS.map((s) => <option key={s.id} value={s.id}>{s.label}</option>)}
                </select>
                <ChevronDown className="kh-ico-chevron" aria-hidden="true" />
              </div>
              <button type="button" className="kh-btn kh-btn-soft kh-btn-sm kh-filter-toggle" aria-expanded={filtersOpen} aria-controls="promo-extra-filters" onClick={() => setFiltersOpen((v) => !v)} data-testid="promotions-filter-toggle">
                <SlidersHorizontal /> Filtres
                {activeFilterCount > 0 && <span className="kh-active-count">{activeFilterCount}</span>}
                <ChevronDown className="kh-chevron" aria-hidden="true" />
              </button>
              <button type="button" className="kh-btn kh-btn-ghost kh-filter-reset" onClick={resetFilters} data-testid="promotions-reset">
                <RefreshCw /> Réinitialiser
              </button>
            </div>
            <div className="kh-filter-sub" id="promo-extra-filters" hidden={!filtersOpen}>
              <label className="kh-mini-field">
                <span>Prix maximum <em>USD</em></span>
                <span className="kh-affix-input">
                  <span className="kh-affix">$</span>
                  <input
                    type="number"
                    inputMode="decimal"
                    min="0"
                    step="0.01"
                    placeholder="Tous"
                    value={maxPrice}
                    onChange={(e) => { setMaxPrice(e.target.value); setPage(0); }}
                    data-testid="promotions-max-price"
                    aria-label="Prix maximum en USD"
                  />
                  <span className="kh-suffix">USD</span>
                </span>
              </label>
              <label className="kh-mini-field">
                <span>Réduction minimale <em>%</em></span>
                <span className="kh-affix-input">
                  <input
                    type="number"
                    inputMode="numeric"
                    min="0"
                    max="100"
                    step="5"
                    placeholder="0"
                    value={minDiscount}
                    onChange={(e) => { setMinDiscount(e.target.value); setPage(0); }}
                    data-testid="promotions-min-discount"
                    aria-label="Réduction minimale en pourcentage"
                  />
                  <span className="kh-suffix">%</span>
                </span>
              </label>
              <label className="kh-mini-field">
                <span>Note minimale <em>sur 10</em></span>
                <span className="kh-affix-input">
                  <input
                    type="number"
                    inputMode="decimal"
                    min="0"
                    max="10"
                    step="0.5"
                    placeholder="0"
                    value={minRating}
                    onChange={(e) => { setMinRating(e.target.value); setPage(0); }}
                    data-testid="promotions-min-rating"
                    aria-label="Note minimale sur 10"
                  />
                  <span className="kh-suffix">/ 10</span>
                </span>
              </label>
            </div>
          </section>

          <div className="kh-offers-status">
            <div className="kh-status-left">
              <strong aria-live="polite">
                {loading
                  ? "Chargement des offres…"
                  : error
                    ? "Offres indisponibles"
                    : `${deals.length} offre${deals.length > 1 ? "s" : ""} affichée${deals.length > 1 ? "s" : ""}`}
              </strong>
              {!loading && !error && totalPages > 0 && (
                <>
                  <span className="kh-dot-sep" aria-hidden="true" />
                  <span>Page {currentPage + 1} sur {totalPages}</span>
                </>
              )}
            </div>
            <div className="kh-status-right">
              {catalog?.fromCache && !loading && !error && (
                <span className="kh-cache-note"><Clock /> Cache 6 h</span>
              )}
              <button type="button" className="kh-btn kh-btn-ghost kh-btn-sm" onClick={() => setReloadTick((n) => n + 1)} disabled={loading} data-testid="promotions-refresh" title="Actualiser les offres">
                <RefreshCw className={loading ? "animate-spin" : ""} /> Rafraîchir
              </button>
            </div>
          </div>

          {error ? (
            <div className="kh-state-panel" role="alert" data-testid="promotions-error">
              <div className="kh-state-art"><PoseImg pose={6} size={78} /></div>
              <h2 className="kh-state-title">Promotions indisponibles</h2>
              <p className="kh-state-text">{error}</p>
              <div className="kh-state-actions">
                <button type="button" className="kh-btn kh-btn-primary kh-btn-sm" onClick={() => setReloadTick((n) => n + 1)}>
                  <RefreshCw /> Réessayer
                </button>
              </div>
            </div>
          ) : loading && !catalog ? (
            <div className="kh-state-panel" role="status" aria-live="polite" data-testid="promotions-loading">
              <Spinner size={30} className="text-kiwi mb-3.5" />
              <h2 className="kh-state-title">Chargement des promotions…</h2>
              <p className="kh-state-text">Lecture des offres en cache ou auprès de CheapShark, sans achat dans KiwiHub.</p>
            </div>
          ) : deals.length === 0 ? (
            <div className="kh-state-panel" data-testid="promotions-empty">
              <div className="kh-state-art"><PoseImg pose={4} size={78} /></div>
              <h2 className="kh-state-title">Aucune promotion trouvée</h2>
              <p className="kh-state-text">
                {query || storeId || maxPrice || minDiscount || minRating ? "Essaie d'élargir la recherche ou de retirer un filtre." : "Aucune offre n'est disponible pour le moment. Réessaie plus tard."}
              </p>
            </div>
          ) : (
            <div className={cn("kh-offers-grid", loading && "opacity-60")} data-testid="promotions-grid" aria-label="Offres du moment">
              {deals.map((deal) => (
                <DealCard
                  key={`${deal.gameId}-${deal.storeId}`}
                  deal={deal}
                  watched={watchedIds.has(deal.gameId)}
                  onOpen={() => openDetail(deal.gameId)}
                  onViewOffer={() => void openOffer(deal.url)}
                />
              ))}
            </div>
          )}

          {!error && (currentPage > 0 || hasMore) && (
            <nav className="kh-pagination" aria-label="Pagination des offres">
              <button type="button" className="kh-btn kh-btn-soft kh-btn-sm" disabled={page <= 0 || loading} onClick={() => setPage((p) => Math.max(0, p - 1))} data-testid="promo-prev">
                <ChevronLeft /> Précédent
              </button>
              <span className="kh-page-info">Page <strong>{currentPage + 1}</strong>{totalPages > 0 ? ` sur ${totalPages}` : ""}</span>
              <button type="button" className="kh-btn kh-btn-soft kh-btn-sm" disabled={!hasMore || loading} onClick={() => setPage((p) => p + 1)} data-testid="promo-next">
                Suivant <ChevronRight />
              </button>
            </nav>
          )}
        </div>
      )}

      {tab === "watch" && (
        <div className="kh-promo-panel" id="promo-panel-watch" role="tabpanel" aria-labelledby="promo-tab-watch">
          <div className="kh-watch-panel" data-testid="promo-watch-panel">
            <div className="kh-watch-intro">
              <div className="kh-watch-intro-copy">
                <span className="kh-watch-intro-icon"><Bookmark size={16} /></span>
                <div>
                  <h2 className="kh-watch-intro-title">Suivi des prix cibles</h2>
                  <p className="kh-watch-intro-text">
                    Vérifié au démarrage et à l'ouverture de la page, au plus une fois par 6 h. Aucune tâche en arrière-plan, aucune notification système.
                  </p>
                </div>
              </div>
              <button type="button" className="kh-btn kh-btn-soft kh-btn-sm" onClick={() => refreshWatch(true)} disabled={watchBusy === "check"} data-testid="promo-watch-refresh">
                <RefreshCw className={watchBusy === "check" ? "animate-spin" : ""} /> Vérifier maintenant
              </button>
            </div>
            {watched.length === 0 ? (
              <div className="kh-state-panel" data-testid="promo-watch-empty">
                <div className="kh-state-art"><PoseImg pose={4} size={78} /></div>
                <h2 className="kh-state-title">Liste de suivi vide</h2>
                <p className="kh-state-text">Ouvre les détails d'une offre et ajoute un jeu pour suivre son prix, avec un prix cible facultatif.</p>
              </div>
            ) : (
              <div className="kh-watch-list">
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
        </div>
      )}

      {detailId && (
        <Modal
          title="Détail de l’offre"
          icon={<Tag size={18} />}
          width={820}
          onClose={closeDetail}
        >
          <div data-testid="promo-detail">
            {detailLoading ? (
              <div className="kh-state-panel is-compact" role="status" aria-live="polite">
                <Spinner size={24} className="text-kiwi mb-3" />
                <h2 className="kh-state-title">Chargement de la fiche…</h2>
              </div>
            ) : detailError ? (
              <div className="kh-state-panel is-compact" role="alert">
                <div className="kh-state-art is-small"><PoseImg pose={6} size={64} /></div>
                <h2 className="kh-state-title">Fiche indisponible</h2>
                <p className="kh-state-text">{detailError}</p>
              </div>
            ) : detail ? (
              <div className="space-y-4">
                <div className="kh-detail-hero">
                  <div className="kh-detail-media">
                    <DetailThumb detail={detail} />
                  </div>
                  <div className="kh-detail-heading">
                    <h3 className="kh-detail-title">{detail.title || "Jeu"}</h3>
                    <div className="kh-detail-pills">
                      <span className="kh-attribution-pill">{detail.attribution || "Prix fournis par CheapShark"}</span>
                      <span className="kh-currency-pill">Prix en {detail.currency || "USD"}, sans conversion</span>
                      {detail.fromCache && <span className="kh-cache-note"><Clock /> Cache 6 h</span>}
                    </div>
                    {detail.historicalLow != null && Number.isFinite(detail.historicalLow) && (
                      <p className="kh-detail-low" data-testid="promo-historical-low">
                        Plus bas historique : <strong>{formatPrice(detail.historicalLow, detail.historicalLowCurrency || detail.currency || "USD")}</strong>
                      </p>
                    )}
                  </div>
                </div>

                {detail.inLibrary && (
                  <div className="kh-owned-callout" data-testid="promo-in-library">
                    <Library />
                    <div>
                      <strong>Dans votre bibliothèque</strong>
                      Vous possédez déjà ce jeu. L’offre ci-dessous reste une offre commerciale d’une boutique externe ; elle ne remplace pas votre jeu installé.
                    </div>
                  </div>
                )}

                <div className="kh-watch-box" data-testid="promo-watch-box">
                  <div className="kh-watch-box-title"><Target /> Suivi du prix</div>
                  <div className="kh-watch-box-row">
                    <label className="kh-mini-field">
                      <span>Prix cible <em>USD, optionnel</em></span>
                      <span className="kh-affix-input">
                        <span className="kh-affix">$</span>
                        <input
                          type="number"
                          inputMode="decimal"
                          min="0"
                          step="0.01"
                          placeholder="Ex. 9.99"
                          value={targetInput}
                          onChange={(e) => setTargetInput(e.target.value)}
                          data-testid="promo-watch-target"
                          aria-label="Prix cible en USD, optionnel"
                        />
                        <span className="kh-suffix">USD</span>
                      </span>
                    </label>
                    <button type="button" className="kh-btn kh-btn-primary kh-btn-sm" onClick={addWatch} disabled={!!watchBusy} data-testid="promo-watch-add">
                      <Bookmark /> {currentWatchItem ? "Mettre à jour le suivi" : "Ajouter à ma liste de suivi"}
                    </button>
                    {currentWatchItem && (
                      <button type="button" className="kh-btn kh-btn-danger kh-btn-sm" onClick={() => removeWatch(detail.gameId)} disabled={!!watchBusy} data-testid="promo-watch-remove">
                        <Trash2 /> Retirer
                      </button>
                    )}
                  </div>
                  {currentWatchItem?.belowTarget && (
                    <p className="mt-2 text-[12px] font-medium text-kiwi" data-testid="promo-watch-below">
                      <Target size={13} className="inline mr-1" /> Prix actuel sous la cible : {currentWatchItem.lastPrice != null ? formatPrice(currentWatchItem.lastPrice, detail.currency || "USD") : "—"}
                    </p>
                  )}
                </div>

                <div>
                  <h4 className="kh-detail-section-title">Toutes les boutiques</h4>
                  {detail.status === "no_offer" || detail.offers.length === 0 ? (
                    <div className="rounded-[12px] border border-line bg-white/[0.02] p-5 text-center text-[12.5px] text-muted" data-testid="promo-no-offer">
                      {detail.message || "Aucune offre disponible pour ce jeu."}
                    </div>
                  ) : (
                    <div className="kh-offer-list" data-testid="promo-offer-list">
                      {detail.offers.map((offer, idx) => (
                        <div key={`${offer.store}-${idx}`} className="kh-offer-row">
                          <div className="kh-offer-main">
                            <div className="kh-offer-store">{offer.store}</div>
                            <div className="kh-offer-price">
                              <strong>{formatPrice(offer.price, offer.currency || "USD")}</strong>
                              {offer.regularPrice > offer.price && <span className="kh-offer-old">{formatPrice(offer.regularPrice, offer.currency || "USD")}</span>}
                              {offer.discountPercent > 0 && <span className="kh-offer-discount">−{offer.discountPercent} %</span>}
                            </div>
                          </div>
                          {offer.url ? (
                            <button type="button" className="kh-btn kh-btn-offer kh-btn-sm" onClick={() => void viewOffer(offer)} data-testid="promo-view-offer" title="Ouvre le navigateur par défaut">
                              Voir l’offre <ExternalLink />
                            </button>
                          ) : (
                            <span className="text-[11.5px] text-faint">Lien indisponible</span>
                          )}
                        </div>
                      ))}
                    </div>
                  )}
                  {offerError && <p className="mt-2 text-[12px] text-red-300" data-testid="promo-offer-error">{offerError}</p>}
                </div>
              </div>
            ) : null}
          </div>
        </Modal>
      )}

      <p className="kh-promo-footnote">
        <ShieldCheck />
        <span>
          Aucun achat dans KiwiHub, aucune recommandation de boutique. Prix indicatifs susceptibles de changer ; « Voir l’offre » ouvre exclusivement le navigateur par défaut après validation stricte du lien CheapShark, sans lancer de jeu.
        </span>
      </p>
    </div>
  );
}

function DetailThumb({ detail }: { detail: PromoGameDetail }) {
  const thumb = thumbUrl(detail.thumb);
  const [failed, setFailed] = useState(false);
  if (thumb && !failed) {
    return <img src={thumb} alt="" referrerPolicy="no-referrer" onError={() => setFailed(true)} />;
  }
  const initial = (detail.title || "?").trim().slice(0, 1).toUpperCase() || "?";
  return <div className="kh-deal-media-initial">{initial}</div>;
}

function DealCard({ deal, watched, onOpen, onViewOffer }: { deal: PromoDeal; watched: boolean; onOpen: () => void; onViewOffer: () => void }) {
  const thumb = thumbUrl(deal.thumb);
  const [imgFailed, setImgFailed] = useState(false);
  const initial = (deal.title || "?").trim().slice(0, 1).toUpperCase() || "?";
  const title = deal.title || "Jeu";
  return (
    <article
      className={cn("kh-deal-card", deal.inLibrary && "is-owned")}
      data-testid="promo-deal"
      data-game-id={deal.gameId}
      data-store-id={deal.storeId}
      data-price={deal.price}
      data-discount={deal.discountPercent}
    >
      <div className="kh-deal-media">
        {thumb && !imgFailed ? (
          <div className="kh-deal-media-btn">
            <img src={thumb} alt={`Illustration de ${title}`} loading="lazy" referrerPolicy="no-referrer" onError={() => setImgFailed(true)} />
          </div>
        ) : (
          <div className="kh-deal-media-initial" aria-hidden="true">{initial}</div>
        )}
        {deal.discountPercent > 0 && (
          <span className="kh-discount-badge" aria-label={`Réduction de ${deal.discountPercent} pour cent`}>−{deal.discountPercent} %</span>
        )}
        {deal.inLibrary && (
          <span className="kh-owned-chip" data-testid="promo-in-library"><Library /> Dans ma bibliothèque</span>
        )}
      </div>
      <div className="kh-deal-body">
        <div className="kh-deal-title-row">
          <button type="button" className="kh-deal-title" onClick={onOpen} title={`Voir les détails de ${title}`}>{title}</button>
          {watched && <Bookmark className="kh-watched-mark" aria-label="Dans ma liste de suivi" fill="currentColor" />}
        </div>
        <div className="kh-deal-meta">
          <span className="kh-store-tag"><Store /> {deal.store}</span>
          {deal.rating != null && Number.isFinite(deal.rating) && (
            <span className="kh-rating-tag" data-testid="promo-rating"><Star fill="currentColor" /> {ratingLabel(deal.rating)}<small>/10</small></span>
          )}
        </div>
        <div className="kh-deal-price-row">
          <span className="kh-price-now">{formatPrice(deal.price, deal.currency || "USD")}</span>
          {deal.regularPrice > deal.price && (
            <span className="kh-price-old">{formatPrice(deal.regularPrice, deal.currency || "USD")}</span>
          )}
        </div>
        <div className="kh-deal-actions">
          <button type="button" className="kh-btn kh-btn-ghost kh-btn-sm kh-btn-details" onClick={onOpen} data-testid="promo-details">
            Détails
          </button>
          {deal.url ? (
            <button
              type="button"
              className="kh-btn kh-btn-offer kh-btn-sm kh-btn-grow"
              onClick={onViewOffer}
              data-testid="promo-card-offer"
              title={`Voir l’offre sur ${deal.store} dans le navigateur par défaut`}
              aria-label={`Voir l’offre pour ${title} sur ${deal.store} (ouvre le navigateur)`}
            >
              Voir l’offre <ExternalLink />
            </button>
          ) : (
            <span className="kh-btn kh-btn-sm kh-btn-grow" aria-disabled="true">Lien indisponible</span>
          )}
        </div>
      </div>
    </article>
  );
}

function WatchRow({ item, busy, onOpen, onRemove }: { item: PriceWatchItem; busy: boolean; onOpen: () => void; onRemove: () => void }) {
  const thumb = thumbUrl(item.thumb);
  const [imgFailed, setImgFailed] = useState(false);
  const initial = (item.title || "?").trim().slice(0, 1).toUpperCase() || "?";
  return (
    <div className={cn("kh-watch-row", item.belowTarget && "is-below")} data-testid="promo-watch-item" data-game-id={item.gameId} data-below-target={item.belowTarget ? "true" : "false"}>
      <div className="kh-watch-thumb">
        {thumb && !imgFailed ? (
          <img src={thumb} alt={`Illustration de ${item.title || "Jeu"}`} referrerPolicy="no-referrer" onError={() => setImgFailed(true)} />
        ) : (
          <div className="kh-deal-media-initial" aria-hidden="true">{initial}</div>
        )}
      </div>
      <div className="kh-watch-main">
        <div className="kh-watch-title-line">
          <button type="button" className="kh-watch-title-btn" onClick={onOpen} title={`Voir les détails de ${item.title || "ce jeu"}`}>{item.title || "Jeu"}</button>
          {item.belowTarget && <span className="kh-watch-chip is-below" data-testid="promo-watch-below"><Target /> Sous la cible</span>}
        </div>
        <div className="kh-watch-line">
          <span>Prix actuel : <strong>{item.lastPrice != null ? formatPrice(item.lastPrice, "USD") : "—"}</strong></span>
          <span>Cible : <span className="text-ink-soft">{item.targetPrice != null ? formatPrice(item.targetPrice, "USD") : "libre"}</span></span>
          {item.store && <span className="kh-watch-store">{item.store}</span>}
          {item.discountPercent != null && item.discountPercent > 0 && <span className="text-kiwi">−{item.discountPercent} %</span>}
          {item.lastCheckedUtc && <span className="text-faint">vérifié {new Date(item.lastCheckedUtc).toLocaleDateString("fr-FR")}</span>}
        </div>
      </div>
      <div className="kh-watch-actions">
        <button type="button" className="kh-btn kh-btn-soft kh-btn-sm" onClick={onOpen}>Détails</button>
        <button type="button" className="kh-btn kh-btn-danger kh-btn-sm" onClick={onRemove} disabled={busy} data-testid="promo-watch-remove" aria-label={`Retirer ${item.title || "ce jeu"} de la liste de suivi`}>
          <Trash2 /> Retirer
        </button>
      </div>
    </div>
  );
}
