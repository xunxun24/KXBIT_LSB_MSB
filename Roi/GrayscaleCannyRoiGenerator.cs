using System;
using OpenCvSharp;
using FypKarls.Core;

namespace FypKarls.Roi
{
    /// <summary>
    /// Encapsulates the intermediate image states and the final ROI mask of the 4-stage Canny pipeline.
    /// </summary>
    public class CannyPipelineResult
    {
        public RoiMask Mask { get; set; } = null!;
        public string Stage1GrayscaleBase64 { get; set; } = "";
        public string Stage2BlurredBase64 { get; set; } = "";
        public string Stage3EdgesBase64 { get; set; } = "";
        public string Stage4DilatedBase64 { get; set; } = "";
    }

    /// <summary>
    /// Classical OpenCV Grayscale Canny Edge Detector for ROI Steganography.
    /// Provides a classical computer vision baseline comparison against AI deep learning segmentation.
    /// 
    /// Pipeline:
    ///   1. Color to Grayscale with 0xF8 bitmask invariance (ensures 100% deterministic decoder sync).
    ///   2. Gaussian Blur (3x3) to suppress high-frequency noise.
    ///   3. Canny Edge Detection (standard OpenCV thresholds: 50, 150).
    ///   4. Morphological dilation (1px radius) to form connected edge trails with robust stego capacity.
    /// </summary>
    public static class GrayscaleCannyRoiGenerator
    {
        private static string MatToPngBase64(Mat mat)
        {
            Cv2.ImEncode(".png", mat, out byte[] buf);
            return "data:image/png;base64," + Convert.ToBase64String(buf);
        }

        /// <summary>
        /// Executes the complete 4-stage OpenCV Canny pipeline, returning intermediate visual states and the final ROI mask.
        /// </summary>
        public static CannyPipelineResult GenerateDetailedPipeline(PixelEngine engine, double threshold1 = 50, double threshold2 = 150)
        {
            return GenerateDetailedPipeline(engine, threshold1, threshold2, includeStageImages: true);
        }

        internal static CannyPipelineResult GenerateDetailedPipeline(PixelEngine engine, double threshold1, double threshold2, bool includeStageImages)
        {
            if (engine == null) throw new ArgumentNullException(nameof(engine));

            int width = engine.Width;
            int height = engine.Height;

            // ---------------- Stage 1: Convert to Grayscale with 0xF8 bitmask invariance ----------------
            // Guarantees stego carrier produces an identical grayscale image as the cover image (blind recovery)
            using var grayMat = new Mat(height, width, MatType.CV_8UC1);
            byte[] rgba = engine.GetRawBufferDirect();
            unsafe
            {
                byte* dstPtr = (byte*)grayMat.DataPointer;
                long dstStep = grayMat.Step();
                for (int y = 0; y < height; y++)
                {
                    byte* dstRow = dstPtr + y * dstStep;
                    int srcRow = y * width * 4;
                    for (int x = 0; x < width; x++)
                    {
                        int s = srcRow + x * 4;
                        byte r = (byte)(rgba[s + 0] & 0xF8);
                        byte g = (byte)(rgba[s + 1] & 0xF8);
                        byte b = (byte)(rgba[s + 2] & 0xF8);
                        dstRow[x] = (byte)(0.299 * r + 0.587 * g + 0.114 * b);
                    }
                }
            }
            string stage1Base64 = includeStageImages ? MatToPngBase64(grayMat) : "";

            // ---------------- Stage 2: Gaussian Blur (3x3) ----------------
            // Filters sensor high-frequency noise while preserving true object boundaries
            using var blurred = new Mat();
            Cv2.GaussianBlur(grayMat, blurred, new OpenCvSharp.Size(3, 3), 0);
            string stage2Base64 = includeStageImages ? MatToPngBase64(blurred) : "";

            // ---------------- Stage 3: OpenCV Canny Edge Detection ----------------
            // Computes Sobel gradient magnitude, non-maximum suppression, and hysteresis thresholds
            using var edges = new Mat();
            Cv2.Canny(blurred, edges, threshold1, threshold2);
            string stage3Base64 = includeStageImages ? MatToPngBase64(edges) : "";

            // ---------------- Stage 4: Morphological Dilation (3x3 Kernel) ----------------
            // Connects disjoint contours and widens 1px skeleton into 3px edge corridor to boost stego capacity
            using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new OpenCvSharp.Size(3, 3));
            using var dilatedEdges = new Mat();
            Cv2.Dilate(edges, dilatedEdges, kernel);
            string stage4Base64 = includeStageImages ? MatToPngBase64(dilatedEdges) : "";

            bool[] maskData = new bool[width * height];
            bool hasEdges = false;

            unsafe
            {
                byte* edgePtr = (byte*)dilatedEdges.DataPointer;
                long edgeStep = dilatedEdges.Step();
                for (int y = 0; y < height; y++)
                {
                    byte* edgeRow = edgePtr + y * edgeStep;
                    int dstRow = y * width;
                    for (int x = 0; x < width; x++)
                    {
                        if (edgeRow[x] > 0)
                        {
                            maskData[dstRow + x] = true;
                            hasEdges = true;
                        }
                    }
                }
            }

            // Fallback: If no edges detected (e.g. solid white/black image), use central 75%
            if (!hasEdges)
            {
                int marginX = (int)(width * 0.125);
                int marginY = (int)(height * 0.125);
                for (int y = marginY; y < height - marginY; y++)
                {
                    for (int x = marginX; x < width - marginX; x++)
                    {
                        maskData[y * width + x] = true;
                    }
                }
            }

            var mask = new RoiMask(width, height, maskData);
            mask.IsOrganicSilhouette = hasEdges;

            return new CannyPipelineResult
            {
                Mask = mask,
                Stage1GrayscaleBase64 = stage1Base64,
                Stage2BlurredBase64 = stage2Base64,
                Stage3EdgesBase64 = stage3Base64,
                Stage4DilatedBase64 = stage4Base64
            };
        }

        /// <summary>
        /// Generates a binary ROI mask strictly from the high-contrast edges of the grayscale image.
        /// </summary>
        public static RoiMask GenerateMask(PixelEngine engine, double threshold1 = 50, double threshold2 = 150)
        {
            return GenerateDetailedPipeline(engine, threshold1, threshold2, includeStageImages: false).Mask;
        }
    }
}

