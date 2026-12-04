using System;
using System.Collections.Generic;
using System.IO;
using OpenCvSharp;
using Xunit;
using Xunit.Abstractions;
using FypKarls.Core;
using FypKarls.Roi;
using FypKarls.Video;
using FypKarls.Workflows;

namespace FypKarls.Tests
{
    public class TempTest
    {
        private readonly ITestOutputHelper _output;

        public TempTest(ITestOutputHelper output)
        {
            _output = output;
        }

        [Fact]
        public void TestVideoStegoEndToEnd()
        {
            // 1. Create a dummy test video with 5 frames
            string testIn = Path.Combine(Path.GetTempPath(), $"test_in_{Guid.NewGuid()}.avi");
            var ffv1Fourcc = VideoWriter.FourCC('F', 'F', 'V', '1');
            using (var w = new VideoWriter(testIn, ffv1Fourcc, 30.0, new Size(320, 240), true))
            {
                for (int i = 0; i < 5; i++)
                {
                    using var f = new Mat(240, 320, MatType.CV_8UC3, new Scalar(100 + i * 10, 150, 200));
                    w.Write(f);
                }
            }

            var engine = new VideoForensicEngine();
            var users = new[]
            {
                ("10001", "Admin User", "admin@karls.io", "Security & Compliance", "Admin"),
                ("10002", "Sarah Connor", "manager@karls.io", "Content Distribution", "Manager"),
                ("10003", "John Doe", "employee@karls.io", "Media Operations", "Employee"),
                ("10004", "Netflix Distribution", "distributor@netflix.com", "Global OTT Partners", "Distributor")
            };

            try
            {
                foreach (var (uId, uName, uEmail, uDept, uRole) in users)
                {
                    string testOut = Path.Combine(Path.GetTempPath(), $"test_out_{uId}_{Guid.NewGuid()}.avi");
                    try
                    {
                        engine.GenerateForensicStegoVideo(testIn, testOut, "MasterPassword123!", uId, uName, uEmail, uDept, uRole, null);
                        var extract = engine.ExtractForensics(testOut, "MasterPassword123!");
                        _output.WriteLine($"Extraction for {uId}: Success = {extract.Success}, UserId = {extract.ForensicInfo?.UserId}, Name = {extract.ForensicInfo?.UserName}, Dept = {extract.ForensicInfo?.Department}, Role = {extract.ForensicInfo?.Role}, Timestamp = {extract.ForensicInfo?.DistributionTimestamp}");

                        Assert.True(extract.Success);
                        Assert.True(extract.IsForensicDrm);
                        Assert.Equal(uId, extract.ForensicInfo?.UserId);
                        Assert.Equal(uName, extract.ForensicInfo?.UserName);
                        Assert.Equal(uEmail, extract.ForensicInfo?.Email);
                        Assert.Equal(uDept, extract.ForensicInfo?.Department);
                        Assert.Equal(uRole, extract.ForensicInfo?.Role);
                        Assert.Contains("MYT", extract.ForensicInfo?.DistributionTimestamp);
                    }
                    finally
                    {
                        if (File.Exists(testOut)) try { File.Delete(testOut); } catch { }
                    }
                }
            }
            finally
            {
                if (File.Exists(testIn)) try { File.Delete(testIn); } catch { }
            }
        }

        [Fact]
        public void TestMultiTierVideoEndToEnd()
        {
            // 1. Create a dummy test video with 5 frames
            string testIn = Path.Combine(Path.GetTempPath(), $"test_tier_in_{Guid.NewGuid()}.avi");
            var ffv1Fourcc = VideoWriter.FourCC('F', 'F', 'V', '1');
            using (var w = new VideoWriter(testIn, ffv1Fourcc, 30.0, new Size(320, 240), true))
            {
                for (int i = 0; i < 5; i++)
                {
                    using var f = new Mat(240, 320, MatType.CV_8UC3, new Scalar(80 + i * 15, 120, 190));
                    w.Write(f);
                }
            }

            string testOut = Path.Combine(Path.GetTempPath(), $"test_tier_out_{Guid.NewGuid()}.avi");
            var engine = new VideoForensicEngine();

            try
            {
                // Embed 3 tiers
                engine.EmbedMultiTierVideo(
                    testIn, testOut,
                    "EmployeePass123!", "Routine task guidelines for staff.",
                    "ManagerPass123!", "Quarterly budget and staff evaluation: $500K allocated.",
                    "AdminPass123!", "TOP SECRET: Project Antigravity Kernel Source Code.",
                    null);

                // 1. Extract with Employee password
                var empExtract = engine.ExtractForensics(testOut, "EmployeePass123!");
                _output.WriteLine($"Employee Extraction: Success = {empExtract.Success}, Tier = {empExtract.MultiTierInfo?.Tier}, Data = {empExtract.MultiTierInfo?.EmployeeData}");
                Assert.True(empExtract.Success);
                Assert.True(empExtract.IsMultiTier);
                Assert.Contains("Employee", empExtract.MultiTierInfo?.Tier);
                Assert.Equal("Routine task guidelines for staff.", empExtract.MultiTierInfo?.EmployeeData);

                // 2. Extract with Manager password
                var mgrExtract = engine.ExtractForensics(testOut, "ManagerPass123!");
                _output.WriteLine($"Manager Extraction: Success = {mgrExtract.Success}, Tier = {mgrExtract.MultiTierInfo?.Tier}, Data = {mgrExtract.MultiTierInfo?.ManagerData}");
                Assert.True(mgrExtract.Success);
                Assert.True(mgrExtract.IsMultiTier);
                Assert.Contains("Manager", mgrExtract.MultiTierInfo?.Tier);
                Assert.Equal("Quarterly budget and staff evaluation: $500K allocated.", mgrExtract.MultiTierInfo?.ManagerData);

                // 3. Extract with Admin password
                var admExtract = engine.ExtractForensics(testOut, "AdminPass123!");
                _output.WriteLine($"Admin Extraction: Success = {admExtract.Success}, Tier = {admExtract.MultiTierInfo?.Tier}, Data = {admExtract.MultiTierInfo?.AdminData}");
                Assert.True(admExtract.Success);
                Assert.True(admExtract.IsMultiTier);
                Assert.Contains("Admin", admExtract.MultiTierInfo?.Tier);
                Assert.Equal("TOP SECRET: Project Antigravity Kernel Source Code.", admExtract.MultiTierInfo?.AdminData);

                // 4. Extract with Wrong password
                var wrongExtract = engine.ExtractForensics(testOut, "WrongPassword999!");
                Assert.False(wrongExtract.Success);
            }
            finally
            {
                if (File.Exists(testIn)) try { File.Delete(testIn); } catch { }
                if (File.Exists(testOut)) try { File.Delete(testOut); } catch { }
            }
        }

        [Fact]
        public void TestUnifiedForensicDrmAndMultiTierEndToEnd()
        {
            // 1. Create a dummy test video
            string testIn = Path.Combine(Path.GetTempPath(), $"test_unified_in_{Guid.NewGuid()}.avi");
            var ffv1Fourcc = VideoWriter.FourCC('F', 'F', 'V', '1');
            using (var w = new VideoWriter(testIn, ffv1Fourcc, 30.0, new Size(320, 240), true))
            {
                for (int i = 0; i < 5; i++)
                {
                    using var f = new Mat(240, 320, MatType.CV_8UC3, new Scalar(120, 180 - i * 10, 220));
                    w.Write(f);
                }
            }

            string testOut = Path.Combine(Path.GetTempPath(), $"test_unified_out_{Guid.NewGuid()}.avi");
            var engine = new VideoForensicEngine();

            try
            {
                // Generate unified video for Netflix Distribution (User ID: 10004) with Multi-Tier payloads
                engine.GenerateUnifiedForensicStegoVideo(
                    testIn, testOut,
                    "MasterNetflix2026!",
                    "10004", "Netflix Distribution", "distributor@netflix.com", "Global OTT Partners", "Distributor",
                    "EmpPass123!", "Staff operational guidelines for Netflix partner.",
                    "MgrPass123!", "Confidential streaming rights and revenue share agreement.",
                    "AdmPass123!", "TOP SECRET: Master OTT Transcoding Keys & DRM licenses.",
                    null);

                // Test 1: Extract with Employee Password
                var empExtract = engine.ExtractForensics(testOut, "EmpPass123!");
                _output.WriteLine($"Unified Emp: Success={empExtract.Success}, User={empExtract.ForensicInfo?.UserId} ({empExtract.ForensicInfo?.UserName}), Tier={empExtract.MultiTierInfo?.Tier}, Data={empExtract.MultiTierInfo?.EmployeeData}");
                Assert.True(empExtract.Success);
                Assert.True(empExtract.IsForensicDrm);
                Assert.True(empExtract.IsMultiTier);
                Assert.Equal("10004", empExtract.ForensicInfo?.UserId);
                Assert.Equal("Netflix Distribution", empExtract.ForensicInfo?.UserName);
                Assert.Equal("Global OTT Partners", empExtract.ForensicInfo?.Department);
                Assert.Equal("Distributor", empExtract.ForensicInfo?.Role);
                Assert.Equal("Staff operational guidelines for Netflix partner.", empExtract.MultiTierInfo?.EmployeeData);

                // Test 2: Extract with Manager Password
                var mgrExtract = engine.ExtractForensics(testOut, "MgrPass123!");
                _output.WriteLine($"Unified Mgr: Success={mgrExtract.Success}, User={mgrExtract.ForensicInfo?.UserId}, Tier={mgrExtract.MultiTierInfo?.Tier}, Data={mgrExtract.MultiTierInfo?.ManagerData}");
                Assert.True(mgrExtract.Success);
                Assert.Equal("10004", mgrExtract.ForensicInfo?.UserId);
                Assert.Equal("Confidential streaming rights and revenue share agreement.", mgrExtract.MultiTierInfo?.ManagerData);

                // Test 3: Extract with Admin Password
                var admExtract = engine.ExtractForensics(testOut, "AdmPass123!");
                _output.WriteLine($"Unified Adm: Success={admExtract.Success}, User={admExtract.ForensicInfo?.UserId}, Tier={admExtract.MultiTierInfo?.Tier}, Data={admExtract.MultiTierInfo?.AdminData}");
                Assert.True(admExtract.Success);
                Assert.Equal("10004", admExtract.ForensicInfo?.UserId);
                Assert.Equal("TOP SECRET: Master OTT Transcoding Keys & DRM licenses.", admExtract.MultiTierInfo?.AdminData);
                Assert.Equal("Confidential streaming rights and revenue share agreement.", admExtract.MultiTierInfo?.ManagerData);
                Assert.Equal("Staff operational guidelines for Netflix partner.", admExtract.MultiTierInfo?.EmployeeData);

                // Test 4: Extract with Master Password (Enterprise Full Clearance)
                var masterExtract = engine.ExtractForensics(testOut, "MasterNetflix2026!");
                _output.WriteLine($"Unified Master: Success={masterExtract.Success}, User={masterExtract.ForensicInfo?.UserId}, Tier={masterExtract.MultiTierInfo?.Tier}");
                Assert.True(masterExtract.Success);
                Assert.True(masterExtract.IsMultiTier);
                Assert.Equal("10004", masterExtract.ForensicInfo?.UserId);
                Assert.Equal("Netflix Distribution", masterExtract.ForensicInfo?.UserName);
                Assert.Equal("TOP SECRET: Master OTT Transcoding Keys & DRM licenses.", masterExtract.MultiTierInfo?.AdminData);
                Assert.Equal("Confidential streaming rights and revenue share agreement.", masterExtract.MultiTierInfo?.ManagerData);
                Assert.Equal("Staff operational guidelines for Netflix partner.", masterExtract.MultiTierInfo?.EmployeeData);

                // Test 5: Wrong Password fails
                var wrongExtract = engine.ExtractForensics(testOut, "InvalidSecret999!");
                Assert.False(wrongExtract.Success);
            }
            finally
            {
                if (File.Exists(testIn)) try { File.Delete(testIn); } catch { }
                if (File.Exists(testOut)) try { File.Delete(testOut); } catch { }
            }
        }

        [Fact]
        public void TestBatchAll4RecipientsForensicTraceability()
        {
            string testIn = Path.Combine(Path.GetTempPath(), $"test_batch_in_{Guid.NewGuid()}.avi");
            var ffv1Fourcc = VideoWriter.FourCC('F', 'F', 'V', '1');
            using (var w = new VideoWriter(testIn, ffv1Fourcc, 30.0, new Size(320, 240), true))
            {
                for (int i = 0; i < 5; i++)
                {
                    using var f = new Mat(240, 320, MatType.CV_8UC3, new Scalar(100, 150, 200));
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
            var outFiles = new List<string>();

            try
            {
                foreach (var r in recipients)
                {
                    string outPath = Path.Combine(Path.GetTempPath(), $"batch_{r.Id}_{Guid.NewGuid()}.avi");
                    outFiles.Add(outPath);

                    engine.GenerateUnifiedForensicStegoVideo(
                        testIn, outPath,
                        "MasterNetflix2026!",
                        r.Id, r.Name, r.Email, r.Dept, r.Role,
                        "EmpPass123!", "Employee level notice.",
                        "MgrPass123!", "Manager level budget.",
                        "AdmPass123!", "Admin level top secret.",
                        null);

                    // Test with Employee key: Leak source must strictly match recipient Id
                    var resEmp = engine.ExtractForensics(outPath, "EmpPass123!");
                    Assert.True(resEmp.Success);
                    Assert.Equal(r.Id, resEmp.ForensicInfo?.UserId);
                    Assert.Equal(r.Name, resEmp.ForensicInfo?.UserName);
                    Assert.Equal(r.Dept, resEmp.ForensicInfo?.Department);
                    Assert.Equal(r.Role, resEmp.ForensicInfo?.Role);

                    // Test with Admin key: Leak source must strictly match recipient Id
                    var resAdm = engine.ExtractForensics(outPath, "AdmPass123!");
                    Assert.True(resAdm.Success);
                    Assert.Equal(r.Id, resAdm.ForensicInfo?.UserId);
                    Assert.Equal(r.Name, resAdm.ForensicInfo?.UserName);

                    // Test with Master key: Leak source must strictly match recipient Id
                    var resMst = engine.ExtractForensics(outPath, "MasterNetflix2026!");
                    Assert.True(resMst.Success);
                    Assert.Equal(r.Id, resMst.ForensicInfo?.UserId);
                    Assert.Equal(r.Name, resMst.ForensicInfo?.UserName);
                    
                    _output.WriteLine($"Verified Recipient File for {r.Name} ({r.Id}): Extracted={resEmp.ForensicInfo?.UserId} ({resEmp.ForensicInfo?.UserName})");
                }
            }
            finally
            {
                if (File.Exists(testIn)) try { File.Delete(testIn); } catch { }
                foreach (var f in outFiles)
                {
                    if (File.Exists(f)) try { File.Delete(f); } catch { }
                }
            }
        }

        [Fact]
        public void TestVideoExtractSecret_ExactVideoLoop()
        {
            var engine = new VideoForensicEngine();
            string tempVideo = Path.Combine(Path.GetTempPath(), $"vid_exact_test_{Guid.NewGuid():N}.avi");
            try
            {
                int w = 160, h = 160;
                string password = "TestPasswordAi123!";
                string secretMsg = "HELLO_AI_SECRET_VIDEO";

                // Create an organic silhouette mask in center
                var maskData = new bool[w * h];
                for (int y = 30; y < 130; y++)
                {
                    for (int x = 40; x < 120; x++)
                    {
                        double dx = (x - 80) / 35.0;
                        double dy = (y - 80) / 45.0;
                        if (dx * dx + dy * dy <= 1.0) maskData[y * w + x] = true;
                    }
                }
                var aiMask = new RoiMask(w, h, maskData);
                aiMask.IsOrganicSilhouette = true;

                using var writer = engine.CreateLosslessVideoWriter(tempVideo, 30, w, h);
                for (int f = 0; f < 35; f++)
                {
                    using var mat = new Mat(h, w, MatType.CV_8UC3, new Scalar(100, 150, 200));
                    if (f == 30)
                    {
                        PixelEngine pe = BmpHandler.MatToPixelEngine(mat);
                        RoiBorderMarker.AnalyzeRoi(aiMask, out int rx, out int ry, out int rw, out int rh, out _);
                        var embedRes = EmbedWorkflow.Execute(pe, aiMask, password, secretMsg, null, RoiType.AiDetection, rx, ry, rw, rh, null);
                        Assert.True(embedRes.Success, "Embedding must succeed");

                        using Mat modMat = BmpHandler.PixelEngineToMat(pe);
                        using Mat bgrMat = new Mat();
                        Cv2.CvtColor(modMat, bgrMat, ColorConversionCodes.BGRA2BGR);
                        writer.Write(bgrMat);
                    }
                    else
                    {
                        writer.Write(mat);
                    }
                }
                writer.Release();

                // Now test extraction on video with candidateFrames: { 30, 60, 90, 120, 150 }
                using var cap = new VideoCapture(tempVideo);
                Assert.True(cap.IsOpened(), "Capture must open");

                using var frame = new Mat();
                int frameIdx = 0;
                ExtractWorkflow.ExtractResult? res = null;
                var candidateFrames = new HashSet<int> { 30, 60, 90, 120, 150 };

                while (cap.Read(frame) && !frame.Empty() && frameIdx <= 35)
                {
                    if (candidateFrames.Contains(frameIdx))
                    {
                        PixelEngine pe = BmpHandler.MatToPixelEngine(frame);
                        var cand = ExtractWorkflow.Execute(pe, aiMask, password, 0, null);
                        if (cand.Success)
                        {
                            res = cand;
                            break;
                        }
                    }
                    frameIdx++;
                }

                Assert.NotNull(res);
                Assert.True(res.Success, "Extraction must succeed on frame 30");
                Assert.Equal(secretMsg, res.Message);
            }
            finally
            {
                if (File.Exists(tempVideo)) try { File.Delete(tempVideo); } catch { }
            }
        }
    }
}

