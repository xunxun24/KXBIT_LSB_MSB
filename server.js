/**
 * KXBIT Platform — Node.js MVC Backend & View Server Entry Point
 * Architecture:
 *   - Models:      mvc/models/ (BitEngineModel, MkvEbmlModel, MkvFfv1Model)
 *   - Views:       index.html, mvc/views/style.css
 *   - Controllers: mvc/controllers/backend/ & mvc/controllers/frontend/
 *   - Routes:      mvc/routes/apiRoutes.js
 *
 * Run: npm start  (or: node server.js)
 */
'use strict';

const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const { handleApiRoute } = require('./mvc/routes/apiRoutes.js');

const ROOT_DIR = __dirname;
const HOST = process.env.HOST || '0.0.0.0';
const PORT = parseInt(process.env.PORT || '3000', 10);

const MIME_TYPES = {
  '.html': 'text/html; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.js': 'application/javascript; charset=utf-8',
  '.mjs': 'application/javascript; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.jpeg': 'image/jpeg',
  '.webp': 'image/webp',
  '.svg': 'image/svg+xml',
  '.ico': 'image/x-icon',
  '.wasm': 'application/wasm',
  '.mkv': 'video/x-matroska',
  '.kxv': 'application/octet-stream'
};

function createKxbitServer() {
  return http.createServer(async (req, res) => {
    // Cross-Origin Isolation headers matching Cloudflare Pages (_headers) and Vercel (vercel.json)
    res.setHeader('Cross-Origin-Opener-Policy', 'same-origin');
    res.setHeader('Cross-Origin-Embedder-Policy', 'credentialless');

    try {
      const urlObj = new URL(req.url, `http://${req.headers.host || 'localhost'}`);
      const pathname = decodeURIComponent(urlObj.pathname);

      // 1. Backend MVC API Routes (/api/*)
      const handled = await handleApiRoute(req, res, pathname);
      if (handled) return;

      // 2. Frontend View & Static MVC Assets
      const relPath = (pathname === '/' || pathname === '') ? 'index.html' : pathname.replace(/^\/+/, '');
      const fullPath = path.resolve(ROOT_DIR, relPath);

      // Prevent directory traversal outside workspace root or into node_modules
      if (!fullPath.startsWith(ROOT_DIR) || relPath.startsWith('node_modules')) {
        res.writeHead(403, { 'Content-Type': 'text/plain; charset=utf-8' });
        res.end('Forbidden');
        return;
      }

      if (!fs.existsSync(fullPath) || !fs.statSync(fullPath).isFile()) {
        res.writeHead(404, { 'Content-Type': 'text/plain; charset=utf-8' });
        res.end('Not Found');
        return;
      }

      const ext = path.extname(fullPath).toLowerCase();
      res.writeHead(200, { 'Content-Type': MIME_TYPES[ext] || 'application/octet-stream' });
      fs.createReadStream(fullPath).pipe(res);
    } catch (err) {
      res.writeHead(500, { 'Content-Type': 'application/json; charset=utf-8' });
      res.end(JSON.stringify({ error: err.message || 'Internal Server Error' }));
    }
  });
}

if (require.main === module) {
  const server = createKxbitServer();
  server.listen(PORT, HOST, () => {
    console.log(`KXBIT MVC Server running at http://${HOST}:${PORT}`);
    console.log(`  View:        http://localhost:${PORT}/`);
    console.log(`  API Health:  http://localhost:${PORT}/api/health`);
  });
}

module.exports = { createKxbitServer };
