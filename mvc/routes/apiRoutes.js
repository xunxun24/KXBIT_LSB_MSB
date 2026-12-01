/**
 * MVC ROUTER LAYER — Backend API Routes
 * Maps HTTP REST routes to Backend Controllers.
 */
'use strict';

const HealthController = require('../controllers/backend/HealthController.js');
const CryptoController = require('../controllers/backend/CryptoController.js');
const InspectController = require('../controllers/backend/InspectController.js');

const MAX_BODY_BYTES = 50 * 1024 * 1024; // 50 MB safety cap

function readRequestBody(req) {
  return new Promise((resolve, reject) => {
    const chunks = [];
    let total = 0;
    req.on('data', (chunk) => {
      total += chunk.length;
      if (total > MAX_BODY_BYTES) {
        reject(new Error('Request payload exceeds 50 MB limit.'));
        req.destroy();
        return;
      }
      chunks.push(chunk);
    });
    req.on('end', () => resolve(Buffer.concat(chunks)));
    req.on('error', reject);
  });
}

async function handleApiRoute(req, res, pathname) {
  if (req.method === 'GET' && pathname === '/api/health') {
    HealthController.getHealth(req, res);
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/validate/config') {
    const body = await readRequestBody(req);
    CryptoController.validateStageConfig(req, res, body);
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/inspect/png') {
    const body = await readRequestBody(req);
    await InspectController.inspectPng(req, res, body);
    return true;
  }

  if (req.method === 'POST' && pathname === '/api/inspect/mkv') {
    const body = await readRequestBody(req);
    await InspectController.inspectMkv(req, res, body);
    return true;
  }

  if (pathname.startsWith('/api/')) {
    res.writeHead(404, { 'Content-Type': 'application/json; charset=utf-8' });
    res.end(JSON.stringify({ error: `API endpoint not found: ${req.method} ${pathname}` }));
    return true;
  }

  return false;
}

module.exports = { handleApiRoute };
