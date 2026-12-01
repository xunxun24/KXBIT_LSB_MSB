/**
 * MVC CONTROLLER LAYER (Backend) — HealthController
 * Handles GET /api/health
 */
'use strict';

function getHealth(req, res) {
  const payload = {
    status: 'ok',
    service: 'KXBIT Platform Backend',
    architecture: 'MVC (Model-View-Controller)',
    supportedFormats: [
      'Self-Describing Encrypted PNG (msBX v2 / legacy msBx)',
      'Self-Describing Encrypted MKV (FFV1 v3 bgr0 + kxbit_metadata.bin)',
      'Legacy Self-Describing Encrypted Video (.kxv v1/v2)'
    ],
    privacyMode: 'Client-side encryption & key derivation (keys never stored on server)',
    timestamp: new Date().toISOString()
  };
  res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' });
  res.end(JSON.stringify(payload, null, 2));
}

module.exports = { getHealth };
