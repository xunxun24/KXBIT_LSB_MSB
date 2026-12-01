/**
 * MVC CONTROLLER LAYER (Backend) — InspectController
 * Read-only binary inspection endpoints for PNG (msBX) and MKV (FFV1 + kxbit_metadata.bin).
 */
'use strict';

const { getBitEngineModel, MkvEBML } = require('../../models/BackendModelLoader.js');

async function inspectPng(req, res, rawBody) {
  try {
    if (!rawBody || rawBody.length < 8) {
      res.writeHead(400, { 'Content-Type': 'application/json; charset=utf-8' });
      res.end(JSON.stringify({ valid: false, error: 'Empty or invalid PNG payload.' }));
      return;
    }
    const BitEngine = getBitEngineModel();
    const inspected = await BitEngine.inspectEncryptedPNG(new Uint8Array(rawBody));
    res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' });
    res.end(JSON.stringify({
      valid: true,
      format: 'PNG',
      width: inspected.metadata.width,
      height: inspected.metadata.height,
      chunkType: inspected.metadata.chunkDisplay || inspected.metadata.chunkType,
      metaVersion: inspected.metadata.metaVersion,
      scope: inspected.metadata.scope,
      keyType: inspected.metadata.keyType,
      k: inspected.metadata.k,
      stageConfig: inspected.metadata.stageConfig
    }));
  } catch (err) {
    res.writeHead(400, { 'Content-Type': 'application/json; charset=utf-8' });
    res.end(JSON.stringify({ valid: false, error: err.message || 'PNG inspection failed.' }));
  }
}

async function inspectMkv(req, res, rawBody) {
  try {
    if (!rawBody || rawBody.length < 4) {
      res.writeHead(400, { 'Content-Type': 'application/json; charset=utf-8' });
      res.end(JSON.stringify({ valid: false, error: 'Empty or invalid MKV payload.' }));
      return;
    }
    const bytes = new Uint8Array(rawBody);
    const parsed = MkvEBML.parseMKV(bytes);
    let kxbitMeta = null;
    if (parsed.kxbitAttachment && parsed.kxbitAttachment.data) {
      const BitEngine = getBitEngineModel();
      const dec = await MkvEBML.decodeKxbitMkvMetadata(BitEngine, parsed.kxbitAttachment.data);
      kxbitMeta = dec.configObj;
    }
    res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' });
    res.end(JSON.stringify({
      valid: true,
      format: 'MKV',
      totalBytes: parsed.totalBytes,
      videoTrack: parsed.videoTrack,
      audioTrack: parsed.audioTrack,
      frameCount: parsed.frameCount,
      tags: parsed.tags,
      spaceUsage: parsed.spaceUsage,
      hasKxbitMetadata: !!kxbitMeta,
      kxbitMetadata: kxbitMeta
    }));
  } catch (err) {
    res.writeHead(400, { 'Content-Type': 'application/json; charset=utf-8' });
    res.end(JSON.stringify({ valid: false, error: err.message || 'MKV inspection failed.' }));
  }
}

module.exports = { inspectPng, inspectMkv };
