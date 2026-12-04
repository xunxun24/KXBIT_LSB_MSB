using System.Collections.Generic;

namespace FypKarls.Models
{
    /// <summary>Recipient metadata bound to each batch forensic watermarked video copy.</summary>
    public class ForensicCustomerItem
    {
        public string? UserId { get; set; }
        public string? UserName { get; set; }
        public string? Email { get; set; }
        public string? Department { get; set; }
        public string? Role { get; set; }
        public string? CustomerId { get; set; }     // Legacy alias for UserId
        public string? CustomerName { get; set; }   // Legacy alias for UserName
        public string? ClientIp { get; set; }
        public string? DeviceFingerprint { get; set; }

        /// <summary>Returns trimmed UserId, falling back to legacy CustomerId or "10001".</summary>
        public string GetEffectiveUserId()
        {
            if (!string.IsNullOrWhiteSpace(UserId)) return UserId.Trim();
            if (!string.IsNullOrWhiteSpace(CustomerId)) return CustomerId.Trim();
            return "10001";
        }

        /// <summary>Returns trimmed UserName, falling back to legacy CustomerName or "Authorized User".</summary>
        public string GetEffectiveUserName()
        {
            if (!string.IsNullOrWhiteSpace(UserName)) return UserName.Trim();
            if (!string.IsNullOrWhiteSpace(CustomerName)) return CustomerName.Trim();
            return "Authorized User";
        }
    }

    /// <summary>Decoded forensic DRM identity, lease status, and secret payload from a suspect video.</summary>
    public class VideoForensicExtractResponseDto
    {
        public bool Success { get; set; }
        public bool IsForensicDrm { get; set; }
        public bool IsMultiTier { get; set; }
        public string? UserId { get; set; }
        public string? UserName { get; set; }
        public string? Email { get; set; }
        public string? Department { get; set; }
        public string? Role { get; set; }
        public string? CustomerId { get => UserId; set => UserId = value; }
        public string? CustomerName { get => UserName; set => UserName = value; }
        public string? DistributionTimestamp { get; set; }
        public string? SessionId { get; set; }
        public string? ClientIp { get; set; }
        public string? DeviceFingerprint { get; set; }
        public string? DeviceUuid { get => DeviceFingerprint; set => DeviceFingerprint = value; }
        public string? ExpiryTimestamp { get; set; }
        public int LeaseHours { get; set; } = 72;
        public bool IsExpired { get; set; }
        public string? SessionAuditSummary { get; set; }
        public string? Platform { get; set; }
        public string? Tier { get; set; }
        public string? EmployeeData { get; set; }
        public string? ManagerData { get; set; }
        public string? AdminData { get; set; }
        public string? Message { get; set; }
        public string? LogoBase64 { get; set; }
        public bool IntegrityVerified { get; set; }
        public int TotalFrames { get; set; }
        public string? ErrorMessage { get; set; }
    }

    /// <summary>Per-recipient output summary produced during batch forensic video generation.</summary>
    public class GeneratedCustomerVideoItem
    {
        public string UserId { get; set; } = string.Empty;
        public string UserName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Department { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public bool HasMultiTier { get; set; } = false;
        public string CustomerId { get => UserId; set => UserId = value; }
        public string CustomerName { get => UserName; set => UserName = value; }
        public string FileName { get; set; } = string.Empty;
        public string? DownloadUrl { get; set; }
        public string VideoBase64 { get; set; } = string.Empty;
        public long FileSizeBytes { get; set; }
        public string? SessionId { get; set; }
        public string? ClientIp { get; set; }
        public string? DeviceFingerprint { get; set; }
        public string? DeviceUuid { get => DeviceFingerprint; set => DeviceFingerprint = value; }
        public string? ExpiryTimestamp { get; set; }
        public bool IsExpired { get; set; }
    }

    /// <summary>Batch DRM export response containing ZIP download URL and generated recipient items.</summary>
    public class VideoForensicBatchResponseDto
    {
        public bool Success { get; set; }
        public int TotalCount { get; set; }
        public bool HasMultiTier { get; set; }
        public string? ZipDownloadUrl { get; set; }
        public string? ZipBase64 { get; set; }
        public string? ZipFileName { get; set; }
        public List<GeneratedCustomerVideoItem> Users { get; set; } = new();
        public List<GeneratedCustomerVideoItem> Customers { get => Users; set => Users = value; }
        public string? ErrorMessage { get; set; }
    }

    /// <summary>Public asset ledger item returned by the distributed asset registry API.</summary>
    public class DistributedAssetItemDto
    {
        public string AssetId { get; set; } = string.Empty;
        public string UserId { get; set; } = string.Empty;
        public string UserName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Department { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string DownloadUrl { get; set; } = string.Empty;
        public long FileSizeBytes { get; set; }
        public string DistributionTimestamp { get; set; } = string.Empty;
        public string SessionId { get; set; } = string.Empty;
        public string ClientIp { get; set; } = string.Empty;
        public string DeviceFingerprint { get; set; } = string.Empty;
        public string DeviceUuid { get => DeviceFingerprint; set => DeviceFingerprint = value; }
        public string ExpiryTimestamp { get; set; } = string.Empty;
        public bool IsExpired { get; set; }
        public bool HasMultiTier { get; set; }
        public string MasterVideoName { get; set; } = string.Empty;
    }

    /// <summary>Envelope for filtered distributed forensic video listings.</summary>
    public class DistributedAssetsListResponseDto
    {
        public bool Success { get; set; }
        public int TotalCount { get; set; }
        public List<DistributedAssetItemDto> Assets { get; set; } = new();
        public string? ErrorMessage { get; set; }
    }

    /// <summary>Video-level PSNR/MSE/SSIM summary and frame comparison list (up to 180 frames).</summary>
    public class VideoCompareResponseDto
    {
        public bool Success { get; set; }
        public string? ErrorMessage { get; set; }
        public double AvgPsnr { get; set; }
        public double AvgMse { get; set; }
        public double Ssim { get; set; }
        public int TotalFrames { get; set; }
        public int WatermarkedFramesCount { get; set; }
        public long TotalModifiedBits { get; set; }
        public double ModifiedPercent { get; set; }
        public string QualityGrade { get; set; } = "A+ (Imperceptible)";
        public List<VideoFrameDiffDto> Frames { get; set; } = new();
    }

    /// <summary>Frame-level PSNR, channel bit deltas, and 40x+55 visual difference heatmap.</summary>
    public class VideoFrameDiffDto
    {
        public int FrameIndex { get; set; }
        public double TimestampSec { get; set; }
        public bool HasWatermark { get; set; }
        public double Psnr { get; set; }
        public double Mse { get; set; }
        public int ModifiedPixels { get; set; }
        public int ModifiedBits { get; set; }
        public int RBitsChanged { get; set; }
        public int GBitsChanged { get; set; }
        public int BBitsChanged { get; set; }
        public string? OrigFrameBase64 { get; set; }
        public string? StegoFrameBase64 { get; set; }
        public string? DiffHeatmapBase64 { get; set; }
    }

    /// <summary>Captured reference PNG frame, video metadata, and cached session identifier.</summary>
    public class VideoFrameExtractDto
    {
        public bool Success { get; set; }
        public string? VideoSessionId { get; set; }
        public string? FrameBase64 { get; set; }
        public string? WebPreviewUrl { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public double Fps { get; set; }
        public double DurationSec { get; set; }
        public int TotalFrames { get; set; }
        public string? ErrorMessage { get; set; }
    }

    /// <summary>Trimmed MP4 clip metadata, cached session ID, and initial ROI reference frame.</summary>
    public class VideoTrimResponseDto
    {
        public bool Success { get; set; }
        public string? VideoSessionId { get; set; }
        public string? TrimmedVideoUrl { get; set; }
        public string? WebPreviewUrl { get; set; }
        public string? FileName { get; set; }
        public long FileSizeBytes { get; set; }
        public string? FrameBase64 { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public double Fps { get; set; }
        public double DurationSec { get; set; }
        public int TotalFrames { get; set; }
        public double TrimStartSec { get; set; }
        public double TrimEndSec { get; set; }
        public string? ErrorMessage { get; set; }
    }

    /// <summary>Multi-frame bottleneck byte budget and LUT capacity scan telemetry.</summary>
    public class VideoCapacityCheckDto
    {
        public bool Success { get; set; }
        public int SingleFrameCapacityBytes { get; set; }
        public int TotalVideoCapacityBytes { get; set; }
        public int EstimatedEmbeddedFrames { get; set; }
        public double RoiCoveragePercent { get; set; }
        public int MinFrameIndex { get; set; }
        public int MaxFrameCapacityBytes { get; set; }
        public int MaxFrameIndex { get; set; }
        public int ValidEmbeddedFrames { get; set; }
        public int SkippedEmptyFrames { get; set; }
        public int ScannedSampleCount { get; set; }
        public bool UsedIntervalScan { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public string? ErrorMessage { get; set; }
    }

    /// <summary>Video secret embedding result with FFV1 download URL, deferred web preview URL, and PSNR stats.</summary>
    public class VideoEmbedSecretResponseDto
    {
        public bool Success { get; set; }
        public string? StegoVideoUrl { get; set; }
        public string? WebPreviewUrl { get; set; }
        public string? VideoBase64 { get; set; }
        public string? FileName { get; set; }
        public double DurationSec { get; set; }
        public int TotalFrames { get; set; }
        public int EmbeddedFrames { get; set; }
        public int PayloadSize { get; set; }
        public int SingleFrameCapacityBytes { get; set; }
        public int TotalVideoCapacityBytes { get; set; }
        public double AvgPsnr { get; set; }
        public bool HasLogo { get; set; }
        public double RoiCoveragePercent { get; set; }
        public bool AudioPreserved { get; set; }
        public bool SourceHasAudio { get; set; }
        public string? AudioCodecInfo { get; set; }
        public string? ErrorMessage { get; set; }
    }

    /// <summary>Blind video extraction result including decrypted payload, optional logo, and detected ROI/matrix.</summary>
    public class VideoExtractSecretResponseDto
    {
        public bool Success { get; set; }
        public string? Message { get; set; }
        public string? LogoBase64 { get; set; }
        public bool HasLogo { get; set; }
        public bool IntegrityVerified { get; set; }
        public int DetectedFrameIndex { get; set; }
        public object? DetectedRoi { get; set; }
        public string? DetectedMatrix { get; set; }
        public string? WebPreviewUrl { get; set; }
        public string? ErrorMessage { get; set; }
    }
}

