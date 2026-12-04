using System;

namespace FypKarls.Core
{
    /// <summary>
    /// Low-level bit manipulation utilities.
    /// 
    /// Bit indexing convention:
    ///   7 6 5 4 3 2 1 0
    ///                 ↑ bit 0 = Least Significant Bit (LSB)
    ///   ↑ bit 7 = Most Significant Bit (MSB)
    /// 
    /// All steganographic embedding operations build upon these atomic bit operations.
    /// </summary>
    public static class BitOps
    {
        /// <summary>
        /// Gets the bit value at a specified index in a byte.
        /// </summary>
        /// <param name="value">The byte to inspect.</param>
        /// <param name="position">Bit position (0=LSB, 7=MSB).</param>
        /// <returns>The bit value: 0 or 1.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when position is not in [0, 7].</exception>
        public static int GetBit(byte value, int position)
        {
            if (position < 0 || position > 7)
                throw new ArgumentOutOfRangeException(nameof(position), 
                    $"Bit position must be between 0-7, actual value: {position}");

            return (value >> position) & 1;
        }

        /// <summary>
        /// Sets the bit value at a specified index in a byte and returns the modified byte.
        /// </summary>
        /// <param name="value">The original byte.</param>
        /// <param name="position">Bit position (0=LSB, 7=MSB).</param>
        /// <param name="bit">The bit value to set: 0 or 1.</param>
        /// <returns>The modified byte.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when position or bit is invalid.</exception>
        public static byte SetBit(byte value, int position, int bit)
        {
            if (position < 0 || position > 7)
                throw new ArgumentOutOfRangeException(nameof(position),
                    $"Bit position must be between 0-7, actual value: {position}");

            if (bit != 0 && bit != 1)
                throw new ArgumentOutOfRangeException(nameof(bit),
                    $"Bit value must be 0 or 1, actual value: {bit}");

            if (bit == 1)
            {
                // Set the target bit to 1: using OR operation
                return (byte)(value | (1 << position));
            }
            else
            {
                // Set the target bit to 0: using AND NOT operation
                return (byte)(value & ~(1 << position));
            }
        }

        /// <summary>
        /// Toggles (inverts) the bit value at a specified index in a byte.
        /// </summary>
        /// <param name="value">The original byte.</param>
        /// <param name="position">Bit position (0=LSB, 7=MSB).</param>
        /// <returns>The byte with the toggled bit.</returns>
        public static byte ToggleBit(byte value, int position)
        {
            if (position < 0 || position > 7)
                throw new ArgumentOutOfRangeException(nameof(position),
                    $"Bit position must be between 0-7, actual value: {position}");

            return (byte)(value ^ (1 << position));
        }

        /// <summary>
        /// Converts a byte array to an array of individual bits.
        /// Each byte produces 8 bits, starting from LSB.
        /// </summary>
        /// <param name="bytes">The input byte array.</param>
        /// <returns>An array of bits (0 or 1).</returns>
        public static int[] BytesToBits(byte[] bytes)
        {
            int[] bits = new int[bytes.Length * 8];
            for (int i = 0; i < bytes.Length; i++)
            {
                for (int b = 0; b < 8; b++)
                {
                    bits[i * 8 + b] = GetBit(bytes[i], b);
                }
            }
            return bits;
        }

        /// <summary>
        /// Converts an array of bits back into a byte array.
        /// Every 8 bits form one byte, starting from LSB.
        /// If the bit count is not a multiple of 8, the last byte is zero-padded in the MSB.
        /// </summary>
        /// <param name="bits">An array of bits (0 or 1).</param>
        /// <returns>The reconstructed byte array.</returns>
        public static byte[] BitsToBytes(int[] bits)
        {
            int byteCount = (bits.Length + 7) / 8;
            byte[] bytes = new byte[byteCount];

            for (int i = 0; i < bits.Length; i++)
            {
                int byteIndex = i / 8;
                int bitPosition = i % 8;
                bytes[byteIndex] = SetBit(bytes[byteIndex], bitPosition, bits[i]);
            }

            return bytes;
        }
    }
}
