# LSB Steganography — KARLS Adaptive Image & Video Forensic DRM Module

Part of the **KXBIT Unified Multimedia Security Platform** ([Live Deployment](https://kxbit-lsb-msb.onrender.com/#lsb)).

The **LSB Steganography (KARLS — Key-Adaptive ROI LSB)** module focuses on **covert information hiding, forensic video DRM watermarking, and blind automatic extraction** using the **Least Significant Bits (Bits `0–2`)** of RGB pixels so hidden data remains visually imperceptible.

---

## 1. Key Capabilities

### Image Studio (`Embed`, `Extract`, `Visual Comparator`)
- **Key-Adaptive ROI LSB Embedding (`KarlsEmbedder`, `KarlsSelector`, `PixelComplexity`):**
  - Strictly embeds payload bits inside the selected **Region of Interest (ROI)** while keeping the Alpha channel untouched.
  - Evaluates local pixel texture complexity using the upper 5 bits (`0xF8` mask), ensuring complexity is mathematically identical before and after modifying bits `0–2`.
  - Uses deterministic keyed pseudorandom selection across pixels, RGB channels, and bit positions.
- **Multi-Mode ROI Selection:**
  - **AI Object Segmentation:** `YOLOv8n-seg` (`Models/yolov8n-seg.onnx`) via ONNX Runtime (`YoloDotNet`).
  - **Canny Edge ROI:** OpenCV Grayscale + Canny edge detector (`GrayscaleCannyRoiGenerator`).
  - **Manual ROI / Full Image:** Interactive canvas bounding-box selection or full-frame embedding.
- **Customizable RGB Bit-Plane Matrix:**
  - Supports presets (*Full*, *Green-Immune*, *Stealth*, *Blue-Only*) or custom per-channel bit toggles (`Bit 0–2`).
- **Blind Auto-Extraction (`RoiBorderMarker`, `KarlsExtractor`):**
  - Automatically locates the embedded ROI border markers and auto-detects the active RGB bit-plane matrix using **only the stego media and password** — no original cover image or manual ROI coordinates required.
- **Visual Comparator:**
  - Computes **PSNR**, **MSE**, and pixel difference heatmaps comparing cover vs. stego images.

### Video Forensic Studio
- **Lossless FFV1 Video Steganography & Trimming (`VideoProcessor`, `VideoTrimmer`):**
  - Supports Step 1 video trimming and lossless FFmpeg audio preservation (`VideoAudioPreserver`).
- **Forensic DRM Leak Tracing (`VideoForensicEngine`):**
  - Embeds recipient identity (`UserId`, `UserName`, `Email`, `Department`, `Role`), `SessionId`, `ClientIp`, `DeviceFingerprint`, and MYT (UTC+8) **expiry lease timestamps** into video frames.
  - Supports **Multi-Tier Authorization** (`LayeredPayloadBuilder`) and frame-level forensic extraction.
- **Video Comparator:**
  - Compares original vs. stego video frames with quantitative quality metrics and amplified difference heatmaps.

---

## 2. Cryptographic & Integrity Architecture

- **Authenticated Encryption (`PayloadEncryptor`):** **AES-256-GCM** with a 256-bit derived key, unique **12-byte nonce**, and **16-byte authentication tag**.
- **Integrity Verification (`IntegrityVerifier` & `PayloadBuilder`):** Exact binary container framing (`FixedOverhead + 8` = 94 B for dual-payload containers: Magic, Version, Salt, Nonce, Tag, Length headers, and HMAC) — rejects wrong passwords and tampered pixels immediately.

---

## 3. Project Structure (LSB Module)

| Path | Description |
| :--- | :--- |
| `Controllers/StegoController.cs` | REST API (`/api/stego/*`) for image ROI generation, capacity calculation, embedding, blind extraction, and comparison |
| `Controllers/VideoForensicController.cs` | REST API (`/api/videoforensic/*`, `/api/videoid/*`) for video trimming, FFV1 embedding, audio muxing, DRM extraction, and comparison |
| `Core/` | Low-level pixel engine (`PixelEngine`, `Pixel32`, `BitOps`, `BmpHandler`) |
| `Cryptography/` | `PayloadEncryptor` (AES-256-GCM), `KeyDerivation`, `IntegrityVerifier`, `LayeredPayloadBuilder` |
| `Roi/` | `YoloRoiGenerator`, `GrayscaleCannyRoiGenerator`, `ManualRoiGenerator`, `RoiBorderMarker`, `RoiMask` |
| `Steganography/` | `KarlsEmbedder`, `KarlsExtractor`, `KarlsSelector`, `CapacityCalculator`, `PixelComplexity`, `PayloadBuilder`, `CustomLsbEngine` |
| `Video/` | `VideoForensicEngine`, `VideoProcessor`, `VideoTrimmer`, `VideoAudioPreserver`, `VideoIntervalCapacityAnalyzer` |
| `Workflows/` | `EmbedWorkflow`, `ExtractWorkflow` |
| `Models/yolov8n-seg.onnx` | Pre-trained YOLOv8n segmentation model for AI ROI detection |
| `wwwroot/lsb.html`, `wwwroot/css/style.css`, `wwwroot/js/app.js` | Responsive Desktop & Mobile SPA frontend for Image Studio & Video Forensic Studio |

---

## 4. Tech Stack & Running Locally

- **Backend:** C# / ASP.NET Core 8.0 (`FypKarls.csproj`), `OpenCvSharp4`, `Microsoft.ML.OnnxRuntime`, `YoloDotNet`, `Magick.NET`, `FFmpeg`.
- **Frontend:** HTML5, CSS3, Vanilla JavaScript (Desktop & Mobile responsive with fixed bottom navigation bar).

```powershell
# Build and run the unified platform (hosts both LSB and MSB)
dotnet build FypKarls.csproj
dotnet run --project FypKarls.csproj --urls http://127.0.0.1:3000
```

Open **http://localhost:3000/#lsb** in your browser.
