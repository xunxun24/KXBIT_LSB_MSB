using System;
using FypKarls.Core;

namespace FypKarls.Steganography
{
    /// <summary>
    /// Baseline LSB Engine — simple fixed 1-bit sequential LSB steganography.
    /// 
    /// Note: This is an unkeyed baseline implementation for comparative benchmarking.
    /// 
    /// Characteristics:
    ///   - Fixed 1-bit: 1 bit per RGB channel (3 bits/pixel)
    ///   - Unkeyed: Sequential row-major embedding order
    ///   - Unmasked: Modifies all pixels without ROI constraints
    ///   - Non-adaptive: Does not evaluate local pixel variance/complexity
    /// 
    /// Applications:
    ///   Benchmark against KARLS across PSNR, SSIM, MSE, payload capacity, and security metrics.
    /// </summary>
    public static class BasicLsbEngine
    {
        /// <summary>
        /// Baseline LSB embedding.
        /// Embeds bits sequentially into bit 0 (LSB) of R, G, and B channels.
        /// Alpha channel is protected from modification.
        /// </summary>
        /// <param name="image">Target image (modified in-place).</param>
        /// <param name="payload">Payload byte array to embed.</param>
        /// <exception cref="InvalidOperationException">Thrown when payload exceeds image capacity.</exception>
        public static void Embed(PixelEngine image, byte[] payload)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            if (payload == null) throw new ArgumentNullException(nameof(payload));

            int[] bits = BitOps.BytesToBits(payload);
            
            // 3 channels per pixel (R, G, B) × 1 bit = 3 bits/pixel
            int maxCapacityBits = image.TotalPixels * 3;
            if (bits.Length > maxCapacityBits)
                throw new InvalidOperationException(
                    $"Payload too large! Requires {bits.Length} bits, image capacity is {maxCapacityBits} bits " +
                    $"({maxCapacityBits / 8} bytes).");

            int bitIndex = 0;
            ChannelId[] channels = { ChannelId.R, ChannelId.G, ChannelId.B };

            for (int y = 0; y < image.Height && bitIndex < bits.Length; y++)
            {
                for (int x = 0; x < image.Width && bitIndex < bits.Length; x++)
                {
                    foreach (var channel in channels)
                    {
                        if (bitIndex >= bits.Length) break;

                        // Embed bit into channel bit 0 (LSB)
                        image.SetBit(x, y, channel, 0, bits[bitIndex]);
                        bitIndex++;
                    }
                }
            }
        }

        /// <summary>
        /// Baseline LSB extraction.
        /// Extracts bits sequentially from bit 0 (LSB) of R, G, and B channels across all pixels.
        /// </summary>
        /// <param name="image">Stego image.</param>
        /// <param name="payloadLengthBytes">Number of payload bytes to extract.</param>
        /// <returns>Extracted payload byte array.</returns>
        public static byte[] Extract(PixelEngine image, int payloadLengthBytes)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            if (payloadLengthBytes <= 0) throw new ArgumentOutOfRangeException(nameof(payloadLengthBytes));

            int totalBits = payloadLengthBytes * 8;
            int[] bits = new int[totalBits];
            int bitIndex = 0;
            ChannelId[] channels = { ChannelId.R, ChannelId.G, ChannelId.B };

            for (int y = 0; y < image.Height && bitIndex < totalBits; y++)
            {
                for (int x = 0; x < image.Width && bitIndex < totalBits; x++)
                {
                    foreach (var channel in channels)
                    {
                        if (bitIndex >= totalBits) break;

                        bits[bitIndex] = image.GetBit(x, y, channel, 0);
                        bitIndex++;
                    }
                }
            }

            return BitOps.BitsToBytes(bits);
        }

        /// <summary>
        /// Calculates baseline LSB payload capacity in bytes.
        /// </summary>
        public static int CalculateCapacity(PixelEngine image)
        {
            // 3 channels per pixel × 1 bit = 3 bits/pixel
            return (image.TotalPixels * 3) / 8;
        }
    }
}
