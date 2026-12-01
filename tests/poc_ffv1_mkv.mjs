/**
 * Phase 1 & 2 Proof of Concept:
 * Verify @ffmpeg/core@0.12.10 WASM supports:
 *   - FFV1 v3 (`-c:v ffv1 -level 3 -pix_fmt bgr0`)
 *   - Matroska (`.mkv`) muxer & demuxer
 *   - Exact 0-bit-diff RGB round-trip (Test A)
 *   - Native Matroska attachment embedding (`-attach kxbit_metadata.bin`) & extraction
 *   - Pure-JS MkvEBML parsing & byte-exact attachment extraction
 */
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
if (typeof globalThis.self === 'undefined') globalThis.self = globalThis;
if (typeof globalThis.self.location === 'undefined') globalThis.self.location = { href: 'http://localhost/' };
import createFFmpegCore from '../node_modules/@ffmpeg/core/dist/esm/ffmpeg-core.js';
import MkvEBML from '../mvc/models/MkvEbmlModel.js';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const wasmPath = path.join(__dirname, '..', 'node_modules', '@ffmpeg', 'core', 'dist', 'esm', 'ffmpeg-core.wasm');

async function runPoC() {
  console.log('=== Phase 1 & 2 PoC: @ffmpeg/core@0.12.10 WASM FFV1 + MKV Attachments ===');
  const logs = [];
  const core = await createFFmpegCore({
    wasmBinary: fs.readFileSync(wasmPath)
  });
  core.setLogger(({ message }) => logs.push(message));

  // 1. Check FFV1 encoder & supported pixel formats
  logs.length = 0;
  core.exec('-hide_banner', '-h', 'encoder=ffv1');
  const ffv1Help = logs.join('\n');
  const pixFmtLine = ffv1Help.split('\n').find(l => l.includes('Supported pixel formats')) || '';
  console.log('FFV1 Encoder Info:', pixFmtLine.trim());
  assert.ok(pixFmtLine.includes('bgr0'), 'FFV1 encoder must support bgr0');

  // 2. Build 15 synthetic 8-bit RGB24 frames (1s @ 15 FPS, 160x120) with high-entropy scrambled pixels
  const W = 160, H = 120, N = 15, FPS = 15;
  const frameBytes = W * H * 3;
  const rawRgbIn = new Uint8Array(N * frameBytes);
  for (let i = 0; i < rawRgbIn.length; i++) {
    rawRgbIn[i] = ((i * 73) ^ (i >> 3) ^ 0xA5) & 0xFF;
  }

  core.FS.writeFile('/in.rgb', rawRgbIn);

  // 3. Encode with FFV1 v3 + bgr0 + lightweight KXBIT tag + native Matroska attachment
  const fakeMeta = new Uint8Array(512);
  for (let i = 0; i < fakeMeta.length; i++) fakeMeta[i] = (i * 19 + 7) & 0xFF;
  core.FS.writeFile('/kxbit_metadata.bin', fakeMeta);

  const tEnc0 = performance.now();
  const encRet = core.exec(
    '-hide_banner', '-y',
    '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-s', `${W}x${H}`, '-r', String(FPS), '-i', '/in.rgb',
    '-c:v', 'ffv1', '-level', '3', '-g', '1', '-slicecrc', '1', '-pix_fmt', 'bgr0',
    '-metadata', 'KXBIT_FORMAT=KXBITMKV_v1',
    '-attach', '/kxbit_metadata.bin',
    '-metadata:s:t:0', 'mimetype=application/octet-stream',
    '-metadata:s:t:0', 'filename=kxbit_metadata.bin',
    '-f', 'matroska', '/out.mkv'
  );
  const encMs = performance.now() - tEnc0;
  assert.equal(encRet, 0, `FFV1 MKV encode failed (code ${encRet}): ${logs.slice(-15).join('\n')}`);
  const mkvBytes = core.FS.readFile('/out.mkv');
  console.log(`✅ FFV1 v3 (bgr0) MKV Encoded: ${N} frames (${W}x${H} @ ${FPS} FPS) -> ${mkvBytes.byteLength} bytes in ${encMs.toFixed(1)} ms`);

  // 4. Parse MKV with pure-JS MkvEBML & verify native attachment + tag
  const parsed = MkvEBML.parseMKV(mkvBytes);
  console.log(`✅ Pure-JS EBML Parsed: codec=${parsed.videoTrack?.codecId}, ${parsed.videoTrack?.width}x${parsed.videoTrack?.height}, frames=${parsed.frameCount}, attachments=${parsed.attachments.length}, tags=${parsed.tags.length}`);
  assert.ok(parsed.kxbitAttachment, 'MkvEBML must find kxbit_metadata.bin attachment');
  assert.equal(parsed.kxbitAttachment.dataSize, fakeMeta.byteLength, 'Attachment length must match exactly');
  for (let i = 0; i < fakeMeta.length; i++) {
    assert.equal(parsed.kxbitAttachment.data[i], fakeMeta[i], `Attachment byte ${i} mismatch`);
  }
  console.log('✅ Pure-JS MkvEBML extracted kxbit_metadata.bin byte-for-byte identical (0 diff bytes)');

  // 5. Decode FFV1 MKV back to raw rgb24 and compare EVERY SINGLE BYTE (Test A)
  const tDec0 = performance.now();
  const decRet = core.exec(
    '-hide_banner', '-y',
    '-i', '/out.mkv',
    '-map', '0:v:0',
    '-vsync', '0',
    '-f', 'rawvideo', '-pix_fmt', 'rgb24', '/decoded.rgb'
  );
  const decMs = performance.now() - tDec0;
  assert.equal(decRet, 0, `FFV1 MKV decode failed (code ${decRet})`);
  const rawRgbOut = core.FS.readFile('/decoded.rgb');
  assert.equal(rawRgbOut.byteLength, rawRgbIn.byteLength, `Decoded byte length mismatch: ${rawRgbOut.byteLength} vs ${rawRgbIn.byteLength}`);

  let diffBytes = 0;
  for (let i = 0; i < rawRgbIn.length; i++) {
    if (rawRgbIn[i] !== rawRgbOut[i]) diffBytes++;
  }
  assert.equal(diffBytes, 0, `Test A FAILED: ${diffBytes} RGB bytes differed after FFV1 round-trip!`);
  console.log(`✅ TEST A PASSED: 0 differing pixels, 0 differing bits, MSE = 0, PSNR = ∞ (decoded in ${decMs.toFixed(1)} ms)`);
}

runPoC().catch(err => {
  console.error('❌ PoC failed:', err);
  process.exit(1);
});
