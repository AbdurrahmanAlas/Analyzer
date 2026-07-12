(function () {
    const config = window.liveDashboardConfig;

    if (!config || !config.enabled) {
        return;
    }

    const analyzedAtEl = document.getElementById('analyzedAt');
    const marketDataDateEl = document.getElementById('marketDataDate');
    const nextRefreshLabelEl = document.getElementById('nextRefreshLabel');
    const liveStatusBadgeEl = document.getElementById('liveStatusBadge');
    const refreshNowBtn = document.getElementById('refreshNowBtn');
    const stocksTableBody = document.getElementById('stocksTableBody');

    let refreshTimer = null;
    let countdownTimer = null;
    let secondsUntilRefresh = config.intervalSeconds;
    let isRefreshing = false;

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
        params.set('onlyParticipationCompliant', String(config.onlyParticipationCompliant));

        if (config.recommendationFilter) {
            params.set('recommendationFilter', config.recommendationFilter);
        }

        return `/api/dashboard/live?${params.toString()}`;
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

        if (document.hidden) {
            nextRefreshLabelEl.textContent = 'Sekme arka planda — güncelleme duraklatıldı';
            return;
        }

        const minutes = Math.floor(secondsUntilRefresh / 60);
        const seconds = secondsUntilRefresh % 60;
        nextRefreshLabelEl.textContent = `Sonraki güncelleme: ${minutes}:${String(seconds).padStart(2, '0')}`;
    }

    function resetCountdown() {
        secondsUntilRefresh = config.intervalSeconds;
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

    function renderTable(stocks) {
        if (!stocksTableBody || !Array.isArray(stocks)) {
            return;
        }

        stocksTableBody.innerHTML = stocks.map((stock) => `
            <tr data-symbol="${stock.symbol}">
                <td>
                    <a class="fw-semibold text-decoration-none" href="/Stocks/Details/${stock.symbol}">${stock.symbol}</a>
                    <div class="text-muted small">${stock.name}</div>
                </td>
                <td>${stock.sector}</td>
                <td class="text-end">${formatNumber(stock.close, 2)}</td>
                <td class="text-end">${formatNumber(stock.rsi, 2)}</td>
                <td class="text-end">${formatNumber(stock.ema50, 2)}</td>
                <td class="text-end">${formatNumber(stock.ema200, 2)}</td>
                <td class="text-end">${formatNumber(stock.volumeChangePercent, 2)}%</td>
                <td class="text-end">${formatNumber(stock.monthlyPerformancePercent, 2)}%</td>
                <td>
                    <span class="badge ${stock.complianceBadge}">${stock.complianceText}</span>
                </td>
                <td class="text-end">
                    ${stock.purificationRateMissing
                        ? '<span class="badge bg-warning text-dark">Oran eksik</span>'
                        : stock.purificationRateText}
                </td>
                <td class="text-end fw-semibold">${stock.score}</td>
                <td>
                    <span class="badge ${stock.recommendationBadge}">${stock.recommendationText}</span>
                </td>
            </tr>`).join('');
    }

    function applyDashboardData(data) {
        if (analyzedAtEl) {
            analyzedAtEl.textContent = formatDateTime(data.analyzedAt);
        }

        if (marketDataDateEl) {
            marketDataDateEl.textContent = formatDate(data.marketDataDate);
        }

        updateStats(data);
        updateCharts(data);
        renderTable(data.stocks);

        if (data.fromCache) {
            setStatus('Önbellekten gösteriliyor', 'secondary');
        } else {
            setStatus('Canlı takip açık', 'success');
        }
    }

    async function refreshDashboard() {
        if (isRefreshing || document.hidden) {
            return;
        }

        isRefreshing = true;
        setStatus('Güncelleniyor...', 'warning');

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
            console.error('Canlı güncelleme hatası:', error);
            setStatus('Güncelleme başarısız', 'danger');
        } finally {
            isRefreshing = false;
        }
    }

    function scheduleRefreshLoop() {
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
                refreshDashboard();
            }
        }, config.intervalSeconds * 1000);
    }

    if (refreshNowBtn) {
        refreshNowBtn.addEventListener('click', () => {
            refreshDashboard();
        });
    }

    document.addEventListener('visibilitychange', () => {
        if (!document.hidden) {
            updateCountdownLabel();
        }
    });

    scheduleRefreshLoop();
})();
