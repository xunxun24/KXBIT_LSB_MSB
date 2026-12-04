using System;
using System.IO;
using System.Text;
using Xunit;
using FypKarls.Auth;
using FypKarls.Cryptography;
using FypKarls.Video;
using FypKarls.Core;
using FypKarls.Roi;
using FypKarls.Workflows;
using FypKarls.Steganography;
using OpenCvSharp;

namespace FypKarls.Tests
{
    /// <summary>Integration & unit tests for RBAC forensic DRM, FFV1 video steganography, LUT capacity, audio muxing, and blind matrix extraction.</summary>
    public class VideoForensicTests
    {
        // --- 1. Auth & Multi-Tier RBAC Cryptographic Payloads ---

        [Fact]
        public void AuthService_SeededAccounts_LoginSuccessfully()
        {
            var auth = new AuthService();

            var (admOk, admTok, admUser, _) = auth.Login("admin@karls.io", "AdminPass123!");
            Assert.True(admOk);
            Assert.Equal(UserRole.Admin, admUser!.Role);
            Assert.NotNull(auth.ValidateToken(admTok));

            var (mgrOk, _, mgrUser, _) = auth.Login("manager@karls.io", "ManagerPass123!");
            Assert.True(mgrOk);
            Assert.Equal(UserRole.Manager, mgrUser!.Role);

            var (empOk, _, empUser, _) = auth.Login("employee@karls.io", "EmployeePass123!");
            Assert.True(empOk);
            Assert.Equal(UserRole.Employee, empUser!.Role);
        }

        [Fact]
        public void AuthService_RegisterNewUser_AndLoginWorks()
        {
            var auth = new AuthService();
            string email = $"test_{Guid.NewGuid():N}@netflix.com";

            var (regOk, regTok, regUser, _) = auth.Register("Test Auditor", email, "SecurePass999!", UserRole.Distributor, "Auditing");
            Assert.True(regOk);
            Assert.Equal(UserRole.Distributor, regUser!.Role);

            var (logOk, logTok, logUser, _) = auth.Login(email, "SecurePass999!");
            Assert.True(logOk);
            Assert.Equal("Test Auditor", logUser!.Username);

            var (badOk, _, _, _) = auth.Login(email, "WrongPassword!");
            Assert.False(badOk);
        }

        [Fact]
        public void MultiTierPayload_DecryptsCorrectlyForEachRole()
        {
            string empPass = "EmpKey123!";
            string empData = "Employee Notice: General project timeline is Q3 2026.";

            string mgrPass = "MgrSecret456!";
            string mgrData = "Manager Confidential: Total allocated project budget is $3,500,000.";

            string admPass = "AdmMaster789!";
            string admData = "Admin Top Secret: Server root keys & master database certificates.";
            byte[] admLogo = Encoding.UTF8.GetBytes("MOCK_ADMIN_SEAL_IMAGE_BYTES");

            byte[] multiTierPayload = LayeredPayloadBuilder.BuildMultiTier(
                empPass, empData,
                mgrPass, mgrData,
                admPass, admData, admLogo);

            Assert.NotNull(multiTierPayload);
            Assert.True(multiTierPayload.Length > 100);

            // Decrypt as Employee
            var empResult = LayeredPayloadBuilder.DecryptMultiTier(multiTierPayload, empPass);
            Assert.True(empResult.Success);
            Assert.Contains("Employee", empResult.Tier);
            Assert.Equal(empData, empResult.EmployeeData);
            Assert.Empty(empResult.ManagerData);
            Assert.Empty(empResult.AdminData);

            // Decrypt as Manager
            var mgrResult = LayeredPayloadBuilder.DecryptMultiTier(multiTierPayload, mgrPass);
            Assert.True(mgrResult.Success);
            Assert.Contains("Manager", mgrResult.Tier);
            Assert.Equal(mgrData, mgrResult.ManagerData);
            Assert.Empty(mgrResult.AdminData);

            // Decrypt as Admin
            var admResult = LayeredPayloadBuilder.DecryptMultiTier(multiTierPayload, admPass);
            Assert.True(admResult.Success);
            Assert.Contains("Admin", admResult.Tier);
            Assert.Equal(admData, admResult.AdminData);
            Assert.NotNull(admResult.AdminLogoBytes);
            Assert.Equal("MOCK_ADMIN_SEAL_IMAGE_BYTES", Encoding.UTF8.GetString(admResult.AdminLogoBytes));

            // Decrypt with Invalid Password
            var badResult = LayeredPayloadBuilder.DecryptMultiTier(multiTierPayload, "HackerPassword!");
            Assert.False(badResult.Success);
        }

        [Fact]
        public void VideoForensicEngine_ProcessVideoFrame_EmbedAndExtractForensicDrm_Roundtrip()
        {
            int w = 320, h = 240;
            byte[] rgba = new byte[w * h * 4];
            for (int i = 0; i < rgba.Length; i += 4)
            {
                rgba[i + 0] = 120; // R
                rgba[i + 1] = 180; // G
                rgba[i + 2] = 220; // B
                rgba[i + 3] = 255; // A
            }
            var pe = new PixelEngine(w, h, rgba);

            var engine = new VideoForensicEngine();
            string masterPass = "NetflixMasterPass2026!";
            string custId = "10002";
            string custName = "Bob Studios Global";
            byte[] mockLogo = Encoding.UTF8.GetBytes("NETFLIX_DIGITAL_WATERMARK_LOGO");

            var meta = new ForensicMetadata
            {
                CustomerId = custId,
                CustomerName = custName,
                DistributionTimestamp = "2026-08-22 22:00:00 UTC",
                Platform = "KARLS Netflix DRM Platform"
            };

            bool ok = engine.ProcessVideoFrame(pe, masterPass, meta, mockLogo, out string err);
            Assert.True(ok, "ProcessVideoFrame failed: " + err);

            var extractRes = engine.ExtractFromVideoFrame(pe, masterPass);
            Assert.True(extractRes.Success, "ExtractFromVideoFrame failed: " + extractRes.ErrorMessage);
            Assert.True(extractRes.IsForensicDrm);
            Assert.NotNull(extractRes.ForensicInfo);
            Assert.Equal(custId, extractRes.ForensicInfo!.CustomerId);
            Assert.Equal(custName, extractRes.ForensicInfo.CustomerName);
            Assert.True(extractRes.IntegrityVerified);
            Assert.NotNull(extractRes.ExtractedLogoBytes);
            Assert.Equal("NETFLIX_DIGITAL_WATERMARK_LOGO", Encoding.UTF8.GetString(extractRes.ExtractedLogoBytes));
        }

        [Fact]
        public void DynamicEphemeralSession_LeaseExpiryAndProvenance_Verified()
        {
            int w = 320, h = 240;
            byte[] rgba = new byte[w * h * 4];
            for (int i = 0; i < rgba.Length; i += 4)
            {
                rgba[i + 0] = 140;
                rgba[i + 1] = 170;
                rgba[i + 2] = 210;
                rgba[i + 3] = 255;
            }
            var pe = new PixelEngine(w, h, rgba);

            var engine = new VideoForensicEngine();
            string masterPass = "MasterKey2026!";
            string expectedSession = "TX-10003-8F92AC";
            string expectedIp = "192.168.1.105";
            string expectedDevice = "4C4C4544-004E-4C10-8033-C6C04F534C33";

            DateTime now = DateTime.UtcNow.AddHours(8);
            DateTime expiryActive = now.AddHours(72);
            DateTime expiryExpired = now.AddHours(-2);

            var meta = new ForensicMetadata
            {
                UserId = "10003",
                UserName = "John Doe",
                Email = "employee@karls.io",
                Department = "Media Operations",
                Role = "Employee",
                DistributionTimestamp = now.ToString("yyyy-MM-dd HH:mm:ss 'MYT (UTC+8)'"),
                SessionId = expectedSession,
                ClientIp = expectedIp,
                DeviceFingerprint = expectedDevice,
                ExpiryTimestamp = expiryActive.ToString("yyyy-MM-dd HH:mm:ss 'MYT (UTC+8)'"),
                LeaseHours = 72
            };

            Assert.False(meta.CheckIfExpired(now), "72h lease should not be expired at creation time.");

            // Verify expired condition
            meta.ExpiryTimestamp = expiryExpired.ToString("yyyy-MM-dd HH:mm:ss 'MYT (UTC+8)'");
            Assert.True(meta.CheckIfExpired(now), "-2h lease should be identified as expired.");
            Assert.Contains("EXPIRED", meta.GetSessionAuditSummary());

            // Set back to active for roundtrip test
            meta.ExpiryTimestamp = expiryActive.ToString("yyyy-MM-dd HH:mm:ss 'MYT (UTC+8)'");

            bool ok = engine.ProcessVideoFrame(pe, masterPass, meta, null, out string err);
            Assert.True(ok, "ProcessVideoFrame failed: " + err);

            var extractRes = engine.ExtractFromVideoFrame(pe, masterPass);
            Assert.True(extractRes.Success);
            Assert.NotNull(extractRes.ForensicInfo);
            Assert.Equal("10003", extractRes.ForensicInfo!.UserId);
            Assert.Equal("John Doe", extractRes.ForensicInfo.UserName);
            Assert.Equal(expectedSession, extractRes.ForensicInfo.SessionId);
            Assert.Equal(expectedIp, extractRes.ForensicInfo.ClientIp);
            Assert.Equal(expectedDevice, extractRes.ForensicInfo.DeviceFingerprint);
            Assert.False(extractRes.ForensicInfo.CheckIfExpired(now));
        }

        // --- 2. Lossless FFV1 Video Embedding, Auto-ROI & Strict Matrix Rejection ---

        [Fact]
        public void VideoStego_LosslessVideoFile_RoundtripTest()
        {
            int w = 320, h = 240;
            string tempVideo = Path.Combine(Path.GetTempPath(), $"test_lossless_{Guid.NewGuid():N}.avi");
            try
            {
                var engine = new VideoForensicEngine();
                using var writer = engine.CreateLosslessVideoWriter(tempVideo, 30, w, h);
                Assert.True(writer.IsOpened(), "VideoWriter failed to open");

                // Create a test frame
                byte[] rgba = new byte[w * h * 4];
                for (int i = 0; i < rgba.Length; i += 4)
                {
                    rgba[i + 0] = 120; // R
                    rgba[i + 1] = 180; // G
                    rgba[i + 2] = 220; // B
                    rgba[i + 3] = 255; // A
                }
                var pe = new PixelEngine(w, h, rgba);
                string testPassword = "TestSecretPassword123!";
                string testMessage = "Hello Video Steganography World!";
                var fullMask = new RoiMask(w, h);
                fullMask.SetRectangle(0, 0, w, h, true);

                var embedResult = EmbedWorkflow.Execute(pe, fullMask, testPassword, testMessage, null, RoiType.Full, 0, 0, w, h, null);
                Assert.True(embedResult.Success, "EmbedWorkflow failed: " + embedResult.ErrorMessage);

                using Mat modifiedMat = BmpHandler.PixelEngineToMat(pe);
                using Mat bgrMat = new Mat();
                Cv2.CvtColor(modifiedMat, bgrMat, ColorConversionCodes.BGRA2BGR);
                writer.Write(bgrMat);
                writer.Release();

                // Now read it back
                using var cap = new VideoCapture(tempVideo);
                Assert.True(cap.IsOpened(), "VideoCapture failed to open written video");

                using var readFrame = new Mat();
                bool readOk = cap.Read(readFrame);
                Assert.True(readOk && !readFrame.Empty(), "Failed to read back frame");

                // Compare pixels
                using Mat diff = new Mat();
                Cv2.Absdiff(bgrMat, readFrame, diff);
                Scalar sumDiff = Cv2.Sum(diff);
                double totalPixelDiff = sumDiff.Val0 + sumDiff.Val1 + sumDiff.Val2;

                PixelEngine readPe = BmpHandler.MatToPixelEngine(readFrame);
                var extractResult = ExtractWorkflow.Execute(readPe, fullMask, testPassword, 0, null);

                Assert.True(extractResult.Success, $"ExtractWorkflow failed: {extractResult.ErrorMessage}. Total pixel diff between written and read frame: {totalPixelDiff}");
                Assert.Equal(testMessage, extractResult.Message);
            }
            finally
            {
                if (File.Exists(tempVideo)) try { File.Delete(tempVideo); } catch { }
            }
        }

        [Fact]
        public void VideoStego_FullMatrixAndAutoRoi_RoundtripTest()
        {
            int w = 640, h = 480;
            string tempVideo = Path.Combine(Path.GetTempPath(), $"test_full_{Guid.NewGuid():N}.avi");
            try
            {
                var engine = new VideoForensicEngine();
                using var writer = engine.CreateLosslessVideoWriter(tempVideo, 30, w, h);

                // Create a realistic frame (gradients and colors)
                byte[] rgba = new byte[w * h * 4];
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        int idx = (y * w + x) * 4;
                        rgba[idx + 0] = (byte)((x * 255) / w); // R
                        rgba[idx + 1] = (byte)((y * 255) / h); // G
                        rgba[idx + 2] = (byte)(((x + y) * 128) / (w + h)); // B
                        rgba[idx + 3] = 255;
                    }
                }
                var pe = new PixelEngine(w, h, rgba);
                string password = "MySecretPassword!";
                string message = "Confidential Video Message 2026";
                var fullMask = new RoiMask(w, h);
                fullMask.SetRectangle(0, 0, w, h, true);

                // Video default config (3 bpp on R, G, B)
                var customConfig = new CustomLsbConfig
                {
                    BitsR = new() { 0, 1, 2 },
                    BitsG = new() { 0, 1, 2 },
                    BitsB = new() { 0, 1, 2 }
                };

                RoiBorderMarker.AnalyzeRoi(fullMask, out int rx, out int ry, out int rw, out int rh, out _);
                var embedResult = EmbedWorkflow.Execute(pe, fullMask, password, message, null, RoiType.Full, rx, ry, rw, rh, customConfig);
                Assert.True(embedResult.Success, "Embed failed: " + embedResult.ErrorMessage);

                using Mat modifiedMat = BmpHandler.PixelEngineToMat(pe);
                using Mat bgrMat = new Mat();
                Cv2.CvtColor(modifiedMat, bgrMat, ColorConversionCodes.BGRA2BGR);
                writer.Write(bgrMat);
                writer.Release();

                // Now read back and test auto-detection without passing customConfig
                using var cap = new VideoCapture(tempVideo);
                using var readFrame = new Mat();
                Assert.True(cap.Read(readFrame), "Failed to read frame");

                PixelEngine readPe = BmpHandler.MatToPixelEngine(readFrame);

                // If customConfig is null, auto-probe candidate configurations!
                var candidateConfigs = new List<CustomLsbConfig?>
                {
                    null, // default 1 bpp
                    new CustomLsbConfig { BitsR = new() { 0, 1, 2 }, BitsG = new() { 0, 1, 2 }, BitsB = new() { 0, 1, 2 } }, // 3 bpp full matrix
                    new CustomLsbConfig { BitsR = new() { 0, 1 }, BitsG = new() { 0, 1 }, BitsB = new() { 0, 1 } }, // 2 bpp
                    new CustomLsbConfig { BitsR = new() { 0, 1, 2 }, BitsG = new(), BitsB = new() { 0, 1, 2 } }, // green immune
                    new CustomLsbConfig { BitsR = new() { 0 }, BitsG = new() { 0 }, BitsB = new() { 0 } } // 1 bpp explicit
                };

                ExtractWorkflow.ExtractResult? autoResult = null;
                foreach (var cfg in candidateConfigs)
                {
                    var cand = ExtractWorkflow.Execute(readPe, null, password, 0, cfg);
                    if (cand.Success)
                    {
                        autoResult = cand;
                        break;
                    }
                    cand = ExtractWorkflow.Execute(readPe, fullMask, password, 0, cfg);
                    if (cand.Success)
                    {
                        autoResult = cand;
                        break;
                    }
                }

                Assert.NotNull(autoResult);
                Assert.True(autoResult.Success, "Auto-probing candidate configs succeeded!");
                Assert.Equal(message, autoResult.Message);
            }
            finally
            {
                if (File.Exists(tempVideo)) try { File.Delete(tempVideo); } catch { }
            }
        }

        [Fact]
        public void VideoSecretExtraction_MismatchedMatrix_StrictlyFails()
        {
            string tempVideo = Path.Combine(Path.GetTempPath(), $"karls_matrix_mismatch_{Guid.NewGuid():N}.avi");
            try
            {
                int w = 320;
                int h = 240;
                byte[] rgba = new byte[w * h * 4];
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        int idx = (y * w + x) * 4;
                        rgba[idx + 0] = (byte)((x * 255) / w);
                        rgba[idx + 1] = (byte)((y * 255) / h);
                        rgba[idx + 2] = (byte)(((x + y) * 128) / (w + h));
                        rgba[idx + 3] = 255;
                    }
                }
                var pe = new PixelEngine(w, h, rgba);
                string password = "MatrixStrictTest123!";
                string message = "TOP SECRET: STRICT BIT PLANE ENFORCEMENT";

                var fullMask = new RoiMask(w, h);
                fullMask.SetRectangle(0, 0, w, h, true);

                // Embedded using 9 bpp Full Matrix
                var embedConfig = new CustomLsbConfig
                {
                    BitsR = new() { 0, 1, 2 },
                    BitsG = new() { 0, 1, 2 },
                    BitsB = new() { 0, 1, 2 }
                };

                RoiBorderMarker.AnalyzeRoi(fullMask, out int rx, out int ry, out int rw, out int rh, out _);
                var embedRes = EmbedWorkflow.Execute(pe, fullMask, password, message, null, RoiType.Full, rx, ry, rw, rh, embedConfig);
                Assert.True(embedRes.Success, "Embedding succeeded");

                using var writer = new VideoWriter(tempVideo, FourCC.FromString("FFV1"), 10, new Size(w, h), true);
                using Mat modifiedMat = BmpHandler.PixelEngineToMat(pe);
                using Mat bgrMat = new Mat();
                Cv2.CvtColor(modifiedMat, bgrMat, ColorConversionCodes.BGRA2BGR);
                writer.Write(bgrMat);
                writer.Release();

                // Read frame back
                using var cap = new VideoCapture(tempVideo);
                using var readFrame = new Mat();
                Assert.True(cap.Read(readFrame), "Frame read failed");
                PixelEngine readPe = BmpHandler.MatToPixelEngine(readFrame);

                // 1. Mismatched matrix: 7 bpp (BitsR=[0,1], BitsG=[0,1], BitsB=[0,1,2])
                var mismatchedConfig = new CustomLsbConfig
                {
                    BitsR = new() { 0, 1 },
                    BitsG = new() { 0, 1 },
                    BitsB = new() { 0, 1, 2 }
                };

                var failResult = ExtractWorkflow.Execute(readPe, fullMask, password, 0, mismatchedConfig);
                Assert.False(failResult.Success, "Extraction MUST FAIL when bit-plane matrix does not match embedded matrix!");

                // 2. Matching matrix: 9 bpp Full Matrix
                var matchingResult = ExtractWorkflow.Execute(readPe, fullMask, password, 0, embedConfig);
                Assert.True(matchingResult.Success, "Extraction MUST SUCCEED when bit-plane matrix matches!");
                Assert.Equal(message, matchingResult.Message);
            }
            finally
            {
                if (File.Exists(tempVideo)) try { File.Delete(tempVideo); } catch { }
            }
        }

        [Fact]
        public void VideoLosslessWriter_UntouchedFrame_HasZeroDiff()
        {
            var engine = new VideoForensicEngine();
            string tempVideo = Path.Combine(Path.GetTempPath(), $"lossless_test_{Guid.NewGuid():N}.avi");
            try
            {
                int w = 120, h = 120;
                using var writer = engine.CreateLosslessVideoWriter(tempVideo, 30, w, h);
                using var origMat = new Mat(h, w, MatType.CV_8UC3, new Scalar(45, 120, 210));
                writer.Write(origMat);
                writer.Release();

                using var cap = new VideoCapture(tempVideo);
                using var readMat = new Mat();
                Assert.True(cap.Read(readMat), "Read frame failed");

                using var diffMat = new Mat();
                Cv2.Absdiff(origMat, readMat, diffMat);
                Scalar sum = Cv2.Sum(diffMat);
                Assert.Equal(0, sum.Val0 + sum.Val1 + sum.Val2);
            }
            finally
            {
                if (File.Exists(tempVideo)) try { File.Delete(tempVideo); } catch { }
            }
        }

        [Fact]
        public void VideoSecretExtraction_AiDetection_RoundTrip()
        {
            var engine = new VideoForensicEngine();
            string tempVideo = Path.Combine(Path.GetTempPath(), $"vid_ai_test_{Guid.NewGuid():N}.avi");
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
                        // Circle/oval shape
                        double dx = (x - 80) / 35.0;
                        double dy = (y - 80) / 45.0;
                        if (dx * dx + dy * dy <= 1.0)
                        {
                            maskData[y * w + x] = true;
                        }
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

                // Now test extraction on video
                using var cap = new VideoCapture(tempVideo);
                Assert.True(cap.IsOpened(), "Capture must open");

                using var frame = new Mat();
                int frameIdx = 0;
                ExtractWorkflow.ExtractResult? res = null;
                var candidateFrames = new HashSet<int> { 30, 60, 90, 120, 150, 0 };

                while (cap.Read(frame) && !frame.Empty() && frameIdx <= 35)
                {
                    if (candidateFrames.Contains(frameIdx))
                    {
                        PixelEngine pe = BmpHandler.MatToPixelEngine(frame);
                        // Extract with explicit AI mask
                        var cand = ExtractWorkflow.Execute(pe, aiMask, password);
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

        // --- 3. LUT Capacity Analysis, Selector Consistency & FFmpeg Audio/Trim Pipelines ---

        [Fact]
        public void AnalyzeVideoIntervalCapacity_FindsMinimumValidFrame_BasedOnTemporalInterval()
        {
            string tempVideo = Path.Combine(Path.GetTempPath(), $"test_interval_cap_{Guid.NewGuid():N}.avi");
            try
            {
                var engine = new VideoForensicEngine();
                int w = 200, h = 200;
                using var writer = engine.CreateLosslessVideoWriter(tempVideo, 30, w, h);

                // Frame 0, 2, 4: High-edge grid across entire frame (largest Canny ROI)
                // Frame 1: Small 40x40 center edge box (smallest Canny ROI -> bottleneck for interval=1)
                // Frame 3: Medium 100x100 center edge box (medium Canny ROI -> bottleneck for interval=3)
                for (int f = 0; f < 5; f++)
                {
                    using var mat = new Mat(h, w, MatType.CV_8UC3, new Scalar(128, 128, 128));
                    if (f == 0 || f == 2 || f == 4)
                    {
                        for (int y = 10; y < h - 10; y += 14)
                        {
                            Cv2.Rectangle(mat, new Rect(10, y, w - 20, 6), new Scalar(255, 255, 255), -1);
                        }
                    }
                    else if (f == 1)
                    {
                        Cv2.Rectangle(mat, new Rect(80, 80, 40, 40), new Scalar(255, 255, 255), -1);
                    }
                    else if (f == 3)
                    {
                        Cv2.Rectangle(mat, new Rect(50, 50, 100, 100), new Scalar(255, 255, 255), -1);
                    }
                    writer.Write(mat);
                }
                writer.Release();

                byte[] key = KeyDerivation.DeriveKey("IntervalCapKey123!", Encoding.UTF8.GetBytes("KARLS_EMBEDDING_KEY_SALT"));
                string sessionKey = "test_vsid_" + Guid.NewGuid().ToString("N");

                var resInt1 = VideoIntervalCapacityAnalyzer.AnalyzeVideoIntervalCapacityFromFile(
                    tempVideo, 1, "canny", 0, 0, 0, 0, key, null, sessionKey);

                Assert.True(resInt1.Success);
                Assert.True(resInt1.UsedIntervalScan);
                Assert.Equal(5, resInt1.EstimatedEmbeddedFrames);
                Assert.Equal(5, resInt1.ValidEmbeddedFrames);
                Assert.Equal(0, resInt1.SkippedEmptyFrames);
                Assert.Equal(1, resInt1.MinFrameIndex);
                Assert.True(resInt1.SingleFrameCapacityBytes > 0);
                Assert.True(resInt1.SingleFrameCapacityBytes < resInt1.MaxFrameCapacityBytes);

                var resInt3 = VideoIntervalCapacityAnalyzer.AnalyzeVideoIntervalCapacityFromFile(
                    tempVideo, 3, "canny", 0, 0, 0, 0, key, null, sessionKey);

                Assert.True(resInt3.Success);
                Assert.Equal(2, resInt3.EstimatedEmbeddedFrames); // Frames 0 and 3
                Assert.Equal(3, resInt3.MinFrameIndex);
                Assert.True(resInt3.SingleFrameCapacityBytes > resInt1.SingleFrameCapacityBytes);
                Assert.True(resInt3.RoiCoveragePercent > resInt1.RoiCoveragePercent);

                var resInt2 = VideoIntervalCapacityAnalyzer.AnalyzeVideoIntervalCapacityFromFile(
                    tempVideo, 2, "canny", 0, 0, 0, 0, key, null, sessionKey);

                Assert.True(resInt2.Success);
                Assert.Equal(3, resInt2.EstimatedEmbeddedFrames); // Frames 0, 2, 4
                Assert.True(resInt2.MinFrameIndex == 0 || resInt2.MinFrameIndex == 2 || resInt2.MinFrameIndex == 4);
                Assert.True(resInt2.SingleFrameCapacityBytes > resInt3.SingleFrameCapacityBytes);
                Assert.True(resInt2.RoiCoveragePercent > resInt3.RoiCoveragePercent);
            }
            finally
            {
                if (File.Exists(tempVideo)) try { File.Delete(tempVideo); } catch { }
            }
        }

        [Fact]
        public void KarlsSelector_DecideTotalBits_MatchesDecideIdentically()
        {
            byte[] key = KeyDerivation.DeriveKey("FastPathEquivKey!", Encoding.UTF8.GetBytes("KARLS_EMBEDDING_KEY_SALT"));
            var configs = new CustomLsbConfig?[]
            {
                null,
                new CustomLsbConfig { EnableR = true, EnableG = true, EnableB = true, BitsR = new() { 0, 1, 2 }, BitsG = new() { 0, 1, 2 }, BitsB = new() { 0, 1, 2 } },
                new CustomLsbConfig { EnableR = true, EnableG = false, EnableB = true, BitsR = new() { 0, 1, 2 }, BitsG = new(), BitsB = new() { 0, 2 } },
                new CustomLsbConfig { EnableR = true, EnableG = true, EnableB = true, BitsR = new() { 0 }, BitsG = new() { 0 }, BitsB = new() { 0 } },
                new CustomLsbConfig { EnableR = false, EnableG = false, EnableB = true, BitsR = new(), BitsG = new(), BitsB = new() { 0, 1, 2 } },
                new CustomLsbConfig { EnableR = false, EnableG = false, EnableB = false, BitsR = new(), BitsG = new(), BitsB = new() }
            };

            foreach (var cfg in configs)
            {
                var norm = cfg != null ? new KarlsSelector.NormalizedCustomConfig(cfg) : null;
                foreach (ComplexityLevel level in Enum.GetValues(typeof(ComplexityLevel)))
                {
                    for (int y = 0; y < 8; y++)
                    {
                        for (int x = 0; x < 12; x++)
                        {
                            int expected = KarlsSelector.Decide(key, x, y, level, cfg).TotalBits;
                            int actual = KarlsSelector.DecideTotalBits(key, x, y, level, norm);
                            Assert.Equal(expected, actual);
                        }
                    }
                }
            }
        }

        [Fact]
        public void VideoAudioPreserver_SilentSource_ReportsNoAudioAndLeavesAviIntact()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"karls_audiotest_silent_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string aviOut = Path.Combine(tempDir, "stego.avi");
            string silentSrc = Path.Combine(tempDir, "source.avi");
            try
            {
                var engine = new VideoForensicEngine();
                using (var w1 = engine.CreateLosslessVideoWriter(aviOut, 15, 64, 64))
                using (var w2 = engine.CreateLosslessVideoWriter(silentSrc, 15, 64, 64))
                using (var mat = new Mat(64, 64, MatType.CV_8UC3, new Scalar(90, 120, 150)))
                {
                    w1.Write(mat);
                    w2.Write(mat);
                }

                var res = VideoAudioPreserver.TryPreserveAudio(aviOut, silentSrc);
                Assert.False(res.SourceHasAudio);
                Assert.False(res.AudioPreserved);
                Assert.True(File.Exists(aviOut));
                Assert.True(new FileInfo(aviOut).Length > 0);
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }

        [Fact]
        public void VideoAudioPreserver_AudioSource_PreservesAudioAndLsbPayloadBitPerfectly()
        {
            string ffmpeg = VideoAudioPreserver.ResolveFfmpegPath();
            string tempDir = Path.Combine(Path.GetTempPath(), $"karls_audiotest_mux_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string stegoAvi = Path.Combine(tempDir, "stego.avi");
            string sourceMp4 = Path.Combine(tempDir, "source_with_audio.mp4");

            try
            {
                // 1. Create a carrier video with a real AAC audio track via FFmpeg
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = ffmpeg,
                    Arguments = $"-y -f lavfi -i color=c=blue:s=160x120:d=0.4:r=10 -f lavfi -i sine=frequency=440:duration=0.4 -c:v libx264 -pix_fmt yuv420p -c:a aac -shortest \"{sourceMp4}\"",
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var proc = System.Diagnostics.Process.Start(psi))
                {
                    Assert.NotNull(proc);
                    string stderr = proc!.StandardError.ReadToEnd();
                    bool exited = proc.WaitForExit(15000);
                    Assert.True(exited, $"FFmpeg timed out: {stderr}");
                    Assert.Equal(0, proc.ExitCode);
                }

                // 2. Embed secret payload into frame pixels and write lossless FFV1 AVI
                int w = 160, h = 120;
                var pe = new PixelEngine(w, h);
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                        pe.SetPixel(x, y, new Pixel32((byte)((x * 3) % 255), (byte)((y * 5) % 255), 140, 255));

                var fullMask = new RoiMask(w, h);
                fullMask.SetRectangle(0, 0, w, h, true);
                const string secretText = "Top Secret Audio Video Sync Test!";
                const string password = "AudioMuxPassword123!";
                var embedRes = EmbedWorkflow.Execute(pe, fullMask, password, secretText);
                Assert.True(embedRes.Success);

                var engine = new VideoForensicEngine();
                using (var writer = engine.CreateLosslessVideoWriter(stegoAvi, 10, w, h))
                using (var bgra = BmpHandler.PixelEngineToMat(pe))
                using (var bgr = new Mat())
                {
                    Cv2.CvtColor(bgra, bgr, ColorConversionCodes.BGRA2BGR);
                    for (int i = 0; i < 4; i++) writer.Write(bgr);
                }

                // 3. Preserve audio track via FFmpeg -c:v copy
                var muxRes = VideoAudioPreserver.TryPreserveAudio(stegoAvi, sourceMp4, ffmpeg);
                Assert.True(muxRes.SourceHasAudio);
                Assert.True(muxRes.AudioPreserved, muxRes.ErrorMessage ?? muxRes.AudioCodecInfo);
                Assert.NotNull(VideoAudioPreserver.DetectSourceAudioCodec(stegoAvi, ffmpeg));

                // 4. Verify OpenCV still decodes exact LSB payload bit-perfectly after audio remux
                using var cap = new VideoCapture(stegoAvi);
                Assert.True(cap.IsOpened());
                using var frame0 = new Mat();
                Assert.True(cap.Read(frame0) && !frame0.Empty());
                var peOut = BmpHandler.MatToPixelEngine(frame0);
                var extractRes = ExtractWorkflow.Execute(peOut, fullMask, password);
                Assert.True(extractRes.Success, extractRes.ErrorMessage);
                Assert.True(extractRes.IntegrityVerified);
                Assert.Equal(secretText, extractRes.Message);
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }

        // --- 4. Trimming Fallback & Password-Only Blind Matrix Recovery ---

        [Fact]
        public void VideoTrimmer_TrimVideoSegment_TrimsDurationAndPreservesAudioAndFallback()
        {
            string ffmpeg = VideoAudioPreserver.ResolveFfmpegPath();
            string tempDir = Path.Combine(Path.GetTempPath(), $"karls_trimtest_{Guid.NewGuid():N}");
            Directory.CreateDirectory(tempDir);
            string srcMp4 = Path.Combine(tempDir, "source_2s.mp4");
            string trimmedMp4 = Path.Combine(tempDir, "trimmed_1s.mp4");
            string fallbackTarget = Path.Combine(tempDir, "trimmed_fallback.mp4");

            try
            {
                // Generate 2.0s MP4 (10 fps = 20 frames) with AAC audio
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = ffmpeg,
                    Arguments = $"-y -f lavfi -i testsrc=size=160x120:rate=10:duration=2.0 -f lavfi -i sine=frequency=440:duration=2.0 -c:v libx264 -pix_fmt yuv420p -c:a aac -shortest \"{srcMp4}\"",
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var proc = System.Diagnostics.Process.Start(psi))
                {
                    Assert.NotNull(proc);
                    string err = proc!.StandardError.ReadToEnd();
                    Assert.True(proc.WaitForExit(15000), err);
                    Assert.Equal(0, proc.ExitCode);
                }

                // 1. FFmpeg path: trim [0.5s, 1.5s] -> ~1.0s (~10 frames) with audio preserved
                var res = VideoTrimmer.TrimVideoSegment(srcMp4, trimmedMp4, 0.5, 1.5, ffmpeg);
                Assert.True(res.Success, res.ErrorMessage);
                Assert.True(res.UsedFfmpeg);
                Assert.InRange(res.DurationSec, 0.8, 1.2);
                Assert.InRange(res.TotalFrames, 8, 12);
                Assert.NotNull(VideoAudioPreserver.DetectSourceAudioCodec(res.OutputPath, ffmpeg));

                // 2. OpenCV fallback path when ffmpeg executable is unavailable
                var fbRes = VideoTrimmer.TrimVideoSegment(srcMp4, fallbackTarget, 0.5, 1.5, "nonexistent_ffmpeg_binary_xyz");
                Assert.True(fbRes.Success, fbRes.ErrorMessage);
                Assert.False(fbRes.UsedFfmpeg);
                Assert.EndsWith(".avi", fbRes.OutputPath, StringComparison.OrdinalIgnoreCase);
                Assert.InRange(fbRes.TotalFrames, 8, 12);
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }

        [Fact]
        public void EmbedWorkflow_ExecutePrebuilt_CannyAndFull_RoundTripsIdentically()
        {
            int w = 200, h = 150;
            var pe = new PixelEngine(w, h);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    byte val = (x >= 40 && x < 160 && y >= 30 && y < 120) ? (byte)220 : (byte)30;
                    pe.SetPixel(x, y, new Pixel32(val, (byte)((val + x) % 255), (byte)(255 - val), 255));
                }
            }

            const string password = "FastPrebuiltKey2026!";
            const string secret = "Prebuilt fast path verification payload";
            byte[] payload = PayloadBuilder.Build(password, Encoding.UTF8.GetBytes(secret), null);
            byte[] embKey = KeyDerivation.DeriveKey(password, Encoding.UTF8.GetBytes("KARLS_EMBEDDING_KEY_SALT"));
            byte[] beaconMask = RoiBorderMarker.DeriveBeaconMask(password);

            RoiMask cannyRoi = GrayscaleCannyRoiGenerator.GenerateMask(pe);
            Assert.True(cannyRoi.EligiblePixelCount > 100);

            var res = EmbedWorkflow.ExecutePrebuilt(
                pe,
                cannyRoi,
                password,
                payload,
                embKey,
                beaconMask,
                RoiType.GrayscaleEdge,
                skipFullCapacityScan: true);

            Assert.True(res.Success, res.ErrorMessage);
            Assert.Equal(payload.Length, res.PayloadSize);

            var ext = ExtractWorkflow.Execute(pe, null, password);
            Assert.True(ext.Success, ext.ErrorMessage);
            Assert.True(ext.IntegrityVerified);
            Assert.Equal(secret, ext.Message);
        }

        [Fact]
        public void CapacityCalculator_LookupTable_MatchesStandardCalculationIdentically()
        {
            int w = 48, h = 36;
            var pe = new PixelEngine(w, h);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    pe.SetPixel(x, y, new Pixel32((byte)((x * 7) % 255), (byte)((y * 11) % 255), (byte)(((x + y) * 5) % 255), 255));

            var mask = new RoiMask(w, h);
            mask.SetRectangle(4, 3, 40, 30, true);
            byte[] key = KeyDerivation.DeriveKey("LutVerifyKey!", Encoding.UTF8.GetBytes("KARLS_EMBEDDING_KEY_SALT"));

            var configs = new CustomLsbConfig?[]
            {
                null,
                new CustomLsbConfig { EnableR = true, EnableG = false, EnableB = true, BitsR = new() { 0, 1, 2 }, BitsG = new(), BitsB = new() { 0, 2 } },
                new CustomLsbConfig { EnableR = true, EnableG = true, EnableB = true, BitsR = new() { 0 }, BitsG = new() { 0 }, BitsB = new() { 0 } }
            };

            foreach (var cfg in configs)
            {
                int expected = CapacityCalculator.CalculateCapacityBytes(pe, mask, key, cfg);
                ushort[] lut = CapacityCalculator.BuildTotalBitsLookupTable(w, h, key, cfg);
                int actual = CapacityCalculator.CalculateCapacityBytesWithLookup(pe, mask, lut);
                Assert.Equal(expected, actual);
            }
        }

        [Fact]
        public void ExtractWorkflow_PasswordOnly_AutoDetectsArbitraryRgbBitPlaneMatrixAcrossRoiModes()
        {
            int w = 240, h = 180;
            PixelEngine CreateCarrier()
            {
                var pe = new PixelEngine(w, h);
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        byte v = (x >= 40 && x < 200 && y >= 30 && y < 150) ? (byte)216 : (byte)24;
                        pe.SetPixel(x, y, new Pixel32(v, (byte)((v + x * 3) & 0xF8), (byte)((240 - v) & 0xF8), 255));
                    }
                }
                return pe;
            }

            var arbitraryConfigs = new[]
            {
                // Non-preset custom matrix: R bits 0 & 2, G bit 1 only, B disabled
                new CustomLsbConfig { EnableR = true, EnableG = true, EnableB = false, BitsR = new() { 0, 2 }, BitsG = new() { 1 }, BitsB = new() },
                // Ultra-stealth Bit 0 only
                new CustomLsbConfig { EnableR = true, EnableG = true, EnableB = true, BitsR = new() { 0 }, BitsG = new() { 0 }, BitsB = new() { 0 } },
                // Green immunity (R+B)
                new CustomLsbConfig { EnableR = true, EnableG = false, EnableB = true, BitsR = new() { 0, 1, 2 }, BitsG = new(), BitsB = new() { 0, 1, 2 } },
                // Blue heavy only
                new CustomLsbConfig { EnableR = false, EnableG = false, EnableB = true, BitsR = new(), BitsG = new(), BitsB = new() { 0, 1, 2 } }
            };

            const string password = "AutoRgbBeaconPassword2026!";

            foreach (var cfg in arbitraryConfigs)
            {
                // 1. Full Frame with password-only blind extraction
                var peFull = CreateCarrier();
                var fullMask = new RoiMask(w, h);
                fullMask.SetRectangle(0, 0, w, h, true);
                var embFull = EmbedWorkflow.Execute(peFull, fullMask, password, "Secret Full Auto RGB", null, RoiType.Full, 0, 0, w, h, cfg);
                Assert.True(embFull.Success, embFull.ErrorMessage);

                var extFull = ExtractWorkflow.Execute(peFull, null, password);
                Assert.True(extFull.Success, extFull.ErrorMessage);
                Assert.Equal("Secret Full Auto RGB", extFull.Message);
                Assert.NotNull(extFull.DetectedConfig);
                Assert.Equal(RoiBorderMarker.EncodeConfigBitmask9(cfg), RoiBorderMarker.EncodeConfigBitmask9(extFull.DetectedConfig));

                // 2. Manual Box with password-only blind extraction
                var peBox = CreateCarrier();
                var boxMask = ManualRoiGenerator.FromRectangle(w, h, 30, 25, 140, 110);
                var embBox = EmbedWorkflow.Execute(peBox, boxMask, password, "Secret Box Auto RGB", null, RoiType.ManualBox, 30, 25, 140, 110, cfg);
                Assert.True(embBox.Success, embBox.ErrorMessage);

                var extBox = ExtractWorkflow.Execute(peBox, null, password);
                Assert.True(extBox.Success, extBox.ErrorMessage);
                Assert.Equal("Secret Box Auto RGB", extBox.Message);
                Assert.Equal(RoiBorderMarker.EncodeConfigBitmask9(cfg), RoiBorderMarker.EncodeConfigBitmask9(extBox.DetectedConfig));

                // 3. Grayscale Canny silhouette with password-only blind extraction
                var peCanny = CreateCarrier();
                var cannyMask = GrayscaleCannyRoiGenerator.GenerateMask(peCanny);
                var embCanny = EmbedWorkflow.Execute(peCanny, cannyMask, password, "Canny Auto RGB", null, RoiType.GrayscaleEdge, 0, 0, 0, 0, cfg);
                Assert.True(embCanny.Success, embCanny.ErrorMessage);

                var extCanny = ExtractWorkflow.Execute(peCanny, null, password);
                Assert.True(extCanny.Success, extCanny.ErrorMessage);
                Assert.Equal("Canny Auto RGB", extCanny.Message);
                Assert.Equal(RoiBorderMarker.EncodeConfigBitmask9(cfg), RoiBorderMarker.EncodeConfigBitmask9(extCanny.DetectedConfig));
            }
        }
    }
}
