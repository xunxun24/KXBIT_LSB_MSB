using System;
using System.Collections;
using System.Linq;
using YoloDotNet;
using YoloDotNet.Models;
using YoloDotNet.ExecutionProvider.Cpu;
using FypKarls.Core;
using SkiaSharp;
using YoloDotNet.Enums;

namespace FypKarls.Roi
{
    /// <summary>
    /// AI-based ROI Generator using YOLOv8 Segmentation.
    /// This adheres to Phase 7 of the specification.
    /// </summary>
    public class YoloRoiGenerator : IDisposable
    {
        private static readonly object _instanceLock = new object();
        private static YoloRoiGenerator? _sharedInstance;
        private static string? _sharedModelPath;

        private Yolo _yolo;
        private bool _disposed;
        private readonly object _inferenceLock = new object();

        /// <summary>Returns a thread-safe shared singleton YoloRoiGenerator to avoid reloading the ONNX model.</summary>
        public static YoloRoiGenerator GetShared(string onnxModelPath)
        {
            lock (_instanceLock)
            {
                if (_sharedInstance == null || _sharedModelPath != onnxModelPath || _sharedInstance._disposed)
                {
                    _sharedInstance?.Dispose();
                    _sharedInstance = new YoloRoiGenerator(onnxModelPath);
                    _sharedModelPath = onnxModelPath;
                }
                return _sharedInstance;
            }
        }

        /// <summary>Loads the YOLOv8n-seg ONNX model onto CPU execution provider.</summary>
        public YoloRoiGenerator(string onnxModelPath)
        {
            if (string.IsNullOrEmpty(onnxModelPath))
                throw new ArgumentException("Model path cannot be null or empty", nameof(onnxModelPath));

            _yolo = new Yolo(new YoloOptions
            {
                ExecutionProvider = new CpuExecutionProvider(onnxModelPath)
            });
        }

        /// <summary>Segments primary person/object silhouettes from upper-5-bit (0xF8) pixels for invariant ROI extraction.</summary>
        public RoiMask GenerateMask(PixelEngine engine, double confidenceThreshold = 0.20)
        {
            if (engine == null) throw new ArgumentNullException(nameof(engine));

            int width = engine.Width;
            int height = engine.Height;
            int totalPixels = width * height;
            int minPersonPixels = Math.Max(30, (int)(totalPixels * 0.005)); // Filter out tiny distant noise < 0.5%

            // Mask lower 3 LSB bits (& 0xF8) so AI segmentation stays identical before and after embedding
            byte[] rgbaBuffer = engine.GetRawBufferDirect();
            byte[] maskedBuffer = new byte[rgbaBuffer.Length];
            unsafe
            {
                int pixelCount = rgbaBuffer.Length >> 2;
                fixed (byte* srcB = rgbaBuffer)
                fixed (byte* dstB = maskedBuffer)
                {
                    uint* srcU = (uint*)srcB;
                    uint* dstU = (uint*)dstB;
                    for (int i = 0; i < pixelCount; i++)
                    {
                        dstU[i] = (srcU[i] & 0x00F8F8F8u) | 0xFF000000u;
                    }
                }
            }

            // Convert PixelEngine RGBA to SKBitmap
            var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            using var bmp = new SKBitmap();
            
            unsafe
            {
                fixed (byte* ptr = maskedBuffer)
                {
                    bmp.InstallPixels(info, (IntPtr)ptr, info.RowBytes, delegate { /* do not free */ }, null);
                    
                    List<Segmentation>? results;
                    lock (_inferenceLock)
                    {
                        results = _yolo.RunSegmentation(bmp, confidenceThreshold);
                    }
                    
                    var maskData = new bool[width * height];
                    bool hasDetections = false;

                    if (results != null && results.Count > 0)
                    {
                        // 1. Gather all valid detections that have non-trivial area
                        var validResults = results.Where(r =>
                        {
                            int boxArea = Math.Max(0, r.BoundingBox.Width) * Math.Max(0, r.BoundingBox.Height);
                            return boxArea >= minPersonPixels;
                        }).ToList();

                        // 2. Prioritize Human Person ('person') objects if present
                        var targetResults = validResults.Where(r =>
                        {
                            string labelName = r.Label?.Name ?? "";
                            return string.Equals(labelName, "person", StringComparison.OrdinalIgnoreCase);
                        }).ToList();

                        // 3. If no person is present in the image, segment all salient detected objects (e.g. cars, animals, items)
                        if (targetResults.Count == 0)
                        {
                            targetResults = validResults;
                        }

                        foreach (var result in targetResults)
                        {
                            var box = result.BoundingBox;
                            if (result.BitPackedPixelMask != null && result.BitPackedPixelMask.Length > 0)
                            {
                                byte[] bitPacked = result.BitPackedPixelMask;
                                int maxBits = bitPacked.Length << 3;
                                int bitIndex = 0;
                                for (int y = box.Top; y < box.Bottom; y++)
                                {
                                    bool yValid = y >= 0 && y < height;
                                    int rowOffset = y * width;
                                    for (int x = box.Left; x < box.Right; x++)
                                    {
                                        if (yValid && x >= 0 && x < width && bitIndex < maxBits)
                                        {
                                            if ((bitPacked[bitIndex >> 3] & (1 << (bitIndex & 7))) != 0)
                                            {
                                                maskData[rowOffset + x] = true;
                                                hasDetections = true;
                                            }
                                        }
                                        bitIndex++;
                                    }
                                }
                            }
                            else
                            {
                                for (int y = Math.Max(0, box.Top); y < Math.Min(height, box.Bottom); y++)
                                {
                                    for (int x = Math.Max(0, box.Left); x < Math.Min(width, box.Right); x++)
                                    {
                                        maskData[y * width + x] = true;
                                        hasDetections = true;
                                    }
                                }
                            }
                        }
                    }

                    // Strictly adhere to the detected AI segmentation mask:
                    // Never dilate into the background, and NEVER fall back to arbitrary 75% screen boxes
                    // when no object is detected! An empty mask must remain empty so out-of-ROI pixels are NEVER modified.
                    var finalMask = new RoiMask(width, height, maskData);
                    finalMask.IsOrganicSilhouette = hasDetections;
                    return finalMask;
                }
            }
        }

        /// <summary>
        /// Morphological dilation filter: expands edge boundaries outwards to ensure smooth, continuous coverage across hair/head and footwear regions.
        /// </summary>
        private static bool[] DilateMask(bool[] input, int width, int height, int radius)
        {
            var output = new bool[width * height];
            int rSquared = radius * radius;

            System.Threading.Tasks.Parallel.For(0, height, y =>
            {
                int rowOffset = y * width;
                for (int x = 0; x < width; x++)
                {
                    if (input[rowOffset + x])
                    {
                        for (int dy = -radius; dy <= radius; dy++)
                        {
                            int ny = y + dy;
                            if (ny < 0 || ny >= height) continue;
                            int nRowOffset = ny * width;

                            for (int dx = -radius; dx <= radius; dx++)
                            {
                                int nx = x + dx;
                                if (nx < 0 || nx >= width) continue;

                                if (dx * dx + dy * dy <= rSquared)
                                {
                                    output[nRowOffset + nx] = true;
                                }
                            }
                        }
                    }
                }
            });
            return output;
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _yolo?.Dispose();
                _disposed = true;
            }
        }
    }
}
