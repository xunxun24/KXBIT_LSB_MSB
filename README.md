# KXBIT — Unified LSB Steganography & MSB Reversible Scrambling Platform

A unified, mobile-responsive Final Year Project (FYP) web platform that combines **both ends of every 8-bit RGB pixel channel** in a single two-tab application:

- **Live Deployment (Render):** https://kxbit-lsb-msb.onrender.com/

| Tab | Module | Target Bits | Primary Purpose | Detailed Documentation |
| :--- | :--- | :--- | :--- | :--- |
| **Tab 1** | **LSB Steganography (KARLS)** | Lowest Bits (`0–2`) | Imperceptible data hiding, forensic video DRM watermarking & blind auto-extraction | [README_LSB.md](README_LSB.md) |
| **Tab 2** | **MSB Reversible Scrambling (KXBIT)** | Upper $k$-MSB Bits (`1..8`) | Visual privacy protection for images & short videos with **0 pixels different** lossless recovery | [README_MSB.md](README_MSB.md) |

---

## Unified Platform Highlights

- **Single Host Deployment:** Powered by **ASP.NET Core 8.0** (`Program.cs`) inside a **Docker** container on Render (`Dockerfile`, `render.yaml`), serving both the C#/OpenCV/YOLO LSB backend APIs and the 100% client-side MSB MVC/WebAssembly engine under one URL.
- **Cross-Origin Isolation (`COOP` / `COEP`):** `Program.cs` configures `Cross-Origin-Opener-Policy: same-origin` and `Cross-Origin-Embedder-Policy: credentialless` so MSB's FFmpeg WebAssembly (`SharedArrayBuffer`) runs natively in the browser.
- **Full-Screen Desktop & Mobile Handphone UI:** Unified shell (`wwwroot/index.html`) with persistent tab state, synced Light/Dark mode across both tabs, full-width desktop viewports, and touch-friendly mobile layouts.

---

## Quick Start (Local Development)

### Prerequisites
- [.NET 8.0 SDK / Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)

### Run Locally
```powershell
dotnet build FypKarls.csproj
dotnet run --project FypKarls.csproj --urls http://127.0.0.1:3000
```

Then open:
- **Unified Platform:** http://localhost:3000
- **LSB Steganography Tab:** http://localhost:3000/#lsb
- **MSB Reversible Scrambling Tab:** http://localhost:3000/#msb
