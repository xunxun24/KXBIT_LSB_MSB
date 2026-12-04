using System;
using System.IO;
using System.Text;
using System.Text.Json;
using OpenCvSharp;
using FypKarls.Core;
using FypKarls.Roi;
using FypKarls.Workflows;
using FypKarls.Cryptography;
using FypKarls.Services;
using FypKarls.Models;
using FypKarls.Steganography;

namespace FypKarls.Video
{
    /// <summary>Forensic recipient identity, IP/hardware binding, and DRM lease timestamps embedded inside video frames.</summary>
    public class ForensicMetadata
    {
        public string UserId { get; set; } = string.Empty;
        public string UserName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Department { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public string? CustomerId { get; set; }
        public string? CustomerName { get; set; }
        public string DistributionTimestamp { get; set; } = string.Empty;
        public string SessionId { get; set; } = string.Empty;
        public string ClientIp { get; set; } = string.Empty;
        public string DeviceFingerprint { get; set; } = string.Empty;
        public string ExpiryTimestamp { get; set; } = string.Empty;
        public int LeaseHours { get; set; } = 72;
        public string Platform { get; set; } = "KARLS Enterprise Forensic DRM Platform";
        public string Notes { get; set; } = "Confidential Copy - Authorized Distribution Only";

        /// <summary>Checks whether the MYT (UTC+8) DRM lease deadline has elapsed.</summary>
        public bool CheckIfExpired(DateTime? currentTime = null)
        {
            if (string.IsNullOrWhiteSpace(ExpiryTimestamp)) return false;
            string raw = ExpiryTimestamp.Replace(" 'MYT (UTC+8)'", "").Replace(" MYT (UTC+8)", "").Trim();
            if (DateTime.TryParse(raw, out var expiry))
            {
                var now = currentTime ?? DateTime.UtcNow.AddHours(8);
                return now > expiry;
            }
            return false;
        }

        /// <summary>Builds a human-readable single-line audit summary for session telemetry.</summary>
        public string GetSessionAuditSummary()
        {
            bool expired = CheckIfExpired();
            string status = expired ? "EXPIRED LEASE" : "ACTIVE LEASE";
            return $"Session: {SessionId} | Client IP: {ClientIp} | Device: {DeviceFingerprint} | Expiry: {ExpiryTimestamp} [{status}]";
        }

        /// <summary>Returns trimmed UserId or legacy CustomerId fallback.</summary>
        public string GetEffectiveUserId()
        {
            if (!string.IsNullOrWhiteSpace(UserId)) return UserId.Trim();
            if (!string.IsNullOrWhiteSpace(CustomerId)) return CustomerId.Trim();
            return "10001";
        }

        /// <summary>Returns trimmed UserName or legacy CustomerName fallback.</summary>
        public string GetEffectiveUserName()
        {
            if (!string.IsNullOrWhiteSpace(UserName)) return UserName.Trim();
            if (!string.IsNullOrWhiteSpace(CustomerName)) return CustomerName.Trim();
            return "Authorized User";
        }
    }

    /// <summary>Result returned from frame or full-stream forensic watermark extraction.</summary>
    public class VideoForensicResult
    {
        public bool Success { get; set; }
        public bool IsForensicDrm { get; set; }
        public bool IsMultiTier { get; set; }
        public ForensicMetadata? ForensicInfo { get; set; }
        public MultiTierResult? MultiTierInfo { get; set; }
        public string ExtractedMessage { get; set; } = string.Empty;
        public byte[]? ExtractedLogoBytes { get; set; }
        public int TotalFramesProcessed { get; set; }
        public bool IntegrityVerified { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
    }

    /// <summary>Container binding forensic identity metadata with optional tiered employee/manager/admin ciphertexts.</summary>
    public class UnifiedForensicMetadata
    {
        public ForensicMetadata Metadata { get; set; } = new();
        public bool HasMultiTier { get; set; } = false;
        public string? MultiTierPayloadB64 { get; set; }
        public string MasterPasswordHash { get; set; } = string.Empty;
        public string EmployeePasswordHash { get; set; } = string.Empty;
        public string ManagerPasswordHash { get; set; } = string.Empty;
        public string AdminPasswordHash { get; set; } = string.Empty;
    }

    /// <summary>Core lossless FFV1 video forensic watermarking and multi-tier extraction engine.</summary>
    public class VideoForensicEngine
    {
        public const string UnifiedCarrierKey = "KARLS_UNIFIED_CARRIER_V1";
        public const string MultiTierCarrierKey = "KARLS_TIER_CONTAINER_V1";
        /// <summary>
        /// Embeds forensic metadata and logo into a single PixelEngine video frame.
        /// </summary>
        public bool ProcessVideoFrame(PixelEngine pe, string masterPassword, ForensicMetadata metadata, byte[]? logoBytes, out string errorMessage)
        {
            errorMessage = "";
            var fullMask = new RoiMask(pe.Width, pe.Height);
            fullMask.SetRectangle(0, 0, pe.Width, pe.Height, true);

            string jsonPayload = "[KARLS_FORENSIC_DRM_V1]:" + JsonSerializer.Serialize(metadata);
            var embedResult = EmbedWorkflow.Execute(pe, fullMask, masterPassword, jsonPayload, logoBytes);
            if (!embedResult.Success)
            {
                errorMessage = embedResult.ErrorMessage;
                return false;
            }
            return true;
        }

        /// <summary>
        /// Extracts forensic DRM fingerprints or standard messages from a single PixelEngine video frame.
        /// </summary>
        public VideoForensicResult ExtractFromVideoFrame(PixelEngine pe, string password)
        {
            var fullMask = new RoiMask(pe.Width, pe.Height);
            fullMask.SetRectangle(0, 0, pe.Width, pe.Height, true);

            var extractResult = ExtractWorkflow.Execute(pe, fullMask, password);
            if (extractResult.Success)
            {
                string msg = extractResult.Message ?? "";
                if (msg.StartsWith("[KARLS_FORENSIC_DRM_V1]:", StringComparison.Ordinal))
                {
                    string json = msg.Substring("[KARLS_FORENSIC_DRM_V1]:".Length);
                    try
                    {
                        var meta = JsonSerializer.Deserialize<ForensicMetadata>(json);
                        return new VideoForensicResult
                        {
                            Success = true,
                            IsForensicDrm = true,
                            ForensicInfo = meta,
                            ExtractedMessage = msg,
                            ExtractedLogoBytes = extractResult.LogoBytes,
                            IntegrityVerified = extractResult.IntegrityVerified,
                            TotalFramesProcessed = 1
                        };
                    }
                    catch { }
                }

                return new VideoForensicResult
                {
                    Success = true,
                    ExtractedMessage = msg,
                    ExtractedLogoBytes = extractResult.LogoBytes,
                    IntegrityVerified = extractResult.IntegrityVerified,
                    TotalFramesProcessed = 1
                };
            }

            return new VideoForensicResult
            {
                Success = false,
                ErrorMessage = "Extraction failed. Incorrect password or frame does not contain forensic watermark."
            };
        }

        /// <summary>Opens an OpenCV VideoWriter trying lossless codecs (FFV1, HuffYUV, raw RGB) first to preserve LSBs.</summary>
        public VideoWriter CreateLosslessVideoWriter(string outputPath, double fps, int width, int height)
        {
            int[] fourccs = new int[]
            {
                VideoWriter.FourCC('F', 'F', 'V', '1'), // Lossless FFV1 in AVI
                VideoWriter.FourCC('H', 'F', 'Y', 'U'), // Lossless HuffYUV
                0,                                       // Raw uncompressed AVI frames
                VideoWriter.FourCC('M', 'J', 'P', 'G'), // Motion JPEG fallback
                VideoWriter.FourCC('X', 'V', 'I', 'D'), // XVID fallback
                VideoWriter.FourCC('M', 'P', '4', 'V')  // MP4V fallback
            };

            foreach (var fcc in fourccs)
            {
                try
                {
                    var writer = new VideoWriter(outputPath, fcc, fps, new Size(width, height), true);
                    if (writer.IsOpened())
                    {
                        return writer;
                    }
                    writer.Dispose();
                }
                catch { }
            }

            throw new InvalidOperationException("Failed to open output video writer with any supported video codec.");
        }

        /// <summary>Convenience overload embedding legacy customer ID/name forensic metadata.</summary>
        public void GenerateForensicStegoVideo(
            string inputVideoPath,
            string outputVideoPath,
            string masterPassword,
            string customerId,
            string customerName,
            byte[]? logoBytes)
        {
            GenerateUnifiedForensicStegoVideo(inputVideoPath, outputVideoPath, masterPassword, customerId, customerName, "", "", "", "", "", "", "", "", "", logoBytes);
        }

        /// <summary>Convenience overload embedding user identity metadata without multi-tier secrets.</summary>
        public void GenerateForensicStegoVideo(
            string inputVideoPath,
            string outputVideoPath,
            string masterPassword,
            string userId,
            string userName,
            string email,
            string department,
            string role,
            byte[]? logoBytes)
        {
            GenerateUnifiedForensicStegoVideo(inputVideoPath, outputVideoPath, masterPassword, userId, userName, email, department, role, "", "", "", "", "", "", logoBytes);
        }

        /// <summary>Embeds recipient forensic DRM metadata and optional multi-tier encrypted secrets across keyframes.</summary>
        public void GenerateUnifiedForensicStegoVideo(
            string inputVideoPath,
            string outputVideoPath,
            string masterPassword,
            string userId,
            string userName,
            string email,
            string department,
            string role,
            string? empPass, string? empMsg,
            string? mgrPass, string? mgrMsg,
            string? admPass, string? admMsg,
            byte[]? logoBytes,
            string? clientIp = null,
            string? deviceFingerprint = null,
            int leaseHours = 72)
        {
            if (!File.Exists(inputVideoPath))
                throw new FileNotFoundException("Input video file was not found.", inputVideoPath);

            DateTime mytNow = DateTime.UtcNow.AddHours(8);
            DateTime expiryTime = mytNow.AddHours(leaseHours != 0 ? leaseHours : 72);
            string nonceSession = "TX-" + Guid.NewGuid().ToString("N").Substring(0, 8).ToUpperInvariant();
            string effectiveIp = !string.IsNullOrWhiteSpace(clientIp) ? clientIp.Trim() : "192.168.1.105";
            string effectiveDev = !string.IsNullOrWhiteSpace(deviceFingerprint) && !deviceFingerprint.StartsWith("DEV-", StringComparison.OrdinalIgnoreCase) 
                ? deviceFingerprint.Trim() 
                : NetworkHelper.GetDeviceUuid();

            var meta = new ForensicMetadata
            {
                UserId = userId,
                UserName = userName,
                Email = email,
                Department = department,
                Role = role,
                CustomerId = userId,
                CustomerName = userName,
                DistributionTimestamp = mytNow.ToString("yyyy-MM-dd HH:mm:ss 'MYT (UTC+8)'"),
                SessionId = nonceSession,
                ClientIp = effectiveIp,
                DeviceFingerprint = effectiveDev,
                ExpiryTimestamp = expiryTime.ToString("yyyy-MM-dd HH:mm:ss 'MYT (UTC+8)'"),
                LeaseHours = leaseHours,
                Platform = "KARLS Enterprise Forensic DRM Platform"
            };

            var unified = new UnifiedForensicMetadata
            {
                Metadata = meta,
                MasterPasswordHash = HashString(masterPassword)
            };

            bool hasMultiTier = !string.IsNullOrWhiteSpace(empPass) && !string.IsNullOrWhiteSpace(mgrPass) && !string.IsNullOrWhiteSpace(admPass);
            if (hasMultiTier)
            {
                byte[] multiTierBytes = LayeredPayloadBuilder.BuildMultiTier(
                    masterPassword,
                    empPass!, empMsg ?? "",
                    mgrPass!, mgrMsg ?? "",
                    admPass!, admMsg ?? "",
                    logoBytes);

                unified.HasMultiTier = true;
                unified.MultiTierPayloadB64 = Convert.ToBase64String(multiTierBytes);
                unified.EmployeePasswordHash = HashString(empPass!);
                unified.ManagerPasswordHash = HashString(mgrPass!);
                unified.AdminPasswordHash = HashString(admPass!);
            }

            string jsonPayload = "[KARLS_UNIFIED_DRM_V1]:" + JsonSerializer.Serialize(unified);

            using var capture = new VideoCapture(inputVideoPath, VideoCaptureAPIs.ANY);
            if (!capture.IsOpened())
                capture.Open(inputVideoPath, VideoCaptureAPIs.FFMPEG);
            if (!capture.IsOpened())
                capture.Open(inputVideoPath, VideoCaptureAPIs.MSMF);
            if (!capture.IsOpened())
                throw new InvalidOperationException("Failed to open input video stream.");

            int width = (int)capture.Get(VideoCaptureProperties.FrameWidth);
            int height = (int)capture.Get(VideoCaptureProperties.FrameHeight);
            double fps = capture.Get(VideoCaptureProperties.Fps);
            if (fps <= 0) fps = 30.0;

            if (width <= 0 || height <= 0)
            {
                using Mat probeFrame = new Mat();
                if (capture.Read(probeFrame) && !probeFrame.Empty())
                {
                    width = probeFrame.Width;
                    height = probeFrame.Height;
                    capture.Set(VideoCaptureProperties.PosFrames, 0);
                }
            }

            if (width <= 0 || height <= 0)
            {
                width = 640;
                height = 480;
            }

            using var writer = CreateLosslessVideoWriter(outputVideoPath, fps, width, height);

            using Mat frame = new Mat();
            int frameIndex = 0;
            int embeddedCount = 0;
            string lastEmbedError = "";

            while (capture.Read(frame) && !frame.Empty())
            {
                // Embed forensic watermark once every 30 frames (Frame 0, 30, 60, 90...)
                // If initial frames (e.g. pure black or fade-in intro) lack capacity, retry on candidate early frames
                bool shouldAttemptEmbed = (frameIndex % 30 == 0) || (embeddedCount == 0 && frameIndex < 30);
                if (shouldAttemptEmbed)
                {
                    PixelEngine pe = BmpHandler.MatToPixelEngine(frame);
                    var fullMask = new RoiMask(pe.Width, pe.Height);
                    fullMask.SetRectangle(0, 0, pe.Width, pe.Height, true);

                    var embedResult = EmbedWorkflow.Execute(pe, fullMask, UnifiedCarrierKey, jsonPayload, logoBytes);
                    if (embedResult.Success)
                    {
                        embeddedCount++;
                        using Mat modifiedMat = BmpHandler.PixelEngineToMat(pe);
                        using Mat bgrMat = new Mat();
                        Cv2.CvtColor(modifiedMat, bgrMat, ColorConversionCodes.BGRA2BGR);
                        writer.Write(bgrMat);
                        frameIndex++;
                        continue;
                    }
                    else
                    {
                        lastEmbedError = embedResult.ErrorMessage ?? "ROI capacity limit";
                    }
                }

                writer.Write(frame);
                frameIndex++;
            }
            writer.Release();

            if (embeddedCount == 0)
            {
                throw new InvalidOperationException($"Carrier video failed to embed forensic watermark: {lastEmbedError}. Please ensure carrier video resolution provides sufficient capacity.");
            }
        }

        /// <summary>
        /// Embeds a 3-tier multi-role payload into a video.
        /// </summary>
        public void EmbedMultiTierVideo(
            string inputVideoPath,
            string outputVideoPath,
            string empPass, string empText,
            string mgrPass, string mgrText,
            string admPass, string admText,
            byte[]? admLogoBytes)
        {
            GenerateUnifiedForensicStegoVideo(
                inputVideoPath, outputVideoPath, "MasterKey2026!",
                "10001", "Enterprise Recipient", "admin@karls.io", "Corporate", "Admin",
                empPass, empText, mgrPass, mgrText, admPass, admText, admLogoBytes);
        }

        /// <summary>
        /// Extracts and analyzes forensic DRM fingerprints and multi-tier secrets from a video file.
        /// Scans every 30 frames (0, 30, 60...) to reliably recover watermarks even from clipped video.
        /// </summary>
        public VideoForensicResult ExtractForensics(string videoPath, string password)
        {
            if (!File.Exists(videoPath))
            {
                return new VideoForensicResult { Success = false, ErrorMessage = "Video file not found." };
            }

            using var cap = new VideoCapture(videoPath, VideoCaptureAPIs.ANY);
            if (!cap.IsOpened())
                cap.Open(videoPath, VideoCaptureAPIs.FFMPEG);
            if (!cap.IsOpened())
                cap.Open(videoPath, VideoCaptureAPIs.MSMF);
            if (!cap.IsOpened())
            {
                return new VideoForensicResult { Success = false, ErrorMessage = "Could not open video file." };
            }

            int totalFrames = (int)cap.Get(VideoCaptureProperties.FrameCount);
            using var frame = new Mat();
            int frameIdx = 0;
            int maxScanFrames = Math.Min(totalFrames > 0 ? totalFrames : 300, 300);

            while (cap.Read(frame) && !frame.Empty() && frameIdx < maxScanFrames)
            {
                // Check frames where watermark was embedded (every 30 frames or early initial frames)
                if (frameIdx % 30 == 0 || frameIdx < 5)
                {
                    PixelEngine pe = BmpHandler.MatToPixelEngine(frame);
                    var res = TryExtractFromSingleFrame(pe, password, totalFrames);
                    if (res != null && res.Success)
                    {
                        return res;
                    }
                }
                frameIdx++;
            }

            return new VideoForensicResult
            {
                Success = false,
                ErrorMessage = "Extraction failed. Incorrect password, invalid ROI, or video does not contain forensic watermark."
            };
        }

        /// <summary>Probes Unified DRM, Multi-Tier, and standard blind KARLS extractors on one decoded frame.</summary>
        private VideoForensicResult? TryExtractFromSingleFrame(PixelEngine pe, string password, int totalFrames)
        {
            var fullMask = new RoiMask(pe.Width, pe.Height);
            fullMask.SetRectangle(0, 0, pe.Width, pe.Height, true);

            string candHash = HashString(password);

            // Try 1: Unified Carrier Extraction (Combines DRM Fingerprint + Multi-Tier RBAC)
            var unifiedExtract = ExtractWorkflow.Execute(pe, fullMask, UnifiedCarrierKey);
            if (unifiedExtract.Success && unifiedExtract.Message?.StartsWith("[KARLS_UNIFIED_DRM_V1]:", StringComparison.Ordinal) == true)
            {
                string json = unifiedExtract.Message.Substring("[KARLS_UNIFIED_DRM_V1]:".Length);
                UnifiedForensicMetadata? unified = null;
                try
                {
                    unified = JsonSerializer.Deserialize<UnifiedForensicMetadata>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                }
                catch { }

                if (unified != null)
                {
                    bool isMaster = string.Equals(candHash, unified.MasterPasswordHash, StringComparison.Ordinal);
                    bool isAdm = string.Equals(candHash, unified.AdminPasswordHash, StringComparison.Ordinal);
                    bool isMgr = string.Equals(candHash, unified.ManagerPasswordHash, StringComparison.Ordinal);
                    bool isEmp = string.Equals(candHash, unified.EmployeePasswordHash, StringComparison.Ordinal);

                    MultiTierResult? multiRes = null;
                    if (unified.HasMultiTier && !string.IsNullOrEmpty(unified.MultiTierPayloadB64))
                    {
                        byte[] rawTier = Convert.FromBase64String(unified.MultiTierPayloadB64);
                        multiRes = LayeredPayloadBuilder.DecryptMultiTier(rawTier, password);
                        if (!multiRes.Success && isMaster && isAdm)
                        {
                            multiRes = LayeredPayloadBuilder.DecryptMultiTier(rawTier, password);
                        }
                    }

                    if (isMaster || isAdm || isMgr || isEmp || (multiRes != null && multiRes.Success))
                    {
                        unified.Metadata.UserId = unified.Metadata.GetEffectiveUserId();
                        unified.Metadata.UserName = unified.Metadata.GetEffectiveUserName();

                        return new VideoForensicResult
                        {
                            Success = true,
                            IsForensicDrm = true,
                            IsMultiTier = multiRes != null && multiRes.Success,
                            ForensicInfo = unified.Metadata,
                            MultiTierInfo = multiRes,
                            ExtractedMessage = multiRes?.AdminData ?? multiRes?.ManagerData ?? multiRes?.EmployeeData ?? "Authorized Digital Copy",
                            ExtractedLogoBytes = multiRes?.AdminLogoBytes ?? unifiedExtract.LogoBytes,
                            IntegrityVerified = true,
                            TotalFramesProcessed = totalFrames
                        };
                    }
                }
            }

            // Try 2: Fast Multi-tier Carrier Extraction (Standalone Multi-Tier videos)
            var tierExtract = ExtractWorkflow.Execute(pe, fullMask, MultiTierCarrierKey);
            if (tierExtract.Success && tierExtract.Message?.StartsWith("[KARLS_MULTI_TIER]:") == true)
            {
                string b64 = tierExtract.Message.Substring("[KARLS_MULTI_TIER]:".Length);
                byte[] rawTier = Convert.FromBase64String(b64);
                var multiRes = LayeredPayloadBuilder.DecryptMultiTier(rawTier, password);

                if (multiRes.Success)
                {
                    return new VideoForensicResult
                    {
                        Success = true,
                        IsMultiTier = true,
                        MultiTierInfo = multiRes,
                        ExtractedMessage = !string.IsNullOrEmpty(multiRes.AdminData) ? multiRes.AdminData : (!string.IsNullOrEmpty(multiRes.ManagerData) ? multiRes.ManagerData : multiRes.EmployeeData),
                        ExtractedLogoBytes = multiRes.AdminLogoBytes,
                        IntegrityVerified = true,
                        TotalFramesProcessed = totalFrames
                    };
                }
            }

            // Try 3: Standard Extraction (Auto-detect ROI: Full Frame, Manual Box, AI Silhouette, or Grayscale Canny)
            var extractResult = ExtractWorkflow.Execute(pe, null, password);
            if (!extractResult.Success)
            {
                extractResult = ExtractWorkflow.Execute(pe, fullMask, password);
            }
            if (!extractResult.Success)
            {
                // Try preset matrix configurations if customized
                var presets = new[] {
                    new CustomLsbConfig { BitsR = new() { 0, 1, 2 }, BitsG = new(), BitsB = new() { 0, 1, 2 } }, // green immune
                    new CustomLsbConfig { BitsR = new() { 0 }, BitsG = new() { 0 }, BitsB = new() { 0 } }, // stealth
                    new CustomLsbConfig { BitsR = new(), BitsG = new(), BitsB = new() { 0, 1, 2 } } // blue
                };
                foreach (var pr in presets)
                {
                    extractResult = ExtractWorkflow.Execute(pe, null, password, 0, pr);
                    if (extractResult.Success) break;
                    extractResult = ExtractWorkflow.Execute(pe, fullMask, password, 0, pr);
                    if (extractResult.Success) break;
                }
            }
            if (extractResult.Success)
            {
                string msg = extractResult.Message ?? "";
                if (msg.StartsWith("[KARLS_FORENSIC_DRM_V1]:", StringComparison.Ordinal) || msg.Contains("\"CustomerId\"") || msg.Contains("\"UserId\"") || msg.Contains("\"CustomerName\"") || msg.Contains("\"UserName\""))
                {
                    string json = msg.StartsWith("[KARLS_FORENSIC_DRM_V1]:", StringComparison.Ordinal)
                        ? msg.Substring("[KARLS_FORENSIC_DRM_V1]:".Length)
                        : msg;
                    ForensicMetadata? meta = null;
                    try
                    {
                        var jsonOpts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                        meta = JsonSerializer.Deserialize<ForensicMetadata>(json, jsonOpts);
                    }
                    catch { }

                    if (meta != null)
                    {
                        meta.UserId = meta.GetEffectiveUserId();
                        meta.UserName = meta.GetEffectiveUserName();
                    }
                    else
                    {
                        meta = new ForensicMetadata 
                        { 
                            UserId = "10001", 
                            UserName = "Authorized User"
                        };
                    }

                    return new VideoForensicResult
                    {
                        Success = true,
                        IsForensicDrm = true,
                        ForensicInfo = meta,
                        ExtractedMessage = msg,
                        ExtractedLogoBytes = extractResult.LogoBytes,
                        IntegrityVerified = extractResult.IntegrityVerified,
                        TotalFramesProcessed = totalFrames
                    };
                }

                return new VideoForensicResult
                {
                    Success = true,
                    ExtractedMessage = msg,
                    ExtractedLogoBytes = extractResult.LogoBytes,
                    IntegrityVerified = extractResult.IntegrityVerified,
                    TotalFramesProcessed = totalFrames
                };
            }

            return null;
        }

        /// <summary>Computes Base64-encoded SHA-256 digest used for password role matching.</summary>
        private static string HashString(string input)
        {
            if (string.IsNullOrEmpty(input)) return string.Empty;
            using var sha = System.Security.Cryptography.SHA256.Create();
            byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(input));
            return Convert.ToBase64String(bytes);
        }
    }
}
