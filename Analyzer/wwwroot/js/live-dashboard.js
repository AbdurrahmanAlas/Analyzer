(function () {
    const config = window.liveDashboardConfig || {};
    const deferLoad = config.deferDataLoad !== false;
    const liveEnabled = !!config.enabled;
    const intervalSeconds = Math.max(30, Number(config.intervalSeconds) || 45);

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
    let secondsUntilRefresh = intervalSeconds;
    let isRefreshing = false;
    let hasLoadedOnce = false;
    /** Önceki anlık fiyatlar — değişince yeşil/kırmızı flash */
    const previousLivePrices = new Map();

    function formatDateTime(value) {
        const date = new Date(value);
        if (Number.isNaN(date.getTime())) {
            return '--';
        }

        const pad = (n) => String(n).padStart(2, '0');
        return `${pad(date.getDate())}.${pad(date.getMonth() + 1)}.${date.getFullYear()} ${pad(date.getHours())}:${pad(date.getMinutes())}:${pad(date.getSeconds())}`;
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

    function buildApiUrl() {
        const params = new URLSearchParams();
        params.set('onlyParticipationCompliant', String(!!config.onlyParticipationCompliant));

        if (config.recommendationFilter) {
            params.set('recommendationFilter', config.recommendationFilter);
        }

        return `/api/dashboard/live?${params.toString()}`;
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
        if (statBuy) statBuy.textContent = data.strongBuyOrBuyCount;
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
                                <div class="text-muted small">${stock.sessionDayChangePercent != null ? formatNumber(stock.sessionDayChangePercent, 2) + '%' : ''}</div>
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

    function renderTable(stocks) {
        if (!stocksTableBody || !Array.isArray(stocks)) {
            return;
        }

        if (stocks.length === 0) {
            stocksTableBody.innerHTML = `
                <tr>
                    <td colspan="15" class="text-center text-muted py-4">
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
            Hold: 2,
            Sell: 3,
            StrongSell: 4
        };

        const ordered = [...stocks].sort((a, b) => {
            const ra = rank[a.sameDayRecommendation] ?? 2;
            const rb = rank[b.sameDayRecommendation] ?? 2;
            if (ra !== rb) return ra - rb;
            const r10a = rank[a.recommendation] ?? 2;
            const r10b = rank[b.recommendation] ?? 2;
            if (r10a !== r10b) return r10a - r10b;
            return (b.score ?? 0) - (a.score ?? 0);
        });

        stocksTableBody.innerHTML = ordered.map((stock) => {
            const prevClose = previousLivePrices.get(stock.symbol);
            let flashClass = '';
            if (prevClose != null && Number.isFinite(prevClose) && prevClose !== stock.close) {
                flashClass = stock.close > prevClose ? 'flash-up' : 'flash-down';
            }
            previousLivePrices.set(stock.symbol, stock.close);

            const dayPct = stock.sessionDayChangePercent;
            const dayPctClass = dayPct == null ? 'text-muted'
                : dayPct > 0 ? 'text-success'
                : dayPct < 0 ? 'text-danger' : 'text-muted';

            return `
            <tr data-symbol="${stock.symbol}">
                <td>
                    <a class="fw-semibold text-decoration-none" href="/Stocks/Details/${stock.symbol}">${stock.symbol}</a>
                    <div class="stock-name">${stock.name}</div>
                </td>
                <td><span class="text-nowrap">${stock.sector}</span></td>
                <td class="text-end text-nowrap num">${stock.analysisDateText || ''}</td>
                <td class="text-end text-nowrap num">${formatNumber(stock.open, 2)}</td>
                <td class="text-end text-nowrap num">${formatNumber(stock.high, 2)}</td>
                <td class="text-end text-nowrap num">${formatNumber(stock.low, 2)}</td>
                <td class="text-end text-nowrap fw-semibold num">${formatNumber(stock.close, 2)}</td>
                <td>
                    ${stock.intradayMomentumLabel
                        ? `<span class="badge ${(stock.sessionDayChangePercent ?? 0) >= 0 ? 'bg-success' : 'bg-danger'}">${stock.intradayMomentumLabel}</span>
                           ${stock.sessionDayChangePercent != null ? `<div class="text-muted small">${formatNumber(stock.sessionDayChangePercent, 2)}%</div>` : ''}`
                        : '<span class="text-muted small">—</span>'}
                </td>
                <td class="text-end text-nowrap num">
                    <span class="live-price fw-bold ${flashClass}">${formatNumber(stock.close, 2)}</span>
                    ${dayPct != null
                        ? `<div class="small ${dayPctClass}">${dayPct > 0 ? '+' : ''}${formatNumber(dayPct, 2)}%</div>`
                        : ''}
                </td>
                <td class="text-end text-nowrap num">${formatNumber(stock.monthlyPerformancePercent, 1)}%</td>
                <td>
                    <span class="badge ${stock.complianceBadge}">${stock.complianceText}</span>
                </td>
                <td class="text-end fw-bold">${stock.score}</td>
                <td class="text-center signal-col col-bugun" title="${stock.sameDaySummary || ''}">
                    <span class="badge signal-badge ${stock.sameDayRecommendationBadge || 'bg-secondary'}">${stock.sameDayRecommendationText || 'Bekle'}</span>
                    <div class="text-muted small">günlük</div>
                </td>
                <td class="text-center signal-col">
                    <span class="badge signal-badge ${stock.shortHorizonRecommendationBadge || 'bg-secondary'}">${stock.shortHorizonRecommendationText || 'Bekle'}</span>
                    <div class="text-muted small">2g · ${stock.shortHorizonScore ?? '-'}</div>
                </td>
                <td class="text-center signal-col">
                    <span class="badge signal-badge ${stock.recommendationBadge}">${stock.recommendationText}</span>
                    <div class="text-muted small">10g</div>
                </td>
            </tr>`;
        }).join('');
    }

    function renderTodaySignalChanges(changes) {
        const container = document.getElementById('todaySignalChanges');
        if (!container || !Array.isArray(changes)) {
            return;
        }

        if (changes.length === 0) {
            container.innerHTML = `
                <div class="alert alert-light mb-0" id="noSignalChangesAlert">
                    Bugün henüz sinyal değişimi kaydedilmedi. Seans içinde canlı takip açıkken değişimler burada listelenir.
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
                            <th class="text-end">Gün %</th>
                            <th class="text-end">Geçmiş isabet</th>
                            <th class="text-end">Örnek</th>
                            <th class="text-end">Güven</th>
                            <th>Özet</th>
                        </tr>
                    </thead>
                    <tbody>
                        ${rows.map((row) => {
                            const dayPct = row.sessionDayChangePercent;
                            const dayClass = dayPct == null ? 'text-muted'
                                : dayPct > 0 ? 'text-success'
                                : dayPct < 0 ? 'text-danger' : 'text-muted';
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
                                <td class="text-end ${dayClass}">${dayPct == null ? '—' : ((dayPct > 0 ? '+' : '') + formatNumber(dayPct, 2) + '%')}</td>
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

    function renderSameDayBuys(data) {
        const container = document.getElementById('sameDayBuyTable');
        if (!container) {
            return;
        }

        const badge = document.getElementById('sameDayBuyDateBadge');
        if (badge && data.sameDayColumnLabel) {
            const year = new Date(data.marketDataDate || Date.now()).getFullYear();
            const label = data.sameDayColumnLabel.includes('.')
                ? `${data.sameDayColumnLabel}.${year}`
                : data.sameDayColumnLabel;
            badge.textContent = label;
        }

        const note = document.getElementById('sameDayBuyNote');
        if (note && data.sameDayBuyNote) {
            note.textContent = data.sameDayBuyNote;
        }

        const rows = Array.isArray(data.sameDayBuyCandidates) ? data.sameDayBuyCandidates : [];
        if (rows.length === 0) {
            container.innerHTML = `
                <div class="alert alert-light mb-0">
                    Şu an katılım uygun günlük Al adayı yok. Sarı sütunda Al çıkınca burada görünür.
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
                            <th class="text-end">Anlık</th>
                            <th class="text-end">Gün %</th>
                            <th class="text-center">Bugün</th>
                            <th>Özet</th>
                        </tr>
                    </thead>
                    <tbody>
                        ${rows.map((row) => {
                            const dayPct = row.sessionDayChangePercent;
                            const dayClass = dayPct == null ? 'text-muted'
                                : dayPct > 0 ? 'text-success'
                                : dayPct < 0 ? 'text-danger' : 'text-muted';
                            return `
                            <tr>
                                <td>
                                    <a class="fw-semibold text-decoration-none" href="/Stocks/Details/${row.symbol}">${row.symbol}</a>
                                    <div class="text-muted small">${row.name || ''}</div>
                                </td>
                                <td>${row.sector || ''}</td>
                                <td class="text-end fw-semibold">${formatNumber(row.close, 2)}</td>
                                <td class="text-end ${dayClass}">${dayPct == null ? '—' : ((dayPct > 0 ? '+' : '') + formatNumber(dayPct, 2) + '%')}</td>
                                <td class="text-center">
                                    <span class="badge signal-badge ${row.sameDayRecommendationBadge || 'bg-success'}">${row.sameDayRecommendationText || 'Al'}</span>
                                </td>
                                <td class="small text-muted">${row.sameDaySummary || ''}</td>
                            </tr>`;
                        }).join('')}
                    </tbody>
                </table>
            </div>`;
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

    function renderParticipationBoard(data) {
        const container = document.getElementById('participationBoardTable');
        if (!container) {
            return;
        }

        const rows = Array.isArray(data.participationBoard) ? data.participationBoard : [];
        if (rows.length === 0) {
            container.innerHTML = `
                <div class="alert alert-light mb-0">Katılım uygun hisse bulunamadı.</div>`;
            return;
        }

        container.innerHTML = `
            <div class="table-responsive">
                <table class="table table-sm align-middle mb-0 katilim-board-table">
                    <thead>
                        <tr>
                            <th>Hisse</th>
                            <th>Sektör</th>
                            <th class="text-end">Anlık</th>
                            <th class="text-end">Gün %</th>
                            <th class="text-center">Sinyal</th>
                            <th class="text-center">Tahmini / isabet</th>
                            <th class="text-center">Alış</th>
                            <th class="text-center">Satış</th>
                        </tr>
                    </thead>
                    <tbody>
                        ${rows.map((row) => {
                            const ch = row.sessionDayChangePercent;
                            const chText = ch == null ? '—' : ((ch > 0 ? '+' : '') + formatNumber(ch, 2) + '%');
                            const chClass = ch == null ? '' : (ch > 0 ? 'text-success' : ch < 0 ? 'text-danger' : '');
                            const buyAt = row.inDailyPlan ? (row.planBuyAt || '10:15') : '—';
                            const sellAt = row.inDailyPlan ? (row.planSellAt || '—') : '—';
                            const metrics = (row.expectedGainText || row.hitRateText)
                                ? `<span class="katilim-metrics">
                                       <span class="katilim-gain">${row.expectedGainText || '—'}</span>
                                       <span class="katilim-hit">isabet ${row.hitRateText || '—'}</span>
                                   </span>`
                                : '<span class="text-muted">—</span>';
                            return `
                            <tr class="${row.toneClass || 'tone-neutral'}">
                                <td>
                                    <a class="fw-bold text-decoration-none text-reset" href="/Stocks/Details/${row.symbol}">${row.symbol}</a>
                                    <div class="small opacity-75">${row.name || ''}</div>
                                </td>
                                <td class="small">${row.sector || ''}</td>
                                <td class="text-end fw-semibold">${formatNumber(row.close, 2)}</td>
                                <td class="text-end fw-semibold ${chClass}">${chText}</td>
                                <td class="text-center">
                                    <span class="badge ${row.sameDayBadge || 'bg-secondary'}">${row.sameDayText || 'Bekle'}</span>
                                </td>
                                <td class="text-center">${metrics}</td>
                                <td class="text-center">${row.inDailyPlan
                                    ? `<span class="katilim-time buy">${buyAt}</span>`
                                    : '<span class="text-muted">—</span>'}</td>
                                <td class="text-center">${row.inDailyPlan
                                    ? `<span class="katilim-time sell">${sellAt}</span>`
                                    : '<span class="text-muted">—</span>'}</td>
                            </tr>`;
                        }).join('')}
                    </tbody>
                </table>
            </div>`;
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
            sameDayColHeader.textContent = data.sameDayColumnLabel || formatDate(data.marketDataDate).slice(0, 5);
        }

        const shortHorizonColHeader = document.getElementById('shortHorizonColHeader');
        if (shortHorizonColHeader) {
            shortHorizonColHeader.textContent = data.shortHorizonColumnLabel || '2g';
        }

        if (errorBanner) {
            if (data.hasError) {
                errorBanner.textContent = data.errorMessage || 'Panel verisi yüklenemedi.';
                errorBanner.classList.remove('d-none');
            } else {
                errorBanner.classList.add('d-none');
                errorBanner.textContent = '';
            }
        }

        updateStats(data);
        updateCharts(data);
        renderMorningChecklist(data);
        renderDailyTradePlan(data);
        renderParticipationBoard(data);
        renderTable(data.stocks);
        renderSameDayBuys(data);
        renderNextDaySurge(data);
        renderTopOpportunities(data.topOpportunities && data.topOpportunities.length
            ? data.topOpportunities
            : data.stocks);
        renderTodaySignalChanges(data.todaySignalChanges);
        hasLoadedOnce = true;
        setLoading(false);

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
        if (!hasLoadedOnce) {
            setLoading(true);
            setStatus('Yükleniyor...', 'warning');
        } else {
            setStatus('Güncelleniyor...', 'warning');
        }

        try {
            const response = await fetch(buildApiUrl(), {
                headers: { Accept: 'application/json' }
            });

            if (!response.ok) {
                throw new Error(`HTTP ${response.status}`);
            }

            const data = await response.json();
            applyDashboardData(data);
            resetCountdown();
        } catch (error) {
            console.error('Dashboard yükleme hatası:', error);
            setStatus('Yükleme başarısız', 'danger');
            setLoading(false);
            if (!hasLoadedOnce && stocksTableBody) {
                stocksTableBody.innerHTML = `
                    <tr>
                        <td colspan="15" class="text-center text-danger py-4">
                            Veriler yüklenemedi. “Şimdi güncelle” ile tekrar deneyin.
                        </td>
                    </tr>`;
            }
        } finally {
            isRefreshing = false;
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
    }

    if (refreshNowBtn) {
        refreshNowBtn.addEventListener('click', () => {
            refreshDashboard(true);
        });
    }

    document.addEventListener('visibilitychange', () => {
        if (!document.hidden) {
            updateCountdownLabel();
        }
    });

    // Kritik: sayfa acilir acilmaz veriyi cek (interval bekleme!)
    if (deferLoad || liveEnabled) {
        setLoading(true);
        refreshDashboard(true);
    }

    scheduleRefreshLoop();
})();
