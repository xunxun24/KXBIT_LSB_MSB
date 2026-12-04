using System;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.FileProviders;
using Xunit;
using FypKarls.Controllers;
using FypKarls.Core;
using FypKarls.Models;
using FypKarls.Roi;
using FypKarls.Steganography;
using FypKarls.Workflows;

namespace FypKarls.Tests
{
    /// <summary>
    /// Expanded system, security, vision-invariance, V2 beacon, and REST API controller tests.
    /// </summary>
    public class ComprehensiveSystemTests
    {
        private const string TestPwd = "SystemVerifyKey#2026!";

        private static PixelEngine BuildRichCarrier(int w = 240, int h = 180)
        {
            var pe = new PixelEngine(w, h);
            var rng = new Random(2026);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    // Combine smooth zones with sharp synthetic step edges for Canny ROI testing
                    byte baseVal = (x > w / 4 && x < 3 * w / 4 && y > h / 4 && y < 3 * h / 4) ? (byte)210 : (byte)45;
                    byte r = (byte)((baseVal + rng.Next(24)) & 0xFF);
                    byte g = (byte)((baseVal / 2 + (x * 3) + rng.Next(20)) & 0xFF);
                    byte b = (byte)((baseVal / 3 + (y * 2) + rng.Next(20)) & 0xFF);
                    pe.SetPixel(x, y, new Pixel32(r, g, b, 255));
                }
            }
            return pe;
        }

        private static IFormFile CreateFormFile(byte[] bytes, string name, string contentType = "image/png")
        {
            var ms = new MemoryStream(bytes);
            return new FormFile(ms, 0, bytes.Length, "file", name)
            {
                Headers = new HeaderDictionary(),
                ContentType = contentType
            };
        }

        private sealed class FakeWebHostEnv : IWebHostEnvironment
        {
            public string WebRootPath { get; set; } = Directory.GetCurrentDirectory();
            public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
            public string ApplicationName { get; set; } = "FypKarls";
            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
            public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
            public string EnvironmentName { get; set; } = "Testing";
        }

        // --- 1. Custom RGB Matrix Delta Bounds & Blind Recovery ---

        [Theory]
        [InlineData("R0_G0_B0", new[] { 0 }, new[] { 0 }, new[] { 0 }, 1, 1, 1)]
        [InlineData("GreenImmunity", new[] { 0, 1, 2 }, new int[0], new[] { 0, 1, 2 }, 7, 0, 7)]
        [InlineData("BlueHeavy", new int[0], new int[0], new[] { 0, 1, 2 }, 0, 0, 7)]
        [InlineData("AsymmetricMix", new[] { 0, 2 }, new[] { 1 }, new int[0], 5, 2, 0)]
        [InlineData("StealthR0_G1", new[] { 0 }, new[] { 1 }, new int[0], 1, 2, 0)]
        [InlineData("Standard9bpp", new[] { 0, 1, 2 }, new[] { 0, 1, 2 }, new[] { 0, 1, 2 }, 7, 7, 7)]
        public void CustomMatrix_EnforcesExactChannelDeltaBounds_AndBlindExtracts(
            string presetLabel, int[] bitsR, int[] bitsG, int[] bitsB,
            int maxAllowedR, int maxAllowedG, int maxAllowedB)
        {
            var cover = BuildRichCarrier(220, 180);
            var stego = cover.Clone();
            var roi = ManualRoiGenerator.FromRectangle(220, 180, 20, 20, 160, 130);
            var cfg = new CustomLsbConfig
            {
                EnableR = bitsR.Length > 0,
                EnableG = bitsG.Length > 0,
                EnableB = bitsB.Length > 0,
                BitsR = bitsR.ToList(),
                BitsG = bitsG.ToList(),
                BitsB = bitsB.ToList()
            };

            string secret = $"KARLS Preset [{presetLabel}] Verified";
            var emb = EmbedWorkflow.Execute(stego, roi, TestPwd, secret, null, RoiType.ManualBox, 20, 20, 160, 130, cfg);
            Assert.True(emb.Success, emb.ErrorMessage);

            // Exclude 1-px V2 perimeter beacon border (which uses Blue Bit 0) when checking core RGB channel bounds
            for (int y = 21; y < 149; y++)
            {
                for (int x = 21; x < 179; x++)
                {
                    var o = cover.GetPixel(x, y);
                    var s = stego.GetPixel(x, y);
                    Assert.InRange(Math.Abs(s.R - o.R), 0, maxAllowedR);
                    Assert.InRange(Math.Abs(s.G - o.G), 0, maxAllowedG);
                    Assert.InRange(Math.Abs(s.B - o.B), 0, maxAllowedB);
                }
            }

            // Verify blind single-password auto-recovery without passing ROI or matrix config
            var ext = ExtractWorkflow.Execute(stego, TestPwd, autoDetectMatrix: true);
            Assert.True(ext.Success, ext.ErrorMessage);
            Assert.True(ext.IntegrityVerified);
            Assert.Equal(secret, ext.Message);
        }

        // --- 2. Upper-5-Bit (0xF8) Invariance Under Dense Embedding ---

        [Fact]
        public void GrayscaleCanny_MaskIsBitForBitIdentical_BeforeAndAfterDenseEmbedding()
        {
            var cover = BuildRichCarrier(240, 180);
            var stego = cover.Clone();

            RoiMask coverEdges = GrayscaleCannyRoiGenerator.GenerateMask(cover);
            Assert.True(coverEdges.EligiblePixelCount > 500);

            string payload = new string('K', 320);
            var emb = EmbedWorkflow.Execute(stego, coverEdges, TestPwd, payload, null, RoiType.GrayscaleEdge);
            Assert.True(emb.Success, emb.ErrorMessage);

            RoiMask stegoEdges = GrayscaleCannyRoiGenerator.GenerateMask(stego);
            for (int y = 0; y < cover.Height; y++)
            {
                for (int x = 0; x < cover.Width; x++)
                {
                    Assert.Equal(coverEdges[x, y], stegoEdges[x, y]);
                }
            }

            var ext = ExtractWorkflow.Execute(stego, TestPwd, autoDetectMatrix: true);
            Assert.True(ext.Success, ext.ErrorMessage);
            Assert.Equal(payload, ext.Message);
        }

        [Fact]
        public void PixelComplexity_TierRemainsInvariant_WhenLowerThreeBitsFlip()
        {
            var cover = BuildRichCarrier(120, 120);
            var mutated = cover.Clone();

            // Flip all bits 0..2 across every RGB channel without touching bits 3..7 (0xF8)
            for (int y = 0; y < mutated.Height; y++)
            {
                for (int x = 0; x < mutated.Width; x++)
                {
                    var p = mutated.GetPixel(x, y);
                    mutated.SetPixel(x, y, new Pixel32((byte)(p.R ^ 0x07), (byte)(p.G ^ 0x07), (byte)(p.B ^ 0x07), p.A));
                }
            }

            for (int y = 1; y < cover.Height - 1; y += 3)
            {
                for (int x = 1; x < cover.Width - 1; x += 3)
                {
                    Assert.Equal(PixelComplexity.Calculate(cover, x, y), PixelComplexity.Calculate(mutated, x, y));
                }
            }
        }

        // --- 3. V2 96-Bit Perimeter Beacon & CRC-6 Bitmask Codec ---

        [Theory]
        [InlineData(0b000_000_001)]
        [InlineData(0b111_000_111)]
        [InlineData(0b001_010_100)]
        [InlineData(0b111_111_111)]
        public void RoiBorderMarker_9BitMatrixMask_RoundTripsExactly(int bitmask9)
        {
            var cfg = RoiBorderMarker.DecodeConfigBitmask9(bitmask9);
            int reEncoded = RoiBorderMarker.EncodeConfigBitmask9(cfg);
            Assert.Equal(bitmask9, reEncoded);
        }

        [Fact]
        public void RoiBorderMarker_V2EmbedAndDetect_RecoversExactBoundsAndMatrix()
        {
            var pe = BuildRichCarrier(260, 200);
            var manualRoi = ManualRoiGenerator.FromRectangle(260, 200, 35, 25, 150, 110);
            var cfg = new CustomLsbConfig { EnableR = true, EnableG = false, EnableB = true, BitsR = new() { 0, 2 }, BitsG = new(), BitsB = new() { 1 } };

            var coreMask = RoiBorderMarker.MarkBorder(pe, manualRoi, TestPwd, RoiType.ManualBox, 35, 25, 150, 110, null, cfg);
            Assert.True(coreMask.EligiblePixelCount > 0);

            bool ok = RoiBorderMarker.TryDetectBorder(pe, TestPwd, out var detected, out var detectedRoi, out _);
            Assert.True(ok);
            Assert.NotNull(detected);
            Assert.NotNull(detectedRoi);
            Assert.Equal(RoiType.ManualBox, detected!.Type);
            Assert.Equal(35, detected.X);
            Assert.Equal(25, detected.Y);
            Assert.Equal(150, detected.Width);
            Assert.Equal(110, detected.Height);
            Assert.True(detected.HasBeaconMatrix);
            Assert.Equal(RoiBorderMarker.EncodeConfigBitmask9(cfg), RoiBorderMarker.EncodeConfigBitmask9(detected.DetectedMatrix));
        }

        // --- 4. Security, Tamper & Negative Guardrail Tests ---

        [Fact]
        public void ExtractWorkflow_SingleBitTamperInsidePayload_FailsAuthentication()
        {
            var pe = BuildRichCarrier(200, 160);
            var roi = ManualRoiGenerator.FullImage(200, 160);
            var emb = EmbedWorkflow.Execute(pe, roi, TestPwd, "Immutable Bank Wire Authorization #991", null, RoiType.Full);
            Assert.True(emb.Success);

            // Corrupt early payload band (rows 1..15) so ciphertext / GCM tag breaks deterministically
            for (int y = 1; y < 16; y++)
            {
                for (int x = 1; x < 199; x++)
                {
                    var p = pe.GetPixel(x, y);
                    pe.SetPixel(x, y, new Pixel32((byte)(p.R ^ 0x01), (byte)(p.G ^ 0x02), (byte)(p.B ^ 0x01), p.A));
                }
            }

            var ext = ExtractWorkflow.Execute(pe, TestPwd, autoDetectMatrix: true);
            Assert.False(ext.Success);
            Assert.False(ext.IntegrityVerified);
        }

        [Fact]
        public void EmbedWorkflow_PayloadExceedsCapacity_AbortsWithoutMutatingCarrier()
        {
            var cover = BuildRichCarrier(160, 120);
            var clone = cover.Clone();
            var tinyRoi = ManualRoiGenerator.FromRectangle(160, 120, 10, 10, 25, 25);

            var emb = EmbedWorkflow.Execute(clone, tinyRoi, TestPwd, new string('X', 5000));
            Assert.False(emb.Success);

            // Core interior pixels & non-ROI pixels must remain 100% untouched when capacity guard aborts
            for (int y = 11; y < 34; y++)
                for (int x = 11; x < 34; x++)
                    Assert.Equal(cover.GetPixel(x, y), clone.GetPixel(x, y));
            Assert.Equal(cover.GetPixel(0, 0), clone.GetPixel(0, 0));
        }

        [Fact]
        public void CustomLsbEngine_NoActiveChannels_ThrowsHelpfulError()
        {
            var pe = BuildRichCarrier(64, 64);
            var emptyCfg = new CustomLsbConfig { EnableR = false, EnableG = false, EnableB = false, BitsR = new(), BitsG = new(), BitsB = new() };
            Assert.Throws<InvalidOperationException>(() => CustomLsbEngine.Embed(pe, "Secret", emptyCfg));
        }

        // --- 5. REST Controller Direct API Integration Tests ---

        [Fact]
        public void StegoController_EmbedExtractCompare_RoundTripViaHttpActions()
        {
            var ctrl = new StegoController(new FakeWebHostEnv());
            var cover = BuildRichCarrier(220, 180);
            byte[] coverPng = BmpHandler.ToPngBytes(cover);

            var capAction = ctrl.CheckCapacity(CreateFormFile(coverPng, "cover.png"), "canny", 0, 0, 0, 0, TestPwd, null) as OkObjectResult;
            Assert.NotNull(capAction);
            var capDto = Assert.IsType<CapacityCheckResponseDto>(capAction!.Value);
            Assert.True(capDto.Success);
            Assert.True(capDto.AvailableCapacityBytes > 200);

            var embedAction = ctrl.Embed(
                CreateFormFile(coverPng, "cover.png"),
                TestPwd,
                "Controller Integration Test #2026",
                "canny", 0, 0, 0, 0,
                "png", null, null) as OkObjectResult;
            Assert.NotNull(embedAction);

            var json = System.Text.Json.JsonSerializer.Serialize(embedAction!.Value);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            Assert.True(doc.RootElement.GetProperty("success").GetBoolean());
            string b64 = doc.RootElement.GetProperty("previewBase64").GetString()!;
            byte[] stegoPng = Convert.FromBase64String(b64.Split(',')[1]);

            var extAction = ctrl.Extract(
                CreateFormFile(stegoPng, "stego.png"),
                TestPwd, "auto", 0, 0, 0, 0, "auto") as OkObjectResult;
            Assert.NotNull(extAction);
            var extJson = System.Text.Json.JsonSerializer.Serialize(extAction!.Value);
            using var extDoc = System.Text.Json.JsonDocument.Parse(extJson);
            Assert.True(extDoc.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal("Controller Integration Test #2026", extDoc.RootElement.GetProperty("message").GetString());

            var cmpAction = ctrl.Compare(
                CreateFormFile(coverPng, "cover.png"),
                CreateFormFile(stegoPng, "stego.png"),
                "canny") as OkObjectResult;
            Assert.NotNull(cmpAction);
            var cmpDto = Assert.IsType<CompareResponseDto>(cmpAction!.Value);
            Assert.True(cmpDto.Success);
            Assert.True(cmpDto.Psnr > 55.0);
        }

        [Theory]
        [InlineData("R")]
        [InlineData("G")]
        [InlineData("B")]
        public void StegoController_CustomLsbBitPlanes_Returns8ValidPngSlices(string channel)
        {
            var ctrl = new StegoController(new FakeWebHostEnv());
            byte[] png = BmpHandler.ToPngBytes(BuildRichCarrier(64, 64));

            var res = ctrl.CustomLsbBitPlanes(CreateFormFile(png, "sample.png"), channel) as OkObjectResult;
            Assert.NotNull(res);
            var json = System.Text.Json.JsonSerializer.Serialize(res!.Value);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            Assert.True(doc.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal(8, doc.RootElement.GetProperty("planes").GetArrayLength());
        }

        [Fact]
        public void StegoController_DetectCannyRoi_ReturnsFourVisualStages()
        {
            var ctrl = new StegoController(new FakeWebHostEnv());
            byte[] png = BmpHandler.ToPngBytes(BuildRichCarrier(200, 150));

            var res = ctrl.DetectCannyRoi(CreateFormFile(png, "canny.png"), 50, 150) as OkObjectResult;
            Assert.NotNull(res);
            var json = System.Text.Json.JsonSerializer.Serialize(res!.Value);
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            Assert.True(doc.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal(4, doc.RootElement.GetProperty("stages").GetArrayLength());
        }

        [Fact]
        public void StegoController_CustomLsbFullEndpoint_RoundTripsEncryptedSecret()
        {
            var ctrl = new StegoController(new FakeWebHostEnv());
            byte[] png = BmpHandler.ToPngBytes(BuildRichCarrier(160, 120));
            string cfgJson = "{\"EnableR\":true,\"EnableG\":false,\"EnableB\":true,\"BitsR\":[0,2],\"BitsG\":[],\"BitsB\":[1]}";

            var capRes = ctrl.CustomLsbCapacity(CreateFormFile(png, "in.png"), cfgJson, "full") as OkObjectResult;
            Assert.NotNull(capRes);
            using var capDoc = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(capRes!.Value));
            Assert.True(capDoc.RootElement.GetProperty("capacityBytes").GetInt32() > 1000);

            var embRes = ctrl.CustomLsbEmbed(CreateFormFile(png, "in.png"), "CLSB Lab Secret", cfgJson, TestPwd, "full") as OkObjectResult;
            Assert.NotNull(embRes);
            var embDto = Assert.IsType<CustomLsbResult>(embRes!.Value);
            Assert.True(embDto.Success);
            byte[] stegoPng = Convert.FromBase64String(embDto.StegoImageBase64.Split(',')[1]);

            var extRes = ctrl.CustomLsbExtract(CreateFormFile(stegoPng, "stego.png"), cfgJson, TestPwd, "full") as OkObjectResult;
            Assert.NotNull(extRes);
            var extDto = Assert.IsType<CustomLsbExtractResult>(extRes!.Value);
            Assert.True(extDto.Success);
            Assert.Equal("CLSB Lab Secret", extDto.Message);
        }

        [Fact]
        public void VideoForensicController_NetworkInfoAndAssetList_ReturnExpectedTelemetry()
        {
            var ctrl = new VideoForensicController();
            var netRes = ctrl.GetClientNetworkInfo() as OkObjectResult;
            Assert.NotNull(netRes);
            using var netDoc = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(netRes!.Value));
            Assert.True(netDoc.RootElement.GetProperty("success").GetBoolean());
            Assert.False(string.IsNullOrWhiteSpace(netDoc.RootElement.GetProperty("deviceFingerprint").GetString()));

            var listRes = ctrl.GetDistributedAssets(null, null) as OkObjectResult;
            Assert.NotNull(listRes);
            var listDto = Assert.IsType<DistributedAssetsListResponseDto>(listRes!.Value);
            Assert.True(listDto.Success);
            Assert.True(listDto.TotalCount >= 4);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("ClsbPassword#99")]
        public void CustomLsbEngine_PlainAndEncryptedWithLogo_RoundTripsLosslessly(string? optPassword)
        {
            var pe = BuildRichCarrier(200, 160);
            var roi = ManualRoiGenerator.FromRectangle(200, 160, 10, 10, 180, 140);
            var cfg = new CustomLsbConfig { EnableR = true, EnableG = true, EnableB = false, BitsR = new() { 0 }, BitsG = new() { 1 }, BitsB = new() };
            byte[] logo = new byte[] { 0x89, 0x50, 0x4E, 0x47, 10, 20, 30, 40, 50 };

            var res = CustomLsbEngine.Embed(pe, "Lab Dual Payload", cfg, optPassword, roi, logo);
            Assert.True(res.Success);
            Assert.True(res.Psnr > 60.0);

            byte[] stegoPng = Convert.FromBase64String(res.StegoImageBase64.Split(',')[1]);
            PixelEngine decoded = BmpHandler.LoadFromBytes(stegoPng);
            var ext = CustomLsbEngine.Extract(decoded, cfg, optPassword, roi);

            Assert.True(ext.Success, ext.ErrorMessage);
            Assert.Equal("Lab Dual Payload", ext.Message);
            Assert.Equal(logo, ext.LogoBytes);
        }

        [Theory]
        [InlineData(new[] { 0 }, new[] { 0 }, new[] { 0 })]
        [InlineData(new[] { 0, 1, 2 }, new int[0], new[] { 0, 1, 2 })]
        [InlineData(new[] { 0, 2 }, new[] { 1 }, new[] { 2 })]
        public void CapacityCalculator_CustomMatrixLookupTable_MatchesStandardByteBudget(int[] r, int[] g, int[] b)
        {
            var pe = BuildRichCarrier(160, 120);
            var roi = ManualRoiGenerator.FromRectangle(160, 120, 15, 15, 120, 90);
            byte[] key = Cryptography.KeyDerivation.DeriveKey(TestPwd, Encoding.UTF8.GetBytes("KARLS_EMBEDDING_KEY_SALT"));
            var cfg = new CustomLsbConfig
            {
                EnableR = r.Length > 0, EnableG = g.Length > 0, EnableB = b.Length > 0,
                BitsR = r.ToList(), BitsG = g.ToList(), BitsB = b.ToList()
            };

            int standardBytes = CapacityCalculator.CalculateCapacityBytes(pe, roi, key, cfg);
            ushort[] lut = CapacityCalculator.BuildTotalBitsLookupTable(pe.Width, pe.Height, key, cfg);
            int lutBytes = CapacityCalculator.CalculateCapacityBytesWithLookup(pe, roi, lut);

            Assert.Equal(standardBytes, lutBytes);
            Assert.True(standardBytes > 0);
        }

        // --- 6. Dual-Payload (Text + Logo) & Sample Corpus Checks ---

        [Theory]
        [InlineData("butterfly.jpg")]
        [InlineData("messi5.jpg")]
        [InlineData("baboon.jpg")]
        [InlineData("fruits.jpg")]
        public void SampleCorpusImages_SupportCannyAndManualBlindExtraction(string sampleFileName)
        {
            string samplePath = Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "..", "..", "..", "..", "wwwroot", "samples", sampleFileName));
            if (!File.Exists(samplePath))
                samplePath = Path.Combine(@"c:\Users\Dell\Downloads\FYP_Individual_LSB\wwwroot\samples", sampleFileName);
            if (!File.Exists(samplePath)) return;

            PixelEngine cover = BmpHandler.LoadFromBytes(File.ReadAllBytes(samplePath));
            PixelEngine stego = cover.Clone();
            RoiMask canny = GrayscaleCannyRoiGenerator.GenerateMask(stego);

            string secret = $"Benchmark Corpus Proof: {sampleFileName}";
            byte[] fakeLogo = new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4, 5, 6, 7, 8 };
            var emb = EmbedWorkflow.Execute(stego, canny, TestPwd, secret, fakeLogo, RoiType.GrayscaleEdge);
            Assert.True(emb.Success, $"{sampleFileName}: {emb.ErrorMessage}");

            var ext = ExtractWorkflow.Execute(stego, TestPwd, autoDetectMatrix: true);
            Assert.True(ext.Success, $"{sampleFileName}: {ext.ErrorMessage}");
            Assert.Equal(secret, ext.Message);
            Assert.Equal(fakeLogo, ext.LogoBytes);
        }

        // --- 7. Multilingual Unicode, Lossless Format & Boundary Stress Matrix ---

        [Theory]
        [InlineData("Simple ASCII Secret #1")]
        [InlineData("中文测试隐写载荷 🔐 TAR UMT 2026")]
        [InlineData("Bahasa Melayu: Pengujian Integriti Digital & Provenans")]
        [InlineData("Special symbols: !@#$%^&*()_+-=[]{}|;':\",./<>?")]
        public void EmbedExtract_UnicodeAndSpecialCharsets_PreservesExactUtf8(string secretText)
        {
            var pe = BuildRichCarrier(220, 180);
            var roi = ManualRoiGenerator.FullImage(220, 180);

            var emb = EmbedWorkflow.Execute(pe, roi, TestPwd, secretText, null, RoiType.Full);
            Assert.True(emb.Success, emb.ErrorMessage);

            var ext = ExtractWorkflow.Execute(pe, TestPwd, autoDetectMatrix: true);
            Assert.True(ext.Success, ext.ErrorMessage);
            Assert.Equal(secretText, ext.Message);
        }

        [Theory]
        [InlineData("png")]
        [InlineData("bmp")]
        public void StegoController_LosslessOutputFormats_RoundTripExactly(string format)
        {
            var ctrl = new StegoController(new FakeWebHostEnv());
            byte[] coverPng = BmpHandler.ToPngBytes(BuildRichCarrier(200, 150));

            var embRes = ctrl.Embed(
                CreateFormFile(coverPng, "cover.png"),
                TestPwd, $"Format {format} RoundTrip", "full", 0, 0, 0, 0, format, null, null) as OkObjectResult;
            Assert.NotNull(embRes);

            using var doc = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(embRes!.Value));
            Assert.True(doc.RootElement.GetProperty("success").GetBoolean());
            string dataUrl = doc.RootElement.GetProperty("previewBase64").GetString()!;
            byte[] encodedBytes = Convert.FromBase64String(dataUrl.Split(',')[1]);

            var extRes = ctrl.Extract(CreateFormFile(encodedBytes, $"out.{format}"), TestPwd, "auto", 0, 0, 0, 0, "auto") as OkObjectResult;
            Assert.NotNull(extRes);
            using var extDoc = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(extRes!.Value));
            Assert.True(extDoc.RootElement.GetProperty("success").GetBoolean());
            Assert.Equal($"Format {format} RoundTrip", extDoc.RootElement.GetProperty("message").GetString());
        }

        [Theory]
        [InlineData(-20, -10, 50, 50, 50, 50)]
        [InlineData(150, 100, 200, 200, 50, 50)]
        [InlineData(0, 0, 200, 150, 200, 150)]
        [InlineData(50, 40, 80, 60, 80, 60)]
        public void ManualRoiGenerator_ClampsBoundsCleanlyWithinImageDimensions(int rx, int ry, int rw, int rh, int expectedW, int expectedH)
        {
            var mask = ManualRoiGenerator.FromRectangle(200, 150, rx, ry, rw, rh);
            Assert.Equal(expectedW * expectedH, mask.EligiblePixelCount);
        }

        [Theory]
        [InlineData(120, 90)]
        [InlineData(160, 120)]
        [InlineData(200, 150)]
        [InlineData(256, 192)]
        public void CapacityCalculator_LookupTableParity_HoldsAcrossArbitraryResolutions(int w, int h)
        {
            var pe = BuildRichCarrier(w, h);
            var roi = ManualRoiGenerator.FullImage(w, h);
            byte[] key = Cryptography.KeyDerivation.DeriveKey(TestPwd, Encoding.UTF8.GetBytes("KARLS_EMBEDDING_KEY_SALT"));

            int direct = CapacityCalculator.CalculateCapacityBytes(pe, roi, key, null);
            var lut = CapacityCalculator.BuildTotalBitsLookupTable(w, h, key, null);
            int viaLut = CapacityCalculator.CalculateCapacityBytesWithLookup(pe, roi, lut);

            Assert.Equal(direct, viaLut);
            Assert.True(direct > 100);
        }

        [Fact]
        public void AiOrganicSilhouetteMask_EmbedsAndBlindExtractsWithMatrixSync()
        {
            var pe = BuildRichCarrier(200, 200);
            var boolMask = new bool[200 * 200];
            for (int y = 40; y < 160; y++)
            {
                for (int x = 40; x < 160; x++)
                {
                    if ((x - 100) * (x - 100) + (y - 100) * (y - 100) <= 50 * 50)
                        boolMask[y * 200 + x] = true;
                }
            }
            var aiMask = new RoiMask(200, 200, boolMask) { IsOrganicSilhouette = true };
            var cfg = new CustomLsbConfig { EnableR = true, EnableG = false, EnableB = true, BitsR = new() { 0, 1 }, BitsG = new(), BitsB = new() { 0, 2 } };

            var emb = EmbedWorkflow.Execute(pe, aiMask, TestPwd, "Organic Silhouette Subject Lock", null, RoiType.AiDetection, 0, 0, 0, 0, cfg);
            Assert.True(emb.Success, emb.ErrorMessage);

            // Extracting with matching organic AI silhouette mask + custom matrix succeeds; mismatched matrix rejects cleanly
            var ext = ExtractWorkflow.Execute(pe, aiMask, TestPwd, 0, cfg);
            Assert.True(ext.Success, ext.ErrorMessage);
            Assert.Equal("Organic Silhouette Subject Lock", ext.Message);
            Assert.False(ExtractWorkflow.Execute(pe, aiMask, TestPwd, 0, new CustomLsbConfig { EnableR = false, EnableG = true, EnableB = false, BitsR = new(), BitsG = new() { 0 }, BitsB = new() }).Success);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void ManualRoiGenerator_FromRenderedCanvasBuffer_MarksOpaqueStrokePixelsOnly(byte bitThreshold)
        {
            byte[] rgba = new byte[40 * 40 * 4];
            for (int y = 10; y < 20; y++)
            {
                for (int x = 10; x < 20; x++)
                {
                    int idx = (y * 40 + x) * 4;
                    rgba[idx + 3] = (byte)(128 + bitThreshold);
                }
            }
            var mask = ManualRoiGenerator.FromRenderedMask(rgba, 40, 40, 10);
            Assert.Equal(100, mask.EligiblePixelCount);
            Assert.False(mask[0, 0]);
            Assert.True(mask[15, 15]);
        }
    }
}
