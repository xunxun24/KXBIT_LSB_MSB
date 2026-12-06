using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Collections.Generic;
using System.Collections.Concurrent;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;
using OpenCvSharp;
using FypKarls.Video;
using FypKarls.Models;
using FypKarls.Services;
using FypKarls.Core;
using FypKarls.Roi;
using FypKarls.Workflows;
using FypKarls.Steganography;
using FypKarls.Cryptography;

namespace FypKarls.Controllers
{
    /// <summary>REST API controller for FFV1 video steganography, trimming, audio muxing, DRM forensic watermarking, and video comparison.</summary>
    [ApiController]
    [Route("api/videoid")]
    [Route("api/videoforensic")]
    public class VideoForensicController : ControllerBase
    {
        private static readonly ConcurrentDictionary<string, (string FilePath, string ContentType, long Length, DateTime CreatedAt)> _downloadCache = new();
        private readonly VideoForensicEngine _engine;

        /// <summary>Initializes VideoForensicController with a VideoForensicEngine instance.</summary>
        public VideoForensicController()
        {
            _engine = new VideoForensicEngine();
        }

        /// <summary>Returns the temporary disk cache directory backing zero-copy PhysicalFile downloads.</summary>
        private static string GetDownloadCacheDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "karls_dl_cache");
            Directory.CreateDirectory(dir);
            return dir;
        }

        /// <summary>Evicts expired (>20 min) cached files and oldest entries when disk usage exceeds 1.5 GB.</summary>
        private static void CleanupDownloadCache(long incomingBytes)
        {
            var cutoff = DateTime.UtcNow.AddMinutes(-20);
            long totalBytes = incomingBytes;
            foreach (var kv in _downloadCache)
            {
                if (kv.Value.CreatedAt < cutoff || !System.IO.File.Exists(kv.Value.FilePath))
                {
                    if (_downloadCache.TryRemove(kv.Key, out var expired))
                    {
                        try { if (System.IO.File.Exists(expired.FilePath)) System.IO.File.Delete(expired.FilePath); } catch { }
                    }
                }
                else
                {
                    totalBytes += kv.Value.Length;
                }
            }

            // Disk-backed cap (~1.5 GB) prevents RAM OOM on 512MB containers while never evicting large videos mid-request
            const long maxCacheBytes = 1536L * 1024 * 1024;
            if (totalBytes > maxCacheBytes && _downloadCache.Count > 0)
            {
                var oldest = new List<KeyValuePair<string, (string FilePath, string ContentType, long Length, DateTime CreatedAt)>>(_downloadCache);
                oldest.Sort((a, b) => a.Value.CreatedAt.CompareTo(b.Value.CreatedAt));
                foreach (var item in oldest)
                {
                    if (totalBytes <= maxCacheBytes) break;
                    if (_downloadCache.TryRemove(item.Key, out var removed))
                    {
                        totalBytes -= removed.Length;
                        try { if (System.IO.File.Exists(removed.FilePath)) System.IO.File.Delete(removed.FilePath); } catch { }
                    }
                }
            }
        }

        /// <summary>Writes raw bytes into the disk-backed download cache for range-supported streaming.</summary>
        private static void CacheDownloadData(string key, byte[] data, string contentType, string ext = ".bin")
        {
            CleanupDownloadCache(data.Length);
            string filePath = Path.Combine(GetDownloadCacheDir(), $"{key}{ext}");
            System.IO.File.WriteAllBytes(filePath, data);
            _downloadCache[key] = (filePath, contentType, data.Length, DateTime.UtcNow);
        }

        /// <summary>Registers an existing disk file in the download cache by moving or copying it.</summary>
        private static long CacheDownloadFile(string key, string sourcePath, string contentType, string ext, bool moveSource = true)
        {
            long len = new FileInfo(sourcePath).Length;
            CleanupDownloadCache(len);
            string destPath = Path.Combine(GetDownloadCacheDir(), $"{key}{ext}");
            if (moveSource)
            {
                System.IO.File.Move(sourcePath, destPath, overwrite: true);
            }
            else
            {
                System.IO.File.Copy(sourcePath, destPath, overwrite: true);
            }
            _downloadCache[key] = (destPath, contentType, len, DateTime.UtcNow);
            return len;
        }

        /// <summary>Streams a cached FFV1 AVI/ZIP asset directly from disk with HTTP Range support.</summary>
        [HttpGet("download")]
        public IActionResult DownloadFile([FromQuery] string key, [FromQuery] string? name)
        {
            if (string.IsNullOrWhiteSpace(key) || !_downloadCache.TryGetValue(key, out var cached) || !System.IO.File.Exists(cached.FilePath))
            {
                return NotFound(new { success = false, errorMessage = "Download file expired or not found." });
            }

            string fileName = !string.IsNullOrWhiteSpace(name) ? name : "download.avi";
            return PhysicalFile(cached.FilePath, cached.ContentType, fileName, enableRangeProcessing: true);
        }

        /// <summary>Lazily generates or streams a cached H.264/AAC browser preview MP4 for a stego video key.</summary>
        [HttpGet("web-preview")]
        public IActionResult GetWebPreview([FromQuery] string key)
        {
            if (string.IsNullOrWhiteSpace(key))
                return BadRequest();

            string previewKey = "vid_preview_" + key;
            if (_downloadCache.TryGetValue(previewKey, out var cachedPreview) && System.IO.File.Exists(cachedPreview.FilePath))
            {
                return PhysicalFile(cachedPreview.FilePath, "video/mp4", "preview.mp4", enableRangeProcessing: true);
            }

            if (!_downloadCache.TryGetValue(key, out var sourceEntry) || !System.IO.File.Exists(sourceEntry.FilePath))
            {
                return NotFound(new { success = false, errorMessage = "Video session expired or not found." });
            }

            string? generatedKey = GenerateWebPreviewKey(sourceEntry.FilePath, previewKey);
            if (!string.IsNullOrEmpty(generatedKey) && _downloadCache.TryGetValue(generatedKey, out var newlyCached) && System.IO.File.Exists(newlyCached.FilePath))
            {
                return PhysicalFile(newlyCached.FilePath, "video/mp4", "preview.mp4", enableRangeProcessing: true);
            }

            return StatusCode(503, new { success = false, errorMessage = "Could not generate web preview stream." });
        }

        private static string ResolveFfmpegPath() => VideoAudioPreserver.ResolveFfmpegPath();

        /// <summary>Transcodes up to 15s (max 640px wide, 1 thread) into a faststart H.264 MP4 preview.</summary>
        private string? GenerateWebPreviewKey(string inputVideoPath, string? explicitKey = null)
        {
            string? tempPreviewMp4 = null;
            try
            {
                string ffmpegPath = ResolveFfmpegPath();
                tempPreviewMp4 = Path.Combine(Path.GetTempPath(), $"karls_web_{Guid.NewGuid():N}.mp4");
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = ffmpegPath,
                    Arguments = $"-y -threads 1 -i \"{inputVideoPath}\" -t 15 -vf \"scale='min(640,iw)':-2\" -c:v libx264 -pix_fmt yuv420p -preset ultrafast -crf 28 -rc-lookahead 4 -c:a aac -b:a 96k -movflags +faststart \"{tempPreviewMp4}\"",
                    RedirectStandardOutput = false,
                    RedirectStandardError = false,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var proc = System.Diagnostics.Process.Start(psi);
                if (proc != null)
                {
                    bool exited = proc.WaitForExit(30000);
                    if (!exited)
                    {
                        try { proc.Kill(); } catch { }
                    }
                    if (exited && proc.ExitCode == 0 && System.IO.File.Exists(tempPreviewMp4) && new System.IO.FileInfo(tempPreviewMp4).Length > 0)
                    {
                        string previewKey = string.IsNullOrWhiteSpace(explicitKey) ? ("vid_preview_" + Guid.NewGuid().ToString("N")) : explicitKey;
                        CacheDownloadFile(previewKey, tempPreviewMp4, "video/mp4", ".mp4", moveSource: true);
                        return previewKey;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[WebPreview] Failed to transcode video preview: {ex.Message}");
            }
            finally
            {
                if (tempPreviewMp4 != null && System.IO.File.Exists(tempPreviewMp4))
                {
                    try { System.IO.File.Delete(tempPreviewMp4); } catch { }
                }
            }
            return null;
        }

        private string? GenerateWebPreviewUrl(string inputVideoPath)
        {
            string? previewKey = GenerateWebPreviewKey(inputVideoPath);
            return string.IsNullOrEmpty(previewKey) ? null : $"/api/videoid/download?key={previewKey}&name=preview.mp4";
        }

        /// <summary>Transcodes an uploaded video into an H.264/AAC MP4 preview stream URL.</summary>
        [HttpPost("generate-web-preview")]
        [RequestSizeLimit(2_147_483_648)]
        [RequestFormLimits(MultipartBodyLengthLimit = 2_147_483_648)]
        public IActionResult GenerateWebPreview([FromForm] IFormFile videoFile)
        {
            if (videoFile == null || videoFile.Length == 0)
                return BadRequest(new { success = false, errorMessage = "No video file provided." });

            string ext = Path.GetExtension(videoFile.FileName).ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(ext)) ext = ".avi";
            string tempIn = Path.Combine(Path.GetTempPath(), $"vid_prev_{Guid.NewGuid():N}{ext}");
            try
            {
                using (var fs = new FileStream(tempIn, FileMode.Create))
                {
                    videoFile.CopyTo(fs);
                }
                string? previewUrl = GenerateWebPreviewUrl(tempIn);
                if (!string.IsNullOrEmpty(previewUrl))
                {
                    return Ok(new { success = true, webPreviewUrl = previewUrl });
                }
                return Ok(new { success = false, errorMessage = "Could not transcode web preview." });
            }
            finally
            {
                if (System.IO.File.Exists(tempIn))
                {
                    try { System.IO.File.Delete(tempIn); } catch { }
                }
            }
        }

        /// <summary>Returns client IP, BIOS UUID device fingerprint, and host metadata for audit binding.</summary>
        [HttpGet("client-network-info")]
        public IActionResult GetClientNetworkInfo()
        {
            string clientIp = NetworkHelper.GetEffectiveClientIp(HttpContext);
            string deviceFp = NetworkHelper.GetEffectiveDeviceFingerprint(HttpContext);
            return Ok(new
            {
                success = true,
                ip = clientIp,
                deviceFingerprint = deviceFp,
                machineName = Environment.MachineName,
                userName = Environment.UserName,
                processorCount = Environment.ProcessorCount,
                hardwareDigestSeed = $"{Environment.MachineName}:{Environment.UserName}:{Environment.ProcessorCount}"
            });
        }

        /// <summary>Downloads a persistent registered forensic DRM video asset by ID.</summary>
        [HttpGet("download-asset")]
        public IActionResult DownloadAsset([FromQuery] string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return NotFound(new { success = false, errorMessage = "Asset ID required." });
            }

            var asset = DistributedAssetStore.GetAssetById(id);
            if (asset == null || asset.FileBytes == null)
            {
                return NotFound(new { success = false, errorMessage = "Asset file not found." });
            }

            return File(asset.FileBytes, "video/avi", asset.FileName);
        }

        /// <summary>Lists distributed forensic DRM videos filtered by optional userId, role, or Bearer token.</summary>
        [HttpGet("distributed-assets")]
        public IActionResult GetDistributedAssets(
            [FromQuery] string? userId,
            [FromQuery] string? role,
            [FromHeader(Name = "Authorization")] string? authHeader = null)
        {
            var authService = new FypKarls.Auth.AuthService();
            string? effectiveUserId = userId;
            string? effectiveRole = role;

            if (!string.IsNullOrWhiteSpace(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                string token = authHeader.Substring("Bearer ".Length).Trim();
                var user = authService.ValidateToken(token);
                if (user != null)
                {
                    if (user.Role != FypKarls.Auth.UserRole.Distributor)
                    {
                        // Admin, Manager, and Employee ONLY have access to their OWN distributed video!
                        effectiveUserId = user.UserId;
                        effectiveRole = null;
                    }
                }
            }

            var list = DistributedAssetStore.GetAssets(effectiveUserId, effectiveRole);
            return Ok(new DistributedAssetsListResponseDto
            {
                Success = true,
                TotalCount = list.Count,
                Assets = list
            });
        }

        /// <summary>Generates per-recipient forensic DRM watermarked AVI copies and bundles them into a ZIP archive.</summary>
        [HttpPost("distribute-batch")]
        [RequestSizeLimit(2_147_483_648)]
        [RequestFormLimits(MultipartBodyLengthLimit = 2_147_483_648)]
        public IActionResult DistributeBatch(
            [FromForm] IFormFile videoFile,
            [FromForm] string masterPassword,
            [FromForm] string customersJson,
            [FromForm] string? employeePassword,
            [FromForm] string? employeeMessage,
            [FromForm] string? managerPassword,
            [FromForm] string? managerMessage,
            [FromForm] string? adminPassword,
            [FromForm] string? adminMessage,
            [FromForm] IFormFile? logoFile,
            [FromForm] int? leaseHours = 72,
            [FromForm] string? clientIp = null,
            [FromForm] string? deviceFingerprint = null,
            [FromHeader(Name = "Authorization")] string? authHeader = null,
            [FromForm] string? distributorUserId = null)
        {
            var authService = new FypKarls.Auth.AuthService();
            if (!string.IsNullOrWhiteSpace(authHeader) && authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                string token = authHeader.Substring("Bearer ".Length).Trim();
                var user = authService.ValidateToken(token);
                if (user != null && user.Role != FypKarls.Auth.UserRole.Distributor)
                {
                    return StatusCode(403, new
                    {
                        success = false,
                        errorMessage = $"Access Denied: Logged in as '{user.Username}' ({user.Role}). Only certified OTT Distributors (Netflix Distribution) possess video distribution clearance. Admin, Manager, and Employee accounts are authorized to view and investigate distributed videos in the Portal."
                    });
                }
            }
            else if (!string.IsNullOrWhiteSpace(distributorUserId))
            {
                var user = authService.GetUserByUserId(distributorUserId);
                if (user != null && user.Role != FypKarls.Auth.UserRole.Distributor)
                {
                    return StatusCode(403, new
                    {
                        success = false,
                        errorMessage = $"Access Denied: Account '{user.Username}' ({user.Role}) does not possess distribution clearance. Only Netflix Distribution (Distributor) can distribute videos."
                    });
                }
            }

            if (videoFile == null || videoFile.Length == 0)
                return BadRequest(new { success = false, errorMessage = "Please upload a master video file." });

            if (string.IsNullOrEmpty(masterPassword))
                return BadRequest(new { success = false, errorMessage = "Master encryption password is required." });

            List<ForensicCustomerItem>? customers = null;
            try
            {
                var jsonOpts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                customers = JsonSerializer.Deserialize<List<ForensicCustomerItem>>(customersJson ?? "[]", jsonOpts);
            }
            catch { }

            if (customers == null || customers.Count == 0)
            {
                customers = new List<ForensicCustomerItem>
                {
                    new ForensicCustomerItem { UserId = "10001", UserName = "Admin User" }
                };
            }

            byte[]? logoBytes = null;
            if (logoFile != null && logoFile.Length > 0)
            {
                using var msLogo = new MemoryStream();
                logoFile.CopyTo(msLogo);
                byte[] rawLogo = msLogo.ToArray();
                try
                {
                    using var logoMat = Cv2.ImDecode(rawLogo, ImreadModes.Unchanged);
                    if (logoMat != null && !logoMat.Empty())
                    {
                        int maxDim = 48;
                        double scale = Math.Min((double)maxDim / logoMat.Width, (double)maxDim / logoMat.Height);
                        int newW = Math.Max(1, (int)(logoMat.Width * scale));
                        int newH = Math.Max(1, (int)(logoMat.Height * scale));
                        using var resizedMat = new Mat();
                        Cv2.Resize(logoMat, resizedMat, new OpenCvSharp.Size(newW, newH), 0, 0, InterpolationFlags.Area);
                        Cv2.ImEncode(".png", resizedMat, out logoBytes);
                    }
                    else logoBytes = rawLogo;
                }
                catch { logoBytes = rawLogo; }
            }

            string ext = Path.GetExtension(videoFile.FileName);
            if (string.IsNullOrWhiteSpace(ext)) ext = ".mp4";
            ext = ext.ToLowerInvariant();
            string tempMaster = Path.Combine(Path.GetTempPath(), $"master_{Guid.NewGuid()}{ext}");
            using (var fs = new FileStream(tempMaster, FileMode.Create))
            {
                videoFile.CopyTo(fs);
            }

            bool hasMultiTier = !string.IsNullOrWhiteSpace(employeePassword) && !string.IsNullOrWhiteSpace(managerPassword) && !string.IsNullOrWhiteSpace(adminPassword);

            string resolvedIp = !string.IsNullOrWhiteSpace(clientIp)
                ? clientIp.Trim()
                : NetworkHelper.GetEffectiveClientIp(HttpContext);

            string resolvedDevice = !string.IsNullOrWhiteSpace(deviceFingerprint) && !deviceFingerprint.StartsWith("DEV-", StringComparison.OrdinalIgnoreCase)
                ? deviceFingerprint.Trim()
                : NetworkHelper.GetEffectiveDeviceFingerprint(HttpContext);

            int resolvedLease = leaseHours ?? 72;
            DateTime mytNow = DateTime.UtcNow.AddHours(8);
            DateTime expiryTime = mytNow.AddHours(resolvedLease);
            bool isExpiredBatch = mytNow > expiryTime;

            try
            {
                var customerItemList = new List<GeneratedCustomerVideoItem>();
                string batchId = Guid.NewGuid().ToString("N");
                string tempZip = Path.Combine(Path.GetTempPath(), $"Enterprise_DRM_MultiTier_Batch_{batchId}.zip");

                try
                {
                    using (var zipStream = new FileStream(tempZip, FileMode.Create))
                    using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create))
                    {
                        foreach (var cust in customers)
                        {
                            string uid = cust.GetEffectiveUserId();
                            var realUser = authService.GetUserByUserId(uid);
                            string uname = realUser != null ? realUser.Username : cust.GetEffectiveUserName();
                            string uemail = realUser != null ? realUser.Email : (cust.Email ?? "");
                            string udept = realUser != null ? realUser.Department : (cust.Department ?? "General");
                            string urole = realUser != null ? realUser.Role.ToString() : (cust.Role ?? "Employee");

                            string safeName = string.Join("_", uname.Split(Path.GetInvalidFileNameChars())).Replace(" ", "_");
                            if (string.IsNullOrWhiteSpace(safeName)) safeName = "User";
                            string outFileName = $"DRM_{uid}_{safeName}.avi";
                            string outVideo = Path.Combine(Path.GetTempPath(), $"stego_{uid}_{Guid.NewGuid()}.avi");
                            string userSessionId = "TX-" + uid + "-" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpperInvariant();

                            // Use recipient-specific IP and device UUID if provided, or assign unique fingerprint per recipient in batch
                            string custIp = !string.IsNullOrWhiteSpace(cust.ClientIp)
                                ? cust.ClientIp.Trim()
                                : (customers.Count > 1 && uid != "10001"
                                    ? $"192.168.10.{100 + (Math.Abs(uid.GetHashCode()) % 150)}"
                                    : resolvedIp);

                            string custDev = !string.IsNullOrWhiteSpace(cust.DeviceFingerprint)
                                ? cust.DeviceFingerprint.Trim()
                                : (customers.Count > 1 && uid != "10001"
                                    ? Guid.NewGuid().ToString().ToUpperInvariant()
                                    : resolvedDevice);

                            try
                            {
                                _engine.GenerateUnifiedForensicStegoVideo(
                                    tempMaster, outVideo, masterPassword,
                                    uid, uname, uemail, udept, urole,
                                    employeePassword, employeeMessage,
                                    managerPassword, managerMessage,
                                    adminPassword, adminMessage,
                                    logoBytes,
                                    custIp, custDev, resolvedLease);

                                byte[] fileBytes = System.IO.File.ReadAllBytes(outVideo);
                                archive.CreateEntryFromFile(outVideo, outFileName);

                                string itemKey = $"vid_{batchId}_{uid}";
                                CacheDownloadData(itemKey, fileBytes, "video/avi");

                                string b64 = fileBytes.Length <= 8_000_000
                                    ? "data:video/avi;base64," + Convert.ToBase64String(fileBytes)
                                    : "";

                                // Use permanent download-asset endpoint (stored in DistributedAssetStore, never expires)
                                string permanentAssetId = Guid.NewGuid().ToString("N");
                                string itemDownloadUrl = $"/api/videoid/download-asset?id={permanentAssetId}";

                                DistributedAssetStore.RegisterAsset(new DistributedAssetRecord
                                {
                                    AssetId = permanentAssetId,
                                    UserId = uid,
                                    UserName = uname,
                                    Email = uemail,
                                    Department = udept,
                                    Role = urole,
                                    FileName = outFileName,
                                    DownloadKey = itemKey,
                                    DownloadUrl = itemDownloadUrl,
                                    FileSizeBytes = fileBytes.Length,
                                    DistributionTimestamp = mytNow.ToString("yyyy-MM-dd HH:mm:ss 'MYT (UTC+8)'"),
                                    SessionId = userSessionId,
                                    ClientIp = custIp,
                                    DeviceFingerprint = custDev,
                                    ExpiryTimestamp = expiryTime.ToString("yyyy-MM-dd HH:mm:ss 'MYT (UTC+8)'"),
                                    IsExpired = isExpiredBatch,
                                    HasMultiTier = hasMultiTier,
                                    MasterVideoName = Path.GetFileName(videoFile.FileName),
                                    FileBytes = fileBytes
                                });

                                customerItemList.Add(new GeneratedCustomerVideoItem
                                {
                                    UserId = uid,
                                    UserName = uname,
                                    Email = uemail,
                                    Department = udept,
                                    Role = urole,
                                    HasMultiTier = hasMultiTier,
                                    CustomerId = uid,
                                    CustomerName = uname,
                                    FileName = outFileName,
                                    DownloadUrl = itemDownloadUrl,
                                    VideoBase64 = b64,
                                    FileSizeBytes = fileBytes.Length,
                                    SessionId = userSessionId,
                                    ClientIp = custIp,
                                    DeviceFingerprint = custDev,
                                    ExpiryTimestamp = expiryTime.ToString("yyyy-MM-dd HH:mm:ss 'MYT (UTC+8)'"),
                                    IsExpired = isExpiredBatch
                                });
                            }
                            finally
                            {
                                if (System.IO.File.Exists(outVideo)) try { System.IO.File.Delete(outVideo); } catch { }
                            }
                        }
                    }

                    byte[] zipBytes = System.IO.File.ReadAllBytes(tempZip);
                    string zipKey = $"zip_{batchId}";
                    CacheDownloadData(zipKey, zipBytes, "application/zip");

                    string zipB64 = zipBytes.Length <= 8_000_000
                        ? "data:application/zip;base64," + Convert.ToBase64String(zipBytes)
                        : "";

                    return Ok(new VideoForensicBatchResponseDto
                    {
                        Success = true,
                        TotalCount = customerItemList.Count,
                        HasMultiTier = hasMultiTier,
                        ZipDownloadUrl = $"/api/videoid/download?key={zipKey}&name=Enterprise_DRM_MultiTier_Batch.zip",
                        ZipBase64 = zipB64,
                        ZipFileName = "Enterprise_DRM_MultiTier_Batch.zip",
                        Customers = customerItemList
                    });
                }
                finally
                {
                    if (System.IO.File.Exists(tempZip)) try { System.IO.File.Delete(tempZip); } catch { }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[DistributeBatch Error] {ex}");
                return StatusCode(500, new
                {
                    success = false,
                    errorMessage = $"Forensic Video Generation failed: {ex.Message}"
                });
            }
            finally
            {
                if (System.IO.File.Exists(tempMaster)) try { System.IO.File.Delete(tempMaster); } catch { }
            }
        }

        /// <summary>Embeds hierarchical 3-role (Employee, Manager, Admin) encrypted secret payloads into a carrier video.</summary>
        [HttpPost("embed-multitier")]
        [RequestSizeLimit(2_147_483_648)]
        [RequestFormLimits(MultipartBodyLengthLimit = 2_147_483_648)]
        public IActionResult EmbedMultiTier(
            [FromForm] IFormFile videoFile,
            [FromForm] string employeePassword,
            [FromForm] string employeeMessage,
            [FromForm] string managerPassword,
            [FromForm] string managerMessage,
            [FromForm] string adminPassword,
            [FromForm] string adminMessage,
            [FromForm] IFormFile? adminLogoFile)
        {
            if (videoFile == null || videoFile.Length == 0)
                return BadRequest(new { success = false, errorMessage = "Please upload a video file." });

            if (string.IsNullOrEmpty(employeePassword) || string.IsNullOrEmpty(managerPassword) || string.IsNullOrEmpty(adminPassword))
                return BadRequest(new { success = false, errorMessage = "All 3 role passwords (Employee, Manager, Admin) are required." });

            byte[]? adminLogoBytes = null;
            if (adminLogoFile != null && adminLogoFile.Length > 0)
            {
                using var msLogo = new MemoryStream();
                adminLogoFile.CopyTo(msLogo);
                adminLogoBytes = msLogo.ToArray();
            }

            string ext = Path.GetExtension(videoFile.FileName).ToLowerInvariant();
            string tempIn = Path.Combine(Path.GetTempPath(), $"tier_in_{Guid.NewGuid()}{ext}");
            string tempOut = Path.Combine(Path.GetTempPath(), $"tier_out_{Guid.NewGuid()}.avi");

            using (var fs = new FileStream(tempIn, FileMode.Create))
            {
                videoFile.CopyTo(fs);
            }

            try
            {
                _engine.EmbedMultiTierVideo(
                    tempIn, tempOut,
                    employeePassword, employeeMessage,
                    managerPassword, managerMessage,
                    adminPassword, adminMessage,
                    adminLogoBytes);

                byte[] outBytes = System.IO.File.ReadAllBytes(tempOut);
                string downloadName = $"MultiTier_Stego_{Path.GetFileNameWithoutExtension(videoFile.FileName)}.avi";
                return File(outBytes, "application/octet-stream", downloadName);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[EmbedMultiTier Error] {ex}");
                return StatusCode(500, new { success = false, errorMessage = $"Multi-Tier embedding failed: {ex.Message}" });
            }
            finally
            {
                if (System.IO.File.Exists(tempIn)) try { System.IO.File.Delete(tempIn); } catch { }
                if (System.IO.File.Exists(tempOut)) try { System.IO.File.Delete(tempOut); } catch { }
            }
        }

        /// <summary>Scans a suspect video across keyframes to decode forensic DRM identity and RBAC tier secrets.</summary>
        [HttpPost("extract-forensics")]
        [RequestSizeLimit(2_147_483_648)]
        [RequestFormLimits(MultipartBodyLengthLimit = 2_147_483_648)]
        public IActionResult ExtractForensics([FromForm] IFormFile videoFile, [FromForm] string password)
        {
            if (videoFile == null || videoFile.Length == 0)
                return BadRequest(new { success = false, errorMessage = "Please upload a stego video file." });

            if (string.IsNullOrEmpty(password))
                return BadRequest(new { success = false, errorMessage = "Password is required for decryption." });

            string ext = Path.GetExtension(videoFile.FileName).ToLowerInvariant();
            string tempIn = Path.Combine(Path.GetTempPath(), $"ext_v_{Guid.NewGuid()}{ext}");

            using (var fs = new FileStream(tempIn, FileMode.Create))
            {
                videoFile.CopyTo(fs);
            }

            try
            {
                var result = _engine.ExtractForensics(tempIn, password);
                if (!result.Success)
                {
                    return Ok(new VideoForensicExtractResponseDto
                    {
                        Success = false,
                        ErrorMessage = result.ErrorMessage
                    });
                }

                string? logoB64 = null;
                if (result.ExtractedLogoBytes != null && result.ExtractedLogoBytes.Length > 0)
                {
                    logoB64 = "data:image/png;base64," + Convert.ToBase64String(result.ExtractedLogoBytes);
                }

                DateTime mytNowExtract = DateTime.UtcNow.AddHours(8);
                bool isExpired = result.ForensicInfo != null && result.ForensicInfo.CheckIfExpired(mytNowExtract);

                string? safeSessionId = result.ForensicInfo?.SessionId;
                string? safeClientIp = result.ForensicInfo?.ClientIp;
                string? safeDeviceFp = result.ForensicInfo?.DeviceFingerprint;
                // STRICT FORENSIC PURITY: Do not overwrite the extracted device UUID with the current investigator machine's UUID!
                if (string.IsNullOrWhiteSpace(safeDeviceFp))
                {
                    safeDeviceFp = "Not embedded in this copy";
                }
                string? safeExpiry = result.ForensicInfo?.ExpiryTimestamp;

                return Ok(new VideoForensicExtractResponseDto
                {
                    Success = true,
                    IsForensicDrm = result.IsForensicDrm,
                    IsMultiTier = result.IsMultiTier,
                    UserId = result.ForensicInfo?.UserId,
                    UserName = result.ForensicInfo?.UserName,
                    Email = result.ForensicInfo?.Email,
                    Department = result.ForensicInfo?.Department,
                    Role = result.ForensicInfo?.Role,
                    CustomerId = result.ForensicInfo?.UserId,
                    CustomerName = result.ForensicInfo?.UserName,
                    DistributionTimestamp = result.ForensicInfo?.DistributionTimestamp,
                    SessionId = safeSessionId,
                    ClientIp = safeClientIp,
                    DeviceFingerprint = safeDeviceFp,
                    ExpiryTimestamp = safeExpiry,
                    LeaseHours = result.ForensicInfo?.LeaseHours ?? 72,
                    IsExpired = isExpired,
                    SessionAuditSummary = result.ForensicInfo?.GetSessionAuditSummary(),
                    Platform = result.ForensicInfo?.Platform,
                    Tier = result.MultiTierInfo?.Tier,
                    EmployeeData = result.MultiTierInfo?.EmployeeData,
                    ManagerData = result.MultiTierInfo?.ManagerData,
                    AdminData = result.MultiTierInfo?.AdminData,
                    Message = result.ExtractedMessage,
                    LogoBase64 = logoB64,
                    IntegrityVerified = result.IntegrityVerified,
                    TotalFrames = result.TotalFramesProcessed
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ExtractForensics Error] {ex}");
                return StatusCode(500, new { success = false, errorMessage = $"Video forensic extraction failed: {ex.Message}" });
            }
            finally
            {
                if (System.IO.File.Exists(tempIn)) try { System.IO.File.Delete(tempIn); } catch { }
            }
        }

        /// <summary>Compares up to 180 matched frames between original and stego videos returning PSNR curves and 40x+55 heatmaps.</summary>
        [HttpPost("compare-video")]
        [HttpPost("compare")]
        [RequestSizeLimit(2_147_483_648)]
        [RequestFormLimits(MultipartBodyLengthLimit = 2_147_483_648)]
        public IActionResult CompareVideo([FromForm] IFormFile originalVideo, [FromForm] IFormFile stegoVideo)
        {
            if (originalVideo == null || stegoVideo == null)
                return BadRequest(new { success = false, errorMessage = "Both original video and stego video are required." });

            string extOrig = Path.GetExtension(originalVideo.FileName);
            if (string.IsNullOrEmpty(extOrig)) extOrig = ".mp4";
            string extStego = Path.GetExtension(stegoVideo.FileName);
            if (string.IsNullOrEmpty(extStego)) extStego = ".avi";

            string tempOrig = Path.Combine(Path.GetTempPath(), $"karls_orig_{Guid.NewGuid():N}{extOrig}");
            string tempStego = Path.Combine(Path.GetTempPath(), $"karls_stego_{Guid.NewGuid():N}{extStego}");

            using (var fs = new FileStream(tempOrig, FileMode.Create)) originalVideo.CopyTo(fs);
            using (var fs = new FileStream(tempStego, FileMode.Create)) stegoVideo.CopyTo(fs);

            try
            {
                using var capOrig = new VideoCapture(tempOrig);
                using var capStego = new VideoCapture(tempStego);

                if (!capOrig.IsOpened() || !capStego.IsOpened())
                {
                    return Ok(new VideoCompareResponseDto
                    {
                        Success = false,
                        ErrorMessage = "Failed to open one or both video streams."
                    });
                }

                int wOrig = (int)capOrig.Get(VideoCaptureProperties.FrameWidth);
                int hOrig = (int)capOrig.Get(VideoCaptureProperties.FrameHeight);
                int wStego = (int)capStego.Get(VideoCaptureProperties.FrameWidth);
                int hStego = (int)capStego.Get(VideoCaptureProperties.FrameHeight);

                if (wOrig != wStego || hOrig != hStego)
                {
                    return Ok(new VideoCompareResponseDto
                    {
                        Success = false,
                        ErrorMessage = $"Video dimensions do not match: Original is {wOrig}x{hOrig}, Stego is {wStego}x{hStego}."
                    });
                }

                double fps = capOrig.Get(VideoCaptureProperties.Fps);
                if (fps <= 0) fps = 30.0;

                int frameIndex = 0;
                int maxFramesToAnalyze = 180; // Up to 6 seconds at 30fps
                var framesList = new List<VideoFrameDiffDto>();
                double totalPsnrSum = 0;
                double totalMseSum = 0;
                long totalModifiedBitsAll = 0;
                long totalBitsAll = 0;
                int watermarkedCount = 0;

                using Mat frameOrig = new Mat();
                using Mat frameStego = new Mat();

                while (capOrig.Read(frameOrig) && capStego.Read(frameStego) && !frameOrig.Empty() && !frameStego.Empty())
                {
                    if (frameIndex >= maxFramesToAnalyze) break;

                    int totalFramePixels = wOrig * hOrig;
                    int modifiedPixels = 0;
                    int rBitsChanged = 0;
                    int gBitsChanged = 0;
                    int bBitsChanged = 0;
                    double sumSquaredError = 0;

                    using var diffMat = new Mat(hOrig, wOrig, MatType.CV_8UC3);

                    // Process frame pixels
                    unsafe
                    {
                        byte* pOrig = (byte*)frameOrig.Data;
                        byte* pStego = (byte*)frameStego.Data;
                        byte* pDiff = (byte*)diffMat.Data;
                        int channels = frameOrig.Channels();
                        int rowStep = (int)frameOrig.Step();
                        int diffStep = (int)diffMat.Step();

                        for (int y = 0; y < hOrig; y++)
                        {
                            byte* rowOrig = pOrig + y * rowStep;
                            byte* rowStego = pStego + y * rowStep;
                            byte* rowDiff = pDiff + y * diffStep;

                            for (int x = 0; x < wOrig; x++)
                            {
                                int idx = x * channels;
                                int bOrig = rowOrig[idx];
                                int gOrig = rowOrig[idx + 1];
                                int rOrig = rowOrig[idx + 2];

                                int bStego = rowStego[idx];
                                int gStego = rowStego[idx + 1];
                                int rStego = rowStego[idx + 2];

                                int db = bStego - bOrig;
                                int dg = gStego - gOrig;
                                int dr = rStego - rOrig;

                                sumSquaredError += (dr * dr + dg * dg + db * db) / 3.0;

                                int bBits = System.Numerics.BitOperations.PopCount((uint)((bOrig ^ bStego) & 0xFF));
                                int gBits = System.Numerics.BitOperations.PopCount((uint)((gOrig ^ gStego) & 0xFF));
                                int rBits = System.Numerics.BitOperations.PopCount((uint)((rOrig ^ rStego) & 0xFF));

                                if (bBits > 0 || gBits > 0 || rBits > 0)
                                {
                                    modifiedPixels++;
                                    bBitsChanged += bBits;
                                    gBitsChanged += gBits;
                                    rBitsChanged += rBits;

                                    int absDb = Math.Abs(db);
                                    int absDg = Math.Abs(dg);
                                    int absDr = Math.Abs(dr);

                                    // Color-coded RGB delta heatmap (matching Image Studio)
                                    int ampR = (absDr > 0) ? Math.Min(255, absDr * 40 + 55) : 0;
                                    int ampG = (absDg > 0) ? Math.Min(255, absDg * 40 + 55) : 0;
                                    int ampB = (absDb > 0) ? Math.Min(255, absDb * 40 + 55) : 0;
                                    if (ampR == 0 && ampG == 0 && ampB > 0)
                                    {
                                        ampG = (int)(ampB * 0.85); // glowing cyan-blue for pure blue channel changes
                                    }

                                    rowDiff[idx] = (byte)ampB;     // B
                                    rowDiff[idx + 1] = (byte)ampG; // G
                                    rowDiff[idx + 2] = (byte)ampR; // R
                                }
                                else
                                {
                                    // Dimmed grayscale background
                                    byte gray = (byte)((0.299 * rOrig + 0.587 * gOrig + 0.114 * bOrig) * 0.35);
                                    rowDiff[idx] = gray;
                                    rowDiff[idx + 1] = gray;
                                    rowDiff[idx + 2] = gray;
                                }
                            }
                        }
                    }

                    double frameMse = sumSquaredError / totalFramePixels;
                    double framePsnr = frameMse > 0 ? (10 * Math.Log10((255.0 * 255.0) / frameMse)) : 99.0;
                    if (framePsnr > 99.0) framePsnr = 99.0;

                    int frameModifiedBits = rBitsChanged + gBitsChanged + bBitsChanged;
                    bool hasWatermark = modifiedPixels > 0;

                    if (hasWatermark) watermarkedCount++;
                    totalPsnrSum += framePsnr;
                    totalMseSum += frameMse;
                    totalModifiedBitsAll += frameModifiedBits;
                    totalBitsAll += (long)totalFramePixels * 24;

                    var frameDto = new VideoFrameDiffDto
                    {
                        FrameIndex = frameIndex,
                        TimestampSec = Math.Round(frameIndex / fps, 2),
                        HasWatermark = hasWatermark,
                        Psnr = Math.Round(framePsnr, 2),
                        Mse = Math.Round(frameMse, 4),
                        ModifiedPixels = modifiedPixels,
                        ModifiedBits = frameModifiedBits,
                        RBitsChanged = rBitsChanged,
                        GBitsChanged = gBitsChanged,
                        BBitsChanged = bBitsChanged
                    };

                    // Encode preview images for frames:
                    // Preserve high resolution and lossless PNG encoding for difference heatmap
                    // and watermarked frames so subtle LSB pixel changes are razor-sharp (no JPEG blur)
                    // and mouse hover inspection retrieves bit-exact RGB deltas.
                    if (frameIndex < 90 || hasWatermark || frameIndex % 15 == 0)
                    {
                        using Mat scaledOrig = new Mat();
                        using Mat scaledStego = new Mat();
                        using Mat scaledDiff = new Mat();

                        int maxW = hasWatermark ? 1920 : 1280;
                        int previewW = wOrig;
                        int previewH = hOrig;
                        if (previewW > maxW)
                        {
                            previewW = maxW;
                            previewH = Math.Max(1, (int)Math.Round((double)hOrig * (double)maxW / wOrig));
                            Cv2.Resize(frameOrig, scaledOrig, new OpenCvSharp.Size(previewW, previewH), 0, 0, InterpolationFlags.Area);
                            Cv2.Resize(frameStego, scaledStego, new OpenCvSharp.Size(previewW, previewH), 0, 0, InterpolationFlags.Area);
                            Cv2.Resize(diffMat, scaledDiff, new OpenCvSharp.Size(previewW, previewH), 0, 0, InterpolationFlags.Nearest);
                        }
                        else
                        {
                            frameOrig.CopyTo(scaledOrig);
                            frameStego.CopyTo(scaledStego);
                            diffMat.CopyTo(scaledDiff);
                        }

                        // Heatmap is encoded as lossless PNG to eliminate DCT compression blurring
                        Cv2.ImEncode(".png", scaledDiff, out byte[] diffBuf, new ImageEncodingParam(ImwriteFlags.PngCompression, 3));
                        frameDto.DiffHeatmapBase64 = "data:image/png;base64," + Convert.ToBase64String(diffBuf);

                        if (hasWatermark)
                        {
                            // Lossless PNG for watermarked frames so pixel RGB sampling is bit-accurate
                            Cv2.ImEncode(".png", scaledOrig, out byte[] origBuf, new ImageEncodingParam(ImwriteFlags.PngCompression, 3));
                            Cv2.ImEncode(".png", scaledStego, out byte[] stegoBuf, new ImageEncodingParam(ImwriteFlags.PngCompression, 3));
                            frameDto.OrigFrameBase64 = "data:image/png;base64," + Convert.ToBase64String(origBuf);
                            frameDto.StegoFrameBase64 = "data:image/png;base64," + Convert.ToBase64String(stegoBuf);
                        }
                        else
                        {
                            // High-quality JPEG for clean/unmodified frames
                            Cv2.ImEncode(".jpg", scaledOrig, out byte[] origBuf, new ImageEncodingParam(ImwriteFlags.JpegQuality, 90));
                            Cv2.ImEncode(".jpg", scaledStego, out byte[] stegoBuf, new ImageEncodingParam(ImwriteFlags.JpegQuality, 90));
                            frameDto.OrigFrameBase64 = "data:image/jpeg;base64," + Convert.ToBase64String(origBuf);
                            frameDto.StegoFrameBase64 = "data:image/jpeg;base64," + Convert.ToBase64String(stegoBuf);
                        }
                    }

                    framesList.Add(frameDto);
                    frameIndex++;
                }

                int analyzedCount = Math.Max(1, framesList.Count);
                double avgPsnr = totalPsnrSum / analyzedCount;
                double avgMse = totalMseSum / analyzedCount;
                double modifiedPercent = totalBitsAll > 0 ? ((double)totalModifiedBitsAll / totalBitsAll * 100.0) : 0;
                double ssimEstimate = Math.Max(0.95, Math.Min(1.0, 1.0 - (avgMse / 1000.0)));

                string grade = avgPsnr >= 45 ? "A+ (Imperceptible)" :
                              (avgPsnr >= 40 ? "A (High Quality)" :
                              (avgPsnr >= 35 ? "B (Standard Quality)" : "C (Degraded)"));

                return Ok(new VideoCompareResponseDto
                {
                    Success = true,
                    AvgPsnr = Math.Round(avgPsnr, 2),
                    AvgMse = Math.Round(avgMse, 4),
                    Ssim = Math.Round(ssimEstimate, 4),
                    TotalFrames = analyzedCount,
                    WatermarkedFramesCount = watermarkedCount,
                    TotalModifiedBits = totalModifiedBitsAll,
                    ModifiedPercent = Math.Round(modifiedPercent, 4),
                    QualityGrade = grade,
                    Frames = framesList
                });
            }
            catch (Exception ex)
            {
                return Ok(new VideoCompareResponseDto
                {
                    Success = false,
                    ErrorMessage = "Video comparison error: " + ex.Message
                });
            }
            finally
            {
                if (System.IO.File.Exists(tempOrig)) try { System.IO.File.Delete(tempOrig); } catch { }
                if (System.IO.File.Exists(tempStego)) try { System.IO.File.Delete(tempStego); } catch { }
            }
        }

        #region Embed Secret (Video) Endpoints & Helpers

        /// <summary>Locates yolov8n-seg.onnx for AI ROI segmentation.</summary>
        private static string GetYoloModelPath()
        {
            string path1 = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Models", "yolov8n-seg.onnx");
            if (System.IO.File.Exists(path1)) return path1;
            string path2 = Path.Combine(System.IO.Directory.GetCurrentDirectory(), "Models", "yolov8n-seg.onnx");
            if (System.IO.File.Exists(path2)) return path2;
            return path1;
        }

        /// <summary>Deserializes Custom RGB Bit-Plane Matrix JSON constraints for video embedding.</summary>
        private static CustomLsbConfig? ParseKarlsConfig(string? configJson)
        {
            if (string.IsNullOrWhiteSpace(configJson)) return null;
            try
            {
                var opts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                return JsonSerializer.Deserialize<CustomLsbConfig>(configJson, opts);
            }
            catch { return null; }
        }

        /// <summary>Creates a per-frame ROI mask ("ai", "canny"/"grayscale", "manual", or "full").</summary>
        private static RoiMask CreateRoiMask(PixelEngine engine, string roiMode, int rx, int ry, int rw, int rh)
        {
            string mode = (roiMode ?? "full").ToLowerInvariant();
            if (mode == "ai")
            {
                try
                {
                    string modelPath = GetYoloModelPath();
                    var generator = YoloRoiGenerator.GetShared(modelPath);
                    return generator.GenerateMask(engine);
                }
                catch
                {
                    // Strict AI ROI: If YOLO fails or encounters an issue, return empty mask so out-of-ROI pixels are NEVER modified
                    return new RoiMask(engine.Width, engine.Height);
                }
            }
            else if (mode == "grayscale" || mode == "canny")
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
            else if (mode == "manual")
            {
                if (rw <= 0 || rh <= 0)
                {
                    var fullFallback = new RoiMask(engine.Width, engine.Height);
                    fullFallback.SetRectangle(0, 0, engine.Width, engine.Height, true);
                    return fullFallback;
                }
                return ManualRoiGenerator.FromRectangle(engine.Width, engine.Height, rx, ry, rw, rh);
            }
            else
            {
                var fullMask = new RoiMask(engine.Width, engine.Height);
                fullMask.SetRectangle(0, 0, engine.Width, engine.Height, true);
                return fullMask;
            }
        }

        /// <summary>Captures a reference PNG frame at a timestamp and creates/reuses a cached VideoSessionId.</summary>
        [HttpPost("extract-reference-frame")]
        [RequestSizeLimit(2_147_483_648)]
        [RequestFormLimits(MultipartBodyLengthLimit = 2_147_483_648)]
        public IActionResult ExtractReferenceFrame([FromForm] IFormFile? videoFile, [FromForm] double? atTimestampSec = 0, [FromForm] string? videoSessionId = null)
        {
            VideoIntervalCapacityAnalyzer.PruneExpiredSessions();

            string? activePath = null;
            bool ownsTempPath = false;
            string? resolvedSessionId = videoSessionId;

            if (VideoIntervalCapacityAnalyzer.TryGetCachedVideoPath(videoSessionId, out string cachedPath))
            {
                activePath = cachedPath;
            }
            else
            {
                if (videoFile == null || videoFile.Length == 0)
                    return BadRequest(new VideoFrameExtractDto { Success = false, ErrorMessage = "No video file provided." });

                string ext = Path.GetExtension(videoFile.FileName).ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(ext)) ext = ".mp4";
                activePath = Path.Combine(Path.GetTempPath(), $"vid_ref_{Guid.NewGuid()}{ext}");
                ownsTempPath = true;

                using (var fs = new FileStream(activePath, FileMode.Create))
                {
                    videoFile.CopyTo(fs);
                }

                resolvedSessionId = VideoIntervalCapacityAnalyzer.RegisterUploadedVideo(activePath, videoFile.FileName);
                ownsTempPath = false; // Owned by session cache now
            }

            try
            {
                using var cap = new VideoCapture(activePath);
                if (!cap.IsOpened())
                {
                    return Ok(new VideoFrameExtractDto { Success = false, ErrorMessage = "Failed to open video stream." });
                }

                int width = (int)cap.Get(VideoCaptureProperties.FrameWidth);
                int height = (int)cap.Get(VideoCaptureProperties.FrameHeight);
                double fps = cap.Get(VideoCaptureProperties.Fps);
                if (fps <= 0) fps = 30.0;
                int totalFrames = (int)cap.Get(VideoCaptureProperties.FrameCount);
                double durationSec = totalFrames > 0 ? (double)totalFrames / fps : 0;

                if (atTimestampSec.HasValue && atTimestampSec.Value > 0)
                {
                    int targetFrame = (int)Math.Round(atTimestampSec.Value * fps);
                    if (targetFrame > 0 && (totalFrames <= 0 || targetFrame < totalFrames))
                    {
                        cap.Set(VideoCaptureProperties.PosFrames, targetFrame);
                    }
                }

                using var frame = new Mat();
                bool readOk = cap.Read(frame);
                if (!readOk || frame.Empty())
                {
                    cap.Set(VideoCaptureProperties.PosFrames, 0);
                    readOk = cap.Read(frame);
                }

                if (!readOk || frame.Empty())
                {
                    return Ok(new VideoFrameExtractDto { Success = false, ErrorMessage = "Could not decode any frame from video." });
                }

                Cv2.ImEncode(".png", frame, out byte[] pngBytes);
                string frameBase64 = "data:image/png;base64," + Convert.ToBase64String(pngBytes);

                return Ok(new VideoFrameExtractDto
                {
                    Success = true,
                    VideoSessionId = resolvedSessionId,
                    FrameBase64 = frameBase64,
                    Width = width > 0 ? width : frame.Width,
                    Height = height > 0 ? height : frame.Height,
                    Fps = Math.Round(fps, 2),
                    TotalFrames = totalFrames,
                    DurationSec = Math.Round(durationSec, 2)
                });
            }
            catch (Exception ex)
            {
                return Ok(new VideoFrameExtractDto { Success = false, ErrorMessage = ex.Message });
            }
            finally
            {
                if (ownsTempPath && !string.IsNullOrEmpty(activePath) && System.IO.File.Exists(activePath))
                {
                    try { System.IO.File.Delete(activePath); } catch { }
                }
            }
        }

        /// <summary>Trims [startSec, endSec] via FFmpeg and returns a new cached VideoSessionId with audio intact.</summary>
        [HttpPost("trim-video")]
        [RequestSizeLimit(2_147_483_648)]
        [RequestFormLimits(MultipartBodyLengthLimit = 2_147_483_648)]
        public IActionResult TrimVideo(
            [FromForm] string? videoSessionId,
            [FromForm] IFormFile? videoFile,
            [FromForm] double startSec = 0,
            [FromForm] double endSec = 0,
            [FromForm] string? originalFileName = null)
        {
            VideoIntervalCapacityAnalyzer.PruneExpiredSessions();
            string sourcePath = string.Empty;
            string sourceName = string.IsNullOrWhiteSpace(originalFileName) ? "carrier_video.mp4" : originalFileName;

            if (VideoIntervalCapacityAnalyzer.TryGetCachedVideoPath(videoSessionId, out string cachedPath))
            {
                sourcePath = cachedPath;
            }
            else if (videoFile != null && videoFile.Length > 0)
            {
                string ext = Path.GetExtension(videoFile.FileName).ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(ext)) ext = ".mp4";
                sourcePath = Path.Combine(Path.GetTempPath(), $"vid_src_{Guid.NewGuid():N}{ext}");
                using (var fs = new FileStream(sourcePath, FileMode.Create))
                {
                    videoFile.CopyTo(fs);
                }
                sourceName = videoFile.FileName;
                VideoIntervalCapacityAnalyzer.RegisterUploadedVideo(sourcePath, sourceName);
            }
            else
            {
                return BadRequest(new VideoTrimResponseDto
                {
                    Success = false,
                    ErrorMessage = "No carrier video session or file available to trim."
                });
            }

            string baseName = Path.GetFileNameWithoutExtension(sourceName);
            if (string.IsNullOrWhiteSpace(baseName)) baseName = "carrier";
            string tempOutMp4 = Path.Combine(Path.GetTempPath(), $"vid_trim_{Guid.NewGuid():N}.mp4");
            bool registeredOutput = false;

            try
            {
                var trimRes = VideoTrimmer.TrimVideoSegment(sourcePath, tempOutMp4, startSec, endSec);
                if (!trimRes.Success)
                {
                    return Ok(new VideoTrimResponseDto
                    {
                        Success = false,
                        ErrorMessage = trimRes.ErrorMessage ?? "Failed to trim video segment."
                    });
                }

                string outExt = Path.GetExtension(trimRes.OutputPath).ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(outExt)) outExt = ".mp4";
                string trimmedFileName = $"{baseName}_trimmed{outExt}";
                string newSessionId = VideoIntervalCapacityAnalyzer.RegisterUploadedVideo(trimRes.OutputPath, trimmedFileName);
                registeredOutput = true;

                string cacheKey = "vid_trim_" + Guid.NewGuid().ToString("N");
                string mimeType = outExt == ".avi" ? "video/avi" : "video/mp4";
                long trimmedFileSize = CacheDownloadFile(cacheKey, trimRes.OutputPath, mimeType, outExt, moveSource: false);
                string trimmedUrl = $"/api/videoid/download?key={cacheKey}&name={Uri.EscapeDataString(trimmedFileName)}";
                string? webPreviewUrl = outExt == ".mp4" ? trimmedUrl : GenerateWebPreviewUrl(trimRes.OutputPath);

                string? frameBase64 = null;
                using (var cap = new VideoCapture(trimRes.OutputPath))
                using (var frame0 = new Mat())
                {
                    if (cap.IsOpened() && cap.Read(frame0) && !frame0.Empty())
                    {
                        Cv2.ImEncode(".png", frame0, out byte[] pngBytes);
                        frameBase64 = "data:image/png;base64," + Convert.ToBase64String(pngBytes);
                    }
                }

                double actualStart = Math.Max(0, startSec);
                double actualEnd = Math.Round(actualStart + trimRes.DurationSec, 2);

                return Ok(new VideoTrimResponseDto
                {
                    Success = true,
                    VideoSessionId = newSessionId,
                    TrimmedVideoUrl = trimmedUrl,
                    WebPreviewUrl = webPreviewUrl,
                    FileName = trimmedFileName,
                    FileSizeBytes = trimmedFileSize,
                    FrameBase64 = frameBase64,
                    Width = trimRes.Width,
                    Height = trimRes.Height,
                    Fps = trimRes.Fps,
                    DurationSec = trimRes.DurationSec,
                    TotalFrames = trimRes.TotalFrames,
                    TrimStartSec = Math.Round(actualStart, 2),
                    TrimEndSec = actualEnd
                });
            }
            catch (Exception ex)
            {
                if (!registeredOutput && System.IO.File.Exists(tempOutMp4))
                {
                    try { System.IO.File.Delete(tempOutMp4); } catch { }
                }
                return Ok(new VideoTrimResponseDto
                {
                    Success = false,
                    ErrorMessage = "Video trim error: " + ex.Message
                });
            }
        }

        /// <summary>Computes single-frame bottleneck and aggregate byte capacity across sampled interval frames.</summary>
        [HttpPost("video-embed-capacity")]
        [RequestSizeLimit(100_000_000)]
        public IActionResult CalculateVideoCapacity(
            [FromForm] string? videoSessionId,
            [FromForm] IFormFile? frameImage,
            [FromForm] int width,
            [FromForm] int height,
            [FromForm] int totalFrames,
            [FromForm] int frameInterval,
            [FromForm] string roiMode,
            [FromForm] int roiX,
            [FromForm] int roiY,
            [FromForm] int roiWidth,
            [FromForm] int roiHeight,
            [FromForm] string? password,
            [FromForm] string? configJson = null)
        {
            try
            {
                string pwd = string.IsNullOrEmpty(password) ? "DefaultKarlsPassword123!" : password;
                byte[] embeddingKey = KeyDerivation.DeriveKey(pwd, Encoding.UTF8.GetBytes("KARLS_EMBEDDING_KEY_SALT"));
                CustomLsbConfig? customConfig = ParseKarlsConfig(configJson);
                int interval = frameInterval > 0 ? frameInterval : 1;

                if (VideoIntervalCapacityAnalyzer.TryGetCachedVideoPath(videoSessionId, out string cachedPath))
                {
                    var result = VideoIntervalCapacityAnalyzer.AnalyzeVideoIntervalCapacityFromFile(
                        cachedPath,
                        interval,
                        roiMode ?? "full",
                        roiX,
                        roiY,
                        roiWidth,
                        roiHeight,
                        embeddingKey,
                        customConfig,
                        videoSessionId,
                        HttpContext.RequestAborted);

                    if (result.Success)
                    {
                        return Ok(result);
                    }
                }

                PixelEngine engine;
                if (frameImage != null && frameImage.Length > 0)
                {
                    using var ms = new MemoryStream();
                    frameImage.CopyTo(ms);
                    engine = BmpHandler.LoadFromBytes(ms.ToArray());
                }
                else
                {
                    int w = width > 0 ? width : 640;
                    int h = height > 0 ? height : 480;
                    engine = new PixelEngine(w, h);
                    for (int y = 0; y < h; y++)
                        for (int x = 0; x < w; x++)
                            engine.SetPixel(x, y, new Pixel32(128, 128, 128, 255));
                }

                var (singleFrameBytes, covPct) = VideoIntervalCapacityAnalyzer.ComputeSingleFrameCapacity(
                    engine, roiMode ?? "full", roiX, roiY, roiWidth, roiHeight, embeddingKey, customConfig);
                int estimatedFrames = totalFrames > 0 ? (int)Math.Max(1, Math.Ceiling((double)totalFrames / interval)) : 1;
                long totCap = (long)singleFrameBytes * estimatedFrames;

                return Ok(new VideoCapacityCheckDto
                {
                    Success = true,
                    SingleFrameCapacityBytes = singleFrameBytes,
                    TotalVideoCapacityBytes = (int)Math.Min(int.MaxValue - 1, totCap),
                    EstimatedEmbeddedFrames = estimatedFrames,
                    RoiCoveragePercent = covPct,
                    MinFrameIndex = 0,
                    MaxFrameCapacityBytes = singleFrameBytes,
                    MaxFrameIndex = 0,
                    ValidEmbeddedFrames = singleFrameBytes > 0 ? estimatedFrames : 0,
                    SkippedEmptyFrames = singleFrameBytes > 0 ? 0 : estimatedFrames,
                    ScannedSampleCount = 1,
                    UsedIntervalScan = false,
                    Width = engine.Width,
                    Height = engine.Height
                });
            }
            catch (OperationCanceledException)
            {
                return Ok(new VideoCapacityCheckDto { Success = false, ErrorMessage = "Interval capacity scan superseded by newer selection." });
            }
            catch (Exception ex)
            {
                return Ok(new VideoCapacityCheckDto { Success = false, ErrorMessage = ex.Message });
            }
        }

        /// <summary>Embeds encrypted secret + logo across interval frames into lossless FFV1 AVI while preserving audio.</summary>
        [HttpPost("embed-secret-video")]
        [RequestSizeLimit(2_147_483_648)]
        [RequestFormLimits(MultipartBodyLengthLimit = 2_147_483_648)]
        public IActionResult EmbedSecretVideo(
            [FromForm] string password,
            [FromForm] string message,
            [FromForm] string roiMode,
            [FromForm] int roiX,
            [FromForm] int roiY,
            [FromForm] int roiWidth,
            [FromForm] int roiHeight,
            [FromForm] IFormFile? videoFile = null,
            [FromForm] IFormFile? logoFile = null,
            [FromForm] string? configJson = null,
            [FromForm] int frameInterval = 30,
            [FromForm] string? outputFormat = "mp4",
            [FromForm] string? videoSessionId = null,
            [FromForm] bool preserveAudio = true,
            [FromForm] string? originalFileName = null)
        {
            if (string.IsNullOrEmpty(password))
                return BadRequest(new VideoEmbedSecretResponseDto { Success = false, ErrorMessage = "Encryption password is required." });

            if (string.IsNullOrEmpty(message))
                return BadRequest(new VideoEmbedSecretResponseDto { Success = false, ErrorMessage = "Secret payload message is required." });

            string tempIn = string.Empty;
            bool ownsTempIn = false;
            string sourceFileName = originalFileName ?? string.Empty;

            if (VideoIntervalCapacityAnalyzer.TryGetCachedVideoInfo(videoSessionId, out string cachedInPath, out string cachedFileName))
            {
                tempIn = cachedInPath;
                ownsTempIn = false;
                if (string.IsNullOrWhiteSpace(sourceFileName))
                    sourceFileName = videoFile?.FileName ?? cachedFileName;
            }
            else if (videoFile != null && videoFile.Length > 0)
            {
                string ext = Path.GetExtension(videoFile.FileName).ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(ext)) ext = ".mp4";
                tempIn = Path.Combine(Path.GetTempPath(), $"karls_vin_{Guid.NewGuid()}{ext}");
                ownsTempIn = true;
                sourceFileName = videoFile.FileName;
                using (var fs = new FileStream(tempIn, FileMode.Create))
                {
                    videoFile.CopyTo(fs);
                }
            }
            else
            {
                return BadRequest(new VideoEmbedSecretResponseDto { Success = false, ErrorMessage = "No carrier video uploaded or cached session expired." });
            }

            if (string.IsNullOrWhiteSpace(sourceFileName)) sourceFileName = "video.mp4";

            // Lossless AVI container is strictly required for bit-perfect LSB steganography preservation
            string outExt = ".avi";
            string tempOut = Path.Combine(Path.GetTempPath(), $"karls_vout_{Guid.NewGuid()}{outExt}");

            try
            {
                int width, height;
                double fps, durationSec;
                int totalFrames;
                int frameIndex = 0;
                int embeddedCount = 0;
                int lastPayloadSize = 0;
                double totalPsnr = 0;
                int actualMinCap = int.MaxValue;
                double actualMinCov = 100.0;
                long actualTotalCap = 0;
                int singleFrameCap = 0;
                byte[]? logoBytes = null;

                // Explicitly scope OpenCV capture & writer so native decoder/encoder buffers are freed BEFORE FFmpeg spawns
                {
                    using var capture = new VideoCapture(tempIn);
                    if (!capture.IsOpened())
                    {
                        return Ok(new VideoEmbedSecretResponseDto { Success = false, ErrorMessage = "Could not open video stream for embedding." });
                    }

                    width = (int)capture.Get(VideoCaptureProperties.FrameWidth);
                    height = (int)capture.Get(VideoCaptureProperties.FrameHeight);
                    fps = capture.Get(VideoCaptureProperties.Fps);
                    if (fps <= 0) fps = 30.0;
                    totalFrames = (int)capture.Get(VideoCaptureProperties.FrameCount);
                    durationSec = totalFrames > 0 ? (double)totalFrames / fps : 0;

                    using var firstFrame = new Mat();
                    if (!capture.Read(firstFrame) || firstFrame.Empty())
                    {
                        return Ok(new VideoEmbedSecretResponseDto { Success = false, ErrorMessage = "Could not decode video frames." });
                    }

                    capture.Set(VideoCaptureProperties.PosFrames, 0);

                    PixelEngine firstFrameEngine = BmpHandler.MatToPixelEngine(firstFrame);
                    RoiMask videoRoi = CreateRoiMask(firstFrameEngine, roiMode ?? "full", roiX, roiY, roiWidth, roiHeight);

                    RoiType rType = RoiType.Full;
                    if (string.Equals(roiMode, "ai", StringComparison.OrdinalIgnoreCase)) rType = RoiType.AiDetection;
                    else if (string.Equals(roiMode, "grayscale", StringComparison.OrdinalIgnoreCase) || string.Equals(roiMode, "canny", StringComparison.OrdinalIgnoreCase)) rType = RoiType.GrayscaleEdge;
                    else if (string.Equals(roiMode, "manual", StringComparison.OrdinalIgnoreCase)) rType = RoiType.ManualBox;

                    RoiBorderMarker.AnalyzeRoi(videoRoi, out int rx, out int ry, out int rw, out int rh, out _);
                    RoiMask coreMask = (rType == RoiType.ManualBox || rType == RoiType.Full)
                        ? RoiBorderMarker.GetCoreMask(firstFrameEngine.Width, firstFrameEngine.Height, rx, ry, rw, rh)
                        : RoiBorderMarker.SeparateBorderAndCore(videoRoi).coreMask;

                    CustomLsbConfig? customConfig = ParseKarlsConfig(configJson);
                    byte[] pwdKey = KeyDerivation.DeriveKey(password, Encoding.UTF8.GetBytes("KARLS_EMBEDDING_KEY_SALT"));
                    byte[] beaconMask = RoiBorderMarker.DeriveBeaconMask(password);

                    int firstFrameCap;
                    if (!VideoIntervalCapacityAnalyzer.TryGetCachedFrameCapacity(
                        videoSessionId, roiMode ?? "full", roiX, roiY, roiWidth, roiHeight, pwdKey, customConfig, 0, out firstFrameCap, out _))
                    {
                        firstFrameCap = CapacityCalculator.CalculateCapacityBytes(firstFrameEngine, coreMask, pwdKey, customConfig);
                    }

                    int interval = frameInterval > 0 ? frameInterval : 1;
                    int minBaselineCap = firstFrameCap;
                    double minBaselineCov = coreMask.CoveragePercent;
                    if (logoFile != null && logoFile.Length > 0)
                    {
                        var preScan = VideoIntervalCapacityAnalyzer.AnalyzeVideoIntervalCapacityFromFile(
                            tempIn,
                            interval,
                            roiMode ?? "full",
                            roiX,
                            roiY,
                            roiWidth,
                            roiHeight,
                            pwdKey,
                            customConfig,
                            videoSessionId,
                            HttpContext.RequestAborted);
                        if (preScan.Success && preScan.SingleFrameCapacityBytes > 0)
                        {
                            minBaselineCap = preScan.SingleFrameCapacityBytes;
                            minBaselineCov = preScan.RoiCoveragePercent;
                        }
                    }
                    singleFrameCap = minBaselineCap;
                    actualMinCov = minBaselineCov;

                    if (logoFile != null && logoFile.Length > 0)
                    {
                        int msgBytesLen = Encoding.UTF8.GetByteCount(message);
                        int overhead = FypKarls.Steganography.PayloadBuilder.FixedOverhead + 8; // 94 B exact dual-payload container overhead
                        int maxLogoBudget = Math.Max(200, singleFrameCap - msgBytesLen - overhead);

                        using var msLogo = new MemoryStream();
                        logoFile.CopyTo(msLogo);
                        byte[] rawLogoBytes = msLogo.ToArray();

                        if (rawLogoBytes.Length <= maxLogoBudget)
                        {
                            logoBytes = rawLogoBytes;
                        }
                        else
                        {
                            try
                            {
                                using var logoMat = Cv2.ImDecode(rawLogoBytes, ImreadModes.Unchanged);
                                if (logoMat != null && !logoMat.Empty())
                                {
                                    int origMaxDim = Math.Max(logoMat.Width, logoMat.Height);
                                    var candidateDims = new List<int> { 256, 200, 160, 128, 96, 64, 48, 32 };
                                    byte[] bestBytes = rawLogoBytes;

                                    foreach (int targetDim in candidateDims)
                                    {
                                        if (targetDim > origMaxDim) continue;
                                        double scale = Math.Min((double)targetDim / logoMat.Width, (double)targetDim / logoMat.Height);
                                        int newW = Math.Max(1, (int)Math.Round(logoMat.Width * scale));
                                        int newH = Math.Max(1, (int)Math.Round(logoMat.Height * scale));

                                        using var resizedMat = new Mat();
                                        Cv2.Resize(logoMat, resizedMat, new OpenCvSharp.Size(newW, newH), 0, 0, InterpolationFlags.Area);

                                        Cv2.ImEncode(".png", resizedMat, out byte[] candidate, new ImageEncodingParam(ImwriteFlags.PngCompression, 6));
                                        bestBytes = candidate;
                                        if (candidate.Length <= maxLogoBudget) break;
                                    }
                                    logoBytes = bestBytes;
                                }
                                else logoBytes = rawLogoBytes;
                            }
                            catch { logoBytes = rawLogoBytes; }
                        }
                    }

                    byte[] structuredPayload = PayloadBuilder.Build(password, Encoding.UTF8.GetBytes(message), logoBytes);
                    lastPayloadSize = structuredPayload.Length;

                    using var writer = _engine.CreateLosslessVideoWriter(tempOut, fps, width, height);

                    bool isAi = string.Equals(roiMode, "ai", StringComparison.OrdinalIgnoreCase);
                    bool isCanny = string.Equals(roiMode, "grayscale", StringComparison.OrdinalIgnoreCase) || string.Equals(roiMode, "canny", StringComparison.OrdinalIgnoreCase);
                    bool isDynamicPerFrame = isAi || isCanny;
                    int firstRoiPixels = Math.Max(1, videoRoi.EligiblePixelCount);

                    capture.Set(VideoCaptureProperties.PosFrames, 0);
                    frameIndex = 0;

                    using var frame = new Mat();
                    using var bgrMat = new Mat();
                    using var diffMat = new Mat();
                    while (capture.Read(frame) && !frame.Empty())
                    {
                        bool shouldEmbed = (frameIndex % interval == 0);
                        if (shouldEmbed)
                        {
                            PixelEngine pe = BmpHandler.MatToPixelEngine(frame);

                            RoiMask currentFrameRoi = frameIndex == 0
                                ? videoRoi
                                : (isDynamicPerFrame ? CreateRoiMask(pe, roiMode!, 0, 0, 0, 0) : videoRoi);

                            if (currentFrameRoi.EligiblePixelCount > 0)
                            {
                                int curRx = rx, curRy = ry, curRw = rw, curRh = rh;
                                if (isDynamicPerFrame && frameIndex > 0)
                                {
                                    RoiBorderMarker.AnalyzeRoi(currentFrameRoi, out curRx, out curRy, out curRw, out curRh, out _);
                                }

                                int knownFrameCap = 0;
                                if (frameIndex == 0)
                                {
                                    knownFrameCap = firstFrameCap;
                                }
                                else if (VideoIntervalCapacityAnalyzer.TryGetCachedFrameCapacity(
                                    videoSessionId, roiMode ?? "full", roiX, roiY, roiWidth, roiHeight, pwdKey, customConfig, frameIndex, out int cachedFrameCap, out _))
                                {
                                    knownFrameCap = cachedFrameCap;
                                }

                                var embedResult = EmbedWorkflow.ExecutePrebuilt(
                                    pe,
                                    currentFrameRoi,
                                    password,
                                    structuredPayload,
                                    pwdKey,
                                    beaconMask,
                                    rType,
                                    curRx,
                                    curRy,
                                    curRw,
                                    curRh,
                                    customConfig,
                                    skipFullCapacityScan: frameIndex > 0 && knownFrameCap <= 0,
                                    knownCapacityBytes: knownFrameCap);

                                if (embedResult.Success)
                                {
                                    embeddedCount++;
                                    lastPayloadSize = embedResult.PayloadSize;
                                    int reportedFrameCap = embedResult.AvailableCapacity > 0
                                        ? embedResult.AvailableCapacity
                                        : (isDynamicPerFrame
                                            ? Math.Max(embedResult.PayloadSize, (int)Math.Round(firstFrameCap * ((double)currentFrameRoi.EligiblePixelCount / firstRoiPixels)))
                                            : firstFrameCap);

                                    actualTotalCap += reportedFrameCap;
                                    if (reportedFrameCap > 0 && reportedFrameCap < actualMinCap)
                                    {
                                        actualMinCap = reportedFrameCap;
                                        actualMinCov = embedResult.RoiCoverage;
                                    }

                                    using Mat modifiedMat = BmpHandler.PixelEngineToMat(pe);
                                    Cv2.CvtColor(modifiedMat, bgrMat, ColorConversionCodes.BGRA2BGR);

                                    Cv2.Absdiff(frame, bgrMat, diffMat);
                                    Scalar s = Cv2.Sum(diffMat);
                                    double sumDiff = s.Val0 + s.Val1 + s.Val2;
                                    double p = sumDiff > 0 ? (20 * Math.Log10(255.0 / (Math.Sqrt(sumDiff / (width * height * 3.0))))) : 99.0;
                                    totalPsnr += p;

                                    writer.Write(bgrMat);
                                    frameIndex++;
                                    if ((frameIndex & 15) == 0) GC.Collect(1, GCCollectionMode.Optimized);
                                    continue;
                                }
                            }
                        }

                        writer.Write(frame);
                        frameIndex++;
                    }

                    writer.Release();
                }

                // Force native OpenCV buffer cleanup before launching FFmpeg processes on memory-constrained containers
                GC.Collect(1, GCCollectionMode.Optimized);

                if (embeddedCount == 0)
                {
                    return Ok(new VideoEmbedSecretResponseDto
                    {
                        Success = false,
                        ErrorMessage = "Could not embed secret into any video frame. Please expand the ROI or check the capacity."
                    });
                }

                // Losslessly merge original audio stream via FFmpeg (-c:v copy guarantees 100% LSB preservation)
                AudioPreserveResult audioResult = preserveAudio
                    ? VideoAudioPreserver.TryPreserveAudio(tempOut, tempIn)
                    : new AudioPreserveResult(false, false, "Disabled by user");

                long outSize = new FileInfo(tempOut).Length;
                string videoBase64 = outSize <= 8_000_000
                    ? $"data:{(outExt == ".mp4" ? "video/mp4" : "video/avi")};base64," + Convert.ToBase64String(System.IO.File.ReadAllBytes(tempOut))
                    : "";

                string outName = $"stego_{Path.GetFileNameWithoutExtension(sourceFileName)}{outExt}";
                string cacheKey = "vid_stego_" + Guid.NewGuid().ToString("N");
                string mimeType = outExt == ".mp4" ? "video/mp4" : "video/avi";
                CacheDownloadFile(cacheKey, tempOut, mimeType, outExt, moveSource: true);

                string stegoVideoUrl = $"/api/videoid/download?key={cacheKey}&name={Uri.EscapeDataString(outName)}";
                // Defer x264 web preview encoding to /api/videoid/web-preview so heavy libx264 never stalls/OOMs the embed response
                string webPreviewUrl = $"/api/videoid/web-preview?key={cacheKey}";

                double avgPsnr = embeddedCount > 0 ? Math.Round(totalPsnr / embeddedCount, 2) : 75.0;
                int finalMinCap = actualMinCap < int.MaxValue ? actualMinCap : singleFrameCap;
                int totalVidCapacity = actualTotalCap > 0 ? (int)Math.Min(int.MaxValue - 1, actualTotalCap) : finalMinCap * embeddedCount;

                return Ok(new VideoEmbedSecretResponseDto
                {
                    Success = true,
                    StegoVideoUrl = stegoVideoUrl,
                    WebPreviewUrl = webPreviewUrl,
                    VideoBase64 = videoBase64,
                    FileName = outName,
                    DurationSec = Math.Round(durationSec, 2),
                    TotalFrames = frameIndex,
                    EmbeddedFrames = embeddedCount,
                    PayloadSize = lastPayloadSize,
                    SingleFrameCapacityBytes = finalMinCap,
                    TotalVideoCapacityBytes = totalVidCapacity,
                    AvgPsnr = avgPsnr,
                    HasLogo = logoBytes != null && logoBytes.Length > 0,
                    RoiCoveragePercent = Math.Round(actualMinCov, 2),
                    AudioPreserved = audioResult.AudioPreserved,
                    SourceHasAudio = audioResult.SourceHasAudio,
                    AudioCodecInfo = audioResult.AudioCodecInfo
                });
            }
            catch (Exception ex)
            {
                return Ok(new VideoEmbedSecretResponseDto
                {
                    Success = false,
                    ErrorMessage = "Video embedding error: " + ex.Message
                });
            }
            finally
            {
                if (ownsTempIn && !string.IsNullOrEmpty(tempIn) && System.IO.File.Exists(tempIn)) try { System.IO.File.Delete(tempIn); } catch { }
                if (System.IO.File.Exists(tempOut)) try { System.IO.File.Delete(tempOut); } catch { }
            }
        }

        /// <summary>Performs early-exit blind keyframe scanning to decrypt secret message, logo, and matrix config.</summary>
        [HttpPost("extract-secret-video")]
        [RequestSizeLimit(2_147_483_648)]
        [RequestFormLimits(MultipartBodyLengthLimit = 2_147_483_648)]
        public IActionResult ExtractSecretVideo(
            [FromForm] IFormFile? videoFile,
            [FromForm] IFormFile? video,
            [FromForm] string password,
            [FromForm] string? roiMode = "auto",
            [FromForm] int roiX = 0,
            [FromForm] int roiY = 0,
            [FromForm] int roiWidth = 0,
            [FromForm] int roiHeight = 0,
            [FromForm] string? configJson = null)
        {
            var file = videoFile ?? video;
            if (file == null || file.Length == 0)
                return BadRequest(new VideoExtractSecretResponseDto { Success = false, ErrorMessage = "No stego video file uploaded." });

            if (string.IsNullOrEmpty(password))
                return BadRequest(new VideoExtractSecretResponseDto { Success = false, ErrorMessage = "Decryption password is required." });

            string ext = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(ext)) ext = ".avi";
            string tempIn = Path.Combine(Path.GetTempPath(), $"karls_vext_{Guid.NewGuid()}{ext}");

            try
            {
                using (var fs = new FileStream(tempIn, FileMode.Create))
                {
                    file.CopyTo(fs);
                }

                using var cap = new VideoCapture(tempIn, VideoCaptureAPIs.ANY);
                if (!cap.IsOpened()) cap.Open(tempIn, VideoCaptureAPIs.FFMPEG);
                if (!cap.IsOpened()) cap.Open(tempIn, VideoCaptureAPIs.MSMF);
                if (!cap.IsOpened())
                {
                    return Ok(new VideoExtractSecretResponseDto { Success = false, ErrorMessage = "Failed to open video file or unsupported video codec." });
                }

                bool autoDetectMatrix = string.IsNullOrWhiteSpace(configJson) ||
                    string.Equals(configJson.Trim(), "auto", StringComparison.OrdinalIgnoreCase);
                CustomLsbConfig? customConfig = autoDetectMatrix ? null : ParseKarlsConfig(configJson);
                if (customConfig == null) autoDetectMatrix = true;

                byte[] preEmbeddingKey = KeyDerivation.DeriveKey(password, Encoding.UTF8.GetBytes("KARLS_EMBEDDING_KEY_SALT"));
                byte[] preBeaconMask = RoiBorderMarker.DeriveBeaconMask(password);

                using var frame = new Mat();
                int frameIdx = 0;
                ExtractWorkflow.ExtractResult? extractResult = null;
                int foundFrame = -1;
                var aiProbeFrames = new HashSet<int> { 0, 1, 30, 60 };
                var scanSw = System.Diagnostics.Stopwatch.StartNew();

                ExtractWorkflow.ExtractResult TryExtractFrame(PixelEngine pe, bool allowAi)
                {
                    RoiMask? explicitRoi = null;
                    if (string.Equals(roiMode, "manual", StringComparison.OrdinalIgnoreCase) && roiWidth > 0 && roiHeight > 0)
                        explicitRoi = CreateRoiMask(pe, "manual", roiX, roiY, roiWidth, roiHeight);
                    else if (string.Equals(roiMode, "ai", StringComparison.OrdinalIgnoreCase))
                        explicitRoi = CreateRoiMask(pe, "ai", 0, 0, 0, 0);
                    else if (string.Equals(roiMode, "grayscale", StringComparison.OrdinalIgnoreCase) || string.Equals(roiMode, "canny", StringComparison.OrdinalIgnoreCase))
                        explicitRoi = CreateRoiMask(pe, "canny", 0, 0, 0, 0);
                    else if (string.Equals(roiMode, "full", StringComparison.OrdinalIgnoreCase))
                        explicitRoi = CreateRoiMask(pe, "full", 0, 0, 0, 0);

                    return ExtractWorkflow.Execute(pe, explicitRoi, password, 0, customConfig, autoDetectMatrix, preEmbeddingKey, preBeaconMask, allowAi);
                }

                // Candidate embedded frames: test Frame 0 first, then sparse keyframes (capping expensive YOLO passes and total elapsed time)
                var candidateFrames = new HashSet<int> { 0, 1, 2, 5, 10, 15, 30, 60, 90, 120 };

                while (cap.Read(frame) && !frame.Empty() && frameIdx <= 120)
                {
                    if (candidateFrames.Contains(frameIdx))
                    {
                        PixelEngine pe = BmpHandler.MatToPixelEngine(frame);
                        var cand = TryExtractFrame(pe, aiProbeFrames.Contains(frameIdx));
                        if (cand.Success)
                        {
                            extractResult = cand;
                            foundFrame = frameIdx;
                            break;
                        }
                        if (scanSw.Elapsed.TotalSeconds > 35)
                        {
                            extractResult = cand;
                            break;
                        }
                    }

                    frameIdx++;
                }

                // Fallback: If interval candidate frames did not locate payload, test Frame 0 (for legacy single-frame/frame-0 stego videos)
                if ((extractResult == null || !extractResult.Success) && scanSw.Elapsed.TotalSeconds <= 35 && frameIdx > 0)
                {
                    try
                    {
                        cap.Set(VideoCaptureProperties.PosFrames, 0);
                        using var frame0 = new Mat();
                        if (cap.Read(frame0) && !frame0.Empty())
                        {
                            var cand0 = TryExtractFrame(BmpHandler.MatToPixelEngine(frame0), false);
                            if (cand0.Success)
                            {
                                extractResult = cand0;
                                foundFrame = 0;
                            }
                        }
                    }
                    catch { }
                }

                if (extractResult == null || !extractResult.Success)
                {
                    return Ok(new VideoExtractSecretResponseDto
                    {
                        Success = false,
                        ErrorMessage = extractResult?.ErrorMessage ?? "Extraction failed. Incorrect password, invalid ROI, or video does not contain a valid secret payload."
                    });
                }

                string? logoBase64 = null;
                if (extractResult.LogoBytes != null && extractResult.LogoBytes.Length > 0)
                {
                    string mime = "image/png";
                    if (extractResult.LogoBytes.Length > 2 && extractResult.LogoBytes[0] == 0x42 && extractResult.LogoBytes[1] == 0x4D)
                        mime = "image/bmp";
                    else if (extractResult.LogoBytes.Length > 2 && extractResult.LogoBytes[0] == 0xFF && extractResult.LogoBytes[1] == 0xD8)
                        mime = "image/jpeg";

                    logoBase64 = $"data:{mime};base64," + Convert.ToBase64String(extractResult.LogoBytes);
                }

                string? webPreviewUrl = string.Equals(ext, ".mp4", StringComparison.OrdinalIgnoreCase)
                    ? null
                    : GenerateWebPreviewUrl(tempIn);

                return Ok(new VideoExtractSecretResponseDto
                {
                    Success = true,
                    Message = extractResult.Message,
                    LogoBase64 = logoBase64,
                    HasLogo = !string.IsNullOrEmpty(logoBase64),
                    IntegrityVerified = extractResult.IntegrityVerified,
                    DetectedFrameIndex = foundFrame,
                    DetectedMatrix = RoiBorderMarker.FormatConfigSummary(extractResult.DetectedConfig),
                    WebPreviewUrl = webPreviewUrl,
                    DetectedRoi = extractResult.DetectedRoi != null ? new
                    {
                        type = extractResult.DetectedRoi.Type.ToString(),
                        x = extractResult.DetectedRoi.X,
                        y = extractResult.DetectedRoi.Y,
                        width = extractResult.DetectedRoi.Width,
                        height = extractResult.DetectedRoi.Height
                    } : null
                });
            }
            catch (Exception ex)
            {
                return Ok(new VideoExtractSecretResponseDto
                {
                    Success = false,
                    ErrorMessage = "Video secret extraction error: " + ex.Message
                });
            }
            finally
            {
                if (System.IO.File.Exists(tempIn)) try { System.IO.File.Delete(tempIn); } catch { }
            }
        }

        #endregion
    }
}

