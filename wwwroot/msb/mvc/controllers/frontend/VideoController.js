/**
 * KXBIT Selective Short-Video Encryption, Decryption & Frame Explorer Controller
 * Powered by BitEngine (.kxv v1/v2 container, HKDF-SHA-256, HMAC-SHA-256, 3-stage pipeline)
 */
(function () {
  'use strict';

  const STAGE_NAMES = {
    1: 'Keyed Fisher–Yates Pixel Permutation',
    2: 'RGB Channel Permutation',
    3: 'MSB XOR Encryption'
  };
  const RGB_PERM_NAMES = ['RGB', 'RBG', 'GRB', 'GBR', 'BRG', 'BGR'];

  // Shared session state across Video Encryption, Video Decryption, and Video Frame Explorer
  const VideoSession = {
    kxvBytes: null,
    kxvInfo: null,
    originalFrames: [],   // Array<ImageData>
    encryptedFrames: [],  // Array<ImageData>
    restoredFrames: [],   // Array<ImageData>
    masks: [],            // Array<Uint8Array>
    timestampsMs: [],
    audioBytes: null,
    audioMeta: null,
    fileName: 'encrypted_video.kxv'
  };
  window.KXBIT_VideoSession = VideoSession;

  function validateStrongTextPassword(pwd) {
    const val = typeof pwd === 'string' ? pwd : '';
    const missing = [];
    if (val.length < 8) missing.push('8+ chars');
    if (!/[A-Z]/.test(val)) missing.push('uppercase');
    if (!/[a-z]/.test(val)) missing.push('lowercase');
    if (!/[0-9]/.test(val)) missing.push('number');
    if (!/[^A-Za-z0-9]/.test(val)) missing.push('special char');
    if (missing.length === 0) return { valid: true, missing: [], message: '' };
    return {
      valid: false,
      missing,
      message: `Password is not strong enough — please change it (min 8 chars: uppercase, lowercase, number & special char). Missing: ${missing.join(', ')}.`
    };
  }

  function setInlinePasswordError(inputEl, msg) {
    if (!inputEl) return;
    const anchor = inputEl.closest('.input-with-icon, .input-wrapper, .password-wrapper, .pwd-input-wrap') || inputEl;
    let hint = anchor.parentElement ? anchor.parentElement.querySelector('.pwd-inline-warning') : null;
    if (!msg) {
      inputEl.classList.remove('input-invalid');
      if (hint) hint.style.display = 'none';
      return;
    }
    if (!hint && anchor.parentElement) {
      hint = document.createElement('div');
      hint.className = 'pwd-inline-warning';
      hint.style.cssText = 'width:100%; box-sizing:border-box; margin-top:8px; padding:8px 11px; border-radius:8px; font-size:12.5px; line-height:1.45; color:#dc2626; background:rgba(220,38,38,0.09); border:1px solid rgba(220,38,38,0.32); display:flex; align-items:flex-start; gap:7px;';
      anchor.insertAdjacentElement('afterend', hint);
    }
    if (hint) {
      hint.innerHTML = `<i class="fa-solid fa-circle-exclamation" style="margin-top:2px; flex-shrink:0;"></i><span>${msg}</span>`;
      hint.style.display = 'flex';
    }
    inputEl.classList.add('input-invalid');
    if (!inputEl._kxbitPwdHintBound) {
      inputEl._kxbitPwdHintBound = true;
      inputEl.addEventListener('input', () => {
        const res = validateStrongTextPassword(inputEl.value);
        if (!inputEl.value.trim() || res.valid) {
          setInlinePasswordError(inputEl, '');
        } else {
          setInlinePasswordError(inputEl, res.message);
        }
      });
    }
  }

  function formatBytes(n) {
    if (!n || n <= 0) return '0 B';
    if (n < 1024) return `${n} B`;
    if (n < 1024 * 1024) return `${(n / 1024).toFixed(1)} KB`;
    return `${(n / (1024 * 1024)).toFixed(2)} MB`;
  }

  function formatStageOrder(order) {
    return (order || [1, 2, 3]).map(s => STAGE_NAMES[s] || `Step ${s}`).join(' → ');
  }

  function formatStageConfigSummary(cfg) {
    if (!cfg) return 'Standard (S1 1×1 → S2 Dynamic → S3 k=2 RGB)';
    const parts = [];
    if (cfg.stage1Enabled !== false) parts.push(`S1(${cfg.blockSize || 1}×${cfg.blockSize || 1})`);
    else parts.push('S1(OFF)');
    if (cfg.stage2Enabled !== false) {
      parts.push(cfg.stage2Mode === 'sequence' ? `S2(Seq:${(cfg.stage2Sequence || []).length})` : 'S2(Dyn)');
    } else parts.push('S2(OFF)');
    if (cfg.stage3Enabled !== false) {
      const ch = [];
      const mask = cfg.stage3Channels !== undefined ? cfg.stage3Channels : 7;
      if (mask & 1) ch.push('R');
      if (mask & 2) ch.push('G');
      if (mask & 4) ch.push('B');
      parts.push(`S3(k=${cfg.k || 2},${ch.join('') || 'RGB'})`);
    } else parts.push('S3(OFF)');
    return parts.join(' · ');
  }

  function requestFullscreenEl(el) {
    if (!el) return;
    if (el.requestFullscreen) el.requestFullscreen().catch(() => {});
    else if (el.webkitRequestFullscreen) el.webkitRequestFullscreen();
  }

  /**
   * Extract trimmed/normalized frames at targetFps using deterministic timestamp seeking.
   */
  async function extractNormalizedFramesFromVideo(videoEl, targetW, targetH, startSec, endSec, targetFps, onProgress, isCancelled, exactFrameCount) {
    const dur = Math.max(0.05, Math.min(10.0, endSec - startSec));
    const totalFrames = (typeof exactFrameCount === 'number' && exactFrameCount > 0)
      ? Math.min(300, exactFrameCount)
      : Math.max(1, Math.min(300, Math.round(dur * targetFps)));
    const canvas = document.createElement('canvas');
    canvas.width = targetW;
    canvas.height = targetH;
    const ctx = canvas.getContext('2d', { willReadFrequently: true });

    // Ensure at least the first video frame is decoded before drawing (prevents black Frame 0 on detached <video>)
    if (videoEl.readyState < 2) {
      await new Promise(resolve => {
        const done = () => { videoEl.removeEventListener('loadeddata', done); videoEl.removeEventListener('canplay', done); resolve(); };
        videoEl.addEventListener('loadeddata', done, { once: true });
        videoEl.addEventListener('canplay', done, { once: true });
        setTimeout(done, 1500);
      });
    }

    const frames = [];
    const timestampsMs = [];
    const maxSeekSec = Math.max(0, (videoEl.duration || endSec) - 0.01);

    for (let i = 0; i < totalFrames; i++) {
      if (isCancelled && isCancelled()) break;
      const relSec = i / targetFps;
      const absSec = Math.min(startSec + relSec, maxSeekSec);
      const needsSeek = Math.abs((videoEl.currentTime || 0) - absSec) > 0.0005;

      if (needsSeek) {
        videoEl.currentTime = absSec;
        await new Promise(resolve => {
          const done = () => { videoEl.removeEventListener('seeked', done); resolve(); };
          videoEl.addEventListener('seeked', done, { once: true });
          setTimeout(done, 400);
        });
      }

      ctx.drawImage(videoEl, 0, 0, targetW, targetH);
      frames.push(ctx.getImageData(0, 0, targetW, targetH));
      timestampsMs.push(Math.round(relSec * 1000));

      if (onProgress) onProgress(i + 1, totalFrames);
      if (i % 3 === 0) await new Promise(r => setTimeout(r, 0));
    }
    return { frames, timestampsMs, width: targetW, height: targetH, fps: targetFps, durationSec: dur };
  }

  /**
   * Attempt to extract preserved unencrypted audio from the uploaded video file
   * (client-side using AudioContext decodeAudioData -> compact WAV or MediaRecorder fallback).
   */
  async function extractPreservedAudioFromFile(file, startSec, endSec) {
    try {
      const AudioCtx = window.AudioContext || window.webkitAudioContext;
      if (!AudioCtx) return { hasAudio: false, audioBytes: null, audioMeta: null };
      const arrayBuf = await file.arrayBuffer();
      const ctx = new AudioCtx();
      let decoded;
      try {
        decoded = await ctx.decodeAudioData(arrayBuf.slice(0));
      } catch (_) {
        await ctx.close().catch(() => {});
        return { hasAudio: false, audioBytes: null, audioMeta: null };
      }

      const sr = decoded.sampleRate;
      const numCh = Math.min(2, decoded.numberOfChannels);
      const startSample = Math.max(0, Math.floor(startSec * sr));
      const endSample = Math.min(decoded.length, Math.floor(endSec * sr));
      const length = Math.max(0, endSample - startSample);
      if (length <= 0) {
        await ctx.close().catch(() => {});
        return { hasAudio: false, audioBytes: null, audioMeta: null };
      }

      // Downsample to 22050 Hz mono PCM16 WAV to keep .kxv container compact while preserving clear audio
      const targetSr = Math.min(22050, sr);
      const ratio = sr / targetSr;
      const outLen = Math.max(1, Math.floor(length / ratio));
      const wavBytes = new Uint8Array(44 + outLen * 2);
      const dv = new DataView(wavBytes.buffer);
      const writeStr = (off, s) => { for (let i = 0; i < s.length; i++) wavBytes[off + i] = s.charCodeAt(i); };
      writeStr(0, 'RIFF');
      dv.setUint32(4, 36 + outLen * 2, true);
      writeStr(8, 'WAVE');
      writeStr(12, 'fmt ');
      dv.setUint32(16, 16, true);
      dv.setUint16(20, 1, true); // PCM
      dv.setUint16(22, 1, true); // mono
      dv.setUint32(24, targetSr, true);
      dv.setUint32(28, targetSr * 2, true);
      dv.setUint16(32, 2, true);
      dv.setUint16(34, 16, true);
      writeStr(36, 'data');
      dv.setUint32(40, outLen * 2, true);

      const ch0 = decoded.getChannelData(0);
      const ch1 = numCh > 1 ? decoded.getChannelData(1) : null;
      for (let i = 0; i < outLen; i++) {
        const srcIdx = Math.min(decoded.length - 1, startSample + Math.floor(i * ratio));
        const sample = ch1 ? 0.5 * (ch0[srcIdx] + ch1[srcIdx]) : ch0[srcIdx];
        const clamped = Math.max(-1, Math.min(1, sample));
        dv.setInt16(44 + i * 2, clamped < 0 ? clamped * 0x8000 : clamped * 0x7FFF, true);
      }
      await ctx.close().catch(() => {});
      return {
        hasAudio: true,
        audioBytes: wavBytes,
        audioMeta: {
          present: true,
          encrypted: false,
          mimeType: 'audio/wav',
          sampleRate: targetSr,
          channels: 1,
          durationSec: parseFloat((outLen / targetSr).toFixed(3)),
          byteLength: wavBytes.byteLength
        }
      };
    } catch (e) {
      return { hasAudio: false, audioBytes: null, audioMeta: null };
    }
  }

  /**
   * Build a playable lossy WebM Blob from ImageData frames (+ optional audio WAV).
   */
  async function exportFramesToWebM(frames, w, h, fps, downloadName) {
    if (!frames || !frames.length || typeof MediaRecorder === 'undefined') return;
    const recCanvas = document.createElement('canvas');
    recCanvas.width = w;
    recCanvas.height = h;
    const recCtx = recCanvas.getContext('2d');
    const stream = recCanvas.captureStream(fps);
    let mimeType = 'video/webm;codecs=vp9';
    if (!MediaRecorder.isTypeSupported(mimeType)) mimeType = 'video/webm';
    const recorder = new MediaRecorder(stream, { mimeType, videoBitsPerSecond: 3500000 });
    const chunks = [];
    recorder.ondataavailable = e => { if (e.data && e.data.size > 0) chunks.push(e.data); };
    const donePromise = new Promise(resolve => {
      recorder.onstop = () => {
        const blob = new Blob(chunks, { type: mimeType });
        const url = URL.createObjectURL(blob);
        const link = document.createElement('a');
        link.href = url;
        link.download = downloadName;
        link.click();
        setTimeout(() => URL.revokeObjectURL(url), 2500);
        resolve();
      };
    });
    recorder.start();
    let idx = 0;
    const timer = setInterval(() => {
      if (idx < frames.length) {
        recCtx.putImageData(frames[idx++], 0, 0);
      } else {
        clearInterval(timer);
        setTimeout(() => { if (recorder.state !== 'inactive') recorder.stop(); }, 150);
      }
    }, Math.round(1000 / Math.max(1, fps)));
    await donePromise;
  }

  /* ==========================================================================
     MODULE 1: VIDEO ENCRYPTION
     ========================================================================== */
  function initVideoEncryptModule() {
    const bridge = window.KXBIT_VideoBridge || {};
    const $ = id => document.getElementById(id);

    const encDOM = {
      dropZone: $('video-enc-drop-zone'),
      fileInput: $('video-enc-file-input'),
      dropText: $('video-enc-drop-text'),
      dropIcon: $('video-enc-drop-icon'),
      errorBanner: $('video-enc-error-banner'),
      errorText: $('video-enc-error-text'),
      metaChip: $('video-enc-meta-chip'),
      metaName: $('meta-video-enc-name'),
      metaSize: $('meta-video-enc-size'),
      metaFormat: $('meta-video-enc-format'),
      metaDuration: $('meta-video-enc-duration'),
      metaOrigRes: $('meta-video-enc-orig-res'),
      metaOrigFps: $('meta-video-enc-orig-fps'),
      metaRes: $('meta-video-enc-res'),
      metaFps: $('meta-video-enc-fps'),
      metaFrames: $('meta-video-enc-frames'),
      metaAudio: $('meta-video-enc-audio'),
      normNotice: $('video-enc-norm-notice'),
      normNoticeText: $('video-enc-norm-notice-text'),
      audioNotice: $('video-enc-audio-notice'),
      trimBox: $('video-enc-trim-box'),
      trimDurBadge: $('video-enc-trim-dur-badge'),
      resSelect: $('video-enc-res-select'),
      fpsSelect: $('video-enc-fps-select'),
      trimStart: $('video-enc-trim-start'),
      trimEnd: $('video-enc-trim-end'),
      btnApplyTrim: $('btn-video-apply-trim'),
      scopeSelector: $('video-enc-scope-selector'),
      aiStatusBadge: $('video-ai-status-badge'),
      subFaceCount: $('sub-video-face-count'),
      subBodyCount: $('sub-video-body-count'),
      aiSubpanel: $('video-ai-subpanel'),
      aiInlineProgress: $('video-ai-inline-progress'),
      aiInlineStatus: $('video-ai-inline-status'),
      aiInlinePct: $('video-ai-inline-pct'),
      aiInlineFill: $('video-ai-inline-fill'),
      aiInlineDetails: $('video-ai-inline-details'),
      aiInlineEta: $('video-ai-inline-eta'),
      btnAiInlineCancel: $('btn-video-ai-inline-cancel'),
      btnAiAll: $('btn-video-ai-all'),
      btnAiSelected: $('btn-video-ai-selected'),
      btnAiSelectAll: $('btn-video-ai-select-all'),
      btnAiDeselectAll: $('btn-video-ai-deselect-all'),
      btnScanAi: $('btn-video-scan-ai'),
      trackedBox: $('video-tracked-persons-box'),
      trackedBadge: $('video-tracked-persons-count-badge'),
      trackedList: $('video-tracked-persons-list'),
      aiFrameBar: $('video-ai-frame-preview-bar'),
      aiDetectedSummary: $('video-ai-detected-summary'),
      aiFrameSelect: $('video-ai-frame-select'),
      aiFrameSlider: $('video-ai-frame-slider'),
      trackingWarning: $('video-tracking-warning'),
      trackingWarningText: $('video-tracking-warning-text'),
      customRoiSubpanel: $('video-custom-roi-subpanel'),
      btnRoiStatic: $('btn-video-roi-static'),
      btnRoiMoving: $('btn-video-roi-moving'),
      btnRoiClear: $('btn-video-roi-clear'),
      roiHint: $('video-roi-hint'),
      movingRoiControls: $('video-moving-roi-controls'),
      btnRoiAddKf: $('btn-video-roi-add-kf'),
      roiKfCount: $('video-roi-kf-count'),
      roiKfList: $('video-roi-kf-list'),
      activeModeBadge: $('video-active-mode-badge'),
      radioModeStd: $('radio-video-mode-standard'),
      radioModeAdv: $('radio-video-mode-advanced'),
      modeSelector: $('video-enc-mode-selector'),
      stdModeDesc: $('video-standard-mode-desc'),
      advPanel: $('video-adv-panel'),
      orderBadge: $('video-stage-order-badge'),
      orderList: $('video-stage-order-list'),
      orderSummary: $('video-stage-order-summary'),
      btnResetOrder: $('btn-video-reset-order'),
      stagesContainer: $('video-adv-stages-container'),
      cardS1: $('video-adv-card-s1'),
      cardS2: $('video-adv-card-s2'),
      cardS3: $('video-adv-card-s3'),
      s1NumBadge: $('video-s1-num-badge'),
      s2NumBadge: $('video-s2-num-badge'),
      s3NumBadge: $('video-s3-num-badge'),
      s1Badge: $('video-s1-badge'),
      s2Badge: $('video-s2-badge'),
      s3Badge: $('video-s3-badge'),
      chkS1: $('chk-video-s1-enabled'),
      chkS2: $('chk-video-s2-enabled'),
      chkS3: $('chk-video-s3-enabled'),
      s1Presets: $('video-s1-block-presets'),
      s1BlockInput: $('video-s1-block-input'),
      btnS1Apply: $('btn-video-s1-apply'),
      lblS2Dyn: $('lbl-video-s2-dynamic'),
      lblS2Seq: $('lbl-video-s2-sequence'),
      btnS2Dyn: $('btn-video-s2-dynamic'),
      btnS2Seq: $('btn-video-s2-sequence'),
      s2AllowedGrid: $('video-s2-allowed-grid'),
      s2SeqBox: $('video-s2-seq-box'),
      s2SeqList: $('video-s2-seq-list'),
      btnS2ResetSeq: $('btn-video-s2-reset-seq'),
      kSelect: $('video-enc-k-select'),
      chkS3R: $('chk-video-s3-r'),
      chkS3G: $('chk-video-s3-g'),
      chkS3B: $('chk-video-s3-b'),
      s3BitMap: $('video-s3-bit-map'),
      keySelector: $('video-enc-key-selector'),
      pwdGroup: $('video-enc-pwd-group'),
      imgKeyGroup: $('video-enc-imgkey-group'),
      password: $('video-enc-password'),
      togglePwd: $('toggle-video-enc-pwd'),
      keyDropZone: $('video-enc-key-drop-zone'),
      keyImageInput: $('video-enc-key-image-input'),
      keyDropText: $('video-enc-key-drop-text'),
      progressBox: $('video-enc-progress-box'),
      progressStatus: $('video-enc-progress-status'),
      progressPct: $('video-enc-progress-pct'),
      progressFill: $('video-enc-progress-fill'),
      progressDetails: $('video-enc-progress-details'),
      progressEta: $('video-enc-progress-eta'),
      btnProcess: $('btn-process-video-enc'),
      btnCancel: $('btn-cancel-video-enc'),
      origPlayer: $('video-enc-orig-player'),
      canvasOrig: $('canvas-video-enc-orig-frame'),
      phOrig: $('ph-video-enc-orig'),
      origTime: $('video-enc-orig-time'),
      btnFsOrig: $('btn-video-enc-fs-orig'),
      scrubberBox: $('video-enc-scrubber-box'),
      btnPrev: $('btn-video-enc-prev'),
      btnPlay: $('btn-sync-play-enc'),
      btnPause: $('btn-sync-pause-enc'),
      btnNext: $('btn-video-enc-next'),
      btnReset: $('btn-sync-reset-enc'),
      chkOverlay: $('chk-video-show-ai-overlay'),
      slider: $('video-enc-frame-slider'),
      scrubberLabel: $('video-enc-scrubber-label'),
      scrubberFaces: $('video-enc-scrubber-faces'),
      manualMaskBar: $('video-manual-mask-bar'),
      canvasPreview: $('canvas-video-enc-preview'),
      phPreview: $('ph-video-enc-preview'),
      btnGenPreview: $('btn-video-gen-preview'),
      btnCancelPreview: $('btn-video-cancel-preview'),
      canvasResult: $('canvas-video-enc-result-frame'),
      phResult: $('ph-video-enc-result'),
      resultTime: $('video-enc-result-time'),
      btnFsRes: $('btn-video-enc-fs-res'),
      kxvSummary: $('video-enc-kxv-summary'),
      kxvSummaryText: $('video-enc-kxv-summary-text'),
      btnDownloadKxv: $('btn-download-video-kxv'),
      btnDownloadWebm: $('btn-download-video-enc'),
      btnGotoDecrypt: $('btn-goto-decrypt'),
      btnGotoExplorer: $('btn-goto-video-explorer')
    };

    if (!encDOM.dropZone) return;

    const encState = {
      videoLoaded: false,
      videoFile: null,
      videoUrl: null,
      origW: 0,
      origH: 0,
      origDuration: 0,
      trimStartSec: 0,
      trimEndSec: 10,
      normInfo: null,
      extractedW: 0,
      extractedH: 0,
      extractedFps: 15,
      extractedFrames: [],
      extractedTimestamps: [],
      audioBytes: null,
      audioMeta: null,
      // Region selection
      regionCategory: 'full', // 'full' | 'face' | 'body' | 'custom'
      aiSubMode: 'all',       // 'all' | 'selected'
      customRoiMode: 'static',// 'static' | 'moving'
      faceTrackedFrames: [],
      faceTrackSummaries: [],
      faceSelectedIds: new Set(),
      faceScanDone: false,
      bodyTrackedFrames: [],
      bodyTrackSummaries: [],
      bodySelectedIds: new Set(),
      bodyScanDone: false,
      manualMaskEdits: new Map(), // frameIdx -> Uint8Array(W*H)
      brushMode: 'off',           // 'off' | 'add' | 'erase'
      staticRoiRect: null,
      movingKeyframes: [],        // Array<{ timestampMs, frameIdx, x, y, width, height }>
      isDrawingRoi: false,
      roiDragStart: null,
      // Encryption mode & stage config
      isAdvanced: false,
      stageOrder: [1, 2, 3],
      stage1Enabled: true,
      stage2Enabled: true,
      stage3Enabled: true,
      blockSize: 1,
      stage2Mode: 'dynamic', // 'dynamic' | 'sequence'
      stage2Allowed: [0, 1, 2, 3, 4, 5],
      stage2Sequence: [0, 1, 2, 3, 4, 5],
      k: 2,
      s3R: true, s3G: true, s3B: true,
      // Key
      keyType: 'password',
      keyImageBytes: null,
      // Preview & output
      previewFrames: [],
      previewCancel: false,
      encryptedFrames: [],
      kxvBytes: null,
      currentFrameIdx: 0,
      playTimer: null,
      isProcessing: false,
      cancelRequested: false
    };

    const DEMO_KEY_32 = BitEngine.deriveMasterKeyIterated('KXBIT-DEMO-PREVIEW-ONLY', new Uint8Array(16).fill(0x5A), 10);
    const DEMO_SALT_16 = new Uint8Array(16).fill(0xA5);

    function showError(msg) {
      if (!encDOM.errorBanner || !encDOM.errorText) return;
      if (!msg) { encDOM.errorBanner.style.display = 'none'; encDOM.errorText.textContent = ''; }
      else { encDOM.errorText.textContent = msg; encDOM.errorBanner.style.display = 'flex'; }
    }

    function stopPlayback() {
      if (encState.playTimer) { clearInterval(encState.playTimer); encState.playTimer = null; }
    }

    function getStageConfig() {
      if (!encState.isAdvanced) {
        return BitEngine.normalizeStageConfig({ isAdvanced: false, k: 2 });
      }
      let allowedMask = 0;
      encState.stage2Allowed.forEach(p => { allowedMask |= (1 << p); });
      if (allowedMask === 0) allowedMask = 0x3F;
      const rOn = !!encState.s3R, gOn = !!encState.s3G, bOn = !!encState.s3B;
      const channelMask = ((rOn ? 0x04 : 0) | (gOn ? 0x02 : 0) | (bOn ? 0x01 : 0)) || 0x07;
      return BitEngine.normalizeStageConfig({
        isAdvanced: true,
        encryptionMode: 'advanced',
        stageOrder: encState.stageOrder.slice(),
        stage1Enabled: encState.stage1Enabled,
        stage2Enabled: encState.stage2Enabled,
        stage3Enabled: encState.stage3Enabled,
        stage1BlockSize: encState.blockSize,
        stage2Mode: encState.stage2Mode === 'sequence' ? 'sequence' : 'keyed',
        stage2AllowedMask: allowedMask,
        stage2Sequence: encState.stage2Sequence.slice(),
        k: encState.k,
        channelMask,
        stage3Channels: { r: rOn, g: gOn, b: bOn }
      });
    }

    function getResolvedScope() {
      if (encState.regionCategory === 'full') return 'full';
      if (encState.regionCategory === 'face') return encState.aiSubMode === 'selected' ? 'face_selected' : 'face_all';
      if (encState.regionCategory === 'body') return encState.aiSubMode === 'selected' ? 'body_selected' : 'body_all';
      return encState.customRoiMode === 'moving' ? 'custom_moving' : 'custom_static';
    }

    function buildFrameMask(frameIdx) {
      const w = encState.extractedW, h = encState.extractedH;
      const total = w * h;
      if (total <= 0) return new Uint8Array(0);

      if (encState.manualMaskEdits.has(frameIdx)) {
        return new Uint8Array(encState.manualMaskEdits.get(frameIdx));
      }

      const scope = getResolvedScope();
      if (scope === 'full') {
        const m = new Uint8Array(total);
        m.fill(1);
        return m;
      }
      if (scope === 'custom_static') {
        return BitEngine.buildRectMask(w, h, encState.staticRoiRect);
      }
      if (scope === 'custom_moving') {
        const tsMs = encState.extractedTimestamps[frameIdx] || 0;
        const rect = BitEngine.interpolateMovingRoiRect(encState.movingKeyframes, tsMs, w, h) || encState.staticRoiRect;
        return BitEngine.buildRectMask(w, h, rect);
      }

      const mask = new Uint8Array(total);
      const isFace = (encState.regionCategory === 'face');
      const dets = (isFace ? encState.faceTrackedFrames[frameIdx] : encState.bodyTrackedFrames[frameIdx]) || [];
      const selectedIds = isFace ? encState.faceSelectedIds : encState.bodySelectedIds;

      for (const det of dets) {
        const active = (encState.aiSubMode === 'all') || selectedIds.has(det.trackId);
        if (active && det.mask && det.mask.length === total) {
          for (let p = 0; p < total; p++) if (det.mask[p]) mask[p] = 1;
        }
      }
      return mask;
    }

    // ---- Advanced Mode UI helpers ----
    function renderStageOrderUI() {
      if (!encDOM.orderList) return;
      encDOM.orderList.innerHTML = '';
      encState.stageOrder.forEach((st, idx) => {
        const enabled = st === 1 ? encState.stage1Enabled : (st === 2 ? encState.stage2Enabled : encState.stage3Enabled);
        const row = document.createElement('div');
        row.className = `adv-order-item ${enabled ? '' : 'disabled'}`;
        row.innerHTML = `
          <span class="adv-order-num">${idx + 1}</span>
          <span class="adv-order-label">${STAGE_NAMES[st]} ${enabled ? '' : '(Disabled)'}</span>
          <div class="adv-order-btns">
            <button type="button" class="btn btn-xs btn-outline" data-move="-1" ${idx === 0 ? 'disabled' : ''}>↑</button>
            <button type="button" class="btn btn-xs btn-outline" data-move="1" ${idx === 2 ? 'disabled' : ''}>↓</button>
          </div>
        `;
        row.querySelectorAll('button[data-move]').forEach(btn => {
          btn.addEventListener('click', () => {
            const delta = parseInt(btn.getAttribute('data-move'), 10);
            const target = idx + delta;
            if (target < 0 || target > 2) return;
            const tmp = encState.stageOrder[idx];
            encState.stageOrder[idx] = encState.stageOrder[target];
            encState.stageOrder[target] = tmp;
            renderStageOrderUI();
            reorderStageCards();
            updateLiveSingleFramePreview();
          });
        });
        encDOM.orderList.appendChild(row);
      });
      if (encDOM.orderSummary) {
        const activeStages = encState.stageOrder.filter(st =>
          st === 1 ? encState.stage1Enabled : (st === 2 ? encState.stage2Enabled : encState.stage3Enabled)
        );
        encDOM.orderSummary.innerHTML = activeStages.length
          ? `<b>Active Pipeline:</b> ${formatStageOrder(activeStages)}`
          : '<b style="color:#ef4444;">Active Pipeline:</b> None (enable at least one stage)';
        if (encDOM.orderBadge) encDOM.orderBadge.textContent = formatStageOrder(encState.stageOrder);
      }
      // Sync Image-style stage card badges (1st/2nd/3rd & ENABLED/DISABLED)
      const ordLabels = ['1st', '2nd', '3rd'];
      const enMap = { 1: encState.stage1Enabled, 2: encState.stage2Enabled, 3: encState.stage3Enabled };
      const numMap = { 1: encDOM.s1NumBadge, 2: encDOM.s2NumBadge, 3: encDOM.s3NumBadge };
      const enabledOrdered = encState.stageOrder.filter(s => enMap[s]);
      const disabledOrdered = encState.stageOrder.filter(s => !enMap[s]);
      enabledOrdered.forEach((s, i) => { if (numMap[s]) numMap[s].textContent = `${ordLabels[i]}`; });
      disabledOrdered.forEach(s => { if (numMap[s]) numMap[s].textContent = 'Disabled'; });
      if (encDOM.s1Badge) {
        encDOM.s1Badge.className = `adv-stage-badge ${encState.stage1Enabled ? 'enabled' : 'disabled'}`;
        encDOM.s1Badge.textContent = encState.stage1Enabled ? `ENABLED (${encState.blockSize}×${encState.blockSize} px)` : 'DISABLED';
      }
      if (encDOM.s2Badge) {
        encDOM.s2Badge.className = `adv-stage-badge ${!encState.stage2Enabled ? 'disabled' : (encState.stage2Mode === 'sequence' ? 'experimental' : 'enabled')}`;
        encDOM.s2Badge.textContent = !encState.stage2Enabled ? 'DISABLED' : (encState.stage2Mode === 'sequence' ? `ENABLED (Seq • ${encState.stage2Sequence.length})` : `ENABLED (Key-Driven • ${encState.stage2Allowed.length}/6)`);
      }
      if (encDOM.s3Badge) {
        const ch = [encState.s3R ? 'R' : '', encState.s3G ? 'G' : '', encState.s3B ? 'B' : ''].filter(Boolean).join(',');
        encDOM.s3Badge.className = `adv-stage-badge ${encState.stage3Enabled ? 'enabled' : 'disabled'}`;
        encDOM.s3Badge.textContent = encState.stage3Enabled ? `ENABLED (k=${encState.k} • ${ch || 'R,G,B'})` : 'DISABLED';
      }
    }

    function reorderStageCards() {
      if (!encDOM.stagesContainer) return;
      const cards = { 1: encDOM.cardS1, 2: encDOM.cardS2, 3: encDOM.cardS3 };
      const enabledList = encState.stageOrder.filter(s => s === 1 ? encState.stage1Enabled : (s === 2 ? encState.stage2Enabled : encState.stage3Enabled));
      const disabledList = encState.stageOrder.filter(s => !enabledList.includes(s));
      const desiredCards = [...enabledList, ...disabledList].map(s => cards[s]).filter(Boolean);
      const currentCards = Array.from(encDOM.stagesContainer.children);
      const orderChanged = desiredCards.length !== currentCards.length ||
        desiredCards.some((el, idx) => currentCards[idx] !== el);
      if (orderChanged) {
        const prevX = window.scrollX;
        const prevY = window.scrollY;
        desiredCards.forEach(c => encDOM.stagesContainer.appendChild(c));
        window.scrollTo(prevX, prevY);
      }
    }

    function renderS2SequenceUI() {
      if (!encDOM.s2SeqList) return;
      encDOM.s2SeqList.innerHTML = '';
      encState.stage2Sequence.forEach((pIdx, idx) => {
        const item = document.createElement('div');
        item.className = 'roi-kf-item';
        item.innerHTML = `
          <span><b>${idx + 1}.</b> ${RGB_PERM_NAMES[pIdx]}</span>
          <div>
            <button type="button" class="btn btn-xs btn-outline" data-d="-1" ${idx === 0 ? 'disabled' : ''}>↑</button>
            <button type="button" class="btn btn-xs btn-outline" data-d="1" ${idx === encState.stage2Sequence.length - 1 ? 'disabled' : ''}>↓</button>
          </div>
        `;
        item.querySelectorAll('button[data-d]').forEach(b => {
          b.addEventListener('click', () => {
            const d = parseInt(b.getAttribute('data-d'), 10);
            const t = idx + d;
            if (t < 0 || t >= encState.stage2Sequence.length) return;
            const tmp = encState.stage2Sequence[idx];
            encState.stage2Sequence[idx] = encState.stage2Sequence[t];
            encState.stage2Sequence[t] = tmp;
            renderS2SequenceUI();
            updateLiveSingleFramePreview();
          });
        });
        encDOM.s2SeqList.appendChild(item);
      });
    }

    function renderS3BitMap() {
      if (!encDOM.s3BitMap) return;
      encDOM.s3BitMap.innerHTML = '';
      for (let bit = 7; bit >= 0; bit--) {
        const isEnc = bit >= (8 - encState.k);
        const span = document.createElement('span');
        span.className = `bit-cell ${isEnc ? 'msb-active' : 'lsb-clear'}`;
        span.textContent = `b${bit}`;
        span.style.cssText = `display:inline-block;padding:2px 6px;margin-right:4px;border-radius:4px;font-size:11px;font-family:monospace;font-weight:700;background:${isEnc ? 'rgba(16,185,129,0.2)' : 'rgba(148,163,184,0.18)'};color:${isEnc ? '#059669' : 'var(--text-muted)'};`;
        encDOM.s3BitMap.appendChild(span);
      }
    }

    // Wire Standard vs Advanced Mode cards (Image Encryption design)
    if (encDOM.modeSelector) {
      encDOM.modeSelector.querySelectorAll('.key-selector-card').forEach(btn => {
        btn.addEventListener('click', () => {
          encDOM.modeSelector.querySelectorAll('.key-selector-card').forEach(b => b.classList.remove('active'));
          btn.classList.add('active');
          encState.isAdvanced = btn.getAttribute('data-vmode') === 'advanced';
          if (encDOM.radioModeStd) encDOM.radioModeStd.innerHTML = encState.isAdvanced ? '<i class="fa-regular fa-circle"></i>' : '<i class="fa-solid fa-circle-dot"></i>';
          if (encDOM.radioModeAdv) encDOM.radioModeAdv.innerHTML = encState.isAdvanced ? '<i class="fa-solid fa-circle-dot"></i>' : '<i class="fa-regular fa-circle"></i>';
          if (encDOM.activeModeBadge) encDOM.activeModeBadge.textContent = encState.isAdvanced ? 'Advanced Custom Mode' : 'Standard 3-Stage Mode';
          if (encDOM.advPanel) encDOM.advPanel.style.display = encState.isAdvanced ? 'block' : 'none';
          if (encDOM.stdModeDesc) encDOM.stdModeDesc.style.display = encState.isAdvanced ? 'none' : 'block';
          renderStageOrderUI();
          updateLiveSingleFramePreview();
        });
      });
    }

    if (encDOM.btnResetOrder) {
      encDOM.btnResetOrder.addEventListener('click', () => {
        encState.stageOrder = [1, 2, 3];
        renderStageOrderUI();
        reorderStageCards();
        updateLiveSingleFramePreview();
      });
    }

    [encDOM.chkS1, encDOM.chkS2, encDOM.chkS3].forEach((chk, i) => {
      if (!chk) return;
      chk.addEventListener('change', () => {
        if (i === 0) encState.stage1Enabled = chk.checked;
        if (i === 1) encState.stage2Enabled = chk.checked;
        if (i === 2) encState.stage3Enabled = chk.checked;
        renderStageOrderUI();
        reorderStageCards();
        updateLiveSingleFramePreview();
      });
    });

    if (encDOM.s1Presets) {
      encDOM.s1Presets.querySelectorAll('button[data-vblock]').forEach(btn => {
        btn.addEventListener('click', () => {
          encDOM.s1Presets.querySelectorAll('button[data-vblock]').forEach(b => b.classList.remove('active'));
          btn.classList.add('active');
          encState.blockSize = parseInt(btn.getAttribute('data-vblock'), 10) || 1;
          if (encDOM.s1BlockInput) encDOM.s1BlockInput.value = String(encState.blockSize);
          renderStageOrderUI();
          updateLiveSingleFramePreview();
        });
      });
    }
    if (encDOM.btnS1Apply && encDOM.s1BlockInput) {
      encDOM.btnS1Apply.addEventListener('click', () => {
        const val = Math.max(1, Math.min(32, parseInt(encDOM.s1BlockInput.value, 10) || 1));
        encState.blockSize = val;
        encDOM.s1BlockInput.value = String(val);
        if (encDOM.s1Presets) {
          encDOM.s1Presets.querySelectorAll('button[data-vblock]').forEach(b => {
            b.classList.toggle('active', parseInt(b.getAttribute('data-vblock'), 10) === val);
          });
        }
        renderStageOrderUI();
        updateLiveSingleFramePreview();
      });
    }

    [encDOM.btnS2Dyn, encDOM.btnS2Seq].forEach(radio => {
      if (!radio) return;
      radio.addEventListener('change', () => {
        encState.stage2Mode = radio.value === 'sequence' ? 'sequence' : 'dynamic';
        if (encDOM.lblS2Dyn) encDOM.lblS2Dyn.classList.toggle('active', encState.stage2Mode === 'dynamic');
        if (encDOM.lblS2Seq) encDOM.lblS2Seq.classList.toggle('active', encState.stage2Mode === 'sequence');
        if (encDOM.s2SeqBox) encDOM.s2SeqBox.style.display = encState.stage2Mode === 'sequence' ? 'block' : 'none';
        renderStageOrderUI();
        renderS2SequenceUI();
        updateLiveSingleFramePreview();
      });
    });

    if (encDOM.s2AllowedGrid) {
      encDOM.s2AllowedGrid.querySelectorAll('input[type="checkbox"]').forEach(chk => {
        chk.addEventListener('change', () => {
          const val = parseInt(chk.value, 10);
          const checked = Array.from(encDOM.s2AllowedGrid.querySelectorAll('input[type="checkbox"]:checked')).map(c => parseInt(c.value, 10));
          if (checked.length === 0) { chk.checked = true; return; }
          if (chk.parentElement) chk.parentElement.classList.toggle('active', chk.checked);
          encState.stage2Allowed = checked;
          if (chk.checked && !encState.stage2Sequence.includes(val)) encState.stage2Sequence.push(val);
          if (!chk.checked) encState.stage2Sequence = encState.stage2Sequence.filter(v => v !== val);
          renderStageOrderUI();
          renderS2SequenceUI();
          updateLiveSingleFramePreview();
        });
      });
    }
    if (encDOM.btnS2ResetSeq) {
      encDOM.btnS2ResetSeq.addEventListener('click', () => {
        encState.stage2Sequence = encState.stage2Allowed.slice().sort((a, b) => a - b);
        renderS2SequenceUI();
        updateLiveSingleFramePreview();
      });
    }

    if (encDOM.kSelect) {
      encDOM.kSelect.addEventListener('change', () => {
        encState.k = parseInt(encDOM.kSelect.value, 10) || 2;
        renderS3BitMap();
        updateLiveSingleFramePreview();
      });
    }
    [encDOM.chkS3R, encDOM.chkS3G, encDOM.chkS3B].forEach(chk => {
      if (!chk) return;
      chk.addEventListener('change', () => {
        if (!encDOM.chkS3R.checked && !encDOM.chkS3G.checked && !encDOM.chkS3B.checked) {
          chk.checked = true; return;
        }
        encState.s3R = encDOM.chkS3R.checked;
        encState.s3G = encDOM.chkS3G.checked;
        encState.s3B = encDOM.chkS3B.checked;
        updateLiveSingleFramePreview();
      });
    });

    renderStageOrderUI();
    renderS2SequenceUI();
    renderS3BitMap();

    // ---- Key selector ----
    if (bridge.setupPwdToggle && encDOM.togglePwd && encDOM.password) {
      bridge.setupPwdToggle(encDOM.togglePwd, encDOM.password);
    }
    if (encDOM.keySelector) {
      encDOM.keySelector.querySelectorAll('.key-selector-card').forEach(btn => {
        btn.addEventListener('click', () => {
          encDOM.keySelector.querySelectorAll('.key-selector-card').forEach(b => b.classList.remove('active'));
          btn.classList.add('active');
          encState.keyType = btn.getAttribute('data-key-type') || 'password';
          if (encDOM.pwdGroup) encDOM.pwdGroup.style.display = encState.keyType === 'password' ? 'block' : 'none';
          if (encDOM.imgKeyGroup) encDOM.imgKeyGroup.style.display = encState.keyType === 'image' ? 'block' : 'none';
        });
      });
    }
    if (encDOM.keyDropZone && encDOM.keyImageInput) {
      encDOM.keyDropZone.addEventListener('click', () => encDOM.keyImageInput.click());
      encDOM.keyImageInput.addEventListener('change', async (e) => {
        const file = e.target.files && e.target.files[0];
        if (!file) return;
        encState.keyImageBytes = new Uint8Array(await file.arrayBuffer());
        if (encDOM.keyDropText) encDOM.keyDropText.innerHTML = `<p style="color:#059669;font-weight:600;">✅ Key Image: ${file.name} (${formatBytes(file.size)})</p>`;
      });
    }

    // ---- Region Selector (4 Modes: Entire Video, Face, Body, Custom ROI) ----
    function refreshRegionUI() {
      const cat = encState.regionCategory;
      if (encDOM.aiSubpanel) encDOM.aiSubpanel.style.display = (cat === 'face' || cat === 'body') ? 'block' : 'none';
      if (encDOM.customRoiSubpanel) encDOM.customRoiSubpanel.style.display = (cat === 'custom') ? 'block' : 'none';
      if (encDOM.manualMaskBar) encDOM.manualMaskBar.style.display = (cat === 'face' || cat === 'body') ? 'flex' : 'none';
      if (encDOM.movingRoiControls) encDOM.movingRoiControls.style.display = (cat === 'custom' && encState.customRoiMode === 'moving') ? 'block' : 'none';
      renderTrackedSubjectsUI();
      renderFrame(encState.currentFrameIdx);
      updateLiveSingleFramePreview();
    }

    if (encDOM.scopeSelector) {
      encDOM.scopeSelector.querySelectorAll('.ai-scope-btn').forEach(btn => {
        btn.addEventListener('click', async () => {
          encDOM.scopeSelector.querySelectorAll('.ai-scope-btn').forEach(b => b.classList.remove('active'));
          btn.classList.add('active');
          encState.regionCategory = btn.getAttribute('data-video-scope') || 'full';
          refreshRegionUI();
          // Run AI scan on demand only when Face or Body is selected and not yet scanned
          if (encState.extractedFrames.length > 0 && !encState.isProcessing) {
            if (encState.regionCategory === 'face' && !encState.faceScanDone) await runAiScan('face');
            if (encState.regionCategory === 'body' && !encState.bodyScanDone) await runAiScan('body');
          }
        });
      });
    }

    [encDOM.btnAiAll, encDOM.btnAiSelected].forEach(btn => {
      if (!btn) return;
      btn.addEventListener('click', () => {
        encState.aiSubMode = btn.getAttribute('data-aimode') || 'all';
        if (encDOM.btnAiAll) encDOM.btnAiAll.className = `btn btn-xs ${encState.aiSubMode === 'all' ? 'btn-primary active' : 'btn-outline'}`;
        if (encDOM.btnAiSelected) encDOM.btnAiSelected.className = `btn btn-xs ${encState.aiSubMode === 'selected' ? 'btn-primary active' : 'btn-outline'}`;
        refreshRegionUI();
      });
    });
    if (encDOM.btnScanAi) {
      encDOM.btnScanAi.addEventListener('click', () => {
        if (encState.regionCategory === 'face' || encState.regionCategory === 'body') {
          runAiScan(encState.regionCategory);
        }
      });
    }

    // Custom ROI controls
    [encDOM.btnRoiStatic, encDOM.btnRoiMoving].forEach(btn => {
      if (!btn) return;
      btn.addEventListener('click', () => {
        encState.customRoiMode = btn.getAttribute('data-roimode') || 'static';
        if (encDOM.btnRoiStatic) encDOM.btnRoiStatic.className = `btn btn-xs ${encState.customRoiMode === 'static' ? 'btn-primary active' : 'btn-outline'}`;
        if (encDOM.btnRoiMoving) encDOM.btnRoiMoving.className = `btn btn-xs ${encState.customRoiMode === 'moving' ? 'btn-primary active' : 'btn-outline'}`;
        refreshRegionUI();
      });
    });
    if (encDOM.btnRoiClear) {
      encDOM.btnRoiClear.addEventListener('click', () => {
        encState.staticRoiRect = null;
        encState.movingKeyframes = [];
        renderMovingKeyframesUI();
        renderFrame(encState.currentFrameIdx);
        updateLiveSingleFramePreview();
      });
    }
    if (encDOM.btnRoiAddKf) {
      encDOM.btnRoiAddKf.addEventListener('click', () => {
        if (!encState.staticRoiRect) {
          showError('Draw a rectangle on the Original Video canvas first, then click Save Keyframe.');
          return;
        }
        const fIdx = encState.currentFrameIdx;
        const tsMs = encState.extractedTimestamps[fIdx] || 0;
        encState.movingKeyframes = encState.movingKeyframes.filter(k => k.frameIdx !== fIdx);
        encState.movingKeyframes.push({ frameIdx: fIdx, timestampMs: tsMs, ...encState.staticRoiRect });
        encState.movingKeyframes.sort((a, b) => a.timestampMs - b.timestampMs);
        renderMovingKeyframesUI();
        renderFrame(fIdx);
        updateLiveSingleFramePreview();
      });
    }

    function renderMovingKeyframesUI() {
      if (encDOM.roiKfCount) encDOM.roiKfCount.textContent = `${encState.movingKeyframes.length} keyframe(s)`;
      if (!encDOM.roiKfList) return;
      encDOM.roiKfList.innerHTML = '';
      encState.movingKeyframes.forEach((kf, idx) => {
        const div = document.createElement('div');
        div.className = 'roi-kf-item';
        div.innerHTML = `
          <span>#${idx + 1} @ ${(kf.timestampMs / 1000).toFixed(2)}s (F${kf.frameIdx + 1}): (${kf.x},${kf.y}) ${kf.width}×${kf.height}</span>
          <button type="button" class="btn btn-xs btn-outline">✕</button>
        `;
        div.querySelector('button').addEventListener('click', () => {
          encState.movingKeyframes.splice(idx, 1);
          renderMovingKeyframesUI();
          renderFrame(encState.currentFrameIdx);
          updateLiveSingleFramePreview();
        });
        encDOM.roiKfList.appendChild(div);
      });
    }

    // Manual mask brush toggle
    if (encDOM.manualMaskBar) {
      encDOM.manualMaskBar.querySelectorAll('button[data-brush]').forEach(btn => {
        btn.addEventListener('click', () => {
          encState.brushMode = btn.getAttribute('data-brush') || 'off';
          encDOM.manualMaskBar.querySelectorAll('button[data-brush]').forEach(b => {
            b.className = `btn btn-xs ${b.getAttribute('data-brush') === encState.brushMode ? 'btn-primary' : 'btn-outline'}`;
          });
        });
      });
    }

    // Canvas mouse interaction (Custom ROI draw + Manual Mask brush)
    if (encDOM.canvasOrig) {
      const getCanvasXY = (ev) => {
        const rect = encDOM.canvasOrig.getBoundingClientRect();
        const x = Math.max(0, Math.min(encState.extractedW - 1, Math.round((ev.clientX - rect.left) * (encState.extractedW / Math.max(1, rect.width)))));
        const y = Math.max(0, Math.min(encState.extractedH - 1, Math.round((ev.clientY - rect.top) * (encState.extractedH / Math.max(1, rect.height)))));
        return { x, y };
      };
      const paintBrush = (pt) => {
        const fIdx = encState.currentFrameIdx;
        const w = encState.extractedW, h = encState.extractedH;
        const m = encState.manualMaskEdits.has(fIdx) ? encState.manualMaskEdits.get(fIdx) : buildFrameMask(fIdx);
        const radius = Math.max(8, Math.round(Math.min(w, h) * 0.04));
        const val = encState.brushMode === 'add' ? 1 : 0;
        for (let dy = -radius; dy <= radius; dy++) {
          for (let dx = -radius; dx <= radius; dx++) {
            if (dx * dx + dy * dy <= radius * radius) {
              const nx = pt.x + dx, ny = pt.y + dy;
              if (nx >= 0 && nx < w && ny >= 0 && ny < h) m[ny * w + nx] = val;
            }
          }
        }
        encState.manualMaskEdits.set(fIdx, m);
        renderFrame(fIdx);
      };

      encDOM.canvasOrig.addEventListener('mousedown', (ev) => {
        if (!encState.extractedFrames.length) return;
        const pt = getCanvasXY(ev);
        if (encState.regionCategory === 'custom') {
          encState.isDrawingRoi = true;
          encState.roiDragStart = pt;
          encState.staticRoiRect = { x: pt.x, y: pt.y, width: 2, height: 2 };
        } else if (encState.brushMode !== 'off') {
          encState.isDrawingRoi = true;
          paintBrush(pt);
        }
      });
      encDOM.canvasOrig.addEventListener('mousemove', (ev) => {
        if (!encState.isDrawingRoi) return;
        const pt = getCanvasXY(ev);
        if (encState.regionCategory === 'custom' && encState.roiDragStart) {
          const x0 = Math.min(encState.roiDragStart.x, pt.x);
          const y0 = Math.min(encState.roiDragStart.y, pt.y);
          const w = Math.max(4, Math.abs(pt.x - encState.roiDragStart.x));
          const h = Math.max(4, Math.abs(pt.y - encState.roiDragStart.y));
          encState.staticRoiRect = { x: x0, y: y0, width: w, height: h };
          renderFrame(encState.currentFrameIdx);
        } else if (encState.brushMode !== 'off') {
          paintBrush(pt);
        }
      });
      window.addEventListener('mouseup', () => {
        if (!encState.isDrawingRoi) return;
        encState.isDrawingRoi = false;
        encState.roiDragStart = null;
        updateLiveSingleFramePreview();
      });
    }

    function getUserNormBounds() {
      const preset = parseInt(encDOM.resSelect ? encDOM.resSelect.value : '480', 10) || 480;
      if (preset === 1080) return { maxLandscapeW: 1920, maxLandscapeH: 1080, maxPortraitW: 1080, maxPortraitH: 1920, label: '1080p' };
      if (preset === 720) return { maxLandscapeW: 1280, maxLandscapeH: 720, maxPortraitW: 720, maxPortraitH: 1280, label: '720p' };
      return { maxLandscapeW: 854, maxLandscapeH: 480, maxPortraitW: 480, maxPortraitH: 854, label: '480p' };
    }

    function getUserTargetFps() {
      const fps = parseInt(encDOM.fpsSelect ? encDOM.fpsSelect.value : '15', 10) || 15;
      return [15, 24, 30].includes(fps) ? fps : 15;
    }

    function refreshPendingNormalizationPreview() {
      if (!encState.videoLoaded) return;
      const bounds = getUserNormBounds();
      const fps = getUserTargetFps();
      encState.normInfo = BitEngine.computeNormalizedVideoDimensions(encState.origW, encState.origH, bounds);
      const s = Math.max(0, parseFloat(encDOM.trimStart ? encDOM.trimStart.value : '0') || 0);
      let e = Math.min(encState.origDuration, parseFloat(encDOM.trimEnd ? encDOM.trimEnd.value : String(encState.trimEndSec)) || encState.origDuration);
      if (e <= s) e = Math.min(encState.origDuration, s + 0.5);
      if (e - s > 10.0) e = Math.min(encState.origDuration, s + 10.0);
      const dur = Math.max(0.05, e - s);
      const estFrames = Math.max(1, Math.min(300, Math.round(dur * fps)));

      if (encDOM.trimDurBadge) encDOM.trimDurBadge.textContent = `${dur.toFixed(2)}s selected`;
      if (encDOM.metaRes) encDOM.metaRes.textContent = `${encState.normInfo.width} × ${encState.normInfo.height} (${bounds.label} ${encState.normInfo.orientation})`;
      if (encDOM.metaFps) encDOM.metaFps.textContent = `${fps} FPS`;
      if (encDOM.metaFrames) encDOM.metaFrames.textContent = `${estFrames} frames`;

      if (encDOM.normNotice && encDOM.normNoticeText) {
        encDOM.normNotice.style.display = 'flex';
        const downMsg = encState.normInfo.wasDownscaled
          ? `Will normalize from ${encState.origW}×${encState.origH} to ${encState.normInfo.width}×${encState.normInfo.height} (${bounds.label}) at ${fps} FPS.`
          : `Original resolution (${encState.normInfo.width}×${encState.normInfo.height}) preserved without upscaling at ${fps} FPS.`;
        const readyMsg = encState.extractedFrames.length
          ? ' Click "Apply Settings & Prepare Video Frames" if you changed Resolution, FPS, or Trim.'
          : ' Choose your preferred Resolution (480p / 720p / 1080p) and FPS (15 / 24 / 30), then click "Apply Settings & Prepare Video Frames".';
        encDOM.normNoticeText.textContent = `${downMsg}${readyMsg}`;
      }
    }

    if (encDOM.resSelect) encDOM.resSelect.addEventListener('change', refreshPendingNormalizationPreview);
    if (encDOM.fpsSelect) encDOM.fpsSelect.addEventListener('change', refreshPendingNormalizationPreview);
    if (encDOM.trimStart) encDOM.trimStart.addEventListener('input', refreshPendingNormalizationPreview);
    if (encDOM.trimEnd) encDOM.trimEnd.addEventListener('input', refreshPendingNormalizationPreview);

    // ---- Video Upload (Does NOT auto-normalize; lets user pick 480p/720p/1080p & 15/24/30 FPS first!) ----
    function handleVideoFile(file) {
      if (!file) return;
      showError(null);
      stopPlayback();
      const isVideo = (file.type && file.type.startsWith('video/')) || /\.(mp4|webm|mov|m4v)$/i.test(file.name);
      if (!isVideo) { showError(`Unsupported file "${file.name}". Please upload an MP4 or WebM video.`); return; }
      if (file.size > 120 * 1024 * 1024) { showError(`File size (${formatBytes(file.size)}) exceeds the 120 MB browser limit.`); return; }

      encState.videoFile = file;
      encState.faceScanDone = false;
      encState.bodyScanDone = false;
      encState.manualMaskEdits.clear();
      encState.extractedFrames = [];
      encState.encryptedFrames = [];
      encState.previewFrames = [];
      encState.kxvBytes = null;
      encState.mkvBytes = null;

      if (encState.videoUrl) URL.revokeObjectURL(encState.videoUrl);
      encState.videoUrl = URL.createObjectURL(file);

      encDOM.dropZone.classList.add('has-file');
      if (encDOM.dropIcon) { encDOM.dropIcon.className = 'fa-solid fa-circle-check drop-icon'; encDOM.dropIcon.style.color = '#059669'; }
      if (encDOM.dropText) encDOM.dropText.innerHTML = `✅ <b>Selected:</b> <span style="color:#059669;">${file.name}</span>`;

      const video = encDOM.origPlayer;
      video.src = encState.videoUrl;
      video.muted = false;
      video.controls = true;
      video.playsInline = true;
      video.onloadedmetadata = () => {
        encState.origW = video.videoWidth || 640;
        encState.origH = video.videoHeight || 360;
        encState.origDuration = video.duration || 0;
        encState.trimStartSec = 0;
        encState.trimEndSec = Math.min(10.0, encState.origDuration > 0 ? encState.origDuration : 5.0);

        if (encDOM.trimStart) { encDOM.trimStart.max = String(encState.origDuration.toFixed(2)); encDOM.trimStart.value = '0.0'; }
        if (encDOM.trimEnd) { encDOM.trimEnd.max = String(encState.origDuration.toFixed(2)); encDOM.trimEnd.value = encState.trimEndSec.toFixed(2); }
        if (encDOM.trimBox) encDOM.trimBox.style.display = 'block';

        if (encDOM.metaName) encDOM.metaName.textContent = file.name;
        if (encDOM.metaSize) encDOM.metaSize.textContent = formatBytes(file.size);
        if (encDOM.metaFormat) encDOM.metaFormat.textContent = file.type || file.name.split('.').pop().toUpperCase();
        if (encDOM.metaDuration) encDOM.metaDuration.textContent = `${encState.origDuration.toFixed(2)}s`;
        if (encDOM.metaOrigRes) encDOM.metaOrigRes.textContent = `${encState.origW} × ${encState.origH}`;
        if (encDOM.metaOrigFps) encDOM.metaOrigFps.textContent = 'Source Variable / Browser Decoded';
        if (encDOM.metaAudio) encDOM.metaAudio.textContent = 'Pending extraction';
        if (encDOM.metaChip) encDOM.metaChip.style.display = 'grid';

        // Show raw uploaded video in the preview player first — wait for user to choose 480p/720p/1080p & 15/24/30 FPS!
        if (encDOM.phOrig) encDOM.phOrig.style.display = 'none';
        if (encDOM.canvasOrig) encDOM.canvasOrig.style.display = 'none';
        if (encDOM.scrubberBox) encDOM.scrubberBox.style.display = 'none';
        video.style.display = 'block';
        if (encDOM.origTime) encDOM.origTime.textContent = `Original (${encState.origDuration.toFixed(2)}s) — Choose settings & click Prepare`;
        if (encDOM.btnProcess) encDOM.btnProcess.disabled = true;

        encState.videoLoaded = true;
        refreshPendingNormalizationPreview();
      };
      video.onerror = () => showError(`Browser could not decode "${file.name}". Please upload a standard MP4 (H.264) or WebM video.`);
    }

    encDOM.dropZone.addEventListener('dragover', e => { e.preventDefault(); encDOM.dropZone.classList.add('drag-active'); });
    encDOM.dropZone.addEventListener('dragleave', () => encDOM.dropZone.classList.remove('drag-active'));
    encDOM.dropZone.addEventListener('drop', e => {
      e.preventDefault(); encDOM.dropZone.classList.remove('drag-active');
      if (e.dataTransfer.files && e.dataTransfer.files[0]) handleVideoFile(e.dataTransfer.files[0]);
    });
    encDOM.fileInput.addEventListener('change', e => {
      if (e.target.files && e.target.files[0]) handleVideoFile(e.target.files[0]);
      setTimeout(() => { encDOM.fileInput.value = ''; }, 300);
    });

    if (encDOM.btnApplyTrim) {
      encDOM.btnApplyTrim.addEventListener('click', async () => {
        if (!encState.videoLoaded || encState.isProcessing) return;
        let s = Math.max(0, parseFloat(encDOM.trimStart.value) || 0);
        let e = Math.min(encState.origDuration, parseFloat(encDOM.trimEnd.value) || encState.origDuration);
        if (e <= s) e = Math.min(encState.origDuration, s + 0.5);
        if (e - s > 10.0) { e = Math.min(encState.origDuration, s + 10.0); showError('Segment duration clamped to maximum 10.0 seconds.'); }
        else showError(null);
        encState.trimStartSec = s;
        encState.trimEndSec = e;
        encDOM.trimStart.value = s.toFixed(2);
        encDOM.trimEnd.value = e.toFixed(2);
        if (encDOM.trimDurBadge) encDOM.trimDurBadge.textContent = `${(e - s).toFixed(2)}s selected`;
        await extractCurrentSegment();
      });
    }

    async function extractCurrentSegment() {
      if (!encState.videoLoaded || encState.isProcessing) return;
      stopPlayback();
      encState.isProcessing = true;
      encState.cancelRequested = false;
      encState.faceScanDone = false;
      encState.bodyScanDone = false;
      encState.manualMaskEdits.clear();
      encState.encryptedFrames = [];
      encState.previewFrames = [];

      const targetFps = getUserTargetFps();
      const bounds = getUserNormBounds();
      encState.normInfo = BitEngine.computeNormalizedVideoDimensions(encState.origW, encState.origH, bounds);
      if (encDOM.origPlayer) { encDOM.origPlayer.pause(); encDOM.origPlayer.muted = true; }
      if (encDOM.progressBox) encDOM.progressBox.style.display = 'block';
      if (encDOM.btnCancel) encDOM.btnCancel.style.display = 'inline-flex';
      if (encDOM.btnProcess) encDOM.btnProcess.disabled = true;
      if (encDOM.progressStatus) encDOM.progressStatus.innerHTML = `<i class="fa-solid fa-circle-notch fa-spin"></i> Phase 2/6: Extracting normalized ${bounds.label} @ ${targetFps} FPS frames...`;

      const t0 = performance.now();
      const res = await extractNormalizedFramesFromVideo(
        encDOM.origPlayer,
        encState.normInfo.width,
        encState.normInfo.height,
        encState.trimStartSec,
        encState.trimEndSec,
        targetFps,
        (done, total) => {
          const pct = Math.round((done / total) * 100);
          if (encDOM.progressFill) encDOM.progressFill.style.width = `${pct}%`;
          if (encDOM.progressPct) encDOM.progressPct.textContent = `${pct}%`;
          if (encDOM.progressDetails) encDOM.progressDetails.textContent = `Extracted Frame ${done} / ${total}`;
          if (encDOM.progressEta) encDOM.progressEta.textContent = `Elapsed: ${((performance.now() - t0) / 1000).toFixed(1)}s`;
        },
        () => encState.cancelRequested
      );

      encState.extractedW = res.width;
      encState.extractedH = res.height;
      encState.extractedFps = res.fps;
      encState.extractedFrames = res.frames;
      encState.extractedTimestamps = res.timestampsMs;
      if (encDOM.metaFrames) encDOM.metaFrames.textContent = `${res.frames.length} frames`;

      // Extract preserved unencrypted audio if present
      const audioRes = await extractPreservedAudioFromFile(encState.videoFile, encState.trimStartSec, encState.trimEndSec);
      encState.audioBytes = audioRes.audioBytes;
      encState.audioMeta = audioRes.audioMeta;
      if (encDOM.metaAudio) encDOM.metaAudio.textContent = audioRes.hasAudio ? `Preserved (${formatBytes(audioRes.audioBytes.byteLength)})` : 'No audio track';
      if (encDOM.audioNotice) encDOM.audioNotice.style.display = audioRes.hasAudio ? 'flex' : 'none';

      if (encDOM.scrubberBox && encDOM.slider) {
        encDOM.scrubberBox.style.display = 'block';
        encDOM.slider.max = String(Math.max(0, res.frames.length - 1));
        encDOM.slider.value = '0';
      }
      if (encDOM.btnPlay) encDOM.btnPlay.disabled = false;
      if (encDOM.btnPause) encDOM.btnPause.disabled = false;
      if (encDOM.btnReset) encDOM.btnReset.disabled = false;
      if (encDOM.btnScanAi) encDOM.btnScanAi.disabled = false;
      if (encDOM.btnGenPreview) encDOM.btnGenPreview.disabled = false;
      if (encDOM.btnProcess) encDOM.btnProcess.disabled = false;
      if (encDOM.btnCancel) encDOM.btnCancel.style.display = 'none';
      if (encDOM.progressStatus) encDOM.progressStatus.innerHTML = `<i class="fa-solid fa-circle-check" style="color:var(--accent-emerald);"></i> Ready: ${res.frames.length} normalized frames (${res.width}×${res.height} @ ${res.fps} FPS)`;

      encState.isProcessing = false;
      encState.currentFrameIdx = 0;
      renderFrame(0);
      updateLiveSingleFramePreview();

      if (encState.regionCategory === 'face' || encState.regionCategory === 'body') {
        await runAiScan(encState.regionCategory);
      }
    }

    async function runAiScan(kind) {
      if (!encState.extractedFrames.length || encState.isProcessing) return;
      const detectFn = kind === 'body' ? bridge.detectBodiesInVideoFrame : bridge.detectFacesInVideoFrame;
      if (!detectFn || !bridge.trackFacesAcrossVideoFrames) {
        showError('AI detection module is still loading. Please try again in a moment.');
        return;
      }
      encState.isProcessing = true;
      encState.cancelRequested = false;
      // Show inline AI progress bar RIGHT AT THE TOP of the Region section (no scrolling down!)
      if (encDOM.aiInlineProgress) encDOM.aiInlineProgress.style.display = 'block';
      if (encDOM.btnProcess) encDOM.btnProcess.disabled = true;
      if (encDOM.aiStatusBadge) encDOM.aiStatusBadge.innerHTML = `<i class="fa-solid fa-circle-notch fa-spin"></i> Scanning ${kind === 'body' ? 'Bodies' : 'Faces'}...`;
      if (encDOM.aiInlineStatus) encDOM.aiInlineStatus.innerHTML = `<i class="fa-solid fa-wand-magic-sparkles fa-spin"></i> Multi-Model Canny/Scharr/MediaPipe AI scanning ${kind === 'body' ? 'bodies' : 'faces'}...`;

      const w = encState.extractedW, h = encState.extractedH;
      const tmp = document.createElement('canvas');
      tmp.width = w; tmp.height = h;
      const tCtx = tmp.getContext('2d', { willReadFrequently: true });
      const rawPerFrame = [];
      const total = encState.extractedFrames.length;
      const t0 = performance.now();

      for (let i = 0; i < total; i++) {
        if (encState.cancelRequested) break;
        tCtx.putImageData(encState.extractedFrames[i], 0, 0);
        let dets = [];
        try { dets = await detectFn(tmp, w, h); } catch (_) {}
        rawPerFrame.push(dets);
        const pct = Math.round(((i + 1) / total) * 100);
        if (encDOM.aiInlineFill) encDOM.aiInlineFill.style.width = `${pct}%`;
        if (encDOM.aiInlinePct) encDOM.aiInlinePct.textContent = `${pct}%`;
        if (encDOM.aiInlineDetails) encDOM.aiInlineDetails.textContent = `Frame ${i + 1} / ${total} (${dets.length} ${kind === 'body' ? 'body' : 'face'}${dets.length === 1 ? '' : 's'} detected)`;
        if (encDOM.aiInlineEta) encDOM.aiInlineEta.textContent = `Elapsed: ${((performance.now() - t0) / 1000).toFixed(1)}s`;
        if (i % 2 === 0) await new Promise(r => setTimeout(r, 0));
      }

      if (!encState.cancelRequested) {
        const tracking = bridge.trackFacesAcrossVideoFrames(rawPerFrame, w, h);
        if (kind === 'face') {
          encState.faceTrackedFrames = tracking.trackedFrames;
          encState.faceTrackSummaries = tracking.trackSummaries;
          encState.faceSelectedIds = new Set(tracking.trackSummaries.map(t => t.trackId));
          encState.faceScanDone = true;
          if (encDOM.subFaceCount) encDOM.subFaceCount.textContent = `${tracking.trackSummaries.length} tracked face(s)`;
        } else {
          encState.bodyTrackedFrames = tracking.trackedFrames;
          encState.bodyTrackSummaries = tracking.trackSummaries;
          encState.bodySelectedIds = new Set(tracking.trackSummaries.map(t => t.trackId));
          encState.bodyScanDone = true;
          if (encDOM.subBodyCount) encDOM.subBodyCount.textContent = `${tracking.trackSummaries.length} tracked body(s)`;
        }
        if (encDOM.trackingWarning && encDOM.trackingWarningText) {
          if (tracking.lowConfidenceFrames.length > 0) {
            encDOM.trackingWarning.style.display = 'flex';
            encDOM.trackingWarningText.textContent = `Low tracking confidence on frame(s) ${tracking.lowConfidenceFrames.slice(0, 8).join(', ')}. Use the frame slider or Manual Mask Fix to review.`;
          } else {
            encDOM.trackingWarning.style.display = 'none';
          }
        }
        if (encDOM.aiStatusBadge) encDOM.aiStatusBadge.innerHTML = `<i class="fa-solid fa-circle-check" style="color:var(--accent-emerald);"></i> ${tracking.trackSummaries.length} Tracked`;
        if (encDOM.aiInlineStatus) encDOM.aiInlineStatus.innerHTML = `<i class="fa-solid fa-circle-check" style="color:var(--accent-emerald);"></i> Multi-Model AI Scan Complete: ${tracking.trackSummaries.length} Tracked ${kind === 'body' ? 'Body' : 'Face'}(s)`;
      } else {
        if (encDOM.aiInlineStatus) encDOM.aiInlineStatus.innerHTML = `<i class="fa-solid fa-stop"></i> AI Scan Cancelled`;
      }

      encState.isProcessing = false;
      if (encDOM.btnProcess) encDOM.btnProcess.disabled = false;
      renderTrackedSubjectsUI();
      renderFrame(encState.currentFrameIdx);
      updateLiveSingleFramePreview();
    }

    if (encDOM.btnAiInlineCancel) {
      encDOM.btnAiInlineCancel.addEventListener('click', () => { encState.cancelRequested = true; });
    }
    if (encDOM.btnAiSelectAll) {
      encDOM.btnAiSelectAll.addEventListener('click', () => {
        const isFace = encState.regionCategory === 'face';
        const summaries = isFace ? encState.faceTrackSummaries : encState.bodyTrackSummaries;
        const set = isFace ? encState.faceSelectedIds : encState.bodySelectedIds;
        summaries.forEach(t => set.add(t.trackId));
        encState.aiSubMode = 'all';
        renderTrackedSubjectsUI();
        renderFrame(encState.currentFrameIdx);
        updateLiveSingleFramePreview();
      });
    }
    if (encDOM.btnAiDeselectAll) {
      encDOM.btnAiDeselectAll.addEventListener('click', () => {
        const isFace = encState.regionCategory === 'face';
        const set = isFace ? encState.faceSelectedIds : encState.bodySelectedIds;
        set.clear();
        encState.aiSubMode = 'selected';
        renderTrackedSubjectsUI();
        renderFrame(encState.currentFrameIdx);
        updateLiveSingleFramePreview();
      });
    }
    if (encDOM.aiFrameSlider) {
      encDOM.aiFrameSlider.addEventListener('input', () => {
        stopPlayback();
        const idx = parseInt(encDOM.aiFrameSlider.value, 10) || 0;
        if (encDOM.slider) encDOM.slider.value = String(idx);
        if (encDOM.aiFrameSelect) encDOM.aiFrameSelect.value = String(idx);
        renderFrame(idx);
        updateLiveSingleFramePreview();
      });
    }
    if (encDOM.aiFrameSelect) {
      encDOM.aiFrameSelect.addEventListener('change', () => {
        stopPlayback();
        const idx = parseInt(encDOM.aiFrameSelect.value, 10) || 0;
        if (encDOM.slider) encDOM.slider.value = String(idx);
        if (encDOM.aiFrameSlider) encDOM.aiFrameSlider.value = String(idx);
        renderFrame(idx);
        updateLiveSingleFramePreview();
      });
    }

    function renderTrackedSubjectsUI() {
      if (!encDOM.trackedBox || !encDOM.trackedList) return;
      const isFace = encState.regionCategory === 'face';
      const isBody = encState.regionCategory === 'body';
      if (!isFace && !isBody) {
        encDOM.trackedBox.style.display = 'none';
        if (encDOM.aiFrameBar) encDOM.aiFrameBar.style.display = 'none';
        return;
      }
      const summaries = isFace ? encState.faceTrackSummaries : encState.bodyTrackSummaries;
      const trackedFrames = isFace ? encState.faceTrackedFrames : encState.bodyTrackedFrames;
      const selectedIds = isFace ? encState.faceSelectedIds : encState.bodySelectedIds;
      const scanDone = isFace ? encState.faceScanDone : encState.bodyScanDone;

      if (encDOM.trackedBadge) encDOM.trackedBadge.textContent = `${summaries.length} Tracked`;
      // Auto-show Tracked Subjects box whenever AI scan found subjects (so user can choose IDs immediately!)
      encDOM.trackedBox.style.display = (scanDone && summaries.length > 0) ? 'block' : 'none';
      encDOM.trackedList.innerHTML = '';

      summaries.forEach(tr => {
        const label = document.createElement('label');
        const checked = selectedIds.has(tr.trackId);
        label.className = `tracked-person-card ${checked ? 'selected' : ''}`;
        label.style.borderColor = checked ? tr.color : '';

        // Crop thumbnail from best frame so user can visually recognize each tracked Face/Body ID!
        const thumbCanvas = document.createElement('canvas');
        thumbCanvas.width = 38; thumbCanvas.height = 38;
        thumbCanvas.className = 'tracked-person-thumb';
        const fData = encState.extractedFrames[tr.thumbFrameIdx];
        if (fData && tr.thumbBbox) {
          const tmp = document.createElement('canvas');
          tmp.width = encState.extractedW; tmp.height = encState.extractedH;
          tmp.getContext('2d').putImageData(fData, 0, 0);
          const bb = tr.thumbBbox;
          const bw = Math.max(12, bb.x1 - bb.x0), bh = Math.max(12, bb.y1 - bb.y0);
          const pad = Math.max(bw, bh) * 0.2;
          const sx = Math.max(0, bb.x0 - pad), sy = Math.max(0, bb.y0 - pad);
          const sw = Math.min(encState.extractedW - sx, bw + pad * 2);
          const sh = Math.min(encState.extractedH - sy, bh + pad * 2);
          thumbCanvas.getContext('2d').drawImage(tmp, sx, sy, sw, sh, 0, 0, 38, 38);
        }

        const chk = document.createElement('input');
        chk.type = 'checkbox';
        chk.checked = checked;
        chk.style.accentColor = tr.color;
        chk.addEventListener('change', () => {
          if (chk.checked) selectedIds.add(tr.trackId);
          else selectedIds.delete(tr.trackId);
          encState.aiSubMode = (selectedIds.size === summaries.length) ? 'all' : 'selected';
          if (encDOM.btnAiAll) encDOM.btnAiAll.className = `btn btn-xs ${encState.aiSubMode === 'all' ? 'btn-primary active' : 'btn-outline'}`;
          if (encDOM.btnAiSelected) encDOM.btnAiSelected.className = `btn btn-xs ${encState.aiSubMode === 'selected' ? 'btn-primary active' : 'btn-outline'}`;
          label.classList.toggle('selected', chk.checked);
          label.style.borderColor = chk.checked ? tr.color : '';
          renderFrame(encState.currentFrameIdx);
          updateLiveSingleFramePreview();
        });
        const info = document.createElement('div');
        info.className = 'tracked-person-info';
        info.innerHTML = `<span class="tracked-person-title" style="color:${tr.color};">${isFace ? 'Face' : 'Body'} #${tr.trackId}</span><span class="tracked-person-sub">Frames ${tr.firstFrame}–${tr.lastFrame} (${tr.frameCount}f)</span>`;
        label.appendChild(chk);
        label.appendChild(thumbCanvas);
        label.appendChild(info);
        encDOM.trackedList.appendChild(label);
      });

      // Populate Detected-Frames Quick Slider & Frame Jump Dropdown
      if (encDOM.aiFrameBar && scanDone && encState.extractedFrames.length > 0) {
        encDOM.aiFrameBar.style.display = 'block';
        const totalF = encState.extractedFrames.length;
        let framesWithDet = 0;
        if (encDOM.aiFrameSelect) {
          encDOM.aiFrameSelect.innerHTML = '';
          for (let i = 0; i < totalF; i++) {
            const count = (trackedFrames[i] || []).length;
            if (count > 0) framesWithDet++;
            const ts = ((encState.extractedTimestamps[i] || 0) / 1000).toFixed(2);
            const opt = document.createElement('option');
            opt.value = String(i);
            opt.textContent = `Frame ${i + 1}/${totalF} (${ts}s) — ${count} ${isFace ? 'face' : 'body'}${count === 1 ? '' : 's'}`;
            encDOM.aiFrameSelect.appendChild(opt);
          }
          encDOM.aiFrameSelect.value = String(encState.currentFrameIdx);
        }
        if (encDOM.aiDetectedSummary) {
          encDOM.aiDetectedSummary.innerHTML = `<i class="fa-solid fa-film"></i> <b>Total ${totalF} frames</b> · Detected in ${framesWithDet} frame(s)`;
        }
        if (encDOM.aiFrameSlider) {
          encDOM.aiFrameSlider.max = String(Math.max(0, totalF - 1));
          encDOM.aiFrameSlider.value = String(encState.currentFrameIdx);
        }
      } else if (encDOM.aiFrameBar) {
        encDOM.aiFrameBar.style.display = 'none';
      }
    }

    function renderFrame(frameIdx) {
      if (!encState.extractedFrames.length) return;
      const idx = Math.max(0, Math.min(encState.extractedFrames.length - 1, frameIdx));
      encState.currentFrameIdx = idx;
      if (encDOM.aiFrameSlider) encDOM.aiFrameSlider.value = String(idx);
      if (encDOM.aiFrameSelect) encDOM.aiFrameSelect.value = String(idx);
      const w = encState.extractedW, h = encState.extractedH;
      const tsSec = ((encState.extractedTimestamps[idx] || 0) / 1000).toFixed(2);
      const totalF = encState.extractedFrames.length;

      if (encDOM.phOrig) encDOM.phOrig.style.display = 'none';
      if (encDOM.origPlayer) encDOM.origPlayer.style.display = 'none';
      if (encDOM.canvasOrig) {
        encDOM.canvasOrig.width = w;
        encDOM.canvasOrig.height = h;
        encDOM.canvasOrig.style.display = 'block';
        const ctx = encDOM.canvasOrig.getContext('2d');
        ctx.putImageData(encState.extractedFrames[idx], 0, 0);

        if (!encDOM.chkOverlay || encDOM.chkOverlay.checked) {
          const scope = getResolvedScope();
          if (scope !== 'full') {
            const mask = buildFrameMask(idx);
            const ov = ctx.createImageData(w, h);
            for (let p = 0; p < w * h; p++) {
              if (mask[p] === 1) {
                const bi = p * 4;
                ov.data[bi] = 16; ov.data[bi + 1] = 185; ov.data[bi + 2] = 129; ov.data[bi + 3] = 70;
              }
            }
            const tmp = document.createElement('canvas'); tmp.width = w; tmp.height = h;
            tmp.getContext('2d').putImageData(ov, 0, 0);
            ctx.drawImage(tmp, 0, 0);

            if (encState.regionCategory === 'custom') {
              const rect = scope === 'custom_moving'
                ? (BitEngine.interpolateMovingRoiRect(encState.movingKeyframes, encState.extractedTimestamps[idx] || 0, w, h) || encState.staticRoiRect)
                : encState.staticRoiRect;
              if (rect) {
                ctx.strokeStyle = '#10b981';
                ctx.lineWidth = 2;
                ctx.strokeRect(rect.x, rect.y, rect.width, rect.height);
              }
            }
          }
        }
      }

      if (encDOM.origTime) encDOM.origTime.textContent = `Frame ${idx + 1} / ${totalF} (${tsSec}s)`;
      if (encDOM.scrubberLabel) encDOM.scrubberLabel.textContent = `Frame ${idx + 1} / ${totalF} (${tsSec}s)`;
      if (encDOM.scrubberFaces) encDOM.scrubberFaces.textContent = `Region: ${getResolvedScope()}`;

      if (encState.previewFrames[idx] && encDOM.canvasPreview) {
        if (encDOM.phPreview) encDOM.phPreview.style.display = 'none';
        encDOM.canvasPreview.width = w; encDOM.canvasPreview.height = h;
        encDOM.canvasPreview.style.display = 'block';
        encDOM.canvasPreview.getContext('2d').putImageData(encState.previewFrames[idx], 0, 0);
      }
      if (encState.encryptedFrames[idx] && encDOM.canvasResult) {
        if (encDOM.phResult) encDOM.phResult.style.display = 'none';
        encDOM.canvasResult.width = w; encDOM.canvasResult.height = h;
        encDOM.canvasResult.style.display = 'block';
        encDOM.canvasResult.getContext('2d').putImageData(encState.encryptedFrames[idx], 0, 0);
        if (encDOM.resultTime) encDOM.resultTime.textContent = `Frame ${idx + 1} / ${totalF} (${tsSec}s)`;
      }
    }

    function updateLiveSingleFramePreview() {
      if (!encState.extractedFrames.length || !encDOM.canvasPreview) return;
      // Clear any stale multi-frame preview cache so live frame preview always reflects the latest settings
      encState.previewFrames = [];
      const idx = encState.currentFrameIdx;
      const cfg = getStageConfig();
      if (!cfg.stage1Enabled && !cfg.stage2Enabled && !cfg.stage3Enabled) return;
      const mask = buildFrameMask(idx);
      const res = BitEngine.encryptVideoFrameSelective(
        encState.extractedFrames[idx], DEMO_KEY_32, DEMO_SALT_16, idx, mask, cfg.k, cfg, 2
      );
      if (encDOM.phPreview) encDOM.phPreview.style.display = 'none';
      encDOM.canvasPreview.width = encState.extractedW;
      encDOM.canvasPreview.height = encState.extractedH;
      encDOM.canvasPreview.style.display = 'block';
      encDOM.canvasPreview.getContext('2d').putImageData(res.imageData, 0, 0);
    }

    // Generate short video preview (illustrative demo key)
    if (encDOM.btnGenPreview) {
      encDOM.btnGenPreview.addEventListener('click', async () => {
        if (!encState.extractedFrames.length) return;
        const cfg = getStageConfig();
        if (!cfg.stage1Enabled && !cfg.stage2Enabled && !cfg.stage3Enabled) {
          showError('Enable at least one encryption stage to generate a preview.');
          return;
        }
        encState.previewCancel = false;
        encState.previewFrames = [];
        encDOM.btnGenPreview.disabled = true;
        if (encDOM.btnCancelPreview) encDOM.btnCancelPreview.style.display = 'inline-flex';
        const total = encState.extractedFrames.length;
        for (let i = 0; i < total; i++) {
          if (encState.previewCancel) break;
          const mask = buildFrameMask(i);
          const res = BitEngine.encryptVideoFrameSelective(
            encState.extractedFrames[i], DEMO_KEY_32, DEMO_SALT_16, i, mask, cfg.k, cfg, 2
          );
          encState.previewFrames.push(res.imageData);
          if (i % 4 === 0) await new Promise(r => setTimeout(r, 0));
        }
        encDOM.btnGenPreview.disabled = false;
        if (encDOM.btnCancelPreview) encDOM.btnCancelPreview.style.display = 'none';
        if (!encState.previewCancel) startPlayback();
      });
    }
    if (encDOM.btnCancelPreview) {
      encDOM.btnCancelPreview.addEventListener('click', () => { encState.previewCancel = true; });
    }

    function startPlayback() {
      stopPlayback();
      if (!encState.extractedFrames.length) return;
      encState.playTimer = setInterval(() => {
        const next = (encState.currentFrameIdx + 1) % encState.extractedFrames.length;
        if (encDOM.slider) encDOM.slider.value = String(next);
        renderFrame(next);
      }, Math.round(1000 / (encState.extractedFps || 15)));
    }

    if (encDOM.slider) encDOM.slider.addEventListener('input', () => { stopPlayback(); renderFrame(parseInt(encDOM.slider.value, 10) || 0); updateLiveSingleFramePreview(); });
    if (encDOM.btnPrev) encDOM.btnPrev.addEventListener('click', () => { stopPlayback(); const n = Math.max(0, encState.currentFrameIdx - 1); if (encDOM.slider) encDOM.slider.value = String(n); renderFrame(n); updateLiveSingleFramePreview(); });
    if (encDOM.btnNext) encDOM.btnNext.addEventListener('click', () => { stopPlayback(); const n = Math.min(encState.extractedFrames.length - 1, encState.currentFrameIdx + 1); if (encDOM.slider) encDOM.slider.value = String(n); renderFrame(n); updateLiveSingleFramePreview(); });
    if (encDOM.btnPlay) encDOM.btnPlay.addEventListener('click', startPlayback);
    if (encDOM.btnPause) encDOM.btnPause.addEventListener('click', stopPlayback);
    if (encDOM.btnReset) encDOM.btnReset.addEventListener('click', () => { stopPlayback(); if (encDOM.slider) encDOM.slider.value = '0'; renderFrame(0); updateLiveSingleFramePreview(); });
    if (encDOM.chkOverlay) encDOM.chkOverlay.addEventListener('change', () => renderFrame(encState.currentFrameIdx));
    if (encDOM.btnFsOrig) encDOM.btnFsOrig.addEventListener('click', () => requestFullscreenEl(encDOM.canvasOrig));
    if (encDOM.btnFsRes) encDOM.btnFsRes.addEventListener('click', () => requestFullscreenEl(encDOM.canvasResult));
    if (encDOM.btnCancel) encDOM.btnCancel.addEventListener('click', () => { encState.cancelRequested = true; });

    // ---- Execute Video Encryption (Self-Describing FFV1 v3 MKV) ----
    if (encDOM.btnProcess) {
      encDOM.btnProcess.addEventListener('click', async () => {
        showError(null);
        stopPlayback();
        if (!encState.extractedFrames.length) { showError('Please upload a short video first.'); return; }
        const cfg = getStageConfig();
        if (!cfg.stage1Enabled && !cfg.stage2Enabled && !cfg.stage3Enabled) {
          showError('At least one encryption stage (Stage 1, 2, or 3) must be enabled.');
          return;
        }
        const pwd = encDOM.password ? encDOM.password.value : '';
        if (encState.keyType === 'password' && !pwd) {
          setInlinePasswordError(encDOM.password, 'Please enter a password (min 8 chars: uppercase, lowercase, number & special char).');
          if (encDOM.password) encDOM.password.focus();
          return;
        }
        if (encState.keyType === 'password') {
          const pwdCheck = validateStrongTextPassword(pwd);
          if (!pwdCheck.valid) {
            setInlinePasswordError(encDOM.password, pwdCheck.message);
            if (encDOM.password) encDOM.password.focus();
            return;
          }
          setInlinePasswordError(encDOM.password, '');
        }
        if (encState.keyType === 'image' && (!encState.keyImageBytes || !encState.keyImageBytes.length)) { showError('Please upload a Key Image.'); return; }

        encState.isProcessing = true;
        encState.cancelRequested = false;
        encDOM.btnProcess.disabled = true;
        if (encDOM.btnCancel) encDOM.btnCancel.style.display = 'inline-flex';
        if (encDOM.progressBox) encDOM.progressBox.style.display = 'block';
        const t0 = performance.now();

        try {
          if (encDOM.progressStatus) encDOM.progressStatus.innerHTML = '<i class="fa-solid fa-lock fa-spin"></i> Phase 4/6: Encrypting RGB frames &amp; encoding FFV1 v3 MKV...';
          const framesInput = encState.extractedFrames.map((img, i) => ({
            imageData: img,
            mask: buildFrameMask(i),
            timestampMs: encState.extractedTimestamps[i] || Math.round((i * 1000) / encState.extractedFps)
          }));

          const scope = getResolvedScope();
          const keySource = encState.keyType === 'image' ? encState.keyImageBytes : pwd;
          const abortCtrl = { get aborted() { return encState.cancelRequested; } };
          let sourceVideoBytes = null;
          let sourceExt = 'mp4';
          if (encState.videoFile) {
            try {
              sourceVideoBytes = new Uint8Array(await encState.videoFile.arrayBuffer());
              sourceExt = (encState.videoFile.name.split('.').pop() || 'mp4').toLowerCase();
            } catch (_) {}
          }

          const encoded = await MkvFFV1Engine.encryptFramesToMkvFFV1(BitEngine, MkvEBML, framesInput, keySource, {
            stageConfig: cfg,
            k: cfg.k,
            keyType: encState.keyType === 'image' ? 'image' : 'text',
            scope,
            fps: encState.extractedFps,
            sourceVideoBytes,
            sourceExt,
            audioBytes: encState.audioBytes,
            normalization: {
              originalWidth: encState.origW,
              originalHeight: encState.origH,
              originalDurationSec: encState.origDuration,
              trimStartSec: encState.trimStartSec,
              trimEndSec: encState.trimEndSec,
              targetResolutionPreset: getUserNormBounds().label,
              wasDownscaled: !!(encState.normInfo && encState.normInfo.wasDownscaled)
            },
            customRoiMeta: encState.regionCategory === 'custom'
              ? { mode: encState.customRoiMode, staticRect: encState.staticRoiRect, keyframes: encState.movingKeyframes }
              : null,
            signal: abortCtrl,
            onStatus: (msg) => {
              if (encDOM.progressStatus) encDOM.progressStatus.innerHTML = `<i class="fa-solid fa-circle-notch fa-spin"></i> ${msg}`;
            },
            onProgress: async (phase, done, total) => {
              const pct = phase === 'mux' ? 92 : Math.round((done / total) * 85);
              if (encDOM.progressFill) encDOM.progressFill.style.width = `${pct}%`;
              if (encDOM.progressPct) encDOM.progressPct.textContent = `${pct}%`;
              if (encDOM.progressDetails) encDOM.progressDetails.textContent = phase === 'mux' ? 'Muxing FFV1 v3 (bgr0) MKV + kxbit_metadata.bin...' : `Encrypting Frame ${done} / ${total}`;
              if (encDOM.progressEta) encDOM.progressEta.textContent = `Elapsed: ${((performance.now() - t0) / 1000).toFixed(1)}s`;
              if (done % 4 === 0) await new Promise(r => setTimeout(r, 0));
            }
          });

          if (encDOM.progressStatus) encDOM.progressStatus.innerHTML = '<i class="fa-solid fa-check-double"></i> Phase 6/6: Validating MKV attachment &amp; structure...';
          if (encDOM.progressFill) encDOM.progressFill.style.width = '100%';
          if (encDOM.progressPct) encDOM.progressPct.textContent = '100%';

          encState.mkvBytes = encoded.mkvBytes;
          encState.kxvBytes = encoded.mkvBytes; // keep download handle unified
          encState.encryptedFrames = encoded.encryptedFrames;

          // Update shared VideoSession for Decrypt, MKV Binary Explorer & Video Frame Explorer
          VideoSession.mkvBytes = encoded.mkvBytes;
          VideoSession.kxvBytes = encoded.mkvBytes;
          VideoSession.kxvInfo = {
            header: {
              version: 2, width: encoded.stats.width, height: encoded.stats.height,
              frameCount: encoded.stats.frameCount, scope, k: cfg.k,
              keyType: encState.keyType === 'image' ? 'image' : 'text',
              hasAudio: !!(encoded.audioInfo && encoded.audioInfo.present),
              iterations: BitEngine.DEFAULT_KDF_ITERATIONS
            },
            stageConfig: cfg,
            metadata: { fps: encoded.stats.fps, timestampsMs: encState.extractedTimestamps.slice() },
            masks: encoded.masks.slice(),
            previewFrames: encoded.encryptedFrames.slice(),
            stats: {
              containerSizeBytes: encoded.stats.mkvSizeBytes,
              frameStorageBytes: encoded.stats.videoPayloadBytes,
              maskStorageBytes: encoded.stats.maskStorageBytes,
              audioStorageBytes: encoded.stats.audioPayloadBytes
            }
          };
          VideoSession.originalFrames = encState.extractedFrames.slice();
          VideoSession.originalFileName = encState.videoFile ? encState.videoFile.name : '';
          VideoSession.originalFileSize = encState.videoFile ? encState.videoFile.size : 0;
          VideoSession.originalWidth = encState.extractedW;
          VideoSession.originalHeight = encState.extractedH;
          VideoSession.originalFps = encState.extractedFps;
          VideoSession.encryptedFrames = encoded.encryptedFrames.slice();
          VideoSession.restoredFrames = [];
          VideoSession.masks = encoded.masks.slice();
          VideoSession.timestampsMs = encState.extractedTimestamps.slice();
          VideoSession.audioBytes = encState.audioBytes;
          VideoSession.fileName = 'KXBIT_Encrypted.mkv';

          if (encDOM.kxvSummary && encDOM.kxvSummaryText) {
            encDOM.kxvSummary.style.display = 'block';
            encDOM.kxvSummaryText.innerHTML =
              `<b>Self-Describing FFV1 v3 MKV Ready (${formatBytes(encoded.mkvBytes.byteLength)}):</b> ${encoded.stats.frameCount} frames (${encoded.stats.width}×${encoded.stats.height} @ ${encState.extractedFps} FPS, <code>bgr0</code>) · Order: <b>${formatStageOrder(cfg.stageOrder)}</b> · ${formatStageConfigSummary(cfg)} · Attachment <code>kxbit_metadata.bin</code>: ${formatBytes(encoded.stats.metadataSizeBytes)} (Masks: ${formatBytes(encoded.stats.maskStorageBytes)}) · Audio: ${encoded.audioInfo && encoded.audioInfo.present ? `${encoded.audioInfo.mode} (unencrypted)` : 'None'} · HMAC-SHA-256 Auth Embedded.`;
          }

          if (encDOM.btnDownloadKxv) encDOM.btnDownloadKxv.disabled = false;
          if (encDOM.btnDownloadWebm) encDOM.btnDownloadWebm.disabled = false;
          if (encDOM.btnGotoDecrypt) encDOM.btnGotoDecrypt.style.display = 'inline-flex';
          const btnGotoMkvExp = $('btn-goto-mkv-explorer');
          if (btnGotoMkvExp) {
            btnGotoMkvExp.style.display = 'inline-flex';
            btnGotoMkvExp.onclick = () => {
              stopPlayback();
              const tab = $('tab-btn-mkv-explorer'); if (tab) tab.click();
              if (window.KXBIT_loadMkvInExplorer && encState.mkvBytes) window.KXBIT_loadMkvInExplorer(encState.mkvBytes, 'KXBIT_Encrypted.mkv');
            };
          }
          if (encDOM.btnGotoExplorer) encDOM.btnGotoExplorer.style.display = 'inline-flex';
          if (encDOM.progressStatus) encDOM.progressStatus.innerHTML = `<i class="fa-solid fa-circle-check" style="color:var(--accent-emerald);"></i> FFV1 MKV Encryption Complete in ${((performance.now() - t0) / 1000).toFixed(2)}s!`;

          renderFrame(0);
          startPlayback();
        } catch (err) {
          showError(err.message || 'Video encryption failed.');
        } finally {
          encState.isProcessing = false;
          encDOM.btnProcess.disabled = false;
          if (encDOM.btnCancel) encDOM.btnCancel.style.display = 'none';
        }
      });
    }

    if (encDOM.btnDownloadKxv) {
      encDOM.btnDownloadKxv.addEventListener('click', () => {
        const outBytes = encState.mkvBytes || encState.kxvBytes;
        if (!outBytes) return;
        const isMkv = !!(encState.mkvBytes && MkvEBML.isMkvBytes(encState.mkvBytes));
        const url = URL.createObjectURL(new Blob([outBytes], { type: isMkv ? 'video/x-matroska' : 'application/octet-stream' }));
        const a = document.createElement('a'); a.href = url; a.download = isMkv ? 'KXBIT_Encrypted.mkv' : 'encrypted_video.kxv'; a.click();
        setTimeout(() => URL.revokeObjectURL(url), 2500);
      });
    }
    if (encDOM.btnDownloadWebm) {
      encDOM.btnDownloadWebm.addEventListener('click', () => {
        exportFramesToWebM(encState.encryptedFrames, encState.extractedW, encState.extractedH, encState.extractedFps, 'encrypted_preview_lossy.webm');
      });
    }
    if (encDOM.btnGotoDecrypt) {
      encDOM.btnGotoDecrypt.addEventListener('click', () => {
        stopPlayback();
        const btn = $('tab-btn-video-dec'); if (btn) btn.click();
        if (VideoSession.kxvBytes && window.KXBIT_loadKxvInDecrypt) {
          window.KXBIT_loadKxvInDecrypt(VideoSession.kxvBytes, VideoSession.fileName);
        }
      });
    }
    if (encDOM.btnGotoExplorer) {
      encDOM.btnGotoExplorer.addEventListener('click', () => {
        stopPlayback();
        const btn = $('tab-btn-video-explorer'); if (btn) btn.click();
        if (window.KXBIT_loadVideoExplorerSession) window.KXBIT_loadVideoExplorerSession();
      });
    }
  }

  /* ==========================================================================
     MODULE 2: VIDEO DECRYPTION / RESTORE (.KXV v1 & v2)
     ========================================================================== */
  function initVideoDecryptModule() {
    const bridge = window.KXBIT_VideoBridge || {};
    const $ = id => document.getElementById(id);

    const decDOM = {
      dropZone: $('video-dec-drop-zone'),
      fileInput: $('video-dec-file-input'),
      dropText: $('video-dec-drop-text'),
      dropIcon: $('video-dec-drop-icon'),
      errorBanner: $('video-dec-error-banner'),
      errorText: $('video-dec-error-text'),
      kxvMeta: $('video-dec-kxv-meta'),
      metaName: $('meta-video-dec-name'),
      metaVer: $('meta-video-dec-ver'),
      metaRes: $('meta-video-dec-res'),
      metaFrames: $('meta-video-dec-frames'),
      metaScope: $('meta-video-dec-scope'),
      metaOrder: $('meta-video-dec-order'),
      metaK: $('meta-video-dec-k'),
      metaKeytype: $('meta-video-dec-keytype'),
      metaAudio: $('meta-video-dec-audio'),
      scopeInfo: $('video-dec-scope-info'),
      scopeText: $('video-dec-scope-text'),
      keySelector: $('video-dec-key-selector'),
      pwdGroup: $('video-dec-pwd-group'),
      imgKeyGroup: $('video-dec-imgkey-group'),
      password: $('video-dec-password'),
      togglePwd: $('toggle-video-dec-pwd'),
      keyDropZone: $('video-dec-key-drop-zone'),
      keyImageInput: $('video-dec-key-image-input'),
      keyDropText: $('video-dec-key-drop-text'),
      progressBox: $('video-dec-progress-box'),
      progressStatus: $('video-dec-progress-status'),
      progressPct: $('video-dec-progress-pct'),
      progressFill: $('video-dec-progress-fill'),
      progressDetails: $('video-dec-progress-details'),
      progressEta: $('video-dec-progress-eta'),
      btnProcess: $('btn-process-video-dec'),
      btnCancel: $('btn-cancel-video-dec'),
      canvasOrig: $('canvas-video-dec-orig-frame'),
      phOrig: $('ph-video-dec-orig'),
      origTime: $('video-dec-orig-time'),
      btnFsOrig: $('btn-video-dec-fs-orig'),
      canvasRes: $('canvas-video-dec-result-frame'),
      phRes: $('ph-video-dec-result'),
      resTime: $('video-dec-result-time'),
      btnFsRes: $('btn-video-dec-fs-res'),
      scrubberBox: $('video-dec-scrubber-box'),
      btnPrev: $('btn-video-dec-prev'),
      btnPlay: $('btn-sync-play-dec'),
      btnPause: $('btn-sync-pause-dec'),
      btnNext: $('btn-video-dec-next'),
      btnReset: $('btn-sync-reset-dec'),
      chkShowMask: $('chk-video-dec-show-mask'),
      slider: $('video-dec-frame-slider'),
      scrubberLabel: $('video-dec-scrubber-label'),
      audioPlayer: $('video-dec-audio-player'),
      fidelityCard: $('video-dec-fidelity-card'),
      fidelityTitle: $('video-dec-fidelity-title'),
      fidelityDesc: $('video-dec-fidelity-desc'),
      btnOpenExplorer: $('btn-video-dec-open-explorer'),
      compareDetails: $('video-dec-compare-details'),
      btnCmpSession: $('btn-video-cmp-session'),
      compareFile: $('video-dec-compare-file'),
      compareNote: $('video-dec-compare-note'),
      compareResults: $('video-dec-compare-results'),
      valMse: $('val-vcmp-mse'),
      valPsnr: $('val-vcmp-psnr'),
      valBits: $('val-vcmp-bits'),
      valPixels: $('val-vcmp-pixels'),
      valPct: $('val-vcmp-pct'),
      valFrames: $('val-vcmp-frames'),
      frameSelect: $('vcmp-frame-select'),
      frameDetail: $('vcmp-frame-detail'),
      btnDownloadPng: $('btn-download-video-dec-png'),
      btnDownloadWebm: $('btn-download-video-dec')
    };

    if (!decDOM.dropZone) return;

    const decState = {
      kxvBytes: null,
      kxvInfo: null,
      keyType: 'password',
      keyImageBytes: null,
      encryptedFrames: [],
      restoredFrames: [],
      masks: [],
      timestampsMs: [],
      audioUrl: null,
      currentFrameIdx: 0,
      playTimer: null,
      isProcessing: false,
      cancelRequested: false,
      lastCompareResult: null
    };

    function showError(msg) {
      if (!decDOM.errorBanner || !decDOM.errorText) return;
      if (!msg) { decDOM.errorBanner.style.display = 'none'; decDOM.errorText.textContent = ''; }
      else { decDOM.errorText.textContent = msg; decDOM.errorBanner.style.display = 'flex'; }
    }

    function stopPlayback() {
      if (decState.playTimer) { clearInterval(decState.playTimer); decState.playTimer = null; }
      if (decDOM.audioPlayer && !decDOM.audioPlayer.paused) decDOM.audioPlayer.pause();
    }

    if (bridge.setupPwdToggle && decDOM.togglePwd && decDOM.password) {
      bridge.setupPwdToggle(decDOM.togglePwd, decDOM.password);
    }

    if (decDOM.keySelector) {
      decDOM.keySelector.querySelectorAll('.key-selector-card').forEach(btn => {
        btn.addEventListener('click', () => {
          decDOM.keySelector.querySelectorAll('.key-selector-card').forEach(b => b.classList.remove('active'));
          btn.classList.add('active');
          decState.keyType = btn.getAttribute('data-key-type') || 'password';
          if (decDOM.pwdGroup) decDOM.pwdGroup.style.display = decState.keyType === 'password' ? 'block' : 'none';
          if (decDOM.imgKeyGroup) decDOM.imgKeyGroup.style.display = decState.keyType === 'image' ? 'block' : 'none';
        });
      });
    }
    if (decDOM.keyDropZone && decDOM.keyImageInput) {
      decDOM.keyDropZone.addEventListener('click', () => decDOM.keyImageInput.click());
      decDOM.keyImageInput.addEventListener('change', async (e) => {
        const file = e.target.files && e.target.files[0];
        if (!file) return;
        decState.keyImageBytes = new Uint8Array(await file.arrayBuffer());
        if (decDOM.keyDropText) decDOM.keyDropText.innerHTML = `<p style="color:#059669;font-weight:600;">✅ Key Image: ${file.name} (${formatBytes(file.size)})</p>`;
      });
    }

    async function loadKxvBytes(bytes, fileName) {
      showError(null);
      stopPlayback();
      try {
        const isMkv = !!(window.MkvEBML && MkvEBML.isMkvBytes(bytes));
        const isKxv = BitEngine.isKxvBytes(bytes);
        if (!isMkv && !isKxv) {
          showError(`"${fileName}" is not a valid KXBIT encrypted MKV (.mkv) or legacy .kxv video file.`);
          return;
        }

        decState.isMkv = isMkv;
        decState.kxvBytes = bytes;
        decState.restoredFrames = [];
        decState.restoredAudioBytes = null;

        let hdr, meta, cfg;
        if (isMkv) {
          const { mkvInfo, metaInfo } = await MkvFFV1Engine.inspectEncryptedMkv(BitEngine, MkvEBML, bytes);
          const c = metaInfo.configObj;
          hdr = {
            version: metaInfo.schemaVersion,
            width: metaInfo.width,
            height: metaInfo.height,
            frameCount: metaInfo.frameCount,
            scope: c.encryption.scope,
            k: c.encryption.k,
            keyType: c.kdf.keyType,
            hasAudio: !!(c.audio && c.audio.present)
          };
          meta = { fps: c.container.fps || 15, timestampsMs: c.container.timestampsMs || [], normalization: c.container.normalization };
          cfg = metaInfo.stageConfig;
          decState.kxvInfo = { header: hdr, metadata: meta, stageConfig: cfg, mkvInfo, metaInfo };
          decState.encryptedFrames = []; // decoded on Decrypt via FFmpeg WASM
          decState.masks = metaInfo.masks || [];
          decState.timestampsMs = meta.timestampsMs || [];
          if (decDOM.metaVer) decDOM.metaVer.textContent = `MKV FFV1 v3 (KXBITMKV v${hdr.version}, HMAC-SHA-256)`;
          if (decDOM.metaFrames) decDOM.metaFrames.textContent = `${hdr.frameCount} lossless FFV1 frames`;
          if (decDOM.metaAudio) decDOM.metaAudio.textContent = hdr.hasAudio ? `Preserved (${c.audio.mode}, unencrypted)` : 'None';
        } else {
          const info = await BitEngine.inspectKXVContainer(bytes, true);
          decState.kxvInfo = info;
          decState.encryptedFrames = info.previewFrames || [];
          decState.masks = info.masks || [];
          decState.timestampsMs = (info.metadata && info.metadata.timestampsMs) || [];
          hdr = info.header;
          meta = info.metadata || {};
          cfg = info.stageConfig;
          if (decDOM.metaVer) decDOM.metaVer.textContent = `KXV v${hdr.version} (${hdr.version >= 2 ? 'HMAC-SHA-256' : 'Legacy SHA-256'})`;
          if (decDOM.metaFrames) decDOM.metaFrames.textContent = `${hdr.frameCount} lossless PNG frames`;
          if (decDOM.metaAudio) decDOM.metaAudio.textContent = hdr.hasAudio ? `Preserved (${formatBytes(info.audioBytes.byteLength)})` : 'None';
          if (decState.audioUrl) { URL.revokeObjectURL(decState.audioUrl); decState.audioUrl = null; }
          if (info.audioBytes && info.audioBytes.byteLength > 0 && decDOM.audioPlayer) {
            const mime = (info.audioMeta && info.audioMeta.mimeType) || 'audio/wav';
            decState.audioUrl = URL.createObjectURL(new Blob([info.audioBytes], { type: mime }));
            decDOM.audioPlayer.src = decState.audioUrl;
            decDOM.audioPlayer.style.display = 'inline-block';
          } else if (decDOM.audioPlayer) {
            decDOM.audioPlayer.style.display = 'none';
          }
        }

        if (decDOM.dropZone) decDOM.dropZone.classList.add('has-file');
        if (decDOM.dropText) decDOM.dropText.innerHTML = `✅ <b>Loaded:</b> <span style="color:#059669;">${fileName}</span> (${formatBytes(bytes.byteLength)})`;
        if (decDOM.metaName) decDOM.metaName.textContent = fileName;
        if (decDOM.metaRes) {
          const norm = meta.normalization || {};
          const presetTag = norm.targetResolutionPreset ? ` · ${norm.targetResolutionPreset} max` : '';
          const scaleNote = norm.wasDownscaled
            ? ` (scaled from ${norm.originalWidth}×${norm.originalHeight}${presetTag})`
            : (norm.targetResolutionPreset ? ` (orig preserved${presetTag})` : '');
          decDOM.metaRes.textContent = `${hdr.width} × ${hdr.height} @ ${meta.fps || 15} FPS${scaleNote}`;
        }
        if (decDOM.metaScope) decDOM.metaScope.textContent = hdr.scope || 'full';
        if (decDOM.metaOrder) decDOM.metaOrder.textContent = formatStageOrder(cfg.stageOrder);
        if (decDOM.metaK) decDOM.metaK.textContent = formatStageConfigSummary(cfg);
        if (decDOM.metaKeytype) decDOM.metaKeytype.textContent = hdr.keyType === 'image' ? 'Key Image' : 'Text Password';
        if (decDOM.kxvMeta) decDOM.kxvMeta.style.display = 'grid';

        if (decDOM.scopeInfo && decDOM.scopeText) {
          decDOM.scopeInfo.style.display = 'flex';
          decDOM.scopeText.textContent = `Auto-detected ${isMkv ? 'MKV FFV1 (kxbit_metadata.bin)' : 'KXV'} • ${hdr.scope} · Reversing ${formatStageOrder(cfg.stageOrder.slice().reverse())} automatically using exact stored masks (AI is not rerun).`;
        }

        const targetKey = hdr.keyType === 'image' ? 'image' : 'password';
        decState.keyType = targetKey;
        if (decDOM.keySelector) {
          decDOM.keySelector.querySelectorAll('.key-selector-card').forEach(b => b.classList.toggle('active', b.getAttribute('data-key-type') === targetKey));
        }
        if (decDOM.pwdGroup) decDOM.pwdGroup.style.display = targetKey === 'password' ? 'block' : 'none';
        if (decDOM.imgKeyGroup) decDOM.imgKeyGroup.style.display = targetKey === 'image' ? 'block' : 'none';

        if (decDOM.scrubberBox && decDOM.slider) {
          decDOM.scrubberBox.style.display = 'block';
          decDOM.slider.max = String(Math.max(0, hdr.frameCount - 1));
          decDOM.slider.value = '0';
        }
        if (decDOM.fidelityCard) decDOM.fidelityCard.style.display = 'none';
        if (decDOM.compareDetails) decDOM.compareDetails.style.display = 'none';
        if (decDOM.compareResults) decDOM.compareResults.style.display = 'none';
        if (decDOM.btnProcess) decDOM.btnProcess.disabled = false;
        decState.currentFrameIdx = 0;
        if (decState.encryptedFrames.length) renderDecFrame(0);
      } catch (err) {
        showError(err.message || 'Corrupted or unsupported encrypted video file.');
      }
    }

    window.KXBIT_loadKxvInDecrypt = loadKxvBytes;

    decDOM.dropZone.addEventListener('dragover', e => { e.preventDefault(); decDOM.dropZone.classList.add('drag-active'); });
    decDOM.dropZone.addEventListener('dragleave', () => decDOM.dropZone.classList.remove('drag-active'));
    decDOM.dropZone.addEventListener('drop', async e => {
      e.preventDefault(); decDOM.dropZone.classList.remove('drag-active');
      if (e.dataTransfer.files && e.dataTransfer.files[0]) {
        const f = e.dataTransfer.files[0];
        await loadKxvBytes(new Uint8Array(await f.arrayBuffer()), f.name);
      }
    });
    decDOM.fileInput.addEventListener('change', async e => {
      if (e.target.files && e.target.files[0]) {
        const f = e.target.files[0];
        await loadKxvBytes(new Uint8Array(await f.arrayBuffer()), f.name);
      }
      setTimeout(() => { decDOM.fileInput.value = ''; }, 300);
    });

    function renderDecFrame(frameIdx) {
      if (!decState.encryptedFrames.length || !decState.kxvInfo) return;
      const idx = Math.max(0, Math.min(decState.encryptedFrames.length - 1, frameIdx));
      decState.currentFrameIdx = idx;
      const w = decState.kxvInfo.header.width, h = decState.kxvInfo.header.height;
      const tsSec = ((decState.timestampsMs[idx] || 0) / 1000).toFixed(2);
      const totalF = decState.encryptedFrames.length;

      if (decDOM.phOrig) decDOM.phOrig.style.display = 'none';
      if (decDOM.canvasOrig) {
        decDOM.canvasOrig.width = w; decDOM.canvasOrig.height = h;
        decDOM.canvasOrig.style.display = 'block';
        const ctx = decDOM.canvasOrig.getContext('2d');
        ctx.putImageData(decState.encryptedFrames[idx], 0, 0);
        if (decDOM.chkShowMask && decDOM.chkShowMask.checked && decState.masks[idx]) {
          const m = decState.masks[idx];
          const ov = ctx.createImageData(w, h);
          for (let y = 1; y < h - 1; y++) {
            for (let x = 1; x < w - 1; x++) {
              const p = y * w + x;
              if (m[p] === 1 && (m[p - 1] === 0 || m[p + 1] === 0 || m[p - w] === 0 || m[p + w] === 0)) {
                const bi = p * 4;
                ov.data[bi] = 16; ov.data[bi + 1] = 185; ov.data[bi + 2] = 129; ov.data[bi + 3] = 255;
              }
            }
          }
          const tmp = document.createElement('canvas'); tmp.width = w; tmp.height = h;
          tmp.getContext('2d').putImageData(ov, 0, 0);
          ctx.drawImage(tmp, 0, 0);
        }
      }
      if (decDOM.origTime) decDOM.origTime.textContent = `Frame ${idx + 1} / ${totalF} (${tsSec}s)`;
      if (decDOM.scrubberLabel) decDOM.scrubberLabel.textContent = `Frame ${idx + 1} / ${totalF} (${tsSec}s)`;

      if (decState.restoredFrames[idx] && decDOM.canvasRes) {
        if (decDOM.phRes) decDOM.phRes.style.display = 'none';
        decDOM.canvasRes.width = w; decDOM.canvasRes.height = h;
        decDOM.canvasRes.style.display = 'block';
        decDOM.canvasRes.getContext('2d').putImageData(decState.restoredFrames[idx], 0, 0);
        if (decDOM.resTime) decDOM.resTime.textContent = `Frame ${idx + 1} / ${totalF} (${tsSec}s)`;
      }
    }

    function startDecPlayback() {
      stopPlayback();
      if (!decState.encryptedFrames.length || !decState.kxvInfo) return;
      const fps = (decState.kxvInfo.metadata && decState.kxvInfo.metadata.fps) || 15;
      if (decDOM.audioPlayer && decState.audioUrl) {
        decDOM.audioPlayer.currentTime = (decState.timestampsMs[decState.currentFrameIdx] || 0) / 1000;
        decDOM.audioPlayer.play().catch(() => {});
      }
      decState.playTimer = setInterval(() => {
        const next = (decState.currentFrameIdx + 1) % decState.encryptedFrames.length;
        if (next === 0 && decDOM.audioPlayer && decState.audioUrl) {
          decDOM.audioPlayer.currentTime = 0;
          decDOM.audioPlayer.play().catch(() => {});
        }
        if (decDOM.slider) decDOM.slider.value = String(next);
        renderDecFrame(next);
      }, Math.round(1000 / fps));
    }

    if (decDOM.slider) decDOM.slider.addEventListener('input', () => { stopPlayback(); renderDecFrame(parseInt(decDOM.slider.value, 10) || 0); });
    if (decDOM.btnPrev) decDOM.btnPrev.addEventListener('click', () => { stopPlayback(); const n = Math.max(0, decState.currentFrameIdx - 1); if (decDOM.slider) decDOM.slider.value = String(n); renderDecFrame(n); });
    if (decDOM.btnNext) decDOM.btnNext.addEventListener('click', () => { stopPlayback(); const n = Math.min(decState.encryptedFrames.length - 1, decState.currentFrameIdx + 1); if (decDOM.slider) decDOM.slider.value = String(n); renderDecFrame(n); });
    if (decDOM.btnPlay) decDOM.btnPlay.addEventListener('click', startDecPlayback);
    if (decDOM.btnPause) decDOM.btnPause.addEventListener('click', stopPlayback);
    if (decDOM.btnReset) decDOM.btnReset.addEventListener('click', () => { stopPlayback(); if (decDOM.slider) decDOM.slider.value = '0'; renderDecFrame(0); });
    if (decDOM.chkShowMask) decDOM.chkShowMask.addEventListener('change', () => renderDecFrame(decState.currentFrameIdx));
    if (decDOM.btnFsOrig) decDOM.btnFsOrig.addEventListener('click', () => requestFullscreenEl(decDOM.canvasOrig));
    if (decDOM.btnFsRes) decDOM.btnFsRes.addEventListener('click', () => requestFullscreenEl(decDOM.canvasRes));
    if (decDOM.btnCancel) decDOM.btnCancel.addEventListener('click', () => { decState.cancelRequested = true; });

    // Execute Decryption
    if (decDOM.btnProcess) {
      decDOM.btnProcess.addEventListener('click', async () => {
        showError(null);
        stopPlayback();
        if (!decState.kxvBytes) { showError('Upload a .kxv file first.'); return; }
        const pwd = decDOM.password ? decDOM.password.value : '';
        if (decState.keyType === 'password' && !pwd) { showError('Please enter the decryption password.'); return; }
        if (decState.keyType === 'image' && (!decState.keyImageBytes || !decState.keyImageBytes.length)) { showError('Please upload the matching Key Image.'); return; }

        decState.isProcessing = true;
        decState.cancelRequested = false;
        decDOM.btnProcess.disabled = true;
        if (decDOM.btnCancel) decDOM.btnCancel.style.display = 'inline-flex';
        if (decDOM.progressBox) decDOM.progressBox.style.display = 'block';
        const t0 = performance.now();

        try {
          const keySource = decState.keyType === 'image' ? decState.keyImageBytes : pwd;
          const abortCtrl = { get aborted() { return decState.cancelRequested; } };
          let result;
          if (decState.isMkv) {
            result = await MkvFFV1Engine.decryptMkvFFV1(BitEngine, MkvEBML, decState.kxvBytes, keySource, {
              signal: abortCtrl,
              onStatus: (msg) => {
                if (decDOM.progressStatus) decDOM.progressStatus.innerHTML = `<i class="fa-solid fa-circle-notch fa-spin"></i> ${msg}`;
              },
              onProgress: async (done, total) => {
                const pct = Math.round((done / total) * 100);
                if (decDOM.progressFill) decDOM.progressFill.style.width = `${pct}%`;
                if (decDOM.progressPct) decDOM.progressPct.textContent = `${pct}%`;
                if (decDOM.progressDetails) decDOM.progressDetails.textContent = `Restoring FFV1 Frame ${done} / ${total}`;
                if (decDOM.progressEta) decDOM.progressEta.textContent = `Elapsed: ${((performance.now() - t0) / 1000).toFixed(1)}s`;
                if (done % 4 === 0) await new Promise(r => setTimeout(r, 0));
              }
            });
            decState.encryptedFrames = result.encryptedFrames;
            decState.restoredAudioBytes = result.audioBytes || null;
            if (decState.audioUrl) { URL.revokeObjectURL(decState.audioUrl); decState.audioUrl = null; }
            if (result.audioBytes && result.audioBytes.byteLength > 0 && decDOM.audioPlayer) {
              decState.audioUrl = URL.createObjectURL(new Blob([result.audioBytes], { type: result.audioMimeType || 'audio/wav' }));
              decDOM.audioPlayer.src = decState.audioUrl;
              decDOM.audioPlayer.style.display = 'inline-block';
            }
            result.header = {
              frameCount: result.stats.frameCount,
              width: result.stats.width,
              height: result.stats.height,
              version: 2
            };
          } else {
            result = await BitEngine.decryptKXVContainer(decState.kxvBytes, keySource, {
              signal: abortCtrl,
              onProgress: async (done, total) => {
                const pct = Math.round((done / total) * 100);
                if (decDOM.progressFill) decDOM.progressFill.style.width = `${pct}%`;
                if (decDOM.progressPct) decDOM.progressPct.textContent = `${pct}%`;
                if (decDOM.progressDetails) decDOM.progressDetails.textContent = `Restoring Frame ${done} / ${total}`;
                if (decDOM.progressEta) decDOM.progressEta.textContent = `Elapsed: ${((performance.now() - t0) / 1000).toFixed(1)}s`;
                if (done % 4 === 0) await new Promise(r => setTimeout(r, 0));
              }
            });
            decState.restoredAudioBytes = result.audioBytes || null;
          }

          decState.restoredFrames = result.restoredFrames;
          if (decState.isMkv) VideoSession.mkvBytes = decState.kxvBytes;
          VideoSession.kxvBytes = decState.kxvBytes;
          VideoSession.kxvInfo = decState.kxvInfo;
          VideoSession.encryptedFrames = result.encryptedFrames.slice();
          VideoSession.restoredFrames = result.restoredFrames.slice();
          VideoSession.masks = result.masks.slice();
          VideoSession.timestampsMs = decState.timestampsMs.slice();

          // Clean restoration status card (no automatic MSE/PSNR/Bit metrics displayed)
          if (decDOM.fidelityCard) decDOM.fidelityCard.style.display = 'flex';
          if (decDOM.fidelityTitle) decDOM.fidelityTitle.textContent = `Video Restored & Authenticated (${result.header.frameCount} Frames)`;
          if (decDOM.fidelityDesc) {
            decDOM.fidelityDesc.textContent = `Keyed HMAC-SHA-256 authentication verified. Reversed ${formatStageOrder(result.stageConfig.stageOrder.slice().reverse())} using stored masks without rerunning AI.`;
          }

          // Enable optional comparison section
          if (decDOM.compareDetails) decDOM.compareDetails.style.display = 'block';
          if (decDOM.btnCmpSession) {
            const hasSessionMatch = VideoSession.originalFrames.length === result.restoredFrames.length &&
              VideoSession.originalFrames[0].width === result.header.width &&
              VideoSession.originalFrames[0].height === result.header.height;
            decDOM.btnCmpSession.style.display = hasSessionMatch ? 'inline-flex' : 'none';
          }

          const btnDownloadMkv = $('btn-download-video-dec-mkv');
          if (btnDownloadMkv) {
            btnDownloadMkv.disabled = false;
            btnDownloadMkv.onclick = async () => {
              if (!decState.restoredFrames.length || !decState.kxvInfo) return;
              btnDownloadMkv.disabled = true;
              const origTxt = btnDownloadMkv.innerHTML;
              btnDownloadMkv.innerHTML = '<i class="fa-solid fa-spinner fa-spin"></i> Encoding Lossless FFV1 MKV...';
              try {
                const fps = (decState.kxvInfo.metadata && decState.kxvInfo.metadata.fps) || 15;
                const mkvOut = await MkvFFV1Engine.encodeRestoredMkvFFV1(decState.restoredFrames, fps, decState.restoredAudioBytes);
                const url = URL.createObjectURL(new Blob([mkvOut], { type: 'video/x-matroska' }));
                const a = document.createElement('a'); a.href = url; a.download = 'KXBIT_Restored.mkv'; a.click();
                setTimeout(() => URL.revokeObjectURL(url), 2500);
              } catch (e) {
                showError(e.message || 'Restored MKV export failed.');
              } finally {
                btnDownloadMkv.innerHTML = origTxt;
                btnDownloadMkv.disabled = false;
              }
            };
          }
          if (decDOM.btnDownloadPng) decDOM.btnDownloadPng.disabled = false;
          if (decDOM.btnDownloadWebm) decDOM.btnDownloadWebm.disabled = false;
          if (decDOM.btnPlay) decDOM.btnPlay.disabled = false;
          if (decDOM.btnPause) decDOM.btnPause.disabled = false;
          if (decDOM.btnReset) decDOM.btnReset.disabled = false;
          if (decDOM.progressStatus) decDOM.progressStatus.innerHTML = `<i class="fa-solid fa-circle-check" style="color:var(--accent-emerald);"></i> Restored in ${((performance.now() - t0) / 1000).toFixed(2)}s`;

          renderDecFrame(0);
          startDecPlayback();
        } catch (err) {
          showError(err.message || 'Decryption failed: Wrong key or modified encrypted video.');
          if (decDOM.progressBox) decDOM.progressBox.style.display = 'none';
        } finally {
          decState.isProcessing = false;
          decDOM.btnProcess.disabled = false;
          if (decDOM.btnCancel) decDOM.btnCancel.style.display = 'none';
        }
      });
    }

    // ---- Optional Video Comparison ----
    function displayComparison(cmp, noteText) {
      decState.lastCompareResult = cmp;
      if (decDOM.compareNote) { decDOM.compareNote.style.display = 'flex'; decDOM.compareNote.textContent = noteText; }
      if (decDOM.compareResults) decDOM.compareResults.style.display = 'block';
      const banner = $('vcmp-status-banner');
      const bannerTxt = $('vcmp-status-text');
      if (banner && bannerTxt) {
        banner.className = `vcmp-status-banner ${cmp.exactMatch ? 'exact' : 'diff'}`;
        banner.querySelector('i').className = cmp.exactMatch ? 'fa-solid fa-circle-check' : 'fa-solid fa-triangle-exclamation';
        bannerTxt.textContent = cmp.exactMatch
          ? 'Exact Match — All restored frames match the reference video bit-for-bit (0 differing bits).'
          : `Differences Detected — ${cmp.differingFrames} of ${cmp.frameCount} frame(s) have pixel differences.`;
      }
      if (decDOM.valMse) decDOM.valMse.textContent = cmp.overallMse === 0 ? '0' : cmp.overallMse.toFixed(6);
      if (decDOM.valPsnr) decDOM.valPsnr.textContent = cmp.overallPsnr === Infinity ? '∞ dB' : `${cmp.overallPsnr.toFixed(2)} dB`;
      if (decDOM.valBits) decDOM.valBits.textContent = cmp.totalDifferingBits.toLocaleString();
      if ($('sub-vcmp-bits')) $('sub-vcmp-bits').textContent = `out of ${cmp.totalBits.toLocaleString()} total bits`;
      if (decDOM.valPixels) decDOM.valPixels.textContent = cmp.totalDifferentPixels.toLocaleString();
      if ($('sub-vcmp-pixels')) $('sub-vcmp-pixels').textContent = `out of ${cmp.totalPixels.toLocaleString()} total pixels`;
      if (decDOM.valPct) decDOM.valPct.textContent = cmp.exactMatch ? '100%' : `${cmp.matchingPct.toFixed(4)}%`;
      if (decDOM.valFrames) decDOM.valFrames.textContent = `${cmp.matchingFrames} / ${cmp.frameCount}`;
      if ($('sub-vcmp-frames')) $('sub-vcmp-frames').textContent = `${cmp.differingFrames} differing frame${cmp.differingFrames === 1 ? '' : 's'}`;

      if (decDOM.frameSelect) {
        decDOM.frameSelect.innerHTML = '';
        cmp.perFrame.forEach(pf => {
          const opt = document.createElement('option');
          opt.value = String(pf.frameIndex);
          opt.textContent = `Frame #${pf.frameIndex + 1}: ${pf.exactMatch ? 'Exact Match (0 diff)' : `${pf.differentPixels} diff px · MSE ${pf.mse.toFixed(4)}`}`;
          decDOM.frameSelect.appendChild(opt);
        });
        updatePerFrameDetail(0);
      }
    }

    function updatePerFrameDetail(fIdx) {
      if (!decState.lastCompareResult || !decDOM.frameDetail) return;
      const pf = decState.lastCompareResult.perFrame[fIdx];
      if (!pf) return;
      decDOM.frameDetail.innerHTML = [
        `Frame #${pf.frameIndex + 1} (${pf.width}×${pf.height})`,
        `MSE: ${pf.mse === 0 ? '0' : pf.mse.toFixed(6)}`,
        `PSNR: ${pf.psnr === Infinity ? '∞ dB' : pf.psnr.toFixed(2) + ' dB'}`,
        `Diff Bits: ${pf.differingBits.toLocaleString()}`,
        `Diff Pixels: ${pf.differentPixels.toLocaleString()}`,
        `Match: ${pf.exactMatch ? '100%' : pf.matchingPct.toFixed(4) + '%'}`
      ].map(txt => `<span class="vcmp-pf-pill">${txt}</span>`).join('');
    }

    if (decDOM.frameSelect) {
      decDOM.frameSelect.addEventListener('change', () => updatePerFrameDetail(parseInt(decDOM.frameSelect.value, 10) || 0));
    }

    if (decDOM.btnCmpSession) {
      decDOM.btnCmpSession.addEventListener('click', () => {
        if (!decState.restoredFrames.length || !VideoSession.originalFrames.length) return;
        const cmp = BitEngine.compareVideoFramesDetailed(VideoSession.originalFrames, decState.restoredFrames);
        displayComparison(cmp, 'Normalized Reference Comparison: Compared restored frames directly against the exact normalized frames encrypted in this session.');
      });
    }

    if (decDOM.compareFile) {
      decDOM.compareFile.addEventListener('change', async (e) => {
        const file = e.target.files && e.target.files[0];
        if (!file || !decState.restoredFrames.length || !decState.kxvInfo) return;

        const hdr = decState.kxvInfo.header || {};
        const meta = decState.kxvInfo.metadata || {};
        const norm = meta.normalization || {};
        const fps = meta.fps || 15;
        const targetW = hdr.width;
        const targetH = hdr.height;
        const frameCount = decState.restoredFrames.length;
        const presetLabel = norm.targetResolutionPreset ? ` (${norm.targetResolutionPreset})` : '';

        // If the uploaded file is the exact original video normalized & encrypted in this session
        // at the same target resolution, FPS, and frame count, compare directly against those exact normalized frames.
        const isSameSessionSource = (
          VideoSession.originalFrames.length === frameCount &&
          VideoSession.originalFileName === file.name &&
          VideoSession.originalFileSize === file.size &&
          VideoSession.originalWidth === targetW &&
          VideoSession.originalHeight === targetH &&
          VideoSession.originalFps === fps
        );

        if (isSameSessionSource) {
          const cmp = BitEngine.compareVideoFramesDetailed(VideoSession.originalFrames, decState.restoredFrames);
          displayComparison(
            cmp,
            `Normalized Reference Match (${targetW}×${targetH}${presetLabel} @ ${fps} FPS): Verified uploaded "${file.name}" against the exact normalized frames produced using your selected resolution & FPS.`
          );
          setTimeout(() => { decDOM.compareFile.value = ''; }, 300);
          return;
        }

        // Otherwise decode the uploaded original video using the exact recorded target resolution, FPS, trim window & frame count
        const url = URL.createObjectURL(file);
        const v = document.createElement('video');
        v.muted = true;
        v.playsInline = true;
        v.preload = 'auto';
        v.src = url;
        v.load();
        await new Promise((res, rej) => {
          const onReady = () => { v.removeEventListener('loadeddata', onReady); v.removeEventListener('canplay', onReady); res(); };
          v.addEventListener('loadeddata', onReady, { once: true });
          v.addEventListener('canplay', onReady, { once: true });
          v.onerror = rej;
          setTimeout(onReady, 2500);
        });
        const startSec = norm.trimStartSec || 0;
        const endSec = norm.trimEndSec || (startSec + frameCount / fps);
        const extracted = await extractNormalizedFramesFromVideo(v, targetW, targetH, startSec, endSec, fps, null, null, frameCount);
        URL.revokeObjectURL(url);
        const minLen = Math.min(extracted.frames.length, frameCount);
        const cmp = BitEngine.compareVideoFramesDetailed(extracted.frames.slice(0, minLen), decState.restoredFrames.slice(0, minLen));
        displayComparison(
          cmp,
          `Re-Normalized Original Video Comparison (${targetW}×${targetH}${presetLabel} @ ${fps} FPS, ${minLen} frames): Re-decoded "${file.name}" at the exact target resolution, FPS, and trim window recorded during encryption.`
        );
        setTimeout(() => { decDOM.compareFile.value = ''; }, 300);
      });
    }

    if (decDOM.btnOpenExplorer) {
      decDOM.btnOpenExplorer.addEventListener('click', () => {
        stopPlayback();
        const btn = $('tab-btn-video-explorer'); if (btn) btn.click();
        if (window.KXBIT_loadVideoExplorerSession) window.KXBIT_loadVideoExplorerSession();
      });
    }

    if (decDOM.btnDownloadPng) {
      decDOM.btnDownloadPng.addEventListener('click', () => {
        const idx = decState.currentFrameIdx;
        if (!decState.restoredFrames[idx] || !decState.kxvInfo) return;
        const c = document.createElement('canvas');
        c.width = decState.kxvInfo.header.width; c.height = decState.kxvInfo.header.height;
        c.getContext('2d').putImageData(decState.restoredFrames[idx], 0, 0);
        const a = document.createElement('a'); a.href = c.toDataURL('image/png'); a.download = `restored_frame_${idx + 1}.png`; a.click();
      });
    }
    if (decDOM.btnDownloadWebm) {
      decDOM.btnDownloadWebm.addEventListener('click', () => {
        if (!decState.restoredFrames.length || !decState.kxvInfo) return;
        const fps = (decState.kxvInfo.metadata && decState.kxvInfo.metadata.fps) || 15;
        exportFramesToWebM(decState.restoredFrames, decState.kxvInfo.header.width, decState.kxvInfo.header.height, fps, 'restored_video_playback.webm');
      });
    }
  }

  /* ==========================================================================
     MODULE 3: READ-ONLY VIDEO FRAME EXPLORER
     ========================================================================== */
  function initVideoFrameExplorerModule() {
    const $ = id => document.getElementById(id);
    const vexp = {
      fileInput: $('vexp-file-input'),
      btnLoadSession: $('btn-vexp-load-session'),
      errorBanner: $('vexp-error-banner'),
      errorText: $('vexp-error-text'),
      workspace: $('vexp-workspace'),
      frameTitle: $('vexp-frame-title'),
      viewMode: $('vexp-view-mode'),
      chkMask: $('chk-vexp-mask'),
      canvas: $('canvas-vexp-frame'),
      btnPrev: $('btn-vexp-prev'),
      btnNext: $('btn-vexp-next'),
      scrubberInfo: $('vexp-scrubber-info'),
      slider: $('vexp-frame-slider'),
      pixelSwatch: $('vexp-pixel-swatch'),
      pixelDetails: $('vexp-pixel-details'),
      metaGrid: $('vexp-meta-grid'),
      stageSummary: $('vexp-stage-summary'),
      storageGrid: $('vexp-storage-grid')
    };

    if (!vexp.canvas) return;

    const state = {
      info: null,
      origFrames: [],
      encFrames: [],
      resFrames: [],
      masks: [],
      timestampsMs: [],
      currentIdx: 0
    };

    function showErr(msg) {
      if (!vexp.errorBanner || !vexp.errorText) return;
      if (!msg) { vexp.errorBanner.style.display = 'none'; }
      else { vexp.errorText.textContent = msg; vexp.errorBanner.style.display = 'flex'; }
    }

    function toBin8(n) { return (n & 0xFF).toString(2).padStart(8, '0'); }

    function populateSummary(info) {
      if (!info) return;
      const hdr = info.header;
      const meta = info.metadata || {};
      const cfg = info.stageConfig || {};
      const st = info.stats || {};

      if (vexp.metaGrid) {
        vexp.metaGrid.innerHTML = [
          ['Container', `KXV v${hdr.version}`],
          ['Integrity Auth', hdr.version >= 2 ? 'HMAC-SHA-256 (Keyed)' : 'SHA-256 (v1)'],
          ['Dimensions', `${hdr.width} × ${hdr.height}`],
          ['Frame Count', `${hdr.frameCount} @ ${meta.fps || 15} FPS`],
          ['Region Scope', hdr.scope || 'full'],
          ['Key Type', hdr.keyType === 'image' ? 'Key Image' : 'Text Password'],
          ['Audio Track', hdr.hasAudio ? `Preserved (${formatBytes(st.audioStorageBytes)})` : 'None'],
          ['KDF Iterations', String(hdr.iterations)]
        ].map(([k, v]) => `<div class="vmeta-cell"><span class="vmeta-lbl">${k}</span><span class="vmeta-val">${v}</span></div>`).join('');
      }
      if (vexp.stageSummary) {
        vexp.stageSummary.innerHTML =
          `<b>Execution Order:</b> ${formatStageOrder(cfg.stageOrder)}<br>` +
          `<b>Stage 1 (Pixel Perm):</b> ${cfg.stage1Enabled !== false ? `ON (${cfg.blockSize || 1}×${cfg.blockSize || 1} blocks)` : 'OFF'}<br>` +
          `<b>Stage 2 (RGB Perm):</b> ${cfg.stage2Enabled !== false ? (cfg.stage2Mode === 'sequence' ? `Custom Sequence (${(cfg.stage2Sequence || []).map(i => RGB_PERM_NAMES[i]).join(' → ')})` : 'Key-Driven Dynamic') : 'OFF'}<br>` +
          `<b>Stage 3 (k-MSB XOR):</b> ${cfg.stage3Enabled !== false ? `ON (k = ${cfg.k || hdr.k}, mask 0b${(cfg.stage3Channels || 7).toString(2).padStart(3, '0')})` : 'OFF'}`;
      }
      if (vexp.storageGrid) {
        vexp.storageGrid.innerHTML = [
          ['Total .kxv Size', formatBytes(st.containerSizeBytes)],
          ['Encrypted Frames', formatBytes(st.frameStorageBytes)],
          ['Compressed Masks', formatBytes(st.maskStorageBytes)],
          ['Preserved Audio', formatBytes(st.audioStorageBytes)]
        ].map(([k, v]) => `<div class="vmeta-cell"><span class="vmeta-lbl">${k}</span><span class="vmeta-val">${v}</span></div>`).join('');
      }
    }

    function renderExplorerFrame(idx) {
      if (!state.info) return;
      const total = state.info.header.frameCount;
      const i = Math.max(0, Math.min(total - 1, idx));
      state.currentIdx = i;
      const mode = vexp.viewMode ? vexp.viewMode.value : 'encrypted';
      let img = state.encFrames[i];
      if (mode === 'original' && state.origFrames[i]) img = state.origFrames[i];
      if (mode === 'restored' && state.resFrames[i]) img = state.resFrames[i];
      if (!img) return;

      const w = img.width, h = img.height;
      vexp.canvas.width = w; vexp.canvas.height = h;
      const ctx = vexp.canvas.getContext('2d');
      ctx.putImageData(img, 0, 0);

      if (vexp.chkMask && vexp.chkMask.checked && state.masks[i]) {
        const m = state.masks[i];
        const ov = ctx.createImageData(w, h);
        for (let p = 0; p < w * h; p++) {
          if (m[p] === 1) {
            const bi = p * 4;
            ov.data[bi] = 59; ov.data[bi + 1] = 130; ov.data[bi + 2] = 246; ov.data[bi + 3] = 60;
          }
        }
        const tmp = document.createElement('canvas'); tmp.width = w; tmp.height = h;
        tmp.getContext('2d').putImageData(ov, 0, 0);
        ctx.drawImage(tmp, 0, 0);
      }

      const tsSec = ((state.timestampsMs[i] || 0) / 1000).toFixed(2);
      const pf = state.info.metadata && state.info.metadata.perFrameStats && state.info.metadata.perFrameStats[i];
      const pngSizeTxt = pf && pf.pngBytes ? ` · PNG: ${formatBytes(pf.pngBytes)}` : '';
      if (vexp.frameTitle) vexp.frameTitle.textContent = `Frame ${i + 1} / ${total} (${tsSec}s)${pngSizeTxt}`;
      if (vexp.scrubberInfo) vexp.scrubberInfo.textContent = `Frame ${i + 1} / ${total} (${tsSec}s)`;
    }

    function loadData(info, origFrames, encFrames, resFrames) {
      showErr(null);
      state.info = info;
      state.origFrames = origFrames || [];
      state.encFrames = encFrames || info.previewFrames || [];
      state.resFrames = resFrames || [];
      state.masks = info.masks || [];
      state.timestampsMs = (info.metadata && info.metadata.timestampsMs) || [];
      state.currentIdx = 0;

      if (vexp.workspace) vexp.workspace.style.display = 'block';
      if (vexp.slider) { vexp.slider.max = String(Math.max(0, info.header.frameCount - 1)); vexp.slider.value = '0'; }
      populateSummary(info);
      renderExplorerFrame(0);
    }

    window.KXBIT_loadVideoExplorerSession = () => {
      if (!VideoSession.kxvInfo) {
        showErr('No active encrypted video in this session yet. Encrypt or decrypt a .kxv video, or upload a .kxv file above.');
        return;
      }
      loadData(VideoSession.kxvInfo, VideoSession.originalFrames, VideoSession.encryptedFrames, VideoSession.restoredFrames);
    };

    if (vexp.btnLoadSession) vexp.btnLoadSession.addEventListener('click', window.KXBIT_loadVideoExplorerSession);

    if (vexp.fileInput) {
      vexp.fileInput.addEventListener('change', async (e) => {
        const f = e.target.files && e.target.files[0];
        if (!f) return;
        try {
          const bytes = new Uint8Array(await f.arrayBuffer());
          const info = await BitEngine.inspectKXVContainer(bytes, true);
          loadData(info, [], info.previewFrames, []);
        } catch (err) {
          showErr(err.message || 'Could not inspect .kxv container.');
        }
        setTimeout(() => { vexp.fileInput.value = ''; }, 300);
      });
    }

    if (vexp.slider) vexp.slider.addEventListener('input', () => renderExplorerFrame(parseInt(vexp.slider.value, 10) || 0));
    if (vexp.btnPrev) vexp.btnPrev.addEventListener('click', () => { const n = Math.max(0, state.currentIdx - 1); if (vexp.slider) vexp.slider.value = String(n); renderExplorerFrame(n); });
    if (vexp.btnNext) vexp.btnNext.addEventListener('click', () => { const n = Math.min((state.info ? state.info.header.frameCount - 1 : 0), state.currentIdx + 1); if (vexp.slider) vexp.slider.value = String(n); renderExplorerFrame(n); });
    if (vexp.viewMode) vexp.viewMode.addEventListener('change', () => renderExplorerFrame(state.currentIdx));
    if (vexp.chkMask) vexp.chkMask.addEventListener('change', () => renderExplorerFrame(state.currentIdx));

    // Pixel coordinate click inspector
    vexp.canvas.addEventListener('click', (ev) => {
      if (!state.info) return;
      const mode = vexp.viewMode ? vexp.viewMode.value : 'encrypted';
      let img = state.encFrames[state.currentIdx];
      if (mode === 'original' && state.origFrames[state.currentIdx]) img = state.origFrames[state.currentIdx];
      if (mode === 'restored' && state.resFrames[state.currentIdx]) img = state.resFrames[state.currentIdx];
      if (!img) return;

      const rect = vexp.canvas.getBoundingClientRect();
      const x = Math.max(0, Math.min(img.width - 1, Math.floor((ev.clientX - rect.left) * (img.width / Math.max(1, rect.width)))));
      const y = Math.max(0, Math.min(img.height - 1, Math.floor((ev.clientY - rect.top) * (img.height / Math.max(1, rect.height)))));
      const p = y * img.width + x;
      const bi = p * 4;
      const r = img.data[bi], g = img.data[bi + 1], b = img.data[bi + 2], a = img.data[bi + 3];
      const hex = '#' + [r, g, b].map(v => v.toString(16).padStart(2, '0')).join('').toUpperCase();
      const inMask = state.masks[state.currentIdx] ? state.masks[state.currentIdx][p] === 1 : true;
      const k = state.info.header.k || 2;

      if (vexp.pixelSwatch) vexp.pixelSwatch.style.background = hex;
      if (vexp.pixelDetails) {
        vexp.pixelDetails.innerHTML =
          `<b>Coord:</b> (${x}, ${y}) · <b>ROI Mask:</b> ${inMask ? '<span style="color:#059669;">1 (Encrypted Region)</span>' : '0 (Background)'} · <b>Hex:</b> ${hex}<br>` +
          `<b>R:</b> ${String(r).padStart(3, ' ')} (<code>${toBin8(r).slice(0, k)}</code>|${toBin8(r).slice(k)}) &nbsp; ` +
          `<b>G:</b> ${String(g).padStart(3, ' ')} (<code>${toBin8(g).slice(0, k)}</code>|${toBin8(g).slice(k)}) &nbsp; ` +
          `<b>B:</b> ${String(b).padStart(3, ' ')} (<code>${toBin8(b).slice(0, k)}</code>|${toBin8(b).slice(k)}) &nbsp; <b>A:</b> ${a}`;
      }
    });
  }

  // Initialize upgraded video modules when DOM is ready
  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', () => {
      initVideoEncryptModule();
      initVideoDecryptModule();
      initVideoFrameExplorerModule();
    });
  } else {
    initVideoEncryptModule();
    initVideoDecryptModule();
    initVideoFrameExplorerModule();
  }
})();
