using System;
using System.IO;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using FypKarls.Core;
using FypKarls.Models;
using FypKarls.Roi;
using FypKarls.Steganography;
using FypKarls.Workflows;
using FypKarls.Video;
using OpenCvSharp;

namespace FypKarls.Controllers
{
    /// <summary>REST API controller for KARLS image steganography, ROI segmentation, blind extraction, and Custom LSB Lab.</summary>
    [ApiController]
    [Route("api/stego")]
    public class StegoController : ControllerBase
    {
        private readonly IWebHostEnvironment _env;

        /// <summary>Initializes StegoController with hosting environment for model path resolution.</summary>
        public StegoController(IWebHostEnvironment env)
        {
            _env = env;
        }

        /// <summary>Locates yolov8n-seg.onnx in the build output directory or content root.</summary>
        private string GetYoloModelPath()
        {
            string path1 = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Models", "yolov8n-seg.onnx");
            if (System.IO.File.Exists(path1)) return path1;

            string path2 = Path.Combine(_env.ContentRootPath, "Models", "yolov8n-seg.onnx");
            if (System.IO.File.Exists(path2)) return path2;

            throw new FileNotFoundException("YOLO ONNX model (yolov8n-seg.onnx) was not found in the Models directory.");
        }

        /// <summary>Builds a spatial RoiMask according to mode ("ai", "canny"/"grayscale", "manual", or "full").</summary>
        private RoiMask CreateRoiMask(PixelEngine engine, string roiMode, int rx, int ry, int rw, int rh)
        {
            if (roiMode.Equals("ai", StringComparison.OrdinalIgnoreCase))
            {
                string modelPath = GetYoloModelPath();
                var generator = YoloRoiGenerator.GetShared(modelPath);
                return generator.GenerateMask(engine);
            }
            else if (roiMode.Equals("grayscale", StringComparison.OrdinalIgnoreCase) || roiMode.Equals("canny", StringComparison.OrdinalIgnoreCase))
            {
                return GrayscaleCannyRoiGenerator.GenerateMask(engine);
            }
            else if (roiMode.Equals("manual", StringComparison.OrdinalIgnoreCase))
            {
                if (rw <= 0 || rh <= 0)
                {
                    throw new ArgumentException("Please specify a valid manual bounding box ROI (Width and Height must be > 0).");
                }
                return ManualRoiGenerator.FromRectangle(engine.Width, engine.Height, rx, ry, rw, rh);
            }
            else
            {
                // Full Frame ROI
                var fullMask = new RoiMask(engine.Width, engine.Height);
                fullMask.SetRectangle(0, 0, engine.Width, engine.Height, true);
                return fullMask;
            }
        }

        /// <summary>Calculates usable payload byte budget and ROI spatial coverage for an uploaded image.</summary>
        [HttpPost("capacity")]
        [RequestSizeLimit(100_000_000)]
        public IActionResult CheckCapacity([FromForm] IFormFile file, [FromForm] string roiMode, [FromForm] int roiX, [FromForm] int roiY, [FromForm] int roiWidth, [FromForm] int roiHeight, [FromForm] string? password, [FromForm] string? configJson = null)
        {
            if (file == null || file.Length == 0)
                return BadRequest(new { success = false, errorMessage = "No file was uploaded." });

            try
            {
                using var ms = new MemoryStream();
                file.CopyTo(ms);
                byte[] fileBytes = ms.ToArray();

                PixelEngine engine = BmpHandler.LoadFromBytes(fileBytes);
                RoiMask roi = CreateRoiMask(engine, roiMode ?? "full", roiX, roiY, roiWidth, roiHeight);

                string pwd = string.IsNullOrEmpty(password) ? "DefaultKarlsPassword123!" : password;
                byte[] embeddingKey = Cryptography.KeyDerivation.DeriveKey(pwd, Encoding.UTF8.GetBytes("KARLS_EMBEDDING_KEY_SALT"));

                RoiType rType = RoiType.Full;
                if (string.Equals(roiMode, "ai", StringComparison.OrdinalIgnoreCase)) rType = RoiType.AiDetection;
                else if (string.Equals(roiMode, "grayscale", StringComparison.OrdinalIgnoreCase) || string.Equals(roiMode, "canny", StringComparison.OrdinalIgnoreCase)) rType = RoiType.GrayscaleEdge;
                else if (string.Equals(roiMode, "manual", StringComparison.OrdinalIgnoreCase)) rType = RoiType.ManualBox;

                RoiBorderMarker.AnalyzeRoi(roi, out int rx, out int ry, out int rw, out int rh, out _);
                RoiMask coreMask = (rType == RoiType.ManualBox || rType == RoiType.Full)
                    ? RoiBorderMarker.GetCoreMask(engine.Width, engine.Height, rx, ry, rw, rh)
                    : RoiBorderMarker.SeparateBorderAndCore(roi).coreMask;

                CustomLsbConfig? customConfig = ParseKarlsConfig(configJson);
                int capacityBytes = CapacityCalculator.CalculateCapacityBytes(engine, coreMask, embeddingKey, customConfig);

                return Ok(new CapacityCheckResponseDto
                {
                    Success = true,
                    Width = engine.Width,
                    Height = engine.Height,
                    AvailableCapacityBytes = capacityBytes,
                    RoiCoveragePercent = Math.Round(coreMask.CoveragePercent, 2)
                });
            }
            catch (Exception ex)
            {
                return Ok(new CapacityCheckResponseDto
                {
                    Success = false,
                    ErrorMessage = ex.Message
                });
            }
        }

        /// <summary>Parses custom RGB matrix JSON and clamps bit indices to [0..2] to preserve 0xF8 invariance.</summary>
        private static CustomLsbConfig? ParseKarlsConfig(string? configJson)
        {
            if (string.IsNullOrEmpty(configJson)) return null;
            try
            {
                var cfg = System.Text.Json.JsonSerializer.Deserialize<CustomLsbConfig>(configJson, new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (cfg != null)
                {
                    // Strictly clamp all bit positions to [0, 2] to 100% preserve Grayscale Canny 0xF8 bitmask invariance!
                    if (cfg.BitsR != null) cfg.BitsR = cfg.BitsR.Where(b => b >= 0 && b <= 2).ToList();
                    if (cfg.BitsG != null) cfg.BitsG = cfg.BitsG.Where(b => b >= 0 && b <= 2).ToList();
                    if (cfg.BitsB != null) cfg.BitsB = cfg.BitsB.Where(b => b >= 0 && b <= 2).ToList();
                }
                return cfg;
            }
            catch { return null; }
        }

        /// <summary>Runs YOLOv8n-seg ONNX segmentation and returns bounding coordinates + cyan mask overlay.</summary>
        [HttpPost("detect-roi")]
        [RequestSizeLimit(100_000_000)]
        public IActionResult DetectRoi([FromForm] IFormFile file)
        {
            if (file == null || file.Length == 0)
                return BadRequest(new { success = false, errorMessage = "No image uploaded." });

            try
            {
                using var ms = new MemoryStream();
                file.CopyTo(ms);
                byte[] fileBytes = ms.ToArray();

                PixelEngine engine = BmpHandler.LoadFromBytes(fileBytes);
                string modelPath = GetYoloModelPath();
                var generator = YoloRoiGenerator.GetShared(modelPath);
                RoiMask mask = generator.GenerateMask(engine);

                int minX = engine.Width, minY = engine.Height, maxX = 0, maxY = 0;
                bool found = false;

                // Create a preview overlay where ROI pixels are highlighted in cyan/green
                var overlayEngine = new PixelEngine(engine.Width, engine.Height);
                for (int y = 0; y < engine.Height; y++)
                {
                    for (int x = 0; x < engine.Width; x++)
                    {
                        Pixel32 orig = engine.GetPixel(x, y);
                        if (mask[x, y])
                        {
                            found = true;
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;

                            // Blend 50% with cyan
                            byte r = (byte)(orig.R * 0.5);
                            byte g = (byte)(Math.Min(255, orig.G * 0.5 + 128));
                            byte b = (byte)(Math.Min(255, orig.B * 0.5 + 200));
                            overlayEngine.SetPixel(x, y, new Pixel32(r, g, b, 255));
                        }
                        else
                        {
                            // Dim non-ROI
                            byte gray = (byte)(0.299 * orig.R + 0.587 * orig.G + 0.114 * orig.B);
                            overlayEngine.SetPixel(x, y, new Pixel32((byte)(gray * 0.4), (byte)(gray * 0.4), (byte)(gray * 0.4), 255));
                        }
                    }
                }

                int roiX = found ? minX : 0;
                int roiY = found ? minY : 0;
                int roiWidth = found ? (maxX - minX + 1) : engine.Width;
                int roiHeight = found ? (maxY - minY + 1) : engine.Height;

                byte[] pngBytes = BmpHandler.ToPngBytes(overlayEngine);
                string base64 = "data:image/png;base64," + Convert.ToBase64String(pngBytes);

                return Ok(new
                {
                    success = true,
                    width = engine.Width,
                    height = engine.Height,
                    roiX = roiX,
                    roiY = roiY,
                    roiWidth = roiWidth,
                    roiHeight = roiHeight,
                    roiCoveragePercent = Math.Round(mask.CoveragePercent, 2),
                    isOrganicSilhouette = mask.IsOrganicSilhouette,
                    previewOverlayBase64 = base64
                });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, errorMessage = ex.Message });
            }
        }

        /// <summary>Executes the 4-stage 0xF8 Grayscale Canny edge pipeline and returns all intermediate stages.</summary>
        [HttpPost("detect-canny-roi")]
        [RequestSizeLimit(100_000_000)]
        public IActionResult DetectCannyRoi([FromForm] IFormFile file, [FromForm] double? threshold1, [FromForm] double? threshold2)
        {
            if (file == null || file.Length == 0)
                return BadRequest(new { success = false, errorMessage = "No image uploaded." });

            try
            {
                using var ms = new MemoryStream();
                file.CopyTo(ms);
                byte[] fileBytes = ms.ToArray();

                PixelEngine engine = BmpHandler.LoadFromBytes(fileBytes);
                var pipeline = GrayscaleCannyRoiGenerator.GenerateDetailedPipeline(engine, threshold1 ?? 50, threshold2 ?? 150);
                RoiMask mask = pipeline.Mask;

                int minX = engine.Width, minY = engine.Height, maxX = 0, maxY = 0;
                bool found = false;

                // Create a preview overlay where Canny edges are highlighted in Electric Cyan
                var overlayEngine = new PixelEngine(engine.Width, engine.Height);
                for (int y = 0; y < engine.Height; y++)
                {
                    for (int x = 0; x < engine.Width; x++)
                    {
                        Pixel32 orig = engine.GetPixel(x, y);
                        if (mask[x, y])
                        {
                            found = true;
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;

                            // Highlight edge in bright Electric Cyan (0, 255, 230)
                            overlayEngine.SetPixel(x, y, new Pixel32(0, 255, 230, 255));
                        }
                        else
                        {
                            // Dim non-edge regions into Grayscale
                            byte gray = (byte)(0.299 * orig.R + 0.587 * orig.G + 0.114 * orig.B);
                            overlayEngine.SetPixel(x, y, new Pixel32((byte)(gray * 0.4), (byte)(gray * 0.4), (byte)(gray * 0.4), 255));
                        }
                    }
                }

                int roiX = found ? minX : 0;
                int roiY = found ? minY : 0;
                int roiWidth = found ? (maxX - minX + 1) : engine.Width;
                int roiHeight = found ? (maxY - minY + 1) : engine.Height;

                byte[] pngBytes = BmpHandler.ToPngBytes(overlayEngine);
                string base64 = "data:image/png;base64," + Convert.ToBase64String(pngBytes);

                return Ok(new
                {
                    success = true,
                    width = engine.Width,
                    height = engine.Height,
                    roiX = roiX,
                    roiY = roiY,
                    roiWidth = roiWidth,
                    roiHeight = roiHeight,
                    roiCoveragePercent = Math.Round(mask.CoveragePercent, 2),
                    previewOverlayBase64 = base64,
                    stages = new[]
                    {
                        new {
                            step = 1,
                            title = "Stage 1: 0xF8 MSB Grayscale",
                            subtitle = "0xF8 高位锁定灰度化",
                            desc = "Converts RGB to grayscale using 0xF8 bitmask invariance (top 5 bits) to guarantee 100% blind decoder synchronization.",
                            imageBase64 = pipeline.Stage1GrayscaleBase64
                        },
                        new {
                            step = 2,
                            title = "Stage 2: 3x3 Gaussian Blur",
                            subtitle = "3×3 高斯滤波平滑去噪",
                            desc = "Applies a 3x3 Gaussian kernel to eliminate sensor high-frequency noise and prevent false-positive edge detection.",
                            imageBase64 = pipeline.Stage2BlurredBase64
                        },
                        new {
                            step = 3,
                            title = "Stage 3: Canny Raw 1px Edges",
                            subtitle = "OpenCV Canny 双阈值边缘骨架 (50 / 150)",
                            desc = "Calculates Sobel gradients with Non-Maximum Suppression (NMS) and hysteresis thresholds to isolate 1px edge ridges.",
                            imageBase64 = pipeline.Stage3EdgesBase64
                        },
                        new {
                            step = 4,
                            title = "Stage 4: Morphological Dilated Mask",
                            subtitle = "形态学膨胀边缘带 ROI (3×3 结构元)",
                            desc = "Widens 1px skeleton into 3px edge corridor to boost steganographic capacity and form the active embedding ROI.",
                            imageBase64 = pipeline.Stage4DilatedBase64
                        }
                    }
                });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, errorMessage = ex.Message });
            }
        }

        /// <summary>Encrypts and embeds text/logo payload into lossless PNG/BMP or video with adaptive logo scaling.</summary>
        [HttpPost("embed")]
        [RequestSizeLimit(500_000_000)]
        public IActionResult Embed([FromForm] IFormFile file, [FromForm] string password, [FromForm] string message, [FromForm] string roiMode, [FromForm] int roiX, [FromForm] int roiY, [FromForm] int roiWidth, [FromForm] int roiHeight, [FromForm] string? outputFormat, [FromForm] IFormFile? logoFile, [FromForm] string? configJson = null)
        {
            if (file == null || file.Length == 0)
                return BadRequest(new { success = false, errorMessage = "No carrier file was uploaded." });

            if (string.IsNullOrEmpty(password))
                return BadRequest(new { success = false, errorMessage = "Password cannot be empty." });

            if (string.IsNullOrEmpty(message))
                return BadRequest(new { success = false, errorMessage = "Message cannot be empty." });

            try
            {
                CustomLsbConfig? customConfig = ParseKarlsConfig(configJson);

                using var ms = new MemoryStream();
                file.CopyTo(ms);
                byte[] fileBytes = ms.ToArray();

                PixelEngine engine = BmpHandler.LoadFromBytes(fileBytes);
                RoiMask roi = CreateRoiMask(engine, roiMode ?? "full", roiX, roiY, roiWidth, roiHeight);

                byte[]? logoBytes = null;
                if (logoFile != null && logoFile.Length > 0)
                {
                    RoiType rTypeLogo = RoiType.Full;
                    if (string.Equals(roiMode, "ai", StringComparison.OrdinalIgnoreCase)) rTypeLogo = RoiType.AiDetection;
                    else if (string.Equals(roiMode, "grayscale", StringComparison.OrdinalIgnoreCase) || string.Equals(roiMode, "canny", StringComparison.OrdinalIgnoreCase)) rTypeLogo = RoiType.GrayscaleEdge;
                    else if (string.Equals(roiMode, "manual", StringComparison.OrdinalIgnoreCase)) rTypeLogo = RoiType.ManualBox;

                    RoiBorderMarker.AnalyzeRoi(roi, out int rlx, out int rly, out int rlw, out int rlh, out _);
                    RoiMask coreMaskLogo = (rTypeLogo == RoiType.ManualBox || rTypeLogo == RoiType.Full)
                        ? RoiBorderMarker.GetCoreMask(engine.Width, engine.Height, rlx, rly, rlw, rlh)
                        : RoiBorderMarker.SeparateBorderAndCore(roi).coreMask;

                    byte[] pwdKey = Cryptography.KeyDerivation.DeriveKey(password, Encoding.UTF8.GetBytes("KARLS_EMBEDDING_KEY_SALT"));
                    int availableCap = CapacityCalculator.CalculateCapacityBytes(engine, coreMaskLogo, pwdKey, customConfig);
                    int msgBytesLen = Encoding.UTF8.GetByteCount(message);
                    int overhead = FypKarls.Steganography.PayloadBuilder.FixedOverhead + 8; // 94 B: Magic(5)+Ver(1)+Salt(16)+Nonce(12)+Tag(16)+OuterLen(4)+InnerLens(8)+HMAC(32)
                    int maxLogoBudget = Math.Max(200, availableCap - msgBytesLen - overhead);

                    using var msLogo = new MemoryStream();
                    logoFile.CopyTo(msLogo);
                    byte[] rawLogoBytes = msLogo.ToArray();

                    // 1. If raw logo bytes already fit within the capacity budget, use 100% original lossless file!
                    if (rawLogoBytes.Length <= maxLogoBudget)
                    {
                        logoBytes = rawLogoBytes;
                    }
                    else
                    {
                        // 2. If raw logo exceeds budget, downscale adaptively to the HIGHEST resolution that fits the budget
                        try
                        {
                            using var logoMat = Cv2.ImDecode(rawLogoBytes, ImreadModes.Unchanged);
                            if (logoMat != null && !logoMat.Empty())
                            {
                                int origMaxDim = Math.Max(logoMat.Width, logoMat.Height);
                                var candidateDims = new List<int>();
                                int[] standardDims = new int[] { 3840, 2560, 1920, 1440, 1280, 1024, 800, 640, 512, 400, 320, 256, 200, 160, 128, 96, 64, 48, 32 };
                                foreach (int d in standardDims)
                                {
                                    if (d < origMaxDim) candidateDims.Add(d);
                                }
                                candidateDims.Add(origMaxDim);
                                candidateDims.Sort((a, b) => b.CompareTo(a)); // Descending order: highest HD resolution first!

                                byte[] bestBytes = rawLogoBytes;

                                foreach (int targetDim in candidateDims)
                                {
                                    double scale = Math.Min((double)targetDim / logoMat.Width, (double)targetDim / logoMat.Height);
                                    int newW = Math.Max(1, (int)Math.Round(logoMat.Width * scale));
                                    int newH = Math.Max(1, (int)Math.Round(logoMat.Height * scale));

                                    using var resizedMat = new Mat();
                                    Cv2.Resize(logoMat, resizedMat, new OpenCvSharp.Size(newW, newH), 0, 0, InterpolationFlags.Area);

                                    // PNG encoding with fast compression level 6
                                    ImageEncodingParam[] prms = new ImageEncodingParam[]
                                    {
                                        new ImageEncodingParam(ImwriteFlags.PngCompression, 6)
                                    };
                                    Cv2.ImEncode(".png", resizedMat, out byte[] candidate, prms);

                                    bestBytes = candidate;
                                    if (candidate.Length <= maxLogoBudget)
                                    {
                                        break; // Found the highest resolution that fits into available capacity!
                                    }
                                }

                                logoBytes = bestBytes;
                            }
                            else
                            {
                                logoBytes = rawLogoBytes;
                            }
                        }
                        catch
                        {
                            logoBytes = rawLogoBytes;
                        }
                    }
                }

                string ext = Path.GetExtension(file.FileName).ToLowerInvariant();
                bool isVideo = ext == ".mp4" || ext == ".avi";

                if (isVideo)
                {
                    string tempIn = Path.Combine(Path.GetTempPath(), $"karls_in_{Guid.NewGuid()}{ext}");
                    string tempOut = Path.Combine(Path.GetTempPath(), $"karls_out_{Guid.NewGuid()}{ext}");

                    try
                    {
                        using (var fs = new FileStream(tempIn, FileMode.Create))
                        {
                            file.CopyTo(fs);
                        }

                        // Open video first frame to compute ROI if needed
                        using var cap = new VideoCapture(tempIn);
                        using var firstFrame = new Mat();
                        if (!cap.Read(firstFrame) || firstFrame.Empty())
                        {
                            return BadRequest(new { success = false, errorMessage = "Could not read video frames." });
                        }

                        PixelEngine frameEngine = BmpHandler.MatToPixelEngine(firstFrame);
                        RoiMask videoRoi = CreateRoiMask(frameEngine, roiMode ?? "full", roiX, roiY, roiWidth, roiHeight);

                        var processor = new VideoProcessor();
                        processor.ProcessVideo(tempIn, tempOut, password, message, videoRoi);

                        byte[] videoBytes = System.IO.File.ReadAllBytes(tempOut);
                        string outFileName = $"stego_{Path.GetFileNameWithoutExtension(file.FileName)}{ext}";
                        return File(videoBytes, "application/octet-stream", outFileName);
                    }
                    finally
                    {
                        if (System.IO.File.Exists(tempIn)) try { System.IO.File.Delete(tempIn); } catch { }
                        if (System.IO.File.Exists(tempOut)) try { System.IO.File.Delete(tempOut); } catch { }
                    }
                }
                else
                {
                    RoiType rType = RoiType.Full;
                    if (string.Equals(roiMode, "ai", StringComparison.OrdinalIgnoreCase)) rType = RoiType.AiDetection;
                    else if (string.Equals(roiMode, "grayscale", StringComparison.OrdinalIgnoreCase) || string.Equals(roiMode, "canny", StringComparison.OrdinalIgnoreCase)) rType = RoiType.GrayscaleEdge;
                    else if (string.Equals(roiMode, "manual", StringComparison.OrdinalIgnoreCase)) rType = RoiType.ManualBox;

                    var result = EmbedWorkflow.Execute(engine, roi, password, message, logoBytes, rType, roiX, roiY, roiWidth, roiHeight, customConfig);
                    if (!result.Success)
                    {
                        return Ok(new { success = false, errorMessage = result.ErrorMessage });
                    }

                    string format = (outputFormat ?? "png").ToLowerInvariant();
                    byte[] outBytes;
                    string mimeType;
                    string outFileName;

                    if (format == "bmp")
                    {
                        outBytes = BmpHandler.ToBmpBytes(engine);
                        mimeType = "image/bmp";
                        outFileName = $"stego_{Path.GetFileNameWithoutExtension(file.FileName)}.bmp";
                    }
                    else
                    {
                        outBytes = BmpHandler.ToPngBytes(engine);
                        mimeType = "image/png";
                        outFileName = $"stego_{Path.GetFileNameWithoutExtension(file.FileName)}.png";
                    }

                    string previewBase64 = "data:" + mimeType + ";base64," + Convert.ToBase64String(outBytes);

                    return Ok(new
                    {
                        success = true,
                        payloadSize = result.PayloadSize,
                        availableCapacity = result.AvailableCapacity,
                        roiCoverage = Math.Round(result.RoiCoverage, 2),
                        fileName = outFileName,
                        previewBase64 = previewBase64,
                        hasLogo = logoBytes != null && logoBytes.Length > 0
                    });
                }
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, errorMessage = ex.Message });
            }
        }

        /// <summary>Extracts and authenticates hidden secrets from an image or video (auto-detecting ROI and matrix).</summary>
        [HttpPost("extract")]
        [RequestSizeLimit(500_000_000)]
        public IActionResult Extract([FromForm] IFormFile file, [FromForm] string password, [FromForm] string roiMode, [FromForm] int roiX, [FromForm] int roiY, [FromForm] int roiWidth, [FromForm] int roiHeight, [FromForm] string? configJson = null)
        {
            if (file == null || file.Length == 0)
                return BadRequest(new { success = false, errorMessage = "Please upload a stego image or video." });

            if (string.IsNullOrEmpty(password))
                return BadRequest(new { success = false, errorMessage = "Password is required." });

            try
            {
                bool autoDetectMatrix = string.IsNullOrWhiteSpace(configJson) ||
                    string.Equals(configJson.Trim(), "auto", StringComparison.OrdinalIgnoreCase);
                CustomLsbConfig? customConfig = autoDetectMatrix ? null : ParseKarlsConfig(configJson);
                if (customConfig == null) autoDetectMatrix = true;

                string ext = Path.GetExtension(file.FileName).ToLowerInvariant();
                bool isVideo = ext == ".mp4" || ext == ".avi" || ext == ".mov" || ext == ".mkv";

                ExtractWorkflow.ExtractResult extractResult;
                if (isVideo)
                {
                    string tempIn = Path.Combine(Path.GetTempPath(), $"karls_ext_{Guid.NewGuid()}{ext}");
                    try
                    {
                        using (var fs = new FileStream(tempIn, FileMode.Create))
                        {
                            file.CopyTo(fs);
                        }

                        using var cap = new VideoCapture(tempIn);
                        using var frame = new Mat();
                        int frameIdx = 0;
                        extractResult = new ExtractWorkflow.ExtractResult { Success = false, ErrorMessage = "Could not extract secret from video." };

                        while (cap.Read(frame) && !frame.Empty() && frameIdx < 300)
                        {
                            if (frameIdx % 30 == 0 || frameIdx < 5)
                            {
                                PixelEngine pe = BmpHandler.MatToPixelEngine(frame);
                                RoiMask roi = CreateRoiMask(pe, roiMode ?? "full", roiX, roiY, roiWidth, roiHeight);
                                var candResult = ExtractWorkflow.Execute(pe, roi, password, 0, customConfig, autoDetectMatrix);
                                if (candResult.Success)
                                {
                                    extractResult = candResult;
                                    break;
                                }
                            }
                            frameIdx++;
                        }
                    }
                    finally
                    {
                        if (System.IO.File.Exists(tempIn)) try { System.IO.File.Delete(tempIn); } catch { }
                    }
                }
                else
                {
                    using var ms = new MemoryStream();
                    file.CopyTo(ms);
                    byte[] bytes = ms.ToArray();
                    PixelEngine engine = BmpHandler.LoadFromBytes(bytes);
                    RoiMask? roi = null;
                    if (string.Equals(roiMode, "ai", StringComparison.OrdinalIgnoreCase))
                    {
                        roi = CreateRoiMask(engine, "ai", 0, 0, 0, 0);
                    }
                    else if (string.Equals(roiMode, "manual", StringComparison.OrdinalIgnoreCase) && roiWidth > 0 && roiHeight > 0)
                    {
                        roi = CreateRoiMask(engine, "manual", roiX, roiY, roiWidth, roiHeight);
                    }
                    else if (string.Equals(roiMode, "full", StringComparison.OrdinalIgnoreCase))
                    {
                        roi = CreateRoiMask(engine, "full", 0, 0, 0, 0);
                    }

                    extractResult = ExtractWorkflow.Execute(engine, roi, password, 0, customConfig, autoDetectMatrix);
                }

                if (!extractResult.Success)
                {
                    return Ok(new { success = false, errorMessage = extractResult.ErrorMessage });
                }

                string? logoBase64 = null;
                if (extractResult.LogoBytes != null && extractResult.LogoBytes.Length > 0)
                {
                    // Detect if PNG or BMP or default to PNG
                    string mime = "image/png";
                    if (extractResult.LogoBytes.Length > 2 && extractResult.LogoBytes[0] == 0x42 && extractResult.LogoBytes[1] == 0x4D)
                        mime = "image/bmp";
                    else if (extractResult.LogoBytes.Length > 2 && extractResult.LogoBytes[0] == 0xFF && extractResult.LogoBytes[1] == 0xD8)
                        mime = "image/jpeg";

                    logoBase64 = $"data:{mime};base64," + Convert.ToBase64String(extractResult.LogoBytes);
                }

                return Ok(new
                {
                    success = true,
                    message = extractResult.Message,
                    logoBase64 = logoBase64,
                    logoImageBase64 = logoBase64,
                    hasLogo = !string.IsNullOrEmpty(logoBase64),
                    integrityVerified = extractResult.IntegrityVerified,
                    detectedMatrix = RoiBorderMarker.FormatConfigSummary(extractResult.DetectedConfig),
                    detectedRoi = extractResult.DetectedRoi != null ? new
                    {
                        type = extractResult.DetectedRoi.Type.ToString(),
                        x = extractResult.DetectedRoi.X,
                        y = extractResult.DetectedRoi.Y,
                        width = extractResult.DetectedRoi.Width,
                        height = extractResult.DetectedRoi.Height
                    } : null
                });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, errorMessage = ex.Message });
            }
        }

        /// <summary>Computes PSNR, MSE, per-channel bit deltas, and 40x+50 heatmaps between cover and stego images.</summary>
        [HttpPost("compare")]
        [RequestSizeLimit(100_000_000)]
        public IActionResult Compare([FromForm] IFormFile originalFile, [FromForm] IFormFile stegoFile, [FromForm] string? roiMode = null)
        {
            if (originalFile == null || stegoFile == null)
                return BadRequest(new { success = false, errorMessage = "Both original and stego files are required." });

            try
            {
                using var msOrig = new MemoryStream();
                originalFile.CopyTo(msOrig);
                PixelEngine origEngine = BmpHandler.LoadFromBytes(msOrig.ToArray());

                using var msStego = new MemoryStream();
                stegoFile.CopyTo(msStego);
                PixelEngine stegoEngine = BmpHandler.LoadFromBytes(msStego.ToArray());

                if (origEngine.Width != stegoEngine.Width || origEngine.Height != stegoEngine.Height)
                {
                    return Ok(new CompareResponseDto
                    {
                        Success = false,
                        ErrorMessage = $"Image dimensions do not match: Original is {origEngine.Width}x{origEngine.Height}, Stego is {stegoEngine.Width}x{stegoEngine.Height}."
                    });
                }

                int width = origEngine.Width;
                int height = origEngine.Height;
                int totalPixels = width * height;
                int modifiedPixels = 0;
                double sumSquaredError = 0;

                int minX = int.MaxValue, minY = int.MaxValue;
                int maxX = -1, maxY = -1;
                var diffEngine = new PixelEngine(width, height);
                var channelDiffEngine = new PixelEngine(width, height);
                bool[,] isModified = new bool[width, height];

                int modR = 0, modG = 0, modB = 0;
                int maxDr = 0, maxDg = 0, maxDb = 0;

                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        Pixel32 orig = origEngine.GetPixel(x, y);
                        Pixel32 stego = stegoEngine.GetPixel(x, y);

                        int dr = stego.R - orig.R;
                        int dg = stego.G - orig.G;
                        int db = stego.B - orig.B;

                        sumSquaredError += (dr * dr + dg * dg + db * db) / 3.0;

                        if (!orig.Equals(stego))
                        {
                            isModified[x, y] = true;
                            modifiedPixels++;
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;

                            int absDr = Math.Abs(dr);
                            int absDg = Math.Abs(dg);
                            int absDb = Math.Abs(db);
                            if (absDr > 0) { modR++; if (absDr > maxDr) maxDr = absDr; }
                            if (absDg > 0) { modG++; if (absDg > maxDg) maxDg = absDg; }
                            if (absDb > 0) { modB++; if (absDb > maxDb) maxDb = absDb; }

                            // 35x amplified color-coded channel visualization
                            int ampR = (absDr > 0) ? Math.Min(255, absDr * 40 + 50) : 0;
                            int ampG = (absDg > 0) ? Math.Min(255, absDg * 40 + 50) : 0;
                            int ampB = (absDb > 0) ? Math.Min(255, absDb * 40 + 50) : 0;
                            if (ampR == 0 && ampG == 0 && ampB > 0)
                            {
                                ampG = (byte)(ampB * 0.85); // glowing cyan-blue
                            }
                            channelDiffEngine.SetPixel(x, y, new Pixel32((byte)ampR, (byte)ampG, (byte)ampB, 255));
                        }
                        else
                        {
                            byte gray = (byte)((0.299 * orig.R + 0.587 * orig.G + 0.114 * orig.B) * 0.35);
                            channelDiffEngine.SetPixel(x, y, new Pixel32(gray, gray, gray, 255));
                        }
                    }
                }

                int borderPixels = 0;
                int corePixels = 0;
                string detectedMode = roiMode ?? "auto";

                // Render dimmed grayscale for background context
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        Pixel32 orig = origEngine.GetPixel(x, y);
                        byte gray = (byte)((0.299 * orig.R + 0.587 * orig.G + 0.114 * orig.B) * 0.35);
                        diffEngine.SetPixel(x, y, new Pixel32(gray, gray, gray, 255));
                    }
                }

                if (modifiedPixels > 0 && minX <= maxX && minY <= maxY)
                {
                    var cyanBorder = new Pixel32(0, 255, 230, 255);
                    var redPayload = new Pixel32(255, 45, 85, 255);

                    // 1. Analyze physical bounding box and carrier span
                    int boxW = maxX - minX + 1;
                    int boxH = maxY - minY + 1;
                    double boxAreaRatio = (double)(boxW * boxH) / totalPixels;
                    bool isFullSpan = (minX <= 10 && minY <= 10 && maxX >= width - 11 && maxY >= height - 11 && boxAreaRatio >= 0.88);

                    // 2. Compute rectangular perimeter ratio to verify if Manual Box border beacon exists
                    int perimeterExpected = 2 * (boxW + boxH) - 4;
                    int perimeterModified = 0;
                    if (perimeterExpected > 0)
                    {
                        for (int x = minX; x <= maxX; x++)
                        {
                            if (isModified[x, minY]) perimeterModified++;
                            if (isModified[x, maxY]) perimeterModified++;
                        }
                        for (int y = minY + 1; y < maxY; y++)
                        {
                            if (isModified[minX, y]) perimeterModified++;
                            if (isModified[maxX, y]) perimeterModified++;
                        }
                    }
                    double perimeterRatio = perimeterExpected > 0 ? (double)perimeterModified / perimeterExpected : 0;

                    // 3. Probe AI Silhouette via YOLO
                    RoiMask? aiSilhouette = null;
                    int insideAiCount = 0;
                    try
                    {
                        string modelPath = GetYoloModelPath();
                        var generator = YoloRoiGenerator.GetShared(modelPath);
                        aiSilhouette = generator.GenerateMask(stegoEngine);
                        if (aiSilhouette != null && aiSilhouette.IsOrganicSilhouette && aiSilhouette.EligiblePixelCount > 50)
                        {
                            for (int y = minY; y <= maxY; y++)
                            {
                                for (int x = minX; x <= maxX; x++)
                                {
                                    if (isModified[x, y] && aiSilhouette[x, y]) insideAiCount++;
                                }
                            }
                        }
                    }
                    catch { }
                    double aiMatchRatio = modifiedPixels > 0 ? (double)insideAiCount / modifiedPixels : 0;
                    double outsideAiRatio = modifiedPixels > 0 ? (double)(modifiedPixels - insideAiCount) / modifiedPixels : 0;

                    // 4. Probe Grayscale Canny edge mask
                    RoiMask? cannyMask = null;
                    int insideCannyCount = 0;
                    try
                    {
                        cannyMask = GrayscaleCannyRoiGenerator.GenerateMask(stegoEngine);
                        if (cannyMask != null && cannyMask.EligiblePixelCount > 50)
                        {
                            for (int y = minY; y <= maxY; y++)
                            {
                                for (int x = minX; x <= maxX; x++)
                                {
                                    if (isModified[x, y] && cannyMask[x, y]) insideCannyCount++;
                                }
                            }
                        }
                    }
                    catch { }
                    double cannyMatchRatio = modifiedPixels > 0 ? (double)insideCannyCount / modifiedPixels : 0;

                    // 5. Scientific Ground-Truth Mode Determination:
                    // A mode is ONLY valid if physical modifications strictly adhere to its spatial boundaries!
                    if (isFullSpan && (outsideAiRatio > 0.15 || aiSilhouette == null) && perimeterRatio < 0.35)
                    {
                        // Carrier modifications cover entire image (leakage into background > 15%).
                        // Incontrovertible ground truth: This is a FULL IMAGE steganography!
                        detectedMode = "full";
                    }
                    else if (aiMatchRatio >= 0.82 && outsideAiRatio <= 0.10)
                    {
                        // Over 82% of modifications strictly inside AI contour with near-zero background leakage.
                        detectedMode = "ai";
                    }
                    else if (!isFullSpan && perimeterRatio >= 0.15 && (double)modifiedPixels / (boxW * boxH) >= 0.65)
                    {
                        detectedMode = "manual";
                    }
                    else if (cannyMatchRatio >= 0.65 && outsideAiRatio > 0.20)
                    {
                        detectedMode = "grayscale";
                    }
                    else
                    {
                        detectedMode = isFullSpan ? "full" : "manual";
                    }

                    // 6. Enforce physical truth against manual UI override:
                    // If user manually chose 'ai', but physical modifications span the whole background (Full Image),
                    // NEVER synthesize a fake human contour over a full-image stego!
                    if (!string.IsNullOrEmpty(roiMode) && !string.Equals(roiMode, "auto", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.Equals(roiMode, "ai", StringComparison.OrdinalIgnoreCase))
                        {
                            // Only allow AI contour if physical evidence supports it (>= 75% inside AI)
                            if (aiMatchRatio >= 0.75 && outsideAiRatio <= 0.15)
                            {
                                detectedMode = "ai";
                            }
                            else
                            {
                                // Refuse fake AI contour on full-image stego!
                                detectedMode = isFullSpan ? "full" : "manual";
                            }
                        }
                        else if (string.Equals(roiMode, "manual", StringComparison.OrdinalIgnoreCase))
                        {
                            if (perimeterRatio >= 0.10 || !isFullSpan)
                            {
                                detectedMode = "manual";
                            }
                            else
                            {
                                detectedMode = "full";
                            }
                        }
                        else if (string.Equals(roiMode, "grayscale", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(roiMode, "canny", StringComparison.OrdinalIgnoreCase))
                        {
                            if (cannyMatchRatio >= 0.55)
                            {
                                detectedMode = "grayscale";
                            }
                            else
                            {
                                detectedMode = isFullSpan ? "full" : "manual";
                            }
                        }
                        else if (string.Equals(roiMode, "full", StringComparison.OrdinalIgnoreCase))
                        {
                            detectedMode = "full";
                        }
                    }

                    // 7. Determine the reference ROI mask for the active mode
                    RoiMask? targetRoi = null;

                    if (detectedMode == "manual")
                    {
                        targetRoi = new RoiMask(width, height);
                        targetRoi.SetRectangle(minX, minY, boxW, boxH, true);
                    }
                    else if (detectedMode == "ai" && aiSilhouette != null)
                    {
                        targetRoi = aiSilhouette;
                    }
                    else if (detectedMode == "grayscale" && cannyMask != null)
                    {
                        targetRoi = cannyMask;
                    }
                    else // full frame
                    {
                        targetRoi = new RoiMask(width, height);
                        targetRoi.SetRectangle(0, 0, width, height, true);
                    }

                    // Mathematically partition targetRoi into strictly disjoint Border and Core sets
                    bool[,] isBorderMap = new bool[width, height];
                    if (targetRoi != null)
                    {
                        var (coreMask, borderPixelsList) = RoiBorderMarker.SeparateBorderAndCore(targetRoi);
                        foreach (var (bx, by) in borderPixelsList)
                        {
                            isBorderMap[bx, by] = true;
                        }
                    }
                    else if (perimeterRatio >= 0.15)
                    {
                        for (int x = minX; x <= maxX; x++) { isBorderMap[x, minY] = true; isBorderMap[x, maxY] = true; }
                        for (int y = minY; y <= maxY; y++) { isBorderMap[minX, y] = true; isBorderMap[maxX, y] = true; }
                    }

                    // STRICT LAW:
                    // 1. Untouched pixels (isModified == false) REMAIN DIMMED GRAYSCALE!
                    // 2. Modified pixels on the 1-pixel outer boundary (isBorderMap == true) -> Electric Cyan (Border Marker)
                    // 3. Modified pixels inside the core (isBorderMap == false) -> Neon Red (KARLS Core Payload)
                    // ZERO OVERLAP! Content can NEVER turn cyan, and edge can NEVER turn red!
                    for (int y = 0; y < height; y++)
                    {
                        for (int x = 0; x < width; x++)
                        {
                            if (!isModified[x, y]) continue; // strictly untouched carrier = grayscale!

                            if (isBorderMap[x, y])
                            {
                                borderPixels++;
                                diffEngine.SetPixel(x, y, cyanBorder);
                            }
                            else
                            {
                                corePixels++;
                                diffEngine.SetPixel(x, y, redPayload);
                            }
                        }
                    }
                }

                double mse = sumSquaredError / totalPixels;
                double psnr = mse > 0 ? (10 * Math.Log10((255.0 * 255.0) / mse)) : 999.0;
                double modifiedPercent = (double)modifiedPixels / totalPixels * 100.0;

                byte[] channelDiffBytes = BmpHandler.ToPngBytes(channelDiffEngine);
                string channelDiffBase64 = "data:image/png;base64," + Convert.ToBase64String(channelDiffBytes);

                byte[] diffBytes = BmpHandler.ToPngBytes(diffEngine);
                string diffBase64 = "data:image/png;base64," + Convert.ToBase64String(diffBytes);

                // If user specifically requested custom-lsb / channel comparison, serve channel diff as primary
                bool isCustomLsbMode = string.Equals(roiMode, "custom-lsb", StringComparison.OrdinalIgnoreCase) || string.Equals(roiMode, "clsb", StringComparison.OrdinalIgnoreCase);
                string primaryDiff = isCustomLsbMode ? channelDiffBase64 : diffBase64;

                return Ok(new CompareResponseDto
                {
                    Success = true,
                    Psnr = Math.Round(psnr, 2),
                    Mse = Math.Round(mse, 4),
                    TotalPixels = totalPixels,
                    ModifiedPixels = modifiedPixels,
                    BorderPixels = borderPixels,
                    CorePixels = corePixels,
                    ModifiedPercent = Math.Round(modifiedPercent, 3),
                    DiffImageBase64 = primaryDiff,
                    DetectedRoiMode = isCustomLsbMode ? "custom-lsb" : detectedMode,
                    ModifiedR = modR,
                    ModifiedG = modG,
                    ModifiedB = modB,
                    MaxDeltaR = maxDr,
                    MaxDeltaG = maxDg,
                    MaxDeltaB = maxDb,
                    ChannelDiffBase64 = channelDiffBase64
                });
            }
            catch (Exception ex)
            {
                return Ok(new CompareResponseDto
                {
                    Success = false,
                    ErrorMessage = ex.Message
                });
            }
        }

        /// <summary>Deserializes unrestricted Custom LSB matrix JSON for the Custom LSB Lab.</summary>
        private static CustomLsbConfig ParseCustomLsbConfig(string? configJson)
        {
            if (string.IsNullOrWhiteSpace(configJson))
            {
                return new CustomLsbConfig();
            }
            try
            {
                var options = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                var cfg = System.Text.Json.JsonSerializer.Deserialize<CustomLsbConfig>(configJson, options);
                return cfg ?? new CustomLsbConfig();
            }
            catch
            {
                return new CustomLsbConfig();
            }
        }

        /// <summary>Direct bit-plane embedding endpoint for the interactive Custom LSB Lab.</summary>
        [HttpPost("custom-lsb/embed")]
        [RequestSizeLimit(100_000_000)]
        public IActionResult CustomLsbEmbed(
            [FromForm] IFormFile file,
            [FromForm] string? message,
            [FromForm] string? configJson,
            [FromForm] string? password = null,
            [FromForm] string? roiMode = "full",
            [FromForm] int roiX = 0,
            [FromForm] int roiY = 0,
            [FromForm] int roiWidth = 0,
            [FromForm] int roiHeight = 0,
            [FromForm] IFormFile? logoFile = null)
        {
            if (file == null || file.Length == 0)
                return BadRequest(new { success = false, errorMessage = "Carrier image file is required." });

            bool hasText = !string.IsNullOrWhiteSpace(message);
            bool hasLogo = logoFile != null && logoFile.Length > 0;
            if (!hasText && !hasLogo)
                return BadRequest(new { success = false, errorMessage = "Please provide secret message text or attach a secret logo image." });

            try
            {
                using var ms = new MemoryStream();
                file.CopyTo(ms);
                PixelEngine engine = BmpHandler.LoadFromBytes(ms.ToArray());
                CustomLsbConfig config = ParseCustomLsbConfig(configJson);

                RoiMask? roi = null;
                string mode = roiMode?.ToLowerInvariant() ?? "full";
                if (mode == "ai")
                {
                    roi = CreateRoiMask(engine, "ai", 0, 0, 0, 0);
                }
                else if (mode == "manual" && roiWidth > 0 && roiHeight > 0)
                {
                    roi = CreateRoiMask(engine, "manual", roiX, roiY, roiWidth, roiHeight);
                }
                else if (mode == "grayscale" || mode == "canny")
                {
                    roi = CreateRoiMask(engine, "grayscale", 0, 0, 0, 0);
                }
                else
                {
                    roi = CreateRoiMask(engine, "full", 0, 0, 0, 0);
                }

                byte[]? logoBytes = null;
                if (hasLogo)
                {
                    using var logoMs = new MemoryStream();
                    logoFile!.CopyTo(logoMs);
                    logoBytes = logoMs.ToArray();
                }

                var result = CustomLsbEngine.Embed(engine, message ?? string.Empty, config, password, roi, logoBytes);
                return Ok(result);
            }
            catch (Exception ex)
            {
                return Ok(new CustomLsbResult { Success = false, ErrorMessage = ex.Message });
            }
        }

        /// <summary>Direct bit-plane extraction endpoint for the interactive Custom LSB Lab.</summary>
        [HttpPost("custom-lsb/extract")]
        [RequestSizeLimit(100_000_000)]
        public IActionResult CustomLsbExtract(
            [FromForm] IFormFile file,
            [FromForm] string? configJson,
            [FromForm] string? password = null,
            [FromForm] string? roiMode = "full",
            [FromForm] int roiX = 0,
            [FromForm] int roiY = 0,
            [FromForm] int roiWidth = 0,
            [FromForm] int roiHeight = 0)
        {
            if (file == null || file.Length == 0)
                return BadRequest(new { success = false, errorMessage = "Stego image file is required." });

            try
            {
                using var ms = new MemoryStream();
                file.CopyTo(ms);
                PixelEngine engine = BmpHandler.LoadFromBytes(ms.ToArray());
                CustomLsbConfig config = ParseCustomLsbConfig(configJson);

                RoiMask? roi = null;
                string mode = roiMode?.ToLowerInvariant() ?? "full";
                if (mode == "ai")
                {
                    roi = CreateRoiMask(engine, "ai", 0, 0, 0, 0);
                }
                else if (mode == "manual" && roiWidth > 0 && roiHeight > 0)
                {
                    roi = CreateRoiMask(engine, "manual", roiX, roiY, roiWidth, roiHeight);
                }
                else if (mode == "grayscale" || mode == "canny")
                {
                    roi = CreateRoiMask(engine, "grayscale", 0, 0, 0, 0);
                }
                else
                {
                    roi = CreateRoiMask(engine, "full", 0, 0, 0, 0);
                }

                var result = CustomLsbEngine.Extract(engine, config, password, roi);
                return Ok(result);
            }
            catch (Exception ex)
            {
                return Ok(new CustomLsbExtractResult { Success = false, ErrorMessage = ex.Message });
            }
        }

        /// <summary>Calculates exact payload byte capacity for arbitrary Custom LSB channel/bit-plane sets.</summary>
        [HttpPost("custom-lsb/capacity")]
        [RequestSizeLimit(100_000_000)]
        public IActionResult CustomLsbCapacity(
            [FromForm] IFormFile file,
            [FromForm] string? configJson,
            [FromForm] string? roiMode = "full",
            [FromForm] int roiX = 0,
            [FromForm] int roiY = 0,
            [FromForm] int roiWidth = 0,
            [FromForm] int roiHeight = 0)
        {
            if (file == null || file.Length == 0)
                return BadRequest(new { success = false, errorMessage = "Image file is required." });

            try
            {
                using var ms = new MemoryStream();
                file.CopyTo(ms);
                PixelEngine engine = BmpHandler.LoadFromBytes(ms.ToArray());
                CustomLsbConfig config = ParseCustomLsbConfig(configJson);

                RoiMask? roi = null;
                string mode = roiMode?.ToLowerInvariant() ?? "full";
                if (mode == "ai")
                {
                    roi = CreateRoiMask(engine, "ai", 0, 0, 0, 0);
                }
                else if (mode == "manual" && roiWidth > 0 && roiHeight > 0)
                {
                    roi = CreateRoiMask(engine, "manual", roiX, roiY, roiWidth, roiHeight);
                }
                else if (mode == "grayscale" || mode == "canny")
                {
                    roi = CreateRoiMask(engine, "grayscale", 0, 0, 0, 0);
                }
                else
                {
                    roi = CreateRoiMask(engine, "full", 0, 0, 0, 0);
                }

                int capBytes = CustomLsbEngine.CalculateCapacityBytes(engine, config, roi);
                long activePixels = roi != null ? roi.ActivePixelCount : engine.TotalPixels;
                double roiPercent = (double)activePixels / engine.TotalPixels * 100.0;

                return Ok(new
                {
                    success = true,
                    width = engine.Width,
                    height = engine.Height,
                    totalPixels = engine.TotalPixels,
                    activePixels = activePixels,
                    roiPercent = Math.Round(roiPercent, 2),
                    capacityBytes = capBytes,
                    bitsPerPixel = config.SlotsPerPixel
                });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, errorMessage = ex.Message });
            }
        }

        /// <summary>Extracts 8 binary PNG slices (Bit 0 LSB .. Bit 7 MSB) for the requested RGB channel.</summary>
        [HttpPost("custom-lsb/bit-planes")]
        [RequestSizeLimit(100_000_000)]
        public IActionResult CustomLsbBitPlanes([FromForm] IFormFile file, [FromForm] string? channel = "R")
        {
            if (file == null || file.Length == 0)
                return BadRequest(new { success = false, errorMessage = "Image file is required." });

            try
            {
                using var ms = new MemoryStream();
                file.CopyTo(ms);
                PixelEngine engine = BmpHandler.LoadFromBytes(ms.ToArray());

                ChannelId ch = ChannelId.R;
                if (string.Equals(channel, "G", StringComparison.OrdinalIgnoreCase)) ch = ChannelId.G;
                else if (string.Equals(channel, "B", StringComparison.OrdinalIgnoreCase)) ch = ChannelId.B;

                string[] planes = CustomLsbEngine.ExtractBitPlanes(engine, ch);
                return Ok(new
                {
                    success = true,
                    channel = ch.ToString(),
                    planes = planes
                });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, errorMessage = ex.Message });
            }
        }
    }
}
