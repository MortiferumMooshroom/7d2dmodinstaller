const { contextBridge, ipcRenderer } = require('electron');

contextBridge.exposeInMainWorld('electronAPI', {
  getApiBase: () => ipcRenderer.invoke('get-api-base'),
  openExternal: (url) => ipcRenderer.invoke('open-external', url),
  retryBackend: () => ipcRenderer.invoke('retry-backend'),
  apiRequest: (path, options) => ipcRenderer.invoke('api-request', { path, ...options }),
  pickFolder: () => ipcRenderer.invoke('pick-folder'),
  onBackendStatus: (callback) => {
    ipcRenderer.on('backend-status', (_event, payload) => callback(payload));
  }
});
