using System;
using System.Collections.Generic;
using FypKarls.Core;
using FypKarls.Roi;

namespace FypKarls.Steganography
{
    /// <summary>
    /// KARLS Embedding Engine.
    /// 
    /// Utilizes KarlsSelector to deterministically select pixels, channels, and bit positions,
    /// embedding the encrypted payload into pixels strictly within the ROI.
    /// 
    /// Key guarantees:
    ///   1. Only pixels within the ROI mask are ever modified.
    ///   2. Alpha channel is strictly protected and never modified.
    ///   3. Embedding sequence is completely keyed and pseudorandom.
    ///   4. Shares identical deterministic selection logic with KarlsExtractor.
    /// </summary>
    public static class KarlsEmbedder
    {
        /// <summary>
        /// Executes KARLS embedding.
        /// 
        /// Traverses pixels in row-major order, queries KarlsSelector for ROI pixels
        /// to determine channel/bit decisions, and embeds payload bits in-place.
        /// </summary>
        /// <param name="image">Target image (modified in-place).</param>
        /// <param name="roi">ROI mask.</param>
        /// <param name="secretKey">Derived secret key bytes.</param>
        /// <param name="payload">Payload byte array to embed.</param>
        /// <param name="customConfig">Optional custom bit-plane and channel matrix constraints.</param>
        /// <exception cref="InvalidOperationException">Thrown when ROI capacity is insufficient.</exception>
        public static void Embed(PixelEngine image, RoiMask roi, byte[] secretKey, byte[] payload, CustomLsbConfig? customConfig = null)
        {
            ValidateInputs(image, roi, secretKey, payload);

            int[] payloadBits = BitOps.BytesToBits(payload);
            int bitIndex = 0;

            // PixelComplexity.Calculate masks lower 3 bits (0xF8), and KarlsSelector strictly modifies bits 0..2,
            // so computing complexity lazily per visited ROI pixel is mathematically identical to precomputing the whole frame
            // while avoiding full-frame allocations and scanning pixels beyond payloadBits.Length.
            for (int y = 0; y < image.Height; y++)
            {
                for (int x = 0; x < image.Width; x++)
                {
                    // Stop once all payload bits have been embedded
                    if (bitIndex >= payloadBits.Length)
                        return;

                    // Skip pixels outside ROI (strictly protected)
                    if (!roi[x, y])
                        continue;

                    ComplexityLevel complexity = PixelComplexity.Calculate(image, x, y);

                    // Invoke core selection function
                    EmbeddingDecision decision = KarlsSelector.Decide(secretKey, x, y, complexity, customConfig);

                    // Skip pixel if designated by selector
                    if (decision.Skip)
                        continue;

                    // Embed data into selected channels and bit positions
                    foreach (var channelDecision in decision.Channels)
                    {
                        foreach (int bitPos in channelDecision.BitPositions)
                        {
                            if (bitIndex >= payloadBits.Length)
                                return;

                            // Embed single bit
                            image.SetBit(x, y, channelDecision.Channel, bitPos, payloadBits[bitIndex]);
                            bitIndex++;
                        }
                    }
                }
            }

            // If traversal finishes with remaining unembedded bits
            if (bitIndex < payloadBits.Length)
            {
                throw new InvalidOperationException(
                    $"Insufficient ROI capacity! Requires {payloadBits.Length} bits, " +
                    $"but only embedded {bitIndex} bits. " +
                    $"Please increase the ROI area or reduce the payload size.");
            }
        }

        /// <summary>
        /// Pre-calculates complexity across all ROI pixels.
        /// </summary>
        internal static ComplexityLevel[] PreComputeComplexity(PixelEngine image, RoiMask roi)
        {
            var map = new ComplexityLevel[image.Width * image.Height];
            System.Threading.Tasks.Parallel.For(0, image.Height, y =>
            {
                int rowOffset = y * image.Width;
                for (int x = 0; x < image.Width; x++)
                {
                    if (roi[x, y])
                    {
                        map[rowOffset + x] = PixelComplexity.Calculate(image, x, y);
                    }
                }
            });
            return map;
        }

        /// <summary>
        /// Validates input parameters.
        /// </summary>
        private static void ValidateInputs(PixelEngine image, RoiMask roi, byte[] secretKey, byte[] payload)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            if (roi == null) throw new ArgumentNullException(nameof(roi));
            if (secretKey == null || secretKey.Length == 0)
                throw new ArgumentException("Secret key cannot be null or empty", nameof(secretKey));
            if (payload == null || payload.Length == 0)
                throw new ArgumentException("Payload cannot be null or empty", nameof(payload));

            if (roi.Width != image.Width || roi.Height != image.Height)
                throw new ArgumentException(
                    $"ROI dimensions ({roi.Width}x{roi.Height}) do not match image dimensions ({image.Width}x{image.Height})");
        }
    }
}
