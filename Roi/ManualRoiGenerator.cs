using System;

namespace FypKarls.Roi
{
    /// <summary>
    /// Manual ROI Generator — converts user interactions into a RoiMask.
    /// 
    /// Supported inputs:
    ///   1. Bounding box / Rectangle coordinates (x, y, width, height)
    ///   2. Rendered mask buffer (from canvas strokes/brushes)
    ///   3. Full image mask (unconstrained steganography baseline)
    /// 
    /// Design principle:
    ///   ManualRoiGenerator is strictly responsible for generating a RoiMask.
    ///   The KARLS steganography engine consumes the RoiMask without coupling to the GUI.
    /// </summary>
    public static class ManualRoiGenerator
    {
        /// <summary>
        /// Creates an ROI mask from a rectangular bounding box.
        /// </summary>
        /// <param name="imageWidth">Image width.</param>
        /// <param name="imageHeight">Image height.</param>
        /// <param name="roiX">Top-left X coordinate.</param>
        /// <param name="roiY">Top-left Y coordinate.</param>
        /// <param name="roiWidth">Rectangle width.</param>
        /// <param name="roiHeight">Rectangle height.</param>
        /// <returns>RoiMask with interior pixels set to true.</returns>
        public static RoiMask FromRectangle(int imageWidth, int imageHeight,
            int roiX, int roiY, int roiWidth, int roiHeight)
        {
            if (imageWidth <= 0) throw new ArgumentOutOfRangeException(nameof(imageWidth));
            if (imageHeight <= 0) throw new ArgumentOutOfRangeException(nameof(imageHeight));
            if (roiWidth <= 0) throw new ArgumentOutOfRangeException(nameof(roiWidth));
            if (roiHeight <= 0) throw new ArgumentOutOfRangeException(nameof(roiHeight));

            var mask = new RoiMask(imageWidth, imageHeight);
            mask.SetRectangle(roiX, roiY, roiWidth, roiHeight);
            return mask;
        }

        /// <summary>
        /// Creates an ROI mask from a rendered RGBA canvas buffer.
        /// Any pixel with non-zero alpha/color exceeding the threshold is marked as ROI.
        /// </summary>
        /// <param name="maskPixels">Rendered RGBA pixel buffer matching image dimensions.</param>
        /// <param name="width">Image width.</param>
        /// <param name="height">Image height.</param>
        /// <param name="alphaThreshold">Threshold above which pixels are considered ROI (default: 10).</param>
        /// <returns>RoiMask instance.</returns>
        public static RoiMask FromRenderedMask(byte[] maskPixels, int width, int height,
            byte alphaThreshold = 10)
        {
            if (maskPixels == null) throw new ArgumentNullException(nameof(maskPixels));
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));

            int expectedLength = width * height * 4;
            if (maskPixels.Length != expectedLength)
                throw new ArgumentException(
                    $"Mask pixel buffer size mismatch. Expected {expectedLength} bytes, actual: {maskPixels.Length} bytes.");

            var mask = new RoiMask(width, height);

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int offset = (y * width + x) * 4;
                    byte r = maskPixels[offset];
                    byte g = maskPixels[offset + 1];
                    byte b = maskPixels[offset + 2];
                    byte a = maskPixels[offset + 3];

                    // Check if alpha channel or any color channel exceeds threshold
                    if (a > alphaThreshold || r > alphaThreshold || g > alphaThreshold || b > alphaThreshold)
                    {
                        mask[x, y] = true;
                    }
                }
            }

            return mask;
        }

        /// <summary>
        /// Creates an ROI mask covering the entire image (Full Image Mode).
        /// Used as a baseline for comparative benchmarking.
        /// </summary>
        /// <param name="imageWidth">Image width.</param>
        /// <param name="imageHeight">Image height.</param>
        /// <returns>RoiMask with all pixels set to true.</returns>
        public static RoiMask FullImage(int imageWidth, int imageHeight)
        {
            var mask = new RoiMask(imageWidth, imageHeight);
            mask.SetAll(true);
            return mask;
        }
    }
}
