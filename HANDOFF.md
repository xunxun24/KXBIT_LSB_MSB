# KXBIT Platform — Comprehensive System Handoff Document

> **Last Updated:** December 2026  
> **Repository:** `https://github.com/xunxun24/FYP_MSB_1_video.git`  
> **Author:** Ng YuXun (`25WMR12597`) — Bachelor in Information Technology (Honours) (Information Security), TAR UMT  
> **Supervisor:** Dr Tew Yi Qi | **Moderator:** Dr Tan Chi Wee  
> **Component Boundary:** MSB-domain visible image & short-video encryption (**strictly separate** from group partner Liong Ka Kien's LSB-domain steganography project).

---

## 1. Executive Summary

**KXBIT** is a zero-knowledge, full-stack **Model-View-Controller (MVC)** web platform for mathematically lossless (**MSE = 0, PSNR = ∞, 0 differing bits**) multi-stage encryption and decryption of **still images (PNG)** and **short videos (0–10 seconds in Matroska `.mkv` using FFV1 Version 3 lossless video)**.

- **Programming Languages:** Full-stack **JavaScript** (Vanilla ES2022 frontend + Node.js 18+ backend), **HTML5**, **CSS3**, **JSON/YAML** configs, plus pre-compiled **WebAssembly (WASM)** runtimes for FFmpeg (`@ffmpeg/core@0.12.10`) and MediaPipe AI segmentation.
- **Privacy Guarantee:** All encryption, decryption, AI segmentation, and FFV1 video encoding run **100% client-side in the browser**. Secret keys and plaintext media are **never** sent to the Node.js backend.
- **Zero External Server Dependencies:** The Node.js backend uses only built-in modules (`node:http`, `node:fs`, `node:path`, `node:crypto`, `node:zlib`) and requires no database.

---

## 2. Core System Capabilities

### 2.1 Customizable 3-Stage Reversible Encryption Pipeline (Images & Videos)
Users can operate in **Standard Mode** (quick presets) or **Advanced Mode** to customize and toggle three strictly bijective stages (always labelled by their descriptive names in the UI rather than "Stage 1/2/3"):

1. **Keyed Fisher–Yates Pixel Permutation**
   - Block granularity: `1×1` up to `32×32` px (presets: `1, 2, 4, 8, 16, 32` + custom integer `1–32`).
   - Mask-aware block partitioning with boundary fallback for non-divisible dimensions and curved ROI masks.
2. **RGB Channel Permutation**
   - Operates over the symmetric group $S_3 = \{\text{RGB, RBG, GRB, GBR, BRG, BGR}\}$.
   - Two UI modes: **Key-Driven Dynamic** (user selects any 1–6 active subset of $S_3$) or **Custom Keyed Sequence** (user-ordered sequence). *(Legacy Fixed RGB Order is removed from the UI while legacy decryption remains supported.)*
3. **MSB XOR Encryption**
   - Configurable bit-plane depth $k \in \{1..8\}$ (default $k = 2$, bitmask `0xC0`), selectable **R / G / B** channel flags, and interactive 8-bit plane map.

- **All 6 Stage Execution Orders:** Users can drag-and-drop or reorder stages into any of the 6 permutations of `{1, 2, 3}` (disabled stages automatically move to the bottom). Decryption parses the stored stage order from container metadata and automatically executes the **exact reverse order**.
- **Key Sources:** **Text Password** (salted iterated SHA-256) OR **Key Image** (direct 256-bit SHA-256 digest of uploaded file).
- **Live Three-Stage Preview:** Uses a fixed, harmless demonstration key so users can preview each stage visually without exposing their real secret key.

### 2.2 AI-Assisted Selective Region Protection (ROI)
Supported for both still images and short videos, running offline in browser WebAssembly:
- **Entire Image / Video**
- **Face Encryption** (MediaPipe Face Landmarker + temporal tracking)
- **Body Encryption** (MediaPipe Selfie Multiclass Segmenter + Dedicated Portrait Segmenter)
- **Custom ROI:**
  - **Static ROI** (images & videos)
  - **Moving ROI** (videos — user draws boxes at keyframe timestamps; linearly interpolated across intermediate frames)
- **Edge Refinement & Manual Editing:** Multi-Model Canny Edge pipeline (CIE-Lab colour distance, Scharr gradients, Canny non-maximum suppression & hysteresis, Color Guided Filter) + manual brush/eraser touch-up.

### 2.3 Short-Video Normalisation & Lossless FFV1 Matroska Container (0–10s)
- **User-Selectable Pre-Extraction Normalisation:** After uploading a 0–10s video, frames are **not** immediately forced to 480p @ 15 FPS. The user first selects:
  - **Target Resolution:** `480p`, `720p HD`, or `1080p Full HD` *(aspect-ratio preserved, never upscaled — e.g., a vertical `1080×1920` clip scaled to 720p becomes `464×832`, reported consistently on both encryption and decryption)*.
  - **Target Frame Rate:** `15 FPS`, `24 FPS`, or `30 FPS` *(up to 300 frames for 10s @ 30 FPS)*.
  - **Trim Controls:** Optional Start/End timestamps (bounded to 10s).
- **Playable Lossless Output (`.mkv`):** Encoded client-side via `@ffmpeg/core@0.12.10` with `-c:v ffv1 -level 3 -g 1 -slicecrc 1 -pix_fmt bgr0`, playable in standard FFV1-capable players such as **VLC Media Player**.
- **Preserved Original Audio:** Muxed via `-c:a copy` (with lossless PCM WAV `pcm_s16le` fallback if incompatible). **Explicitly disclosed in UI and metadata as unencrypted.**

### 2.4 Verification Comparison & Interactive Binary Explorers
- **Optional Original Image / Video Comparison:** Displays clean metric cards for **Overall MSE**, **Overall PSNR**, **Differing Bits** (XOR popcount), **Differing Pixels**, **Matching %**, **Matching Frames** (`N/N`), and a **Per-Frame Inspector** (for video, uploading the original clip auto-normalises it to the exact encrypted target resolution and FPS).
- **PNG Binary Explorer** (read-only): Inspects PNG signature, `IHDR`, decoded `msBX` v2 chunk, `IDAT`, `IEND`, offsets, lengths, CRC-32, and Hex/Binary viewer *(Validation section removed per user preference)*.
- **MKV Binary Explorer** (read-only): Pure-JS EBML VINT parser showing EBML Header, Segment, SeekHead, Info, Tracks, Clusters, Cues, Tags, Attachments (structured `kxbit_metadata.bin` viewer), Hex/Binary viewer, and File Space Utilisation breakdown.
- **Video Frame Explorer:** Frame scrubber + interactive pixel inspector (`(x, y)`, RGB, Hex, 8-bit MSB/LSB binary planes, ROI state).

---

## 3. Full-Stack MVC Architecture & Repository File Map

```text
FYP_MSB_1_video/
├── server.js                                   # Node.js HTTP MVC entry point, COOP/COEP headers, static server & path guard
├── package.json                                # npm start (`node server.js`), npm test (all 6 suites), Node >= 18
├── render.yaml                                 # Declarative Render Web Service cloud blueprint
├── vercel.json                                 # Static fallback config + COOP/COEP headers for Vercel
├── _headers                                    # Static fallback COOP/COEP headers for Cloudflare Pages
├── index.html                                  # Main SPA View (7-tab workspace)
├── KXBit Monogram.png                          # Brand logo
├── README.md                                   # Project overview
├── HANDOFF.md                                  # This handoff document
│
├── mvc/
│   ├── views/
│   │   └── style.css                           # Responsive dark-themed UI styles & comparison cards
│   ├── routes/
│   │   └── apiRoutes.js                        # Backend REST router (/api/*) with 50 MB payload cap
│   ├── models/                                 # SHARED between Browser ES Modules & Node.js Backend
│   │   ├── BitEngineModel.js                   # Core crypto, 3-stage dispatcher, PNG msBX v2 codec, legacy decoders
│   │   ├── MkvFfv1Model.js                     # HKDF-SHA-256, dual HMAC-SHA-256, kxbit_metadata.bin (KXBITMKV v1)
│   │   ├── MkvEbmlModel.js                     # Pure-JS EBML VINT & Matroska tree/attachment parser
│   │   └── BackendModelLoader.js               # Bridges shared ES models into CommonJS Node.js controllers
│   └── controllers/
│       ├── backend/
│       │   ├── HealthController.js             # GET /api/health
│       │   ├── CryptoController.js             # POST /api/validate/config
│       │   └── InspectController.js            # POST /api/inspect/png & POST /api/inspect/mkv
│       └── frontend/
│           ├── ImageController.js              # Image encrypt/decrypt, AI ROI, Live 3-Stage Preview, PNG Explorer
│           ├── VideoController.js              # Video normalisation, FFmpeg WASM FFV1, Moving ROI, Video Comparison
│           └── MkvExplorerController.js        # MKV Binary Explorer & Video Frame Explorer UI
│
├── tests/                                      # Automated Node.js ESM verification suites
│   ├── test_encrypted_png.mjs                  # Prints "ALL 21 TEST SUITES PASSED" (PNG msBX v2, 6 orders, blocks, RGB, k-MSB, Key Image, legacy)
│   ├── test_kxv_video.mjs                      # 12/12 checks (Legacy .kxv v1/v2 containers & masks)
│   ├── test_ai_detection_accuracy.mjs          # 10/10 checks (AI Face/Body mask & edge refinement accuracy)
│   ├── test_encrypted_video.mjs                # 9/9 checks (Video encryption, Moving ROI, comparison metrics)
│   ├── test_mkv_ffv1.mjs                       # Tests A/B/C (0 diff) + 0.5s/1s/5s/10s benchmarks + HMAC tamper tests
│   ├── test_mvc_backend.mjs                    # 5/5 checks (All 4 REST API endpoints + HTTP 403/404 security)
│   └── poc_ffv1_mkv.mjs                        # FFV1 Matroska proof-of-concept script
│
└── Local Project Documentation (Untracked / Not Required at Runtime):
    ├── HANDOFF.md
    ├── KXBIT_Project2_Chapters_1_to_4.docx
    ├── KXBIT_Project2_Chapters_5_to_7.docx
    └── KXBIT_Project2_Chapters_5_to_7_Expanded.docx
```

---

## 4. Cryptographic & Container Binary Specifications

### 4.1 Key Derivation & Authentication
- **Master Key (`MK`, 32 bytes):**
  - *Password:* Iterated salted SHA-256 (`100,000` default iterations, `16-byte CSPRNG salt`).
  - *Key Image:* Direct 256-bit SHA-256 digest of file bytes + salt.
- **PRNG Sampling (`prng.nextInt(max)`):** Both Stage 1 (Fisher–Yates) and Stage 2 (RGB channel selection) use 32-bit unsigned modulo `(this.nextUint32() % max) >>> 0` (modulo bias for `max = 6` is $\approx 9.3 \times 10^{-10}$).
- **Video Per-Frame / Per-Stage Key Expansion (RFC 5869 HKDF-SHA-256):**
  - `K_mac = HKDF-Expand(PRK, "kxbit-mac-v2", 32)`
  - `K_{f,s} = HKDF-Expand(PRK, "kxbit-f" || f || "-s" || s, 32)` for frame $f \in [0..N-1]$, stage $s \in \{1,2,3\}$.
- **Dual HMAC-SHA-256 Integrity (RFC 2104, in `kxbit_metadata.bin`):**
  - `cipherAuthTag` (32B): Authenticates header + compressed ROI masks + encrypted video frames (rejects tampering/wrong keys immediately).
  - `plainAuthTag` (32B): Verifies decrypted plaintext frames match the original frames bit-for-bit.

### 4.2 Still Image Container — PNG `msBX` Chunk (Schema v2)
- Ancillary PNG chunk `msBX` placed before `IEND`:
  - **51-byte compact fixed header:** Byte 0 = `0xB2` (4-bit magic nibble `0xB` + 4-bit schema version `2`), 2 packed flag/parameter bytes, 16B salt, and 32B SHA-256 verification tag (plus optional extended stage-config / compressed ROI mask trailer). *(Legacy standalone `.msbx` 68B files use ASCII `"MSBX"` + version `1`; legacy PNG `msBX`/`msBx` Schema v1 76B headers used `"KENX-ENC"` + version `1`.)*
  - **Compressed binary ROI mask payload** (smallest codec chosen automatically).
  - **32-byte SHA-256 verification tag** + standard PNG 4-byte CRC-32 trailer.
- **Backward Compatibility:** Decryption also reads legacy `msBx` PNG chunks and standalone 68-byte `.msbx` files.

### 4.3 Short-Video Container — Matroska `.mkv` (FFV1 v3 + `kxbit_metadata.bin`)
- **Video Track:** FFV1 Version 3 (`-c:v ffv1 -level 3 -g 1 -slicecrc 1 -pix_fmt bgr0`) — lossless 8-bit RGB, intra-frame only.
- **Audio Track:** Original audio via `-c:a copy` (or `pcm_s16le` fallback), unencrypted.
- **Matroska Tag:** `KXBIT_FORMAT=KXBITMKV_v1`.
- **Matroska Binary Attachment:** `kxbit_metadata.bin` (`application/octet-stream`):
  - Magic `"KXBITMKV"` (8B), Container Version `1`, Algo Version `2`, 16B salt, dimensions/FPS/frame count/audio flag, custom stage config, `ZLIB(RLE + Frame-Dedup)` per-frame ROI masks, `cipherAuthTag` (32B), `plainAuthTag` (32B).
- **Backward Compatibility:** Decryption also reads legacy `.kxv` v1/v2 containers.

---

## 5. Backend REST API & Security Configuration

| Method & Endpoint | Controller | Purpose |
| :--- | :--- | :--- |
| `GET /api/health` | `HealthController.js` | Cloud liveness/health check (`200 OK`, uptime, Node version, MVC status). |
| `POST /api/validate/config` | `CryptoController.js` | Validates JSON stage order, block size (`1–32`), RGB $S_3$ sequence, and `k`-MSB (`1–8`). |
| `POST /api/inspect/png` | `InspectController.js` | Stateless read-only PNG chunk & `msBX` v2 metadata parser (≤ 50 MB). |
| `POST /api/inspect/mkv` | `InspectController.js` | Stateless read-only Matroska EBML & `kxbit_metadata.bin` parser (≤ 50 MB). |

### Critical Security & Runtime Settings (`server.js` & `apiRoutes.js`)
- **Bind Address:** `HOST = process.env.HOST || '0.0.0.0'`, `PORT = parseInt(process.env.PORT || '3000', 10)`.
- **WASM Isolation Headers (MUST PRESERVE):**
  - `Cross-Origin-Opener-Policy: same-origin`
  - `Cross-Origin-Embedder-Policy: credentialless` *(do NOT change to `require-corp` or MediaPipe CDN assets will be blocked)*.
- **Path Traversal Guard:** Rejects any resolved path outside `ROOT_DIR` or inside `node_modules` with `HTTP 403 Forbidden`.
- **Upload Limit:** `MAX_BODY_BYTES = 50 * 1024 * 1024` (50 MB).

---

## 6. UI Conventions & Locked User Decisions

When modifying the frontend (`index.html`, `style.css`, controllers), preserve these finalized user decisions:
1. **7-Tab Top Header (exact concise names):**
   - `Image Encryption` | `Image Decryption` | `Video Encryption` | `Video Decryption` | `PNG Binary Explorer` | `MKV Binary Explorer` | `Video Frame Explorer`
2. **Removed Features (Do Not Re-Add):**
   - Invisible Steganography tab (belongs to partner's LSB project).
   - FYP Theory & Math tab.
   - Optional Mask Privacy Protection (XOR-encrypting mask inside `msBX`).
   - Section "5. Validation" inside PNG Binary Explorer.
3. **Stage Naming:** Always use descriptive names (**Keyed Fisher–Yates Pixel Permutation**, **RGB Channel Permutation**, **MSB XOR Encryption**) rather than numbered labels like "Stage 1 / Stage 2 / Stage 3".

---

## 7. Quick Start, Testing & Deployment

### Local Development
```powershell
# Requires Node.js >= 18.0.0 (no database or server npm install needed)
npm start
# Open http://localhost:3000/
# Health check: http://localhost:3000/api/health
```

### Verified Local Test Environment
- **OS:** Windows 11 (`Build 10.0.26200`)
- **Node.js:** `v26.8.1` (`package.json` requires `>= 18.0.0`)
- **Browser:** Google Chrome `158.0.8127.37`
- **External Media Player:** VLC Media Player `3.0.21`

### Run All 6 Automated Verification Suites
```powershell
npm test
```
Or run individually:
```powershell
node tests/test_encrypted_png.mjs          # Expected: "ALL 21 TEST SUITES PASSED"
node tests/test_kxv_video.mjs              # Expected: 12/12 passed
node tests/test_ai_detection_accuracy.mjs  # Expected: 10/10 passed
node tests/test_encrypted_video.mjs        # Expected: 9/9 passed
node tests/test_mkv_ffv1.mjs               # Expected: Tests A/B/C (0 diff) + 4 benchmarks passed
node tests/test_mvc_backend.mjs            # Expected: 5/5 passed
```

### Cloud Deployment on Render (Recommended Full-Stack Host)
1. Push repository to GitHub (`main` branch).
2. In Render Dashboard → **New → Blueprint** (or **Web Service**) → select `FYP_MSB_1_video`.
3. Render automatically reads `render.yaml`:
   - `runtime: node`, `startCommand: npm start`, `healthCheckPath: /api/health`, `autoDeploy: true`.
4. Verify `https://<your-service>.onrender.com/api/health` returns `HTTP 200 OK`.
*(Note: Cloudflare Pages / Vercel only host static frontend assets and cannot run `server.js` `/api/*` endpoints.)*

---

## 8. Known Limitations & Future Roadmap

| Area | Current Constraint | Recommended Future Enhancement |
| :--- | :--- | :--- |
| **Audio Track** | Original audio preserved unencrypted in `.mkv` (explicitly disclosed). | Add optional AES-GCM or keyed PCM-sample audio encryption toggle. |
| **Video Length & RAM** | Bounded to 0–10s (≤ 300 frames) due to 32-bit browser WASM memory. | Stream chunks via WebCodecs API / WebGPU for multi-minute clips. |
| **Lossy Chat Platforms** | Re-encoding PNG→JPEG or MKV→H.264 destroys lossless bits/chunks. | Add optional ZIP-wrapper export or warn users to send as raw files. |
| **Key Exchange** | Password or Key Image shared out-of-band. | Add optional X25519 / post-quantum ML-KEM Master Key wrapping. |
| **Mobile UX** | Complex hex explorers & mask brushing are desktop-oriented. | Build touch-optimised Progressive Web App (PWA) layout. |
