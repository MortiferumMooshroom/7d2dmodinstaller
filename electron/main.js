const { app, BrowserWindow, ipcMain, shell, dialog } = require('electron');
const path = require('path');
const http = require('http');
const fs = require('fs');
const { spawn, execSync } = require('child_process');

const API_PORT = 17891;
const API_BASE = `http://127.0.0.1:${API_PORT}`;

let mainWindow;
let backendProcess;
let backendStartedByUs = false;

function freePort() {
  if (process.platform !== 'win32') {
    return;
  }

  try {
    const output = execSync(`netstat -ano | findstr :${API_PORT}`, { encoding: 'utf8' });
    const pids = new Set();

    for (const line of output.split('\n')) {
      const match = line.trim().match(/\s(\d+)\s*$/);
      if (match) {
        pids.add(match[1]);
      }
    }

    for (const pid of pids) {
      try {
        execSync(`taskkill /PID ${pid} /F`, { stdio: 'ignore' });
      } catch {
        // ignore
      }
    }
  } catch {
    // port already free
  }
}

function checkBackendHealth() {
  return new Promise((resolve) => {
    const req = http.get(`${API_BASE}/api/health`, (res) => {
      res.resume();
      resolve(res.statusCode === 200);
    });

    req.on('error', () => resolve(false));
    req.setTimeout(2000, () => {
      req.destroy();
      resolve(false);
    });
  });
}

function httpApiRequest(apiPath, method = 'GET', body, timeoutMs = 45000) {
  return new Promise((resolve, reject) => {
    const url = new URL(`${API_BASE}${apiPath}`);
    const payload = body !== undefined ? JSON.stringify(body) : null;

    const req = http.request(
      {
        hostname: url.hostname,
        port: url.port,
        path: `${url.pathname}${url.search}`,
        method,
        headers: {
          Accept: 'application/json',
          'Content-Type': 'application/json',
          ...(payload ? { 'Content-Length': Buffer.byteLength(payload) } : {})
        },
        timeout: timeoutMs
      },
      (res) => {
        let text = '';
        res.setEncoding('utf8');
        res.on('data', (chunk) => {
          text += chunk;
        });
        res.on('end', () => {
          resolve({
            ok: res.statusCode >= 200 && res.statusCode < 300,
            status: res.statusCode,
            body: text
          });
        });
      }
    );

    req.on('error', (error) => reject(error));
    req.on('timeout', () => {
      req.destroy();
      reject(new Error('Request timeout'));
    });

    if (payload) {
      req.write(payload);
    }
    req.end();
  });
}

function startBackend() {
  const projectPath = path.join(__dirname, '..', 'backend', 'ModManager.Api');
  const dllPath = path.join(projectPath, 'bin', 'Debug', 'net8.0', 'ModManager.Api.dll');

  const useDll = fs.existsSync(dllPath);
  const args = useDll
    ? [dllPath, '--urls', `http://127.0.0.1:${API_PORT}`]
    : ['run', '--project', projectPath, '--urls', `http://127.0.0.1:${API_PORT}`];

  backendProcess = spawn('dotnet', args, {
    cwd: projectPath,
    windowsHide: true,
    stdio: ['ignore', 'pipe', 'pipe'],
    env: { ...process.env, ASPNETCORE_ENVIRONMENT: 'Production' }
  });

  backendStartedByUs = true;

  backendProcess.stdout.on('data', (data) => {
    console.log(`[backend] ${data.toString().trim()}`);
  });

  backendProcess.stderr.on('data', (data) => {
    console.error(`[backend] ${data.toString().trim()}`);
  });

  backendProcess.on('exit', (code) => {
    console.log(`Backend exited with code ${code}`);
    backendStartedByUs = false;
  });
}

async function warmupBackend() {
  try {
    const result = await httpApiRequest('/api/mods?page=1&limit=24&gameVersion=v3', 'GET', undefined, 60000);
    return result.ok;
  } catch (error) {
    console.error('Warmup failed:', error.message);
    return false;
  }
}

async function ensureBackend() {
  freePort();
  await new Promise((resolve) => setTimeout(resolve, 500));

  startBackend();

  for (let attempt = 0; attempt < 80; attempt += 1) {
    if (await checkBackendHealth()) {
      break;
    }
    await new Promise((resolve) => setTimeout(resolve, 500));
  }

  if (!(await checkBackendHealth())) {
    return false;
  }

  return warmupBackend();
}

function createWindow(backendReady) {
  mainWindow = new BrowserWindow({
    width: 1280,
    height: 860,
    minWidth: 1024,
    minHeight: 720,
    backgroundColor: '#0b0d12',
    autoHideMenuBar: true,
    show: false,
    webPreferences: {
      preload: path.join(__dirname, 'preload.js'),
      contextIsolation: true,
      nodeIntegration: false
    }
  });

  mainWindow.once('ready-to-show', () => {
    mainWindow.show();
  });

  mainWindow.loadFile(path.join(__dirname, '..', 'renderer', 'index.html'));
}

ipcMain.handle('get-api-base', () => API_BASE);

ipcMain.handle('pick-folder', async () => {
  const window = BrowserWindow.getFocusedWindow() ?? mainWindow;
  const result = await dialog.showOpenDialog(window, {
    properties: ['openDirectory'],
    title: 'Выберите папку 7 Days to Die'
  });

  if (result.canceled || result.filePaths.length === 0) {
    return null;
  }

  return result.filePaths[0];
});

ipcMain.handle('open-external', (_event, url) => {
  shell.openExternal(url);
});

ipcMain.handle('api-request', async (_event, payload) => {
  const { path: apiPath, method = 'GET', body, timeoutMs = 45000 } = payload ?? {};

  try {
    return await httpApiRequest(apiPath, method, body, timeoutMs);
  } catch (error) {
    return {
      ok: false,
      status: 0,
      body: String(error.message || error)
    };
  }
});

ipcMain.handle('retry-backend', async () => {
  if (backendStartedByUs && backendProcess && !backendProcess.killed) {
    backendProcess.kill();
  }

  const ready = await ensureBackend();
  return { ready, apiBase: API_BASE };
});

app.whenReady().then(async () => {
  const backendReady = await ensureBackend();
  createWindow(backendReady);

  if (!backendReady) {
    console.error('Backend failed to start — UI opened in offline mode.');
  }
});

app.on('window-all-closed', () => {
  if (process.platform !== 'darwin') {
    app.quit();
  }
});

app.on('before-quit', () => {
  if (backendStartedByUs && backendProcess && !backendProcess.killed) {
    backendProcess.kill();
  }
});

app.on('activate', async () => {
  if (BrowserWindow.getAllWindows().length === 0) {
    const backendReady = await ensureBackend();
    createWindow(backendReady);
  }
});
