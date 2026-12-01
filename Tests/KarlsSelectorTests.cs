using System;
using Xunit;
using FypKarls.Core;
using FypKarls.Steganography;

namespace FypKarls.Tests
{
    /// <summary>
    /// KarlsSelector core selection function tests.
    /// Validates determinism, key-dependency, and complexity modulation.
    /// </summary>
    public class KarlsSelectorTests
    {
        private readonly byte[] _testKey = new byte[]
        {
            0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08,
            0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F, 0x10,
            0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18,
            0x19, 0x1A, 0x1B, 0x1C, 0x1D, 0x1E, 0x1F, 0x20
        };

        private readonly byte[] _differentKey = new byte[]
        {
            0xFF, 0xFE, 0xFD, 0xFC, 0xFB, 0xFA, 0xF9, 0xF8,
            0xF7, 0xF6, 0xF5, 0xF4, 0xF3, 0xF2, 0xF1, 0xF0,
            0xEF, 0xEE, 0xED, 0xEC, 0xEB, 0xEA, 0xE9, 0xE8,
            0xE7, 0xE6, 0xE5, 0xE4, 0xE3, 0xE2, 0xE1, 0xE0
        };

        // ==================== Determinism Tests ====================

        [Fact]
        public void Decide_SameInputs_SameOutput_Deterministic()
        {
            var result1 = KarlsSelector.Decide(_testKey, 10, 20, ComplexityLevel.Medium);
            var result2 = KarlsSelector.Decide(_testKey, 10, 20, ComplexityLevel.Medium);

            Assert.Equal(result1.Skip, result2.Skip);
            Assert.Equal(result1.TotalBits, result2.TotalBits);

            if (!result1.Skip)
            {
                Assert.Equal(result1.Channels.Length, result2.Channels.Length);
                for (int i = 0; i < result1.Channels.Length; i++)
                {
                    Assert.Equal(result1.Channels[i].Channel, result2.Channels[i].Channel);
                    Assert.Equal(result1.Channels[i].BitCount, result2.Channels[i].BitCount);
                    Assert.Equal(result1.Channels[i].BitPositions, result2.Channels[i].BitPositions);
                }
            }
        }

        [Fact]
        public void Decide_Deterministic_OverManyPixels()
        {
            for (int y = 0; y < 20; y++)
            {
                for (int x = 0; x < 20; x++)
                {
                    var r1 = KarlsSelector.Decide(_testKey, x, y, ComplexityLevel.High);
                    var r2 = KarlsSelector.Decide(_testKey, x, y, ComplexityLevel.High);

                    Assert.Equal(r1.Skip, r2.Skip);
                    Assert.Equal(r1.TotalBits, r2.TotalBits);
                }
            }
        }

        // ==================== Key Dependency Tests ====================

        [Fact]
        public void Decide_DifferentKeys_DifferentDecisions()
        {
            int sameCount = 0;
            int totalTests = 100;

            for (int i = 0; i < totalTests; i++)
            {
                var r1 = KarlsSelector.Decide(_testKey, i, i, ComplexityLevel.Medium);
                var r2 = KarlsSelector.Decide(_differentKey, i, i, ComplexityLevel.Medium);

                if (r1.Skip == r2.Skip && r1.TotalBits == r2.TotalBits)
                    sameCount++;
            }

            Assert.True(sameCount < totalTests,
                $"Different keys produced too many identical decisions: {sameCount}/{totalTests}");
        }

        // ==================== Complexity Modulation Tests ====================

        [Fact]
        public void Decide_HighComplexity_AllowsMoreBits()
        {
            int lowBitsTotal = 0;
            int highBitsTotal = 0;
            int tests = 200;

            for (int i = 0; i < tests; i++)
            {
                var lowResult = KarlsSelector.Decide(_testKey, i, 0, ComplexityLevel.Low);
                var highResult = KarlsSelector.Decide(_testKey, i, 0, ComplexityLevel.High);

                if (!lowResult.Skip) lowBitsTotal += lowResult.TotalBits;
                if (!highResult.Skip) highBitsTotal += highResult.TotalBits;
            }

            Assert.True(highBitsTotal > lowBitsTotal,
                $"High complexity should embed more bits than low complexity. Low={lowBitsTotal}, High={highBitsTotal}");
        }

        // ==================== Skip Mechanism Tests ====================

        [Fact]
        public void Decide_SomePixelsAreSkipped()
        {
            int skipCount = 0;
            int tests = 1000;

            for (int i = 0; i < tests; i++)
            {
                var result = KarlsSelector.Decide(_testKey, i, 0, ComplexityLevel.Medium);
                if (result.Skip) skipCount++;
            }

            Assert.True(skipCount > 0, "Some pixels should be skipped to increase security.");
            Assert.True(skipCount < tests, "Should not skip all pixels.");
        }

        // ==================== Alpha Channel Protection Tests ====================

        [Fact]
        public void Decide_NeverSelectsAlphaChannel()
        {
            for (int y = 0; y < 50; y++)
            {
                for (int x = 0; x < 50; x++)
                {
                    var result = KarlsSelector.Decide(_testKey, x, y, ComplexityLevel.High);
                    if (!result.Skip)
                    {
                        foreach (var ch in result.Channels)
                        {
                            Assert.NotEqual(ChannelId.A, ch.Channel);
                        }
                    }
                }
            }
        }

        // ==================== Bit Position Validity Tests ====================

        [Fact]
        public void Decide_BitPositions_WithinAllowedRange()
        {
            for (int y = 0; y < 50; y++)
            {
                for (int x = 0; x < 50; x++)
                {
                    var result = KarlsSelector.Decide(_testKey, x, y, ComplexityLevel.High);
                    if (!result.Skip)
                    {
                        foreach (var ch in result.Channels)
                        {
                            foreach (int pos in ch.BitPositions)
                            {
                                Assert.InRange(pos, 0, KarlsSelector.MaxBitPosition);
                            }
                        }
                    }
                }
            }
        }

        // ==================== Empty Key Tests ====================

        [Fact]
        public void Decide_EmptyKey_ThrowsException()
        {
            Assert.Throws<ArgumentException>(() =>
                KarlsSelector.Decide(Array.Empty<byte>(), 0, 0, ComplexityLevel.Medium));
        }
    }
}
