using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using FypKarls.Core;
using FypKarls.Cryptography;
using FypKarls.Roi;
using OpenCvSharp;

namespace FypKarls.Steganography
{
    /// <summary>Single channel/bit-index pair selected for Custom RGB Matrix embedding.</summary>
    public struct CustomBitSlot
    {
        public ChannelId Channel;
        public int BitPosition; // 0 (LSB) .. 7 (MSB)
    }

    /// <summary>User-defined RGB bit-plane mask specifying enabled channels and bit indices.</summary>
    public class CustomLsbConfig
    {
        public bool EnableR { get; set; } = true;
        public bool EnableG { get; set; } = true;
        public bool EnableB { get; set; } = true;
        public List<int> BitsR { get; set; } = new List<int> { 0 };
        public List<int> BitsG { get; set; } = new List<int> { 0 };
        public List<int> BitsB { get; set; } = new List<int> { 0 };

        /// <summary>Flattens enabled channels and valid bit indices (0..7) into ordered embedding slots.</summary>
        public List<CustomBitSlot> GetSlots()
        {
            var slots = new List<CustomBitSlot>();
            if (EnableR && BitsR != null)
            {
                foreach (int b in BitsR)
                {
                    if (b >= 0 && b <= 7) slots.Add(new CustomBitSlot { Channel = ChannelId.R, BitPosition = b });
                }
            }
            if (EnableG && BitsG != null)
            {
                foreach (int b in BitsG)
                {
                    if (b >= 0 && b <= 7) slots.Add(new CustomBitSlot { Channel = ChannelId.G, BitPosition = b });
                }
            }
            if (EnableB && BitsB != null)
            {
                foreach (int b in BitsB)
                {
                    if (b >= 0 && b <= 7) slots.Add(new CustomBitSlot { Channel = ChannelId.B, BitPosition = b });
                }
            }
            return slots;
        }

        /// <summary>Total active bit slots written per ROI pixel (e.g., 1..9 bpp for bits 0..2).</summary>
        public int SlotsPerPixel => GetSlots().Count;
    }

    /// <summary>Metrics, encoded carrier PNG, and amplified diff heatmap returned by CustomLsbEngine.Embed.</summary>
    public class CustomLsbResult
    {
        public bool Success { get; set; }
        public string? ErrorMessage { get; set; }
        public double Psnr { get; set; }
        public double Mse { get; set; }
        public int TotalPixels { get; set; }
        public int ModifiedPixels { get; set; }
        public double ModifiedPercent { get; set; }
        public int TotalCapacityBytes { get; set; }
        public int PayloadBytesUsed { get; set; }
        public double UsagePercent { get; set; }
        public int BitsPerPixel { get; set; }
        public string DiffHeatmapBase64 { get; set; } = "";
        public string StegoImageBase64 { get; set; } = "";
        public bool HasLogo { get; set; }
        public string? LogoBase64 { get; set; }
        public string RoiMode { get; set; } = "full";
        public double RoiCoveragePercent { get; set; } = 100.0;
    }

    /// <summary>Decoded secret text, optional watermark logo, and encryption status from Custom LSB extraction.</summary>
    public class CustomLsbExtractResult
    {
        public bool Success { get; set; }
        public string? ErrorMessage { get; set; }
        public string? Message { get; set; }
        public int PayloadBytesExtracted { get; set; }
        public bool IsEncrypted { get; set; }
        public bool HasLogo { get; set; }
        public string? LogoBase64 { get; set; }
        public byte[]? LogoBytes { get; set; }
    }

    /// <summary>
    /// Granular Custom LSB Steganography Engine.
    /// Empowers users with 100% fine-grained control over individual RGB channels, bit planes, ROI regions, and logo payloads.
    /// </summary>
    public static class CustomLsbEngine
    {
        private static readonly byte[] Magic = new byte[] { (byte)'C', (byte)'L', (byte)'S', (byte)'B' }; // 4 bytes

        /// <summary>
        /// Calculates the usable capacity in bytes for a given image, custom channel configuration, and optional ROI.
        /// </summary>
        public static int CalculateCapacityBytes(PixelEngine image, CustomLsbConfig config, RoiMask? roi = null)
        {
            if (image == null) return 0;
            int slotsPerPixel = config.SlotsPerPixel;
            long availablePixels = (roi != null) ? roi.ActivePixelCount : image.TotalPixels;
            long totalBits = availablePixels * slotsPerPixel;
            return (int)(totalBits / 8);
        }

        /// <summary>
        /// Embeds secret message and optional logo into specific user-selected RGB channels, bit planes, and ROI.
        /// </summary>
        public static CustomLsbResult Embed(PixelEngine image, string message, CustomLsbConfig config, string? password = null, RoiMask? roi = null, byte[]? logoBytes = null)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            if (string.IsNullOrEmpty(message) && (logoBytes == null || logoBytes.Length == 0))
                throw new ArgumentException("Secret message or logo must be provided.");

            var slots = config.GetSlots();
            if (slots.Count == 0)
            {
                throw new InvalidOperationException("At least one RGB channel and bit plane must be enabled.");
            }

            int slotsPerPixel = slots.Count;
            int totalCapacityBytes = CalculateCapacityBytes(image, config, roi);
            long availablePixels = (roi != null) ? roi.ActivePixelCount : image.TotalPixels;
            long totalCapacityBits = availablePixels * slotsPerPixel;

            byte[] plaintextBytes = Encoding.UTF8.GetBytes(message ?? string.Empty);
            bool hasLogo = (logoBytes != null && logoBytes.Length > 0);

            byte[] rawPayload;
            if (hasLogo)
            {
                using var msPayload = new MemoryStream();
                using var wPayload = new BinaryWriter(msPayload);
                wPayload.Write((uint)plaintextBytes.Length);
                wPayload.Write(plaintextBytes);
                wPayload.Write((uint)logoBytes!.Length);
                wPayload.Write(logoBytes);
                rawPayload = msPayload.ToArray();
            }
            else
            {
                rawPayload = plaintextBytes;
            }

            // Checksum covers unencrypted payload so post-decryption tampering is caught immediately
            ushort crc = RoiBorderMarker.CalculateCrc16(rawPayload);

            byte[] package;
            bool isEncrypted = !string.IsNullOrEmpty(password);

            if (isEncrypted)
            {
                byte[] salt = new byte[KeyDerivation.DefaultSaltLength];
                RandomNumberGenerator.Fill(salt);
                byte[] key = KeyDerivation.DeriveKey(password!, salt);
                var (ciphertext, nonce, tag) = PayloadEncryptor.Encrypt(rawPayload, key);

                using var ms = new MemoryStream();
                using var writer = new BinaryWriter(ms);
                writer.Write(Magic);                             // 4 bytes: "CLSB"
                writer.Write((byte)1);                           // 1 byte: isEncrypted = true
                writer.Write((byte)(hasLogo ? 1 : 0));           // 1 byte: hasLogo flag
                writer.Write(crc);                               // 2 bytes: CRC16 of rawPayload
                writer.Write((uint)ciphertext.Length);           // 4 bytes: ciphertext length
                writer.Write(salt);                              // 16 bytes: PBKDF2 salt
                writer.Write(nonce);                             // 12 bytes: AES-GCM nonce
                writer.Write(tag);                               // 16 bytes: AES-GCM tag
                writer.Write(ciphertext);                        // N bytes: ciphertext
                package = ms.ToArray();
            }
            else
            {
                using var ms = new MemoryStream();
                using var writer = new BinaryWriter(ms);
                writer.Write(Magic);                             // 4 bytes: "CLSB"
                writer.Write((byte)0);                           // 1 byte: isEncrypted = false
                writer.Write((byte)(hasLogo ? 1 : 0));           // 1 byte: hasLogo flag
                writer.Write(crc);                               // 2 bytes: CRC16 of rawPayload
                writer.Write((uint)rawPayload.Length);           // 4 bytes: payload length
                writer.Write(rawPayload);                        // N bytes: raw payload
                package = ms.ToArray();
            }

            int[] packageBits = BitOps.BytesToBits(package);
            if (packageBits.Length > totalCapacityBits)
            {
                throw new InvalidOperationException(
                    $"Payload requires {package.Length} bytes ({packageBits.Length} bits with header/metadata), " +
                    $"but current channel & ROI configuration only affords {totalCapacityBytes} bytes. " +
                    $"Please select more channels/bits, expand ROI, or use a larger image.");
            }

            // In-place clone to preserve original
            var stego = image.Clone();
            int bitIndex = 0;
            int totalBitsToEmbed = packageBits.Length;

            for (int y = 0; y < image.Height && bitIndex < totalBitsToEmbed; y++)
            {
                for (int x = 0; x < image.Width && bitIndex < totalBitsToEmbed; x++)
                {
                    if (roi != null && !roi.IsSet(x, y)) continue;

                    foreach (var slot in slots)
                    {
                        if (bitIndex >= totalBitsToEmbed) break;
                        stego.SetBit(x, y, slot.Channel, slot.BitPosition, packageBits[bitIndex]);
                        bitIndex++;
                    }
                }
            }

            // Calculate Metrics
            double sumSquaredError = 0;
            int modifiedPixels = 0;
            int width = image.Width;
            int height = image.Height;
            int totalPixels = width * height;

            var diffEngine = new PixelEngine(width, height);

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    Pixel32 origP = image.GetPixel(x, y);
                    Pixel32 stegoP = stego.GetPixel(x, y);

                    int dr = stegoP.R - origP.R;
                    int dg = stegoP.G - origP.G;
                    int db = stegoP.B - origP.B;

                    if (dr != 0 || dg != 0 || db != 0)
                    {
                        modifiedPixels++;
                        sumSquaredError += (dr * dr + dg * dg + db * db) / 3.0;

                        // 35x amplified color-coded channel visualization
                        int ampR = Math.Min(255, Math.Abs(dr) * 40 + (dr != 0 ? 50 : 0));
                        int ampG = Math.Min(255, Math.Abs(dg) * 40 + (dg != 0 ? 50 : 0));
                        int ampB = Math.Min(255, Math.Abs(db) * 40 + (db != 0 ? 50 : 0));

                        // Electric cyan if only blue changed
                        if (ampR == 0 && ampG == 0 && ampB > 0)
                        {
                            ampG = (byte)(ampB * 0.85); // glowing cyan-blue
                        }

                        diffEngine.SetPixel(x, y, new Pixel32((byte)ampR, (byte)ampG, (byte)ampB, 255));
                    }
                    else
                    {
                        byte g = (byte)(0.299 * origP.R + 0.587 * origP.G + 0.114 * origP.B);
                        g = (byte)(g * 0.4); // Dimmed grayscale carrier
                        diffEngine.SetPixel(x, y, new Pixel32(g, g, g, 255));
                    }
                }
            }

            double mse = sumSquaredError / totalPixels;
            double psnr = mse > 0 ? (10 * Math.Log10((255.0 * 255.0) / mse)) : 999.0;
            double modifiedPercent = (double)modifiedPixels / totalPixels * 100.0;
            double usagePercent = (double)package.Length / Math.Max(1, totalCapacityBytes) * 100.0;

            byte[] stegoPng = BmpHandler.ToPngBytes(stego);
            byte[] diffPng = BmpHandler.ToPngBytes(diffEngine);

            string? logoBase64 = null;
            if (hasLogo && logoBytes != null)
            {
                string mime = "image/png";
                if (logoBytes.Length > 2 && logoBytes[0] == 0x42 && logoBytes[1] == 0x4D) mime = "image/bmp";
                else if (logoBytes.Length > 2 && logoBytes[0] == 0xFF && logoBytes[1] == 0xD8) mime = "image/jpeg";
                logoBase64 = $"data:{mime};base64," + Convert.ToBase64String(logoBytes);
            }

            double roiCoverage = roi != null ? Math.Round(roi.CoveragePercent, 2) : 100.0;
            string roiModeStr = roi != null ? (roi.IsOrganicSilhouette ? "ai" : "manual") : "full";

            return new CustomLsbResult
            {
                Success = true,
                Psnr = Math.Round(psnr, 2),
                Mse = Math.Round(mse, 4),
                TotalPixels = totalPixels,
                ModifiedPixels = modifiedPixels,
                ModifiedPercent = Math.Round(modifiedPercent, 2),
                TotalCapacityBytes = totalCapacityBytes,
                PayloadBytesUsed = package.Length,
                UsagePercent = Math.Round(usagePercent, 2),
                BitsPerPixel = slotsPerPixel,
                StegoImageBase64 = "data:image/png;base64," + Convert.ToBase64String(stegoPng),
                DiffHeatmapBase64 = "data:image/png;base64," + Convert.ToBase64String(diffPng),
                HasLogo = hasLogo,
                LogoBase64 = logoBase64,
                RoiMode = roiModeStr,
                RoiCoveragePercent = roiCoverage
            };
        }

        /// <summary>
        /// Extracts and decrypts secret message and optional logo from custom RGB channels and bit planes.
        /// </summary>
        public static CustomLsbExtractResult Extract(PixelEngine image, CustomLsbConfig config, string? password = null, RoiMask? roi = null)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));

            var slots = config.GetSlots();
            if (slots.Count == 0)
            {
                return new CustomLsbExtractResult
                {
                    Success = false,
                    ErrorMessage = "Please enable at least one RGB channel and bit plane to extract."
                };
            }

            int headerBitsCount = 12 * 8; // 96 bits for fixed header
            int[] headerBits = new int[headerBitsCount];
            int bitIdx = 0;

            // Stream header bits
            for (int y = 0; y < image.Height && bitIdx < headerBitsCount; y++)
            {
                for (int x = 0; x < image.Width && bitIdx < headerBitsCount; x++)
                {
                    if (roi != null && !roi.IsSet(x, y)) continue;

                    foreach (var slot in slots)
                    {
                        if (bitIdx >= headerBitsCount) break;
                        headerBits[bitIdx] = image.GetBit(x, y, slot.Channel, slot.BitPosition);
                        bitIdx++;
                    }
                }
            }

            if (bitIdx < headerBitsCount)
            {
                return new CustomLsbExtractResult
                {
                    Success = false,
                    ErrorMessage = "Carrier image has insufficient pixels to contain a Custom LSB header."
                };
            }

            byte[] headerBytes = BitOps.BitsToBytes(headerBits);
            using var msHeader = new MemoryStream(headerBytes);
            using var reader = new BinaryReader(msHeader);

            byte[] magic = reader.ReadBytes(4);
            if (magic[0] != Magic[0] || magic[1] != Magic[1] || magic[2] != Magic[2] || magic[3] != Magic[3])
            {
                return new CustomLsbExtractResult
                {
                    Success = false,
                    ErrorMessage = "Custom LSB signature (CLSB) not found! Ensure the exact same channels, bit positions, and ROI are selected as when embedded."
                };
            }

            bool isEncrypted = reader.ReadByte() == 1;
            bool hasLogo = reader.ReadByte() == 1; // Read hasLogo from byte 5
            ushort expectedCrc = reader.ReadUInt16();
            uint payloadLen = reader.ReadUInt32();

            if (payloadLen == 0 || payloadLen > 50_000_000)
            {
                return new CustomLsbExtractResult
                {
                    Success = false,
                    ErrorMessage = $"Corrupted payload length descriptor ({payloadLen} bytes)."
                };
            }

            int extraEnvelopeBytes = isEncrypted ? (16 + 12 + 16) : 0; // Salt + Nonce + Tag
            int totalPayloadBytes = (int)payloadLen + extraEnvelopeBytes;
            int totalBitsNeeded = (12 + totalPayloadBytes) * 8;

            int[] allBits = new int[totalBitsNeeded];
            bitIdx = 0;

            for (int y = 0; y < image.Height && bitIdx < totalBitsNeeded; y++)
            {
                for (int x = 0; x < image.Width && bitIdx < totalBitsNeeded; x++)
                {
                    if (roi != null && !roi.IsSet(x, y)) continue;

                    foreach (var slot in slots)
                    {
                        if (bitIdx >= totalBitsNeeded) break;
                        allBits[bitIdx] = image.GetBit(x, y, slot.Channel, slot.BitPosition);
                        bitIdx++;
                    }
                }
            }

            if (bitIdx < totalBitsNeeded)
            {
                return new CustomLsbExtractResult
                {
                    Success = false,
                    ErrorMessage = "Image payload stream was truncated or damaged."
                };
            }

            byte[] fullBytes = BitOps.BitsToBytes(allBits);
            using var msPayload = new MemoryStream(fullBytes);
            msPayload.Seek(12, SeekOrigin.Begin); // skip header
            using var payloadReader = new BinaryReader(msPayload);

            byte[] rawPayload;
            if (isEncrypted)
            {
                if (string.IsNullOrEmpty(password))
                {
                    return new CustomLsbExtractResult
                    {
                        Success = false,
                        IsEncrypted = true,
                        ErrorMessage = "This Custom LSB secret is encrypted with a password. Please enter the password to decrypt."
                    };
                }

                byte[] salt = payloadReader.ReadBytes(16);
                byte[] nonce = payloadReader.ReadBytes(12);
                byte[] tag = payloadReader.ReadBytes(16);
                byte[] ciphertext = payloadReader.ReadBytes((int)payloadLen);

                byte[] key = KeyDerivation.DeriveKey(password, salt);
                try
                {
                    rawPayload = PayloadEncryptor.Decrypt(ciphertext, key, nonce, tag);
                }
                catch (CryptographicException)
                {
                    return new CustomLsbExtractResult
                    {
                        Success = false,
                        IsEncrypted = true,
                        ErrorMessage = "Decryption failed! Incorrect password or payload corrupted."
                    };
                }
            }
            else
            {
                rawPayload = payloadReader.ReadBytes((int)payloadLen);
            }

            ushort actualCrc = RoiBorderMarker.CalculateCrc16(rawPayload);
            if (actualCrc != expectedCrc)
            {
                return new CustomLsbExtractResult
                {
                    Success = false,
                    ErrorMessage = "CRC16 integrity verification failed! Data may have been tampered with or modified."
                };
            }

            string extractedText;
            byte[]? extractedLogo = null;
            string? logoBase64 = null;

            if (hasLogo)
            {
                using var msDec = new MemoryStream(rawPayload);
                using var rDec = new BinaryReader(msDec);
                uint textLen = rDec.ReadUInt32();
                byte[] textBytes = rDec.ReadBytes((int)textLen);
                uint logoLen = rDec.ReadUInt32();
                extractedLogo = rDec.ReadBytes((int)logoLen);

                extractedText = Encoding.UTF8.GetString(textBytes);
                string mime = "image/png";
                if (extractedLogo.Length > 2 && extractedLogo[0] == 0x42 && extractedLogo[1] == 0x4D) mime = "image/bmp";
                else if (extractedLogo.Length > 2 && extractedLogo[0] == 0xFF && extractedLogo[1] == 0xD8) mime = "image/jpeg";
                logoBase64 = $"data:{mime};base64," + Convert.ToBase64String(extractedLogo);
            }
            else
            {
                extractedText = Encoding.UTF8.GetString(rawPayload);
            }

            return new CustomLsbExtractResult
            {
                Success = true,
                Message = extractedText,
                PayloadBytesExtracted = rawPayload.Length,
                IsEncrypted = isEncrypted,
                HasLogo = hasLogo,
                LogoBase64 = logoBase64,
                LogoBytes = extractedLogo
            };
        }

        /// <summary>
        /// Slices an image channel into 8 individual bit planes (Bit 0 LSB through Bit 7 MSB).
        /// Returns 8 base64 PNG images for interactive scientific visualization.
        /// </summary>
        public static string[] ExtractBitPlanes(PixelEngine image, ChannelId channel)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));

            int width = image.Width;
            int height = image.Height;
            string[] planeBase64s = new string[8];

            for (int bit = 0; bit < 8; bit++)
            {
                using var planeMat = new Mat(height, width, MatType.CV_8UC1);
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int bitVal = image.GetBit(x, y, channel, bit);
                        planeMat.Set(y, x, (byte)(bitVal == 1 ? 255 : 0));
                    }
                }
                Cv2.ImEncode(".png", planeMat, out byte[] buf);
                planeBase64s[bit] = "data:image/png;base64," + Convert.ToBase64String(buf);
            }

            return planeBase64s;
        }
    }
}

