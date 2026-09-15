(function () {
    const config = window.liveDashboardConfig || {};
    const deferLoad = config.deferDataLoad !== false;
    const liveEnabled = !!config.enabled;
    const intervalSeconds = Math.max(30, Number(config.intervalSeconds) || 45);
    const instantBuyPollSeconds = Math.max(15, Number(config.instantBuyPollSeconds) || 30);

    const analyzedAtEl = document.getElementById('analyzedAt');
    const marketDataDateEl = document.getElementById('marketDataDate');
    const nextRefreshLabelEl = document.getElementById('nextRefreshLabel');
    const liveStatusBadgeEl = document.getElementById('liveStatusBadge');
    const refreshNowBtn = document.getElementById('refreshNowBtn');
    const stocksTableBody = document.getElementById('stocksTableBody');
    const loadingBanner = document.getElementById('loadingBanner');
    const errorBanner = document.getElementById('errorBanner');
    const emptyFilterAlert = document.getElementById('emptyFilterAlert');
    const topOpportunitiesContainer = document.getElementById('topOpportunitiesContainer');

    let refreshTimer = null;
    let countdownTimer = null;
    let pendingPollTimer = null;
    let instantBuyPollTimer = null;
    let participationQuotePollTimer = null;
    let secondsUntilRefresh = intervalSeconds;
    let isRefreshing = false;
    let hasLoadedOnce = false;
    let pendingPollAttempts = 0;
    let showAllDecisionRows = false;
    let macroNewsLoadedOnce = false;
    const lastGoodDashboardStorageKey = 'analyzer-live-dashboard:last-success';
    const initialFetchTimeoutMs = 15000;
    const initialLoadingDelayMs = 1000;
    const pendingPollMaxAttempts = 1;

    let lastDashboardData = null;
    let lastInstantBuyData = null;
    /** @type {'today'|'tomorrow'} UI table mode (past/today → today, forward → tomorrow) */
    let horizonMode = (config.horizonMode === 'today') ? 'today' : 'tomorrow';
    const intradayPlanMeta = {
        premarket: { title: 'Piyasa öncesi tahmin', time: '09:40', note: 'Son tamamlanan seansın kesin kapanışı, teknik trend ve haber özetiyle açılış senaryosu.' },
        plan10: { title: '10:00 açılış planı', time: '10:00', note: 'Açılış fiyatı ve ilk hacimle başlangıç planı.' },
        plan11: { title: '11:00 planı', time: '11:00', note: '10:00–11:00 fiyat/hacim, RSI ve momentum verisiyle gün içi plan.' },
        plan12: { title: '12:00 planı', time: '12:00', note: 'İlk iki saatin fiyat/hacim, RSI ve momentum verisiyle ara değerlendirme.' },
        plan13: { title: '13:00 planı', time: '13:00', note: 'İlk yarı fiyat/hacim ve makro özetle kapanış planı.' },
        plan15: { title: '15:00 planı', time: '15:00', note: 'Öğle sonrası trend teyidiyle giriş/çıkış planı.' },
        plan16: { title: '16:00 akşam hareket radarı', time: '16:00', note: '16:00’ya kadar fiyat, hacim ve momentum izlenir; kapanışa doğru hızlanabilecek hisseler için esnek AL / BEKLE / SAT değerlendirmesi.' },
        plan17: { title: '17:00 kapanış planı', time: '17:00', note: 'Yeni giriş değil; kapanış riski ve çıkış planı.' },
        plan18: { title: '18:00 kapanış özeti', time: '18:00', note: 'Seans kapanış özeti; yeni gün içi işlem önerilmez.' }
    };
    const isIntradayPlan = (kind = controlKind) => Object.prototype.hasOwnProperty.call(intradayPlanMeta, kind);
    /** @type {'live'|'premarket'|'plan10'|'plan11'|'plan12'|'plan13'|'plan15'|'plan16'|'plan17'|'plan18'|'past'|'today'|'forward'} */
    let controlKind = 'today';
    /** yyyy-MM-dd */
    let selectedAsOf = '';

    function getSelectKind() {
        const select = document.getElementById('horizonModeSelect');
        const opt = select && select.selectedOptions && select.selectedOptions[0];
        return (opt && opt.getAttribute('data-kind')) || controlKind || 'today';
    }

    function syncHorizonFromControl() {
        controlKind = getSelectKind();
        horizonMode = controlKind === 'forward' ? 'tomorrow' : 'today';
        const select = document.getElementById('horizonModeSelect');
        if (controlKind === 'live' || isIntradayPlan()) {
            // "Anlık" sunucuya tarih olarak gönderilmez; varsayılan seans günü kullanılır.
            selectedAsOf = '';
        } else if (select && select.value) {
            selectedAsOf = select.value;
        }
    }

    function isPastControl() {
        return controlKind === 'past' || !!(lastDashboardData && lastDashboardData.showPredictionOutcome);
    }

    function outcomeRowClass(code) {
        if (code === 'hit') return 'outcome-hit';
        if (code === 'miss') return 'outcome-miss';
        return '';
    }

    function outcomeBadgeHtml(code, text) {
        const t = text || (code === 'hit' ? 'Tuttu' : code === 'miss' ? 'Tutmadı' : '—');
        if (code === 'hit') {
            return `<span class="outcome-pill hit">${escapeHtml(t)}</span>`;
        }
        if (code === 'miss') {
            return `<span class="outcome-pill miss">${escapeHtml(t)}</span>`;
        }
        return `<span class="outcome-pill na">${escapeHtml(t)}</span>`;
    }

    function renderHistoricalSummary(data) {
        const section = document.getElementById('historicalOutcomeSection');
        const container = document.getElementById('historicalOutcomeSummary');
        if (!section || !container) return;

        const show = isPastControl() && data && data.allStocksLoaded;
        section.classList.toggle('d-none', !show);
        if (!show) {
            container.innerHTML = '';
            return;
        }

        const s = data.historicalSummary || {};
        const netTotal = Number(s.netTotalReturnPercent || 0);
        const netAverage = Number(s.netAverageReturnPercent || 0);
        const netTone = netTotal > 0 ? 'positive' : netTotal < 0 ? 'negative' : 'neutral';
        container.innerHTML = `
            <div class="historical-metric metric-blue">
                <span>Önceden Al dedi</span>
                <strong>${Number(s.buySignalCount || 0)}</strong>
                <small>tüm takip listesinden</small>
            </div>
            <div class="historical-metric metric-green">
                <span>Al sonuçları</span>
                <strong>${Number(s.buyRoseCount || 0)} yükseldi</strong>
                <small>${Number(s.buyFellCount || 0)} yükselmedi / düştü</small>
            </div>
            <div class="historical-metric metric-amber">
                <span>Yükselenleri yakalama</span>
                <strong>${Number(s.capturedRiserCount || 0)} / ${Number(s.actualRiserCount || 0)}</strong>
                <small>%${formatNumber(s.captureRatePercent || 0, 1)} yakalama</small>
            </div>
            <div class="historical-metric metric-${netTone}">
                <span>Maliyet sonrası sonuç</span>
                <strong>${netTotal >= 0 ? '+' : ''}%${formatNumber(netTotal, 2)}</strong>
                <small>${Number(s.pricedTradeCount || 0)} işlem · ort. ${netAverage >= 0 ? '+' : ''}%${formatNumber(netAverage, 2)}</small>
            </div>`;
    }

    function renderCalibrationSummary(data) {
        const section = document.getElementById('calibrationSummarySection');
        const titleEl = document.getElementById('calibrationSummaryTitle');
        const textEl = document.getElementById('calibrationSummaryText');
        const scoreEl = document.getElementById('calibrationRecommendedScore');
        const detailEl = document.getElementById('calibrationSummaryDetail');
        const pillsEl = document.getElementById('calibrationPills');
        if (!section || !titleEl || !textEl || !scoreEl || !detailEl || !pillsEl) return;

        const recommendedScore = Number(data.calibrationRecommendedMinimumScore || 0);
        const strongBuyCount = Number(data.calibrationStrongBuyCount || 0);
        const buyCount = Number(data.calibrationBuyCount || 0);
        const sellCount = Number(data.calibrationSellCount || 0);
        const noSignals = !data.hasError && strongBuyCount === 0 && buyCount === 0 && sellCount === 0;

        titleEl.textContent = data.hasError
            ? 'Kalibrasyon önerisi — veri bekleniyor'
            : (noSignals
                ? 'Kalibrasyon önerisi — bugün güçlü sinyal yok'
                : (data.calibrationSummary || 'Kalibrasyon önerisi'));
        textEl.textContent = data.hasError
            ? 'Canlı veri gelmediği için son başarılı tablo korunuyor.'
            : (data.calibrationDetail || 'Canlı dağılıma göre öneri hazırlanıyor.');
        scoreEl.textContent = noSignals ? '0' : (recommendedScore > 0 ? String(recommendedScore) : '0');
        detailEl.textContent = data.hasError
            ? 'Veri gelince öneri otomatik yenilenir.'
            : (noSignals
                ? 'Bugün güçlü/al/sat yoksa bu normaldir; sıkı filtre aday göstermiyor demektir.'
                : 'Bu kart canlı ekranda sabit kalır; eşik çok sıkıysa daha dengeli giriş bandını gösterir.');
        pillsEl.innerHTML = `
            <span class="badge bg-success">Güçlü Al: ${noSignals ? '—' : strongBuyCount}</span>
            <span class="badge bg-primary">Al: ${noSignals ? '—' : buyCount}</span>
            <span class="badge bg-danger">Sat: ${noSignals ? '—' : sellCount}</span>`;
    }

    function saveLastGoodDashboard(data) {
        try {
            if (!data || data.hasError) return;
            const snapshot = {
                analyzedAt: data.analyzedAt,
                marketDataDate: data.marketDataDate,
                showTodaySignalColumn: data.showTodaySignalColumn,
                sameDayColumnLabel: data.sameDayColumnLabel,
                shortHorizonColumnLabel: data.shortHorizonColumnLabel,
                isSessionOpen: data.isSessionOpen,
                fromCache: data.fromCache,
                stocks: data.stocks,
                totalCount: data.totalCount,
                strongBuyOrBuyCount: data.strongBuyOrBuyCount,
                topSignals: data.topSignals,
                participationBoard: data.participationBoard,
                dailyTradePlan: data.dailyTradePlan,
                strongestBuys: data.strongestBuys,
                opportunityPlan: data.opportunityPlan,
                historicalSummary: data.historicalSummary,
                todaySignalChanges: data.todaySignalChanges,
                calibrationRecommendedMinimumScore: data.calibrationRecommendedMinimumScore,
                calibrationSummary: data.calibrationSummary,
                calibrationDetail: data.calibrationDetail,
                calibrationStrongBuyCount: data.calibrationStrongBuyCount,
                calibrationBuyCount: data.calibrationBuyCount,
                calibrationSellCount: data.calibrationSellCount,
                mode: data.mode
            };
            localStorage.setItem(lastGoodDashboardStorageKey, JSON.stringify(snapshot));
        } catch {
            // Sessiz geç
        }
    }

    function getLastGoodDashboardSnapshot() {
        try {
            const raw = localStorage.getItem(lastGoodDashboardStorageKey);
            if (!raw) return null;
            const parsed = JSON.parse(raw);
            const stockCount = Array.isArray(parsed?.stocks) ? parsed.stocks.length : 0;
            const participationCount = Array.isArray(parsed?.participationBoard) ? parsed.participationBoard.length : 0;
            const topCount = Array.isArray(parsed?.topSignals) ? parsed.topSignals.length : 0;
            if (stockCount === 0 && participationCount === 0 && topCount === 0) {
                return null;
            }
            return parsed;
        } catch {
            return null;
        }
    }

    function getRecentInstantBuySymbols() {
        try {
            const raw = localStorage.getItem('analyzer-instantbuy-recent-symbols');
            const parsed = raw ? JSON.parse(raw) : [];
            return Array.isArray(parsed) ? parsed.filter(Boolean).map((x) => String(x).toUpperCase()) : [];
        } catch {
            return [];
        }
    }

    function saveRecentInstantBuySymbols(symbols) {
        try {
            localStorage.setItem('analyzer-instantbuy-recent-symbols', JSON.stringify((symbols || []).slice(0, 10)));
        } catch {
            // sessiz
        }
    }

    function showSoftDataWarning(message) {
        if (!errorBanner) return;
        errorBanner.textContent = message;
        errorBanner.classList.remove('d-none', 'alert-danger');
        errorBanner.classList.add('alert-warning');
    }

    function hideDataWarning() {
        if (!errorBanner) return;
        errorBanner.classList.add('d-none');
        errorBanner.classList.remove('alert-warning');
        errorBanner.classList.add('alert-danger');
        errorBanner.textContent = '';
    }

    function resetMacroNewsUi() {
        const gate = document.getElementById('macroNewsLazyGate');
        const content = document.getElementById('macroNewsContent');
        const btn = document.getElementById('loadMacroNewsBtn');
        const status = document.getElementById('loadMacroNewsStatus');
        if (gate) gate.classList.remove('d-none');
        if (content) content.classList.add('d-none');
        if (btn) btn.disabled = false;
        if (status) {
            status.classList.add('d-none');
            status.textContent = '';
        }
    }

    async function loadMacroNews(force = false) {
        const btn = document.getElementById('loadMacroNewsBtn');
        const status = document.getElementById('loadMacroNewsStatus');
        if (btn) {
            btn.disabled = true;
        }
        if (status) {
            status.classList.remove('d-none');
            status.textContent = force ? 'Yenileniyor…' : 'Yükleniyor…';
        }
        try {
            const controller = new AbortController();
            const t = setTimeout(() => controller.abort(), 12000);
            const controlValue = (document.getElementById('horizonModeSelect') || {}).value;
            const asOf = selectedAsOf || ((controlValue === 'live' || isIntradayPlan(controlValue)) ? '' : controlValue) || '';
            const url = asOf
                ? `/api/dashboard/macro-news?asOf=${encodeURIComponent(asOf)}`
                : '/api/dashboard/macro-news';
            const response = await fetch(url, {
                headers: { Accept: 'application/json' },
                signal: controller.signal
            });
            clearTimeout(t);
            if (!response.ok) throw new Error(`HTTP ${response.status}`);
            const news = await response.json();
            renderMacroNews(news);
            if (lastDashboardData) {
                lastDashboardData.macroNews = news;
            }
            macroNewsLoadedOnce = true;
            if (status) {
                const n = (news.headlines && news.headlines.length) || 0;
                status.textContent = n > 0 ? `${n} başlık` : 'Tamam';
            }
            return news;
        } catch (e) {
            console.error(e);
            if (status) status.textContent = 'Yüklenemedi — tekrar deneyin.';
            return null;
        } finally {
            if (btn) {
                btn.disabled = false;
            }
        }
    }

    function formatDateTime(value) {
        const date = new Date(value);
        if (Number.isNaN(date.getTime())) {
            return '--';
        }

        const pad = (n) => String(n).padStart(2, '0');
        return `${pad(date.getDate())}.${pad(date.getMonth() + 1)}.${date.getFullYear()} ${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}`;
    }

    function formatQuoteTime(value) {
        const date = new Date(value);
        if (Number.isNaN(date.getTime())) return '--:--';
        return date.toLocaleTimeString('tr-TR', { hour: '2-digit', minute: '2-digit' });
    }

    function localTodayIso() {
        const now = new Date();
        const pad = (n) => String(n).padStart(2, '0');
        return `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`;
    }

    function formatDate(value) {
        const date = new Date(value);
        if (Number.isNaN(date.getTime())) {
            return '--';
        }

        const pad = (n) => String(n).padStart(2, '0');
        return `${pad(date.getDate())}.${pad(date.getMonth() + 1)}.${date.getFullYear()}`;
    }

    function formatNumber(value, digits) {
        return Number(value).toLocaleString('tr-TR', {
            minimumFractionDigits: digits,
            maximumFractionDigits: digits
        });
    }

    function buildApiUrl(includeAllStocks, forceFresh = false) {
        const params = new URLSearchParams();
        // İlk açılış: sadece katılım (hızlı). Tüm liste ayrı.
        params.set('onlyParticipationCompliant', includeAllStocks
            ? String(isPastControl() ? false : !!config.onlyParticipationCompliant)
            : 'true');
        params.set('includeAllStocks', includeAllStocks ? 'true' : 'false');

        if (config.recommendationFilter) {
            params.set('recommendationFilter', config.recommendationFilter);
        }

        const controlValue = (document.getElementById('horizonModeSelect') || {}).value;
        if (isIntradayPlan()) {
            params.set('mode', controlKind);
        }
        const asOf = selectedAsOf || ((controlValue === 'live' || isIntradayPlan(controlValue)) ? '' : controlValue);
        if (asOf) {
            params.set('asOf', asOf);
        }
        if (forceFresh) {
            params.set('fresh', 'true');
        }

        return `/api/dashboard/live?${params.toString()}`;
    }

    function buildInstantBuyApiUrl(forceFresh) {
        const params = new URLSearchParams();
        const controlValue = (document.getElementById('horizonModeSelect') || {}).value;
        const asOf = selectedAsOf || ((controlValue === 'live' || isIntradayPlan(controlValue)) ? '' : controlValue);
        if (asOf) {
            params.set('asOf', asOf);
        }
        if (forceFresh) {
            params.set('fresh', 'true');
        }
        const qs = params.toString();
        return qs ? `/api/dashboard/instant-buy?${qs}` : '/api/dashboard/instant-buy';
    }

    function updateInstantBuySelectLabel(symbol) {
        renderInstantBuy(lastInstantBuyData);
    }

    function applyLivePeakAction(item) {
        // Tarayıcı tarafında fiyat yüzdesinden yeniden Al/Sat üretme kapatıldı.
        // Canlı karar yalnızca sunucudaki ortak geçmiş-doğrulama kapısından gelir.
        return item;
    }

    function markLiveQuoteUnavailable(item) {
        if (!item || (item.signalKey !== 'Buy' && item.signalKey !== 'StrongBuy')) return;

        item.actionText = 'BEKLE';
        item.signal = 'Bekle';
        item.signalKey = 'Hold';
        item.signalBadge = 'bg-secondary';
        item.peakHint = 'Canlı Yahoo fiyatı doğrulanamadı — alma';
        item.summary = 'Canlı fiyatın seans zamanı doğrulanamadı; Al sinyali güvenlik nedeniyle iptal edildi.';

        if (lastInstantBuyData && lastInstantBuyData.items.every((x) =>
            x.signalKey !== 'Buy' && x.signalKey !== 'StrongBuy')) {
            lastInstantBuyData.verdict = 'Bekle';
            lastInstantBuyData.verdictHeadline = 'BEKLE — canlı fiyat doğrulanamadı';
            lastInstantBuyData.verdictDetail = 'Güncel Yahoo seans fiyatı gelmeden Al önerilmez.';
        }
    }

    async function refreshInstantBuyQuote(symbol) {
        if (!symbol) {
            return null;
        }

        try {
            const controller = new AbortController();
            const t = setTimeout(() => controller.abort(), 12000);
            const response = await fetch(
                `/api/dashboard/instant-quote?symbol=${encodeURIComponent(symbol)}&_=${Date.now()}`,
                { headers: { Accept: 'application/json' }, signal: controller.signal });
            clearTimeout(t);

            if (!response.ok) {
                if (lastInstantBuyData && Array.isArray(lastInstantBuyData.items)) {
                    markLiveQuoteUnavailable(lastInstantBuyData.items.find((x) => x.symbol === symbol));
                }
                return null;
            }

            const quote = await response.json();
            if (!lastInstantBuyData || !Array.isArray(lastInstantBuyData.items)) {
                return quote;
            }

            const item = lastInstantBuyData.items.find((x) => x.symbol === symbol);
            if (item) {
                item.close = quote.close;
                item.sessionDayChangePercent = quote.sessionDayChangePercent;
                item.liveQuoteAt = quote.fetchedAt;
                item.liveQuoteSource = quote.source;
                applyLivePeakAction(item);
            }

            const updatedEl = document.getElementById('instantBuyUpdatedAt');
            if (updatedEl) {
                updatedEl.textContent = quote.fetchedAt
                    ? `Anlık fiyat: ${formatDateTime(quote.fetchedAt)} · ${quote.source || 'canlı'}`
                    : '';
            }

            return quote;
        } catch (error) {
            console.error('Anlık fiyat hatası:', error);
            if (lastInstantBuyData && Array.isArray(lastInstantBuyData.items)) {
                markLiveQuoteUnavailable(lastInstantBuyData.items.find((x) => x.symbol === symbol));
            }
            return null;
        }
    }

    function instantActionBadge(item) {
        const action = (item.actionText || item.signal || 'İzle').toUpperCase();
        if (item.isEarlyRadar || item.signalKey === 'EarlyWatch') {
            const radarScore = Number(item.earlyRadarScore || 0);
            return `<span class="badge bg-warning text-dark">ŞİMDİ ALMA</span><div class="small text-muted mt-1" title="Erken momentum skoru; olasılık veya getiri tahmini değildir.">Erken momentum: ${radarScore}/100<br><span>Olasılık / %10 tahmini değil</span></div>`;
        }
        if (action.includes('SAT ŞİMDİ') || item.profitChainSuggestSell) {
            return `<span class="badge bg-danger">SAT ŞİMDİ</span>`;
        }
        if (action.includes('SAT YAKIN') || item.profitChainZone === 'near') {
            return `<span class="badge bg-warning text-dark">SAT YAKIN</span>`;
        }
        if (action.includes('AL') || item.signalKey === 'StrongBuy' || item.signalKey === 'Buy') {
            const strong = item.signalKey === 'StrongBuy' || (item.signal || '').includes('Güçlü');
            return `<span class="badge ${strong ? 'bg-success' : 'bg-primary'}">${strong ? 'AL' : 'AL'}</span>`;
        }
        return `<span class="badge bg-secondary">${escapeHtml(item.actionText || 'İzle')}</span>`;
    }

    function instantPeakCell(item) {
        const hint = item.peakHint || item.profitChainLabel || '';
        if (!hint) {
            return '<span class="text-muted">—</span>';
        }
        const sell = item.profitChainSuggestSell || item.profitChainZone === 'break' || item.profitChainZone === 'fade';
        const near = item.profitChainZone === 'near';
        const cls = sell ? 'instant-peak instant-peak--sell'
            : near ? 'instant-peak instant-peak--near'
            : 'instant-peak instant-peak--room';
        return `<span class="${cls}">${escapeHtml(hint)}</span>`;
    }

    function renderInstantBuy(data) {
        if (!data) return;

        const recentSymbols = new Set(getRecentInstantBuySymbols());
        const orderedInputItems = Array.isArray(data.items) ? [...data.items] : [];
        orderedInputItems.sort((a, b) => {
            const recA = recentSymbols.has(String(a?.symbol || '').toUpperCase()) ? 1 : 0;
            const recB = recentSymbols.has(String(b?.symbol || '').toUpperCase()) ? 1 : 0;
            if (recA !== recB) return recA - recB;
            const aBuy = (a?.signalKey === 'Buy' || a?.signalKey === 'StrongBuy') ? 0 : 1;
            const bBuy = (b?.signalKey === 'Buy' || b?.signalKey === 'StrongBuy') ? 0 : 1;
            if (aBuy !== bBuy) return aBuy - bBuy;
            return Number(b?.score || 0) - Number(a?.score || 0);
        });

        const prevLive = {};
        if (lastInstantBuyData && Array.isArray(lastInstantBuyData.items)) {
            lastInstantBuyData.items.forEach((x) => {
                if (x && x.symbol && x.liveQuoteSource === 'Yahoo') {
                    prevLive[x.symbol] = x;
                }
            });
        }

        if (Array.isArray(orderedInputItems)) {
            orderedInputItems.forEach((item) => {
                const prev = prevLive[item.symbol];
                if (!prev) return;
                item.close = prev.close;
                item.sessionDayChangePercent = prev.sessionDayChangePercent;
                item.liveQuoteAt = prev.liveQuoteAt;
                item.liveQuoteSource = prev.liveQuoteSource;
                item._wasBuy = prev._wasBuy
                    || item.signalKey === 'Buy'
                    || item.signalKey === 'StrongBuy';
                applyLivePeakAction(item);
            });
        }

        data.items = orderedInputItems;
        saveRecentInstantBuySymbols(orderedInputItems.map((x) => x.symbol).filter(Boolean));
        lastInstantBuyData = data;
        const verdictEl = document.getElementById('instantBuyVerdict');
        const tableEl = document.getElementById('instantBuyTable');
        const updatedEl = document.getElementById('instantBuyUpdatedAt');
        const hintEl = document.getElementById('instantBuyModeHint');
        const footEl = document.getElementById('instantBuyFootnote');

        if (verdictEl) {
            const verdict = (data.verdict || 'Bekle').toLowerCase();
            verdictEl.textContent = data.verdictHeadline || data.verdict || '—';
            verdictEl.className = 'instant-buy-verdict';
            if (verdict.includes('güçlü') || verdict.includes('guclu')) {
                verdictEl.classList.add('is-strong-buy');
            } else if (verdict === 'al') {
                verdictEl.classList.add('is-buy');
            } else if (verdict.includes('sat')) {
                verdictEl.classList.add('is-sell');
            } else {
                verdictEl.classList.add('is-wait');
            }
        }

        if (updatedEl && !updatedEl.textContent.startsWith('Anlık fiyat:')) {
            const suffix = data.fromCache ? ' · önbellek' : '';
            updatedEl.textContent = data.analyzedAt
                ? `Güncellendi: ${formatDateTime(data.analyzedAt)}${suffix}`
                : '';
        }

        if (hintEl) {
            hintEl.textContent = data.isSessionOpen
                ? 'Yahoo BIST verisi yaklaşık 15 dk gecikmelidir. Bu ekranda yalnız geçmişte doğrulanan Al adayları gösterilir.'
                : (data.verdictDetail || 'Seans kapalı · yarın planı.');
        }

        if (footEl) {
            footEl.textContent = 'Yatırım tavsiyesi değildir. Zarar edebilirsin.';
        }

        const items = Array.isArray(data.items) ? data.items : [];
        const decisionStrip = document.getElementById('instantDecisionStrip');
        if (decisionStrip) {
            const actionableCount = items.filter((item) => item.signalKey === 'Buy' || item.signalKey === 'StrongBuy').length;
            const radarCount = items.filter((item) => item.isEarlyRadar || item.signalKey === 'EarlyWatch').length;
            decisionStrip.innerHTML = `
                <div class="instant-decision-metric">
                    <span class="instant-decision-label">VERİ KAYNAĞI</span>
                    <strong>Yahoo · ~15 dk gecikmeli</strong>
                </div>
                <div class="instant-decision-metric ${actionableCount ? 'is-actionable' : 'is-watch'}">
                    <span class="instant-decision-label">DOĞRULANMIŞ AL</span>
                    <strong>${actionableCount ? `${actionableCount} hisse` : 'Yok · bekle'}</strong>
                </div>
                <div class="instant-decision-metric ${radarCount ? 'is-radar' : ''}">
                    <span class="instant-decision-label">ERKEN HAREKET RADARI</span>
                    <strong>${radarCount ? `${radarCount} izleme adayı` : 'Aday yok'}</strong>
                </div>`;
        }

        if (!tableEl) return;

        const tradeAlert = document.getElementById('instantBuyTradeAlert');
        if (tradeAlert) {
            if (items.length === 0) {
                tradeAlert.innerHTML = '<div class="instant-buy-detail instant-buy-detail--watch"><strong>Bugün işlem yok.</strong> Geçmiş kanıt eşiğini geçen bir Al kurulumu bulunmadı. Listeyi doldurmak için zayıf sinyal gösterilmez.</div>';
            } else {
                const actionable = items.filter((item) => item.signalKey === 'Buy' || item.signalKey === 'StrongBuy');
                if (actionable.length === 0) {
                    const radar = items.filter((item) => item.isEarlyRadar || item.signalKey === 'EarlyWatch');
                    tradeAlert.innerHTML = radar.length
                        ? `<div class="instant-buy-detail instant-buy-detail--radar"><strong>ŞİMDİ ALMA.</strong> ${radar.map((x) => escapeHtml(x.symbol)).join(', ')} yalnız izleme listesinde. 12:15'te fiyat/hacim güçlü kalırsa sistem yeniden değerlendirecek; teyit gelmezse işlem yok.</div>`
                        : '<div class="instant-buy-detail instant-buy-detail--watch"><strong>İşlem yok.</strong> Geçmiş doğrulama eşiğini geçen Al adayı bulunmadı.</div>';
                } else {
                const schedule = actionable.slice(0, 3).map((item) =>
                    `<strong>${escapeHtml(item.symbol)}</strong>: ${escapeHtml(item.buyAt || '—')} Al → <strong>${escapeHtml(item.sellAt || '—')} Sat</strong>`).join(' · ');
                tradeAlert.innerHTML = `<div class="instant-buy-detail"><strong>Plan:</strong> ${schedule}<br><span class="small text-muted">Alış saatinde fiyatı kendi aracı kurumundan teyit et. Yahoo gecikmeli olduğu için buradaki fiyatla piyasa emri verme.</span></div>`;
                }
            }
        }
        if (items.length === 0) {
            tableEl.innerHTML = `
                <div class="no-trade-state">
                    <strong>BEKLE</strong>
                    <span>Doğrulanmış Al yok. Yahoo gecikmeli veri sağladığı için anlık fiyat hareketinden işlem önerisi üretilmez.</span>
                </div>`;
            return;
        }

        const showTimes = items.some((x) => x.buyAt || x.sellAt);

        tableEl.innerHTML = `
            <div class="table-responsive">
                <table class="table table-sm align-middle mb-0 instant-buy-table">
                    <thead>
                        <tr>
                            <th>Hisse</th>
                            <th class="text-end">Fiyat</th>
                            <th class="text-center">Karar</th>
                            ${showTimes ? '<th class="text-center">Şimdi ne yap?</th><th class="text-center">Çıkış</th>' : ''}
                        </tr>
                    </thead>
                    <tbody>
                        ${items.map((item) => {
                            const tone = item.signalKey === 'Buy' || item.signalKey === 'StrongBuy'
                                ? 'tone-al' : 'tone-watch';
                            const isRadar = item.isEarlyRadar || item.signalKey === 'EarlyWatch';
                            const times = showTimes
                                ? `<td class="text-center small instant-window"><span class="instant-window-buy">${escapeHtml(item.buyAt || (isRadar ? 'Şimdi alma' : 'Teyit bekle'))}</span></td><td class="text-center small instant-window"><span class="instant-window-sell">${escapeHtml(item.sellAt || (isRadar ? 'Henüz yok' : '—'))}</span></td>`
                                : '';
                            return `
                            <tr class="${tone}">
                                <td>
                                    <a class="fw-bold text-decoration-none" href="/Stocks/Details/${escapeHtml(item.symbol)}">${escapeHtml(item.symbol)}</a>
                                    <div class="small text-muted">${escapeHtml(item.name || '')}</div>
                                    ${item.isEarlyRadar ? `<div class="early-radar-summary">${escapeHtml(item.summary || '')}</div>` : ''}
                                </td>
                                <td class="text-end fw-semibold">${formatNumber(item.close, 2)}</td>
                                <td class="text-center">${instantActionBadge(item)}</td>
                                ${times}
                            </tr>`;
                        }).join('')}
                    </tbody>
                </table>
            </div>`;
    }

    async function refreshAllInstantQuotes() {
        if (!lastInstantBuyData || !Array.isArray(lastInstantBuyData.items)) {
            return;
        }
        const symbols = lastInstantBuyData.items.map((x) => x.symbol).filter(Boolean).slice(0, 12);
        await Promise.all(symbols.map((s) => refreshInstantBuyQuote(s)));
        renderInstantBuy(lastInstantBuyData);
    }

    function getLiveQuoteDayChange(row) {
        if (!row) {
            return null;
        }

        const livePct = row.liveQuoteSessionDayChangePercent;
        if (typeof livePct === 'number' && Number.isFinite(livePct)) {
            return livePct;
        }

        const close = Number(row.close || 0);
        const sessionOpen = Number(row.sessionOpenPrice || 0);
        if (close > 0 && sessionOpen > 0) {
            return ((close - sessionOpen) / sessionOpen) * 100;
        }

        const previousClose = Number(row.previousClose || 0);
        if (close > 0 && previousClose > 0) {
            return ((close - previousClose) / previousClose) * 100;
        }

        const fallback = Number(row.sessionDayChangePercent);
        return Number.isFinite(fallback) ? fallback : null;
    }

    function strictLiveValue(row, value) {
        return row && row.liveQuoteAt ? value : null;
    }

    function applyQuoteToDashboardCollections(symbol, quote) {
        if (!symbol || !quote) {
            return;
        }

        const close = Number(quote.close || 0);
        const previousClose = Number(quote.previousClose || 0);
        const sessionOpen = Number(quote.sessionOpen || 0);
        const dayPct = typeof quote.sessionDayChangePercent === 'number'
            ? quote.sessionDayChangePercent
            : (close > 0 && previousClose > 0 ? ((close - previousClose) / previousClose) * 100 : null);

        const applyToItem = (item) => {
            if (!item || String(item.symbol || '').toUpperCase() !== String(symbol).toUpperCase()) {
                return;
            }
            if (item.analysisSessionDayChangePercent == null &&
                typeof item.sessionDayChangePercent === 'number') {
                item.analysisSessionDayChangePercent = item.sessionDayChangePercent;
            }
            if (close > 0) item.close = close;
            if (previousClose > 0) item.previousClose = previousClose;
            if (sessionOpen > 0) item.sessionOpenPrice = sessionOpen;
            if (dayPct != null) item.sessionDayChangePercent = dayPct;
            if (dayPct != null) item.liveQuoteSessionDayChangePercent = dayPct;
            item.liveQuoteAt = quote.fetchedAt;
            item.liveQuoteSource = quote.source;
        };

        if (lastDashboardData) {
            if (Array.isArray(lastDashboardData.stocks)) {
                lastDashboardData.stocks.forEach(applyToItem);
            }
            if (Array.isArray(lastDashboardData.participationBoard)) {
                lastDashboardData.participationBoard.forEach(applyToItem);
            }
        }

        if (lastInstantBuyData && Array.isArray(lastInstantBuyData.items)) {
            lastInstantBuyData.items.forEach((item) => {
                if (String(item.symbol || '').toUpperCase() !== String(symbol).toUpperCase()) {
                    return;
                }
                if (close > 0) item.close = close;
                if (dayPct != null) item.sessionDayChangePercent = dayPct;
                if (dayPct != null) item.liveQuoteSessionDayChangePercent = dayPct;
                item.liveQuoteAt = quote.fetchedAt;
                item.liveQuoteSource = quote.source;
            });
        }
    }

    function liveAdjustedEodForecast(row) {
        const original = String(row?.eodForecastText || '');
        const baseDay = Number(row?.analysisSessionDayChangePercent);
        const liveDay = getLiveQuoteDayChange(row);
        if (!row?.liveQuoteAt || !Number.isFinite(baseDay) || !Number.isFinite(liveDay)) {
            return { text: original, low: null, high: null, closeText: null };
        }

        const values = [...original.matchAll(/([+-]?)%(\d+(?:[.,]\d+)?)/g)]
            .map((match) => {
                const value = Number(match[2].replace(',', '.'));
                return match[1] === '-' ? -value : value;
            });
        if (values.length < 2) return { text: original, low: null, high: null, closeText: null };

        const delta = liveDay - baseDay;
        const adjusted = values.slice(0, 2).map((value) => value + delta).sort((a, b) => a - b);
        const pct = (value) => `${value >= 0 ? '+' : '-'}%${Math.abs(value).toLocaleString('tr-TR', { minimumFractionDigits: 1, maximumFractionDigits: 1 })}`;
        return {
            text: `Gün sonu ≈ ${pct(adjusted[0])} – ${pct(adjusted[1])}`,
            low: adjusted[0],
            high: adjusted[1],
            closeText: Number(row.previousClose) > 0
                ? `₺${(Number(row.previousClose) * (1 + ((adjusted[0] + adjusted[1]) / 2) / 100)).toLocaleString('tr-TR', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`
                : null
        };
    }

    function parseForecastBand(text, closeText) {
        const original = String(text || '');
        const values = [...original.matchAll(/([+-]?)%(\d+(?:[.,]\d+)?)/g)]
            .map((match) => {
                const value = Number(match[2].replace(',', '.'));
                return match[1] === '-' ? -value : value;
            });
        if (values.length < 2) return { text: original, low: null, high: null, closeText: closeText || null };
        values.sort((a, b) => a - b);
        return { text: original, low: values[0], high: values[1], closeText: closeText || null };
    }

    let participationQuoteRefreshRunning = false;

    async function refreshVisibleParticipationQuotes() {
        if (participationQuoteRefreshRunning || !lastDashboardData ||
            !Array.isArray(lastDashboardData.participationBoard) || document.hidden) {
            return;
        }

        const symbols = [...new Set(lastDashboardData.participationBoard
            .map((row) => String(row.symbol || '').trim().toUpperCase())
            .filter(Boolean))];
        if (symbols.length === 0) {
            return;
        }

        participationQuoteRefreshRunning = true;
        try {
            for (let offset = 0; offset < symbols.length; offset += 6) {
                const batch = symbols.slice(offset, offset + 6);
                const quotes = await Promise.all(batch.map(async (symbol) => {
                    const quote = await refreshInstantBuyQuote(symbol);
                    if (quote) applyQuoteToDashboardCollections(symbol, quote);
                    return quote;
                }));
                if (quotes.some(Boolean)) renderParticipationBoard(lastDashboardData);
            }
        } finally {
            participationQuoteRefreshRunning = false;
        }
    }

    let allStocksQuoteRefreshRunning = false;

    async function refreshLoadedAllStocksQuotes() {
        if (allStocksQuoteRefreshRunning || document.hidden || !lastDashboardData ||
            !lastDashboardData.allStocksLoaded || !Array.isArray(lastDashboardData.stocks)) {
            return;
        }

        const symbols = [...new Set(lastDashboardData.stocks
            .map((row) => String(row.symbol || '').trim().toUpperCase())
            .filter(Boolean))];
        if (symbols.length === 0) return;

        allStocksQuoteRefreshRunning = true;
        try {
            for (let offset = 0; offset < symbols.length; offset += 6) {
                const batch = symbols.slice(offset, offset + 6);
                const quotes = await Promise.all(batch.map(async (symbol) => {
                    const quote = await refreshInstantBuyQuote(symbol);
                    if (quote) applyQuoteToDashboardCollections(symbol, quote);
                    return quote;
                }));

                if (quotes.some(Boolean)) {
                    renderTable(lastDashboardData.stocks,
                        lastDashboardData.showTodaySignalColumn ?? lastDashboardData.isSessionOpen);
                }
            }
        } finally {
            allStocksQuoteRefreshRunning = false;
        }
    }

    async function refreshInstantBuy(forceVisible) {
        if (document.hidden && !forceVisible) {
            return;
        }

        const btn = document.getElementById('instantBuyRefreshBtn');
        if (btn) {
            btn.disabled = true;
            if (forceVisible) {
                btn.textContent = 'Yenileniyor…';
            }
        }

        try {
            const controller = new AbortController();
            const t = setTimeout(() => controller.abort(), 45000);
            const response = await fetch(buildInstantBuyApiUrl(forceVisible), {
                headers: { Accept: 'application/json' },
                signal: controller.signal
            });
            clearTimeout(t);

            if (!response.ok) {
                throw new Error(`HTTP ${response.status}`);
            }

            const data = await response.json();
            if (data.isPending) {
                const verdictEl = document.getElementById('instantBuyVerdict');
                const tableEl = document.getElementById('instantBuyTable');
                if (verdictEl) {
                    verdictEl.textContent = 'HAZIRLANIYOR…';
                    verdictEl.className = 'instant-buy-verdict is-wait';
                }
                if (tableEl) {
                    tableEl.innerHTML = `
                        <div class="alert alert-light mb-0 border-0">
                            Analiz hazırlanıyor. Sonuç gelince otomatik güncellenecek.
                        </div>`;
                }
                return;
            }

            renderInstantBuy(data);
            if (controlKind === 'live') {
                await refreshAllInstantQuotes();
            }
        } catch (error) {
            console.error('Anlık Al tarama hatası:', error);
            const verdictEl = document.getElementById('instantBuyVerdict');
            if (verdictEl && !lastInstantBuyData) {
                verdictEl.textContent = 'BEKLE — tarama hatası';
                verdictEl.className = 'instant-buy-verdict is-wait';
            }
        } finally {
            if (btn) {
                btn.disabled = false;
                btn.textContent = 'Canlı veriyi yenile';
            }
        }
    }

    function scheduleInstantBuyPoll() {
        if (instantBuyPollTimer) {
            clearInterval(instantBuyPollTimer);
        }

        instantBuyPollTimer = setInterval(() => {
            if (!document.hidden) {
                refreshInstantBuy(false);
            }
        }, instantBuyPollSeconds * 1000);
    }

    function setLoading(isLoading) {
        if (loadingBanner) {
            loadingBanner.classList.toggle('d-none', !isLoading);
        }
    }

    function setStatus(text, variant) {
        if (!liveStatusBadgeEl) {
            return;
        }

        liveStatusBadgeEl.textContent = text;
        liveStatusBadgeEl.className = `badge bg-${variant}`;
    }

    function updateCountdownLabel() {
        if (!nextRefreshLabelEl) {
            return;
        }

        if (!liveEnabled) {
            nextRefreshLabelEl.textContent = 'Otomatik yenileme kapalı';
            return;
        }

        if (document.hidden) {
            nextRefreshLabelEl.textContent = 'Sekme arka planda — güncelleme duraklatıldı';
            return;
        }

        const minutes = Math.floor(secondsUntilRefresh / 60);
        const seconds = secondsUntilRefresh % 60;
        nextRefreshLabelEl.textContent = `Sonraki güncelleme: ${minutes}:${String(seconds).padStart(2, '0')}`;
    }

    function resetCountdown() {
        secondsUntilRefresh = intervalSeconds;
        updateCountdownLabel();
    }

    function updateStats(data) {
        const statTotal = document.getElementById('statTotalCount');
        const statBuy = document.getElementById('statBuyCount');
        const statAvg = document.getElementById('statAvgScore');
        const statCompliant = document.getElementById('statCompliantCount');

        if (statTotal) statTotal.textContent = data.totalCount;
        if (statBuy) {
            if (horizonMode === 'today') {
                const n = (data.sameDayBuyCandidates || []).filter((r) =>
                    r.sameDayRecommendation === 'StrongBuy' || r.sameDayRecommendation === 'Buy').length;
                statBuy.textContent = String(n);
            } else {
                const planBuys = (data.dailyTradePlan && data.dailyTradePlan.buys) || [];
                const opp = (data.dailyTradePlan && data.dailyTradePlan.opportunityBuys) || [];
                const n = planBuys.length + opp.length;
                statBuy.textContent = String(n > 0 ? n : (data.strongBuyOrBuyCount ?? 0));
            }
        }
        if (statAvg) statAvg.textContent = formatNumber(data.averageScore, 0);
        if (statCompliant) statCompliant.textContent = data.compliantCount;
    }

    function updateCharts(data) {
        if (window.topScoresChart && data.topOpportunities) {
            window.topScoresChart.data.labels = data.topOpportunities.map((x) => x.symbol);
            window.topScoresChart.data.datasets[0].data = data.topOpportunities.map((x) => x.score);
            window.topScoresChart.update('none');
        }

        if (window.sectorPerformanceChart && data.sectorPerformance) {
            const entries = Object.entries(data.sectorPerformance)
                .sort((a, b) => b[1] - a[1]);

            window.sectorPerformanceChart.data.labels = entries.map((x) => x[0]);
            window.sectorPerformanceChart.data.datasets[0].data = entries.map((x) => x[1]);
            window.sectorPerformanceChart.data.datasets[0].backgroundColor = entries.map((x) =>
                x[1] >= 0 ? '#198754' : '#dc3545');
            window.sectorPerformanceChart.update('none');
        }
    }

    function renderTopOpportunities(stocks) {
        if (!topOpportunitiesContainer || !Array.isArray(stocks)) {
            return;
        }

        const top = stocks.slice(0, 10);
        if (top.length === 0) {
            topOpportunitiesContainer.innerHTML = '';
            return;
        }

        topOpportunitiesContainer.innerHTML = top.map((stock) => `
            <div class="col-lg-6">
                <div class="card h-100 border-0 shadow-sm">
                    <div class="card-body">
                        <div class="d-flex justify-content-between align-items-start gap-3">
                            <div>
                                <div class="d-flex align-items-center gap-2 flex-wrap">
                                    <h3 class="h5 mb-0">
                                        <a class="text-decoration-none" href="/Stocks/Details/${stock.symbol}">${stock.symbol}</a>
                                    </h3>
                                    <span class="badge ${stock.recommendationBadge}">${stock.recommendationText}</span>
                                    <span class="badge ${stock.complianceBadge}">${stock.complianceText}</span>
                                </div>
                                <div class="text-muted">${stock.name} - ${stock.sector}</div>
                            </div>
                            <div class="text-end">
                                <div class="text-muted small">Skor</div>
                                <div class="fs-3 fw-bold">${stock.score}</div>
                            </div>
                        </div>
                        <div class="progress my-3" style="height: 8px;">
                            <div class="progress-bar" role="progressbar" style="width: ${stock.score}%;"
                                 aria-valuenow="${stock.score}" aria-valuemin="0" aria-valuemax="100"></div>
                        </div>
                        <div class="row text-center g-2 mb-0">
                            <div class="col">
                                <div class="text-muted small">Tarih</div>
                                <div class="fw-semibold">${stock.analysisDateText || ''}</div>
                            </div>
                            <div class="col">
                                <div class="text-muted small">Ön. Kap.</div>
                                <div class="fw-semibold">${formatNumber(stock.open, 2)}</div>
                            </div>
                            <div class="col">
                                <div class="text-muted small">Yüksek</div>
                                <div class="fw-semibold">${formatNumber(stock.high, 2)}</div>
                            </div>
                            <div class="col">
                                <div class="text-muted small">Düşük</div>
                                <div class="fw-semibold">${formatNumber(stock.low, 2)}</div>
                            </div>
                            <div class="col">
                                <div class="text-muted small">Kapanış</div>
                                <div class="fw-semibold">${formatNumber(stock.close, 2)}</div>
                            </div>
                            <div class="col">
                                <div class="text-muted small">Anlık</div>
                                <div class="fw-semibold">${formatNumber(stock.close, 2)}</div>
                                <div class="mt-1">${dayPctPill(stock.sessionDayChangePercent)}${intradayVolatilityNote(stock)}</div>
                            </div>
                            <div class="col">
                                <div class="text-muted small">1 Ay</div>
                                <div class="fw-semibold">${formatNumber(stock.monthlyPerformancePercent, 2)}%</div>
                            </div>
                        </div>
                    </div>
                </div>
            </div>`).join('');
    }

    function escapeHtml(s) {
        return String(s ?? '')
            .replace(/&/g, '&amp;')
            .replace(/</g, '&lt;')
            .replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;');
    }

    function dayPctPill(dayPct, size) {
        const sizeClass = size === 'lg' ? ' day-pct-pill--lg' : '';
        if (dayPct == null) {
            return `<span class="day-pct-pill day-pct-pill--empty${sizeClass}">—</span>`;
        }
        const tone = dayPct > 0 ? 'up' : dayPct < 0 ? 'down' : 'flat';
        const sign = dayPct > 0 ? '+' : '';
        const text = sign + formatNumber(dayPct, 2) + '%';
        return `<span class="day-pct-pill day-pct-pill--${tone}${sizeClass}" title="Canlı seans değişimi">${text}</span>`;
    }

    function intradayVolatilityNote(stock) {
        const close = Number(stock?.close || 0);
        const sessionOpen = Number(stock?.sessionOpenPrice || 0);
        const high = Number(stock?.high || 0);
        const low = Number(stock?.low || 0);
        const parts = [];

        if (close > 0 && sessionOpen > 0) {
            const move = ((close - sessionOpen) / sessionOpen) * 100;
            const sign = move > 0 ? '+' : '';
            parts.push(`Açılış→şimdi ${sign}${formatNumber(move, 2)}%`);
        }

        if (high > 0 && low > 0) {
            const base = sessionOpen > 0 ? sessionOpen : close;
            if (base > 0) {
                const swing = ((high - low) / base) * 100;
                parts.push(`gün aralığı ${formatNumber(swing, 2)}%`);
            }
        }

        if (parts.length === 0) {
            return '';
        }

        return `<div class="text-muted small mt-1">${escapeHtml(parts.join(' · '))}</div>`;
    }

    function dayPctHeaderHtml() {
        const isPreOpen = controlKind === 'premarket';
        const isLiveIntraday = controlKind === 'today' || isIntradayPlan();
        const dataDate = isPreOpen && lastDashboardData?.marketDataDate
            ? formatDate(lastDashboardData.marketDataDate)
            : '';
        const label = isPreOpen
            ? `${dataDate || 'Son'} kapanış %`
            : isLiveIntraday
                ? 'Gün içi %'
                : 'Gün %';
        const title = isPreOpen
            ? `${dataDate || 'Son tamamlanan seans'} kesin kapanış değişimi. Seans açılmadan gün içi yüzde gösterilmez.`
            : isLiveIntraday
                ? 'Açılıştan beri canlı seans değişimi. Gün içi oynaklık ve yön, kotasyon geldikçe güncellenir.'
                : 'Bugünkü seans değişimi (+ yeşil / − kırmızı). Al/Sat sinyali fiyat büyüklüğünden bağımsızdır.';
        return `<span class="day-pct-header" title="${title}">${label} <span class="day-pct-header-hint" aria-hidden="true">↕</span></span>`;
    }

    function chainWarnHtml(row) {
        const label = row && (row.profitChainLabel || '');
        if (!label) {
            return '<span class="text-muted">—</span>';
        }
        const zone = row.profitChainZone || '';
        const sell = !!row.profitChainSuggestSell || zone === 'break' || zone === 'fade';
        const cls = sell ? 'chain-pill chain-pill--sell'
            : zone === 'near' ? 'chain-pill chain-pill--near'
            : 'chain-pill chain-pill--room';
        const title = row.profitChainSummary || 'Geçmişe göre tipik gün zirvesi. Garanti değil.';
        return `<span class="${cls}" title="${escapeHtml(title)}">${escapeHtml(label)}</span>`;
    }

    function buildWhyPopup(stock) {
        const lines = Array.isArray(stock.signalWhyLines)
            ? stock.signalWhyLines
            : (Array.isArray(stock.whyLines) ? stock.whyLines : []);
        if (lines.length === 0) {
            const fallback = [
                stock.sameDaySummary,
                stock.tomorrowSummary,
                stock.recommendationText ? `10g: ${stock.recommendationText}` : ''
            ].filter(Boolean);
            if (fallback.length === 0) {
                return '<div class="why-empty">Bu hisse için detaylı gerekçe yok.</div>'
                    + '<div class="why-risk">Garanti yok · yanlış olabilir · zararı göze almadan alma.</div>';
            }
            return `<ul class="why-list">${fallback.map((l) => `<li>${escapeHtml(l)}</li>`).join('')}</ul>`
                + '<div class="why-risk">Garanti yok · yanlış olabilir · zararı göze almadan alma.</div>';
        }
        const hasRisk = lines.some((l) => String(l).includes('Garanti yok'));
        return `<ul class="why-list">${lines.map((l) => `<li>${escapeHtml(l)}</li>`).join('')}</ul>`
            + (hasRisk ? '' : '<div class="why-risk">Garanti yok · yanlış olabilir · zararı göze almadan alma.</div>');
    }

    function buildWhyFromLines(lines, extra) {
        const list = Array.isArray(lines) ? lines.filter(Boolean) : [];
        if (extra) list.push(extra);
        if (list.length === 0) {
            return '<div class="why-empty">Gerekçe yok.</div>'
                + '<div class="why-risk">Garanti yok · yanlış olabilir.</div>';
        }
        const hasRisk = list.some((l) => String(l).includes('Garanti yok'));
        return `<ul class="why-list">${list.map((l) => `<li>${escapeHtml(l)}</li>`).join('')}</ul>`
            + (hasRisk ? '' : '<div class="why-risk">Garanti yok · yanlış olabilir · zararı göze almadan alma.</div>');
    }

    /** Güçlü Al / Al / Sat rozeti — üzerine gelince neden baloncuğu */
    function signalWhyBadge(badgeClass, label, title, whyBodyHtml) {
        return `<button type="button" class="why-eye-btn signal-why-btn" aria-label="${escapeHtml(label)} — neden?">
            <span class="badge signal-badge ${badgeClass || 'bg-secondary'}">${escapeHtml(label || 'Bekle')}</span>
            <span class="why-popup" role="tooltip">
                <span class="why-popup-title">${escapeHtml(title)}</span>
                ${whyBodyHtml}
            </span>
        </button>`;
    }

    function wireWhyPopups(root) {
        if (!root) return;
        root.querySelectorAll('.why-eye-btn').forEach((btn) => {
            if (btn.dataset.whyWired === '1') return;
            btn.dataset.whyWired = '1';
            const popup = btn.querySelector('.why-popup');
            if (!popup) return;

            const place = () => {
                popup.classList.add('is-fixed-open');
                const r = btn.getBoundingClientRect();
                const w = Math.min(360, window.innerWidth - 16);
                popup.style.width = w + 'px';
                let left = r.left + (r.width / 2) - (w / 2);
                if (left < 8) left = 8;
                if (left + w > window.innerWidth - 8) left = window.innerWidth - w - 8;
                let top = r.top - 8;
                popup.style.left = left + 'px';
                popup.style.top = '0px';
                const h = popup.offsetHeight || 140;
                top = r.top - h - 10;
                if (top < 8) top = r.bottom + 10;
                popup.style.top = top + 'px';
                popup.style.bottom = 'auto';
                popup.style.right = 'auto';
            };

            const hide = () => {
                popup.classList.remove('is-fixed-open');
                popup.style.left = '';
                popup.style.top = '';
                popup.style.width = '';
            };

            btn.addEventListener('mouseenter', place);
            btn.addEventListener('mouseleave', hide);
            btn.addEventListener('focus', place);
            btn.addEventListener('blur', hide);
            btn.addEventListener('click', (e) => {
                e.preventDefault();
                e.stopPropagation();
                if (popup.classList.contains('is-fixed-open')) hide();
                else place();
            });
        });
    }

    function renderTable(stocks, showTodayColumn) {
        if (!stocksTableBody || !Array.isArray(stocks)) {
            return;
        }

        const showToday = horizonMode === 'today' || !!showTodayColumn;
        document.querySelectorAll('.col-bugun').forEach((el) => {
            el.classList.toggle('d-none', horizonMode !== 'today');
        });
        document.querySelectorAll('.col-yarin').forEach((el) => {
            el.classList.toggle('d-none', horizonMode !== 'tomorrow');
        });

        const colSpan = 12;
        const filtered = filterStocksForMode(stocks);

        if (filtered.length === 0) {
            stocksTableBody.innerHTML = `
                <tr>
                    <td colspan="${colSpan}" class="text-center text-muted py-4">
                        Seçili filtrelere uyan hisse bulunamadı.
                    </td>
                </tr>`;
            if (emptyFilterAlert) {
                emptyFilterAlert.classList.remove('d-none');
            }
            return;
        }

        if (emptyFilterAlert) {
            emptyFilterAlert.classList.add('d-none');
        }

        const rank = {
            StrongBuy: 0,
            Buy: 1,
            Sell: 2,
            Hold: 3,
            StrongSell: 4
        };

        const ordered = [...filtered].sort((a, b) => {
            const key = horizonMode === 'today' ? 'sameDayRecommendation' : 'tomorrowRecommendation';
            const ra = rank[a[key]] ?? 3;
            const rb = rank[b[key]] ?? 3;
            if (ra !== rb) return ra - rb;
            return (b.score ?? 0) - (a.score ?? 0);
        });

        stocksTableBody.innerHTML = ordered.map((stock) => {
            const showOutcome = isPastControl();
            const rowOutcome = showOutcome ? outcomeRowClass(stock.predictionOutcome) : '';

            const todayCell = horizonMode === 'today' ? `
                <td class="text-center signal-col col-bugun">
                    ${signalWhyBadge(
                        stock.sameDayRecommendationBadge || 'bg-secondary',
                        stock.sameDayRecommendationText || 'Bekle',
                        `${stock.symbol} · bugün neden ${stock.sameDayRecommendationText || 'Bekle'}?`,
                        buildWhyPopup(stock))}
                    ${showOutcome ? `<div class="mt-1">${outcomeBadgeHtml(stock.predictionOutcome, stock.predictionOutcomeText)}</div>` : ''}
                </td>` : '';

            const timingCell = horizonMode === 'today' ? `
                <td class="text-center col-bugun today-timing-cell">
                    <strong class="${stock.todayTimingConfirmed ? 'text-success' : 'text-muted'}">${escapeHtml(stock.todayBuyAt || 'İşlem yok')}</strong>
                    ${stock.todaySellAt && stock.todaySellAt !== '—' ? `<span class="today-timing-arrow">→</span><strong>${escapeHtml(stock.todaySellAt)}</strong>` : ''}
                    <div class="small text-muted mt-1" title="${escapeHtml(stock.todayTimingNote || '')}">${escapeHtml(stock.todayTimingNote || '')}</div>
                </td>` : '';

            const tomorrowCell = horizonMode === 'tomorrow' ? `
                <td class="text-center signal-col col-yarin">
                    ${signalWhyBadge(
                        stock.tomorrowRecommendationBadge || 'bg-secondary',
                        stock.tomorrowRecommendationText || 'Bekle',
                        `${stock.symbol} · yarın neden ${stock.tomorrowRecommendationText || 'Bekle'}?`,
                        buildWhyFromLines(stock.signalWhyLines, stock.tomorrowSummary))}
                </td>` : '';

            return `
            <tr data-symbol="${stock.symbol}" class="${rowOutcome}">
                <td>
                    <a class="fw-semibold text-decoration-none" href="/Stocks/Details/${stock.symbol}">${escapeHtml(stock.symbol)}</a>
                    <div class="stock-name">${escapeHtml(stock.name)}</div>
                    ${showOutcome && horizonMode !== 'today' ? `<div class="mt-1">${outcomeBadgeHtml(stock.predictionOutcome, stock.predictionOutcomeText)}</div>` : ''}
                </td>
                <td><span class="text-nowrap">${escapeHtml(stock.sector)}</span></td>
                <td class="text-end text-nowrap num fw-semibold">${stock.liveQuoteAt
                    ? formatNumber(stock.close, 2)
                    : '<span class="small text-muted">Güncelleniyor…</span>'}</td>
                <td class="text-end text-nowrap day-pct-col">${stock.liveQuoteAt
                    ? dayPctPill(strictLiveValue(stock, getLiveQuoteDayChange(stock)), 'lg')
                    : '<span class="small text-muted">Canlı veri bekleniyor</span>'}
                    ${stock.liveQuoteAt ? intradayVolatilityNote(stock) : ''}
                    ${horizonMode === 'today' && stock.profitChainLabel ? `<div class="mt-1">${chainWarnHtml(stock)}</div>` : ''}
                </td>
                <td>
                    <span class="badge ${stock.complianceBadge}">${escapeHtml(stock.complianceText)}</span>
                </td>
                <td class="text-end fw-bold">${stock.score}</td>
                ${todayCell}
                ${timingCell}
                ${tomorrowCell}
                <td class="text-center signal-col">
                    ${signalWhyBadge(
                        stock.shortHorizonRecommendationBadge || 'bg-secondary',
                        stock.shortHorizonRecommendationText || 'Bekle',
                        `${stock.symbol} · 2g neden?`,
                        buildWhyFromLines(stock.signalWhyLines, `2g skor ${stock.shortHorizonScore ?? '—'}`))}
                </td>
                <td class="text-center signal-col">
                    ${signalWhyBadge(
                        stock.recommendationBadge,
                        stock.recommendationText,
                        `${stock.symbol} · 10g neden?`,
                        buildWhyFromLines(stock.signalWhyLines, `10g skor ${stock.score ?? '—'}`))}
                </td>
                <td class="text-center col-why">
                    <button type="button" class="why-eye-btn" aria-label="Neden bu sinyal?">
                        <svg class="why-eye-icon" viewBox="0 0 24 24" width="18" height="18" aria-hidden="true">
                            <path fill="currentColor" d="M12 5c-5 0-9.3 3.1-11 7 1.7 3.9 6 7 11 7s9.3-3.1 11-7c-1.7-3.9-6-7-11-7zm0 12a5 5 0 1 1 0-10 5 5 0 0 1 0 10zm0-2.5a2.5 2.5 0 1 0 0-5 2.5 2.5 0 0 0 0 5z"/>
                        </svg>
                        <span class="why-popup" role="tooltip">
                            <span class="why-popup-title">${escapeHtml(stock.symbol)} — neden?</span>
                            ${buildWhyPopup(stock)}
                        </span>
                    </button>
                </td>
            </tr>`;
        }).join('');
        wireWhyPopups(stocksTableBody);
    }

    function renderTodaySignalChanges(changes) {
        const container = document.getElementById('todaySignalChanges');
        if (!container || !Array.isArray(changes)) {
            return;
        }

        if (changes.length === 0) {
            container.innerHTML = `
                <div class="alert alert-light mb-0" id="noSignalChangesAlert">
                    Bugün henüz teyitli sinyal değişimi kaydedilmedi. Aynı fiyatla oluşan skor zikzakları burada gösterilmez.
                </div>`;
            return;
        }

        container.innerHTML = `
            <div class="table-responsive">
                <table class="table table-sm align-middle mb-0">
                    <thead>
                        <tr>
                            <th>Saat</th>
                            <th>Hisse</th>
                            <th>Önceki</th>
                            <th>Yeni</th>
                            <th class="text-end">Fiyat</th>
                        </tr>
                    </thead>
                    <tbody id="todaySignalChangesBody">
                        ${changes.map((change) => {
                            const time = new Date(change.changedAt);
                            const hh = String(time.getHours()).padStart(2, '0');
                            const mm = String(time.getMinutes()).padStart(2, '0');
                            const ss = String(time.getSeconds()).padStart(2, '0');
                            return `
                            <tr>
                                <td>${hh}:${mm}:${ss}</td>
                                <td>
                                    <span class="fw-semibold">${change.symbol}</span>
                                    <div class="text-muted small">${change.name}</div>
                                </td>
                                <td>
                                    <span class="badge bg-secondary">${change.previousRecommendationText}</span>
                                    <span class="text-muted small">(${change.previousScore})</span>
                                </td>
                                <td>
                                    <span class="badge bg-primary">${change.newRecommendationText}</span>
                                    <span class="text-muted small">(${change.newScore})</span>
                                </td>
                                <td class="text-end">${formatNumber(change.closePrice, 2)}</td>
                            </tr>`;
                        }).join('')}
                    </tbody>
                </table>
            </div>`;
    }

    function renderNextDayCandidateTable(options) {
        const {
            containerId,
            badgeId,
            noteId,
            emptyId,
            candidates,
            targetDateText,
            noteText,
            emptyMessage,
            targetLabel
        } = options;

        const container = document.getElementById(containerId);
        if (!container) {
            return;
        }

        const badge = document.getElementById(badgeId);
        if (badge && targetDateText) {
            badge.textContent = `Hedef: ${targetDateText}`;
        }

        const note = document.getElementById(noteId);
        if (note && noteText) {
            note.textContent = noteText;
        }

        const rows = Array.isArray(candidates) ? candidates : [];
        if (rows.length === 0) {
            container.innerHTML = `
                <div class="alert alert-light mb-0" id="${emptyId}">
                    ${emptyMessage}
                </div>`;
            return;
        }

        container.innerHTML = `
            <div class="table-responsive">
                <table class="table table-sm align-middle mb-0">
                    <thead>
                        <tr>
                            <th>Hisse</th>
                            <th>Sektör</th>
                            <th class="text-end">Son fiyat</th>
                            <th class="text-end day-pct-col">${dayPctHeaderHtml()}</th>
                            <th class="text-end">Geçmiş isabet</th>
                            <th class="text-end">Örnek</th>
                            <th class="text-end">Güven</th>
                            <th>Özet</th>
                        </tr>
                    </thead>
                    <tbody>
                        ${rows.map((row) => {
                            const reasons = Array.isArray(row.reasons) && row.reasons.length
                                ? row.reasons.join(' · ')
                                : (row.summary || '');
                            return `
                            <tr title="${reasons.replace(/"/g, '&quot;')}">
                                <td>
                                    <a class="fw-semibold text-decoration-none" href="/Stocks/Details/${row.symbol}">${row.symbol}</a>
                                    <div class="text-muted small">${row.name || ''}</div>
                                </td>
                                <td><span class="text-nowrap">${row.sector || ''}</span></td>
                                <td class="text-end fw-semibold">${formatNumber(row.close, 2)}</td>
                                <td class="text-end day-pct-col">${dayPctPill(row.sessionDayChangePercent, 'lg')}${intradayVolatilityNote(row)}</td>
                                <td class="text-end text-success fw-semibold">%${formatNumber(row.hitRatePercent, 0)}</td>
                                <td class="text-end">${row.sampleCount ?? 0}</td>
                                <td class="text-end">
                                    <span class="badge bg-success">~%${row.confidence ?? 0}</span>
                                </td>
                                <td class="small text-muted">${row.summary || ''}</td>
                            </tr>`;
                        }).join('')}
                    </tbody>
                </table>
            </div>
            <p class="text-muted small mt-2 mb-0">
                Hedef gün: <strong>${targetDateText || '—'}</strong>
                · ${targetLabel}
                · Yatırım tavsiyesi değildir.
            </p>`;
    }

    function renderNextDaySurge(data) {
        renderNextDayCandidateTable({
            containerId: 'nextDaySurgeTable',
            badgeId: 'nextDaySurgeTargetBadge',
            noteId: 'nextDaySurgeNote',
            emptyId: 'nextDaySurgeEmpty',
            candidates: data.nextDaySurgeCandidates,
            targetDateText: data.nextDaySurgeTargetDateText,
            noteText: data.nextDaySurgeNote,
            emptyMessage: 'Şu an katılım uygun ≥+%5 adayı yok (kurulum sıkı). Panel yenilenince tekrar bakar.',
            targetLabel: 'Kapanış kurulum → sonraki seans ≥+%5'
        });

        renderNextDayCandidateTable({
            containerId: 'nextDayPlus2Table',
            badgeId: 'nextDayPlus2TargetBadge',
            noteId: 'nextDayPlus2Note',
            emptyId: 'nextDayPlus2Empty',
            candidates: data.nextDayPlus2Candidates,
            targetDateText: data.nextDaySurgeTargetDateText,
            noteText: data.nextDayPlus2Note,
            emptyMessage: 'Şu an katılım uygun ≥+%1 adayı yok. Panel yenilenince tekrar bakar.',
            targetLabel: 'Kapanış kurulum → sonraki seans ≥+%1'
        });
    }

    function renderTodayPlan() {
        // Bugün katılım tablosu kaldırıldı — tek katılım tablosu kullanılıyor.
    }

    function applyHorizonMode(data) {
        const select = document.getElementById('horizonModeSelect');
        // Anlık/öğle sonrası gerçek tarih seçimi değildir. API varsayılan
        // "bugün" tarihini döndürse de dropdown modunu ezmemelidir.
        if (data && data.selectedControlDate && select && controlKind !== 'live' && !isIntradayPlan()) {
            const match = [...select.options].find((o) => o.value === data.selectedControlDate);
            if (match && select.value !== data.selectedControlDate) {
                select.value = data.selectedControlDate;
            }
            if (data.selectedControlKind) {
                controlKind = data.selectedControlKind;
            }
            selectedAsOf = data.selectedControlDate;
            syncHorizonFromControl();
        } else if (select && selectedAsOf && select.value !== selectedAsOf) {
            select.value = selectedAsOf;
        }

        const hint = document.getElementById('horizonModeHint');
        if (hint) {
            if (controlKind === 'live') {
                hint.textContent = 'Anlık görünüm · canlı Al/Sat ve işlem saatleri. Garanti değildir.';
            } else if (isIntradayPlan()) {
                hint.textContent = `${intradayPlanMeta[controlKind].title} · ${intradayPlanMeta[controlKind].note} Garanti değildir.`;
            } else if (controlKind === 'past') {
                hint.textContent = 'Geçmiş gün · tuttu=yeşil satır, tutmadı=kırmızı. Ertesi kapanışa göre.';
            } else if (controlKind === 'forward') {
                hint.textContent = 'İleri gün · yarın / +2 plan görünümü. Garanti yok.';
            } else {
                hint.textContent = data && data.isSessionOpen
                    ? 'Bugün · aynı gün Al/Sat. Makro haber seçilen güne göre.'
                    : 'Bugün (seans günü) · aynı gün Al/Sat. Makro haber seçilen güne göre.';
            }
        }

        document.querySelectorAll('.mode-today').forEach((el) => {
            el.classList.toggle('d-none', horizonMode !== 'today');
        });
        document.querySelectorAll('.mode-tomorrow').forEach((el) => {
            el.classList.toggle('d-none', horizonMode !== 'tomorrow');
        });
        document.querySelectorAll('.mode-live').forEach((el) => {
            el.classList.toggle('d-none', controlKind !== 'live');
        });

        const dateLabel = controlKind === 'premarket'
            ? formatDate(localTodayIso())
            : selectedAsOf
            ? selectedAsOf.split('-').reverse().join('.')
            : (data?.selectedControlDate ? formatDate(data.selectedControlDate) : '');

        const hero = document.getElementById('panelHeroSub');
        if (hero) {
            if (controlKind === 'live') {
                hero.textContent = 'Anlık kontrol · Al / Sat saati · alarm';
            } else if (isIntradayPlan()) {
                hero.textContent = `${intradayPlanMeta[controlKind].time} · gün içi karar planı`;
            } else if (controlKind === 'past') {
                hero.textContent = `${dateLabel} geçmiş · tuttu / tutmadı`;
            } else if (horizonMode === 'today') {
                hero.textContent = 'Bugün kontrol · aynı gün Al / Sat · isabet';
            } else {
                hero.textContent = 'Yarın kontrol · katılım planı · tahmini % · isabet';
            }
        }

        const boardTitle = document.getElementById('participationBoardTitle');
        if (boardTitle) {
            if (controlKind === 'past') {
                boardTitle.textContent = `Katılım tablosu · ${dateLabel}`;
            } else if (isIntradayPlan()) {
                boardTitle.textContent = `${intradayPlanMeta[controlKind].title} · işlem planı`;
            } else {
                boardTitle.textContent = horizonMode === 'today'
                    ? `${dateLabel || 'Bugün'} karar ve kapanış tahmini`
                    : 'Katılım tablosu (yarın)';
            }
        }

        const boardNote = document.getElementById('participationBoardNote');
        if (boardNote) {
            if (controlKind === 'past') {
                boardNote.textContent = 'O günkü sinyal + ertesi gün tuttu/tutmadı. Yeşil=tuttu, kırmızı=tutmadı.';
            } else if (horizonMode === 'today') {
                const completedDate = controlKind === 'premarket' && data.marketDataDate
                    ? formatDate(data.marketDataDate)
                    : '';
                boardNote.innerHTML = isIntradayPlan()
                    ? `<strong class="text-body">${intradayPlanMeta[controlKind].title}:</strong> ${intradayPlanMeta[controlKind].note}${completedDate ? ` Gösterilen fiyat: <strong class="text-body">${escapeHtml(completedDate)} kesin kapanışı</strong>.` : ''} Satırdaki Al/Sat saati koşullu plandır; garanti değildir.`
                    : `<strong class="text-body">Ne yapmalıyım?</strong> sütunu işlem yönünü açıkça gösterir. <strong class="text-body">${escapeHtml(dateLabel || 'Bugün')} tahmini kapanış</strong> 17:00–18:00 aralığında beklenen toplam günlük yüzdeyi gösterir; garanti değildir.`;
            } else {
                boardNote.textContent = 'Yarın planı. Alış/Satış saati yoksa alma. Garanti değil.';
            }
        }

        const stocksTitle = document.getElementById('allStocksTitle');
        if (stocksTitle) {
            if (controlKind === 'past') {
                stocksTitle.textContent = `Tüm hisseler · ${dateLabel}`;
            } else {
                stocksTitle.textContent = horizonMode === 'today' ? 'Tüm hisseler · bugün' : 'Tüm hisseler · yarın';
            }
        }

        const stocksHint = document.getElementById('allStocksModeHint');
        if (stocksHint) {
            stocksHint.textContent = controlKind === 'past'
                ? 'Geçmiş sinyal · tuttu/tutmadı renkli'
                : (horizonMode === 'today' ? 'Bugün sinyaline göre sıralı' : 'Yarın sinyaline göre sıralı');
        }

        const buyLabel = document.getElementById('statBuyLabel');
        if (buyLabel) {
            buyLabel.textContent = horizonMode === 'today' ? 'Bugün Al' : 'Yarın Al';
        }
    }

    function filterStocksForMode(stocks, data) {
        let list = Array.isArray(stocks) ? [...stocks] : [];
        // Geçmiş denetimi filtrelenmez: kaçırılanlar dahil bütün hisseler görünmeli.
        if (isPastControl()) return list;
        const signalFilter = config.recommendationFilter;
        if (signalFilter && signalFilter.toLowerCase() !== 'riskybuy') {
            list = list.filter((s) => {
                if (horizonMode === 'today') {
                    return s.sameDayRecommendation === signalFilter;
                }
                return s.tomorrowRecommendation === signalFilter
                    || s.recommendation === signalFilter;
            });
        }
        return list;
    }

    function morningStorageKey(tradeDate) {
        return 'morning-oneshot:' + (tradeDate || 'unknown');
    }

    function loadMorningChecks(tradeDate) {
        try {
            const raw = localStorage.getItem(morningStorageKey(tradeDate));
            return raw ? JSON.parse(raw) : {};
        } catch {
            return {};
        }
    }

    function saveMorningChecks(tradeDate, map) {
        try {
            localStorage.setItem(morningStorageKey(tradeDate), JSON.stringify(map));
        } catch {
            /* ignore */
        }
    }

    function renderMorningChecklist(data) {
        const checklist = data.morningChecklist;
        const section = document.getElementById('morningChecklistSection');
        if (!checklist || !section) {
            return;
        }

        const headline = document.getElementById('morningChecklistHeadline');
        if (headline) {
            headline.textContent = checklist.headline || '';
        }

        const dateBadge = document.getElementById('morningTradeDateBadge');
        if (dateBadge) {
            dateBadge.textContent = checklist.tradeDateText || '—';
        }

        const buySummary = document.getElementById('morningBuySummary');
        if (buySummary) {
            buySummary.textContent = checklist.buySummary || (checklist.buyTimeText || '10:15');
        }

        const ruleNote = document.getElementById('morningRuleNote');
        if (ruleNote) {
            ruleNote.textContent =
                'Kutuları işaretle (bu cihazda saklanır). Satış saati = sat; geceye taşıma yok. En geç ' +
                (checklist.hardExitTimeText || '16:00') + '.';
        }

        const copyBtn = document.getElementById('morningCopyBtn');
        if (copyBtn) {
            copyBtn.onclick = async () => {
                const text = checklist.copyText || '';
                try {
                    await navigator.clipboard.writeText(text);
                    copyBtn.textContent = 'Kopyalandı';
                    copyBtn.classList.add('morning-copy-ok');
                    setTimeout(() => {
                        copyBtn.textContent = 'Alarm listesini kopyala';
                        copyBtn.classList.remove('morning-copy-ok');
                    }, 1600);
                } catch {
                    window.prompt('Kopyala:', text);
                }
            };
        }

        const container = document.getElementById('morningChecklistItems');
        if (!container) {
            return;
        }

        const items = Array.isArray(checklist.items) ? checklist.items : [];
        if (items.length === 0) {
            container.innerHTML = `
                <div class="alert alert-warning mb-0">
                    Bugün alınacak katılım hissesi yok. Zorla alma; paneli kapatabilirsin.
                </div>`;
            return;
        }

        const checks = loadMorningChecks(checklist.tradeDateText);
        container.innerHTML = `
            <ul class="morning-alarm-list">
                ${items.map((item) => {
                    const id = `mchk-${item.symbol}`;
                    const done = !!checks[item.symbol];
                    const gain = item.expectedGainText || '';
                    const hit = item.hitRateText || '';
                    return `
                    <li class="morning-alarm-item${done ? ' done' : ''}" data-symbol="${item.symbol}">
                        <input type="checkbox" id="${id}" ${done ? 'checked' : ''} aria-label="${item.symbol}">
                        <label for="${id}" class="morning-alarm-symbol mb-0">${item.symbol}</label>
                        <span class="badge ${item.signalText === 'Güçlü Al' ? 'bg-success' : 'bg-primary'}">${item.signalText || 'Al'}</span>
                        <span class="morning-alarm-times">
                            <span class="buy">${item.buyAt || '10:15'} Al</span>
                            →
                            <span class="sell">${item.sellAt || '—'} Sat</span>
                        </span>
                        <span class="katilim-metrics">
                            ${gain ? `<span class="katilim-gain">${gain}</span>` : ''}
                            ${hit ? `<span class="katilim-hit">isabet ${hit}</span>` : ''}
                        </span>
                    </li>`;
                }).join('')}
            </ul>`;

        container.querySelectorAll('input[type="checkbox"]').forEach((box) => {
            box.addEventListener('change', () => {
                const li = box.closest('.morning-alarm-item');
                const symbol = li && li.getAttribute('data-symbol');
                if (!symbol) return;
                const map = loadMorningChecks(checklist.tradeDateText);
                map[symbol] = box.checked;
                saveMorningChecks(checklist.tradeDateText, map);
                li.classList.toggle('done', box.checked);
            });
        });
    }

    function renderMacroNews(news) {
        const gate = document.getElementById('macroNewsLazyGate');
        const content = document.getElementById('macroNewsContent');
        const badge = document.getElementById('macroNewsStanceBadge');
        const summary = document.getElementById('macroNewsSummary');
        const upcoming = document.getElementById('macroNewsUpcoming');
        const bias = document.getElementById('macroNewsBias');
        const scenarios = document.getElementById('macroNewsScenarios');
        const stockImpacts = document.getElementById('macroNewsStockImpacts');
        const list = document.getElementById('macroNewsHeadlines');
        if (!badge || !summary || !list) {
            return;
        }

        if (!news) {
            summary.textContent = 'Makro haber verisi yok.';
            list.innerHTML = '';
            return;
        }

        if (gate) gate.classList.add('d-none');
        if (content) content.classList.remove('d-none');

        badge.className = 'badge ' + (news.stanceBadge || 'bg-secondary');
        badge.textContent = news.stanceLabel || news.stance || 'Nötr';
        const asOfLabel = news.asOfDateText ? ` (${news.asOfDateText})` : '';
        summary.textContent = (news.summary || '') + asOfLabel;

        if (upcoming) {
            if (news.hasUpcomingEvent && news.upcomingEventNote) {
                upcoming.classList.remove('d-none');
                upcoming.className = 'small mb-2 text-warning-emphasis';
                upcoming.textContent = news.upcomingEventNote;
            } else {
                upcoming.classList.add('d-none');
                upcoming.textContent = '';
            }
        }

        if (bias) {
            const sb = news.scoreBias ?? 0;
            const hb = news.hitRateBias ?? 0;
            const gb = news.expectedGainBiasPercent ?? 0;
            bias.textContent =
                `Oran bias · skor ${sb >= 0 ? '+' : ''}${sb} · isabet ${hb >= 0 ? '+' : ''}${hb} puan · tahmini % ${gb >= 0 ? '+' : ''}${gb}`;
        }

        if (scenarios) {
            const notes = Array.isArray(news.scenarioNotes) ? news.scenarioNotes : [];
            scenarios.innerHTML = notes.length
                ? `<div class="macro-scenario-box"><div class="macro-scenario-title">Senaryo (Trump / enflasyon / Erdoğan)</div><ul class="mb-0">${notes.map((n) => `<li>${escapeHtml(n)}</li>`).join('')}</ul></div>`
                : '';
        }

        if (stockImpacts) {
            const notes = Array.isArray(news.stockImpactNotes) ? news.stockImpactNotes : [];
            stockImpacts.innerHTML = notes.length
                ? `<div class="macro-impact-box"><div class="macro-scenario-title">Hisselere olası etki</div><ul class="mb-0">${notes.map((n) => `<li>${escapeHtml(n)}</li>`).join('')}</ul></div>`
                : '';
        }

        const headlines = Array.isArray(news.headlines) ? news.headlines : [];
        if (headlines.length === 0) {
            list.innerHTML = '<li class="text-muted">Başlık bulunamadı.</li>';
            return;
        }

        list.innerHTML = headlines.map((h) => {
            const title = (h.title || '').replace(/</g, '&lt;');
            const cat = h.category || '';
            const sent = h.sentimentLabel || '';
            const href = h.url ? `href="${h.url}" target="_blank" rel="noopener noreferrer"` : '';
            const tag = href
                ? `<a class="macro-news-title" ${href}>${title}</a>`
                : `<span class="macro-news-title">${title}</span>`;
            return `<li>
                <span class="badge bg-light text-dark border">${cat}</span>
                <span class="badge ${sent === 'Olumlu' ? 'bg-success' : sent === 'Olumsuz' ? 'bg-danger' : 'bg-secondary'}">${sent}</span>
                ${tag}
            </li>`;
        }).join('');
    }

    function renderDailyTradePlan(data) {
        const plan = data.dailyTradePlan;
        if (!plan) {
            return;
        }

        const modeBadge = document.getElementById('dailyPlanModeBadge');
        if (modeBadge) {
            modeBadge.textContent = plan.modeLabel || 'Plan';
        }

        const summary = document.getElementById('dailyPlanSummary');
        if (summary) {
            summary.textContent = plan.summary || '';
        }

        const stepsEl = document.getElementById('dailyPlanSteps');
        if (stepsEl && Array.isArray(plan.steps)) {
            stepsEl.innerHTML = plan.steps.map((s) => `<li>${s}</li>`).join('');
        }

        const buyTime = document.getElementById('dailyPlanBuyTime');
        if (buyTime) buyTime.textContent = plan.buyTimeText || '10:15';

        const hardExit = document.getElementById('dailyPlanHardExit');
        if (hardExit) {
            hardExit.textContent = plan.sellTimeRangeText || '—';
        }

        const tradeDate = document.getElementById('dailyPlanTradeDate');
        if (tradeDate) tradeDate.textContent = plan.tradeDateText || '—';

        const container = document.getElementById('dailyPlanBuysTable');
        if (!container) {
            return;
        }

        const rows = Array.isArray(plan.buys) ? plan.buys : [];
        if (rows.length === 0) {
            container.innerHTML = `
                <div class="alert alert-warning mb-0 border-0">
                    Bu hedef gün için katılım uygun Al adayı yok. Zorla alma.
                </div>`;
            return;
        }

        container.innerHTML = `
            <div class="table-responsive katilim-plan-table-wrap">
                <table class="table table-sm align-middle mb-0 katilim-plan-table">
                    <thead>
                        <tr>
                            <th>Hisse</th>
                            <th>Kaynak</th>
                            <th class="text-end">Fiyat</th>
                            <th class="text-center">Sinyal</th>
                            <th class="text-center">Tahmini / isabet</th>
                            <th class="text-center">Alış</th>
                            <th class="text-center">Satış</th>
                        </tr>
                    </thead>
                    <tbody>
                        ${rows.map((row) => `
                            <tr class="${row.rowTone || 'tone-al'}" title="${(row.summary || '').replace(/"/g, '&quot;')} · ${(row.expectedGainRangeText || '').replace(/"/g, '&quot;')}">
                                <td>
                                    <a class="text-decoration-none" href="/Stocks/Details/${row.symbol}">${row.symbol}</a>
                                    <div class="small text-muted">${row.name || ''}</div>
                                </td>
                                <td class="small text-secondary">${row.source || ''}</td>
                                <td class="text-end fw-bold">${formatNumber(row.close, 2)}</td>
                                <td class="text-center">
                                    <span class="badge ${row.signalBadge || 'bg-success'}">${row.signalText || 'Al'}</span>
                                </td>
                                <td class="text-center">
                                    <span class="katilim-metrics">
                                        <span class="katilim-gain" title="${row.expectedGainRangeText || ''}">${row.expectedGainText || '—'}</span>
                                        <span class="katilim-hit">isabet ${row.hitRateText || '—'}</span>
                                    </span>
                                </td>
                                <td class="text-center">
                                    <span class="katilim-time buy">${row.buyAt || '10:15'}</span>
                                </td>
                                <td class="text-center">
                                    <span class="katilim-time sell">${row.sellAt || '—'}</span>
                                </td>
                            </tr>`).join('')}
                    </tbody>
                </table>
            </div>
            <p class="small mt-2 mb-0 katilim-plan-foot">
                Tahmini % model öngörüsüdür — <strong class="sell-em">garanti değil</strong>. Satış saatinde çık.
            </p>`;
    }

    function renderOpportunityPlan(data) {
        const plan = data.dailyTradePlan;
        const container = document.getElementById('opportunityPlanTable');
        const summaryEl = document.getElementById('opportunityPlanSummary');
        if (!container) {
            return;
        }

        if (summaryEl) {
            summaryEl.textContent = (plan && plan.opportunitySummary)
                || data.opportunityNote
                || 'Fırsat modu: gevşek kurulum, daha çok aday.';
        }

        const rows = plan && Array.isArray(plan.opportunityBuys) ? plan.opportunityBuys : [];
        if (rows.length === 0) {
            container.innerHTML = `
                <div class="alert alert-light mb-0 border-0">
                    Fırsat modunda da katılım Al adayı yok.
                </div>`;
            return;
        }

        container.innerHTML = `
            <div class="table-responsive">
                <table class="table table-sm align-middle mb-0 opportunity-plan-table">
                    <thead>
                        <tr>
                            <th>Hisse</th>
                            <th>Kaynak</th>
                            <th class="text-end">Fiyat</th>
                            <th class="text-center">Sinyal</th>
                            <th class="text-center">Tahmini / isabet</th>
                            <th class="text-center">Alış</th>
                            <th class="text-center">Satış</th>
                        </tr>
                    </thead>
                    <tbody>
                        ${rows.map((row) => `
                            <tr class="${row.toneClass || (row.strong ? 'tone-strong' : 'tone-al')}" title="${(row.summary || '').replace(/"/g, '&quot;')}">
                                <td>
                                    <a class="text-decoration-none fw-bold" href="/Stocks/Details/${row.symbol}">${row.symbol}</a>
                                    <div class="small text-muted">${row.name || ''}</div>
                                </td>
                                <td class="small text-secondary">${row.source || 'Fırsat modu'}</td>
                                <td class="text-end fw-bold">${formatNumber(row.close, 2)}</td>
                                <td class="text-center">
                                    <span class="badge ${row.signalBadge || 'bg-primary'}">${row.signalText || 'Al'}</span>
                                </td>
                                <td class="text-center">
                                    <span class="katilim-metrics">
                                        <span class="katilim-gain">${row.expectedGainText || '—'}</span>
                                        <span class="katilim-hit">isabet ${row.hitRateText || '—'}</span>
                                    </span>
                                </td>
                                <td class="text-center"><span class="katilim-time buy">${row.buyAt || '10:15'}</span></td>
                                <td class="text-center"><span class="katilim-time sell">${row.sellAt || '—'}</span></td>
                            </tr>`).join('')}
                    </tbody>
                </table>
            </div>
            <p class="small mt-2 mb-0 text-muted">
                Fırsat = sıkı plandan ayrı. Yanlış Al riski daha yüksek. Satış saatinde çık. Garanti kâr yok.
            </p>`;
    }

    function renderStrongestBuys(data) {
        const plan = data.dailyTradePlan;
        const container = document.getElementById('strongestBuyTable');
        const summary = document.getElementById('strongestBuySummary');
        if (!container) return;
        if (summary) summary.textContent = (plan && plan.strongestBuySummary)
            || 'Yeterli geçmiş örnek + teknik teyit birlikte aranır. Aday yoksa boş kalır.';

        const rows = plan && Array.isArray(plan.strongestBuys) ? plan.strongestBuys : [];
        if (rows.length === 0) {
            container.innerHTML = '<div class="alert alert-light mb-0 border-0">Bu hedef gün için En Güçlü Al adayı yok. Zorla alım önerilmez.</div>';
            return;
        }

        container.innerHTML = `
            <div class="table-responsive katilim-plan-table-wrap">
                <table class="table table-sm align-middle mb-0 katilim-plan-table">
                    <thead><tr><th>Hisse</th><th>Gerekçe</th><th class="text-end">Fiyat</th><th class="text-center">Geçmiş isabet</th><th class="text-center">Alış / Satış</th></tr></thead>
                    <tbody>${rows.map((row) => `
                        <tr class="tone-strong" title="${(row.summary || '').replace(/"/g, '&quot;')}">
                            <td><a class="text-decoration-none fw-bold" href="/Stocks/Details/${escapeHtml(row.symbol)}">${escapeHtml(row.symbol)}</a><div class="small text-muted">${escapeHtml(row.name || '')}</div></td>
                            <td class="small text-secondary">${escapeHtml(row.source || 'En sıkı filtre')}</td>
                            <td class="text-end fw-bold">${formatNumber(row.close, 2)}</td>
                            <td class="text-center"><span class="badge bg-success">${escapeHtml(row.hitRateText || '—')}</span></td>
                            <td class="text-center"><span class="katilim-time buy">${escapeHtml(row.buyAt || '10:15')}</span> → <span class="katilim-time sell">${escapeHtml(row.sellAt || '—')}</span></td>
                        </tr>`).join('')}</tbody>
                </table>
            </div>
            <p class="small mt-2 mb-0 text-muted">Geçmiş isabet geleceği garanti etmez; bu liste özellikle az aday üretir.</p>`;
    }

    function renderParticipationBoard(data) {
        const container = document.getElementById('participationBoardTable');
        if (!container) {
            return;
        }

        const recentSymbols = new Set(getRecentInstantBuySymbols());
        const rows = Array.isArray(data.participationBoard)
            ? [...data.participationBoard].sort((a, b) => {
                const recA = recentSymbols.has(String(a?.symbol || '').toUpperCase()) ? 1 : 0;
                const recB = recentSymbols.has(String(b?.symbol || '').toUpperCase()) ? 1 : 0;
                if (recA !== recB) return recA - recB;
                return (getLiveQuoteDayChange(b) ?? -999) - (getLiveQuoteDayChange(a) ?? -999);
            })
            : [];
        if (rows.length === 0) {
            container.innerHTML = `
                <div class="alert alert-light mb-0">Katılım uygun hisse bulunamadı.</div>`;
            return;
        }

        const isToday = horizonMode === 'today';
        const isPremarketPlan = controlKind === 'premarket';
        const forecastTargetDate = isPremarketPlan ? localTodayIso() : (data.selectedControlDate || localTodayIso());
        const forecastOf = (row) => isPremarketPlan
            ? parseForecastBand(row.tomorrowForecastText, row.tomorrowCloseEstimateText)
            : liveAdjustedEodForecast(row);
        const showOutcome = isPastControl() || !!data.showPredictionOutcome;
        // Geçmişte başarı oranını yalnızca gerçekten "Al" denmiş girişlerde
        // hesapla. Sat, eldeki pozisyon için risk/çıkış uyarısıdır; kısa satış
        // işlemi varsayılmaz ve Al portföy başarısını yapay olarak bozmaz.
        const longEntries = rows.filter((row) => {
            const text = (row.sameDayText || '').toLocaleLowerCase('tr-TR');
            return text.includes('al') && !text.includes('al değil') && !text.includes('al degil');
        });
        const longHits = longEntries.filter((row) => row.predictionOutcome === 'hit').length;
        const longMisses = longEntries.filter((row) => row.predictionOutcome === 'miss').length;
        const longResolved = longHits + longMisses;
        const longHitRate = longResolved ? Math.round((longHits / longResolved) * 100) : null;
        const outcomeSummary = showOutcome ? `
            <div class="prediction-audit ${longResolved && longHitRate >= 70 ? 'prediction-audit--pass' : 'prediction-audit--hold'}">
                <strong>Al giriş denetimi:</strong>
                ${longResolved
                    ? `${longHits}/${longResolved} tuttu (%${longHitRate}). Hedef en az %70; bu tarih için modelin performansı buna göre okunmalı.`
                    : 'Bu tarih için yüksek güven eşiğini geçen Al girişi yok. İşlem önermemek, zayıf tahmini Al diye göstermemekten daha güvenlidir.'}
            </div>` : '';
        const signalOf = (row) => {
            // Gün içinde ekside olup kapanışa doğru toparlanma potansiyeli taşıyanlar.
            if (selectedSignalFilter() === 'reboundradar') {
                const pct = Number(getLiveQuoteDayChange(row) || 0);
                const f = liveAdjustedEodForecast(row);
                const high = Number(f?.high || 0);
                if (pct <= -0.3 && high >= pct + 0.5) {
                    return { text: `Toparlanma adayı · ${pct.toFixed(2)}% → kapanışta ${high.toFixed(2)}%`, badge: 'bg-success' };
                }
                return { text: 'Toparlanma teyidi yok', badge: 'bg-secondary' };
            }
            if ((selectedSignalFilter() === 'surgeradar' || !selectedSignalFilter()) && row.tenPercentRadarCandidate) {
                const radarScore = Number(row.tenPercentRadarScore || 0);
                return {
                    text: `${radarScore >= 72 ? 'Güçlü' : 'Riskli'} +%3–%4 kapanış adayı · ${radarScore}/100`,
                    badge: radarScore >= 72 ? 'bg-success' : 'bg-warning text-dark'
                };
            }
            const showCandidate = selectedSignalFilter() === 'riskybuy' || selectedSignalFilter() === 'onepercent'
                || (!selectedSignalFilter() && isIntradayPlan());
            if (showCandidate && (isPremarketPlan ? isPremarketQualifiedPlus2(row) : row.riskyBuyCandidate)) {
                return {
                    text: isPremarketPlan ? 'Sonraki seans +%2 adayı' : (row.riskyBuyLabel || 'Kapanış +%2 adayı'),
                    badge: 'bg-warning text-dark'
                };
            }
            if (isToday && !isPremarketPlan) {
                return {
                    text: row.sameDayText || 'Bekle',
                    badge: row.sameDayBadge || 'bg-secondary'
                };
            }
            const text = row.tomorrowSignalText || row.planSignalText || row.sameDayText || 'Bekle';
            const badge = row.tomorrowSignalBadge || row.planSignalBadge || row.sameDayBadge || 'bg-secondary';
            return { text, badge };
        };

        const signalRank = (text) => {
            const t = (text || '').toLowerCase();
            if (t.includes('kapanış radarı') || t.includes('kapanis radari') || t.includes('tavan') || t.includes('+%10')) return 0;
            if (t.includes('kapanış +%2 adayı') || t.includes('kapanis +%2 adayi')) return 1;
            if (t.includes('kapanış +%1 adayı') || t.includes('kapanis +%1 adayi')) return 2;
            if (t.includes('güçlü al') || t.includes('guclu al')) return 3;
            if (t.includes('al') && !t.includes('al değil') && !t.includes('al degil')) return 4;
            if (t.includes('sat')) return 5;
            return 6;
        };

        const rowDecision = (row) => {
            if (isPremarketPlan) {
                const text = String(row.tomorrowSignalText || '').toLocaleLowerCase('tr-TR');
                if (text.includes('güçlü al')) return 'strongbuy';
                if (text.includes('al') && !text.includes('alma')) return 'buy';
                if (text.includes('güçlü sat')) return 'strongsell';
                if (text.includes('sat')) return 'sell';
                return 'hold';
            }
            return (row.sameDayDecision || '').toLowerCase();
        };
        const isLongSignal = (row) => {
            const decision = rowDecision(row);
            const text = (signalOf(row).text || '').toLocaleLowerCase('tr-TR');
            return decision === 'buy' || decision === 'strongbuy'
                || (text.includes('al') && !text.includes('al değil') && !text.includes('al degil'));
        };
        const isSellSignal = (row) => {
            const decision = rowDecision(row);
            const text = (signalOf(row).text || '').toLocaleLowerCase('tr-TR');
            return decision === 'sell' || decision === 'strongsell'
                || text.includes('sat');
        };
        const selectedSignalFilter = () => {
            const select = document.getElementById('recommendationFilterSelect');
            return (select?.value || config.recommendationFilter || '').toLowerCase();
        };
        const isPremarketQualifiedPlus2 = (row) => isPremarketPlan
            && row.nextSessionPlus2Candidate === true
            && Number(row.nextSessionPlus2Confidence || 0) >= 60
            && Number(row.nextSessionPlus2HitRatePercent || 0) >= 66
            && Number(row.nextSessionPlus2SampleCount || 0) >= 16
            && forecastOf(row).high != null
            && forecastOf(row).high >= 2;
        const matchesSelectedSignal = (row) => {
            const filter = selectedSignalFilter();
            const decision = rowDecision(row);
            if (!filter) return row.tenPercentRadarCandidate === true || isLongSignal(row) || isSellSignal(row)
                || (isIntradayPlan()
                    && row.riskyBuyCandidate === true
                    && (row.riskyBuyLabel || '').includes('+%2'));
            if (filter === 'riskybuy') return isPremarketPlan
                ? isPremarketQualifiedPlus2(row)
                : row.riskyBuyCandidate === true && (row.riskyBuyLabel || '').includes('+%2');
            if (filter === 'onepercent') return row.riskyBuyCandidate === true && (row.riskyBuyLabel || '').includes('+%1');
            if (filter === 'surgeradar') return row.tenPercentRadarCandidate === true;
            if (filter === 'reboundradar') {
                const pct = Number(getLiveQuoteDayChange(row) || 0);
                const high = Number(liveAdjustedEodForecast(row)?.high || 0);
                return pct <= -0.3 && high >= pct + 0.5;
            }
            if (filter === 'hold') return decision === 'hold' || (!isLongSignal(row) && !isSellSignal(row));
            return decision === filter;
        };
        const isPlus2Candidate = (row) => isPremarketPlan
            ? isPremarketQualifiedPlus2(row)
            : row.riskyBuyCandidate === true && (row.riskyBuyLabel || '').includes('+%2');
        const candidateSnapshotKey = `analyzer-plus2-candidates:${data.selectedControlDate || 'today'}:${controlKind}`;
        const activePlus2Candidates = rows.filter(isPlus2Candidate);
        let planChanges = [];
        try {
            const saved = JSON.parse(localStorage.getItem(candidateSnapshotKey) || '{}');
            const priorActive = Array.isArray(saved) ? saved : (saved.active || []);
            const priorChanges = Array.isArray(saved) ? [] : (saved.changes || []);
            const activeSymbols = new Set(activePlus2Candidates.map((row) => row.symbol));
            const nowText = new Date().toLocaleTimeString('tr-TR', { hour: '2-digit', minute: '2-digit' });
            const newlyChanged = priorActive
                .filter((item) => !activeSymbols.has(item.symbol))
                .map((item) => ({
                    ...item,
                    changedAt: nowText,
                    currentPrice: rows.find((row) => row.symbol === item.symbol)?.close ?? null
                }));
            const nextActive = activePlus2Candidates.map((row) => {
                const earlier = priorActive.find((item) => item.symbol === row.symbol);
                return {
                    symbol: row.symbol,
                    name: row.name,
                    plannedAt: earlier?.plannedAt || nowText
                };
            });
            planChanges = [...priorChanges, ...newlyChanged]
                .filter((item, index, list) => !activeSymbols.has(item.symbol) &&
                    list.findIndex((other) => other.symbol === item.symbol) === index)
                .slice(-10);
            localStorage.setItem(candidateSnapshotKey, JSON.stringify({ active: nextActive, changes: planChanges }));
        } catch { /* tarayıcı depolaması kapalıysa yalnız canlı adaylar gösterilir */ }
        // Varsayılan karar ekranında yalnız eylem satırları vardır: Al/Güçlü Al/Sat/Güçlü Sat.
        // Bekle, kullanıcı filtrede özellikle seçtiğinde açılır.
        const planNow = new Date();
        const planMinute = planNow.getHours() * 60 + planNow.getMinutes();
        const planCutoffs = { premarket: 0, plan10: 10 * 60, plan11: 11 * 60, plan12: 12 * 60, plan13: 13 * 60, plan15: 15 * 60, plan17: 17 * 60, plan18: 18 * 60 };
        const timedPlanWaiting = isIntradayPlan() && planMinute < planCutoffs[controlKind];
        // Varsayılan görünümde yalnız birkaç Al/Sat satırına kilitlenme.
        // Katılım listesinin ilk 10'u görünsün; seçilen filtre varsa o filtre uygulansın.
        const displayRows = showOutcome ? rows : (timedPlanWaiting ? [] : (selectedSignalFilter() ? rows.filter(matchesSelectedSignal) : rows));
        const tacticalCount = displayRows.filter((row) => (signalOf(row).text || '').toLocaleLowerCase('tr-TR').includes('teyit')).length;
        const isLivePlus2Candidate = (row) => {
            const forecast = forecastOf(row);
            if (isPremarketPlan) {
                return isPremarketQualifiedPlus2(row);
            }
            return isToday && forecast.low != null && forecast.low >= 2 &&
                (row.riskyBuyCandidate === true || isLongSignal(row));
        };
        const hasEntryCondition = (row) => String(row.todayBuyAt || '')
            .toLocaleLowerCase('tr-TR').includes('giriş koşulu uygun');
        const riskyCount = displayRows.filter(isLivePlus2Candidate).length;
        const buyCount = displayRows.filter(isLongSignal).length;
        const sellCount = displayRows.filter(isSellSignal).length;
        const decisionSummary = showOutcome ? '' : (timedPlanWaiting
            ? `<div class="decision-empty"><strong>${intradayPlanMeta[controlKind].time}'İ BEKLE</strong><span>${intradayPlanMeta[controlKind].title}, plan saatine kadar açılmaz. ${intradayPlanMeta[controlKind].note}</span></div>`
            : displayRows.length === 0
            ? (selectedSignalFilter() === 'riskybuy' && planChanges.length
                ? `<div class="decision-empty"><strong>PLAN DURUMU DEĞİŞTİ</strong><span>${planChanges.map((item) => `<b>${escapeHtml(item.symbol)}</b> (${escapeHtml(item.plannedAt || 'önceki plan')} → ${escapeHtml(item.changedAt || 'son kontrol')}): canlı kapanış senaryosu +%2 eşiğinin altına indi.`).join(' · ')} Bu yalnız yeni giriş planının geçersiz kaldığını belirtir; açık pozisyon için otomatik sat emri değildir.</span></div>`
                : `<div class="decision-empty"><strong>${selectedSignalFilter() === 'hold' ? 'BEKLE SATIRI YOK' : (selectedSignalFilter() === 'riskybuy' ? 'KAPANIŞ +%2 ADAYI YOK' : (selectedSignalFilter() === 'surgeradar' ? '+%3–%4 KAPANIŞ RADAR ADAYI YOK' : (isToday ? 'BUGÜN İŞLEM YOK' : 'YARIN İÇİN İŞLEM YOK')))}</strong><span>${selectedSignalFilter() === 'hold' ? 'Bu görünümde Bekle durumundaki katılım hissesi yok.' : (selectedSignalFilter() === 'riskybuy' ? 'Canlı tahmin aralığı +%2 eşiğine ulaşan aday yok.' : (selectedSignalFilter() === 'surgeradar' ? 'Fiyat ivmesi, hacim temposu ve trend şu anda esnek radar eşiğini birlikte geçmedi.' : 'Bu anda Al veya Sat üreten bir kurulum bulunmadı; zayıf tahmin eklenmez.'))}</span></div>`)
            : `<div class="decision-ready"><strong>${riskyCount ? `${riskyCount} Kapanış +%2 adayı / teyit` : `${buyCount ? `${buyCount} Al / teyit` : ''}${buyCount && sellCount ? ' · ' : ''}${sellCount ? `${sellCount} Sat / risk` : ''}`}${tacticalCount ? ` · ${tacticalCount} teyit bekliyor` : ''}</strong><span>${riskyCount ? 'Aday, gün içi yön, açılış ivmesi, hacim temposu, RSI/MACD ve trendden üretilir. +%2 veya %10 kesin tahmin değildir; satırdaki teyit saati gelmeden işlem yapılmaz.' : (tacticalCount ? 'Teyit Bekle, henüz Al emri değildir; saati gelince fiyat/hacim olumlu kalırsa değerlendirilir.' : 'Alış veya çıkış öncesi aracı kurum fiyatıyla tekrar teyit et.')}</span></div>`);

        const orderedRows = [...displayRows].sort((a, b) => {
            if (showOutcome) {
                const oa = a.predictionOutcome === 'hit' ? 0 : a.predictionOutcome === 'miss' ? 1 : 2;
                const ob = b.predictionOutcome === 'hit' ? 0 : b.predictionOutcome === 'miss' ? 1 : 2;
                if (oa !== ob) return oa - ob;
            }
            if (isToday) {
                const forecastA = forecastOf(a);
                const forecastB = forecastOf(b);
                const category = (row) => isLivePlus2Candidate(row)
                    ? 0
                    : hasEntryCondition(row)
                        ? 1
                        : isSellSignal(row)
                            ? 2
                            : 3;
                const categoryA = category(a);
                const categoryB = category(b);
                if (categoryA !== categoryB) return categoryA - categoryB;
                if (categoryA === 0 && (forecastA.low ?? -999) !== (forecastB.low ?? -999)) {
                    return (forecastB.low ?? -999) - (forecastA.low ?? -999);
                }
            }
            const ra = signalRank(signalOf(a).text);
            const rb = signalRank(signalOf(b).text);
            if (ra !== rb) return ra - rb;
            return (b.sessionDayChangePercent ?? -999) - (a.sessionDayChangePercent ?? -999);
        });
        const visibleRows = showAllDecisionRows ? orderedRows : orderedRows.slice(0, 10);
        const moreRowsButton = orderedRows.length > 10
            ? `<div class="text-center mt-3"><button type="button" class="btn btn-sm btn-outline-primary" id="showMoreDecisionRows">${showAllDecisionRows ? 'İlk 10 hisseyi göster' : `Diğer ${orderedRows.length - 10} hisseyi gör`}</button></div>`
            : '';

        container.innerHTML = `
            ${decisionSummary}
            ${outcomeSummary}
            ${displayRows.length === 0 && !showOutcome ? '' : `<div class="table-responsive">
                <table class="table table-sm align-middle mb-0 katilim-board-table">
                    <thead>
                        <tr>
                            <th>Hisse</th>
                            <th class="text-end">${controlKind === 'premarket' ? `${escapeHtml(formatDate(data.marketDataDate))} kapanışı` : 'Önceki kapanış'}</th>
                            <th class="text-end">${controlKind === 'premarket' ? 'Açılış öncesi fiyat' : 'Anlık fiyat · saat'}</th>
                            <th class="text-end day-pct-col">${dayPctHeaderHtml()}</th>
                            <th class="text-center">${isToday ? `${escapeHtml(formatDate(forecastTargetDate))} ne yapmalıyım?` : 'Yarın karar'}</th>
                            ${isToday ? '<th class="text-center">İşlem planı</th>' : '<th class="text-center">Alış</th><th class="text-center">Satış</th>'}
                            ${isToday ? '<th class="text-center">Elimdeyse ne yapayım?<div class="small fw-normal text-muted">Yalnız mevcut pozisyon için</div></th>' : ''}
                            <th class="text-center">${showOutcome ? 'Sonuç' : (isToday ? `${escapeHtml(formatDate(forecastTargetDate))} tahmini kapanış` : 'Yarın kapanış')}</th>
                            <th class="text-center">Neden</th>
                        </tr>
                    </thead>
                    <tbody>
                        ${visibleRows.map((row) => {
                            const sig = signalOf(row);
                            const isStrong = (sig.text || '').includes('Güçlü Al');
                            let tone = row.toneClass || 'tone-neutral';
                            if (isToday && (row.profitChainSuggestSell || (row.actionText || '').includes('SAT ŞİMDİ'))) {
                                tone = 'tone-down';
                            } else if (isToday && (row.actionText || '').includes('SAT YAKIN')) {
                                tone = 'tone-near';
                            } else if (isStrong) {
                                tone = 'tone-strong';
                            } else if ((sig.text || '') === 'Al') {
                                tone = tone === 'tone-opportunity' ? tone : 'tone-al';
                            } else {
                                // Gün yüzdesi pozitif olsa bile Bekle satırı Al rengine boyanmaz.
                                tone = 'tone-neutral';
                            }

                            const badgeClass = isStrong
                                ? 'bg-success'
                                : (sig.badge || 'bg-secondary');

                            const inPlan = !!(row.inDailyPlan || row.inOpportunityPlan);
                            const buyAt = inPlan ? (row.planBuyAt || '10:15') : '—';
                            const sellAt = inPlan ? (row.planSellAt || '—') : '—';
                            const liveForecast = isToday ? forecastOf(row) : null;
                            const forecastText = isToday ? (liveForecast?.text || row.eodForecastText) : row.tomorrowForecastText;
                            const forecastClose = isToday ? (liveForecast?.closeText || row.eodCloseEstimateText) : row.tomorrowCloseEstimateText;
                            const forecastNote = isToday && !isPremarketPlan ? row.eodForecastNote : row.tomorrowForecastNote;
                            const forecastTone = isToday && !isPremarketPlan ? row.eodForecastTone
                                : ((row.tomorrowForecastText || '').includes('↑') ? 'up' : (row.tomorrowForecastText || '').includes('↓') ? 'down' : 'neutral');
                            const currentPrice = Number(row.close || 0);
                            const referenceClose = Number(row.previousClose || row.open || 0);
                            const currentDayPct = Number(getLiveQuoteDayChange(row) || 0);
                            const candidateForExit = row.riskyBuyCandidate === true || isLivePlus2Candidate(row) || isLongSignal(row);
                            const forecastLow = liveForecast?.low != null && Number.isFinite(Number(liveForecast.low))
                                ? Number(liveForecast.low)
                                : currentDayPct + 0.6;
                            const forecastHigh = liveForecast?.high != null && Number.isFinite(Number(liveForecast.high))
                                ? Number(liveForecast.high)
                                : currentDayPct + 1.2;
                            const targetLowPct = Math.max(currentDayPct + 0.35, forecastLow);
                            const targetHighPct = Math.max(targetLowPct + 0.35, forecastHigh);
                            const targetLowPrice = referenceClose > 0 ? referenceClose * (1 + targetLowPct / 100) : 0;
                            const targetHighPrice = referenceClose > 0 ? referenceClose * (1 + targetHighPct / 100) : 0;
                            const protectionPrice = currentPrice > 0 ? currentPrice * 0.992 : 0;
                            const targetReached = candidateForExit && currentPrice > 0 && targetLowPrice > 0 && currentPrice >= targetLowPrice;
                            const exitPlan = !isToday ? '' : isSellSignal(row)
                                ? '<span class="badge bg-danger">ELİNDEYSE: ŞİMDİ SAT / ÇIKIŞI DEĞERLENDİR</span>'
                                : candidateForExit && targetLowPrice > 0
                                    ? `<span class="katilim-metrics">
                                           <span class="katilim-eod ${targetReached ? 'katilim-eod--down' : 'katilim-eod--up'}">${targetReached ? 'HEDEFE GELDİ: KÂR AL / SAT' : 'ELİNDEYSE ŞİMDİ TUT'}</span>
                                           <span class="katilim-hit">₺${formatNumber(targetLowPrice, 2)}–₺${formatNumber(targetHighPrice, 2)} olursa KÂR AL / SAT</span>
                                           <span class="katilim-hit text-danger">₺${formatNumber(protectionPrice, 2)} altına düşerse ÇIKIŞI DEĞERLENDİR</span>
                                       </span>`
                                    : '<span class="text-muted">ELİNDE DEĞİLSE İŞLEM YOK</span>';
                            const metrics = showOutcome
                                ? outcomeBadgeHtml(row.predictionOutcome, row.predictionOutcomeText)
                                : (forecastText
                                    ? `<span class="katilim-metrics">
                                           <span class="katilim-eod katilim-eod--${escapeHtml(forecastTone || 'neutral')}" title="${escapeHtml(forecastNote || '')}">${escapeHtml(forecastText)}</span>
                                           <span class="katilim-hit">${escapeHtml(forecastClose || '—')}${isToday ? '' : ` · güven ~%${escapeHtml(String(row.tomorrowConfidence || 0))}`}</span>
                                       </span>`
                                    : '<span class="text-muted">—</span>');

                            const peakItem = {
                                peakHint: row.peakHint || row.profitChainLabel,
                                profitChainSuggestSell: isToday && row.profitChainSuggestSell,
                                profitChainZone: row.profitChainZone,
                                actionText: isToday ? (row.actionText || sig.text) : sig.text,
                                signalKey: (sig.text || '').includes('Güçlü Al') ? 'StrongBuy'
                                    : (sig.text || '') === 'Al' ? 'Buy'
                                    : (sig.text || '').includes('Sat') ? 'Sell' : 'Hold',
                                signal: sig.text
                            };
                            const clearDecision = isStrong
                                ? '<span class="badge bg-success">GÜÇLÜ AL · TEYİTLE</span>'
                                : (sig.text || '') === 'Al'
                                    ? '<span class="badge bg-primary">AL · TEYİTLE</span>'
                                    : isSellSignal(row)
                                        ? '<span class="badge bg-danger">ELİNDEYSE SAT</span>'
                                        : (row.riskyBuyCandidate === true || isLivePlus2Candidate(row))
                                            ? `<span class="badge bg-warning text-dark">AL ADAYI · ${escapeHtml(row.todayBuyAt || 'TEYİT BEKLE')}</span>`
                                            : '<span class="badge bg-secondary">İŞLEM YOK</span>';

                            const tomorrowSignal = (row.tomorrowSignalText || '').toLowerCase();
                            const tomorrowSell = tomorrowSignal.includes('sat');
                            const tomorrowBuy = tomorrowSignal.includes('al') && !tomorrowSignal.includes('değil') && !tomorrowSignal.includes('degil');
                            const timeCols = isPremarketPlan ? `
                                <td class="text-center katilim-timing-cell">
                                    ${isLongSignal(row)
                                        ? `<span class="katilim-time buy">${escapeHtml(row.tomorrowBuyAt || '10:20 teyit')}</span> <span class="text-muted">→</span> <span class="katilim-time sell">${escapeHtml(row.tomorrowSellAt || '17:15 yeniden değerlendir')}</span>`
                                        : `<span class="text-muted">Açılış teyidi olmadan alma</span>`}
                                    <div class="small text-muted mt-1">${escapeHtml(row.tomorrowForecastNote || 'Önceki gün yükselişi tek başına Al nedeni değildir.')}</div>
                                </td>` : isToday ? `
                                <td class="text-center katilim-timing-cell">
                                    ${(row.todayTimingConfirmed || row.riskyBuyCandidate || isLivePlus2Candidate(row))
                                        ? `<span class="katilim-time buy">${escapeHtml((row.riskyBuyCandidate || isLivePlus2Candidate(row)) ? `AL adayı · ${row.todayBuyAt || 'teyit bekle'}` : (row.todayBuyAt || '—'))}</span>${row.todaySellAt && row.todaySellAt !== '—' ? ` <span class="text-muted">→</span> <span class="katilim-time sell">${escapeHtml(row.todaySellAt)}</span>` : ''}`
                                        : `<span class="text-muted">${escapeHtml(row.todayBuyAt || 'İşlem yok')}</span>`}
                                    <div class="small text-muted mt-1">${escapeHtml(row.todayTimingNote || '')}</div>
                                </td>` : `
                                <td class="text-center">${tomorrowSell ? '<span class="katilim-time sell">Alma</span>' : tomorrowBuy ? `<span class="katilim-time buy">${escapeHtml(row.tomorrowBuyAt || '10:20 teyit')}</span>` : '<span class="text-muted">—</span>'}</td>
                                <td class="text-center">${tomorrowBuy ? `<span class="katilim-time sell">${escapeHtml(row.tomorrowSellAt || '17:15 sat')}</span>` : '<span class="text-muted">—</span>'}</td>`;

                            const rowOutcome = showOutcome ? outcomeRowClass(row.predictionOutcome) : '';

                            return `
                            <tr class="${tone} ${rowOutcome}">
                                <td>
                                    <a class="fw-bold text-decoration-none text-reset" href="/Stocks/Details/${row.symbol}">${row.symbol}</a>
                                    <div class="small opacity-75">${row.name || ''}</div>
                                </td>
                                <td class="text-end text-nowrap">${formatNumber(controlKind === 'premarket' ? row.close : (row.previousClose || row.open), 2)}</td>
                                <td class="text-end fw-semibold text-nowrap">${controlKind === 'premarket'
                                    ? '<span class="text-muted">Henüz yok</span>'
                                    : (row.liveQuoteAt
                                        ? `${formatNumber(row.close, 2)} <span class="small text-primary ms-1">${escapeHtml(formatQuoteTime(row.liveQuoteAt))}</span><div class="small text-muted">${escapeHtml(row.liveQuoteSource || 'veri sağlayıcı')}</div>`
                                        : '<span class="small text-muted">Canlı fiyat bekleniyor…</span>')}</td>
                                <td class="text-end day-pct-col">${row.liveQuoteAt
                                    ? `${dayPctPill(getLiveQuoteDayChange(row), 'lg')}${intradayVolatilityNote(row)}`
                                    : '<span class="small text-muted">—</span>'}</td>
                                <td class="text-center">${clearDecision}</td>
                                ${timeCols}
                                ${isToday ? `<td class="text-center">${exitPlan}</td>` : ''}
                                <td class="text-center">${metrics}</td>
                                <td class="text-center col-why">
                                    <button type="button" class="why-eye-btn" aria-label="Neden?">
                                        <svg class="why-eye-icon" viewBox="0 0 24 24" width="18" height="18" aria-hidden="true">
                                            <path fill="currentColor" d="M12 5c-5 0-9.3 3.1-11 7 1.7 3.9 6 7 11 7s9.3-3.1 11-7c-1.7-3.9-6-7-11-7zm0 12a5 5 0 1 1 0-10 5 5 0 0 1 0 10zm0-2.5a2.5 2.5 0 1 0 0-5 2.5 2.5 0 0 0 0 5z"/>
                                        </svg>
                                        <span class="why-popup" role="tooltip">
                                            <span class="why-popup-title">${escapeHtml(row.symbol)} — neden?</span>
                                            ${buildWhyPopup(row)}
                                        </span>
                                    </button>
                                </td>
                            </tr>`;
                        }).join('')}
                    </tbody>
                </table>
            </div>${moreRowsButton}`}
            <p class="small text-muted mt-2 mb-0">Al yalnız geçmiş kanıt eşiğini geçen kurulumlarda görünür. Geçmiş sonuçlar gelecek getiri garantisi değildir.</p>`;
        wireWhyPopups(container);
        const moreButton = document.getElementById('showMoreDecisionRows');
        if (moreButton) {
            moreButton.addEventListener('click', () => {
                showAllDecisionRows = !showAllDecisionRows;
                renderParticipationBoard(data);
            });
        }

        saveRecentInstantBuySymbols(rows.slice(0, 10).map((x) => x.symbol).filter(Boolean));
    }

    function applyDashboardData(data) {
        if (analyzedAtEl) {
            analyzedAtEl.textContent = formatDateTime(data.analyzedAt);
        }

        if (marketDataDateEl) {
            marketDataDateEl.textContent = formatDate(data.marketDataDate);
        }

        const sameDayColHeader = document.getElementById('sameDayColHeader');
        if (sameDayColHeader) {
            sameDayColHeader.textContent = data.showTodaySignalColumn
                ? (data.sameDayColumnLabel || 'Bugün')
                : 'Bugün';
        }

        const tomorrowColHeader = document.getElementById('tomorrowColHeader');
        if (tomorrowColHeader) {
            const tradeDate = data.dailyTradePlan && data.dailyTradePlan.tradeDateText
                ? String(data.dailyTradePlan.tradeDateText).split(' ')[0]
                : '';
            tomorrowColHeader.textContent = tradeDate ? `Yarın ${tradeDate}` : 'Yarın';
        }

        const shortHorizonColHeader = document.getElementById('shortHorizonColHeader');
        if (shortHorizonColHeader) {
            shortHorizonColHeader.textContent = data.shortHorizonColumnLabel || '2g';
        }

        if (errorBanner) {
            if (data.hasError) {
                showSoftDataWarning(data.errorMessage || 'Panel verisi yüklenemedi.');
            } else {
                hideDataWarning();
            }
        }

        lastDashboardData = data;
        saveLastGoodDashboard(data);
        if (typeof data.isSessionOpen === 'boolean') {
            config.isSessionOpen = data.isSessionOpen;
        }

        applyHorizonMode(data);

        updateStats(data);
        try { updateCharts(data); } catch { /* charts optional */ }
        renderCalibrationSummary(data);
        // Makro haber: ilk etapta çizme — kullanıcı "Haberleri yükle" ile
        renderDailyTradePlan(data);
        renderStrongestBuys(data);
        renderOpportunityPlan(data);
        renderHistoricalSummary(data);
        renderParticipationBoard(data);
        renderTodayPlan(data);
        void refreshVisibleParticipationQuotes();
        void refreshAllInstantQuotes();
        // Tüm hisseler: ilk etapta çizme — kullanıcı tıklayınca
        if (data.allStocksLoaded) {
            const gate = document.getElementById('allStocksLazyGate');
            const wrap = document.getElementById('allStocksTableWrap');
            if (gate) gate.classList.add('d-none');
            if (wrap) wrap.classList.remove('d-none');
            renderTable(data.stocks, data.showTodaySignalColumn ?? data.isSessionOpen);
            void refreshLoadedAllStocksQuotes();
        }
        renderTodaySignalChanges(data.todaySignalChanges);
        hasLoadedOnce = true;
        setLoading(false);

        // Bugün Al sayısı (sadece Al/Güçlü Al — Sat hariç)
        const buyEl = document.getElementById('statBuyCount');
        if (buyEl) {
            if (horizonMode === 'today') {
                const n = (data.sameDayBuyCandidates || []).filter((r) =>
                    r.sameDayRecommendation === 'StrongBuy' || r.sameDayRecommendation === 'Buy').length;
                buyEl.textContent = String(n);
            }
        }

        if (data.hasError) {
            setStatus('Veri hatası', 'danger');
        } else if (!liveEnabled) {
            setStatus('Veriler yüklendi', 'success');
        } else if (data.fromCache) {
            setStatus('Önbellekten gösteriliyor', 'secondary');
        } else {
            setStatus('Canlı takip açık', 'success');
        }
    }

    async function refreshDashboard(forceVisible) {
        if (isRefreshing) {
            return;
        }

        if (document.hidden && !forceVisible && hasLoadedOnce) {
            return;
        }

        isRefreshing = true;
        let initialLoadingDelayTimer = null;
        if (!hasLoadedOnce) {
            setStatus('Yükleniyor...', 'warning');
            initialLoadingDelayTimer = setTimeout(() => {
                if (!hasLoadedOnce && isRefreshing) {
                    setLoading(true);
                }
            }, initialLoadingDelayMs);
        } else {
            setStatus('Güncelleniyor...', 'warning');
        }

        let slowHintTimer = null;
        try {
            if (!hasLoadedOnce && loadingBanner) {
                slowHintTimer = setTimeout(() => {
                    const span = loadingBanner.querySelector('span');
                    if (span) span.textContent = 'Arka planda hazırlanıyor… (bekleyin)';
                }, 2500);
            }

            const controller = new AbortController();
            const abortTimer = setTimeout(() => controller.abort(), initialFetchTimeoutMs);
            // Geçmiş gün denetiminde yakalama oranı için yalnız katılım değil,
            // tüm takip listesi gerekir; bu nedenle otomatik olarak tam listeyi yükle.
            const response = await fetch(buildApiUrl(isPastControl(), !!forceVisible), {
                headers: { Accept: 'application/json' },
                signal: controller.signal
            });
            clearTimeout(abortTimer);

            if (!response.ok) {
                throw new Error(`HTTP ${response.status}`);
            }

            const data = await response.json();

            if (data.isPending) {
                pendingPollAttempts += 1;
                setStatus('Hazırlanıyor…', 'warning');
                if (loadingBanner) {
                    const span = loadingBanner.querySelector('span');
                    if (span) {
                        span.textContent = `Veriler hazırlanıyor… (${pendingPollAttempts})`;
                    }
                }
                isRefreshing = false;
                if (pendingPollTimer) clearTimeout(pendingPollTimer);
                if (pendingPollAttempts <= pendingPollMaxAttempts) {
                    pendingPollTimer = setTimeout(() => refreshDashboard(true), 1000);
                } else {
                    setLoading(false);
                    setStatus('Zaman aşımı', 'danger');
                    if (errorBanner) {
                        showSoftDataWarning('Veri hazırlanamadı. Son başarılı tablo varsa gösteriliyor.');
                    }
                    pendingPollAttempts = 0;
                }
                return;
            }

            pendingPollAttempts = 0;
            if (data.hasError) {
                const fallback = (lastDashboardData && !lastDashboardData.hasError)
                    ? lastDashboardData
                    : getLastGoodDashboardSnapshot();

                if (fallback) {
                    setStatus('Son başarılı veri gösteriliyor', 'warning');
                    applyDashboardData(fallback);
                    showSoftDataWarning(data.errorMessage || 'Panel verisi alınamadı. Son başarılı tablo gösteriliyor.');
                    resetCountdown();
                    return;
                }
            }
            try {
                applyDashboardData(data);
            } catch (renderError) {
                console.error('Dashboard render hatası:', renderError);
                setLoading(false);
                setStatus('Arayüz hatası', 'danger');
                if (errorBanner) {
                    errorBanner.textContent = 'Veri geldi ama ekran çizilemedi. Ctrl+F5 deneyin.';
                    errorBanner.classList.remove('d-none');
                }
            }
            resetCountdown();
        } catch (error) {
            console.error('Dashboard yükleme hatası:', error);
            setLoading(false);
            if (lastDashboardData && !lastDashboardData.hasError) {
                showSoftDataWarning('Panel verisi alınamadı. Son başarılı tablo ekranda tutuluyor.');
                setStatus('Son başarılı veri gösteriliyor', 'warning');
                resetCountdown();
                return;
            }
            const msg = error && error.name === 'AbortError'
                ? 'İstek 55sn’de bitmedi. Yenile’ye basın.'
                : 'Panel verisi yüklenemedi. Yenile’ye basın.';
            setStatus('Yükleme hatası', 'danger');
            if (errorBanner) {
                errorBanner.textContent = msg;
                errorBanner.classList.remove('d-none');
            }
        } finally {
            if (slowHintTimer) clearTimeout(slowHintTimer);
            if (initialLoadingDelayTimer) clearTimeout(initialLoadingDelayTimer);
            isRefreshing = false;
            if (hasLoadedOnce) {
                setLoading(false);
            } else {
                setLoading(false);
            }
        }
    }

    function scheduleRefreshLoop() {
        if (!liveEnabled) {
            return;
        }

        if (refreshTimer) {
            clearInterval(refreshTimer);
        }

        if (countdownTimer) {
            clearInterval(countdownTimer);
        }

        if (participationQuotePollTimer) {
            clearInterval(participationQuotePollTimer);
        }

        resetCountdown();

        countdownTimer = setInterval(() => {
            if (document.hidden) {
                updateCountdownLabel();
                return;
            }

            if (secondsUntilRefresh > 0) {
                secondsUntilRefresh -= 1;
            }

            updateCountdownLabel();
        }, 1000);

        refreshTimer = setInterval(() => {
            if (!document.hidden) {
                refreshDashboard(false);
            }
        }, intervalSeconds * 1000);

        participationQuotePollTimer = setInterval(() => {
            if (!document.hidden) {
                void refreshVisibleParticipationQuotes();
                void refreshLoadedAllStocksQuotes();
            }
        }, 12000);
    }

    const loadMacroNewsBtn = document.getElementById('loadMacroNewsBtn');
    if (loadMacroNewsBtn) {
        loadMacroNewsBtn.addEventListener('click', () => loadMacroNews(false));
    }

    const macroNewsRefreshBtn = document.getElementById('macroNewsRefreshBtn');
    if (macroNewsRefreshBtn) {
        macroNewsRefreshBtn.addEventListener('click', () => loadMacroNews(true));
    }

    const macroNewsModal = document.getElementById('macroNewsModal');
    if (macroNewsModal) {
        macroNewsModal.addEventListener('shown.bs.modal', () => {
            if (!macroNewsLoadedOnce) {
                loadMacroNews(false);
            }
        });
        macroNewsModal.addEventListener('hidden.bs.modal', () => {
            const status = document.getElementById('loadMacroNewsStatus');
            if (status) {
                status.classList.add('d-none');
            }
        });
    }

    const instantBuyRefreshBtn = document.getElementById('instantBuyRefreshBtn');
    if (instantBuyRefreshBtn) {
        // Kullanıcı tıklaması gerçek bir analiz talebidir; otomatik yenilemeden
        // farklı olarak önbelleği atlar. Buton işlem bitene kadar kilitlenir.
        instantBuyRefreshBtn.addEventListener('click', () => refreshInstantBuy(true));
    }

    const loadAllStocksBtn = document.getElementById('loadAllStocksBtn');
    if (loadAllStocksBtn) {
        loadAllStocksBtn.addEventListener('click', async () => {
            const status = document.getElementById('loadAllStocksStatus');
            loadAllStocksBtn.disabled = true;
            if (status) {
                status.classList.remove('d-none');
                status.textContent = 'Yükleniyor…';
            }
            try {
                const controller = new AbortController();
                const t = setTimeout(() => controller.abort(), 120000);
                const response = await fetch(buildApiUrl(true), {
                    headers: { Accept: 'application/json' },
                    signal: controller.signal
                });
                clearTimeout(t);
                if (!response.ok) throw new Error(`HTTP ${response.status}`);
                const data = await response.json();
                const gate = document.getElementById('allStocksLazyGate');
                const wrap = document.getElementById('allStocksTableWrap');
                if (gate) gate.classList.add('d-none');
                if (wrap) wrap.classList.remove('d-none');
                if (lastDashboardData) {
                    lastDashboardData.stocks = data.stocks;
                    lastDashboardData.allStocksLoaded = true;
                    lastDashboardData.totalCount = data.totalCount;
                    lastDashboardData.strongBuyOrBuyCount = data.strongBuyOrBuyCount;
                }
                renderTable(data.stocks, data.showTodaySignalColumn ?? data.isSessionOpen);
                void refreshLoadedAllStocksQuotes();
                if (status) status.textContent = `${data.stocks?.length || 0} hisse`;
            } catch (e) {
                console.error(e);
                if (status) status.textContent = 'Yüklenemedi — tekrar deneyin.';
                loadAllStocksBtn.disabled = false;
            }
        });
    }

    if (refreshNowBtn) {
        refreshNowBtn.addEventListener('click', () => {
            refreshDashboard(true);
        });
    }

    const recommendationFilterSelect = document.getElementById('recommendationFilterSelect');
    if (recommendationFilterSelect) {
        recommendationFilterSelect.addEventListener('change', () => {
            // Filtre düğmesini bekletme: seçim anında mevcut tabloyu değiştir,
            // ardından aynı filtreyle güncel API verisini arka planda al.
            config.recommendationFilter = recommendationFilterSelect.value || '';
            if (lastDashboardData) {
                renderParticipationBoard(lastDashboardData);
            }

            try {
                const url = new URL(window.location.href);
                if (config.recommendationFilter) {
                    url.searchParams.set('recommendationFilter', config.recommendationFilter);
                } else {
                    url.searchParams.delete('recommendationFilter');
                }
                window.history.replaceState({}, '', url);
            } catch {
                // URL güncellenemese de filtre işlevi devam eder.
            }

            refreshDashboard(false);
        });
    }

    const horizonSelect = document.getElementById('horizonModeSelect');
    if (horizonSelect) {
        try {
            const savedAsOf = localStorage.getItem('analyzer-control-asof');
            if (savedAsOf && [...horizonSelect.options].some((o) => o.value === savedAsOf)) {
                horizonSelect.value = savedAsOf;
            } else {
                const preferredKind = config.isSessionOpen ? 'today' : 'forward';
                const pref = [...horizonSelect.options].find((o) => o.getAttribute('data-kind') === preferredKind);
                if (pref) horizonSelect.value = pref.value;
            }
        } catch {
            const preferredKind = config.isSessionOpen ? 'today' : 'forward';
            const pref = [...horizonSelect.options].find((o) => o.getAttribute('data-kind') === preferredKind);
            if (pref) horizonSelect.value = pref.value;
        }

        syncHorizonFromControl();

        horizonSelect.addEventListener('change', () => {
            syncHorizonFromControl();
            try { localStorage.setItem('analyzer-control-asof', selectedAsOf); } catch { /* ignore */ }
            resetMacroNewsUi();
            refreshInstantBuy(false);
            hasLoadedOnce = false;
            const gate = document.getElementById('allStocksLazyGate');
            const wrap = document.getElementById('allStocksTableWrap');
            if (gate) gate.classList.remove('d-none');
            if (wrap) wrap.classList.add('d-none');
            const loadBtn = document.getElementById('loadAllStocksBtn');
            if (loadBtn) loadBtn.disabled = false;
            refreshDashboard(true);
        });
    } else {
        syncHorizonFromControl();
    }

    document.querySelectorAll('[data-plan-mode]').forEach((button) => {
        button.addEventListener('click', () => {
            if (!horizonSelect) return;
            const mode = button.getAttribute('data-plan-mode');
            if (!mode || ![...horizonSelect.options].some((o) => o.value === mode)) return;
            horizonSelect.value = mode;
            horizonSelect.dispatchEvent(new Event('change'));
        });
    });

    document.addEventListener('visibilitychange', () => {
        if (!document.hidden) {
            updateCountdownLabel();
        }
    });

    // Hisse satırının herhangi bir yerine tıklanınca detay grafiğini aç.
    document.addEventListener('click', (event) => {
        const row = event.target.closest('tr[data-symbol], tr');
        if (!row || event.target.closest('button,input,select,label')) return;
        const linked = row.querySelector('a[href*="/Stocks/Details/"]');
        const symbol = row.getAttribute('data-symbol') || linked?.getAttribute('href')?.split('/').pop();
        if (!symbol) return;
        event.preventDefault();
        let modal = document.getElementById('stockDetailPopup');
        if (!modal) {
            modal = document.createElement('div');
            modal.id = 'stockDetailPopup';
            modal.style.cssText = 'position:fixed;inset:0;z-index:9999;display:flex;align-items:center;justify-content:center;background:rgba(15,23,42,.65);padding:24px';
            modal.innerHTML = `<div class="stock-detail-popup-backdrop"><div class="stock-detail-popup-card"><div class="stock-detail-popup-head"><strong id="stockDetailPopupTitle"></strong><div><button class="chart-range" data-range="60">1 saat</button><button class="chart-range" data-range="300">5 saat</button><button class="chart-range" data-range="D">1 gün</button><button class="chart-range" data-range="W">1 hafta</button><button class="chart-channel" id="stockDetailChannel">Kanal</button><button type="button" id="stockDetailPopupClose">×</button></div></div><iframe id="stockDetailPopupFrame" title="Hisse detay grafiği"></iframe></div></div>`;
            document.body.appendChild(modal);
            const card = modal.querySelector('.stock-detail-popup-card'); card.style.cssText = 'width:min(1200px,96vw);height:min(820px,92vh);background:#fff;border-radius:14px;overflow:hidden;box-shadow:0 20px 60px rgba(0,0,0,.35)';
            const head = modal.querySelector('.stock-detail-popup-head'); head.style.cssText = 'height:48px;display:flex;align-items:center;justify-content:space-between;padding:0 16px;background:#0d6efd;color:#fff';
            const close = modal.querySelector('#stockDetailPopupClose'); close.style.cssText = 'border:0;background:transparent;color:#fff;font-size:28px;line-height:1;cursor:pointer';
            const frame = modal.querySelector('#stockDetailPopupFrame'); frame.style.cssText = 'width:100%;height:calc(100% - 48px);border:0';
            modal.querySelectorAll('.chart-range,.chart-channel').forEach(btn => { btn.style.cssText = 'border:1px solid rgba(255,255,255,.7);background:transparent;color:#fff;border-radius:4px;padding:4px 7px;margin-right:4px;cursor:pointer;font-size:12px'; });
            modal.querySelectorAll('.chart-range').forEach(btn => btn.addEventListener('click', () => { modal.dataset.range = btn.dataset.range; frame.src = `/Stocks/Details/${encodeURIComponent(modal.dataset.symbol)}`; }));
            modal.querySelector('#stockDetailChannel').addEventListener('click', () => { frame.src = `/Stocks/Details/${encodeURIComponent(modal.dataset.symbol)}`; });
            modal.querySelector('#stockDetailPopupClose').addEventListener('click', () => modal.remove());
        }
        modal.querySelector('#stockDetailPopupTitle').textContent = `${symbol} · detay grafik`;
        modal.dataset.symbol = symbol;
        modal.dataset.range = 'D';
        modal.querySelector('#stockDetailPopupFrame').src = `/Stocks/Details/${encodeURIComponent(symbol)}`;
    });

    // Kritik: sayfa acilir acilmaz veriyi cek (interval bekleme!)
    applyHorizonMode(null);
    if (deferLoad || liveEnabled) {
        const snapshot = getLastGoodDashboardSnapshot();
        if (snapshot) {
            try {
                applyDashboardData(snapshot);
                setStatus('Önbellekten açıldı', 'secondary');
                hideDataWarning();
                setLoading(false);
            } catch {
                setLoading(true);
            }
        } else {
            setLoading(true);
        }
        refreshDashboard(true);
        refreshInstantBuy(false);
        scheduleInstantBuyPoll();
        scheduleParticipationQuotePoll();
    }

    scheduleRefreshLoop();
})();
