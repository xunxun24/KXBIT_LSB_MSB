using System;
using System.Collections.Generic;
using FypKarls.Core;
using FypKarls.Roi;

namespace FypKarls.Steganography
{
    /// <summary>
    /// KARLS Extraction Engine — Exact mirror of the embedding process.
    /// 
    /// Employs identical KarlsSelector logic and traversal order
    /// to reconstruct the embedded bitstream from designated pixel positions.
    /// 
    /// Invariants:
    ///   - Must use identical row-major pixel traversal order.
    ///   - Must query identical KarlsSelector.Decide() implementation.
    ///   - Any deviation will result in corrupted extraction output.
    /// </summary>
    public static class KarlsExtractor
    {
        /// <summary>
        /// Executes KARLS extraction.
        /// 
        /// Recomputes identical selection patterns to extract payload bits
        /// from the designated bit planes and reassembles them into bytes.
        /// </summary>
        /// <param name="image">Stego image.</param>
        /// <param name="roi">ROI mask (must match embedding parameters).</param>
        /// <param name="secretKey">Derived secret key (must match embedding parameters).</param>
        /// <param name="payloadLengthBytes">Number of payload bytes to extract.</param>
        /// <param name="customConfig">Optional custom bit-plane and channel matrix constraints.</param>
        /// <returns>Extracted payload byte array.</returns>
        public static byte[] Extract(PixelEngine image, RoiMask roi, byte[] secretKey, int payloadLengthBytes, CustomLsbConfig? customConfig = null)
        {
            ValidateInputs(image, roi, secretKey, payloadLengthBytes);

            int totalBitsNeeded = payloadLengthBytes * 8;
            int[] extractedBits = new int[totalBitsNeeded];
            int bitIndex = 0;

            // Traverse pixels in identical row-major order
            for (int y = 0; y < image.Height; y++)
            {
                for (int x = 0; x < image.Width; x++)
                {
                    if (bitIndex >= totalBitsNeeded)
                        break;

                    // Skip pixels outside ROI
                    if (!roi[x, y])
                        continue;

                    // Compute pixel complexity
                    ComplexityLevel complexity = PixelComplexity.Calculate(image, x, y);

                    // Query identical selection decision
                    EmbeddingDecision decision = KarlsSelector.Decide(secretKey, x, y, complexity, customConfig);

                    if (decision.Skip)
                        continue;

                    // Extract data from selected channels and bit positions
                    foreach (var channelDecision in decision.Channels)
                    {
                        foreach (int bitPos in channelDecision.BitPositions)
                        {
                            if (bitIndex >= totalBitsNeeded)
                                break;

                            // Extract single bit
                            extractedBits[bitIndex] = image.GetBit(x, y, channelDecision.Channel, bitPos);
                            bitIndex++;
                        }
                    }
                }

                if (bitIndex >= totalBitsNeeded)
                    break;
            }

            if (bitIndex < totalBitsNeeded)
            {
                throw new InvalidOperationException(
                    $"Extraction failed! Required {totalBitsNeeded} bits, " +
                    $"but could only extract {bitIndex} bits. " +
                    $"ROI may be incorrect or image has been altered.");
            }

            return BitOps.BitsToBytes(extractedBits);
        }

        /// <summary>
        /// Validates input parameters.
        /// </summary>
        private static void ValidateInputs(PixelEngine image, RoiMask roi, byte[] secretKey, int payloadLengthBytes)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            if (roi == null) throw new ArgumentNullException(nameof(roi));
            if (secretKey == null || secretKey.Length == 0)
                throw new ArgumentException("Secret key cannot be null or empty", nameof(secretKey));
            if (payloadLengthBytes <= 0)
                throw new ArgumentOutOfRangeException(nameof(payloadLengthBytes), "Payload length must be greater than 0");

            if (roi.Width != image.Width || roi.Height != image.Height)
                throw new ArgumentException(
                    $"ROI dimensions ({roi.Width}x{roi.Height}) do not match image dimensions ({image.Width}x{image.Height})");
        }
    }
}
