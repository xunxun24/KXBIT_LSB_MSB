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

                // Step 1: Encode message to UTF-8 bytes
                byte[] messageBytes = Encoding.UTF8.GetBytes(message);

                // Step 2: Build authenticated structured payload
                byte[] structuredPayload = PayloadBuilder.Build(password, messageBytes, logoBytes);

                // Step 3: Derive dedicated selection key for KARLS spatial allocation
                byte[] embeddingKey = Cryptography.KeyDerivation.DeriveKey(
                    password,
                    Encoding.UTF8.GetBytes("KARLS_EMBEDDING_KEY_SALT"));

                RoiBorderMarker.AnalyzeRoi(roi, out int minX, out int minY, out int boxW, out int boxH, out RoiType detectedType);
                RoiType effectiveType = roiType ?? detectedType;

                RoiMask activeEmbeddingMask;
                if (effectiveType == RoiType.ManualBox || effectiveType == RoiType.Full)
                {
                    // For Manual Box & Full Frame: mark 1-pixel border with encrypted beacon and color parity marker,
                    // and dedicate the interior CoreMask for KARLS (zero collision guarantee)
                    activeEmbeddingMask = RoiBorderMarker.MarkBorder(image, roi, password, effectiveType, rx, ry, rw, rh);
                }
                else if (effectiveType == RoiType.AiDetection || effectiveType == RoiType.GrayscaleEdge)
                {
                    // For AI Silhouette & Grayscale Canny: mark 1-pixel outer contour with encrypted beacon and parity marker on Blue channel,
                    // and dedicate the interior CoreMask for KARLS payload (zero collision guarantee)
                    activeEmbeddingMask = RoiBorderMarker.MarkBorder(image, roi, password, effectiveType);
                }
                else
                {
                    activeEmbeddingMask = roi;
                }

                // Step 4: Validate capacity bounds on the active embedding mask
                int capacityBytes = CapacityCalculator.CalculateCapacityBytes(image, activeEmbeddingMask, embeddingKey, customConfig);
                if (capacityBytes < structuredPayload.Length)
                {
                    return Fail(
                        $"Insufficient ROI capacity! Requires {structuredPayload.Length} bytes, " +
                        $"available: {capacityBytes} bytes. Please expand the ROI area, allow more channels/bits, or shorten the secret message.");
                }

                // Step 5: Execute KARLS embedding strictly inside the active mask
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
