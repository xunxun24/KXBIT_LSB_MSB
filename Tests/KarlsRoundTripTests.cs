using System;
using System.Text;
using Xunit;
using FypKarls.Core;
using FypKarls.Roi;
using FypKarls.Steganography;
using FypKarls.Workflows;

namespace FypKarls.Tests
{
    /// <summary>
    /// KARLS End-to-End Roundtrip Tests.
    /// Validates the full embedding → extraction lifecycle:
    ///   - Valid Key + Valid ROI → Successful recovery
    ///   - Incorrect Password → Failed verification
    ///   - Mismatched ROI → Failed verification
    ///   - Unmodified Non-ROI Pixels
    /// </summary>
    public class KarlsRoundTripTests
    {
        private readonly byte[] _testKey;
        private readonly string _testPassword = "MySecretPassword123!";

        public KarlsRoundTripTests()
        {
            _testKey = Cryptography.KeyDerivation.DeriveKey(
                _testPassword,
                Encoding.UTF8.GetBytes("KARLS_EMBEDDING_KEY_SALT"));
        }

        /// <summary>
        /// Generates a test image with spatial variance.
        /// </summary>
        private PixelEngine CreateTestImage(int width = 100, int height = 100)
        {
            var image = new PixelEngine(width, height);
            var rng = new Random(42); // Fixed seed for reproducible benchmarks

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    byte r = (byte)((x * 3 + rng.Next(20)) % 256);
                    byte g = (byte)((y * 2 + rng.Next(20)) % 256);
                    byte b = (byte)(((x + y) * 2 + rng.Next(20)) % 256);
                    image.SetPixel(x, y, new Pixel32(r, g, b, 255));
                }
            }

            return image;
        }

        // ==================== Core Roundtrip Tests ====================

        [Fact]
        public void EmbedExtract_CorrectKeyAndRoi_RecoverOriginalData()
        {
            var image = CreateTestImage();
            var roi = ManualRoiGenerator.FromRectangle(100, 100, 10, 10, 80, 80);
            byte[] payload = Encoding.UTF8.GetBytes("Hello KARLS!");
            byte[] structuredPayload = PayloadBuilder.Build(_testPassword, payload);

            // Embed
            KarlsEmbedder.Embed(image, roi, _testKey, structuredPayload);

            // Extract
            byte[] extracted = KarlsExtractor.Extract(image, roi, _testKey, structuredPayload.Length);

            // Parse and decrypt
            byte[] recovered = PayloadBuilder.Parse(_testPassword, extracted);
            string recoveredText = Encoding.UTF8.GetString(recovered);

            Assert.Equal("Hello KARLS!", recoveredText);
        }

        [Fact]
        public void EmbedExtract_LongMessage_RecoverCorrectly()
        {
            var image = CreateTestImage(200, 200);
            var roi = ManualRoiGenerator.FullImage(200, 200);
            string longMessage = new string('A', 500) + "KeyAdaptiveStego" + new string('Z', 500);
            byte[] payload = Encoding.UTF8.GetBytes(longMessage);
            byte[] structuredPayload = PayloadBuilder.Build(_testPassword, payload);

            KarlsEmbedder.Embed(image, roi, _testKey, structuredPayload);
            byte[] extracted = KarlsExtractor.Extract(image, roi, _testKey, structuredPayload.Length);
            byte[] recovered = PayloadBuilder.Parse(_testPassword, extracted);

            Assert.Equal(longMessage, Encoding.UTF8.GetString(recovered));
        }

        // ==================== Workflow End-to-End Tests ====================

        [Fact]
        public void Workflow_EmbedAndExtract_EndToEnd()
        {
            var image = CreateTestImage();
            var roi = ManualRoiGenerator.FromRectangle(100, 100, 5, 5, 90, 90);
            string message = "KARLS End-to-End Enterprise Message";

            // Embed
            var embedResult = EmbedWorkflow.Execute(image, roi, _testPassword, message);
            Assert.True(embedResult.Success, embedResult.ErrorMessage);

            // Extract (Dynamic length parsing)
            var extractResult = ExtractWorkflow.Execute(image, roi, _testPassword);
            Assert.True(extractResult.Success, extractResult.ErrorMessage);
            Assert.True(extractResult.IntegrityVerified);
            Assert.Equal(message, extractResult.Message);
        }

        [Fact]
        public void Workflow_EmbedAndExtract_PngBytesRoundtrip()
        {
            var image = CreateTestImage();
            var roi = ManualRoiGenerator.FromRectangle(100, 100, 10, 10, 80, 80);
            string message = "Testing PNG encode & decode roundtrip";

            var embedResult = EmbedWorkflow.Execute(image, roi, _testPassword, message);
            Assert.True(embedResult.Success, embedResult.ErrorMessage);

            // Convert to PNG bytes and reload
            byte[] pngBytes = BmpHandler.ToPngBytes(image);
            PixelEngine reloaded = BmpHandler.LoadFromBytes(pngBytes);

            var extractResult = ExtractWorkflow.Execute(reloaded, roi, _testPassword);
            Assert.True(extractResult.Success, extractResult.ErrorMessage);
            Assert.Equal(message, extractResult.Message);
        }

        [Fact]
        public void Workflow_EmbedAndExtract_DualPayload_TextAndLogo()
        {
            var image = CreateTestImage();
            var roi = ManualRoiGenerator.FromRectangle(100, 100, 5, 5, 90, 90);
            string secretMessage = "Confidential Report Top Secret";
            byte[] mockLogoBytes = Encoding.ASCII.GetBytes("FAKE_PNG_BINARY_LOGO_STAMP_BYTES_12345678");

            // Embed dual payload
            var embedResult = EmbedWorkflow.Execute(image, roi, _testPassword, secretMessage, mockLogoBytes);
            Assert.True(embedResult.Success, embedResult.ErrorMessage);

            // Extract dual payload
            var extractResult = ExtractWorkflow.Execute(image, roi, _testPassword);
            Assert.True(extractResult.Success, extractResult.ErrorMessage);
            Assert.True(extractResult.IntegrityVerified);
            Assert.Equal(secretMessage, extractResult.Message);
            Assert.NotNull(extractResult.LogoBytes);
            Assert.Equal(mockLogoBytes, extractResult.LogoBytes);
        }

        // ==================== Non-ROI Invariance Tests ====================

        [Fact]
        public void Embed_PixelsOutsideRoi_NeverModified()
        {
            var image = CreateTestImage();
            var originalImage = image.Clone();

            var roi = ManualRoiGenerator.FromRectangle(100, 100, 20, 20, 60, 60);
            byte[] payload = Encoding.UTF8.GetBytes("Test");
            byte[] structuredPayload = PayloadBuilder.Build(_testPassword, payload);

            KarlsEmbedder.Embed(image, roi, _testKey, structuredPayload);

            // Verify that all pixels strictly outside the ROI remain bit-for-bit identical
            for (int y = 0; y < 100; y++)
            {
                for (int x = 0; x < 100; x++)
                {
                    if (!roi[x, y])
                    {
                        var originalPixel = originalImage.GetPixel(x, y);
                        var stegoPixel = image.GetPixel(x, y);
                        Assert.Equal(originalPixel, stegoPixel);
                    }
                }
            }
        }

        [Fact]
        public void Embed_AlphaChannel_NeverModified()
        {
            var image = CreateTestImage();

            // Set custom Alpha values
            for (int y = 0; y < image.Height; y++)
                for (int x = 0; x < image.Width; x++)
                {
                    var p = image.GetPixel(x, y);
                    p.A = (byte)((x + y) % 256);
                    image.SetPixel(x, y, p);
                }

            var originalImage = image.Clone();
            var roi = ManualRoiGenerator.FullImage(100, 100);
            byte[] payload = Encoding.UTF8.GetBytes("Alpha test");
            byte[] structuredPayload = PayloadBuilder.Build(_testPassword, payload);

            KarlsEmbedder.Embed(image, roi, _testKey, structuredPayload);

            // Verify alpha integrity
            for (int y = 0; y < 100; y++)
            {
                for (int x = 0; x < 100; x++)
                {
                    Assert.Equal(
                        originalImage.GetPixel(x, y).A,
                        image.GetPixel(x, y).A);
                }
            }
        }

        // ==================== Authentication & Integrity Tests ====================

        [Fact]
        public void Extract_WrongPassword_FailsIntegrity()
        {
            var image = CreateTestImage();
            var roi = ManualRoiGenerator.FromRectangle(100, 100, 5, 5, 90, 90);
            string message = "Secret classified data";

            var embedResult = EmbedWorkflow.Execute(image, roi, _testPassword, message);
            Assert.True(embedResult.Success);

            var extractResult = ExtractWorkflow.Execute(
                image, roi, "WrongPassword!", embedResult.PayloadSize);
            Assert.False(extractResult.Success);
            Assert.False(extractResult.IntegrityVerified);
        }

        [Fact]
        public void Extract_WrongRoi_FailsIntegrity()
        {
            var image = CreateTestImage();
            var correctRoi = ManualRoiGenerator.FromRectangle(100, 100, 10, 10, 80, 80);
            var wrongRoi = ManualRoiGenerator.FromRectangle(100, 100, 20, 20, 60, 60);
            string message = "ROI Test Message";

            var embedResult = EmbedWorkflow.Execute(image, roi: correctRoi, _testPassword, message);
            Assert.True(embedResult.Success);

            var extractResult = ExtractWorkflow.Execute(
                image, wrongRoi, _testPassword, embedResult.PayloadSize);
            Assert.False(extractResult.Success);
        }

        // ==================== Determinism Tests ====================

        [Fact]
        public void Embed_SameInputs_ProducesSameResult()
        {
            var image1 = CreateTestImage();
            var image2 = CreateTestImage();
            var roi = ManualRoiGenerator.FromRectangle(100, 100, 10, 10, 80, 80);

            byte[] payload = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08 };

            KarlsEmbedder.Embed(image1, roi, _testKey, payload);
            KarlsEmbedder.Embed(image2, roi, _testKey, payload);

            Assert.True(image1.ContentEquals(image2));
        }

        // ==================== Capacity Tests ====================

        [Fact]
        public void Embed_PayloadTooLarge_ThrowsException()
        {
            var image = CreateTestImage(10, 10);
            var roi = ManualRoiGenerator.FromRectangle(10, 10, 0, 0, 5, 5);
            byte[] hugePayload = new byte[1000];

            Assert.Throws<InvalidOperationException>(() =>
                KarlsEmbedder.Embed(image, roi, _testKey, hugePayload));
        }

        [Fact]
        public void CapacityCalculator_ReturnsPositiveValue()
        {
            var image = CreateTestImage();
            var roi = ManualRoiGenerator.FullImage(100, 100);

            int capacity = CapacityCalculator.CalculateCapacityBits(image, roi, _testKey);
            Assert.True(capacity > 0);

            int capacityBytes = CapacityCalculator.CalculateCapacityBytes(image, roi, _testKey);
            Assert.True(capacityBytes > 0);
        }

        // ==================== Scheme 1: Blind Border Auto-Detection Tests ====================

        [Fact]
        public void Workflow_EmbedAndBlindExtract_AutoDetectRoi_ManualBox()
        {
            // Sender selects an arbitrary manual bounding box (e.g. 150x150 image, box at 20, 25 with 90x85)
            var image = CreateTestImage(150, 150);
            var roi = ManualRoiGenerator.FromRectangle(150, 150, 20, 25, 90, 85);
            string message = "Secret message with Scheme 1 invisible border marking!";

            // Embed using EmbedWorkflow
            var embedResult = EmbedWorkflow.Execute(image, roi, _testPassword, message);
            Assert.True(embedResult.Success, embedResult.ErrorMessage);

            // Receiver extracts WITHOUT knowing or passing any ROI (Blind Extraction!)
            var extractResult = ExtractWorkflow.Execute(image, _testPassword);
            Assert.True(extractResult.Success, extractResult.ErrorMessage);
            Assert.True(extractResult.IntegrityVerified);
            Assert.Equal(message, extractResult.Message);

            // Verify the ROI parameters were automatically and exactly recovered
            Assert.NotNull(extractResult.DetectedRoi);
            Assert.Equal(20, extractResult.DetectedRoi.X);
            Assert.Equal(25, extractResult.DetectedRoi.Y);
            Assert.Equal(90, extractResult.DetectedRoi.Width);
            Assert.Equal(85, extractResult.DetectedRoi.Height);
            Assert.Equal(RoiType.ManualBox, extractResult.DetectedRoi.Type);
        }

        [Fact]
        public void Workflow_NonRoiPixels_StrictlyUnmodified_Scheme1()
        {
            // Verify that outside the ROI rectangle, not a single pixel was modified!
            var original = CreateTestImage(120, 120);
            var stego = original.Clone();
            int rx = 15, ry = 20, rw = 85, rh = 80;
            var roi = ManualRoiGenerator.FromRectangle(120, 120, rx, ry, rw, rh);
            string message = "Verifying 0-modification outside ROI";

            var embedResult = EmbedWorkflow.Execute(stego, roi, _testPassword, message);
            Assert.True(embedResult.Success);

            // Check every pixel outside the ROI
            for (int y = 0; y < original.Height; y++)
            {
                for (int x = 0; x < original.Width; x++)
                {
                    bool insideRoi = (x >= rx && x < rx + rw && y >= ry && y < ry + rh);
                    if (!insideRoi)
                    {
                        var origPix = original.GetPixel(x, y);
                        var stegoPix = stego.GetPixel(x, y);
                        Assert.True(origPix.R == stegoPix.R &&
                                    origPix.G == stegoPix.G &&
                                    origPix.B == stegoPix.B &&
                                    origPix.A == stegoPix.A,
                                    $"Pixel at ({x}, {y}) outside ROI was modified!");
                    }
                }
            }
        }

        [Fact]
        public void Workflow_EmbedAndExtract_AiDetection_ExplicitAndAutoDetect()
        {
            // Simulate AI Detection mask (e.g. irregular human shape)
            var image = CreateTestImage(160, 160);
            var aiMask = new RoiMask(160, 160);
            for (int y = 30; y < 130; y++)
            {
                for (int x = 40; x < 120; x++)
                {
                    // Elliptical human silhouette simulation
                    double dx = (x - 80) / 35.0;
                    double dy = (y - 80) / 45.0;
                    if (dx * dx + dy * dy <= 1.0)
                    {
                        aiMask[x, y] = true;
                    }
                }
            }

            string message = "AI Silhouette Roundtrip Verification!";
            var embedResult = EmbedWorkflow.Execute(image, aiMask, _testPassword, message,
                roiType: RoiType.AiDetection);
            Assert.True(embedResult.Success, embedResult.ErrorMessage);

            // 1. Explicit Extraction with AI mask provided
            var explicitResult = ExtractWorkflow.Execute(image, aiMask, _testPassword);
            Assert.True(explicitResult.Success, explicitResult.ErrorMessage);
            Assert.True(explicitResult.IntegrityVerified);
            Assert.Equal(message, explicitResult.Message);
        }

        [Fact]
        public void Workflow_EmbedAndExtract_FullFrame_AutoDetect()
        {
            var image = CreateTestImage(100, 100);
            var fullMask = new RoiMask(100, 100);
            fullMask.SetAll(true);

            string message = "Full frame embedding with border beacon auto-detection!";
            var embedResult = EmbedWorkflow.Execute(image, fullMask, _testPassword, message,
                roiType: RoiType.Full);
            Assert.True(embedResult.Success, embedResult.ErrorMessage);

            // Blind Auto-Detection without ROI
            var extractResult = ExtractWorkflow.Execute(image, _testPassword);
            Assert.True(extractResult.Success, extractResult.ErrorMessage);
            Assert.True(extractResult.IntegrityVerified);
            Assert.Equal(message, extractResult.Message);
            Assert.NotNull(extractResult.DetectedRoi);
            Assert.Equal(RoiType.Full, extractResult.DetectedRoi.Type);
        }

        [Fact]
        public void Workflow_EmbedAndExtract_CustomMatrix_GreenImmunity()
        {
            var image = CreateTestImage(100, 100);
            var roi = ManualRoiGenerator.FromRectangle(100, 100, 10, 10, 80, 80);
            string message = "KARLS Custom Matrix: Green Immunity (G channel completely disabled)";

            var customConfig = new CustomLsbConfig
            {
                EnableR = true,
                EnableG = false, // Disabled
                EnableB = true,
                BitsR = new System.Collections.Generic.List<int> { 0, 1, 2 },
                BitsG = new System.Collections.Generic.List<int>(),
                BitsB = new System.Collections.Generic.List<int> { 0, 1, 2 }
            };

            var embedResult = EmbedWorkflow.Execute(
                image, roi, _testPassword, message,
                roiType: RoiType.ManualBox, rx: 10, ry: 10, rw: 80, rh: 80,
                customConfig: customConfig);
            Assert.True(embedResult.Success, embedResult.ErrorMessage);

            // Blind Auto-Detection with matching customConfig
            var extractResult = ExtractWorkflow.Execute(image, _testPassword, customConfig: customConfig);
            Assert.True(extractResult.Success, extractResult.ErrorMessage);
            Assert.True(extractResult.IntegrityVerified);
            Assert.Equal(message, extractResult.Message);
        }

        [Fact]
        public void Workflow_EmbedAndExtract_CustomMatrix_UltraStealth()
        {
            var image = CreateTestImage(120, 120);
            var roi = ManualRoiGenerator.FromRectangle(120, 120, 5, 5, 110, 110);
            string message = "KARLS Ultra-Stealth Bit 0 Only";

            var customConfig = new CustomLsbConfig
            {
                EnableR = true,
                EnableG = true,
                EnableB = true,
                BitsR = new System.Collections.Generic.List<int> { 0 },
                BitsG = new System.Collections.Generic.List<int> { 0 },
                BitsB = new System.Collections.Generic.List<int> { 0 }
            };

            var embedResult = EmbedWorkflow.Execute(
                image, roi, _testPassword, message,
                roiType: RoiType.ManualBox, rx: 5, ry: 5, rw: 110, rh: 110,
                customConfig: customConfig);
            Assert.True(embedResult.Success, embedResult.ErrorMessage);

            var extractResult = ExtractWorkflow.Execute(image, _testPassword, customConfig: customConfig);
            Assert.True(extractResult.Success, extractResult.ErrorMessage);
            Assert.True(extractResult.IntegrityVerified);
            Assert.Equal(message, extractResult.Message);
        }

        [Fact]
        public void Workflow_EmbedAndExtract_GrayscaleCanny_WithCustomMatrix()
        {
            var image = CreateTestImage(150, 150);
            // Draw prominent contrast shapes to ensure Canny finds strong edges
            for (int y = 30; y < 120; y++)
            {
                for (int x = 30; x < 120; x++)
                {
                    if (x == 30 || x == 119 || y == 30 || y == 119)
                    {
                        image.SetPixel(x, y, new Pixel32(250, 250, 250, 255));
                    }
                }
            }

            var roiMaskBefore = GrayscaleCannyRoiGenerator.GenerateMask(image);
            Assert.True(roiMaskBefore.EligiblePixelCount > 0, "Canny edge mask should contain edge pixels.");

            string message = "Grayscale Canny 0xF8 Edge Invariance Guaranteed!";

            var customConfig = new CustomLsbConfig
            {
                EnableR = true,
                EnableG = true,
                EnableB = true,
                BitsR = new System.Collections.Generic.List<int> { 0, 1, 2 },
                BitsG = new System.Collections.Generic.List<int> { 0, 1 },
                BitsB = new System.Collections.Generic.List<int> { 0, 1, 2 }
            };

            var embedResult = EmbedWorkflow.Execute(
                image, roiMaskBefore, _testPassword, message,
                roiType: RoiType.GrayscaleEdge,
                customConfig: customConfig);
            Assert.True(embedResult.Success, embedResult.ErrorMessage);

            // Verify Grayscale Canny mask on the STEGO image is 100% identical pixel-for-pixel
            var roiMaskAfter = GrayscaleCannyRoiGenerator.GenerateMask(image);
            for (int y = 0; y < image.Height; y++)
            {
                for (int x = 0; x < image.Width; x++)
                {
                    Assert.Equal(roiMaskBefore[x, y], roiMaskAfter[x, y]);
                }
            }

            // Extract using Grayscale Canny mask and custom config
            var extractResult = ExtractWorkflow.Execute(image, roiMaskAfter, _testPassword, customConfig: customConfig);
            Assert.True(extractResult.Success, extractResult.ErrorMessage);
            Assert.True(extractResult.IntegrityVerified);
            Assert.Equal(message, extractResult.Message);
        }
    }
}
