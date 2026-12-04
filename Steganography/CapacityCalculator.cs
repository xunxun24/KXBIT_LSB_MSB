using System;
using System.Threading.Tasks;
using FypKarls.Core;
using FypKarls.Roi;

namespace FypKarls.Steganography
{
    /// <summary>
    /// KARLS Capacity Calculator.
    /// 
    /// Pre-calculates the exact embedding capacity (in bits/bytes) for a given
    /// Image + ROI Mask + Secret Key combination without mutating pixels.
    /// Used for pre-flight verification before encryption and embedding.
    /// </summary>
    public static class CapacityCalculator
    {
        /// <summary>
        /// Calculates total embedding capacity in bits for the specified configuration.
        /// </summary>
        /// <param name="image">Target image.</param>
        /// <param name="roi">ROI mask.</param>
        /// <param name="secretKey">Derived secret key.</param>
        /// <param name="customConfig">Optional custom bit-plane and channel matrix constraints.</param>
        /// <returns>Total number of steganographically embeddable bits.</returns>
        public static int CalculateCapacityBits(PixelEngine image, RoiMask roi, byte[] secretKey, CustomLsbConfig? customConfig = null)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            if (roi == null) throw new ArgumentNullException(nameof(roi));
            if (secretKey == null || secretKey.Length == 0)
                throw new ArgumentException("Secret key cannot be null or empty", nameof(secretKey));

            int totalBits = 0;
            var normalizedConfig = customConfig != null ? new KarlsSelector.NormalizedCustomConfig(customConfig) : null;

            Parallel.For(0, image.Height, () => 0, (y, loopState, localBits) =>
            {
                for (int x = 0; x < image.Width; x++)
                {
                    if (!roi[x, y]) continue;

                    ComplexityLevel complexity = PixelComplexity.Calculate(image, x, y);
                    localBits += KarlsSelector.DecideTotalBits(secretKey, x, y, complexity, normalizedConfig);
                }
                return localBits;
            },
            localBits =>
            {
                System.Threading.Interlocked.Add(ref totalBits, localBits);
            });

            return totalBits;
        }

        /// <summary>
        /// Calculates total embedding capacity in bytes.
        /// </summary>
        public static int CalculateCapacityBytes(PixelEngine image, RoiMask roi, byte[] secretKey, CustomLsbConfig? customConfig = null)
        {
            return CalculateCapacityBits(image, roi, secretKey, customConfig) / 8;
        }

        /// <summary>
        /// Precomputes per-pixel packed KARLS bit-count lookup table for a fixed frame geometry and key.
        /// Eliminates repeated HMACSHA256 evaluations when scanning multiple video frames.
        /// </summary>
        public static ushort[] BuildTotalBitsLookupTable(int width, int height, byte[] secretKey, CustomLsbConfig? customConfig = null)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (secretKey == null || secretKey.Length == 0)
                throw new ArgumentException("Secret key cannot be null or empty", nameof(secretKey));

            var lut = new ushort[width * height];
            var normalizedConfig = customConfig != null ? new KarlsSelector.NormalizedCustomConfig(customConfig) : null;

            Parallel.For(0, height, y =>
            {
                int rowOffset = y * width;
                for (int x = 0; x < width; x++)
                {
                    lut[rowOffset + x] = KarlsSelector.DecideTotalBitsPacked(secretKey, x, y, normalizedConfig);
                }
            });

            return lut;
        }

        /// <summary>
        /// Computes exact ROI capacity in bytes using a precomputed per-pixel KARLS bit-count lookup table.
        /// </summary>
        public static int CalculateCapacityBytesWithLookup(PixelEngine image, RoiMask roi, ushort[] totalBitsLut)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            if (roi == null) throw new ArgumentNullException(nameof(roi));
            if (totalBitsLut == null || totalBitsLut.Length < image.Width * image.Height)
                throw new ArgumentException("Lookup table size does not match image dimensions.", nameof(totalBitsLut));

            int width = image.Width;
            int height = image.Height;
            int totalBits = 0;

            Parallel.For(0, height, () => 0, (y, _, localBits) =>
            {
                int rowOffset = y * width;
                for (int x = 0; x < width; x++)
                {
                    if (!roi[x, y]) continue;
                    ComplexityLevel complexity = PixelComplexity.Calculate(image, x, y);
                    ushort packed = totalBitsLut[rowOffset + x];
                    localBits += (packed >> ((int)complexity * 4)) & 0xF;
                }
                return localBits;
            },
            localBits =>
            {
                System.Threading.Interlocked.Add(ref totalBits, localBits);
            });

            return totalBits / 8;
        }

        /// <summary>
        /// Verifies whether the configuration has sufficient capacity to embed the specified payload size.
        /// </summary>
        public static bool HasSufficientCapacity(PixelEngine image, RoiMask roi, byte[] secretKey, int payloadBytes, CustomLsbConfig? customConfig = null)
        {
            int requiredBits = payloadBytes * 8;
            int availableBits = CalculateCapacityBits(image, roi, secretKey, customConfig);
            return availableBits >= requiredBits;
        }
    }
}
