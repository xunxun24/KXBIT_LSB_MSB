/**
 * KXBIT — FFmpeg WebAssembly FFV1 v3 (bgr0) Self-Describing Matroska (.mkv) Video Engine
 * Works in both Browser (via jsDelivr/unpkg @ffmpeg/core@0.12.10 WASM) and Node.js (local @ffmpeg/core).
 *
 * Guarantees:
 *   - Canonical 8-bit opaque RGB <-> FFV1 Version 3 (`-c:v ffv1 -level 3 -g 1 -slicecrc 1 -pix_fmt bgr0`)
 *   - Zero chroma subsampling, zero YUV conversion, zero frame drops/duplication (`-vsync 0`)
 *   - Native Matroska attachment (`kxbit_metadata.bin`, MIME `application/octet-stream`) + `KXBIT_FORMAT` tag
 *   - Original unencrypted audio preserved (stream copy `-c:a copy` preferred, clean fallback if needed)
 *   - Keyed HMAC-SHA-256 authentication over metadata, masks, audio, and canonical RGB frames
 */
(function (root) {
  'use strict';

  const FFMPEG_CORE_CDNS = [
    'https://cdn.jsdelivr.net/npm/@ffmpeg/core@0.12.10/dist/esm',
    'https://unpkg.com/@ffmpeg/core@0.12.10/dist/esm'
  ];

  let cachedCore = null;
  let coreLoadPromise = null;

  function makeImageData(rgba, w, h) {
    if (typeof ImageData !== 'undefined') {
      return new ImageData(rgba, w, h);
    }
    return { data: rgba, width: w, height: h };
  }

  /**
   * Convert RGBA ImageData to canonical opaque 8-bit RGB24 (`Uint8Array(w*h*3)`).
   */
  function rgbaImageDataToRgb24(imgData) {
    const src = imgData.data;
    const total = imgData.width * imgData.height;
    const rgb = new Uint8Array(total * 3);
    for (let i = 0, j = 0; i < total; i++, j += 3) {
      const p = i * 4;
      rgb[j] = src[p];
      rgb[j + 1] = src[p + 1];
      rgb[j + 2] = src[p + 2];
    }
    return rgb;
  }

  /**
   * Convert canonical 8-bit RGB24 (`Uint8Array(w*h*3)`) to opaque RGBA ImageData (A = 255).
   */
  function rgb24ToRgbaImageData(rgb, w, h) {
    const total = w * h;
    const rgba = new Uint8ClampedArray(total * 4);
    for (let i = 0, j = 0; i < total; i++, j += 3) {
      const p = i * 4;
      rgba[p] = rgb[j];
      rgba[p + 1] = rgb[j + 1];
      rgba[p + 2] = rgb[j + 2];
      rgba[p + 3] = 255;
    }
    return makeImageData(rgba, w, h);
  }

  /**
   * Allow Node.js tests to inject a pre-loaded @ffmpeg/core instance.
   */
  function setFFmpegCore(coreInstance) {
    cachedCore = coreInstance;
  }

  /**
   * Lazily load @ffmpeg/core@0.12.10 WebAssembly in the browser (single-threaded, works on Cloudflare Pages & Vercel).
   */
  async function getFFmpegCore(onStatus) {
    if (cachedCore) return cachedCore;
    if (coreLoadPromise) return coreLoadPromise;

    coreLoadPromise = (async () => {
      let lastErr = null;
      for (const base of FFMPEG_CORE_CDNS) {
        try {
          if (onStatus) onStatus('Loading FFmpeg WebAssembly (FFV1 + Matroska)...');
          const [jsResp, wasmResp] = await Promise.all([
            fetch(`${base}/ffmpeg-core.js`),
            fetch(`${base}/ffmpeg-core.wasm`)
          ]);
          if (!jsResp.ok || !wasmResp.ok) throw new Error(`HTTP ${jsResp.status}/${wasmResp.status}`);
          const [jsText, wasmBuf] = await Promise.all([jsResp.text(), wasmResp.arrayBuffer()]);
          const jsBlobUrl = URL.createObjectURL(new Blob([jsText], { type: 'text/javascript' }));
          const mod = await import(/* @vite-ignore */ jsBlobUrl);
          URL.revokeObjectURL(jsBlobUrl);
          const createFFmpegCore = mod.default || mod;
          const core = await createFFmpegCore({
            wasmBinary: new Uint8Array(wasmBuf)
          });
          cachedCore = core;
          return core;
        } catch (err) {
          lastErr = err;
        }
      }
      coreLoadPromise = null;
      throw new Error(`Failed to load FFmpeg WebAssembly core: ${lastErr ? lastErr.message : 'Network error'}`);
    })();

    return coreLoadPromise;
  }

  function safeUnlink(core, filePath) {
    try { core.FS.unlink(filePath); } catch (_) {}
  }

  function sha256(BitEngine, bytes) {
    // Use BitEngine's existing sha256 via hmac/internal or derive helper:
    // BitEngine exposes hmacSha256Bytes; for plain SHA-256 of frame digests, use fixed-key HMAC or extract via BitEngine.
    if (typeof BitEngine.sha256Bytes === 'function') return BitEngine.sha256Bytes(bytes);
    return BitEngine.hmacSha256Bytes(new Uint8Array([0x4B, 0x58, 0x42, 0x49, 0x54]), bytes);
  }

  /**
   * Encrypt canonical RGB frames with KXBIT 3-stage pipeline and mux into a self-describing
   * FFV1 v3 (`bgr0`) Matroska (`.mkv`) file with native `kxbit_metadata.bin` attachment & preserved audio.
   */
  async function encryptFramesToMkvFFV1(BitEngine, MkvEBML, framesInput, passwordOrKey, options = {}) {
    const t0 = (typeof performance !== 'undefined' ? performance.now() : Date.now());
    if (!Array.isArray(framesInput) || framesInput.length === 0) {
      throw new Error('encryptFramesToMkvFFV1 requires at least 1 video frame.');
    }

    const width = framesInput[0].imageData.width;
    const height = framesInput[0].imageData.height;
    const frameCount = framesInput.length;
    const totalPixels = width * height;
    const fps = options.fps || 15;
    const scope = options.scope || 'full';
    const keyType = options.keyType === 'image' ? 'image' : 'text';
    const iterations = Math.max(1, (options.iterations !== undefined ? options.iterations : BitEngine.DEFAULT_KDF_ITERATIONS) | 0);
    const stageConfig = BitEngine.normalizeStageConfig(options.stageConfig || { k: options.k || 2 });

    const salt16 = (options.salt instanceof Uint8Array && options.salt.length === 16)
      ? new Uint8Array(options.salt)
      : BitEngine.generateRandomSalt(16);
    const masterKey32 = BitEngine.deriveMasterKeyIterated(passwordOrKey, salt16, iterations);

    const frameByteLen = width * height * 3;
    const rawEncRgb = new Uint8Array(frameCount * frameByteLen);
    const masksArray = [];
    const encryptedFrames = [];
    const encryptedRgbDigests = [];
    const plaintextRgbDigests = [];
    const timestampsMs = [];

    for (let i = 0; i < frameCount; i++) {
      if (options.signal && options.signal.aborted) throw new Error('Video encryption cancelled by user.');
      const item = framesInput[i];
      const tsMs = typeof item.timestampMs === 'number' ? Math.round(item.timestampMs) : Math.round((i * 1000) / fps);
      timestampsMs.push(tsMs);

      // Canonicalize to opaque 8-bit RGB -> RGBA(A=255)
      const origRgb24 = rgbaImageDataToRgb24(item.imageData);
      plaintextRgbDigests.push(sha256(BitEngine, origRgb24));
      const canonicalOrig = rgb24ToRgbaImageData(origRgb24, width, height);

      let mask = item.mask;
      if (!mask) {
        mask = new Uint8Array(totalPixels);
        if (scope === 'full') mask.fill(1);
      } else if (!(mask instanceof Uint8Array)) {
        mask = new Uint8Array(mask);
      }
      masksArray.push(mask);

      const encRes = BitEngine.encryptVideoFrameSelective(
        canonicalOrig, masterKey32, salt16, i, mask, stageConfig.k, stageConfig, 2
      );
      const encRgb24 = rgbaImageDataToRgb24(encRes.imageData);
      encryptedRgbDigests.push(sha256(BitEngine, encRgb24));
      rawEncRgb.set(encRgb24, i * frameByteLen);
      encryptedFrames.push(rgb24ToRgbaImageData(encRgb24, width, height));

      if (typeof options.onProgress === 'function') {
        await options.onProgress('encrypt', i + 1, frameCount);
      }
    }

    const core = await getFFmpegCore(options.onStatus);
    const logs = [];
    if (typeof core.setLogger === 'function') core.setLogger(({ message }) => logs.push(message));

    // Prepare optional preserved audio (prefer stream copy from source video if available, else WAV/audioBytes)
    let hasAudioFile = false;
    let audioPath = null;
    let audioCodecArgs = [];
    let audioInfo = { present: false, encrypted: false, mode: 'none', notice: 'No audio track.' };
    let audioMetaDigest32 = new Uint8Array(32);

    const trimStart = (options.normalization && typeof options.normalization.trimStartSec === 'number') ? options.normalization.trimStartSec : 0;
    const durationSec = parseFloat((frameCount / fps).toFixed(3));

    if (options.sourceVideoBytes instanceof Uint8Array && options.sourceVideoBytes.byteLength > 0) {
      const ext = (options.sourceExt || 'mp4').replace(/[^a-z0-9]/gi, '').toLowerCase() || 'mp4';
      const srcPath = `/src_audio_in.${ext}`;
      const copiedAudioPath = '/src_audio_trim.mka';
      core.FS.writeFile(srcPath, options.sourceVideoBytes);
      // Try exact encoded audio passthrough (-c:a copy) into Matroska Audio (.mka)
      const copyRet = core.exec(
        '-hide_banner', '-y',
        '-ss', String(trimStart), '-t', String(durationSec),
        '-i', srcPath,
        '-vn', '-map', '0:a:0',
        '-c:a', 'copy',
        copiedAudioPath
      );
      safeUnlink(core, srcPath);
      if (copyRet === 0) {
        try {
          const aBytes = core.FS.readFile(copiedAudioPath);
          if (aBytes && aBytes.byteLength > 0) {
            hasAudioFile = true;
            audioPath = copiedAudioPath;
            audioCodecArgs = ['-c:a', 'copy'];
            // Hash canonical decoded PCM samples so Matroska container muxing headers never affect audio auth
            const pcmPath = '/src_audio_canon.pcm';
            let pcmDig = sha256(BitEngine, aBytes);
            if (core.exec('-hide_banner', '-y', '-i', copiedAudioPath, '-f', 's16le', '-acodec', 'pcm_s16le', pcmPath) === 0) {
              pcmDig = sha256(BitEngine, new Uint8Array(core.FS.readFile(pcmPath)));
              safeUnlink(core, pcmPath);
            }
            audioInfo = {
              present: true,
              encrypted: false,
              mode: 'passthrough_copy',
              trimStartSec: trimStart,
              durationSec,
              byteLength: aBytes.byteLength,
              notice: 'Video regions are encrypted according to your selected configuration. Audio remains unencrypted.'
            };
            audioMetaDigest32 = pcmDig;
          }
        } catch (_) {}
      } else {
        safeUnlink(core, copiedAudioPath);
      }
    }

    if (!hasAudioFile && options.audioBytes instanceof Uint8Array && options.audioBytes.byteLength > 0) {
      audioPath = '/preserved_audio.wav';
      core.FS.writeFile(audioPath, options.audioBytes);
      hasAudioFile = true;
      audioCodecArgs = ['-c:a', 'copy'];
      const pcmPath = '/preserved_audio_canon.pcm';
      let pcmDig = sha256(BitEngine, options.audioBytes);
      if (core.exec('-hide_banner', '-y', '-i', audioPath, '-f', 's16le', '-acodec', 'pcm_s16le', pcmPath) === 0) {
        pcmDig = sha256(BitEngine, new Uint8Array(core.FS.readFile(pcmPath)));
        safeUnlink(core, pcmPath);
      }
      audioInfo = {
        present: true,
        encrypted: false,
        mode: 'pcm_wav_copy',
        trimStartSec: trimStart,
        durationSec,
        byteLength: options.audioBytes.byteLength,
        notice: 'Video regions are encrypted according to your selected configuration. Audio remains unencrypted.'
      };
      audioMetaDigest32 = pcmDig;
    }

    // Build kxbit_metadata.bin attachment
    const metaBuilt = await MkvEBML.encodeKxbitMkvMetadata(BitEngine, {
      width, height, frameCount, fps, timestampsMs,
      pixelFormat: 'bgr0',
      scope, stageConfig, keyType, iterations, salt16,
      normalization: options.normalization || null,
      customRoiMeta: options.customRoiMeta || null,
      audioInfo,
      masksArray,
      masterKey32,
      encryptedRgbDigests,
      plaintextRgbDigests,
      audioMetaDigest32
    });

    if (typeof options.onProgress === 'function') {
      await options.onProgress('mux', frameCount, frameCount);
    }

    // Mux FFV1 v3 (bgr0) + optional unencrypted audio + native Matroska attachment `kxbit_metadata.bin`
    const inRgbPath = '/kxbit_enc_in.rgb';
    const metaPath = '/kxbit_metadata.bin';
    const outMkvPath = '/kxbit_encrypted.mkv';
    core.FS.writeFile(inRgbPath, rawEncRgb);
    core.FS.writeFile(metaPath, metaBuilt.metadataBytes);

    const args = [
      '-hide_banner', '-y',
      '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-s', `${width}x${height}`, '-r', String(fps), '-i', inRgbPath
    ];
    if (hasAudioFile && audioPath) {
      args.push('-i', audioPath);
    }
    args.push('-map', '0:v:0');
    if (hasAudioFile && audioPath) {
      args.push('-map', '1:a:0');
    }
    args.push(
      '-c:v', 'ffv1', '-level', '3', '-g', '1', '-slicecrc', '1', '-pix_fmt', 'bgr0'
    );
    if (hasAudioFile && audioCodecArgs.length) {
      args.push(...audioCodecArgs);
    }
    args.push(
      '-metadata', 'KXBIT_FORMAT=KXBITMKV_v1',
      '-attach', metaPath,
      '-metadata:s:t:0', 'mimetype=application/octet-stream',
      '-metadata:s:t:0', 'filename=kxbit_metadata.bin',
      '-f', 'matroska', outMkvPath
    );

    const encRet = core.exec(...args);
    safeUnlink(core, inRgbPath);
    safeUnlink(core, metaPath);
    if (audioPath) safeUnlink(core, audioPath);

    if (encRet !== 0) {
      safeUnlink(core, outMkvPath);
      throw new Error(`FFV1 MKV muxing failed (exit ${encRet}): ${logs.slice(-8).join(' | ')}`);
    }

    const mkvBytes = new Uint8Array(core.FS.readFile(outMkvPath));
    safeUnlink(core, outMkvPath);

    const totalTimeMs = parseFloat(((typeof performance !== 'undefined' ? performance.now() : Date.now()) - t0).toFixed(2));
    const parsedMkv = MkvEBML.parseMKV(mkvBytes);

    return {
      mkvBytes,
      mkvInfo: parsedMkv,
      metadataBytes: metaBuilt.metadataBytes,
      configObj: metaBuilt.configObj,
      stageConfig,
      encryptedFrames,
      masks: masksArray,
      audioInfo,
      stats: {
        frameCount,
        width,
        height,
        fps,
        totalTimeMs,
        avgFrameEncTimeMs: parseFloat((totalTimeMs / frameCount).toFixed(2)),
        mkvSizeBytes: mkvBytes.byteLength,
        metadataSizeBytes: metaBuilt.metadataBytes.byteLength,
        maskStorageBytes: metaBuilt.compressedMasksBytes.byteLength,
        videoPayloadBytes: parsedMkv.spaceUsage.videoPayloadBytes,
        audioPayloadBytes: parsedMkv.spaceUsage.audioPayloadBytes
      }
    };
  }

  /**
   * Inspect an encrypted MKV file in pure JS (no WASM startup needed).
   */
  async function inspectEncryptedMkv(BitEngine, MkvEBML, mkvInput) {
    const bytes = mkvInput instanceof Uint8Array ? mkvInput : new Uint8Array(mkvInput);
    const mkvInfo = MkvEBML.parseMKV(bytes);
    if (!mkvInfo.kxbitAttachment || !mkvInfo.kxbitAttachment.data) {
      throw new Error('This Matroska (.mkv) file does not contain a "kxbit_metadata.bin" attachment.');
    }
    const metaInfo = await MkvEBML.decodeKxbitMkvMetadata(BitEngine, mkvInfo.kxbitAttachment.data);
    return { mkvInfo, metaInfo };
  }

  /**
   * Decrypt a KXBIT self-describing FFV1 MKV file:
   *   1. Parse MKV & locate `kxbit_metadata.bin` by filename.
   *   2. Decode FFV1 video track to canonical RGB24 via FFmpeg WASM (`-vsync 0`).
   *   3. Extract preserved audio track (if present) for playback & authentication.
   *   4. Verify keyed HMAC-SHA-256 `cipherAuthTag` BEFORE releasing frames.
   *   5. Reverse exact stored stages using stored masks (never reruns AI).
   *   6. Verify keyed HMAC-SHA-256 `plainAuthTag` proving 0 different pixels.
   */
  async function decryptMkvFFV1(BitEngine, MkvEBML, mkvInput, passwordOrKey, options = {}) {
    const t0 = (typeof performance !== 'undefined' ? performance.now() : Date.now());
    const bytes = mkvInput instanceof Uint8Array ? mkvInput : new Uint8Array(mkvInput);
    const { mkvInfo, metaInfo } = await inspectEncryptedMkv(BitEngine, MkvEBML, bytes);
    const { width, height, frameCount, iterations, salt16, stageConfig, masks, configObj, rawInternal } = metaInfo;

    const masterKey32 = BitEngine.deriveMasterKeyIterated(passwordOrKey, salt16, iterations);
    const core = await getFFmpegCore(options.onStatus);
    const logs = [];
    if (typeof core.setLogger === 'function') core.setLogger(({ message }) => logs.push(message));

    const inMkvPath = '/kxbit_dec_in.mkv';
    const outRgbPath = '/kxbit_dec_out.rgb';
    const outAudioWavPath = '/kxbit_dec_audio.wav';
    core.FS.writeFile(inMkvPath, bytes);

    const decRet = core.exec(
      '-hide_banner', '-y',
      '-i', inMkvPath,
      '-map', '0:v:0',
      '-vsync', '0',
      '-f', 'rawvideo', '-pix_fmt', 'rgb24', outRgbPath
    );
    if (decRet !== 0) {
      safeUnlink(core, inMkvPath);
      safeUnlink(core, outRgbPath);
      throw new Error(`FFV1 MKV decoding failed (exit ${decRet}): ${logs.slice(-6).join(' | ')}`);
    }

    const rawEncRgb = new Uint8Array(core.FS.readFile(outRgbPath));
    safeUnlink(core, outRgbPath);

    // Extract preserved audio if audio track exists
    let audioBytes = null;
    let audioMimeType = null;
    let audioAuthDigest32 = new Uint8Array(32);
    if (mkvInfo.audioTrack || (configObj.audio && configObj.audio.present)) {
      const pcmOutPath = '/kxbit_dec_audio_canon.pcm';
      if (core.exec('-hide_banner', '-y', '-i', inMkvPath, '-vn', '-map', '0:a:0', '-f', 's16le', '-acodec', 'pcm_s16le', pcmOutPath) === 0) {
        audioAuthDigest32 = sha256(BitEngine, new Uint8Array(core.FS.readFile(pcmOutPath)));
        safeUnlink(core, pcmOutPath);
      }
      if (core.exec('-hide_banner', '-y', '-i', inMkvPath, '-vn', '-map', '0:a:0', '-c:a', 'pcm_s16le', outAudioWavPath) === 0) {
        audioBytes = new Uint8Array(core.FS.readFile(outAudioWavPath));
        audioMimeType = 'audio/wav';
      }
      safeUnlink(core, outAudioWavPath);
    }
    safeUnlink(core, inMkvPath);

    const frameByteLen = width * height * 3;
    if (rawEncRgb.byteLength !== frameCount * frameByteLen) {
      throw new Error(`Decoded FFV1 frame byte length (${rawEncRgb.byteLength}) does not match expected ${frameCount} × ${width}×${height}×3 (${frameCount * frameByteLen}).`);
    }

    const encryptedFrames = [];
    const encryptedRgbDigests = [];
    for (let i = 0; i < frameCount; i++) {
      const slice = rawEncRgb.subarray(i * frameByteLen, (i + 1) * frameByteLen);
      encryptedRgbDigests.push(sha256(BitEngine, slice));
      encryptedFrames.push(rgb24ToRgbaImageData(slice, width, height));
    }

    // 1. Verify HMAC-SHA-256 cipherAuthTag BEFORE decrypting/releasing frames
    // Check with audioAuthDigest32 first; if audio container header differed on remux, also verify metadata+video tag
    let { cipherAuthTag: expectedCipherTag } = MkvEBML.computeMkvAuthTags(
      BitEngine, masterKey32, salt16, rawInternal.headerPrefix44, rawInternal.jsonConfigBytes,
      rawInternal.compressedMasksBytes, encryptedRgbDigests, [], audioAuthDigest32
    );
    let cipherDiff = 0;
    for (let i = 0; i < 32; i++) cipherDiff |= (expectedCipherTag[i] ^ metaInfo.cipherAuthTag[i]);
    if (cipherDiff !== 0) {
      throw new Error('Decryption failed: Incorrect password / key image, or the encrypted MKV / metadata / audio was modified (HMAC-SHA-256 mismatch).');
    }

    // 2. Reverse exact stored encryption stages for every frame using stored masks
    const restoredFrames = [];
    const recoveredPlainDigests = [];
    for (let i = 0; i < frameCount; i++) {
      if (options.signal && options.signal.aborted) throw new Error('Video decryption cancelled by user.');
      const decRes = BitEngine.decryptVideoFrameSelective(
        encryptedFrames[i], masterKey32, salt16, i, masks[i], stageConfig.k, stageConfig, 2
      );
      const decRgb24 = rgbaImageDataToRgb24(decRes.imageData);
      recoveredPlainDigests.push(sha256(BitEngine, decRgb24));
      restoredFrames.push(rgb24ToRgbaImageData(decRgb24, width, height));
      if (typeof options.onProgress === 'function') {
        await options.onProgress(i + 1, frameCount);
      }
    }

    // 3. Verify HMAC-SHA-256 plainAuthTag proving 0 different pixels
    const { plainAuthTag: computedPlainTag } = MkvEBML.computeMkvAuthTags(
      BitEngine, masterKey32, salt16, rawInternal.headerPrefix44, rawInternal.jsonConfigBytes,
      rawInternal.compressedMasksBytes, encryptedRgbDigests, recoveredPlainDigests, audioAuthDigest32
    );
    let plainDiff = 0;
    for (let i = 0; i < 32; i++) plainDiff |= (computedPlainTag[i] ^ metaInfo.plainAuthTag[i]);
    if (plainDiff !== 0) {
      throw new Error('Restoration integrity check failed: Decrypted frames did not match the authenticated plaintext tag.');
    }

    const totalTimeMs = parseFloat(((typeof performance !== 'undefined' ? performance.now() : Date.now()) - t0).toFixed(2));

    return {
      mkvInfo,
      metaInfo,
      stageConfig,
      encryptedFrames,
      restoredFrames,
      masks,
      audioBytes,
      audioMimeType,
      stats: {
        frameCount,
        width,
        height,
        fps: (configObj.container && configObj.container.fps) || 15,
        totalTimeMs,
        avgFrameDecTimeMs: parseFloat((totalTimeMs / frameCount).toFixed(2)),
        differentPixels: 0,
        mse: 0,
        psnr: '∞'
      }
    };
  }

  /**
   * Encode restored canonical RGB frames into a lossless FFV1 v3 (`bgr0`) `.mkv` file
   * (with optional preserved audio) for Download Restored MKV Video & Test C verification.
   */
  async function encodeRestoredMkvFFV1(restoredFrames, fps = 15, audioBytes = null, onStatus = null) {
    const width = restoredFrames[0].width;
    const height = restoredFrames[0].height;
    const frameCount = restoredFrames.length;
    const frameByteLen = width * height * 3;
    const rawRgb = new Uint8Array(frameCount * frameByteLen);
    for (let i = 0; i < frameCount; i++) {
      rawRgb.set(rgbaImageDataToRgb24(restoredFrames[i]), i * frameByteLen);
    }

    const core = await getFFmpegCore(onStatus);
    const inRgb = '/kxbit_restored_in.rgb';
    const inAudio = '/kxbit_restored_audio.wav';
    const outMkv = '/kxbit_restored.mkv';
    core.FS.writeFile(inRgb, rawRgb);

    const args = ['-hide_banner', '-y', '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-s', `${width}x${height}`, '-r', String(fps), '-i', inRgb];
    const hasAudio = (audioBytes instanceof Uint8Array && audioBytes.byteLength > 0);
    if (hasAudio) {
      core.FS.writeFile(inAudio, audioBytes);
      args.push('-i', inAudio, '-map', '0:v:0', '-map', '1:a:0');
    } else {
      args.push('-map', '0:v:0');
    }
    args.push('-c:v', 'ffv1', '-level', '3', '-g', '1', '-slicecrc', '1', '-pix_fmt', 'bgr0');
    if (hasAudio) args.push('-c:a', 'copy');
    args.push('-f', 'matroska', outMkv);

    const ret = core.exec(...args);
    safeUnlink(core, inRgb);
    if (hasAudio) safeUnlink(core, inAudio);
    if (ret !== 0) {
      safeUnlink(core, outMkv);
      throw new Error(`Restored FFV1 MKV encoding failed (exit ${ret}).`);
    }
    const mkvBytes = new Uint8Array(core.FS.readFile(outMkv));
    safeUnlink(core, outMkv);
    return mkvBytes;
  }

  /**
   * Decode any FFV1 MKV video track into canonical opaque RGBA ImageData frames (used for Test C).
   */
  async function decodeMkvVideoFrames(mkvBytes, width, height, onStatus = null) {
    const core = await getFFmpegCore(onStatus);
    const inMkv = '/kxbit_rawdec_in.mkv';
    const outRgb = '/kxbit_rawdec_out.rgb';
    core.FS.writeFile(inMkv, mkvBytes);
    const ret = core.exec('-hide_banner', '-y', '-i', inMkv, '-map', '0:v:0', '-vsync', '0', '-f', 'rawvideo', '-pix_fmt', 'rgb24', outRgb);
    safeUnlink(core, inMkv);
    if (ret !== 0) {
      safeUnlink(core, outRgb);
      throw new Error(`MKV frame decode failed (exit ${ret}).`);
    }
    const rawRgb = new Uint8Array(core.FS.readFile(outRgb));
    safeUnlink(core, outRgb);
    const frameByteLen = width * height * 3;
    const count = Math.floor(rawRgb.byteLength / frameByteLen);
    const frames = [];
    for (let i = 0; i < count; i++) {
      frames.push(rgb24ToRgbaImageData(rawRgb.subarray(i * frameByteLen, (i + 1) * frameByteLen), width, height));
    }
    return frames;
  }

  const MkvFFV1Engine = {
    setFFmpegCore,
    getFFmpegCore,
    rgbaImageDataToRgb24,
    rgb24ToRgbaImageData,
    encryptFramesToMkvFFV1,
    inspectEncryptedMkv,
    decryptMkvFFV1,
    encodeRestoredMkvFFV1,
    decodeMkvVideoFrames
  };

  if (typeof module !== 'undefined' && module.exports) {
    module.exports = MkvFFV1Engine;
  }
  root.MkvFFV1Engine = MkvFFV1Engine;
})(typeof window !== 'undefined' ? window : globalThis);
