using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using OpenCvSharp;
using FypKarls.Core;
using FypKarls.Models;
using FypKarls.Roi;
using FypKarls.Steganography;

namespace FypKarls.Video
{
    /// <summary>
    /// Scans sampled video frames determined by Temporal Frame Interval to find
    /// the bottleneck (minimum valid capacity) frame and true stream capacity.
    /// </summary>
    public static class VideoIntervalCapacityAnalyzer
    {
        private static readonly ConcurrentDictionary<string, (string TempPath, string FileName, DateTime CreatedAt)> _videoUploadCache = new();
        private static readonly ConcurrentDictionary<string, (int CapacityBytes, double CoveragePercent, DateTime CreatedAt)> _intervalScanCache = new();

        /// <summary>Resolves the YOLOv8n-seg ONNX model path from bin output or working directory.</summary>
        public static string ResolveYoloModelPath()
        {
            string path1 = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Models", "yolov8n-seg.onnx");
            if (File.Exists(path1)) return path1;
            string path2 = Path.Combine(Directory.GetCurrentDirectory(), "Models", "yolov8n-seg.onnx");
            if (File.Exists(path2)) return path2;
            return path1;
        }

        /// <summary>Deserializes a Custom RGB Bit-Plane Matrix JSON string into CustomLsbConfig.</summary>
        public static CustomLsbConfig? ParseKarlsConfig(string? configJson)
        {
            if (string.IsNullOrWhiteSpace(configJson)) return null;
            try
            {
                var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                return JsonSerializer.Deserialize<CustomLsbConfig>(configJson, opts);
            }
            catch { return null; }
        }

        /// <summary>Generates a spatial ROI mask for a frame ("ai", "canny"/"grayscale", "manual", or "full").</summary>
        public static RoiMask CreateRoiMask(PixelEngine engine, string roiMode, int rx, int ry, int rw, int rh)
        {
            string mode = (roiMode ?? "full").ToLowerInvariant();
            if (mode == "ai")
            {
                try
                {
                    var generator = YoloRoiGenerator.GetShared(ResolveYoloModelPath());
                    return generator.GenerateMask(engine);
                }
                catch
                {
                    return new RoiMask(engine.Width, engine.Height);
                }
            }
            if (mode == "grayscale" || mode == "canny")
            {
                try
                {
                    return GrayscaleCannyRoiGenerator.GenerateMask(engine);
                }
                catch
                {
                    return new RoiMask(engine.Width, engine.Height);
                }
            }
            if (mode == "manual")
            {
                if (rw <= 0 || rh <= 0)
                {
                    var fullFallback = new RoiMask(engine.Width, engine.Height);
                    fullFallback.SetRectangle(0, 0, engine.Width, engine.Height, true);
                    return fullFallback;
                }
                return ManualRoiGenerator.FromRectangle(engine.Width, engine.Height, rx, ry, rw, rh);
            }

            var fullMask = new RoiMask(engine.Width, engine.Height);
            fullMask.SetRectangle(0, 0, engine.Width, engine.Height, true);
            return fullMask;
        }

        /// <summary>Evicts uploaded temp videos and cached capacity scans older than 45 minutes.</summary>
        public static void PruneExpiredSessions()
        {
            var cutoff = DateTime.UtcNow.AddMinutes(-45);
            foreach (var kv in _videoUploadCache)
            {
                if (kv.Value.CreatedAt < cutoff && _videoUploadCache.TryRemove(kv.Key, out var removed))
                {
                    if (File.Exists(removed.TempPath))
                    {
                        try { File.Delete(removed.TempPath); } catch { }
                    }
                    string prefix = kv.Key + "|";
                    foreach (var scanKey in _intervalScanCache.Keys)
                    {
                        if (scanKey.StartsWith(prefix, StringComparison.Ordinal))
                        {
                            _intervalScanCache.TryRemove(scanKey, out _);
                        }
                    }
                }
            }
        }

        /// <summary>Registers a temporary uploaded or trimmed video on disk and returns its session ID.</summary>
        public static string RegisterUploadedVideo(string tempPath, string fileName)
        {
            string sessionId = "vsid_" + Guid.NewGuid().ToString("N");
            _videoUploadCache[sessionId] = (tempPath, fileName, DateTime.UtcNow);
            return sessionId;
        }

        /// <summary>Looks up a cached session video path on disk by session ID.</summary>
        public static bool TryGetCachedVideoPath(string? videoSessionId, out string tempPath)
        {
            return TryGetCachedVideoInfo(videoSessionId, out tempPath, out _);
        }

        /// <summary>Retrieves both temp path and original filename for an active video session.</summary>
        public static bool TryGetCachedVideoInfo(string? videoSessionId, out string tempPath, out string fileName)
        {
            tempPath = string.Empty;
            fileName = string.Empty;
            if (string.IsNullOrWhiteSpace(videoSessionId)) return false;
            if (_videoUploadCache.TryGetValue(videoSessionId, out var entry) && File.Exists(entry.TempPath))
            {
                tempPath = entry.TempPath;
                fileName = entry.FileName;
                return true;
            }
            return false;
        }

        /// <summary>Checks whether a sampled frame's core capacity is already memoized for this config.</summary>
        public static bool TryGetCachedFrameCapacity(
            string? videoSessionId,
            string roiMode,
            int roiX,
            int roiY,
            int roiWidth,
            int roiHeight,
            byte[] embeddingKey,
            CustomLsbConfig? customConfig,
            int frameIndex,
            out int capacityBytes,
            out double coveragePercent)
        {
            capacityBytes = 0;
            coveragePercent = 0;
            if (string.IsNullOrWhiteSpace(videoSessionId)) return false;

            string normMode = (roiMode ?? "full").ToLowerInvariant();
            string rectKey = normMode == "manual" ? $"{roiX}_{roiY}_{roiWidth}_{roiHeight}" : "auto";
            string cfgKey = customConfig != null ? JsonSerializer.Serialize(customConfig) : "default";
            string keyHash = Convert.ToHexString(embeddingKey.AsSpan(0, Math.Min(8, embeddingKey.Length)));
            string key = $"{videoSessionId}|{normMode}|{rectKey}|{cfgKey}|{keyHash}|{frameIndex}";

            if (_intervalScanCache.TryGetValue(key, out var hit))
            {
                capacityBytes = hit.CapacityBytes;
                coveragePercent = hit.CoveragePercent;
                return true;
            }
            return false;
        }

        /// <summary>Computes usable interior core bytes (excluding perimeter beacon) for one frame.</summary>
        public static (int CapacityBytes, double CoveragePercent) ComputeSingleFrameCapacity(
            PixelEngine engine,
            string roiMode,
            int roiX,
            int roiY,
            int roiWidth,
            int roiHeight,
            byte[] embeddingKey,
            CustomLsbConfig? customConfig)
        {
            return ComputeSingleFrameCapacityInternal(engine, roiMode, roiX, roiY, roiWidth, roiHeight, embeddingKey, customConfig, null);
        }

        private static (int CapacityBytes, double CoveragePercent) ComputeSingleFrameCapacityInternal(
            PixelEngine engine,
            string roiMode,
            int roiX,
            int roiY,
            int roiWidth,
            int roiHeight,
            byte[] embeddingKey,
            CustomLsbConfig? customConfig,
            ushort[]? totalBitsLut)
        {
            RoiMask roi = CreateRoiMask(engine, roiMode ?? "full", roiX, roiY, roiWidth, roiHeight);
            if (roi.EligiblePixelCount <= 0)
            {
                return (0, 0.0);
            }

            RoiType rType = RoiType.Full;
            if (string.Equals(roiMode, "ai", StringComparison.OrdinalIgnoreCase)) rType = RoiType.AiDetection;
            else if (string.Equals(roiMode, "grayscale", StringComparison.OrdinalIgnoreCase) || string.Equals(roiMode, "canny", StringComparison.OrdinalIgnoreCase)) rType = RoiType.GrayscaleEdge;
            else if (string.Equals(roiMode, "manual", StringComparison.OrdinalIgnoreCase)) rType = RoiType.ManualBox;

            RoiMask coreMask;
            if (rType == RoiType.Full)
            {
                coreMask = RoiBorderMarker.GetCoreMask(engine.Width, engine.Height, 0, 0, engine.Width, engine.Height);
            }
            else if (rType == RoiType.ManualBox && roiWidth > 0 && roiHeight > 0)
            {
                int mx = Math.Max(0, Math.Min(roiX, engine.Width - 1));
                int my = Math.Max(0, Math.Min(roiY, engine.Height - 1));
                int mw = Math.Min(roiWidth, engine.Width - mx);
                int mh = Math.Min(roiHeight, engine.Height - my);
                coreMask = RoiBorderMarker.GetCoreMask(engine.Width, engine.Height, mx, my, mw, mh);
            }
            else if (rType == RoiType.ManualBox)
            {
                RoiBorderMarker.AnalyzeRoi(roi, out int rx, out int ry, out int rw, out int rh, out _);
                coreMask = RoiBorderMarker.GetCoreMask(engine.Width, engine.Height, rx, ry, rw, rh);
            }
            else
            {
                coreMask = RoiBorderMarker.SeparateBorderAndCore(roi).coreMask;
            }

            if (coreMask.EligiblePixelCount <= 0)
            {
                return (0, 0.0);
            }

            int singleFrameBytes = totalBitsLut != null
                ? CapacityCalculator.CalculateCapacityBytesWithLookup(engine, coreMask, totalBitsLut)
                : CapacityCalculator.CalculateCapacityBytes(engine, coreMask, embeddingKey, customConfig);
            return (singleFrameBytes, Math.Round(coreMask.CoveragePercent, 2));
        }

        /// <summary>Scans video frames at Temporal Frame Interval using a prebuilt bit-count LUT to find min/total capacity.</summary>
        public static VideoCapacityCheckDto AnalyzeVideoIntervalCapacityFromFile(
            string videoPath,
            int frameInterval,
            string roiMode,
            int roiX,
            int roiY,
            int roiWidth,
            int roiHeight,
            byte[] embeddingKey,
            CustomLsbConfig? customConfig,
            string? cachePrefix = null,
            CancellationToken cancellationToken = default)
        {
            using var cap = new VideoCapture(videoPath);
            if (!cap.IsOpened())
            {
                return new VideoCapacityCheckDto { Success = false, ErrorMessage = "Failed to open video stream for interval capacity scan." };
            }

            int width = (int)cap.Get(VideoCaptureProperties.FrameWidth);
            int height = (int)cap.Get(VideoCaptureProperties.FrameHeight);
            int totalFrames = (int)cap.Get(VideoCaptureProperties.FrameCount);
            int interval = frameInterval > 0 ? frameInterval : 1;

            string normMode = (roiMode ?? "full").ToLowerInvariant();
            string rectKey = normMode == "manual" ? $"{roiX}_{roiY}_{roiWidth}_{roiHeight}" : "auto";
            string cfgKey = customConfig != null ? JsonSerializer.Serialize(customConfig) : "default";
            string keyHash = Convert.ToHexString(embeddingKey.AsSpan(0, Math.Min(8, embeddingKey.Length)));
            string fullPrefix = string.IsNullOrEmpty(cachePrefix) ? "" : $"{cachePrefix}|{normMode}|{rectKey}|{cfgKey}|{keyHash}|";

            // Include EVERY frame selected by Temporal Frame Interval (0, interval, 2*interval, ...)
            // so no smaller bottleneck frame is ever excluded from calculation.
            var targetSet = new HashSet<int>();
            int estimatedFrames = 0;

            if (totalFrames > 0)
            {
                var allTargets = new List<int>();
                for (int f = 0; f < totalFrames; f += interval)
                {
                    allTargets.Add(f);
                }
                if (allTargets.Count == 0) allTargets.Add(0);
                estimatedFrames = allTargets.Count;

                // Cap YOLOv8 AI segmentation probes to 16 evenly spaced keyframes so interactive UI capacity checks
                // stay fast even when Temporal Frame Interval is Every Frame (1).
                if (normMode == "ai" && allTargets.Count > 16)
                {
                    const int maxAiSamples = 16;
                    for (int s = 0; s < maxAiSamples; s++)
                    {
                        int idx = (int)Math.Round(s * (double)(allTargets.Count - 1) / (maxAiSamples - 1));
                        targetSet.Add(allTargets[idx]);
                    }
                }
                else
                {
                    foreach (int f in allTargets) targetSet.Add(f);
                }
            }

            int minCap = int.MaxValue;
            double minCov = 0;
            int minFrameIdx = 0;
            int maxCap = 0;
            int maxFrameIdx = 0;
            long sumValidCap = 0;
            int validSampleCount = 0;
            int emptySampleCount = 0;
            int scannedCount = 0;

            void RecordSample(int frameIdx, int capBytes, double covPct)
            {
                scannedCount++;
                if (capBytes > 0)
                {
                    validSampleCount++;
                    sumValidCap += capBytes;
                    if (capBytes < minCap)
                    {
                        minCap = capBytes;
                        minCov = covPct;
                        minFrameIdx = frameIdx;
                    }
                    if (capBytes > maxCap)
                    {
                        maxCap = capBytes;
                        maxFrameIdx = frameIdx;
                    }
                }
                else
                {
                    emptySampleCount++;
                }
            }

            if (totalFrames > 0)
            {
                int maxTarget = 0;
                bool allCached = !string.IsNullOrEmpty(fullPrefix);
                foreach (int t in targetSet)
                {
                    if (t > maxTarget) maxTarget = t;
                    if (allCached && !_intervalScanCache.ContainsKey(fullPrefix + t))
                    {
                        allCached = false;
                    }
                }

                if (allCached)
                {
                    var sorted = new List<int>(targetSet);
                    sorted.Sort();
                    foreach (int t in sorted)
                    {
                        var hit = _intervalScanCache[fullPrefix + t];
                        RecordSample(t, hit.CapacityBytes, hit.CoveragePercent);
                    }
                }
                else
                {
                    ushort[]? lut = (width > 0 && height > 0)
                        ? CapacityCalculator.BuildTotalBitsLookupTable(width, height, embeddingKey, customConfig)
                        : null;

                    using var mat = new Mat();
                    for (int f = 0; f <= maxTarget; f++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!cap.Grab()) break;
                        if (!targetSet.Contains(f)) continue;

                        if (!string.IsNullOrEmpty(fullPrefix) && _intervalScanCache.TryGetValue(fullPrefix + f, out var hit))
                        {
                            RecordSample(f, hit.CapacityBytes, hit.CoveragePercent);
                            continue;
                        }

                        if (!cap.Retrieve(mat) || mat.Empty()) continue;
                        if (width <= 0) width = mat.Width;
                        if (height <= 0) height = mat.Height;
                        if (lut == null && width > 0 && height > 0)
                        {
                            lut = CapacityCalculator.BuildTotalBitsLookupTable(width, height, embeddingKey, customConfig);
                        }

                        PixelEngine pe = BmpHandler.MatToPixelEngine(mat);
                        var (capBytes, covPct) = ComputeSingleFrameCapacityInternal(pe, roiMode ?? "full", roiX, roiY, roiWidth, roiHeight, embeddingKey, customConfig, lut);
                        if (!string.IsNullOrEmpty(fullPrefix))
                        {
                            _intervalScanCache[fullPrefix + f] = (capBytes, covPct, DateTime.UtcNow);
                        }
                        RecordSample(f, capBytes, covPct);
                    }
                }
            }
            else
            {
                using var mat = new Mat();
                int f = 0;
                while (cap.Read(mat) && !mat.Empty())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (width <= 0) width = mat.Width;
                    if (height <= 0) height = mat.Height;
                    if (f % interval == 0)
                    {
                        estimatedFrames++;
                        PixelEngine pe = BmpHandler.MatToPixelEngine(mat);
                        var (capBytes, covPct) = ComputeSingleFrameCapacity(pe, roiMode ?? "full", roiX, roiY, roiWidth, roiHeight, embeddingKey, customConfig);
                        RecordSample(f, capBytes, covPct);
                    }
                    f++;
                }
            }

            if (scannedCount == 0)
            {
                return new VideoCapacityCheckDto { Success = false, ErrorMessage = "Could not decode frames from video." };
            }

            if (validSampleCount == 0)
            {
                return new VideoCapacityCheckDto
                {
                    Success = true,
                    SingleFrameCapacityBytes = 0,
                    TotalVideoCapacityBytes = 0,
                    EstimatedEmbeddedFrames = estimatedFrames,
                    RoiCoveragePercent = 0,
                    MinFrameIndex = 0,
                    MaxFrameCapacityBytes = 0,
                    MaxFrameIndex = 0,
                    ValidEmbeddedFrames = 0,
                    SkippedEmptyFrames = estimatedFrames,
                    ScannedSampleCount = scannedCount,
                    UsedIntervalScan = true,
                    Width = width,
                    Height = height
                };
            }

            int validEmbeddedFrames;
            int skippedEmptyFrames;
            int totalVideoCapacity;

            if (scannedCount == estimatedFrames)
            {
                validEmbeddedFrames = validSampleCount;
                skippedEmptyFrames = emptySampleCount;
                totalVideoCapacity = (int)Math.Min(int.MaxValue - 1, sumValidCap);
            }
            else
            {
                double validRatio = (double)validSampleCount / scannedCount;
                validEmbeddedFrames = Math.Max(1, (int)Math.Round(estimatedFrames * validRatio));
                skippedEmptyFrames = Math.Max(0, estimatedFrames - validEmbeddedFrames);
                double avgValidCap = (double)sumValidCap / validSampleCount;
                totalVideoCapacity = (int)Math.Min(int.MaxValue - 1, Math.Round(avgValidCap * validEmbeddedFrames));
            }

            return new VideoCapacityCheckDto
            {
                Success = true,
                SingleFrameCapacityBytes = minCap,
                TotalVideoCapacityBytes = totalVideoCapacity,
                EstimatedEmbeddedFrames = estimatedFrames,
                RoiCoveragePercent = Math.Round(minCov, 2),
                MinFrameIndex = minFrameIdx,
                MaxFrameCapacityBytes = maxCap,
                MaxFrameIndex = maxFrameIdx,
                ValidEmbeddedFrames = validEmbeddedFrames,
                SkippedEmptyFrames = skippedEmptyFrames,
                ScannedSampleCount = scannedCount,
                UsedIntervalScan = true,
                Width = width,
                Height = height
            };
        }
    }
}
