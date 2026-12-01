using System.Collections.Generic;

namespace FypKarls.Models
{
    public class ForensicCustomerItem
    {
        public string? UserId { get; set; }
        public string? UserName { get; set; }
        public string? Email { get; set; }
        public string? Department { get; set; }
        public string? Role { get; set; }
        public string? CustomerId { get; set; }
        public string? CustomerName { get; set; }
        public string? ClientIp { get; set; }
        public string? DeviceFingerprint { get; set; }

        public string GetEffectiveUserId()
        {
            if (!string.IsNullOrWhiteSpace(UserId)) return UserId.Trim();
            if (!string.IsNullOrWhiteSpace(CustomerId)) return CustomerId.Trim();
            return "10001";
        }

        public string GetEffectiveUserName()
        {
            if (!string.IsNullOrWhiteSpace(UserName)) return UserName.Trim();
            if (!string.IsNullOrWhiteSpace(CustomerName)) return CustomerName.Trim();
            return "Authorized User";
        }
    }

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

    public class DistributedAssetsListResponseDto
    {
        public bool Success { get; set; }
        public int TotalCount { get; set; }
        public List<DistributedAssetItemDto> Assets { get; set; } = new();
        public string? ErrorMessage { get; set; }
    }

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

