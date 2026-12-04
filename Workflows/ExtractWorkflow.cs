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
            /// <summary>Automatically detected or applied KARLS RGB bit-plane matrix.</summary>
            public CustomLsbConfig? DetectedConfig { get; set; }
        }

        private static readonly CustomLsbConfig?[] LegacyAutoConfigs =
        {
            null,
            new CustomLsbConfig { EnableR = true, EnableG = true, EnableB = true, BitsR = new() { 0 }, BitsG = new() { 0 }, BitsB = new() { 0 } },
            new CustomLsbConfig { EnableR = true, EnableG = false, EnableB = true, BitsR = new() { 0, 1, 2 }, BitsG = new(), BitsB = new() { 0, 1, 2 } },
            new CustomLsbConfig { EnableR = false, EnableG = false, EnableB = true, BitsR = new(), BitsG = new(), BitsB = new() { 0, 1, 2 } },
            new CustomLsbConfig { EnableR = true, EnableG = true, EnableB = true, BitsR = new() { 0, 1 }, BitsG = new() { 0, 1 }, BitsB = new() { 0, 1 } }
        };

        private static bool TryMatchMagic(PixelEngine image, RoiMask mask, byte[] embeddingKey, string password, CustomLsbConfig? explicitCfg, bool autoDetectMatrix, out CustomLsbConfig? matchedCfg)
        {
            if (explicitCfg != null || !autoDetectMatrix)
            {
                matchedCfg = explicitCfg;
                try
                {
                    byte[] testMagic = KarlsExtractor.Extract(image, mask, embeddingKey, 5, explicitCfg);
                    return testMagic.Length == 5 && Encoding.ASCII.GetString(testMagic) == "KARLS";
                }
                catch { return false; }
            }

            foreach (var cand in LegacyAutoConfigs)
            {
                try
                {
                    byte[] testMagic = KarlsExtractor.Extract(image, mask, embeddingKey, 5, cand);
                    if (testMagic.Length == 5 && Encoding.ASCII.GetString(testMagic) == "KARLS")
                    {
                        matchedCfg = cand;
                        return true;
                    }
                }
                catch { }
            }
            matchedCfg = null;
            return false;
        }

        /// <summary>
        /// Executes blind in-memory extraction on a PixelEngine without requiring prior ROI knowledge.
        /// Automatically detects the ROI and RGB bit-plane matrix from the embedded invisible border beacon!
        /// </summary>
        public static ExtractResult Execute(PixelEngine stegoImage, string password, int totalPayloadBytes = 0, CustomLsbConfig? customConfig = null, bool autoDetectMatrix = false)
        {
            return Execute(stegoImage, null, password, totalPayloadBytes, customConfig, autoDetectMatrix);
        }

        /// <summary>
        /// Executes the in-memory extraction pipeline on a PixelEngine.
        /// </summary>
        /// <param name="stegoImage">Stego image instance.</param>
        /// <param name="roi">Optional ROI mask. If null, automatically discovers ROI via border beacon.</param>
        /// <param name="password">User passphrase.</param>
        /// <param name="totalPayloadBytes">Optional explicit byte count, or 0 to dynamically parse.</param>
        /// <param name="customConfig">Optional custom bit-plane and channel matrix constraints.</param>
        /// <param name="autoDetectMatrix">When customConfig is null, automatically probes legacy RGB presets if no v2 matrix beacon is present.</param>
        /// <returns>ExtractResult instance.</returns>
        public static ExtractResult Execute(PixelEngine stegoImage, RoiMask? roi,
            string password, int totalPayloadBytes = 0, CustomLsbConfig? customConfig = null, bool autoDetectMatrix = false,
            byte[]? prederivedEmbeddingKey = null, byte[]? prederivedBeaconMask = null, bool allowAiStage = true)
        {
            try
            {
                // Validate inputs
                if (stegoImage == null) return Fail("Stego image cannot be null");
                if (string.IsNullOrEmpty(password)) return Fail("Password cannot be null or empty");

                // Step 1: Derive dedicated selection key for KARLS spatial allocation (reuse across video frames when supplied)
                byte[] embeddingKey = prederivedEmbeddingKey ?? Cryptography.KeyDerivation.DeriveKey(
                    password,
                    Encoding.UTF8.GetBytes("KARLS_EMBEDDING_KEY_SALT"));
                byte[] beaconMask = prederivedBeaconMask ?? RoiBorderMarker.DeriveBeaconMask(password);

                // Step 0: Resolve ROI & Bit-Plane Matrix — Multi-Stage Discovery (Border Beacon -> AI Silhouette -> Canny -> Full Frame)
                RoiMask? activeExtractionMask = null;
                RoiBorderInfo? detectedInfo = null;
                CustomLsbConfig? effectiveConfig = customConfig;

                if (roi != null)
                {
                    RoiBorderMarker.AnalyzeRoi(roi, out int minX, out int minY, out int rw, out int rh, out RoiType detectedType);
                    if (detectedType == RoiType.ManualBox || detectedType == RoiType.Full)
                    {
                        if (RoiBorderMarker.TryDetectBorder(stegoImage, password, out var borderInfo, out _, out var coreRoi, beaconMask) && coreRoi != null
                            && borderInfo != null && Math.Abs(borderInfo.X - minX) <= 1 && Math.Abs(borderInfo.Y - minY) <= 1
                            && Math.Abs(borderInfo.Width - rw) <= 2 && Math.Abs(borderInfo.Height - rh) <= 2)
                        {
                            activeExtractionMask = coreRoi;
                            detectedInfo = borderInfo;
                            if (effectiveConfig == null)
                            {
                                if (borderInfo.HasBeaconMatrix)
                                {
                                    effectiveConfig = borderInfo.DetectedMatrix;
                                }
                                else if (autoDetectMatrix)
                                {
                                    TryMatchMagic(stegoImage, coreRoi, embeddingKey, password, null, true, out effectiveConfig);
                                }
                            }
                        }
                        else
                        {
                            var directCore = RoiBorderMarker.GetCoreMask(stegoImage.Width, stegoImage.Height, minX, minY, rw, rh);
                            if (TryMatchMagic(stegoImage, directCore, embeddingKey, password, effectiveConfig, autoDetectMatrix, out var matchedDirect))
                            {
                                activeExtractionMask = directCore;
                                effectiveConfig = matchedDirect;
                                detectedInfo = new RoiBorderInfo { Type = detectedType, X = minX, Y = minY, Width = rw, Height = rh, DetectedMatrix = matchedDirect };
                            }

                            if (activeExtractionMask == null)
                            {
                                TryMatchMagic(stegoImage, roi, embeddingKey, password, effectiveConfig, autoDetectMatrix, out var matchedFull);
                                activeExtractionMask = roi;
                                effectiveConfig = matchedFull ?? effectiveConfig;
                                detectedInfo = new RoiBorderInfo { Type = detectedType, X = minX, Y = minY, Width = rw, Height = rh, DetectedMatrix = effectiveConfig };
                            }
                        }
                    }
                    else
                    {
                        // AI Detection / Grayscale Edge: check border beacon matrix extension first, then test coreRoi/full roi
                        var (coreRoi, borderPixels) = RoiBorderMarker.SeparateBorderAndCore(roi);
                        borderPixels.Sort((a, b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));
                        CustomLsbConfig? silBeaconMatrix = null;
                        bool silHasBeaconMatrix = false;
                        if (effectiveConfig == null && RoiBorderMarker.TryReadBeaconAndMatrixFromBorder(stegoImage, borderPixels, password, out var silInfo, beaconMask) && silInfo != null)
                        {
                            silHasBeaconMatrix = silInfo.HasBeaconMatrix;
                            silBeaconMatrix = silInfo.DetectedMatrix;
                        }

                        var silProbeCfg = effectiveConfig ?? silBeaconMatrix;
                        bool silAllowLegacy = effectiveConfig == null && !silHasBeaconMatrix && autoDetectMatrix;
                        if (TryMatchMagic(stegoImage, coreRoi, embeddingKey, password, silProbeCfg, silAllowLegacy, out var matchedCore))
                        {
                            activeExtractionMask = coreRoi;
                            effectiveConfig = matchedCore;
                            detectedInfo = new RoiBorderInfo { Type = detectedType, X = minX, Y = minY, Width = rw, Height = rh, HasBeaconMatrix = silHasBeaconMatrix, DetectedMatrix = matchedCore };
                        }

                        if (activeExtractionMask == null)
                        {
                            TryMatchMagic(stegoImage, roi, embeddingKey, password, silProbeCfg, silAllowLegacy, out var matchedRoi);
                            activeExtractionMask = roi;
                            effectiveConfig = matchedRoi ?? silProbeCfg;
                            detectedInfo = new RoiBorderInfo { Type = detectedType, X = minX, Y = minY, Width = rw, Height = rh, HasBeaconMatrix = silHasBeaconMatrix, DetectedMatrix = effectiveConfig };
                        }
                    }
                }
                else
                {
                    // Auto-Detect:
                    // Stage 1: Probe Manual Box / Full Frame perimeter beacon (also recovers arbitrary 9-bit RGB matrix in O(1))
                    if (RoiBorderMarker.TryDetectBorder(stegoImage, password, out var borderInfo, out _, out var coreRoi, beaconMask) && coreRoi != null && borderInfo != null)
                    {
                        activeExtractionMask = coreRoi;
                        detectedInfo = borderInfo;
                        if (effectiveConfig == null)
                        {
                            if (borderInfo.HasBeaconMatrix)
                            {
                                effectiveConfig = borderInfo.DetectedMatrix;
                            }
                            else if (autoDetectMatrix)
                            {
                                TryMatchMagic(stegoImage, coreRoi, embeddingKey, password, null, true, out effectiveConfig);
                            }
                        }
                    }
                    else
                    {
                        // Stage 2: Probe AI Silhouette via YOLOv8 (using 0xF8 bitmask invariance)
                        if (allowAiStage)
                        {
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
                                        var (aiCore, aiBorder) = RoiBorderMarker.SeparateBorderAndCore(aiMask);
                                        aiBorder.Sort((a, b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));
                                        CustomLsbConfig? beaconMatrix = null;
                                        bool hasBeaconMatrix = false;
                                        if (effectiveConfig == null && RoiBorderMarker.TryReadBeaconAndMatrixFromBorder(stegoImage, aiBorder, password, out var aiBeacon, beaconMask) && aiBeacon != null)
                                        {
                                            hasBeaconMatrix = aiBeacon.HasBeaconMatrix;
                                            beaconMatrix = aiBeacon.DetectedMatrix;
                                        }

                                        var probeCfg = effectiveConfig ?? beaconMatrix;
                                        bool allowLegacyProbe = effectiveConfig == null && !hasBeaconMatrix && autoDetectMatrix;
                                        if (TryMatchMagic(stegoImage, aiCore, embeddingKey, password, probeCfg, allowLegacyProbe, out var matchedAiCore))
                                        {
                                            activeExtractionMask = aiCore;
                                            effectiveConfig = matchedAiCore;
                                            RoiBorderMarker.AnalyzeRoi(aiMask, out int ax, out int ay, out int aw, out int ah, out _);
                                            detectedInfo = new RoiBorderInfo { Type = RoiType.AiDetection, X = ax, Y = ay, Width = aw, Height = ah, HasBeaconMatrix = hasBeaconMatrix, DetectedMatrix = matchedAiCore };
                                        }
                                        else if (TryMatchMagic(stegoImage, aiMask, embeddingKey, password, probeCfg, allowLegacyProbe, out var matchedAiMask))
                                        {
                                            activeExtractionMask = aiMask;
                                            effectiveConfig = matchedAiMask;
                                            RoiBorderMarker.AnalyzeRoi(aiMask, out int ax, out int ay, out int aw, out int ah, out _);
                                            detectedInfo = new RoiBorderInfo { Type = RoiType.AiDetection, X = ax, Y = ay, Width = aw, Height = ah, HasBeaconMatrix = hasBeaconMatrix, DetectedMatrix = matchedAiMask };
                                        }
                                    }
                                }
                            }
                            catch { }
                        }

                        // Stage 3: Probe Classical Grayscale Canny Edge Mask (using 0xF8 bitmask invariance)
                        if (activeExtractionMask == null)
                        {
                            try
                            {
                                var cannyMask = GrayscaleCannyRoiGenerator.GenerateMask(stegoImage);
                                if (cannyMask.EligiblePixelCount > 50)
                                {
                                    var (cannyCore, cannyBorder) = RoiBorderMarker.SeparateBorderAndCore(cannyMask);
                                    cannyBorder.Sort((a, b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));
                                    CustomLsbConfig? beaconMatrix = null;
                                    bool hasBeaconMatrix = false;
                                    if (effectiveConfig == null && RoiBorderMarker.TryReadBeaconAndMatrixFromBorder(stegoImage, cannyBorder, password, out var cannyBeacon, beaconMask) && cannyBeacon != null)
                                    {
                                        hasBeaconMatrix = cannyBeacon.HasBeaconMatrix;
                                        beaconMatrix = cannyBeacon.DetectedMatrix;
                                    }

                                    var probeCfg = effectiveConfig ?? beaconMatrix;
                                    bool allowLegacyProbe = effectiveConfig == null && !hasBeaconMatrix && autoDetectMatrix;
                                    if (TryMatchMagic(stegoImage, cannyCore, embeddingKey, password, probeCfg, allowLegacyProbe, out var matchedCannyCore))
                                    {
                                        activeExtractionMask = cannyCore;
                                        effectiveConfig = matchedCannyCore;
                                        RoiBorderMarker.AnalyzeRoi(cannyMask, out int cx, out int cy, out int cw, out int ch, out _);
                                        detectedInfo = new RoiBorderInfo { Type = RoiType.GrayscaleEdge, X = cx, Y = cy, Width = cw, Height = ch, HasBeaconMatrix = hasBeaconMatrix, DetectedMatrix = matchedCannyCore };
                                    }
                                    else if (TryMatchMagic(stegoImage, cannyMask, embeddingKey, password, probeCfg, allowLegacyProbe, out var matchedCannyMask))
                                    {
                                        activeExtractionMask = cannyMask;
                                        effectiveConfig = matchedCannyMask;
                                        RoiBorderMarker.AnalyzeRoi(cannyMask, out int cx, out int cy, out int cw, out int ch, out _);
                                        detectedInfo = new RoiBorderInfo { Type = RoiType.GrayscaleEdge, X = cx, Y = cy, Width = cw, Height = ch, HasBeaconMatrix = hasBeaconMatrix, DetectedMatrix = matchedCannyMask };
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
                            if (TryMatchMagic(stegoImage, fullMask, embeddingKey, password, effectiveConfig, autoDetectMatrix, out var matchedFull))
                            {
                                activeExtractionMask = fullMask;
                                effectiveConfig = matchedFull;
                                detectedInfo = new RoiBorderInfo { Type = RoiType.Full, X = 0, Y = 0, Width = stegoImage.Width, Height = stegoImage.Height, DetectedMatrix = matchedFull };
                            }
                        }
                    }
                }

                if (activeExtractionMask == null)
                {
                    return Fail("Failed to auto-detect embedded ROI or RGB matrix (no border beacon, AI silhouette, or valid magic signature found). Please verify your password.");
                }

                // Step 2: Extract structured header (54 bytes) to parse CiphertextLength
                int headerOnlyBytes = 54; // Magic(5) + Version(1) + Salt(16) + Nonce(12) + Tag(16) + Length(4)
                byte[] headerBytes = KarlsExtractor.Extract(
                    stegoImage, activeExtractionMask, embeddingKey, headerOnlyBytes, effectiveConfig);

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
                        $"Invalid payload length ({ciphertextLength} bytes). Please verify: 1) ROI matches embedding; 2) Password matches; 3) Lossless PNG/BMP/FFV1 format was preserved.");
                }

                int calculatedPayloadBytes = headerOnlyBytes + (int)ciphertextLength + 32; // + HMAC(32)
                int bytesToExtract = totalPayloadBytes > 0 ? totalPayloadBytes : calculatedPayloadBytes;

                if (bytesToExtract <= 0)
                {
                    throw new System.IO.InvalidDataException("Invalid calculated payload length. Please verify password and ROI configuration.");
                }

                // Step 3: Extract full structured payload
                byte[] structuredPayload = KarlsExtractor.Extract(
                    stegoImage, activeExtractionMask, embeddingKey, bytesToExtract, effectiveConfig);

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
                    DetectedRoi = detectedInfo,
                    DetectedConfig = effectiveConfig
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
