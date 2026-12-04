using System;
using System.IO;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using OpenCvSharp;
using FypKarls.Models;
using FypKarls.Video;

namespace FypKarls.Services
{
    /// <summary>Tracked forensic video copy stored in memory for distribution auditing and download.</summary>
    public class DistributedAssetRecord
    {
        public string AssetId { get; set; } = string.Empty;
        public string UserId { get; set; } = string.Empty;
        public string UserName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Department { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public string DownloadKey { get; set; } = string.Empty;
        public string DownloadUrl { get; set; } = string.Empty;
        public long FileSizeBytes { get; set; }
        public string DistributionTimestamp { get; set; } = string.Empty;
        public string SessionId { get; set; } = string.Empty;
        public string ClientIp { get; set; } = string.Empty;
        public string DeviceFingerprint { get; set; } = string.Empty;
        public string ExpiryTimestamp { get; set; } = string.Empty;
        public int LeaseHours { get; set; } = 72;
        public bool IsExpired { get; set; }
        public bool HasMultiTier { get; set; }
        public string MasterVideoName { get; set; } = string.Empty;
        public byte[]? FileBytes { get; set; }
    }

    /// <summary>Thread-safe in-memory catalog storing and seeding distributed forensic DRM videos.</summary>
    public class DistributedAssetStore
    {
        private static readonly ConcurrentDictionary<string, DistributedAssetRecord> _assets = new();
        private static readonly object _seedLock = new();
        private static bool _seeded = false;

        static DistributedAssetStore()
        {
            EnsureSeeded();
        }

        /// <summary>Populates initial demo forensic videos once on first access.</summary>
        public static void EnsureSeeded()
        {
            if (_seeded) return;
            lock (_seedLock)
            {
                if (_seeded) return;
                _seeded = true;

                try
                {
                    SeedDefaultAssets();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[DistributedAssetStore] Seeding warning: {ex.Message}");
                }
            }
        }

        private static void SeedDefaultAssets()
        {
            // Create a small base carrier video for sample seeding
            string tempMaster = Path.Combine(Path.GetTempPath(), $"seed_master_{Guid.NewGuid()}.avi");
            var ffv1Fourcc = VideoWriter.FourCC('F', 'F', 'V', '1');
            using (var w = new VideoWriter(tempMaster, ffv1Fourcc, 30.0, new OpenCvSharp.Size(320, 240), true))
            {
                for (int i = 0; i < 5; i++)
                {
                    using var f = new Mat(240, 320, MatType.CV_8UC3, new Scalar(100 + i * 15, 140, 200 - i * 10));
                    w.Write(f);
                }
            }

            var recipients = new[]
            {
                new { Id = "10001", Name = "Admin User", Email = "admin@karls.io", Dept = "Security & Compliance", Role = "Admin" },
                new { Id = "10002", Name = "Sarah Connor", Email = "manager@karls.io", Dept = "Content Distribution", Role = "Manager" },
                new { Id = "10003", Name = "John Doe", Email = "employee@karls.io", Dept = "Media Operations", Role = "Employee" },
                new { Id = "10004", Name = "Netflix Distribution", Email = "distributor@netflix.com", Dept = "Global OTT Partners", Role = "Distributor" }
            };

            var engine = new VideoForensicEngine();
            DateTime mytNow = DateTime.UtcNow.AddHours(8);

            foreach (var r in recipients)
            {
                string assetId = Guid.NewGuid().ToString("N");
                string outFileName = $"DRM_{r.Id}_{r.Name.Replace(" ", "_")}.avi";
                string outVideo = Path.Combine(Path.GetTempPath(), $"seed_{r.Id}_{Guid.NewGuid()}.avi");

                string localMachineIp = NetworkHelper.GetLocalMachineIp();
                string devFp = NetworkHelper.GetEffectiveDeviceFingerprint(null);

                // Assign distinct downloader network and hardware UUID signatures per recipient:
                string recipientIp = r.Id switch
                {
                    "10003" => "192.168.10.142",
                    "10002" => "10.120.44.89",
                    "10004" => "52.34.110.19",
                    _ => localMachineIp
                };
                string recipientDevUuid = r.Id switch
                {
                    "10003" => "8B23C910-33A1-4F28-9844-D2716E0A44F1",
                    "10002" => "1C5E9A77-02BB-49D1-84E3-55F2A9B0C1E4",
                    "10004" => "FA8091E2-44C1-4B11-88E0-9934AE661100",
                    _ => devFp
                };

                int leaseHrs = 72;
                string userSessionId = "TX-" + r.Id + "-" + Guid.NewGuid().ToString("N").Substring(0, 6).ToUpperInvariant();
                DateTime expTime = mytNow.AddHours(leaseHrs);

                try
                {
                    engine.GenerateUnifiedForensicStegoVideo(
                        tempMaster, outVideo,
                        "NetflixMasterKey2026!",
                        r.Id, r.Name, r.Email, r.Dept, r.Role,
                        "EmpPass123!", "Project Alpha General Schedule: Q3 2026. Routine operations standard SOPs applied.",
                        "ManagerPass123!", "Confidential Budget: $2,500,000 allocated for Global Distribution & Media Partners.",
                        "AdminPass123!", "TOP SECRET: Project Antigravity Kernel Source Code & Master Cryptographic Keyring.",
                        null,
                        recipientIp,
                        recipientDevUuid,
                        leaseHrs);

                    byte[] bytes = File.ReadAllBytes(outVideo);

                    var rec = new DistributedAssetRecord
                    {
                        AssetId = assetId,
                        UserId = r.Id,
                        UserName = r.Name,
                        Email = r.Email,
                        Department = r.Dept,
                        Role = r.Role,
                        FileName = outFileName,
                        DownloadKey = $"seed_{r.Id}",
                        DownloadUrl = $"/api/videoid/download-asset?id={assetId}",
                        FileSizeBytes = bytes.Length,
                        DistributionTimestamp = mytNow.ToString("yyyy-MM-dd HH:mm:ss 'MYT (UTC+8)'"),
                        SessionId = userSessionId,
                        ClientIp = recipientIp,
                        DeviceFingerprint = recipientDevUuid,
                        ExpiryTimestamp = expTime.ToString("yyyy-MM-dd HH:mm:ss 'MYT (UTC+8)'"),
                        LeaseHours = leaseHrs,
                        HasMultiTier = true,
                        MasterVideoName = "Enterprise_Master_Promo_4K.mp4",
                        FileBytes = bytes
                    };

                    _assets[assetId] = rec;
                }
                finally
                {
                    if (File.Exists(outVideo)) try { File.Delete(outVideo); } catch { }
                }
            }

            if (File.Exists(tempMaster)) try { File.Delete(tempMaster); } catch { }
        }

        /// <summary>Registers or overwrites a distributed forensic video record in the store.</summary>
        public static void RegisterAsset(DistributedAssetRecord asset)
        {
            if (string.IsNullOrWhiteSpace(asset.AssetId))
                asset.AssetId = Guid.NewGuid().ToString("N");

            if (string.IsNullOrWhiteSpace(asset.DownloadUrl))
                asset.DownloadUrl = $"/api/videoid/download-asset?id={asset.AssetId}";

            _assets[asset.AssetId] = asset;
        }

        /// <summary>Returns distributed asset summaries ordered newest first, optionally filtered by user or role.</summary>
        public static List<DistributedAssetItemDto> GetAssets(string? filterUserId = null, string? filterRole = null)
        {
            EnsureSeeded();
            var query = _assets.Values.AsEnumerable();

            if (!string.IsNullOrWhiteSpace(filterUserId) && filterUserId != "ALL")
            {
                query = query.Where(a => string.Equals(a.UserId, filterUserId, StringComparison.OrdinalIgnoreCase));
            }
            else if (!string.IsNullOrWhiteSpace(filterRole) && filterRole != "ALL")
            {
                query = query.Where(a => string.Equals(a.Role, filterRole, StringComparison.OrdinalIgnoreCase));
            }

            return query
                .OrderByDescending(a => a.DistributionTimestamp)
                .Select(a => new DistributedAssetItemDto
                {
                    AssetId = a.AssetId,
                    UserId = a.UserId,
                    UserName = a.UserName,
                    Email = a.Email,
                    Department = a.Department,
                    Role = a.Role,
                    FileName = a.FileName,
                    // Always use the permanent download-asset endpoint (never volatile cache URLs)
                    DownloadUrl = $"/api/videoid/download-asset?id={a.AssetId}",
                    FileSizeBytes = a.FileSizeBytes,
                    DistributionTimestamp = a.DistributionTimestamp,
                    SessionId = a.SessionId,
                    ClientIp = a.ClientIp,
                    DeviceFingerprint = a.DeviceFingerprint,
                    ExpiryTimestamp = a.ExpiryTimestamp,
                    IsExpired = a.IsExpired,
                    HasMultiTier = a.HasMultiTier,
                    MasterVideoName = a.MasterVideoName
                }).ToList();
        }

        /// <summary>Looks up a stored forensic asset record (including file bytes) by its ID.</summary>
        public static DistributedAssetRecord? GetAssetById(string assetId)
        {
            EnsureSeeded();
            _assets.TryGetValue(assetId, out var rec);
            return rec;
        }
    }
}
