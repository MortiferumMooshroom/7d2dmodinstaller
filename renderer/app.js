let apiBase = 'http://127.0.0.1:17891';
let currentPage = 1;
let currentQuery = '';
let loadModsSeq = 0;
const catalogCache = new Map();
let installedPage = 1;
let installedQuery = '';
let lastListView = 'browse';
let currentMod = null;

let catalogTotalPages = 0;
let catalogTotalItems = 0;
let catalogSyncPollTimer = null;

const els = {
  backendStatus: document.getElementById('backendStatus'),
  modsGrid: document.getElementById('modsGrid'),
  searchInput: document.getElementById('searchInput'),
  searchBtn: document.getElementById('searchBtn'),
  versionFilter: document.getElementById('versionFilter'),
  activeFilterLabel: document.getElementById('activeFilterLabel'),
  syncCatalogBtn: document.getElementById('syncCatalogBtn'),
  syncCatalogInfo: document.getElementById('syncCatalogInfo'),
  prevPage: document.getElementById('prevPage'),
  pageNumbers: document.getElementById('pageNumbers'),
  nextPage: document.getElementById('nextPage'),
  pageInfo: document.getElementById('pageInfo'),
  statusBar: document.getElementById('statusBar'),
  statusBarFill: document.getElementById('statusBarFill'),
  statusBarText: document.getElementById('statusBarText'),
  modDetail: document.getElementById('modDetail'),
  backBtn: document.getElementById('backBtn'),
  autoLinkBtn: document.getElementById('autoLinkBtn'),
  installedGrid: document.getElementById('installedGrid'),
  installedSearchInput: document.getElementById('installedSearchInput'),
  installedSearchBtn: document.getElementById('installedSearchBtn'),
  installedSummary: document.getElementById('installedSummary'),
  installedPrevPage: document.getElementById('installedPrevPage'),
  installedNextPage: document.getElementById('installedNextPage'),
  installedPageInfo: document.getElementById('installedPageInfo'),
  gamePath: document.getElementById('gamePath'),
  gameVersion: document.getElementById('gameVersion'),
  detectPathBtn: document.getElementById('detectPathBtn'),
  browsePathBtn: document.getElementById('browsePathBtn'),
  saveSettingsBtn: document.getElementById('saveSettingsBtn'),
  settingsMessage: document.getElementById('settingsMessage'),
  toast: document.getElementById('toast'),
  installModal: document.getElementById('installModal'),
  installModName: document.getElementById('installModName'),
  installProgress: document.getElementById('installProgress'),
  installStatus: document.getElementById('installStatus'),
  closeInstallModal: document.getElementById('closeInstallModal'),
  retryBackendBtn: document.getElementById('retryBackendBtn'),
  favoritesList: document.getElementById('favoritesList'),
  favoritesSelectAll: document.getElementById('favoritesSelectAll'),
  favoritesSummary: document.getElementById('favoritesSummary'),
  installSelectedFavorites: document.getElementById('installSelectedFavorites'),
  installAllFavorites: document.getElementById('installAllFavorites'),
  removeSelectedFavorites: document.getElementById('removeSelectedFavorites')
};

async function init() {
  if (window.electronAPI) {
    apiBase = await window.electronAPI.getApiBase();
  }

  bindNavigation();
  bindBrowse();
  bindSettings();
  bindInstallModal();
  bindFavorites();

  els.retryBackendBtn.addEventListener('click', retryBackendConnection);

  await checkBackend();
  await loadSettings();
  refreshInstalledCache(false).catch(() => {});
  refreshFavoritesCache().catch(() => {});
  refreshCatalogSyncInfo().catch(() => {});
  await loadMods();
}

async function retryBackendConnection() {
  els.retryBackendBtn.disabled = true;
  els.retryBackendBtn.textContent = 'Подключение...';

  try {
    if (window.electronAPI?.retryBackend) {
      const result = await window.electronAPI.retryBackend();
      if (result.ready) {
        apiBase = result.apiBase;
        await checkBackend();
        await loadMods();
        showToast('Backend подключён');
      } else {
        setBackendStatus(false);
        showToast('Не удалось запустить backend');
      }
    } else {
      await checkBackend();
      await loadMods();
    }
  } finally {
    els.retryBackendBtn.disabled = false;
    els.retryBackendBtn.textContent = 'Переподключить';
  }
}

function setBackendStatus(online) {
  if (online) {
    els.backendStatus.textContent = 'Backend: online';
    els.backendStatus.classList.add('ok');
    showRetryButton(false);
  } else {
    els.backendStatus.textContent = 'Backend: offline';
    els.backendStatus.classList.remove('ok');
    showRetryButton(true);
  }
}

function showRetryButton(show) {
  els.retryBackendBtn.classList.toggle('hidden', !show);
}

function bindNavigation() {
  document.querySelectorAll('.nav-item').forEach((button) => {
    button.addEventListener('click', () => {
      document.querySelectorAll('.nav-item').forEach((item) => item.classList.remove('active'));
      button.classList.add('active');
      showView(button.dataset.view);
    });
  });

  els.backBtn.addEventListener('click', () => showView(lastListView));
  elsLink.linkBackBtn.addEventListener('click', () => showView(lastListView));
  els.autoLinkBtn.addEventListener('click', autoLinkAllMods);
  elsLink.linkSearchBtn.addEventListener('click', searchLinkCatalog);
  elsLink.linkSearchInput.addEventListener('keydown', (event) => {
    if (event.key === 'Enter') searchLinkCatalog();
  });
}

function bindFavorites() {
  els.favoritesSelectAll.addEventListener('change', () => {
    const checked = els.favoritesSelectAll.checked;
    favoritesCache.forEach((fav) => {
      if (checked) selectedFavorites.add(fav.slug);
      else selectedFavorites.delete(fav.slug);
    });
    renderFavoritesList();
  });

  els.installSelectedFavorites.addEventListener('click', () => {
    const items = favoritesCache.filter((f) => selectedFavorites.has(f.slug));
    if (items.length) installFavoritesBatch(items);
  });

  els.installAllFavorites.addEventListener('click', () => {
    if (favoritesCache.length) installFavoritesBatch([...favoritesCache]);
  });

  els.removeSelectedFavorites.addEventListener('click', () => {
    removeSelectedFavorites();
  });
}

function bindBrowse() {
  els.searchBtn.addEventListener('click', () => {
    currentQuery = els.searchInput.value.trim();
    currentPage = 1;
    catalogCache.clear();
    loadMods();
  });

  els.searchInput.addEventListener('keydown', (event) => {
    if (event.key === 'Enter') {
      event.preventDefault();
      currentQuery = els.searchInput.value.trim();
      currentPage = 1;
      catalogCache.clear();
      loadMods();
    }
  });

  els.versionFilter.addEventListener('change', () => {
    currentPage = 1;
    catalogCache.clear();
    updateFilterLabel();
    refreshCatalogSyncInfo().catch(() => {});
    loadMods();
  });

  els.syncCatalogBtn.addEventListener('click', () => {
    startCatalogSync();
  });

  els.prevPage.addEventListener('click', () => {
    if (currentPage > 1) {
      currentPage -= 1;
      loadMods();
    }
  });

  els.nextPage.addEventListener('click', () => {
    if (catalogTotalPages > 0 && currentPage >= catalogTotalPages) return;
    currentPage += 1;
    loadMods();
  });

  els.pageNumbers.addEventListener('click', (event) => {
    const button = event.target.closest('[data-page]');
    if (!button || els.pageNumbers.classList.contains('loading')) return;

    const page = parseInt(button.dataset.page, 10);
    if (!Number.isFinite(page) || page < 1 || page === currentPage) return;
    if (catalogTotalPages > 0 && page > catalogTotalPages) return;

    currentPage = page;
    loadMods();
  });

  els.installedSearchBtn.addEventListener('click', () => {
    installedQuery = els.installedSearchInput.value.trim();
    installedPage = 1;
    renderInstalledPage();
  });

  els.installedSearchInput.addEventListener('keydown', (event) => {
    if (event.key === 'Enter') {
      installedQuery = els.installedSearchInput.value.trim();
      installedPage = 1;
      renderInstalledPage();
    }
  });

  els.installedPrevPage.addEventListener('click', () => {
    if (installedPage > 1) {
      installedPage -= 1;
      renderInstalledPage();
    }
  });

  els.installedNextPage.addEventListener('click', () => {
    installedPage += 1;
    renderInstalledPage();
  });
}

function bindSettings() {
  els.detectPathBtn.addEventListener('click', detectGamePath);
  els.browsePathBtn.addEventListener('click', browseGamePath);
  els.saveSettingsBtn.addEventListener('click', saveSettings);
}

async function browseGamePath() {
  if (!window.electronAPI?.pickFolder) {
    showToast('Выбор папки доступен только в приложении');
    return;
  }

  const folder = await window.electronAPI.pickFolder();
  if (folder) {
    els.gamePath.value = folder;
    showToast('Папка выбрана');
  }
}

function bindInstallModal() {
  els.closeInstallModal.addEventListener('click', () => {
    els.installModal.classList.add('hidden');
  });
}

function showView(viewName) {
  document.querySelectorAll('.view').forEach((view) => view.classList.remove('active'));

  if (viewName === 'browse') {
    document.getElementById('view-browse').classList.add('active');
    lastListView = 'browse';
    refreshCatalogSyncInfo().catch(() => {});
  } else if (viewName === 'detail') {
    document.getElementById('view-detail').classList.add('active');
  } else if (viewName === 'link') {
    document.getElementById('view-link').classList.add('active');
  } else if (viewName === 'installed') {
    document.getElementById('view-installed').classList.add('active');
    lastListView = 'installed';
    installedPage = 1;
    loadInstalledModsGrid(true);
  } else if (viewName === 'favorites') {
    document.getElementById('view-favorites').classList.add('active');
    lastListView = 'favorites';
    loadFavorites();
  } else {
    document.getElementById(`view-${viewName}`).classList.add('active');
  }
}

function updateFilterLabel() {
  const version = getVersionFilter();
  const versionLabels = { v3: 'V3', v2: 'V2', v1: 'V1', '': 'все версии' };
  els.activeFilterLabel.textContent = versionLabels[version] || 'все версии';
}

async function apiFetch(path, options = {}) {
  const method = options.method || 'GET';
  const parsedBody = options.body ? JSON.parse(options.body) : undefined;
  const timeoutMs = options.timeoutMs ?? 45000;

  if (window.electronAPI?.apiRequest) {
    const result = await window.electronAPI.apiRequest(path, { method, body: parsedBody, timeoutMs });
    if (!result.ok) {
      let message = result.body?.trim() || `Request failed: ${result.status}`;
      if (result.body?.trim()) {
        try {
          const err = JSON.parse(result.body);
          message = err.error || err.message || message;
        } catch {
          // keep plain-text body
        }
      }
      throw new Error(message);
    }

    const text = result.body?.trim();
    if (!text) return null;

    try {
      return JSON.parse(text);
    } catch {
      throw new Error('Сервер вернул некорректный ответ');
    }
  }

  const controller = new AbortController();
  const timeout = setTimeout(() => controller.abort(), 20000);

  try {
    const response = await fetch(`${apiBase}${path}`, {
      method,
      headers: {
        'Content-Type': 'application/json',
        ...(options.headers || {})
      },
      body: options.body,
      signal: controller.signal
    });

    if (!response.ok) {
      const text = await response.text();
      throw new Error(text || `Request failed: ${response.status}`);
    }

    if (response.status === 204) {
      return null;
    }

    return response.json();
  } finally {
    clearTimeout(timeout);
  }
}

async function checkBackend() {
  try {
    await apiFetch('/api/health');
    setBackendStatus(true);
    return true;
  } catch {
    setBackendStatus(false);
    return false;
  }
}

async function loadSettings() {
  try {
    const settings = await apiFetch('/api/settings');
    els.gamePath.value = settings.gamePath || '';
    els.gameVersion.value = settings.gameVersionFilter || 'v3';
    els.versionFilter.value = settings.gameVersionFilter || 'v3';
    updateFilterLabel();
  } catch (error) {
    showToast(`Не удалось загрузить настройки: ${error.message}`);
  }
}

function getVersionFilter() {
  return els.versionFilter.value || '';
}

function normalizeModItem(mod) {
  if (!mod || typeof mod !== 'object') return mod;

  return {
    ...mod,
    gameVersions: mod.gameVersions || mod.game_versions || [],
    downloadCount: mod.downloadCount ?? mod.download_count ?? 0,
    viewCount: mod.viewCount ?? mod.view_count ?? 0,
    serverSide: mod.serverSide ?? mod.server_side ?? null,
    currentVersion: mod.currentVersion ?? mod.current_version ?? null,
    modFiles: mod.modFiles || mod.mod_files || [],
    externalLinks: mod.externalLinks || mod.external_links || [],
    downloadInstructions: mod.downloadInstructions ?? mod.download_instructions ?? null,
    featuredImage: mod.featuredImage ?? mod.featured_image ?? mod.thumbnail ?? null
  };
}

function normalizeModFile(file) {
  if (!file || typeof file !== 'object') return file;

  return {
    ...file,
    modVersion: file.modVersion ?? file.mod_version ?? null,
    fileType: file.fileType ?? file.file_type ?? 'main',
    scanStatus: file.scanStatus ?? file.scan_status ?? 'unknown'
  };
}

function getModFiles(mod) {
  return (mod?.modFiles || []).map(normalizeModFile);
}

function getFileSearchText(file) {
  return `${file.label || ''} ${file.filename || ''} ${file.description || ''}`;
}

function detectFileGameVersion(file) {
  const text = getFileSearchText(file).toLowerCase();

  if (/\b(game\s*)?v3(?:[.\s]|$|\d|\.0|\.x)/i.test(text)) return 'v3';
  if (/\b(game\s*)?v2(?:[.\s]|$|\d|\.x)/i.test(text)) return 'v2';
  if (/\b(game\s*)?v1(?:[.\s]|$|\d|\.x)/i.test(text)) return 'v1';

  return null;
}

function areVersionAlternativeFiles(files) {
  if (files.length < 2) return false;

  const versions = files.map(detectFileGameVersion).filter(Boolean);
  return versions.length >= 2 && new Set(versions).size > 1;
}

function requiresAllFilesTogether(files) {
  if (files.length < 2 || areVersionAlternativeFiles(files)) return false;

  const types = new Set(files.map((file) => file.fileType || 'main'));
  if (types.size > 1 || files.some((file) => file.fileType && file.fileType !== 'main')) {
    return true;
  }

  const bundlePattern = /\b(part|pack|addon|extension|core|assets|optional|required|dependency|bundle|extra|доп|часть|пак)\b/i;
  return files.some((file) => bundlePattern.test(getFileSearchText(file)));
}

function getVersionFilterLabel() {
  const slug = getVersionFilter();
  if (!slug) return 'все версии';

  const labels = { v1: 'V1', v2: 'V2', v3: 'V3' };
  return labels[slug] || slug.toUpperCase();
}

function getFilesForGameVersion(files, versionSlug) {
  if (!versionSlug) return files;

  const matched = files.filter((file) => detectFileGameVersion(file) === versionSlug);
  return matched.length ? matched : files.filter((file) => !detectFileGameVersion(file));
}

function getDefaultFileId(mod) {
  const files = getModFiles(mod);
  if (!files.length) return null;

  const version = getVersionFilter();

  if (version) {
    const byGameVersion = files.find((file) => detectFileGameVersion(file) === version);
    if (byGameVersion) return byGameVersion.id;
  }

  const current = mod.currentVersion?.version ?? mod.currentVersion;
  if (current) {
    const match = files.find((file) => file.modVersion === current);
    if (match) return match.id;
  }

  return files[0].id;
}

function getReinstallFileIds(mod) {
  const files = getModFiles(mod);

  if (areVersionAlternativeFiles(files)) {
    const id = getDefaultFileId(mod);
    return id ? [id] : [];
  }

  if (requiresAllFilesTogether(files)) {
    return files.map((file) => file.id).filter(Boolean);
  }

  const id = getDefaultFileId(mod);
  return id ? [id] : [];
}

function getBundleFileIds(mod) {
  const files = getModFiles(mod);
  return requiresAllFilesTogether(files) ? files.map((file) => file.id).filter(Boolean) : [];
}

function filterItemsByVersion(items) {
  const version = getVersionFilter();
  if (!version) return items;

  return items.filter((mod) =>
    (mod.gameVersions || []).some((v) => v.slug === version)
  );
}

async function saveSettings() {
  const gamePath = els.gamePath.value.trim();

  if (gamePath && !/^[a-zA-Z]:\\/.test(gamePath) && !gamePath.startsWith('\\\\')) {
    els.settingsMessage.textContent = 'Укажите полный путь Windows, например C:\\Games\\7 Days To Die';
    els.settingsMessage.classList.remove('ok');
    return;
  }

  try {
    const updated = await apiFetch('/api/settings', {
      method: 'PUT',
      body: JSON.stringify({
        gamePath: gamePath || null,
        gameVersionFilter: els.gameVersion.value
      })
    });

    els.gamePath.value = updated.gamePath || gamePath;
    els.gameVersion.value = updated.gameVersionFilter || 'v3';
    els.versionFilter.value = updated.gameVersionFilter || 'v3';
    updateFilterLabel();
    els.settingsMessage.textContent = updated.pathWarning
      ? `Сохранено. ${updated.pathWarning}`
      : 'Настройки сохранены';
    els.settingsMessage.classList.toggle('ok', !updated.pathWarning);
    showToast('Настройки сохранены');
    currentPage = 1;
    catalogCache.clear();
    loadMods();
  } catch (error) {
    els.settingsMessage.textContent = error.message;
    els.settingsMessage.classList.remove('ok');
  }
}

async function detectGamePath() {
  try {
    const result = await apiFetch('/api/game-path/detect');
    if (result.found) {
      els.gamePath.value = result.path;
      showToast(`Найдено: ${result.path}`);
    } else {
      showToast('Игра не найдена автоматически');
    }
  } catch (error) {
    showToast(error.message);
  }
}

function showStatusBar(message, progress = null) {
  els.statusBar.classList.remove('hidden');
  els.statusBarText.textContent = message;

  if (progress === null) {
    els.statusBarFill.classList.add('indeterminate');
    els.statusBarFill.style.width = '';
  } else {
    els.statusBarFill.classList.remove('indeterminate');
    els.statusBarFill.style.width = `${Math.max(0, Math.min(100, progress))}%`;
  }
}

function hideStatusBar(delayMs = 800) {
  if (catalogSyncPollTimer) return;

  if (delayMs <= 0) {
    els.statusBar.classList.add('hidden');
    return;
  }

  setTimeout(() => {
    if (!catalogSyncPollTimer) {
      els.statusBar.classList.add('hidden');
    }
  }, delayMs);
}

function pageStatus(message, progress = null, autoHideMs = 0) {
  if (catalogSyncPollTimer) return;
  showStatusBar(message, progress);
  if (autoHideMs > 0) hideStatusBar(autoHideMs);
}

function formatSyncDate(iso) {
  if (!iso) return '';
  try {
    return new Date(iso).toLocaleString('ru-RU', {
      day: '2-digit',
      month: '2-digit',
      year: 'numeric',
      hour: '2-digit',
      minute: '2-digit'
    });
  } catch {
    return '';
  }
}

async function refreshCatalogSyncInfo() {
  const version = getVersionFilter();
  const params = new URLSearchParams();
  if (version) params.set('gameVersion', version);

  const info = await apiFetch(`/api/catalog/sync/info?${params.toString()}`, { timeoutMs: 10000 });

  if (info?.synced === false || !info?.syncedAt) {
    els.syncCatalogInfo.textContent = 'Локальная копия не загружена — нажмите «Синхронизация»';
    return;
  }

  els.syncCatalogInfo.textContent =
    `Локально: ${info.totalMods} модов, ${info.totalPages} стр. · ${formatSyncDate(info.syncedAt)}`;
}

async function startCatalogSync() {
  if (catalogSyncPollTimer) {
    showToast('Синхронизация уже идёт');
    return;
  }

  const version = getVersionFilter();
  els.syncCatalogBtn.disabled = true;

  try {
    showStatusBar('Запуск синхронизации каталога...', 0);
    const result = await apiFetch('/api/catalog/sync', {
      method: 'POST',
      body: JSON.stringify({ gameVersion: version || null }),
      timeoutMs: 15000
    });

    if (!result?.jobId) {
      throw new Error('Не удалось запустить синхронизацию');
    }

    pollCatalogSyncJob(result.jobId);
  } catch (error) {
    els.syncCatalogBtn.disabled = false;
    showStatusBar(`Ошибка: ${error.message}`, 0);
    hideStatusBar(3000);
    showToast(error.message);
  }
}

function pollCatalogSyncJob(jobId) {
  if (catalogSyncPollTimer) {
    clearInterval(catalogSyncPollTimer);
  }

  const poll = async () => {
    try {
      const job = await apiFetch(`/api/catalog/sync/${jobId}`, { timeoutMs: 15000 });
      if (!job) return;

      showStatusBar(job.message || 'Синхронизация...', job.progress ?? 0);

      if (job.state === 'completed') {
        clearInterval(catalogSyncPollTimer);
        catalogSyncPollTimer = null;
        els.syncCatalogBtn.disabled = false;
        catalogCache.clear();
        await refreshCatalogSyncInfo();
        showStatusBar(job.message || 'Синхронизация завершена', 100);
        hideStatusBar(2500);
        showToast('Каталог сохранён локально');
        loadMods();
        return;
      }

      if (job.state === 'failed') {
        clearInterval(catalogSyncPollTimer);
        catalogSyncPollTimer = null;
        els.syncCatalogBtn.disabled = false;
        showStatusBar(job.error || job.message || 'Ошибка синхронизации', 0);
        hideStatusBar(4000);
        showToast(job.error || 'Синхронизация не удалась');
      }
    } catch (error) {
      clearInterval(catalogSyncPollTimer);
      catalogSyncPollTimer = null;
      els.syncCatalogBtn.disabled = false;
      showStatusBar(error.message, 0);
      hideStatusBar(4000);
    }
  };

  poll();
  catalogSyncPollTimer = setInterval(poll, 700);
}

function catalogCacheKey(query, version, page) {
  return `${query}|${version}|${page}`;
}

function computeCatalogMeta(data, page = currentPage) {
  const limit = data.limit ?? 24;
  const total = data.total ?? 0;
  const totalPages = total > 0 ? Math.ceil(total / limit) : 0;
  const nextDisabled = totalPages > 0
    ? page >= totalPages
    : (data.items || []).length < limit;

  return { limit, total, totalPages, nextDisabled };
}

function getPageNumberButtons(current, totalPages) {
  const blockSize = 10;

  if (totalPages > 0 && totalPages <= blockSize) {
    return Array.from({ length: totalPages }, (_, index) => index + 1);
  }

  const start = totalPages > 0 && current > blockSize
    ? Math.floor((current - 1) / blockSize) * blockSize + 1
    : 1;
  const end = totalPages > 0
    ? Math.min(start + blockSize - 1, totalPages)
    : start + blockSize - 1;

  return Array.from({ length: end - start + 1 }, (_, index) => start + index);
}

function renderPageNumbers(current, meta) {
  const totalPages = meta?.totalPages || catalogTotalPages;
  const pages = getPageNumberButtons(current, totalPages);

  els.pageNumbers.innerHTML = pages.map((page) => `
    <button
      type="button"
      class="btn ghost page-num ${page === current ? 'active' : ''}"
      data-page="${page}"
      ${totalPages > 0 && page > totalPages ? 'disabled' : ''}
    >${page}</button>
  `).join('');
}

function updateCatalogPagination(meta, page) {
  catalogTotalItems = meta.total;
  catalogTotalPages = meta.totalPages;

  renderPageNumbers(page, meta);

  if (meta.totalPages > 0) {
    els.pageInfo.textContent = currentQuery
      ? `Найдено: ${meta.total} · стр. ${page} из ${meta.totalPages}`
      : `Всего ${meta.total} модов · стр. ${page} из ${meta.totalPages}`;
  } else {
    els.pageInfo.textContent = `Страница ${page}`;
  }

  els.prevPage.disabled = page <= 1;
  els.nextPage.disabled = meta.nextDisabled;
}

function setCatalogPaginationLoading(loading, meta, page) {
  els.pageNumbers.classList.toggle('loading', loading);
  els.searchBtn.disabled = loading;

  if (loading) {
    els.prevPage.disabled = true;
    els.nextPage.disabled = true;
    return;
  }

  if (meta) {
    updateCatalogPagination(meta, page);
  }
}

function applyCatalogPageData(data) {
  const rawItems = (data.items || []).map(normalizeModItem);
  const items = filterItemsByVersion(rawItems).map((item) => {
    const installed = findInstalledMod(item.slug);
    return installed ? { ...item, installedMeta: installed } : item;
  });

  const query = currentQuery;
  const page = data.page || currentPage;
  const pageInfo = query ? `Найдено · страница ${page}` : `Страница ${page}`;

  return { items, rawItems, pageInfo, page };
}

function applyCatalogPage(data) {
  const { items, rawItems, pageInfo } = applyCatalogPageData(data);
  const meta = computeCatalogMeta(data, data.page || currentPage);

  renderModsGrid(items, rawItems.length);
  updateCatalogPagination(meta, data.page || currentPage);

  return { items, rawItems, pageInfo, meta };
}

async function loadMods() {
  const seq = ++loadModsSeq;
  const query = currentQuery;
  const page = currentPage;
  const version = getVersionFilter();
  const cacheKey = catalogCacheKey(query, version, page);
  const cached = catalogCache.get(cacheKey);

  if (cached) {
    renderModsGrid(cached.items, cached.totalBeforeFilter);
    setCatalogPaginationLoading(false, cached.meta, page);
    pageStatus(`Страница ${page} · локально`, 100, 1200);
    return;
  }

  const prevCache = page > 1 ? catalogCache.get(catalogCacheKey(query, version, page - 1)) : null;
  if (prevCache) {
    renderModsGrid(prevCache.items, prevCache.totalBeforeFilter);
  } else {
    const loadingMsg = query
      ? `Поиск «${escapeHtml(query)}» · стр. ${page}…`
      : `Загрузка страницы ${page}…`;
    els.modsGrid.innerHTML = `<div class="empty-state">${loadingMsg}</div>`;
  }

  renderPageNumbers(page, prevCache?.meta || { totalPages: catalogTotalPages, total: catalogTotalItems, nextDisabled: true });
  setCatalogPaginationLoading(true);
  if (!catalogSyncPollTimer) {
    showStatusBar(query ? `Поиск «${query}» · стр. ${page}…` : `Загрузка страницы ${page}…`, null);
  }

  try {
    const online = els.backendStatus.classList.contains('ok') || await checkBackend();
    if (!online) {
      if (seq !== loadModsSeq) return;
      els.modsGrid.innerHTML = '<div class="empty-state">Backend не запущен. Нажмите «Переподключить» слева внизу.</div>';
      setCatalogPaginationLoading(false);
      return;
    }

    const params = new URLSearchParams({ page: String(page), limit: '24' });
    if (version) params.set('gameVersion', version);
    if (query) params.set('q', query);

    const data = await apiFetch(`/api/mods?${params.toString()}`, { timeoutMs: 35000 });

    if (seq !== loadModsSeq) return;

    const applied = applyCatalogPage(data);

    catalogCache.set(cacheKey, {
      items: applied.items,
      totalBeforeFilter: applied.rawItems.length,
      pageInfo: applied.pageInfo,
      nextDisabled: applied.meta.nextDisabled,
      meta: applied.meta
    });

    if (catalogCache.size > 50) {
      const firstKey = catalogCache.keys().next().value;
      catalogCache.delete(firstKey);
    }

    setCatalogPaginationLoading(false, applied.meta, page);
    pageStatus(
      query ? `Страница ${page} загружена` : `Страница ${page} готова`,
      100,
      1500
    );
  } catch (error) {
    if (seq !== loadModsSeq) return;

    if (!prevCache) {
      els.modsGrid.innerHTML = `<div class="empty-state">Не удалось загрузить: ${escapeHtml(error.message)}<br><br><button class="btn primary" id="retryLoadBtn">Повторить</button></div>`;
      document.getElementById('retryLoadBtn')?.addEventListener('click', loadMods);
    } else {
      showToast(`Страница ${page}: ${error.message}`);
    }

    if (!catalogSyncPollTimer) {
      showStatusBar(`Ошибка: ${error.message}`, 0);
      hideStatusBar(4000);
    }
    setCatalogPaginationLoading(false, prevCache?.meta, page > 1 ? page - 1 : page);
  }
}

function renderModsGrid(items, totalBeforeFilter = items.length, gridEl = els.modsGrid, isInstalledView = false) {
  if (!items.length) {
    const version = getVersionFilter();
    let hint;

    if (isInstalledView) {
      if (totalBeforeFilter > 0) {
        hint = 'Не удалось загрузить страницу. Вернитесь на предыдущую.';
      } else if (installedQuery) {
        hint = `По запросу «${escapeHtml(installedQuery)}» ничего не найдено`;
      } else {
        hint = 'Установленных модов нет или путь к игре не настроен в «Настройках»';
      }
    } else if (version && totalBeforeFilter > 0) {
      hint = 'Моды есть, но не подходят под фильтр версии. Попробуйте «Все версии».';
    } else if (currentQuery) {
      hint = `По запросу «${escapeHtml(currentQuery)}» ничего не найдено`;
    } else {
      hint = 'Моды не найдены';
    }

    gridEl.innerHTML = `<div class="empty-state">${hint}</div>`;
    return;
  }

  gridEl.innerHTML = items.map((mod) => {
    const meta = mod.installedMeta;
    const thumbUrl = mod.thumbnail?.url;
    const thumb = thumbUrl
      ? `<div class="mod-card-thumb-wrap">${renderCardBadge(meta)}<img class="mod-thumb" src="${escapeHtml(thumbUrl)}" alt="" loading="lazy"></div>`
      : `<div class="mod-card-thumb-wrap">${renderCardBadge(meta)}<div class="mod-thumb placeholder">${escapeHtml((mod.title || '?').slice(0, 2).toUpperCase())}</div></div>`;

    const versions = (mod.gameVersions || []).map((v) => `<span class="tag accent">${escapeHtml(v.name)}</span>`).join('');
    const categories = (mod.categories || []).slice(0, 2).map((c) => `<span class="tag">${escapeHtml(c.name)}</span>`).join('');
    const cardClass = meta
      ? (meta.catalogLinked === false ? 'mod-unlinked ' : '') +
        (meta.enabled ? 'mod-installed' : 'mod-archived') +
        (meta.updateStatus === 'update-available' ? ' mod-update' : '')
      : '';

    return `
      <article class="mod-card ${cardClass}" data-slug="${escapeHtml(mod.slug || '')}" data-folder="${escapeHtml(mod.folderName || '')}">
        ${thumb}
        <div class="mod-card-body">
          <h3>${escapeHtml(mod.title)}</h3>
          <p>${escapeHtml(mod.summary || 'Без описания')}</p>
          <div class="mod-meta">
            ${meta ? renderInstalledCardTags(meta) : ''}
            ${versions}
            ${categories}
            ${!meta ? `<span class="tag">${formatNumber(mod.downloadCount)} DL</span>` : ''}
          </div>
        </div>
      </article>
    `;
  }).join('');

  gridEl.querySelectorAll('.mod-card').forEach((card) => {
    card.addEventListener('click', () => {
      const slug = card.dataset.slug;
      const folder = card.dataset.folder;
      if (slug) {
        openModDetail(slug);
      } else if (folder) {
        openLinkCatalogView(folder);
      }
    });
  });

  gridEl.querySelectorAll('.mod-card img.mod-thumb').forEach((img) => {
    img.addEventListener('error', () => {
      const wrap = img.closest('.mod-card-thumb-wrap');
      const placeholder = document.createElement('div');
      placeholder.className = 'mod-thumb placeholder';
      placeholder.textContent = '7D';
      img.replaceWith(placeholder);
    }, { once: true });
  });
}

function renderCardBadge(meta) {
  if (!meta) return '';
  if (meta.catalogLinked === false) {
    return '<span class="mod-card-badge tag">Без привязки</span>';
  }
  if (!meta.enabled) {
    return '<span class="mod-card-badge tag">В архиве</span>';
  }
  if (meta.updateStatus === 'update-available') {
    return '<span class="mod-card-badge tag accent">Обновление</span>';
  }
  return '<span class="mod-card-badge tag accent">Установлен</span>';
}

function renderInstalledCardTags(meta) {
  const tags = [];
  if (meta.catalogLinked && meta.catalogTitle) {
    tags.push(`<span class="tag accent">${escapeHtml(meta.catalogTitle)}</span>`);
  } else if (meta.catalogLinked === false) {
    tags.push('<span class="tag">нет привязки</span>');
  }
  if (meta.registrySource === 'manager') {
    tags.push('<span class="tag accent">через менеджер</span>');
  }
  if (meta.installedVersion) {
    tags.push(`<span class="tag accent">v${escapeHtml(meta.installedVersion)}</span>`);
  }
  if (meta.latestVersion && meta.updateStatus === 'update-available') {
    tags.push(`<span class="tag">→ v${escapeHtml(meta.latestVersion)}</span>`);
  }
  if (!meta.enabled) {
    tags.push('<span class="tag">отключён</span>');
  }
  return tags.join('');
}

async function openModDetail(slug) {
  showView('detail');
  els.modDetail.innerHTML = '<div class="empty-state">Загрузка...</div>';

  try {
    refreshInstalledCache(false).catch(() => {});
    const mod = normalizeModItem(await apiFetch(`/api/mods/${encodeURIComponent(slug)}`, { timeoutMs: 30000 }));
    currentMod = mod;
    renderModDetail(mod);
  } catch (error) {
    els.modDetail.innerHTML = `<div class="empty-state">${escapeHtml(error.message)}</div>`;
  }
}

function renderModDetail(mod) {
  const installed = findInstalledMod(mod.slug);
  const imageUrl = mod.featuredImage?.url || mod.thumbnail?.url;
  const image = imageUrl
    ? `<img src="${escapeHtml(imageUrl)}" alt="">`
    : '<div class="mod-thumb placeholder">No image</div>';

  const modFiles = getModFiles(mod);
  const defaultFileId = getDefaultFileId(mod);
  const installedBar = installed ? renderInstalledActionsBar(mod, installed, defaultFileId) : '';
  const versionAlternatives = areVersionAlternativeFiles(modFiles);
  const bundleInstall = requiresAllFilesTogether(modFiles);
  const versionFilter = getVersionFilter();
  const recommendedFileIds = new Set(
    versionAlternatives
      ? getFilesForGameVersion(modFiles, versionFilter).map((file) => file.id)
      : getBundleFileIds(mod)
  );

  const files = modFiles.map((file) => {
    const typeLabel = file.fileType && file.fileType !== 'main'
      ? ` · ${escapeHtml(file.fileType)}`
      : '';
    const fileGameVersion = detectFileGameVersion(file);
    const isRecommended = !versionAlternatives || recommendedFileIds.has(file.id);
    const versionBadge = versionAlternatives && fileGameVersion
      ? `<span class="tag ${isRecommended ? 'accent' : ''}">${escapeHtml(fileGameVersion.toUpperCase())}</span>`
      : '';
    const rowClass = versionAlternatives
      ? (isRecommended ? 'file-item-recommended' : 'file-item-other-version')
      : '';

    if (installed) {
      return `
        <div class="file-item ${rowClass}">
          <div class="file-info">
            <strong>${escapeHtml(file.label || file.filename)}</strong>
            <span>${escapeHtml(file.modVersion || 'latest')} · ${formatBytes(file.size)} · ${escapeHtml(file.scanStatus)}${typeLabel}</span>
            ${versionBadge}
          </div>
        </div>
      `;
    }

    const checkbox = bundleInstall
      ? `<label class="file-select"><input type="checkbox" class="file-select-cb" data-file-id="${escapeHtml(file.id)}" checked></label>`
      : '';

    return `
      <div class="file-item ${rowClass}">
        ${checkbox}
        <div class="file-info">
          <strong>${escapeHtml(file.label || file.filename)}</strong>
          <span>${escapeHtml(file.modVersion || 'latest')} · ${formatBytes(file.size)} · ${escapeHtml(file.scanStatus)}${typeLabel}</span>
          ${versionBadge}
          ${file.description ? `<span class="file-desc">${escapeHtml(file.description)}</span>` : ''}
        </div>
        <div class="file-item-actions">
          ${renderFavoriteHeartBtn(mod, file.id)}
          <button class="btn primary install-btn" data-file-id="${escapeHtml(file.id)}">Установить</button>
        </div>
      </div>
    `;
  }).join('');

  const bundleIds = getBundleFileIds(mod);
  const filesToolbar = !installed && bundleInstall ? `
    <div class="files-toolbar">
      <label class="file-select-all">
        <input type="checkbox" id="selectAllModFiles" checked>
        Выбрать все (${bundleIds.length})
      </label>
      <button class="btn primary" id="installAllModFiles">Установить все файлы (${bundleIds.length})</button>
    </div>
  ` : '';

  const installHint = !installed && versionAlternatives ? `
    <p class="files-hint">Файлы для разных версий игры — установите только файл для ${escapeHtml(getVersionFilterLabel())}.</p>
  ` : !installed && bundleInstall ? `
    <p class="files-hint">Этот мод состоит из ${bundleIds.length} файлов — для работы обычно нужны все.</p>
  ` : '';

  const downloadInstructions = mod.downloadInstructions ? `
    <div class="detail-section install-instructions">
      <h3>Инструкция по установке</h3>
      <div class="markdown-body">${escapeHtml(stripMarkdown(mod.downloadInstructions))}</div>
    </div>
  ` : '';

  const externalLinks = (mod.externalLinks || []).map((link) => `
    <div class="file-item">
      <div class="file-info">
        <strong>${escapeHtml(link.label || 'External link')}</strong>
        <span>${escapeHtml(link.url)}</span>
      </div>
      <button class="btn ghost external-btn" data-url="${escapeHtml(link.url)}">Открыть</button>
    </div>
  `).join('');

  els.modDetail.innerHTML = `
    <div class="detail-hero">
      ${image}
      <div class="detail-content">
        <h2>${escapeHtml(mod.title)}</h2>
        <p class="summary">${escapeHtml(mod.summary || '')}</p>
        <div class="detail-stats">
          <span>${formatNumber(mod.downloadCount)} downloads</span>
          <span>${formatNumber(mod.viewCount)} views</span>
          <span>${escapeHtml(mod.author.displayName)}</span>
        </div>
        <div class="mod-meta">
          ${(mod.gameVersions || []).map((v) => `<span class="tag accent">${escapeHtml(v.name)}</span>`).join('')}
          ${mod.serverSide ? `<span class="tag">${escapeHtml(mod.serverSide.name)}</span>` : ''}
          ${installed ? `<span class="tag accent">${installed.enabled ? 'Установлен' : 'В архиве'}</span>` : ''}
          ${installed?.catalogLinked ? `<span class="tag accent">Каталог: ${escapeHtml(installed.catalogTitle || installed.catalogSlug)}</span>` : ''}
          ${installed?.catalogId ? `<span class="tag">ID: ${escapeHtml(installed.catalogId)}</span>` : ''}
          ${installed && !installed.catalogLinked ? `<span class="tag">Без привязки к каталогу</span>` : ''}
        </div>
      </div>
    </div>
    ${installedBar}
    ${installed && !installed.catalogLinked ? `
      <div class="detail-section">
        <button class="btn primary" id="openLinkCatalogBtn" data-folder="${escapeHtml(installed.folderName)}">Привязать к каталогу</button>
      </div>
    ` : ''}
    ${installed?.catalogLinked ? `
      <div class="detail-section">
        <button class="btn ghost" id="unlinkCatalogBtn" data-folder="${escapeHtml(installed.folderName)}">Отвязать от каталога</button>
      </div>
    ` : ''}
    ${downloadInstructions}
    <div class="detail-section">
      <h3>Файлы${modFiles.length ? ` (${modFiles.length})` : ''}</h3>
      ${installHint}
      ${filesToolbar}
      <div class="file-list">${files || '<div class="empty-state">Нет прямых файлов — только внешние ссылки</div>'}</div>
      ${externalLinks ? `<h3 style="margin-top:20px">Внешние ссылки</h3><div class="file-list">${externalLinks}</div>` : ''}
    </div>
    ${mod.description ? `<div class="detail-section"><h3>Описание</h3><div class="markdown-body">${escapeHtml(stripMarkdown(mod.description))}</div></div>` : ''}
  `;

  if (installed) {
    bindInstalledDetailActions(mod, installed, defaultFileId);
  } else {
    document.querySelectorAll('.install-btn').forEach((button) => {
      button.addEventListener('click', () => installMod(mod.slug, [button.dataset.fileId], mod.title));
    });

    bindMultiFileInstallActions(mod);
  }

  document.querySelectorAll('.external-btn').forEach((button) => {
    button.addEventListener('click', () => {
      if (window.electronAPI) {
        window.electronAPI.openExternal(button.dataset.url);
      } else {
        window.open(button.dataset.url, '_blank');
      }
    });
  });

  document.getElementById('openLinkCatalogBtn')?.addEventListener('click', (event) => {
    openLinkCatalogView(event.currentTarget.dataset.folder);
  });

  document.getElementById('unlinkCatalogBtn')?.addEventListener('click', async (event) => {
    await unlinkCatalog(event.currentTarget.dataset.folder);
    await refreshInstalledCache(false);
    renderModDetail(mod);
  });

  document.querySelectorAll('.favorite-heart-btn').forEach((button) => {
    button.addEventListener('click', (event) => {
      event.stopPropagation();
      toggleFavorite(mod, button.dataset.fileId || getDefaultFileId(mod));
    });
  });
}

function renderFavoriteHeartBtn(mod, fileId) {
  const active = isFavorite(mod.slug);
  return `
    <button
      class="btn icon-btn favorite-heart-btn ${active ? 'active' : ''}"
      type="button"
      data-file-id="${escapeHtml(fileId || '')}"
      title="${active ? 'Убрать из избранного' : 'В избранное'}"
      aria-label="${active ? 'Убрать из избранного' : 'В избранное'}"
    >${active ? '♥' : '♡'}</button>
  `;
}

function bindMultiFileInstallActions(mod) {
  const selectAll = document.getElementById('selectAllModFiles');
  const installAllBtn = document.getElementById('installAllModFiles');
  const checkboxes = () => [...document.querySelectorAll('.file-select-cb')];

  selectAll?.addEventListener('change', () => {
    checkboxes().forEach((cb) => {
      cb.checked = selectAll.checked;
    });
  });

  checkboxes().forEach((cb) => {
    cb.addEventListener('change', () => {
      if (!selectAll) return;
      const all = checkboxes();
      selectAll.checked = all.length > 0 && all.every((item) => item.checked);
      selectAll.indeterminate = all.some((item) => item.checked) && !selectAll.checked;
    });
  });

  installAllBtn?.addEventListener('click', () => {
    const ids = getSelectedModFileIds();
    if (!ids.length) {
      showToast('Выберите хотя бы один файл');
      return;
    }
    installMod(mod.slug, ids, mod.title);
  });
}

function getSelectedModFileIds() {
  return [...document.querySelectorAll('.file-select-cb:checked')]
    .map((cb) => cb.dataset.fileId)
    .filter(Boolean);
}

function renderInstalledActionsBar(mod, installed, defaultFileId) {
  const reinstallIds = getReinstallFileIds(mod);
  const versionText = installed.installedVersion
    ? `Установлено: v${installed.installedVersion}`
    : 'Установлено';
  const latestText = installed.latestVersion
    ? (installed.updateStatus === 'update-available'
      ? ` · в каталоге v${installed.latestVersion} (есть обновление)`
      : ` · в каталоге v${installed.latestVersion} (актуально)`)
    : '';

  const reinstallBtn = reinstallIds.length > 1
    ? `<button class="btn primary reinstall-mod-btn" data-file-ids="${escapeHtml(reinstallIds.join(','))}">Переустановить все (${reinstallIds.length})</button>`
    : defaultFileId
      ? `<button class="btn primary reinstall-mod-btn" data-file-id="${escapeHtml(defaultFileId)}">Переустановить</button>`
      : '';

  return `
    <div class="installed-actions-bar ${installed.enabled ? '' : 'archived'}">
      <span class="version-compare">${escapeHtml(versionText)}${escapeHtml(latestText)}</span>
      <div class="file-actions">
        ${renderFavoriteHeartBtn(mod, defaultFileId)}
        ${installed.enabled
          ? `<button class="btn ghost archive-mod-btn" data-folder="${escapeHtml(installed.folderName)}">Архивировать</button>`
          : `<button class="btn primary enable-mod-btn" data-folder="${escapeHtml(installed.folderName)}">Включить из архива</button>`}
        ${reinstallBtn}
      </div>
    </div>
  `;
}

function bindInstalledDetailActions(mod, installed, defaultFileId) {
  document.querySelector('.archive-mod-btn')?.addEventListener('click', async () => {
    await archiveMod(installed.folderName);
    await refreshInstalledCache();
    renderModDetail(mod);
  });

  document.querySelector('.enable-mod-btn')?.addEventListener('click', async () => {
    await enableMod(installed.folderName);
    await refreshInstalledCache();
    renderModDetail(mod);
  });

  document.querySelector('.reinstall-mod-btn')?.addEventListener('click', (event) => {
    const button = event.currentTarget;
    const fileIds = button.dataset.fileIds
      ? button.dataset.fileIds.split(',').filter(Boolean)
      : [button.dataset.fileId].filter(Boolean);

    if (fileIds.length) {
      installMod(mod.slug, fileIds, mod.title);
    }
  });
}

async function installMod(slug, fileIds, title) {
  const ids = (Array.isArray(fileIds) ? fileIds : [fileIds]).filter(Boolean);
  if (!ids.length) {
    showToast('Нет файлов для установки');
    return;
  }

  els.installModal.classList.remove('hidden');
  els.installModName.textContent = ids.length > 1 ? `${title} (${ids.length} файлов)` : title;
  els.installProgress.style.width = '0%';
  els.installStatus.textContent = 'Запуск установки...';
  els.closeInstallModal.classList.add('hidden');

  try {
    const success = await runInstallJob(slug, ids);
    els.closeInstallModal.classList.remove('hidden');
    if (!success) {
      // сообщение уже в installStatus
    }
  } catch (error) {
    els.installStatus.textContent = error.message;
    els.closeInstallModal.classList.remove('hidden');
  }
}

async function runInstallJob(slug, fileIds) {
  const ids = Array.isArray(fileIds) ? fileIds : [fileIds];
  const body = ids.length === 1
    ? { slug, fileId: ids[0] }
    : { slug, fileIds: ids };

  const result = await apiFetch('/api/mods/install', {
    method: 'POST',
    body: JSON.stringify(body),
    timeoutMs: 30000
  });

  if (!result?.jobId) {
    throw new Error('Не удалось запустить установку');
  }

  return pollInstallJob(result.jobId);
}

async function pollInstallJob(jobId) {
  return new Promise((resolve) => {
    const poll = async () => {
      let job;
      try {
        job = await apiFetch(`/api/downloads/${jobId}`);
      } catch (error) {
        els.installStatus.textContent = error.message;
        resolve(false);
        return;
      }

      if (!job) {
        els.installStatus.textContent = 'Задача установки не найдена';
        resolve(false);
        return;
      }

      els.installProgress.style.width = `${job.progress ?? 0}%`;
      els.installStatus.textContent = job.message || 'Установка...';

      if (job.state === 'completed') {
        showToast(`Установлено: ${job.result?.modName || 'mod'}`);
        await refreshInstalledCache(false);
        if (currentMod?.slug) {
          renderModDetail(currentMod);
        }
        if (document.getElementById('view-installed')?.classList.contains('active')) {
          loadInstalledModsGrid(true);
        }
        resolve(true);
        return;
      }

      if (job.state === 'failed') {
        els.installStatus.textContent = job.error || job.message || 'Установка не удалась';
        resolve(false);
        return;
      }

      setTimeout(poll, 700);
    };

    poll();
  });
}

let installedModsCache = [];
let installedCacheLoading = false;
let linkTargetFolder = null;
let favoritesCache = [];
const selectedFavorites = new Set();

const elsLink = {
  linkBackBtn: document.getElementById('linkBackBtn'),
  linkModSubtitle: document.getElementById('linkModSubtitle'),
  linkModInfo: document.getElementById('linkModInfo'),
  linkSearchInput: document.getElementById('linkSearchInput'),
  linkSearchBtn: document.getElementById('linkSearchBtn'),
  linkSuggestions: document.getElementById('linkSuggestions')
};

async function refreshInstalledCache(enrich = false) {
  if (installedCacheLoading) {
    return installedModsCache.length > 0;
  }

  installedCacheLoading = true;
  try {
    const qs = enrich ? '?enrich=true' : '';
    const mods = await apiFetch(`/api/installed${qs}`, { timeoutMs: enrich ? 90000 : 15000 });
    installedModsCache = (mods || []).map(normalizeInstalledMod);
    return true;
  } catch {
    return installedModsCache.length > 0;
  } finally {
    installedCacheLoading = false;
  }
}

function findInstalledMod(slug) {
  if (!slug) return null;
  return installedModsCache.find((mod) => mod.catalogSlug === slug || mod.catalogId === slug) || null;
}

function normalizeInstalledMod(mod) {
  if (!mod || typeof mod !== 'object') return mod;

  return {
    folderName: mod.folderName ?? mod.folder_name ?? mod.name ?? '',
    path: mod.path ?? '',
    enabled: mod.enabled ?? true,
    hasModInfo: mod.hasModInfo ?? mod.has_mod_info ?? false,
    displayName: mod.displayName ?? mod.display_name ?? mod.folderName ?? mod.name ?? '',
    installedVersion: mod.installedVersion ?? mod.installed_version ?? null,
    modAuthor: mod.modAuthor ?? mod.mod_author ?? null,
    modDescription: mod.modDescription ?? mod.mod_description ?? null,
    sizeBytes: mod.sizeBytes ?? mod.size_bytes ?? 0,
    installedAt: mod.installedAt ?? mod.installed_at ?? null,
    catalogId: mod.catalogId ?? mod.catalog_id ?? null,
    catalogSlug: mod.catalogSlug ?? mod.catalog_slug ?? null,
    catalogTitle: mod.catalogTitle ?? mod.catalog_title ?? null,
    catalogLinked: mod.catalogLinked ?? mod.catalog_linked ?? Boolean(mod.catalogSlug ?? mod.catalog_slug),
    thumbnailUrl: mod.thumbnailUrl ?? mod.thumbnail_url ?? null,
    latestVersion: mod.latestVersion ?? mod.latest_version ?? null,
    updateStatus: mod.updateStatus ?? mod.update_status ?? 'unknown',
    registrySource: mod.registrySource ?? mod.registry_source ?? 'manual'
  };
}

function installedToGridItem(mod) {
  const thumbUrl = mod.thumbnailUrl
    ? (mod.thumbnailUrl.startsWith('http') ? mod.thumbnailUrl : `${apiBase}${mod.thumbnailUrl}`)
    : null;

  const summaryParts = [];
  if (mod.installedVersion) summaryParts.push(`v${mod.installedVersion}`);
  if (mod.latestVersion && mod.updateStatus === 'update-available') {
    summaryParts.push(`→ v${mod.latestVersion} в каталоге`);
  }
  if (!mod.enabled) summaryParts.push('в архиве');

  return {
    slug: mod.catalogSlug || '',
    folderName: mod.folderName,
    title: mod.catalogTitle || mod.displayName,
    summary: summaryParts.join(' · ') || mod.modDescription?.slice(0, 120) || mod.folderName,
    thumbnail: thumbUrl ? { url: thumbUrl } : null,
    gameVersions: [],
    categories: [],
    downloadCount: 0,
    installedMeta: mod
  };
}

function getFilteredInstalledMods() {
  const query = installedQuery.trim().toLowerCase();

  return installedModsCache.filter((mod) => {
    if (!query) return true;
    const haystack = [
      mod.displayName,
      mod.folderName,
      mod.catalogTitle,
      mod.catalogSlug,
      mod.catalogId,
      mod.installedVersion
    ].filter(Boolean).join(' ').toLowerCase();
    return haystack.includes(query);
  });
}

async function loadInstalledModsGrid(forceRefresh = false) {
  els.installedGrid.innerHTML = '<div class="empty-state">Загрузка установленных модов...</div>';

  const online = await checkBackend();
  if (!online) {
    els.installedGrid.innerHTML = '<div class="empty-state">Backend не запущен</div>';
    return;
  }

  if (forceRefresh || !installedModsCache.length) {
    const ok = await refreshInstalledCache(false);
    if (!ok && !installedModsCache.length) {
      els.installedGrid.innerHTML = '<div class="empty-state">Не удалось загрузить список модов</div>';
      return;
    }
  }

  renderInstalledPage();

  if (forceRefresh) {
    refreshInstalledCache(true)
      .then(() => {
        if (document.getElementById('view-installed')?.classList.contains('active')) {
          renderInstalledPage();
        }
      })
      .catch(() => {});
  }
}

function renderInstalledPage() {
  const filtered = getFilteredInstalledMods();
  const linkedCount = filtered.filter((m) => m.catalogLinked).length;
  const pageSize = 24;
  const totalPages = Math.max(1, Math.ceil(filtered.length / pageSize));

  if (installedPage > totalPages) {
    installedPage = totalPages;
  }
  if (installedPage < 1) {
    installedPage = 1;
  }

  els.installedSummary.textContent = filtered.length
    ? `Всего: ${filtered.length} · с привязкой к каталогу: ${linkedCount}`
    : '';

  const pageItems = filtered
    .slice((installedPage - 1) * pageSize, installedPage * pageSize)
    .map(installedToGridItem);

  renderModsGrid(pageItems, filtered.length, els.installedGrid, true);
  els.installedPageInfo.textContent = filtered.length
    ? `Страница ${installedPage} из ${totalPages} (${filtered.length} модов)`
    : 'Пусто';
  els.installedPrevPage.disabled = installedPage <= 1;
  els.installedNextPage.disabled = installedPage >= totalPages;
}

async function archiveMod(folderName) {
  await apiFetch(`/api/installed/${encodeURIComponent(folderName)}/disable`, {
    method: 'POST',
    body: JSON.stringify({})
  });
  showToast('Мод архивирован (перенесён в DisabledMods)');
}

async function enableMod(folderName) {
  await apiFetch(`/api/installed/${encodeURIComponent(folderName)}/enable`, {
    method: 'POST',
    body: JSON.stringify({})
  });
  showToast('Мод включён из архива');
}

async function autoLinkAllMods() {
  els.autoLinkBtn.disabled = true;
  els.autoLinkBtn.textContent = 'Привязка...';

  try {
    const result = await apiFetch('/api/installed/link-all', { method: 'POST', body: JSON.stringify({}) });
    showToast(`Привязано модов: ${result.linked ?? 0}`);
    await loadInstalledModsGrid(true);
  } catch (error) {
    showToast(error.message);
  } finally {
    els.autoLinkBtn.disabled = false;
    els.autoLinkBtn.textContent = 'Привязать все к каталогу';
  }
}

async function openLinkCatalogView(folderName) {
  linkTargetFolder = folderName;
  const mod = installedModsCache.find((item) => item.folderName === folderName);
  showView('link');
  elsLink.linkModSubtitle.textContent = mod
    ? `Папка: ${mod.folderName} · ${mod.displayName}`
    : `Папка: ${folderName}`;
  elsLink.linkModInfo.textContent = 'Выберите мод из каталога — картинка, версия и обновления будут браться оттуда.';
  elsLink.linkSearchInput.value = mod?.displayName || mod?.folderName || folderName;
  elsLink.linkSuggestions.innerHTML = '<div class="empty-state">Загрузка подсказок...</div>';

  try {
    const suggestions = await apiFetch(
      `/api/installed/${encodeURIComponent(folderName)}/catalog/suggestions`
    );
    renderLinkSuggestions(suggestions, folderName);
  } catch (error) {
    elsLink.linkSuggestions.innerHTML = `<div class="empty-state">${escapeHtml(error.message)}</div>`;
  }
}

function renderLinkSuggestions(items, folderName) {
  const list = (items || []).map(normalizeModItem);

  if (!list.length) {
    elsLink.linkSuggestions.innerHTML = '<div class="empty-state">Совпадений не найдено — воспользуйтесь поиском выше</div>';
    return;
  }

  elsLink.linkSuggestions.innerHTML = list.map((item) => {
    const thumb = item.thumbnail?.url
      ? `<img src="${escapeHtml(item.thumbnail.url)}" alt="">`
      : '<div class="mod-thumb placeholder" style="width:64px;height:36px">7D</div>';

    return `
      <div class="link-suggestion">
        ${thumb}
        <div class="link-suggestion-info">
          <strong>${escapeHtml(item.title)}</strong>
          <span>${escapeHtml(item.currentVersion || 'версия ?')} · ${escapeHtml(item.slug)}</span>
        </div>
        <button class="btn primary link-pick-btn" data-slug="${escapeHtml(item.slug)}" data-folder="${escapeHtml(folderName)}">Привязать</button>
      </div>
    `;
  }).join('');

  elsLink.linkSuggestions.querySelectorAll('.link-pick-btn').forEach((button) => {
    button.addEventListener('click', () => linkCatalog(button.dataset.folder, button.dataset.slug));
  });
}

async function searchLinkCatalog() {
  if (!linkTargetFolder) return;

  const query = elsLink.linkSearchInput.value.trim();
  if (!query) return;

  elsLink.linkSuggestions.innerHTML = '<div class="empty-state">Поиск...</div>';

  try {
    const params = new URLSearchParams({ q: query, limit: '12', page: '1' });
    const version = getVersionFilter();
    if (version) params.set('gameVersion', version);

    const data = await apiFetch(`/api/mods?${params.toString()}`, { timeoutMs: 45000 });
    renderLinkSuggestions(data.items || [], linkTargetFolder);
  } catch (error) {
    elsLink.linkSuggestions.innerHTML = `<div class="empty-state">${escapeHtml(error.message)}</div>`;
  }
}

async function linkCatalog(folderName, slug) {
  try {
    await apiFetch(`/api/installed/${encodeURIComponent(folderName)}/catalog`, {
      method: 'PUT',
      body: JSON.stringify({ slug })
    });
    showToast('Мод привязан к каталогу');
    await refreshInstalledCache(true);

    showView('installed');
    await loadInstalledModsGrid(true);
  } catch (error) {
    showToast(error.message);
  }
}

async function unlinkCatalog(folderName) {
  await apiFetch(`/api/installed/${encodeURIComponent(folderName)}/catalog`, {
    method: 'DELETE'
  });
  showToast('Привязка к каталогу удалена');
}

async function refreshFavoritesCache() {
  try {
    const list = await apiFetch('/api/favorites');
    favoritesCache = (list || []).map(normalizeFavorite);
  } catch {
    favoritesCache = [];
  }
}

function normalizeFavorite(item) {
  if (!item || typeof item !== 'object') return item;

  return {
    slug: item.slug ?? '',
    title: item.title ?? item.slug ?? '',
    thumbnailUrl: item.thumbnailUrl ?? item.thumbnail_url ?? null,
    fileId: item.fileId ?? item.file_id ?? null,
    addedAt: item.addedAt ?? item.added_at ?? null
  };
}

function isFavorite(slug) {
  return favoritesCache.some((f) => f.slug === slug);
}

async function toggleFavorite(mod, fileId) {
  try {
    if (isFavorite(mod.slug)) {
      await apiFetch(`/api/favorites/${encodeURIComponent(mod.slug)}`, { method: 'DELETE' });
      showToast('Убрано из избранного');
    } else {
      await apiFetch('/api/favorites', {
        method: 'POST',
        body: JSON.stringify({
          slug: mod.slug,
          title: mod.title,
          thumbnailUrl: mod.thumbnail?.url || mod.featuredImage?.url,
          fileId: fileId || getDefaultFileId(mod)
        })
      });
      showToast('Добавлено в избранное');
    }
    await refreshFavoritesCache();
    renderModDetail(mod);
  } catch (error) {
    showToast(error.message);
  }
}

async function loadFavorites() {
  els.favoritesList.innerHTML = '<div class="empty-state">Загрузка избранного...</div>';
  await refreshFavoritesCache();
  selectedFavorites.clear();
  els.favoritesSelectAll.checked = false;
  renderFavoritesList();
}

function renderFavoritesList() {
  const count = favoritesCache.length;
  const selectedCount = selectedFavorites.size;

  els.favoritesSummary.textContent = count
    ? `Всего: ${count}${selectedCount ? ` · выбрано: ${selectedCount}` : ''}`
    : '';

  els.installAllFavorites.disabled = count === 0;
  els.installSelectedFavorites.disabled = selectedCount === 0;
  els.removeSelectedFavorites.disabled = selectedCount === 0;
  els.favoritesSelectAll.checked = count > 0 && selectedCount === count;

  if (!count) {
    els.favoritesList.innerHTML = '<div class="empty-state">Избранное пусто. Откройте мод в каталоге и нажмите «В избранное».</div>';
    return;
  }

  els.favoritesList.innerHTML = favoritesCache.map((fav) => {
    const selected = selectedFavorites.has(fav.slug);
    const thumb = fav.thumbnailUrl
      ? `<img class="favorite-thumb" src="${escapeHtml(fav.thumbnailUrl)}" alt="" loading="lazy">`
      : `<div class="favorite-thumb placeholder">${escapeHtml(fav.title.slice(0, 2).toUpperCase())}</div>`;
    const installed = findInstalledMod(fav.slug);

    return `
      <div class="favorite-item ${selected ? 'selected' : ''}" data-slug="${escapeHtml(fav.slug)}">
        <input type="checkbox" class="favorite-check" data-slug="${escapeHtml(fav.slug)}" ${selected ? 'checked' : ''}>
        ${thumb}
        <div class="favorite-info">
          <h3 class="favorite-open" data-slug="${escapeHtml(fav.slug)}">${escapeHtml(fav.title)}</h3>
          <p>${installed ? 'Уже установлен' : 'Готов к установке'} · ${escapeHtml(fav.slug)}</p>
        </div>
        <div class="favorite-item-actions">
          ${fav.fileId && !installed
            ? `<button class="btn primary favorite-install-one" data-slug="${escapeHtml(fav.slug)}" data-file-id="${escapeHtml(fav.fileId)}">Установить</button>`
            : ''}
          ${installed
            ? `<button class="btn ghost favorite-open" data-slug="${escapeHtml(fav.slug)}">Открыть</button>`
            : ''}
          <button class="btn ghost favorite-remove-one" data-slug="${escapeHtml(fav.slug)}">Удалить</button>
        </div>
      </div>
    `;
  }).join('');

  els.favoritesList.querySelectorAll('.favorite-check').forEach((input) => {
    input.addEventListener('change', () => {
      if (input.checked) selectedFavorites.add(input.dataset.slug);
      else selectedFavorites.delete(input.dataset.slug);
      renderFavoritesList();
    });
  });

  els.favoritesList.querySelectorAll('.favorite-open').forEach((el) => {
    el.addEventListener('click', () => openModDetail(el.dataset.slug));
  });

  els.favoritesList.querySelectorAll('.favorite-install-one').forEach((button) => {
    button.addEventListener('click', (event) => {
      event.stopPropagation();
      const fav = favoritesCache.find((f) => f.slug === button.dataset.slug);
      if (fav) installFavoritesBatch([fav]);
    });
  });

  els.favoritesList.querySelectorAll('.favorite-remove-one').forEach((button) => {
    button.addEventListener('click', async (event) => {
      event.stopPropagation();
      await removeFavorites([button.dataset.slug]);
    });
  });

  els.favoritesList.querySelectorAll('img.favorite-thumb').forEach((img) => {
    img.addEventListener('error', () => {
      const placeholder = document.createElement('div');
      placeholder.className = 'favorite-thumb placeholder';
      placeholder.textContent = '7D';
      img.replaceWith(placeholder);
    }, { once: true });
  });
}

async function removeFavorites(slugs) {
  if (!slugs.length) return;

  try {
    await apiFetch('/api/favorites/remove', {
      method: 'POST',
      body: JSON.stringify({ slugs })
    });
    slugs.forEach((slug) => selectedFavorites.delete(slug));
    showToast(`Удалено из избранного: ${slugs.length}`);
    await refreshFavoritesCache();
    renderFavoritesList();
    if (currentMod && slugs.includes(currentMod.slug)) {
      renderModDetail(currentMod);
    }
  } catch (error) {
    showToast(error.message);
  }
}

async function removeSelectedFavorites() {
  const slugs = [...selectedFavorites];
  await removeFavorites(slugs);
}

async function installFavoritesBatch(items) {
  const queue = items.filter((fav) => fav.fileId && !findInstalledMod(fav.slug));
  if (!queue.length) {
    showToast('Нечего устанавливать — моды уже установлены или без файла');
    return;
  }

  els.installModal.classList.remove('hidden');
  els.closeInstallModal.classList.add('hidden');

  let installed = 0;
  let failed = 0;

  for (let i = 0; i < queue.length; i += 1) {
    const fav = queue[i];
    els.installModName.textContent = `${fav.title} (${i + 1} из ${queue.length})`;
    els.installProgress.style.width = '0%';
    els.installStatus.textContent = 'Запуск установки...';

    try {
      const ok = await runInstallJob(fav.slug, fav.fileId);
      if (ok) installed += 1;
      else failed += 1;
    } catch (error) {
      els.installStatus.textContent = error.message;
      failed += 1;
    }
  }

  els.installStatus.textContent = `Готово: установлено ${installed}, ошибок ${failed}`;
  els.installProgress.style.width = '100%';
  els.closeInstallModal.classList.remove('hidden');
  await refreshInstalledCache(false);

  if (document.getElementById('view-favorites')?.classList.contains('active')) {
    renderFavoritesList();
  }
}

function showToast(message) {
  els.toast.textContent = message;
  els.toast.classList.remove('hidden');
  setTimeout(() => els.toast.classList.add('hidden'), 3200);
}

function formatBytes(bytes) {
  if (!bytes) return '0 B';
  const units = ['B', 'KB', 'MB', 'GB'];
  let size = bytes;
  let unit = 0;
  while (size >= 1024 && unit < units.length - 1) {
    size /= 1024;
    unit += 1;
  }
  return `${size.toFixed(size >= 10 ? 0 : 1)} ${units[unit]}`;
}

function formatNumber(value) {
  return new Intl.NumberFormat('ru-RU').format(value || 0);
}

function escapeHtml(value) {
  return String(value ?? '')
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;');
}

function stripMarkdown(text) {
  return text
    .replace(/\*\*(.*?)\*\*/g, '$1')
    .replace(/`(.*?)`/g, '$1')
    .replace(/^#+\s+/gm, '');
}

init().catch((error) => {
  els.modsGrid.innerHTML = `<div class="empty-state">Ошибка запуска: ${escapeHtml(error.message)}</div>`;
  setBackendStatus(false);
  showRetryButton(true);
});
