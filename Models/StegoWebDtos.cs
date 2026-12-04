using System;

namespace FypKarls.Models
{
    /// <summary>Form parameters for image steganography embedding requests.</summary>
    public class EmbedRequestDto
    {
        public string? Password { get; set; }
        public string? Message { get; set; }
        public string RoiMode { get; set; } = "full";     // "full", "ai", "canny", or "manual"
        public int RoiX { get; set; }
        public int RoiY { get; set; }
        public int RoiWidth { get; set; }
        public int RoiHeight { get; set; }
        public string OutputFormat { get; set; } = "png"; // Lossless carrier: "png" or "bmp"
    }

    /// <summary>Form parameters for image steganography extraction requests.</summary>
    public class ExtractRequestDto
    {
        public string? Password { get; set; }
        public string RoiMode { get; set; } = "full";     // "full", "ai", "canny", "manual", or "auto"
        public int RoiX { get; set; }
        public int RoiY { get; set; }
        public int RoiWidth { get; set; }
        public int RoiHeight { get; set; }
    }

    /// <summary>Visual distortion metrics, per-channel deltas, and amplified heatmaps between original and stego images.</summary>
    public class CompareResponseDto
    {
        public bool Success { get; set; }
        public string? ErrorMessage { get; set; }
        public double Psnr { get; set; }
        public double Mse { get; set; }
        public int TotalPixels { get; set; }
        public int ModifiedPixels { get; set; }
        public int BorderPixels { get; set; }             // Cyan perimeter beacon pixels
        public int CorePixels { get; set; }               // Red interior payload pixels
        public double ModifiedPercent { get; set; }
        public string? DiffImageBase64 { get; set; }
        public string? DetectedRoiMode { get; set; }
        public int ModifiedR { get; set; }
        public int ModifiedG { get; set; }
        public int ModifiedB { get; set; }
        public int MaxDeltaR { get; set; }
        public int MaxDeltaG { get; set; }
        public int MaxDeltaB { get; set; }
        public string? ChannelDiffBase64 { get; set; }
    }

    /// <summary>Usable payload byte budget and ROI spatial coverage for a cover image.</summary>
    public class CapacityCheckResponseDto
    {
        public bool Success { get; set; }
        public string? ErrorMessage { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int AvailableCapacityBytes { get; set; }
        public double RoiCoveragePercent { get; set; }
    }
}
