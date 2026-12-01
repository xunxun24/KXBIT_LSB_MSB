using System;
using Xunit;
using FypKarls.Core;

namespace FypKarls.Tests
{
    /// <summary>
    /// Unit tests for PixelEngine and Pixel32.
    /// Covers pixel-level, channel-level, and bit-level access as well as boundary conditions.
    /// </summary>
    public class PixelEngineTests
    {
        // ==================== Pixel32 Basic Tests ====================

        [Fact]
        public void Pixel32_Constructor_SetsChannelsCorrectly()
        {
            var pixel = new Pixel32(100, 150, 200, 255);
            Assert.Equal(100, pixel.R);
            Assert.Equal(150, pixel.G);
            Assert.Equal(200, pixel.B);
            Assert.Equal(255, pixel.A);
        }

        [Fact]
        public void Pixel32_RGBConstructor_AlphaIs255()
        {
            var pixel = new Pixel32(10, 20, 30);
            Assert.Equal(255, pixel.A);
        }

        [Fact]
        public void Pixel32_GetChannel_ReturnsCorrectValues()
        {
            var pixel = new Pixel32(11, 22, 33, 44);
            Assert.Equal(11, pixel.GetChannel(ChannelId.R));
            Assert.Equal(22, pixel.GetChannel(ChannelId.G));
            Assert.Equal(33, pixel.GetChannel(ChannelId.B));
            Assert.Equal(44, pixel.GetChannel(ChannelId.A));
        }

        [Fact]
        public void Pixel32_SetChannel_ModifiesCorrectChannel()
        {
            var pixel = new Pixel32(0, 0, 0, 0);
            pixel.SetChannel(ChannelId.R, 100);
            pixel.SetChannel(ChannelId.G, 150);
            pixel.SetChannel(ChannelId.B, 200);
            pixel.SetChannel(ChannelId.A, 255);

            Assert.Equal(100, pixel.R);
            Assert.Equal(150, pixel.G);
            Assert.Equal(200, pixel.B);
            Assert.Equal(255, pixel.A);
        }

        [Fact]
        public void Pixel32_Equality_Works()
        {
            var p1 = new Pixel32(1, 2, 3, 4);
            var p2 = new Pixel32(1, 2, 3, 4);
            var p3 = new Pixel32(1, 2, 3, 5);

            Assert.Equal(p1, p2);
            Assert.True(p1 == p2);
            Assert.NotEqual(p1, p3);
            Assert.True(p1 != p3);
        }

        [Fact]
        public void Pixel32_ToBinaryString_CorrectFormat()
        {
            // R=00100011, G=01011010, B=10111100, A=11111111
            var pixel = new Pixel32(0x23, 0x5A, 0xBC, 0xFF);
            string binary = pixel.ToBinaryString();
            Assert.Equal("00100011 01011010 10111100 11111111", binary);
        }

        // ==================== PixelEngine Constructor Tests ====================

        [Fact]
        public void PixelEngine_DefaultConstructor_CreatesBlackOpaqueImage()
        {
            var engine = new PixelEngine(2, 2);
            
            for (int y = 0; y < 2; y++)
            {
                for (int x = 0; x < 2; x++)
                {
                    var pixel = engine.GetPixel(x, y);
                    Assert.Equal(0, pixel.R);
                    Assert.Equal(0, pixel.G);
                    Assert.Equal(0, pixel.B);
                    Assert.Equal(255, pixel.A);
                }
            }
        }

        [Fact]
        public void PixelEngine_Properties_AreCorrect()
        {
            var engine = new PixelEngine(100, 50);
            Assert.Equal(100, engine.Width);
            Assert.Equal(50, engine.Height);
            Assert.Equal(5000, engine.TotalPixels);
        }

        [Fact]
        public void PixelEngine_InvalidSize_ThrowsException()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new PixelEngine(0, 10));
            Assert.Throws<ArgumentOutOfRangeException>(() => new PixelEngine(10, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new PixelEngine(-1, 10));
        }

        [Fact]
        public void PixelEngine_WrongBufferSize_ThrowsException()
        {
            Assert.Throws<ArgumentException>(() => new PixelEngine(2, 2, new byte[10]));
        }

        // ==================== GetPixel / SetPixel Tests ====================

        [Fact]
        public void SetPixel_ThenGetPixel_RoundTrip()
        {
            var engine = new PixelEngine(10, 10);
            var pixel = new Pixel32(100, 150, 200, 255);

            engine.SetPixel(5, 3, pixel);
            var retrieved = engine.GetPixel(5, 3);

            Assert.Equal(pixel, retrieved);
        }

        [Fact]
        public void SetPixel_DoesNotAffectOtherPixels()
        {
            var engine = new PixelEngine(3, 3);
            var original = engine.GetPixel(0, 0);
            
            engine.SetPixel(1, 1, new Pixel32(255, 0, 0, 255));

            Assert.Equal(original, engine.GetPixel(0, 0));
            Assert.Equal(original, engine.GetPixel(2, 2));
        }

        [Fact]
        public void GetPixel_OutOfBounds_ThrowsException()
        {
            var engine = new PixelEngine(10, 10);
            Assert.Throws<ArgumentOutOfRangeException>(() => engine.GetPixel(-1, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => engine.GetPixel(0, -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => engine.GetPixel(10, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => engine.GetPixel(0, 10));
        }

        // ==================== Channel Access Tests ====================

        [Fact]
        public void GetSetChannelValue_WorksCorrectly()
        {
            var engine = new PixelEngine(5, 5);

            engine.SetChannelValue(2, 3, ChannelId.R, 100);
            engine.SetChannelValue(2, 3, ChannelId.G, 150);
            engine.SetChannelValue(2, 3, ChannelId.B, 200);

            Assert.Equal(100, engine.GetChannelValue(2, 3, ChannelId.R));
            Assert.Equal(150, engine.GetChannelValue(2, 3, ChannelId.G));
            Assert.Equal(200, engine.GetChannelValue(2, 3, ChannelId.B));
        }

        // ==================== Bit-Level Access Tests ====================

        [Fact]
        public void SetBit_ThenGetBit_RoundTrip()
        {
            var engine = new PixelEngine(5, 5);
            
            engine.SetBit(2, 3, ChannelId.R, 0, 1);
            Assert.Equal(1, engine.GetBit(2, 3, ChannelId.R, 0));

            engine.SetBit(2, 3, ChannelId.G, 2, 1);
            Assert.Equal(1, engine.GetBit(2, 3, ChannelId.G, 2));
        }

        [Fact]
        public void SetBit_ModifyLSB_MinimalImpact()
        {
            var engine = new PixelEngine(5, 5);
            engine.SetPixel(0, 0, new Pixel32(200, 200, 200, 255));

            engine.SetBit(0, 0, ChannelId.R, 0, 1);

            var pixel = engine.GetPixel(0, 0);
            Assert.True(Math.Abs(pixel.R - 200) <= 1);
            Assert.Equal(200, pixel.G);
            Assert.Equal(200, pixel.B);
        }

        [Fact]
        public void SetBit_MultiplePositions_IndependentModification()
        {
            var engine = new PixelEngine(5, 5);
            engine.SetPixel(0, 0, new Pixel32(0, 0, 0, 255));

            engine.SetBit(0, 0, ChannelId.R, 0, 1); // R = 00000001
            engine.SetBit(0, 0, ChannelId.R, 1, 1); // R = 00000011
            engine.SetBit(0, 0, ChannelId.R, 2, 1); // R = 00000111

            Assert.Equal(7, engine.GetChannelValue(0, 0, ChannelId.R));
        }

        // ==================== Clone & ContentEquals Tests ====================

        [Fact]
        public void Clone_CreatesIndependentCopy()
        {
            var engine = new PixelEngine(5, 5);
            engine.SetPixel(2, 2, new Pixel32(100, 200, 50, 255));

            var clone = engine.Clone();

            engine.SetPixel(2, 2, new Pixel32(0, 0, 0, 255));

            var clonePixel = clone.GetPixel(2, 2);
            Assert.Equal(100, clonePixel.R);
            Assert.Equal(200, clonePixel.G);
            Assert.Equal(50, clonePixel.B);
        }

        [Fact]
        public void ContentEquals_IdenticalContent_ReturnsTrue()
        {
            var engine1 = new PixelEngine(3, 3);
            var engine2 = new PixelEngine(3, 3);
            engine1.SetPixel(1, 1, new Pixel32(42, 42, 42, 255));
            engine2.SetPixel(1, 1, new Pixel32(42, 42, 42, 255));

            Assert.True(engine1.ContentEquals(engine2));
        }

        [Fact]
        public void ContentEquals_DifferentContent_ReturnsFalse()
        {
            var engine1 = new PixelEngine(3, 3);
            var engine2 = new PixelEngine(3, 3);
            engine1.SetPixel(1, 1, new Pixel32(42, 42, 42, 255));
            engine2.SetPixel(1, 1, new Pixel32(43, 42, 42, 255));

            Assert.False(engine1.ContentEquals(engine2));
        }

        // ==================== GetRawBuffer Tests ====================

        [Fact]
        public void GetRawBuffer_ReturnsCorrectLayout()
        {
            var engine = new PixelEngine(1, 1);
            engine.SetPixel(0, 0, new Pixel32(0x23, 0x5A, 0xBC, 0xFF));

            byte[] buffer = engine.GetRawBuffer();
            Assert.Equal(4, buffer.Length);
            Assert.Equal(0x23, buffer[0]); // R
            Assert.Equal(0x5A, buffer[1]); // G
            Assert.Equal(0xBC, buffer[2]); // B
            Assert.Equal(0xFF, buffer[3]); // A
        }

        [Fact]
        public void GetRawBuffer_IsACopy_ModifyingDoesNotAffectEngine()
        {
            var engine = new PixelEngine(1, 1);
            engine.SetPixel(0, 0, new Pixel32(100, 100, 100, 255));

            byte[] buffer = engine.GetRawBuffer();
            buffer[0] = 0;

            Assert.Equal(100, engine.GetPixel(0, 0).R);
        }
    }
}
