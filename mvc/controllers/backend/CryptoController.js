/**
 * MVC CONTROLLER LAYER (Backend) — CryptoController
 * Handles POST /api/validate/config using BitEngineModel.
 */
'use strict';

const { getBitEngineModel } = require('../../models/BackendModelLoader.js');

function validateStageConfig(req, res, rawBody) {
  try {
    const body = rawBody && rawBody.length > 0 ? JSON.parse(rawBody.toString('utf8')) : {};
    const BitEngine = getBitEngineModel();
    const normalized = BitEngine.normalizeStageConfig(body);
    res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' });
    res.end(JSON.stringify({ valid: true, stageConfig: normalized }));
  } catch (err) {
    res.writeHead(400, { 'Content-Type': 'application/json; charset=utf-8' });
    res.end(JSON.stringify({ valid: false, error: err.message || 'Invalid stage configuration.' }));
  }
}

module.exports = { validateStageConfig };
