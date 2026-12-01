using System;
using System.IO;
using Xunit;
using FypKarls.Roi;

namespace FypKarls.Tests
{
    /// <summary>
    /// Unit tests for RoiMask and ManualRoiGenerator.
    /// </summary>
    public class RoiMaskTests
    {
        // ==================== RoiMask Basic Tests ====================

        [Fact]
        public void RoiMask_DefaultConstructor_AllFalse()
        {
            var mask = new RoiMask(10, 10);
            
            for (int y = 0; y < 10; y++)
                for (int x = 0; x < 10; x++)
                    Assert.False(mask[x, y]);
            
            Assert.Equal(0, mask.EligiblePixelCount);
        }

        [Fact]
        public void RoiMask_Properties_AreCorrect()
        {
            var mask = new RoiMask(100, 50);
            Assert.Equal(100, mask.Width);
            Assert.Equal(50, mask.Height);
            Assert.Equal(5000, mask.TotalPixelCount);
        }

        [Fact]
        public void RoiMask_SetAndGet_WorksCorrectly()
        {
            var mask = new RoiMask(10, 10);
            mask[5, 3] = true;
            
            Assert.True(mask[5, 3]);
            Assert.False(mask[0, 0]);
            Assert.Equal(1, mask.EligiblePixelCount);
        }

        [Fact]
        public void RoiMask_OutOfBounds_ThrowsException()
        {
            var mask = new RoiMask(10, 10);
            Assert.Throws<ArgumentOutOfRangeException>(() => { var _ = mask[-1, 0]; });
            Assert.Throws<ArgumentOutOfRangeException>(() => { var _ = mask[10, 0]; });
            Assert.Throws<ArgumentOutOfRangeException>(() => { var _ = mask[0, 10]; });
        }

        // ==================== SetRectangle Tests ====================

        [Fact]
        public void SetRectangle_SetsCorrectRegion()
        {
            var mask = new RoiMask(10, 10);
            mask.SetRectangle(2, 3, 4, 5);

            // Interior should be true
            Assert.True(mask[2, 3]);
            Assert.True(mask[5, 7]);

            // Exterior should be false
            Assert.False(mask[0, 0]);
            Assert.False(mask[1, 3]);
            Assert.False(mask[6, 3]);

            // Eligible count = 4 × 5 = 20
            Assert.Equal(20, mask.EligiblePixelCount);
        }

        [Fact]
        public void SetRectangle_ClampedToImageBounds()
        {
            var mask = new RoiMask(10, 10);
            mask.SetRectangle(8, 8, 5, 5); // Only (8,8) to (9,9) valid

            Assert.True(mask[8, 8]);
            Assert.True(mask[9, 9]);
            Assert.Equal(4, mask.EligiblePixelCount); // 2×2 = 4
        }

        // ==================== SetAll Tests ====================

        [Fact]
        public void SetAll_True_AllPixelsEligible()
        {
            var mask = new RoiMask(5, 5);
            mask.SetAll(true);
            Assert.Equal(25, mask.EligiblePixelCount);
        }

        // ==================== CoveragePercent Tests ====================

        [Fact]
        public void CoveragePercent_CalculatesCorrectly()
        {
            var mask = new RoiMask(10, 10);
            mask.SetRectangle(0, 0, 5, 10); // 50 / 100 = 50%
            Assert.Equal(50.0, mask.CoveragePercent);
        }

        // ==================== Serialization Roundtrip Tests ====================

        [Fact]
        public void SaveAndLoad_RoundTrip()
        {
            var original = new RoiMask(20, 15);
            original.SetRectangle(3, 4, 8, 6);
            original[0, 0] = true;
            original[19, 14] = true;

            string tempFile = Path.Combine(Path.GetTempPath(), $"roi_test_{Guid.NewGuid()}.roi");
            try
            {
                original.SaveToFile(tempFile);
                var loaded = RoiMask.LoadFromFile(tempFile);

                Assert.Equal(original.Width, loaded.Width);
                Assert.Equal(original.Height, loaded.Height);
                Assert.Equal(original.EligiblePixelCount, loaded.EligiblePixelCount);

                for (int y = 0; y < original.Height; y++)
                    for (int x = 0; x < original.Width; x++)
                        Assert.Equal(original[x, y], loaded[x, y]);
            }
            finally
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }
        }

        [Fact]
        public void LoadFromFile_NonExistent_ThrowsException()
        {
            Assert.Throws<FileNotFoundException>(() =>
                RoiMask.LoadFromFile("non_existent_file.roi"));
        }

        // ==================== ManualRoiGenerator Tests ====================

        [Fact]
        public void FromRectangle_CreatesCorrectMask()
        {
            var mask = ManualRoiGenerator.FromRectangle(100, 100, 10, 20, 30, 40);

            Assert.Equal(100, mask.Width);
            Assert.Equal(100, mask.Height);
            Assert.True(mask[10, 20]);  // Top-left
            Assert.True(mask[39, 59]); // Bottom-right
            Assert.False(mask[9, 20]); // Outside left
            Assert.False(mask[40, 20]); // Outside right

            Assert.Equal(30 * 40, mask.EligiblePixelCount);
        }

        [Fact]
        public void FullImage_AllPixelsTrue()
        {
            var mask = ManualRoiGenerator.FullImage(50, 30);
            Assert.Equal(50 * 30, mask.EligiblePixelCount);
            Assert.Equal(100.0, mask.CoveragePercent);
        }

        [Fact]
        public void FromRenderedMask_DetectsNonZeroPixels()
        {
            int w = 4, h = 4;
            byte[] maskPixels = new byte[w * h * 4];

            // Set red opaque pixel at (1, 1)
            int offset = (1 * w + 1) * 4;
            maskPixels[offset + 0] = 255; // R
            maskPixels[offset + 3] = 255; // A

            var mask = ManualRoiGenerator.FromRenderedMask(maskPixels, w, h);

            Assert.True(mask[1, 1]);
            Assert.False(mask[0, 0]);
            Assert.Equal(1, mask.EligiblePixelCount);
        }

        // ==================== MaskData Constructor Tests ====================

        [Fact]
        public void Constructor_WithMaskData_SetsCorrectly()
        {
            bool[] data = new bool[9]; // 3x3
            data[4] = true; // Center pixel (1,1)

            var mask = new RoiMask(3, 3, data);

            Assert.True(mask[1, 1]);
            Assert.False(mask[0, 0]);
            Assert.Equal(1, mask.EligiblePixelCount);
        }

        [Fact]
        public void Constructor_WrongMaskDataSize_ThrowsException()
        {
            Assert.Throws<ArgumentException>(() =>
                new RoiMask(3, 3, new bool[5]));
        }
    }
}
