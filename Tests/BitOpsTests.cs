using System;
using Xunit;
using FypKarls.Core;

namespace FypKarls.Tests
{
    /// <summary>
    /// Comprehensive unit tests for BitOps atomic bit manipulation.
    /// Covers all 8 bit positions for Get/Set operations and edge cases.
    /// </summary>
    public class BitOpsTests
    {
        // ==================== GetBit Tests ====================

        [Theory]
        [InlineData(0b00000001, 0, 1)] // bit 0 = 1
        [InlineData(0b00000001, 1, 0)] // bit 1 = 0
        [InlineData(0b10000000, 7, 1)] // bit 7 (MSB) = 1
        [InlineData(0b10000000, 0, 0)] // bit 0 = 0
        [InlineData(0b01010101, 0, 1)] // Alternating pattern
        [InlineData(0b01010101, 1, 0)]
        [InlineData(0b01010101, 2, 1)]
        [InlineData(0b01010101, 3, 0)]
        [InlineData(0b01010101, 4, 1)]
        [InlineData(0b01010101, 5, 0)]
        [InlineData(0b01010101, 6, 1)]
        [InlineData(0b01010101, 7, 0)]
        [InlineData(0b11111111, 0, 1)] // All 1s
        [InlineData(0b11111111, 7, 1)]
        [InlineData(0b00000000, 0, 0)] // All 0s
        [InlineData(0b00000000, 7, 0)]
        public void GetBit_ReturnsCorrectBitValue(byte value, int position, int expected)
        {
            int result = BitOps.GetBit(value, position);
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(8)]
        [InlineData(100)]
        public void GetBit_InvalidPosition_ThrowsException(int position)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => BitOps.GetBit(0xFF, position));
        }

        // ==================== SetBit Tests ====================

        [Fact]
        public void SetBit_SetBit0To1_OnZeroByte()
        {
            byte result = BitOps.SetBit(0b00000000, 0, 1);
            Assert.Equal(0b00000001, result);
        }

        [Fact]
        public void SetBit_SetBit7To1_OnZeroByte()
        {
            byte result = BitOps.SetBit(0b00000000, 7, 1);
            Assert.Equal(0b10000000, result);
        }

        [Fact]
        public void SetBit_SetBit0To0_OnFullByte()
        {
            byte result = BitOps.SetBit(0b11111111, 0, 0);
            Assert.Equal(0b11111110, result);
        }

        [Fact]
        public void SetBit_SetBit7To0_OnFullByte()
        {
            byte result = BitOps.SetBit(0b11111111, 7, 0);
            Assert.Equal(0b01111111, result);
        }

        [Fact]
        public void SetBit_SetSameValue_NoChange()
        {
            byte result = BitOps.SetBit(0b00000001, 0, 1);
            Assert.Equal(0b00000001, result);

            result = BitOps.SetBit(0b11111110, 0, 0);
            Assert.Equal(0b11111110, result);
        }

        [Fact]
        public void SetBit_DoesNotAffectOtherBits()
        {
            byte original = 0b10101010;

            byte result = BitOps.SetBit(original, 0, 1);
            Assert.Equal(0b10101011, result);

            for (int i = 1; i <= 7; i++)
            {
                Assert.Equal(BitOps.GetBit(original, i), BitOps.GetBit(result, i));
            }
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(8)]
        public void SetBit_InvalidPosition_ThrowsException(int position)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => BitOps.SetBit(0, position, 0));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(2)]
        [InlineData(255)]
        public void SetBit_InvalidBitValue_ThrowsException(int bitValue)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => BitOps.SetBit(0, 0, bitValue));
        }

        // ==================== GetBit + SetBit Roundtrip Tests ====================

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(6)]
        [InlineData(7)]
        public void SetThenGet_RoundTrip_AllPositions(int position)
        {
            byte original = 0b10110100;

            byte modified = BitOps.SetBit(original, position, 1);
            Assert.Equal(1, BitOps.GetBit(modified, position));

            modified = BitOps.SetBit(original, position, 0);
            Assert.Equal(0, BitOps.GetBit(modified, position));
        }

        // ==================== ToggleBit Tests ====================

        [Fact]
        public void ToggleBit_FlipsBitCorrectly()
        {
            byte value = 0b00000000;
            value = BitOps.ToggleBit(value, 0);
            Assert.Equal(0b00000001, value);

            value = BitOps.ToggleBit(value, 0);
            Assert.Equal(0b00000000, value);
        }

        // ==================== BytesToBits / BitsToBytes Conversion Tests ====================

        [Fact]
        public void BytesToBits_SingleByte_CorrectOrder()
        {
            byte[] bytes = { 0b00100011 };
            int[] bits = BitOps.BytesToBits(bytes);

            Assert.Equal(8, bits.Length);
            // LSB first: bit0=1, bit1=1, bit2=0, bit3=0, bit4=0, bit5=1, bit6=0, bit7=0
            Assert.Equal(1, bits[0]); // bit 0
            Assert.Equal(1, bits[1]); // bit 1
            Assert.Equal(0, bits[2]); // bit 2
            Assert.Equal(0, bits[3]); // bit 3
            Assert.Equal(0, bits[4]); // bit 4
            Assert.Equal(1, bits[5]); // bit 5
            Assert.Equal(0, bits[6]); // bit 6
            Assert.Equal(0, bits[7]); // bit 7
        }

        [Fact]
        public void BitsToBytes_RoundTrip()
        {
            byte[] original = { 0x4B, 0x41, 0x52, 0x4C, 0x53 }; // "KARLS"
            int[] bits = BitOps.BytesToBits(original);
            byte[] recovered = BitOps.BitsToBytes(bits);

            Assert.Equal(original, recovered);
        }

        [Fact]
        public void BytesToBits_EmptyArray_ReturnsEmpty()
        {
            int[] bits = BitOps.BytesToBits(Array.Empty<byte>());
            Assert.Empty(bits);
        }

        [Fact]
        public void BitsToBytes_NonMultipleOf8_PadsWithZeros()
        {
            // 5 bits → 1 byte, top 3 bits padded with 0
            int[] bits = { 1, 0, 1, 1, 0 };
            byte[] result = BitOps.BitsToBytes(bits);

            Assert.Single(result);
            Assert.Equal(0b00001101, result[0]);
        }
    }
}
