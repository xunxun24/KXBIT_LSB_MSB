using System;
using System.Text;
using FypKarls.Core;
using FypKarls.Roi;
using FypKarls.Steganography;

namespace FypKarls.Workflows
{
    /// <summary>
    /// Extraction Pipeline — Orchestrates the complete KARLS steganographic extraction workflow.
    /// 
    /// Execution Stages:
    ///   1. Ingest stego image → PixelEngine
    ///   2. Ingest matching ROI mask and passphrase
    ///   3. Extract header bytes → Parse ciphertext length
    ///   4. KarlsExtractor.Extract() → Extract authenticated payload bitstream
    ///   5. PayloadBuilder.ParseDual() → Authenticate HMAC and decrypt ciphertext
    ///   6. Return plaintext message and optional extracted watermark logo
    /// </summary>
    public static class ExtractWorkflow
    {
        /// <summary>
        /// Extraction execution outcome.
        /// </summary>
        public class ExtractResult
        {
            /// <summary>Whether extraction and decryption succeeded.</summary>
            public bool Success { get; set; }
            /// <summary>Recovered secret plaintext message.</summary>
            public string? Message { get; set; }
            /// <summary>Recovered watermark logo image bytes (if present).</summary>
            public byte[]? LogoBytes { get; set; }
            /// <summary>Error message if extraction failed.</summary>
            public string? ErrorMessage { get; set; }
            /// <summary>Whether cryptographic integrity verification passed.</summary>
            public bool IntegrityVerified { get; set; }
            /// <summary>Automatically detected ROI border metadata (if discovered).</summary>
            public RoiBorderInfo? DetectedRoi { get; set; }
        }

        /// <summary>
        /// Executes blind in-memory extraction on a PixelEngine without requiring prior ROI knowledge.
        /// Automatically detects the ROI from the embedded invisible border beacon!
        /// </summary>
        public static ExtractResult Execute(PixelEngine stegoImage, string password, int totalPayloadBytes = 0, CustomLsbConfig? customConfig = null)
        {
            return Execute(stegoImage, null, password, totalPayloadBytes, customConfig);
        }

        /// <summary>
        /// Executes the in-memory extraction pipeline on a PixelEngine.
        /// </summary>
        /// <param name="stegoImage">Stego image instance.</param>
        /// <param name="roi">Optional ROI mask. If null, automatically discovers ROI via border beacon.</param>
        /// <param name="password">User passphrase.</param>
        /// <param name="totalPayloadBytes">Optional explicit byte count, or 0 to dynamically parse.</param>
        /// <param name="customConfig">Optional custom bit-plane and channel matrix constraints.</param>
        /// <returns>ExtractResult instance.</returns>
        public static ExtractResult Execute(PixelEngine stegoImage, RoiMask? roi,
            string password, int totalPayloadBytes = 0, CustomLsbConfig? customConfig = null)
        {
            try
            {
                // Validate inputs
                if (stegoImage == null) return Fail("Stego image cannot be null");
                if (string.IsNullOrEmpty(password)) return Fail("Password cannot be null or empty");

                // Step 1: Derive dedicated selection key for KARLS spatial allocation
                byte[] embeddingKey = Cryptography.KeyDerivation.DeriveKey(
                    password,
                    Encoding.UTF8.GetBytes("KARLS_EMBEDDING_KEY_SALT"));

                // Step 0: Resolve ROI — Multi-Stage Discovery (Border Beacon -> AI Silhouette -> Full Frame)
                RoiMask? activeExtractionMask = null;
                RoiBorderInfo? detectedInfo = null;

                if (roi != null)
                {
                    RoiBorderMarker.AnalyzeRoi(roi, out int minX, out int minY, out int rw, out int rh, out RoiType detectedType);
                    if (detectedType == RoiType.ManualBox || detectedType == RoiType.Full)
                    {
                        if (RoiBorderMarker.TryDetectBorder(stegoImage, password, out var borderInfo, out _, out var coreRoi) && coreRoi != null
                            && borderInfo != null && Math.Abs(borderInfo.X - minX) <= 1 && Math.Abs(borderInfo.Y - minY) <= 1
                            && Math.Abs(borderInfo.Width - rw) <= 2 && Math.Abs(borderInfo.Height - rh) <= 2)
                        {
                            activeExtractionMask = coreRoi;
                            detectedInfo = borderInfo;
                        }
                        else
                        {
                            // Test if core mask matches KARLS magic
                            var directCore = RoiBorderMarker.GetCoreMask(stegoImage.Width, stegoImage.Height, minX, minY, rw, rh);
                            try
                            {
                                byte[] testCore = KarlsExtractor.Extract(stegoImage, directCore, embeddingKey, 5, customConfig);
                                if (testCore.Length == 5 && Encoding.ASCII.GetString(testCore) == "KARLS")
                                {
                                    activeExtractionMask = directCore;
                                    detectedInfo = new RoiBorderInfo { Type = detectedType, X = minX, Y = minY, Width = rw, Height = rh };
                                }
                            }
                            catch { }

                            if (activeExtractionMask == null)
                            {
                                activeExtractionMask = roi;
                                detectedInfo = new RoiBorderInfo { Type = detectedType, X = minX, Y = minY, Width = rw, Height = rh };
                            }
                        }
                    }
                    else
                    {
                        // AI Detection / Grayscale Edge: test coreRoi first (border marked), fallback to full roi
                        var (coreRoi, _) = RoiBorderMarker.SeparateBorderAndCore(roi);
                        try
                        {
                            byte[] testCore = KarlsExtractor.Extract(stegoImage, coreRoi, embeddingKey, 5, customConfig);
                            if (testCore.Length == 5 && Encoding.ASCII.GetString(testCore) == "KARLS")
                            {
                                activeExtractionMask = coreRoi;
                                detectedInfo = new RoiBorderInfo { Type = detectedType, X = minX, Y = minY, Width = rw, Height = rh };
                            }
                        }
                        catch { }

                        if (activeExtractionMask == null)
                        {
                            activeExtractionMask = roi;
                            detectedInfo = new RoiBorderInfo { Type = detectedType, X = minX, Y = minY, Width = rw, Height = rh };
                        }
                    }
                }
                else
                {
                    // Auto-Detect:
                    // Stage 1: Probe Manual Box / Full Frame perimeter beacon
                    if (RoiBorderMarker.TryDetectBorder(stegoImage, password, out var borderInfo, out _, out var coreRoi) && coreRoi != null)
                    {
                        activeExtractionMask = coreRoi;
                        detectedInfo = borderInfo;
                    }
                    else
                    {
                        // Stage 2: Probe AI Silhouette via YOLOv8 (using 0xF8 bitmask invariance)
                        try
                        {
                            string modelPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Models", "yolov8n-seg.onnx");
                            if (!System.IO.File.Exists(modelPath))
                            {
                                modelPath = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "Models", "yolov8n-seg.onnx");
                            }

                            if (System.IO.File.Exists(modelPath))
                            {
                                var generator = YoloRoiGenerator.GetShared(modelPath);
                                var aiMask = generator.GenerateMask(stegoImage);
                                if (aiMask.EligiblePixelCount > 50)
                                {
                                    // 1. Probe AI Core (Border marked)
                                    var (aiCore, _) = RoiBorderMarker.SeparateBorderAndCore(aiMask);
                                    byte[] testMagic = KarlsExtractor.Extract(stegoImage, aiCore, embeddingKey, 5, customConfig);
                                    if (testMagic.Length == 5 && Encoding.ASCII.GetString(testMagic) == "KARLS")
                                    {
                                        activeExtractionMask = aiCore;
                                        RoiBorderMarker.AnalyzeRoi(aiMask, out int ax, out int ay, out int aw, out int ah, out _);
                                        detectedInfo = new RoiBorderInfo { Type = RoiType.AiDetection, X = ax, Y = ay, Width = aw, Height = ah };
                                    }
                                    else
                                    {
                                        // 2. Probe Direct AI Mask (if legacy stego without border marker)
                                        testMagic = KarlsExtractor.Extract(stegoImage, aiMask, embeddingKey, 5, customConfig);
                                        if (testMagic.Length == 5 && Encoding.ASCII.GetString(testMagic) == "KARLS")
                                        {
                                            activeExtractionMask = aiMask;
                                            RoiBorderMarker.AnalyzeRoi(aiMask, out int ax, out int ay, out int aw, out int ah, out _);
                                            detectedInfo = new RoiBorderInfo { Type = RoiType.AiDetection, X = ax, Y = ay, Width = aw, Height = ah };
                                        }
                                    }
                                }
                            }
                        }
                        catch { }

                        // Stage 3: Probe Classical Grayscale Canny Edge Mask (using 0xF8 bitmask invariance)
                        if (activeExtractionMask == null)
                        {
                            try
                            {
                                var cannyMask = GrayscaleCannyRoiGenerator.GenerateMask(stegoImage);
                                if (cannyMask.EligiblePixelCount > 50)
                                {
                                    // 1. Probe Canny Core (Border marked)
                                    var (cannyCore, _) = RoiBorderMarker.SeparateBorderAndCore(cannyMask);
                                    byte[] testMagic = KarlsExtractor.Extract(stegoImage, cannyCore, embeddingKey, 5, customConfig);
                                    if (testMagic.Length == 5 && Encoding.ASCII.GetString(testMagic) == "KARLS")
                                    {
                                        activeExtractionMask = cannyCore;
                                        RoiBorderMarker.AnalyzeRoi(cannyMask, out int cx, out int cy, out int cw, out int ch, out _);
                                        detectedInfo = new RoiBorderInfo { Type = RoiType.GrayscaleEdge, X = cx, Y = cy, Width = cw, Height = ch };
                                    }
                                    else
                                    {
                                        // 2. Probe Direct Canny Mask
                                        testMagic = KarlsExtractor.Extract(stegoImage, cannyMask, embeddingKey, 5, customConfig);
                                        if (testMagic.Length == 5 && Encoding.ASCII.GetString(testMagic) == "KARLS")
                                        {
                                            activeExtractionMask = cannyMask;
                                            RoiBorderMarker.AnalyzeRoi(cannyMask, out int cx, out int cy, out int cw, out int ch, out _);
                                            detectedInfo = new RoiBorderInfo { Type = RoiType.GrayscaleEdge, X = cx, Y = cy, Width = cw, Height = ch };
                                        }
                                    }
                                }
                            }
                            catch { }
                        }

                        // Stage 4: Probe Full Frame direct
                        if (activeExtractionMask == null)
                        {
                            var fullMask = new RoiMask(stegoImage.Width, stegoImage.Height);
                            fullMask.SetAll(true);
                            try
                            {
                                byte[] testMagic = KarlsExtractor.Extract(stegoImage, fullMask, embeddingKey, 5, customConfig);
                                if (testMagic.Length == 5 && Encoding.ASCII.GetString(testMagic) == "KARLS")
                                {
                                    activeExtractionMask = fullMask;
                                    detectedInfo = new RoiBorderInfo { Type = RoiType.Full, X = 0, Y = 0, Width = stegoImage.Width, Height = stegoImage.Height };
                                }
                            }
                            catch { }
                        }
                    }
                }

                if (activeExtractionMask == null)
                {
                    return Fail("Failed to auto-detect embedded ROI (no border beacon, AI silhouette, or valid magic signature found). Please verify your password and matrix configuration.");
                }

                // Step 2: Extract structured header (54 bytes) to parse CiphertextLength
                int headerOnlyBytes = 54; // Magic(5) + Version(1) + Salt(16) + Nonce(12) + Tag(16) + Length(4)
                byte[] headerBytes = KarlsExtractor.Extract(
                    stegoImage, activeExtractionMask, embeddingKey, headerOnlyBytes, customConfig);

                // Verify magic signature before parsing length
                using var msHeader = new System.IO.MemoryStream(headerBytes);
                using var readerHeader = new System.IO.BinaryReader(msHeader);
                
                byte[] magic = readerHeader.ReadBytes(5);
                byte[] expectedMagic = Encoding.ASCII.GetBytes("KARLS");
                for (int i = 0; i < 5; i++)
                {
                    if (magic[i] != expectedMagic[i])
                    {
                        throw new System.IO.InvalidDataException("Magic signature mismatch. Incorrect password, mismatched ROI, or carrier contains no payload.");
                    }
                }

                msHeader.Position = 50; // Skip to Length field
                uint ciphertextLength = readerHeader.ReadUInt32();

                if (ciphertextLength == 0 || ciphertextLength > 50_000_000)
                {
                    throw new System.IO.InvalidDataException(
                        $"Invalid payload length ({ciphertextLength} bytes). Please verify: 1) ROI matches embedding; 2) Password and Matrix match; 3) Lossless PNG/BMP format was preserved.");
                }

                int calculatedPayloadBytes = headerOnlyBytes + (int)ciphertextLength + 32; // + HMAC(32)
                int bytesToExtract = totalPayloadBytes > 0 ? totalPayloadBytes : calculatedPayloadBytes;

                if (bytesToExtract <= 0)
                {
                    throw new System.IO.InvalidDataException("Invalid calculated payload length. Please verify password and ROI configuration.");
                }

                // Step 3: Extract full structured payload
                byte[] structuredPayload = KarlsExtractor.Extract(
                    stegoImage, activeExtractionMask, embeddingKey, bytesToExtract, customConfig);

                // Step 4: Authenticate and decrypt
                var (plaintext, logoBytes) = PayloadBuilder.ParseDual(password, structuredPayload);

                // Step 5: Convert message bytes to UTF-8 string
                string message = Encoding.UTF8.GetString(plaintext);

                return new ExtractResult
                {
                    Success = true,
                    Message = message,
                    LogoBytes = logoBytes,
                    IntegrityVerified = true,
                    DetectedRoi = detectedInfo
                };
            }
            catch (System.IO.InvalidDataException ex)
            {
                return new ExtractResult
                {
                    Success = false,
                    ErrorMessage = $"Integrity verification failed: {ex.Message}",
                    IntegrityVerified = false
                };
            }
            catch (System.Security.Cryptography.CryptographicException ex)
            {
                return new ExtractResult
                {
                    Success = false,
                    ErrorMessage = $"Decryption failed: {ex.Message}",
                    IntegrityVerified = false
                };
            }
            catch (Exception ex)
            {
                return Fail(ex.Message);
            }
        }

        /// <summary>
        /// Executes the file-level extraction pipeline.
        /// </summary>
        public static ExtractResult ExecuteFromFile(string stegoImagePath,
            RoiMask roi, string password)
        {
            try
            {
                PixelEngine stegoImage = BmpHandler.LoadFromFile(stegoImagePath);
                return Execute(stegoImage, roi, password);
            }
            catch (Exception ex)
            {
                return Fail(ex.Message);
            }
        }

        private static ExtractResult Fail(string message) =>
            new ExtractResult { Success = false, ErrorMessage = message };
    }
}
