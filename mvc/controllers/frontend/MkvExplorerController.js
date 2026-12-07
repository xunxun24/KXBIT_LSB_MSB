/**
 * KXBIT — Read-Only MKV Binary Explorer UI Controller
 * Inspects Matroska (.mkv) EBML Header, Segment, SeekHead, Info, Tracks, Clusters,
 * Cues, Tags, Attachments, Hex/Binary bytes, File Space Utilization, and `kxbit_metadata.bin`.
 */
(function () {
  'use strict';

  function fmtBytes(n) {
    if (!n || n <= 0) return '0 B';
    if (n < 1024) return `${n} B`;
    if (n < 1024 * 1024) return `${(n / 1024).toFixed(1)} KB`;
    return `${(n / (1024 * 1024)).toFixed(2)} MB`;
  }

  function initMkvExplorer() {
    const $ = id => document.getElementById(id);
    const fileInput = $('mkvexp-file-input');
    const dropZone = $('mkvexp-drop-zone');
    const dropText = $('mkvexp-drop-text');
    const sumFilename = $('mkvexp-sum-filename');
    const sumFilesize = $('mkvexp-sum-filesize');
    const sumCodec = $('mkvexp-sum-codec');
    const sumMeta = $('mkvexp-sum-meta');
    const errBanner = $('mkvexp-error-banner');
    const errText = $('mkvexp-error-text');
    const workspace = $('mkvexp-workspace');
    const summaryGrid = $('mkvexp-summary-grid');
    const spaceBar = $('mkvexp-space-bar');
    const spaceGrid = $('mkvexp-space-grid');
    const tbody = $('mkvexp-elements-tbody');
    const selInfo = $('mkvexp-selected-info');
    const hexView = $('mkvexp-hex-view');
    const binView = $('mkvexp-bin-view');
    const kxbitMetaEl = $('mkvexp-kxbit-meta');

    if (!workspace) return;

    // Sub-tab switcher matching PNG Binary Explorer
    const mkvTabBtns = document.querySelectorAll('[data-mkv-tab]');
    const mkvPanels = document.querySelectorAll('.mkv-subpanel');
    function switchMkvSubtab(targetId) {
      mkvTabBtns.forEach(b => b.classList.toggle('active', b.getAttribute('data-mkv-tab') === targetId));
      mkvPanels.forEach(p => { p.style.display = p.id === targetId ? 'block' : 'none'; });
    }
    mkvTabBtns.forEach(btn => {
      btn.addEventListener('click', () => switchMkvSubtab(btn.getAttribute('data-mkv-tab')));
    });

    function showErr(msg) {
      if (!errBanner || !errText) return;
      if (!msg) errBanner.style.display = 'none';
      else { errText.textContent = msg; errBanner.style.display = 'flex'; }
    }

    async function inspectBytes(bytes, fileName = 'KXBIT_Encrypted.mkv') {
      showErr(null);
      try {
        if (!window.MkvEBML || !MkvEBML.isMkvBytes(bytes)) {
          showErr(`"${fileName}" is not a valid Matroska (.mkv) file (missing EBML signature 0x1A45DFA3).`);
          return;
        }
        const parsed = MkvEBML.parseMKV(bytes);
        let decodedMeta = null;
        if (parsed.kxbitAttachment && parsed.kxbitAttachment.data && window.BitEngine) {
          try {
            decodedMeta = await MkvEBML.decodeKxbitMkvMetadata(BitEngine, parsed.kxbitAttachment.data);
          } catch (_) {}
        }

        workspace.style.display = 'block';

        const vt = parsed.videoTrack;
        const at = parsed.audioTrack;
        const kxTag = parsed.tags.find(t => t.name === 'KXBIT_FORMAT');
        const tsPreview = parsed.frameTimestampsMs.slice(0, 8).map(t => `${t}ms`).join(', ') + (parsed.frameTimestampsMs.length > 8 ? ` … (${parsed.frameTimestampsMs.length} total)` : '');

        if (sumFilename) sumFilename.textContent = fileName;
        if (sumFilesize) sumFilesize.textContent = fmtBytes(parsed.totalBytes);
        if (sumCodec) sumCodec.textContent = vt ? `${vt.codecId} (${vt.width}×${vt.height})` : 'None';
        if (sumMeta) sumMeta.textContent = decodedMeta ? `kxbit_metadata.bin (v${decodedMeta.configObj.schemaVersion})` : (parsed.kxbitAttachment ? 'kxbit_metadata.bin found' : 'Standard MKV (no KXBIT meta)');
        if (dropText) dropText.innerHTML = `✅ Loaded: <b>${fileName}</b> (${fmtBytes(parsed.totalBytes)}) — Drop another <b>.mkv</b> or <span>Browse</span>`;

        if (summaryGrid) {
          summaryGrid.innerHTML = [
            ['File', `${fileName} (${fmtBytes(parsed.totalBytes)})`],
            ['Video Codec', vt ? `${vt.codecId} (${vt.width}×${vt.height})` : 'None'],
            ['Audio Codec', at ? `${at.codecId} (${at.sampleRate || '?'} Hz, ${at.channels || '?'} ch)` : 'None'],
            ['Frame Count', `${parsed.frameCount} frames (${parsed.clusters.length} clusters)`],
            ['Duration', `${parsed.info.durationSec || 0}s`],
            ['KXBIT Tag', kxTag ? kxTag.value : 'Not present'],
            ['Attachments', `${parsed.attachments.length} (${parsed.kxbitAttachment ? 'kxbit_metadata.bin found' : 'no KXBIT metadata'})`],
            ['Frame Timestamps', tsPreview || '—']
          ].map(([k, v]) => `<div class="vmeta-cell"><span class="vmeta-lbl">${k}</span><span class="vmeta-val">${v}</span></div>`).join('');
        }

        // File Space Utilization
        const su = parsed.spaceUsage;
        const maskBytes = decodedMeta ? decodedMeta.rawInternal.compressedMasksBytes.byteLength : 0;
        const metaHeaderOnly = Math.max(0, su.kxbitMetaBytes - maskBytes);
        const total = Math.max(1, su.totalBytes);
        const segs = [
          { label: 'Encrypted FFV1 Video', bytes: su.videoPayloadBytes, color: '#3b82f6' },
          { label: 'Preserved Audio', bytes: su.audioPayloadBytes, color: '#f59e0b' },
          { label: 'KXBIT Metadata', bytes: metaHeaderOnly, color: '#10b981' },
          { label: 'Compressed ROI Masks', bytes: maskBytes, color: '#8b5cf6' },
          { label: 'Other EBML Elements', bytes: su.otherContainerBytes, color: '#64748b' }
        ];
        if (spaceBar) {
          spaceBar.innerHTML = segs.map(s => {
            const pct = (s.bytes / total) * 100;
            return pct > 0 ? `<div title="${s.label}: ${fmtBytes(s.bytes)} (${pct.toFixed(2)}%)" style="width:${Math.max(1, pct)}%;background:${s.color};"></div>` : '';
          }).join('');
        }
        if (spaceGrid) {
          spaceGrid.innerHTML = segs.map(s => {
            const pct = ((s.bytes / total) * 100).toFixed(2);
            return `<div class="vmeta-cell"><span class="vmeta-lbl" style="color:${s.color};">● ${s.label}</span><span class="vmeta-val">${fmtBytes(s.bytes)} (${pct}%)</span></div>`;
          }).join('');
        }

        // EBML Elements Table
        if (tbody) {
          tbody.innerHTML = '';
          const showHexFor = (el) => {
            if (selInfo) selInfo.textContent = `${el.name} (${el.idHex}) @ Offset 0x${el.offset.toString(16).toUpperCase()} (${el.offset}) • Total ${fmtBytes(el.totalSize)} (Header ${el.headerLen}B + Data ${fmtBytes(el.dataSize)})`;
            if (hexView) hexView.textContent = MkvEBML.formatHexSlice(bytes, el.offset, el.totalSize, 128);
            if (binView) binView.textContent = MkvEBML.formatBinSlice(bytes, el.offset, el.totalSize, 32);
          };

          parsed.flatElements.slice(0, 250).forEach((el, idx) => {
            const tr = document.createElement('tr');
            tr.style.cssText = 'cursor:pointer;border-bottom:1px solid var(--border-light);';
            const indent = '&nbsp;&nbsp;'.repeat(el.depth);
            const detail = el.value !== null && el.value !== undefined ? String(el.value).slice(0, 48) : (el.type === 'master' ? `[Master: ${el.children.length} children]` : `[Binary ${fmtBytes(el.dataSize)}]`);
            tr.innerHTML = `
              <td style="padding:5px 6px;font-weight:${el.depth <= 1 ? '700' : '500'};">${indent}${el.name}</td>
              <td style="padding:5px 6px;font-family:monospace;">${el.idHex}</td>
              <td style="padding:5px 6px;font-family:monospace;">0x${el.offset.toString(16).toUpperCase()}</td>
              <td style="padding:5px 6px;">${fmtBytes(el.totalSize)}</td>
              <td style="padding:5px 6px;color:var(--text-muted);">${detail}</td>
            `;
            tr.addEventListener('click', () => {
              showHexFor(el);
              switchMkvSubtab('mkv-panel-hex');
            });
            tbody.appendChild(tr);
            if (idx === 0) showHexFor(el);
          });
        }

        // Structured KXBIT Metadata Viewer
        if (kxbitMetaEl) {
          if (!decodedMeta) {
            kxbitMetaEl.innerHTML = '<span style="color:var(--text-muted);">No valid <code>kxbit_metadata.bin</code> attachment found in this MKV file.</span>';
          } else {
            const c = decodedMeta.configObj;
            const e = c.encryption;
            const k = c.kdf;
            kxbitMetaEl.innerHTML =
              `<b>Magic / Schema:</b> <code>${c.magic}</code> v${c.schemaVersion} (Algo v${c.algoVersion})<br>` +
              `<b>Container:</b> ${c.container.width}×${c.container.height} • ${c.container.frameCount} frames @ ${c.container.fps} FPS • Pixel Format: <code>${c.container.pixelFormat}</code><br>` +
              `<b>Region &amp; Mode:</b> <code>${e.scope}</code> • Mode: <b>${e.mode.toUpperCase()}</b> • Order: <b>${e.stageOrder.map(s => `Stage ${s}`).join(' → ')}</b><br>` +
              `<b>Stage 1 (Pixel Perm):</b> ${e.stage1Enabled ? `ON (${e.stage1BlockSize}×${e.stage1BlockSize} blocks)` : 'OFF'}<br>` +
              `<b>Stage 2 (RGB Perm):</b> ${e.stage2Enabled ? `${e.stage2Mode} (mask 0b${(e.stage2AllowedMask || 63).toString(2).padStart(6, '0')})` : 'OFF'}<br>` +
              `<b>Stage 3 (k-MSB XOR):</b> ${e.stage3Enabled ? `ON (k=${e.k}, R=${e.stage3Channels.r}, G=${e.stage3Channels.g}, B=${e.stage3Channels.b})` : 'OFF'}<br>` +
              `<b>Key Derivation:</b> ${k.keyType} • <code>${k.profile}</code> (${k.iterations} iters) • Salt: <code>${k.saltHex}</code><br>` +
              `<b>ROI Masks:</b> <code>${c.masks.codec}</code> (${fmtBytes(c.masks.compressedBytes)})<br>` +
              `<b>Audio:</b> ${c.audio && c.audio.present ? `Preserved Unencrypted (${c.audio.mode}, ${fmtBytes(c.audio.byteLength)})` : 'None'}<br>` +
              `<b>Cipher HMAC-SHA-256:</b> <code>${BitEngine.bytesToHex(decodedMeta.cipherAuthTag).slice(0, 32)}…</code>`;
          }
        }
      } catch (err) {
        showErr(err.message || 'Failed to parse MKV file.');
      }
    }

    window.KXBIT_loadMkvInExplorer = inspectBytes;

    if (fileInput) {
      fileInput.addEventListener('change', async (e) => {
        const f = e.target.files && e.target.files[0];
        if (!f) return;
        await inspectBytes(new Uint8Array(await f.arrayBuffer()), f.name);
        setTimeout(() => { fileInput.value = ''; }, 300);
      });
    }
    if (dropZone && fileInput) {
      dropZone.addEventListener('click', () => fileInput.click());
      dropZone.addEventListener('dragover', (e) => { e.preventDefault(); dropZone.classList.add('drag-active'); });
      dropZone.addEventListener('dragleave', () => dropZone.classList.remove('drag-active'));
      dropZone.addEventListener('drop', async (e) => {
        e.preventDefault();
        dropZone.classList.remove('drag-active');
        const f = e.dataTransfer && e.dataTransfer.files && e.dataTransfer.files[0];
        if (!f) return;
        await inspectBytes(new Uint8Array(await f.arrayBuffer()), f.name);
      });
    }
  }

  if (document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', initMkvExplorer);
  } else {
    initMkvExplorer();
  }
})();
