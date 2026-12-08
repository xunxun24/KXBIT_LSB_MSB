# MSB Reversible Scrambling — KXBIT 0-Pixel-Difference Image & Short-Video Encryption

Part of the **KXBIT Unified Multimedia Security Platform** ([Live Deployment](https://kxbit-lsb-msb.onrender.com/#msb)).

The **MSB Reversible Scrambling (KXBIT)** module focuses on **visual privacy protection with guaranteed bit-exact lossless recovery (`0 pixels different`, MSE = `0`, PSNR = `∞`)** for still images and short videos — running **100% client-side in the browser** so raw private media never leaves the user's device.

---

## 1. Core Concept & 6 Integrated Modules

Unlike irreversible blurring or mosaic censorship, KXBIT scrambles the **Most Significant Bits ($k$-MSB)** together with reversible pixel and RGB channel permutations. Authorized users with the correct **Text Password** or **Key Image** recover the exact original image or video with **0 pixels different**.

1. **Image Encryption** — Full-frame or AI-selective 3-stage lossless encryption to a standard viewable `encrypted_photo.png` (`msBX` Schema v2) with automatic 0-pixel-error self-verification.
2. **Image Decryption** — Reads `msBX` (and legacy `msBx`) metadata automatically, verifies the 32-byte SHA-256 tag, and restores the exact original image.
3. **Video Encryption** — Displays the original uploaded video first, lets the user choose **480p / 720p / 1080p**, **15 / 24 / 30 FPS**, and trim (up to `10s`), then encrypts frame-by-frame into lossless **Matroska FFV1 v3 (`.mkv`)** via FFmpeg WebAssembly.
4. **Video Decryption** — Decrypts `.mkv` (and legacy `.kxv`) files with HMAC-SHA-256 verification, lossless audio restoration, and optional original-video verification comparison.
5. **PNG Binary Explorer** — Read-only user-upload forensic inspector showing PNG chunks (`IHDR`, `msBX`, `IDAT`, `IEND`), CRC-32 checksums, raw Hex/Binary bytes, and key compatibility tests.
6. **MKV Binary Explorer** — Read-only user-upload Matroska EBML inspector showing `SeekHead`, `Info`, `Tracks` (`V_FFV1`), `Clusters`, `CuePoints`, file space utilization, raw Hex/Binary bytes, and decoded `kxbit_metadata.bin`.

---

## 2. Customizable 3-Stage Reversible Cipher

Both **Standard Mode** and **Advanced Mode** derive keys from the user's **Text Password** (enforcing inline strong-password rules on encryption: min 8 chars, uppercase, lowercase, number, and special character) or **Key Image** (SHA-256 hash of exact file bytes):

1. **Key Derivation:** Fresh **16-byte CSPRNG random salt** + **100,000-round iterated SHA-256 KDF** → 256-bit Master Key → domain-separated **`Xoshiro128**`** PRNG keystreams (`STAGE1_PIXEL_PERM`, `STAGE2_CHANNEL_PERM`, `STAGE3_MSB_XOR`, `MASK_PROTECT_STREAM`).
2. **Stage 1 — Keyed Fisher–Yates Pixel Permutation:** Shuffles pixel positions (`1×1` in Standard Mode; customizable `1×1` to `32×32` blocks in Advanced Mode).
3. **Stage 2 — 6-State RGB Channel Permutation:** Permutes `(R, G, B)` across `RGB, RBG, GRB, GBR, BRG, BGR` (keyed all-6 in Standard Mode; subset, fixed, or custom sequence in Advanced Mode).
4. **Stage 3 — $k$-MSB XOR Scrambling ($1 \le k \le 8$):** XORs the top $k$ most significant bits of each active RGB channel with the `Xoshiro128**` keystream (all RGB in Standard Mode; selectable channels in Advanced Mode).
5. **Customizable Stage Order:** In Advanced Mode, users can toggle stages ON/OFF and select any of the **6 stage orders**; decryption automatically reverses the exact inverse order.
6. **Tamper & Wrong-Key Rejection:** Every PNG (`msBX`) and MKV (`kxbit_metadata.bin`) stores a **32-byte SHA-256 / HMAC-SHA-256 verification tag**. Wrong keys or even **1-bit tampering** immediately abort decryption.

---

## 3. Client-Side AI Contour Detection

Runs 100% in the browser via **MediaPipe Tasks Vision (WASM)** + classical computer vision edge refinement:
- **4 MediaPipe Models:** `FaceLandmarker` (478-point 3D mesh), `BlazeFace` (backup/group faces), `EfficientDet-Lite0` (per-person boxes), and `Selfie Multiclass` + `Portrait Segmenter` (hair/skin/clothes vs. background).
- **1-Pixel Edge Snapping:** **3×3 Rotational-Invariant Scharr Gradient** (CIE-Lab / RGB) + **Canny Edge Detection** (Non-Maximum Suppression + Hysteresis) + **Colour Guided Filter** (*He et al., 2013*).
- **Lossless Mask Storage:** Binary masks are compressed with **LEB128 RLE** (with optional **Mask Privacy Protection** encryption) and stored inside `msBX` / `kxbit_metadata.bin` so decryption never re-runs AI.

---

## 4. Self-Describing Lossless Containers

- **Still Images (`encrypted_photo.png`):** Standard ISO/IEC 15948 PNG viewable in any OS/browser, storing scrambled pixels in `IDAT` and compact non-secret decryption metadata in private ancillary chunk **`msBX`** (Schema v2 magic nibble `0xB`, version, KDF preset, salt, 32B tag, stage config, compressed mask — never stores passwords or raw keys).
- **Short Videos (`KXBIT_Encrypted.mkv`):** Standard Matroska `.mkv` encoded with lossless **FFV1 v3 (`bgr0`)** via FFmpeg WASM (`SharedArrayBuffer` enabled by `COOP: same-origin` & `COEP: credentialless` headers), attaching authenticated `kxbit_metadata.bin` (`KXBITMKV` v1).

---

## 5. Project Structure (MSB MVC Module)

| Path | Description |
| :--- | :--- |
| `wwwroot/msb/index.html`, `wwwroot/msb/mvc/views/style.css` | 6-module MSB View layer (Desktop & Mobile responsive, synced Dark/Light mode) |
| `mvc/models/BitEngineModel.js` | Core 3-stage cipher, 100k SHA-256 KDF, `Xoshiro128**`, `msBX` PNG encoder/decoder, LEB128 RLE masks |
| `mvc/models/MkvEbmlModel.js` | Pure-JS Matroska `.mkv` EBML binary parser & `kxbit_metadata.bin` HMAC schema |
| `mvc/models/MkvFfv1Model.js` | FFmpeg WebAssembly FFV1 v3 (`bgr0`) lossless video encoder/decoder |
| `mvc/controllers/frontend/ImageController.js` | Image Encryption, Image Decryption, PNG Binary Explorer, MediaPipe AI + Scharr/Canny/Guided Filter |
| `mvc/controllers/frontend/VideoController.js` | Video Encryption, Video Decryption, resolution/FPS preparation, original-video comparison |
| `mvc/controllers/frontend/MkvExplorerController.js` | MKV Binary Explorer UI controller (EBML tree, space usage, Hex/Binary & metadata views) |
| `tests/` | Automated Node.js test suites (`test_encrypted_png.mjs`, `test_mkv_ffv1.mjs`, `test_kxv_video.mjs`, `test_ai_detection_accuracy.mjs`, etc.) |

---

## 6. Known Limitations & Transfer Note

- **Avoid Lossy Re-Compression:** Sending `encrypted_photo.png` in standard compressed "Photo" mode over chat apps (e.g., WhatsApp) converts PNG to lossy JPEG and strips `msBX`. Always transfer as an **uncompressed Document / File**, email attachment, cloud drive, or USB.
- **Browser Video Ceiling:** Short videos are capped at **10 seconds** to keep browser WebAssembly memory usage smooth on desktop and mobile devices.

---

## 7. Running Locally & Testing

```powershell
# Run unified platform (hosts both LSB and MSB with COOP/COEP headers)
dotnet run --project FypKarls.csproj --urls http://127.0.0.1:3000
```

Open **http://localhost:3000/#msb** in your browser.
