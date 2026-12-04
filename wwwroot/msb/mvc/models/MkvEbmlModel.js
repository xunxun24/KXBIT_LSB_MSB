/**
 * KXBIT — Pure-JavaScript Matroska (.mkv) EBML Binary Parser & KXBIT Metadata Schema (kxbit_metadata.bin)
 * Supports:
 *   1. Full read-only EBML/Matroska inspection (EBML Header, Segment, SeekHead, Info, Tracks,
 *      Clusters, Cues, Tags, Attachments, byte offsets, element IDs, sizes, hex/binary views,
 *      codec/frame/timestamp extraction, and file space utilization).
 *   2. Reliable location & byte-exact extraction of `kxbit_metadata.bin` from Matroska Attachments
 *      by filename (never assumes fixed attachment stream index).
 *   3. Versioned binary metadata schema (`KXBITMKV` v1) with HMAC-SHA-256 authentication over
 *      metadata, frame order/timing, compressed ROI masks, canonical encrypted RGB frames, and audio.
 */
(function (root) {
  'use strict';

  const MKV_ELEMENTS = {
    0x1A45DFA3: { name: 'EBML', type: 'master' },
    0x4286: { name: 'EBMLVersion', type: 'uint' },
    0x42F7: { name: 'EBMLReadVersion', type: 'uint' },
    0x42F2: { name: 'EBMLMaxIDLength', type: 'uint' },
    0x42F3: { name: 'EBMLMaxSizeLength', type: 'uint' },
    0x4282: { name: 'DocType', type: 'string' },
    0x4287: { name: 'DocTypeVersion', type: 'uint' },
    0x4285: { name: 'DocTypeReadVersion', type: 'uint' },
    0xEC: { name: 'Void', type: 'binary' },
    0xBF: { name: 'CRC-32', type: 'binary' },

    0x18538067: { name: 'Segment', type: 'master' },
    0x114D9B74: { name: 'SeekHead', type: 'master' },
    0x4DBB: { name: 'Seek', type: 'master' },
    0x53AB: { name: 'SeekID', type: 'binary' },
    0x53AC: { name: 'SeekPosition', type: 'uint' },

    0x1549A966: { name: 'Info', type: 'master' },
    0x2AD7B1: { name: 'TimestampScale', type: 'uint' },
    0x4489: { name: 'Duration', type: 'float' },
    0x4D80: { name: 'MuxingApp', type: 'utf8' },
    0x5741: { name: 'WritingApp', type: 'utf8' },
    0x7BA9: { name: 'Title', type: 'utf8' },

    0x1654AE6B: { name: 'Tracks', type: 'master' },
    0xAE: { name: 'TrackEntry', type: 'master' },
    0xD7: { name: 'TrackNumber', type: 'uint' },
    0x73C5: { name: 'TrackUID', type: 'uint' },
    0x83: { name: 'TrackType', type: 'uint' },
    0x86: { name: 'CodecID', type: 'string' },
    0x258688: { name: 'CodecName', type: 'utf8' },
    0x23E383: { name: 'DefaultDuration', type: 'uint' },
    0xE0: { name: 'Video', type: 'master' },
    0xB0: { name: 'PixelWidth', type: 'uint' },
    0xBA: { name: 'PixelHeight', type: 'uint' },
    0xE1: { name: 'Audio', type: 'master' },
    0xB5: { name: 'SamplingFrequency', type: 'float' },
    0x9F: { name: 'Channels', type: 'uint' },
    0x6264: { name: 'BitDepth', type: 'uint' },

    0x1F43B675: { name: 'Cluster', type: 'master' },
    0xE7: { name: 'Timestamp', type: 'uint' },
    0xA3: { name: 'SimpleBlock', type: 'binary' },
    0xA0: { name: 'BlockGroup', type: 'master' },
    0xA1: { name: 'Block', type: 'binary' },
    0x9B: { name: 'BlockDuration', type: 'uint' },

    0x1C53BB6B: { name: 'Cues', type: 'master' },
    0xBB: { name: 'CuePoint', type: 'master' },
    0xB3: { name: 'CueTime', type: 'uint' },

    0x1254C367: { name: 'Tags', type: 'master' },
    0x7373: { name: 'Tag', type: 'master' },
    0x67C8: { name: 'SimpleTag', type: 'master' },
    0x45A3: { name: 'TagName', type: 'utf8' },
    0x4487: { name: 'TagString', type: 'utf8' },

    0x1941A469: { name: 'Attachments', type: 'master' },
    0x61A7: { name: 'AttachedFile', type: 'master' },
    0x467E: { name: 'FileDescription', type: 'utf8' },
    0x466E: { name: 'FileName', type: 'utf8' },
    0x4660: { name: 'FileMediaType', type: 'string' },
    0x465C: { name: 'FileData', type: 'binary' },
    0x46AE: { name: 'FileUID', type: 'uint' }
  };

  function readVintId(bytes, pos) {
    if (pos >= bytes.length) return null;
    const first = bytes[pos];
    if (first === 0) return null;
    let len = 1;
    let mask = 0x80;
    while (len <= 4 && (first & mask) === 0) {
      mask >>= 1;
      len++;
    }
    if (len > 4 || pos + len > bytes.length) return null;
    let id = 0;
    for (let i = 0; i < len; i++) {
      id = id * 256 + bytes[pos + i];
    }
    return { id, length: len };
  }

  function readVintSize(bytes, pos) {
    if (pos >= bytes.length) return null;
    const first = bytes[pos];
    if (first === 0) return null;
    let len = 1;
    let mask = 0x80;
    while (len <= 8 && (first & mask) === 0) {
      mask >>= 1;
      len++;
    }
    if (len > 8 || pos + len > bytes.length) return null;
    let val = first & (mask - 1);
    let allOnes = (val === (mask - 1));
    for (let i = 1; i < len; i++) {
      const b = bytes[pos + i];
      if (b !== 0xFF) allOnes = false;
      val = val * 256 + b;
    }
    return { size: allOnes ? -1 : val, unknown: allOnes, length: len };
  }

  function readUintBE(bytes, offset, length) {
    let v = 0;
    for (let i = 0; i < length; i++) v = v * 256 + bytes[offset + i];
    return v;
  }

  function readFloatBE(bytes, offset, length) {
    const dv = new DataView(bytes.buffer, bytes.byteOffset + offset, length);
    if (length === 4) return dv.getFloat32(0, false);
    if (length === 8) return dv.getFloat64(0, false);
    return 0;
  }

  function readString(bytes, offset, length) {
    let end = offset + length;
    while (end > offset && bytes[end - 1] === 0) end--;
    return new TextDecoder().decode(bytes.subarray(offset, end));
  }

  function isMkvBytes(bytes) {
    return bytes instanceof Uint8Array && bytes.length >= 4 &&
      bytes[0] === 0x1A && bytes[1] === 0x45 && bytes[2] === 0xDF && bytes[3] === 0xA3;
  }

  /**
   * Parse an MKV file into a structured EBML tree + tracks, clusters, tags, attachments,
   * frame timestamps, and byte-level space utilization.
   */
  function parseMKV(inputBytes) {
    const bytes = inputBytes instanceof Uint8Array ? inputBytes : new Uint8Array(inputBytes);
    if (!isMkvBytes(bytes)) {
      throw new Error('Invalid MKV file: Missing EBML header signature (0x1A45DFA3).');
    }

    const flatElements = [];
    const info = { timestampScale: 1000000, duration: 0, muxingApp: '', writingApp: '', title: '' };
    const tracks = [];
    const tags = [];
    const attachments = [];
    const clusters = [];
    const frameTimestampsMs = [];

    let videoTrackNum = null;
    let audioTrackNum = null;
    let videoPayloadBytes = 0;
    let audioPayloadBytes = 0;
    let attachmentsTotalBytes = 0;
    let cuesBytes = 0;
    let seekHeadBytes = 0;
    let infoBytes = 0;
    let tracksBytes = 0;
    let tagsBytes = 0;
    let ebmlHeaderBytes = 0;

    function parseRange(start, end, depth, parentName) {
      const nodes = [];
      let pos = start;
      while (pos < end) {
        const idInfo = readVintId(bytes, pos);
        if (!idInfo) break;
        const sizeInfo = readVintSize(bytes, pos + idInfo.length);
        if (!sizeInfo) break;

        const headerLen = idInfo.length + sizeInfo.length;
        const dataOffset = pos + headerLen;
        const dataSize = sizeInfo.unknown ? (end - dataOffset) : Math.min(sizeInfo.size, end - dataOffset);
        const totalSize = headerLen + dataSize;
        const def = MKV_ELEMENTS[idInfo.id] || { name: `Unknown_0x${idInfo.id.toString(16).toUpperCase()}`, type: 'binary' };

        const node = {
          id: idInfo.id,
          idHex: '0x' + idInfo.id.toString(16).toUpperCase(),
          name: def.name,
          type: def.type,
          depth,
          offset: pos,
          headerLen,
          dataOffset,
          dataSize,
          totalSize,
          value: null,
          children: []
        };

        if (depth <= 2) {
          flatElements.push(node);
        }

        // Track top-level section sizes
        if (def.name === 'EBML') ebmlHeaderBytes += totalSize;
        if (def.name === 'SeekHead') seekHeadBytes += totalSize;
        if (def.name === 'Info') infoBytes += totalSize;
        if (def.name === 'Tracks') tracksBytes += totalSize;
        if (def.name === 'Cues') cuesBytes += totalSize;
        if (def.name === 'Tags') tagsBytes += totalSize;
        if (def.name === 'Attachments') attachmentsTotalBytes += totalSize;

        if (def.type === 'master') {
          if (def.name === 'Cluster') {
            // Fast-parse cluster blocks without flooding DOM tree with 1000s of block nodes
            const cl = { offset: pos, totalSize, timestamp: 0, videoBlocks: 0, audioBlocks: 0 };
            let cpos = dataOffset;
            const cend = dataOffset + dataSize;
            while (cpos < cend) {
              const cid = readVintId(bytes, cpos);
              if (!cid) break;
              const csz = readVintSize(bytes, cpos + cid.length);
              if (!csz) break;
              const cdOff = cpos + cid.length + csz.length;
              const cdLen = csz.unknown ? (cend - cdOff) : Math.min(csz.size, cend - cdOff);
              if (cid.id === 0xE7) {
                cl.timestamp = readUintBE(bytes, cdOff, cdLen);
              } else if (cid.id === 0xA3) {
                // SimpleBlock: [trackNum VINT][relTs int16 BE][flags uint8][payload...]
                const trVint = readVintSize(bytes, cdOff);
                if (trVint && cdLen >= trVint.length + 3) {
                  const tNum = trVint.size;
                  const relTs = new DataView(bytes.buffer, bytes.byteOffset + cdOff + trVint.length, 2).getInt16(0, false);
                  const payloadLen = cdLen - (trVint.length + 3);
                  const absTsMs = Math.round(((cl.timestamp + relTs) * info.timestampScale) / 1e6);
                  if (tNum === videoTrackNum) {
                    cl.videoBlocks++;
                    videoPayloadBytes += payloadLen;
                    frameTimestampsMs.push(absTsMs);
                  } else if (tNum === audioTrackNum) {
                    cl.audioBlocks++;
                    audioPayloadBytes += payloadLen;
                  }
                }
              } else if (cid.id === 0xA0) {
                // BlockGroup: scan inner Block (0xA1)
                let gpos = cdOff;
                const gend = cdOff + cdLen;
                while (gpos < gend) {
                  const gid = readVintId(bytes, gpos);
                  if (!gid) break;
                  const gsz = readVintSize(bytes, gpos + gid.length);
                  if (!gsz) break;
                  const gdOff = gpos + gid.length + gsz.length;
                  const gdLen = gsz.unknown ? (gend - gdOff) : Math.min(gsz.size, gend - gdOff);
                  if (gid.id === 0xA1) {
                    const trVint = readVintSize(bytes, gdOff);
                    if (trVint && gdLen >= trVint.length + 3) {
                      const tNum = trVint.size;
                      const relTs = new DataView(bytes.buffer, bytes.byteOffset + gdOff + trVint.length, 2).getInt16(0, false);
                      const payloadLen = gdLen - (trVint.length + 3);
                      const absTsMs = Math.round(((cl.timestamp + relTs) * info.timestampScale) / 1e6);
                      if (tNum === videoTrackNum) {
                        cl.videoBlocks++;
                        videoPayloadBytes += payloadLen;
                        frameTimestampsMs.push(absTsMs);
                      } else if (tNum === audioTrackNum) {
                        cl.audioBlocks++;
                        audioPayloadBytes += payloadLen;
                      }
                    }
                  }
                  gpos = gdOff + gdLen;
                }
              }
              cpos = cdOff + cdLen;
            }
            clusters.push(cl);
            node.value = `Timestamp ${cl.timestamp} • ${cl.videoBlocks} video / ${cl.audioBlocks} audio blocks`;
          } else {
            node.children = parseRange(dataOffset, dataOffset + dataSize, depth + 1, def.name);
            // Extract structured objects from known master containers
            if (def.name === 'TrackEntry') {
              const tr = { trackNumber: 0, trackType: 0, codecId: '', codecName: '', width: 0, height: 0, sampleRate: 0, channels: 0, defaultDurationNs: 0 };
              for (const ch of node.children) {
                if (ch.name === 'TrackNumber') tr.trackNumber = ch.value;
                if (ch.name === 'TrackType') tr.trackType = ch.value;
                if (ch.name === 'CodecID') tr.codecId = ch.value;
                if (ch.name === 'CodecName') tr.codecName = ch.value;
                if (ch.name === 'DefaultDuration') tr.defaultDurationNs = ch.value;
                if (ch.name === 'Video') {
                  for (const vc of ch.children) {
                    if (vc.name === 'PixelWidth') tr.width = vc.value;
                    if (vc.name === 'PixelHeight') tr.height = vc.value;
                  }
                }
                if (ch.name === 'Audio') {
                  for (const ac of ch.children) {
                    if (ac.name === 'SamplingFrequency') tr.sampleRate = ac.value;
                    if (ac.name === 'Channels') tr.channels = ac.value;
                  }
                }
              }
              if (tr.trackType === 1 && videoTrackNum === null) videoTrackNum = tr.trackNumber;
              if (tr.trackType === 2 && audioTrackNum === null) audioTrackNum = tr.trackNumber;
              tracks.push(tr);
            } else if (def.name === 'SimpleTag') {
              let tName = '', tVal = '';
              for (const ch of node.children) {
                if (ch.name === 'TagName') tName = ch.value;
                if (ch.name === 'TagString') tVal = ch.value;
              }
              if (tName) tags.push({ name: tName, value: tVal });
            } else if (def.name === 'AttachedFile') {
              const att = { fileName: '', mediaType: '', description: '', uid: 0, dataOffset: 0, dataSize: 0, data: null };
              for (const ch of node.children) {
                if (ch.name === 'FileName') att.fileName = ch.value;
                if (ch.name === 'FileMediaType') att.mediaType = ch.value;
                if (ch.name === 'FileDescription') att.description = ch.value;
                if (ch.name === 'FileUID') att.uid = ch.value;
                if (ch.name === 'FileData') {
                  att.dataOffset = ch.dataOffset;
                  att.dataSize = ch.dataSize;
                  att.data = bytes.slice(ch.dataOffset, ch.dataOffset + ch.dataSize);
                }
              }
              attachments.push(att);
            }
          }
        } else if (def.type === 'uint') {
          node.value = readUintBE(bytes, dataOffset, dataSize);
          if (parentName === 'Info' && def.name === 'TimestampScale') info.timestampScale = node.value || 1000000;
        } else if (def.type === 'float') {
          node.value = readFloatBE(bytes, dataOffset, dataSize);
          if (parentName === 'Info' && def.name === 'Duration') info.duration = node.value;
        } else if (def.type === 'string' || def.type === 'utf8') {
          node.value = readString(bytes, dataOffset, dataSize);
          if (parentName === 'Info' && def.name === 'MuxingApp') info.muxingApp = node.value;
          if (parentName === 'Info' && def.name === 'WritingApp') info.writingApp = node.value;
          if (parentName === 'Info' && def.name === 'Title') info.title = node.value;
        }

        nodes.push(node);
        pos = dataOffset + dataSize;
      }
      return nodes;
    }

    const tree = parseRange(0, bytes.byteLength, 0, 'ROOT');
    const kxbitAttachment = attachments.find(a => a.fileName === 'kxbit_metadata.bin') || null;
    const kxbitMetaBytes = kxbitAttachment ? kxbitAttachment.dataSize : 0;
    const totalBytes = bytes.byteLength;
    const otherBytes = Math.max(0, totalBytes - videoPayloadBytes - audioPayloadBytes - kxbitMetaBytes);

    return {
      totalBytes,
      tree,
      flatElements,
      info: {
        ...info,
        durationSec: info.duration > 0 ? parseFloat(((info.duration * info.timestampScale) / 1e9).toFixed(3)) : 0
      },
      tracks,
      videoTrack: tracks.find(t => t.trackType === 1) || null,
      audioTrack: tracks.find(t => t.trackType === 2) || null,
      clusters,
      frameCount: frameTimestampsMs.length,
      frameTimestampsMs,
      tags,
      attachments,
      kxbitAttachment,
      spaceUsage: {
        totalBytes,
        videoPayloadBytes,
        audioPayloadBytes,
        kxbitMetaBytes,
        otherContainerBytes: otherBytes,
        ebmlHeaderBytes,
        seekHeadBytes,
        infoBytes,
        tracksBytes,
        cuesBytes,
        tagsBytes,
        attachmentsTotalBytes
      }
    };
  }

  /* ==========================================================================
     KXBIT MKV BINARY METADATA SCHEMA (`kxbit_metadata.bin`, Magic: `KXBITMKV`)
     ========================================================================== */
  const KXBIT_MKV_MAGIC = 'KXBITMKV';
  const KXBIT_MKV_SCHEMA_VERSION = 1;
  const KXBIT_MKV_ALGO_VERSION = 2;
  const KXBIT_MKV_HEADER_SIZE = 108; // 8B magic + 2B schemaVer + 2B algoVer + 16B dims/frames/iters + 16B salt + 32B cipherHmac + 32B plainHmac

  function computeMkvAuthTags(BitEngine, masterKey32, salt16, headerPrefix44, jsonConfigBytes, compressedMasksBytes, encryptedRgbDigests, plaintextRgbDigests, audioMetaDigest32) {
    const enc = new TextEncoder();
    const prk = BitEngine.hmacSha256Bytes(salt16, masterKey32);
    const cipherKey = BitEngine.hkdfSha256Expand(prk, enc.encode('KXBIT_MKV_HMAC_CIPHER_V1'), 32);
    const plainKey = BitEngine.hkdfSha256Expand(prk, enc.encode('KXBIT_MKV_HMAC_PLAIN_V1'), 32);
    const audioDig = (audioMetaDigest32 instanceof Uint8Array && audioMetaDigest32.length === 32)
      ? audioMetaDigest32
      : new Uint8Array(32);

    const encFlat = new Uint8Array(encryptedRgbDigests.length * 32);
    for (let i = 0; i < encryptedRgbDigests.length; i++) encFlat.set(encryptedRgbDigests[i], i * 32);

    const cipherMsg = new Uint8Array(44 + jsonConfigBytes.byteLength + compressedMasksBytes.byteLength + 32 + encFlat.byteLength);
    let cPos = 0;
    cipherMsg.set(headerPrefix44, cPos); cPos += 44;
    cipherMsg.set(jsonConfigBytes, cPos); cPos += jsonConfigBytes.byteLength;
    cipherMsg.set(compressedMasksBytes, cPos); cPos += compressedMasksBytes.byteLength;
    cipherMsg.set(audioDig, cPos); cPos += 32;
    cipherMsg.set(encFlat, cPos);
    const cipherAuthTag = BitEngine.hmacSha256Bytes(cipherKey, cipherMsg);

    const plainFlat = new Uint8Array(plaintextRgbDigests.length * 32);
    for (let i = 0; i < plaintextRgbDigests.length; i++) plainFlat.set(plaintextRgbDigests[i], i * 32);
    const plainMsg = new Uint8Array(44 + jsonConfigBytes.byteLength + plainFlat.byteLength);
    let pPos = 0;
    plainMsg.set(headerPrefix44, pPos); pPos += 44;
    plainMsg.set(jsonConfigBytes, pPos); pPos += jsonConfigBytes.byteLength;
    plainMsg.set(plainFlat, pPos);
    const plainAuthTag = BitEngine.hmacSha256Bytes(plainKey, plainMsg);

    return { cipherAuthTag, plainAuthTag };
  }

  /**
   * Build the self-describing `kxbit_metadata.bin` binary attachment.
   */
  async function encodeKxbitMkvMetadata(BitEngine, params) {
    const {
      width, height, frameCount, fps, timestampsMs, pixelFormat = 'bgr0',
      scope = 'full', stageConfig, keyType = 'text', iterations, salt16,
      normalization = null, customRoiMeta = null, audioInfo = null,
      masksArray, masterKey32, encryptedRgbDigests, plaintextRgbDigests, audioMetaDigest32 = null
    } = params;

    const totalPixels = width * height;
    const compressedMasksBytes = await BitEngine.compressVideoMasksTable(masksArray, frameCount, totalPixels, true);
    const cfg = BitEngine.normalizeStageConfig(stageConfig);

    const configObj = {
      magic: KXBIT_MKV_MAGIC,
      schemaVersion: KXBIT_MKV_SCHEMA_VERSION,
      algoVersion: KXBIT_MKV_ALGO_VERSION,
      container: {
        width, height, frameCount, fps,
        pixelFormat,
        timestampsMs: timestampsMs || [],
        normalization: normalization || { originalWidth: width, originalHeight: height, trimStartSec: 0, trimEndSec: frameCount / fps }
      },
      encryption: {
        scope,
        mode: cfg.isAdvanced ? 'advanced' : 'standard',
        stageOrder: cfg.stageOrder.slice(),
        stage1Enabled: !!cfg.stage1Enabled,
        stage2Enabled: !!cfg.stage2Enabled,
        stage3Enabled: !!cfg.stage3Enabled,
        stage1BlockSize: cfg.stage1BlockSize,
        stage2Mode: cfg.stage2Mode,
        stage2AllowedMask: cfg.stage2AllowedMask,
        stage2Sequence: cfg.stage2Sequence.slice(),
        k: cfg.k,
        channelMask: cfg.channelMask,
        stage3Channels: { ...cfg.stage3Channels },
        customRoiMeta: customRoiMeta || null
      },
      kdf: {
        keyType,
        profile: 'SHA256-ITERATED-HKDF-SHA256-HMAC',
        iterations,
        saltHex: BitEngine.bytesToHex(salt16),
        frameKeyDerivation: 'HKDF-SHA256(salt16, masterKey32, [algoVer||frameIndex||stageDomain])',
        stageDomains: ['KXV_FRAME_STAGE1_PIXEL_PERM_V2', 'KXV_FRAME_STAGE2_CHANNEL_PERM_V2', 'KXV_FRAME_STAGE3_MSB_XOR_V2']
      },
      masks: {
        codec: 'RLE-VARINT+DEDUP+ZLIB-DEFLATE',
        compressedBytes: compressedMasksBytes.byteLength
      },
      audio: audioInfo || { present: false, encrypted: false }
    };

    const jsonConfigBytes = new TextEncoder().encode(JSON.stringify(configObj));

    const headerPrefix44 = new Uint8Array(44);
    for (let i = 0; i < 8; i++) headerPrefix44[i] = KXBIT_MKV_MAGIC.charCodeAt(i);
    const hDv = new DataView(headerPrefix44.buffer);
    hDv.setUint16(8, KXBIT_MKV_SCHEMA_VERSION, false);
    hDv.setUint16(10, KXBIT_MKV_ALGO_VERSION, false);
    hDv.setUint32(12, width >>> 0, false);
    hDv.setUint32(16, height >>> 0, false);
    hDv.setUint32(20, frameCount >>> 0, false);
    hDv.setUint32(24, iterations >>> 0, false);
    headerPrefix44.set(salt16, 28);

    const { cipherAuthTag, plainAuthTag } = computeMkvAuthTags(
      BitEngine, masterKey32, salt16, headerPrefix44, jsonConfigBytes,
      compressedMasksBytes, encryptedRgbDigests, plaintextRgbDigests, audioMetaDigest32
    );

    const out = new Uint8Array(KXBIT_MKV_HEADER_SIZE + 4 + jsonConfigBytes.byteLength + 4 + compressedMasksBytes.byteLength);
    const dv = new DataView(out.buffer);
    let pos = 0;
    out.set(headerPrefix44, pos); pos += 44;
    out.set(cipherAuthTag, pos); pos += 32;
    out.set(plainAuthTag, pos); pos += 32;
    dv.setUint32(pos, jsonConfigBytes.byteLength >>> 0, false); pos += 4;
    out.set(jsonConfigBytes, pos); pos += jsonConfigBytes.byteLength;
    dv.setUint32(pos, compressedMasksBytes.byteLength >>> 0, false); pos += 4;
    out.set(compressedMasksBytes, pos);

    return {
      metadataBytes: out,
      configObj,
      compressedMasksBytes,
      cipherAuthTag,
      plainAuthTag
    };
  }

  /**
   * Parse and validate `kxbit_metadata.bin` extracted from a Matroska container.
   */
  async function decodeKxbitMkvMetadata(BitEngine, rawBytes) {
    const bytes = rawBytes instanceof Uint8Array ? rawBytes : new Uint8Array(rawBytes);
    if (bytes.byteLength < KXBIT_MKV_HEADER_SIZE + 8) {
      throw new Error('Invalid kxbit_metadata.bin: File too small or truncated.');
    }
    for (let i = 0; i < 8; i++) {
      if (bytes[i] !== KXBIT_MKV_MAGIC.charCodeAt(i)) {
        throw new Error('Invalid kxbit_metadata.bin: Missing "KXBITMKV" magic identifier.');
      }
    }
    const dv = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
    const schemaVersion = dv.getUint16(8, false);
    const algoVersion = dv.getUint16(10, false);
    if (schemaVersion !== KXBIT_MKV_SCHEMA_VERSION) {
      throw new Error(`Unsupported kxbit_metadata.bin schema version: v${schemaVersion}.`);
    }
    const width = dv.getUint32(12, false);
    const height = dv.getUint32(16, false);
    const frameCount = dv.getUint32(20, false);
    const iterations = dv.getUint32(24, false);
    if (width <= 0 || height <= 0 || width > 1920 || height > 1920) {
      throw new Error(`Invalid dimensions (${width}x${height}) in kxbit_metadata.bin.`);
    }
    if (frameCount <= 0 || frameCount > 360) {
      throw new Error(`Invalid frameCount (${frameCount}) in kxbit_metadata.bin.`);
    }

    const headerPrefix44 = bytes.slice(0, 44);
    const salt16 = bytes.slice(28, 44);
    const cipherAuthTag = bytes.slice(44, 76);
    const plainAuthTag = bytes.slice(76, 108);

    let pos = KXBIT_MKV_HEADER_SIZE;
    const jsonLen = dv.getUint32(pos, false); pos += 4;
    if (jsonLen <= 0 || jsonLen > 4 * 1024 * 1024 || pos + jsonLen > bytes.byteLength) {
      throw new Error('Corrupted kxbit_metadata.bin JSON length.');
    }
    const jsonConfigBytes = bytes.slice(pos, pos + jsonLen); pos += jsonLen;
    let configObj;
    try {
      configObj = JSON.parse(new TextDecoder().decode(jsonConfigBytes));
    } catch (_) {
      throw new Error('Corrupted kxbit_metadata.bin JSON payload.');
    }

    if (pos + 4 > bytes.byteLength) throw new Error('Truncated kxbit_metadata.bin before masks.');
    const maskLen = dv.getUint32(pos, false); pos += 4;
    if (maskLen <= 0 || maskLen > 32 * 1024 * 1024 || pos + maskLen > bytes.byteLength) {
      throw new Error('Corrupted kxbit_metadata.bin mask block length.');
    }
    const compressedMasksBytes = bytes.slice(pos, pos + maskLen);
    const masks = await BitEngine.decompressVideoMasksTable(compressedMasksBytes, frameCount, width * height);
    const stageConfig = BitEngine.normalizeStageConfig(configObj.encryption);

    return {
      schemaVersion,
      algoVersion,
      width,
      height,
      frameCount,
      iterations,
      salt16,
      cipherAuthTag,
      plainAuthTag,
      configObj,
      stageConfig,
      masks,
      rawInternal: { headerPrefix44, jsonConfigBytes, compressedMasksBytes }
    };
  }

  function formatHexSlice(bytes, offset, length, maxBytes = 128) {
    const len = Math.min(length, maxBytes, Math.max(0, bytes.length - offset));
    const lines = [];
    for (let i = 0; i < len; i += 16) {
      const hex = [];
      let ascii = '';
      for (let j = 0; j < 16 && i + j < len; j++) {
        const b = bytes[offset + i + j];
        hex.push(b.toString(16).padStart(2, '0').toUpperCase());
        ascii += (b >= 32 && b <= 126) ? String.fromCharCode(b) : '.';
      }
      lines.push(`${(offset + i).toString(16).padStart(8, '0').toUpperCase()}  ${hex.join(' ').padEnd(47, ' ')}  |${ascii}|`);
    }
    if (length > maxBytes) lines.push(`... (${length - maxBytes} more bytes)`);
    return lines.join('\n');
  }

  function formatBinSlice(bytes, offset, length, maxBytes = 32) {
    const len = Math.min(length, maxBytes, Math.max(0, bytes.length - offset));
    const parts = [];
    for (let i = 0; i < len; i++) {
      parts.push(bytes[offset + i].toString(2).padStart(8, '0'));
    }
    return parts.join(' ') + (length > maxBytes ? ` ... (+${length - maxBytes}B)` : '');
  }

  const MkvEBML = {
    KXBIT_MKV_MAGIC,
    KXBIT_MKV_SCHEMA_VERSION,
    KXBIT_MKV_ALGO_VERSION,
    KXBIT_MKV_HEADER_SIZE,
    isMkvBytes,
    parseMKV,
    computeMkvAuthTags,
    encodeKxbitMkvMetadata,
    decodeKxbitMkvMetadata,
    formatHexSlice,
    formatBinSlice
  };

  if (typeof module !== 'undefined' && module.exports) {
    module.exports = MkvEBML;
  }
  root.MkvEBML = MkvEBML;
})(typeof window !== 'undefined' ? window : globalThis);
