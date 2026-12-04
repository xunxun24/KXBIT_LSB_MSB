using System;
using FypKarls.Core;

namespace FypKarls.Steganography
{
    /// <summary>
    /// Pixel Complexity Level.
    /// Dictates adaptive embedding capacity allocation in the KARLS algorithm.
    /// </summary>
    public enum ComplexityLevel
    {
        /// <summary>Low complexity (smooth region) → Embed 0-1 bit</summary>
        Low = 0,
        /// <summary>Medium complexity → Embed 1-2 bits</summary>
        Medium = 1,
        /// <summary>High complexity (textured/edge region) → Embed 2-3 bits</summary>
        High = 2
    }

    /// <summary>
    /// Pixel Complexity Analyzer.
    /// 
    /// Evaluates local spatial variance across 4-connected neighbors.
    /// Smooth areas modulate down to fewer bit planes to minimize perceptual distortion,
    /// while textured edge areas allow higher bit-plane utilization.
    /// </summary>
    public static class PixelComplexity
    {
        /// <summary>Threshold separating Low and Medium complexity (default: 15).</summary>
        public static int LowThreshold { get; set; } = 15;

        /// <summary>Threshold separating Medium and High complexity (default: 40).</summary>
        public static int HighThreshold { get; set; } = 40;

        /// <summary>
        /// Calculates local complexity for pixel (x, y).
        /// 
        /// Algorithm:
        ///   1. Retrieves center pixel P(x, y).
        ///   2. Inspects 4-connected neighbors (Top, Bottom, Left, Right).
        ///   3. Calculates mean absolute channel difference masking lower 3 bits (0xF8).
        ///   4. Classifies into Low / Medium / High complexity tier.
        /// </summary>
        /// <param name="image">Source image.</param>
        /// <param name="x">X coordinate.</param>
        /// <param name="y">Y coordinate.</param>
        /// <returns>Calculated ComplexityLevel.</returns>
        public static ComplexityLevel Calculate(PixelEngine image, int x, int y)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));

            Pixel32 center = image.GetPixel(x, y);
            int totalDiff = 0;
            int neighborCount = 0;

            // 4-connected neighbors
            // Top
            if (y > 0)
            {
                totalDiff += CalculatePixelDifference(center, image.GetPixel(x, y - 1));
                neighborCount++;
            }
            // Bottom
            if (y < image.Height - 1)
            {
                totalDiff += CalculatePixelDifference(center, image.GetPixel(x, y + 1));
                neighborCount++;
            }
            // Left
            if (x > 0)
            {
                totalDiff += CalculatePixelDifference(center, image.GetPixel(x - 1, y));
                neighborCount++;
            }
            // Right
            if (x < image.Width - 1)
            {
                totalDiff += CalculatePixelDifference(center, image.GetPixel(x + 1, y));
                neighborCount++;
            }

            if (neighborCount == 0)
                return ComplexityLevel.Low;

            double avgDiff = (double)totalDiff / neighborCount;

            if (avgDiff < LowThreshold)
                return ComplexityLevel.Low;
            else if (avgDiff < HighThreshold)
                return ComplexityLevel.Medium;
            else
                return ComplexityLevel.High;
        }

        private static int CalculatePixelDifference(Pixel32 a, Pixel32 b)
        {
            // Mask lower 3 bits (0xF8 = 11111000) to ensure invariant complexity across pre-embedding and post-embedding
            const byte mask = 0xF8;
            int diffR = Math.Abs((a.R & mask) - (b.R & mask));
            int diffG = Math.Abs((a.G & mask) - (b.G & mask));
            int diffB = Math.Abs((a.B & mask) - (b.B & mask));
            return (diffR + diffG + diffB) / 3;
        }
    }
}
