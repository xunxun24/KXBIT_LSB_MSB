using System;
using System.Text;
using FypKarls.Core;
using FypKarls.Roi;
using FypKarls.Steganography;

namespace FypKarls.Workflows
{
    /// <summary>
    /// Embedding Pipeline — Orchestrates the complete KARLS steganographic embedding workflow.
    /// 
    /// Execution Stages:
    ///   1. Ingest input image → PixelEngine
    ///   2. Ingest ROI mask
    ///   3. Ingest passphrase and secret message/logo
    ///   4. PayloadBuilder.Build() → Authenticated encrypted binary stream
    ///   5. CapacityCalculator → Validate capacity bounds
    ///   6. KarlsEmbedder.Embed() → In-place bitplane insertion
    ///   7. Persist / export stego image
    /// </summary>
    public static class EmbedWorkflow
    {
        /// <summary>
        /// Embedding execution outcome.
        /// </summary>
        public class EmbedResult
        {
            /// <summary>Whether embedding succeeded.</summary>
            public bool Success { get; set; }
            /// <summary>Error message if failed.</summary>
            public string? ErrorMessage { get; set; }
            /// <summary>Total embedded payload size in bytes.</summary>
            public int PayloadSize { get; set; }
            /// <summary>Available ROI capacity in bytes.</summary>
            public int AvailableCapacity { get; set; }
            /// <summary>ROI coverage percentage.</summary>
            public double RoiCoverage { get; set; }
        }

        /// <summary>
        /// Executes the in-memory embedding pipeline on a PixelEngine.
        /// </summary>
        /// <param name="image">Target image (modified in-place).</param>
        /// <param name="roi">ROI mask.</param>
        /// <param name="password">User passphrase.</param>
        /// <param name="message">Secret message string.</param>
        /// <param name="logoBytes">Optional watermark logo image bytes.</param>
        /// <param name="roiType">Optional explicit ROI category.</param>
        /// <param name="rx">Optional explicit X coordinate.</param>
        /// <param name="ry">Optional explicit Y coordinate.</param>
        /// <param name="rw">Optional explicit Width.</param>
        /// <param name="rh">Optional explicit Height.</param>
        /// <param name="customConfig">Optional custom bit-plane and channel matrix constraints.</param>
        /// <returns>EmbedResult instance.</returns>
        public static EmbedResult Execute(
            PixelEngine image,
            RoiMask roi,
            string password,
            string message,
            byte[]? logoBytes = null,
            RoiType? roiType = null,
            int rx = 0,
            int ry = 0,
            int rw = 0,
            int rh = 0,
            CustomLsbConfig? customConfig = null)
        {
            try
            {
                // Validate inputs
                if (image == null) return Fail("Image cannot be null");
                if (roi == null) return Fail("ROI mask cannot be null");
                if (string.IsNullOrEmpty(password)) return Fail("Password cannot be null or empty");
                if (string.IsNullOrEmpty(message)) return Fail("Message cannot be null or empty");

                byte[] messageBytes = Encoding.UTF8.GetBytes(message);
                byte[] structuredPayload = PayloadBuilder.Build(password, messageBytes, logoBytes);
                byte[] embeddingKey = Cryptography.KeyDerivation.DeriveKey(
                    password,
                    Encoding.UTF8.GetBytes("KARLS_EMBEDDING_KEY_SALT"));

                return ExecutePrebuilt(
                    image,
                    roi,
                    password,
                    structuredPayload,
                    embeddingKey,
                    beaconMask: null,
                    roiType,
                    rx,
                    ry,
                    rw,
                    rh,
                    customConfig,
                    skipFullCapacityScan: false,
                    knownCapacityBytes: 0);
            }
            catch (Exception ex)
            {
                return Fail(ex.Message);
            }
        }

        /// <summary>
        /// High-throughput embedding path reusing pre-derived cryptographic keys and pre-encrypted payload
        /// (ideal for multi-frame video steganography to avoid redundant PBKDF2 &amp; full-ROI capacity scans).
        /// </summary>
        public static EmbedResult ExecutePrebuilt(
            PixelEngine image,
            RoiMask roi,
            string password,
            byte[] structuredPayload,
            byte[] embeddingKey,
            byte[]? beaconMask = null,
            RoiType? roiType = null,
            int rx = 0,
            int ry = 0,
            int rw = 0,
            int rh = 0,
            CustomLsbConfig? customConfig = null,
            bool skipFullCapacityScan = false,
            int knownCapacityBytes = 0)
        {
            try
            {
                if (image == null) return Fail("Image cannot be null");
                if (roi == null) return Fail("ROI mask cannot be null");
                if (string.IsNullOrEmpty(password)) return Fail("Password cannot be null or empty");
                if (structuredPayload == null || structuredPayload.Length == 0) return Fail("Payload cannot be null or empty");
                if (embeddingKey == null || embeddingKey.Length == 0) return Fail("Embedding key cannot be null or empty");

                RoiType effectiveType;
                if (roiType.HasValue)
                {
                    effectiveType = roiType.Value;
                }
                else
                {
                    RoiBorderMarker.AnalyzeRoi(roi, out _, out _, out _, out _, out RoiType detectedType);
                    effectiveType = detectedType;
                }

                RoiMask activeEmbeddingMask;
                if (effectiveType == RoiType.ManualBox || effectiveType == RoiType.Full)
                {
                    activeEmbeddingMask = RoiBorderMarker.MarkBorder(image, roi, password, effectiveType, rx, ry, rw, rh, beaconMask, customConfig);
                }
                else if (effectiveType == RoiType.AiDetection || effectiveType == RoiType.GrayscaleEdge)
                {
                    activeEmbeddingMask = RoiBorderMarker.MarkBorder(image, roi, password, effectiveType, precomputedBeaconMask: beaconMask, customConfig: customConfig);
                }
                else
                {
                    activeEmbeddingMask = roi;
                }

                int capacityBytes;
                if (knownCapacityBytes > 0)
                {
                    capacityBytes = knownCapacityBytes;
                }
                else if (skipFullCapacityScan)
                {
                    capacityBytes = 0;
                }
                else
                {
                    capacityBytes = CapacityCalculator.CalculateCapacityBytes(image, activeEmbeddingMask, embeddingKey, customConfig);
                    if (capacityBytes < structuredPayload.Length)
                    {
                        return Fail(
                            $"Insufficient ROI capacity! Requires {structuredPayload.Length} bytes, " +
                            $"available: {capacityBytes} bytes. Please expand the ROI area, allow more channels/bits, or shorten the secret message.");
                    }
                }

                // KarlsEmbedder.Embed enforces capacity strictly and throws if payloadBits exceed available bits
                KarlsEmbedder.Embed(image, activeEmbeddingMask, embeddingKey, structuredPayload, customConfig);

                return new EmbedResult
                {
                    Success = true,
                    PayloadSize = structuredPayload.Length,
                    AvailableCapacity = capacityBytes,
                    RoiCoverage = roi.CoveragePercent
                };
            }
            catch (Exception ex)
            {
                return Fail(ex.Message);
            }
        }

        /// <summary>
        /// Executes the file-level embedding pipeline.
        /// </summary>
        /// <param name="inputImagePath">Input image file path.</param>
        /// <param name="outputImagePath">Output stego image file path.</param>
        /// <param name="roi">ROI mask.</param>
        /// <param name="password">User passphrase.</param>
        /// <param name="message">Secret message string.</param>
        /// <returns>EmbedResult instance.</returns>
        public static EmbedResult ExecuteFromFile(string inputImagePath, string outputImagePath,
            RoiMask roi, string password, string message)
        {
            try
            {
                PixelEngine image = BmpHandler.LoadFromFile(inputImagePath);
                var result = Execute(image, roi, password, message);
                if (result.Success)
                {
                    BmpHandler.SaveToFile(image, outputImagePath);
                }
                return result;
            }
            catch (Exception ex)
            {
                return Fail(ex.Message);
            }
        }

        private static EmbedResult Fail(string message) =>
            new EmbedResult { Success = false, ErrorMessage = message };
    }
}
