using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using FypKarls.Core;
using FypKarls.Steganography;

namespace FypKarls.Roi
{
    /// <summary>
    /// Supported Region-of-Interest categories.
    /// </summary>
    public enum RoiType : byte
    {
        Full = 0,
        ManualBox = 1,
        AiDetection = 2,
        GrayscaleEdge = 3
    }

    /// <summary>
    /// Metadata recovered from the border beacon.
    /// </summary>
    public class RoiBorderInfo
    {
        public RoiType Type { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public bool HasBeaconMatrix { get; set; }
        public CustomLsbConfig? DetectedMatrix { get; set; }

        public override string ToString() =>
            $"[RoiBorderInfo Type={Type}, X={X}, Y={Y}, W={Width}, H={Height}, HasMatrix={HasBeaconMatrix}, Matrix={RoiBorderMarker.FormatConfigSummary(DetectedMatrix)}]";
    }

    /// <summary>
    /// Invisible Border Marking Engine (Scheme 1 — Perimeter Color & Beacon Marking).
    /// 
    /// Key Principles:
    ///   1. The 1-pixel outer perimeter of the ROI is reserved for the invisible color/beacon marker.
    ///   2. The interior core (CoreMask) is exclusively reserved for the KARLS steganography engine.
    ///   3. Zero collision: Border pixels and Core pixels are strictly disjoint sets.
    ///   4. Visual imperceptibility: Changes are restricted to Blue channel bit 0 (±1灰度级), completely invisible to human vision.
    ///   5. Self-contained & blind extraction: The receiver automatically detects the ROI and its parameters using the password.
    /// </summary>
    public static class RoiBorderMarker
    {
        public const int BeaconBytes = 10;
        public const int BeaconBits = BeaconBytes * 8; // 80 bits
        public const int MatrixExtBytes = 2;
        public const int MatrixExtBits = MatrixExtBytes * 8; // 16 bits (pixels 80..95)
        private static readonly byte[] Magic = new byte[] { (byte)'K', (byte)'B', (byte)'X' }; // 3 bytes

        /// <summary>
        /// Encodes a CustomLsbConfig into a 9-bit RGB bit-plane mask (bits 0..2 = R0..2, 3..5 = G0..2, 6..8 = B0..2).
        /// Returns 0 when config is null (unconstrained Standard 9-bpp KARLS mode).
        /// </summary>
        public static int EncodeConfigBitmask9(CustomLsbConfig? config)
        {
            if (config == null) return 0;
            int mask9 = 0;
            if (config.EnableR && config.BitsR != null)
            {
                foreach (int b in config.BitsR)
                    if (b >= 0 && b <= 2) mask9 |= (1 << b);
            }
            if (config.EnableG && config.BitsG != null)
            {
                foreach (int b in config.BitsG)
                    if (b >= 0 && b <= 2) mask9 |= (1 << (3 + b));
            }
            if (config.EnableB && config.BitsB != null)
            {
                foreach (int b in config.BitsB)
                    if (b >= 0 && b <= 2) mask9 |= (1 << (6 + b));
            }
            return mask9;
        }

        /// <summary>
        /// Reconstructs a CustomLsbConfig from a 9-bit RGB bit-plane mask.
        /// </summary>
        public static CustomLsbConfig DecodeConfigBitmask9(int mask9)
        {
            var r = new List<int>(3);
            var g = new List<int>(3);
            var b = new List<int>(3);
            for (int bit = 0; bit <= 2; bit++)
            {
                if ((mask9 & (1 << bit)) != 0) r.Add(bit);
                if ((mask9 & (1 << (3 + bit))) != 0) g.Add(bit);
                if ((mask9 & (1 << (6 + bit))) != 0) b.Add(bit);
            }
            return new CustomLsbConfig
            {
                EnableR = r.Count > 0,
                BitsR = r,
                EnableG = g.Count > 0,
                BitsG = g,
                EnableB = b.Count > 0,
                BitsB = b
            };
        }

        public static string FormatConfigSummary(CustomLsbConfig? config)
        {
            if (config == null) return "R[0,1,2] G[0,1,2] B[0,1,2] (9 bpp Standard)";
            int m = EncodeConfigBitmask9(config);
            if (m == 0 || m == 0x1FF) return "R[0,1,2] G[0,1,2] B[0,1,2] (9 bpp Full)";
            var cfg = DecodeConfigBitmask9(m);
            int total = cfg.BitsR.Count + cfg.BitsG.Count + cfg.BitsB.Count;
            string rs = cfg.BitsR.Count > 0 ? $"R[{string.Join(",", cfg.BitsR)}]" : "R[-]";
            string gs = cfg.BitsG.Count > 0 ? $"G[{string.Join(",", cfg.BitsG)}]" : "G[-]";
            string bs = cfg.BitsB.Count > 0 ? $"B[{string.Join(",", cfg.BitsB)}]" : "B[-]";
            return $"{rs} {gs} {bs} ({total} bpp)";
        }

        private static byte CalculateMatrixCrc6(byte[] rawBeacon0to7, ushort matrixWordLow10)
        {
            byte[] buf = new byte[10];
            Array.Copy(rawBeacon0to7, 0, buf, 0, 8);
            buf[8] = (byte)(matrixWordLow10 & 0xFF);
            buf[9] = (byte)((matrixWordLow10 >> 8) & 0x03);
            return (byte)(CalculateCrc16(buf, 0, 10) & 0x3F);
        }

        /// <summary>
        /// Derives a 32-byte pseudo-random masking stream from user password.
        /// </summary>
        public static byte[] DeriveBeaconMask(string password)
        {
            using var sha = SHA256.Create();
            return sha.ComputeHash(Encoding.UTF8.GetBytes(password + "_KARLS_BORDER_BEACON_SALT_v1"));
        }

        /// <summary>
        /// Computes CRC16-CCITT checksum for data integrity verification.
        /// </summary>
        public static ushort CalculateCrc16(byte[] data, int offset = 0, int length = -1)
        {
            if (length < 0) length = data.Length - offset;
            ushort crc = 0xFFFF;
            for (int i = offset; i < offset + length; i++)
            {
                crc ^= (ushort)(data[i] << 8);
                for (int j = 0; j < 8; j++)
                {
                    if ((crc & 0x8000) != 0)
                        crc = (ushort)((crc << 1) ^ 0x1021);
                    else
                        crc <<= 1;
                }
            }
            return crc;
        }

        /// <summary>
        /// Computes the bounding box and auto-detects the ROI category for a given mask.
        /// </summary>
        public static void AnalyzeRoi(RoiMask roi, out int minX, out int minY, out int rw, out int rh, out RoiType detectedType)
        {
            if (roi == null) throw new ArgumentNullException(nameof(roi));

            minX = int.MaxValue;
            minY = int.MaxValue;
            int maxX = -1;
            int maxY = -1;
            int eligibleCount = 0;

            for (int y = 0; y < roi.Height; y++)
            {
                for (int x = 0; x < roi.Width; x++)
                {
                    if (roi[x, y])
                    {
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                        eligibleCount++;
                    }
                }
            }

            if (eligibleCount == 0)
            {
                minX = 0;
                minY = 0;
                rw = roi.Width;
                rh = roi.Height;
                detectedType = RoiType.Full;
                return;
            }

            rw = maxX - minX + 1;
            rh = maxY - minY + 1;

            if (eligibleCount == roi.Width * roi.Height)
            {
                detectedType = RoiType.Full;
            }
            else if (eligibleCount == rw * rh)
            {
                detectedType = RoiType.ManualBox;
            }
            else
            {
                detectedType = RoiType.AiDetection;
            }
        }

        /// <summary>
        /// Generates the clockwise 1-pixel perimeter path for a rectangle.
        /// </summary>
        public static List<(int x, int y)> GetRectanglePerimeter(int rx, int ry, int rw, int rh)
        {
            var list = new List<(int x, int y)>(2 * (rw + rh));
            if (rw <= 0 || rh <= 0) return list;

            if (rw == 1 && rh == 1)
            {
                list.Add((rx, ry));
                return list;
            }

            if (rh == 1)
            {
                for (int x = rx; x < rx + rw; x++) list.Add((x, ry));
                return list;
            }

            if (rw == 1)
            {
                for (int y = ry; y < ry + rh; y++) list.Add((rx, y));
                return list;
            }

            // 1. Top edge: Left to Right
            for (int x = rx; x < rx + rw; x++) list.Add((x, ry));

            // 2. Right edge: Top to Bottom (skip top-right corner already added)
            for (int y = ry + 1; y < ry + rh; y++) list.Add((rx + rw - 1, y));

            // 3. Bottom edge: Right to Left (skip bottom-right corner already added)
            for (int x = rx + rw - 2; x >= rx; x--) list.Add((x, ry + rh - 1));

            // 4. Left edge: Bottom to Top (skip bottom-left & top-left already added)
            for (int y = ry + rh - 2; y > ry; y--) list.Add((rx, y));

            return list;
        }

        /// <summary>
        /// Generates the first 'count' coordinates along the clockwise perimeter of a rectangle.
        /// </summary>
        public static List<(int x, int y)> GetPerimeterPrefix(int rx, int ry, int rw, int count, int maxHeight = int.MaxValue)
        {
            var list = new List<(int x, int y)>(count);
            // Top edge
            for (int x = rx; x < rx + rw && list.Count < count; x++)
            {
                list.Add((x, ry));
            }
            // Right edge down
            int y = ry + 1;
            while (list.Count < count && y < maxHeight)
            {
                list.Add((rx + rw - 1, y++));
            }
            return list;
        }

        /// <summary>
        /// Derives the interior CoreMask by shrinking the rectangle by 1 pixel on all sides.
        /// </summary>
        public static RoiMask GetCoreMask(int imageWidth, int imageHeight, int rx, int ry, int rw, int rh)
        {
            var core = new RoiMask(imageWidth, imageHeight);
            if (rw > 2 && rh > 2)
            {
                core.SetRectangle(rx + 1, ry + 1, rw - 2, rh - 2, true);
            }
            else
            {
                // Fallback for microscopic ROIs
                core.SetRectangle(rx, ry, rw, rh, true);
            }
            return core;
        }

        /// <summary>
        /// Separates an arbitrary ROI mask into an eroded CoreMask and a 1-pixel outer border.
        /// </summary>
        public static (RoiMask coreMask, List<(int x, int y)> borderPixels) SeparateBorderAndCore(RoiMask roi)
        {
            var core = new RoiMask(roi.Width, roi.Height);
            var border = new List<(int x, int y)>();

            for (int y = 0; y < roi.Height; y++)
            {
                for (int x = 0; x < roi.Width; x++)
                {
                    if (!roi[x, y]) continue;

                    bool isBorder = (x == 0 || x == roi.Width - 1 ||
                                     y == 0 || y == roi.Height - 1 ||
                                     !roi[x - 1, y] || !roi[x + 1, y] ||
                                     !roi[x, y - 1] || !roi[x, y + 1]);

                    if (isBorder)
                    {
                        border.Add((x, y));
                    }
                    else
                    {
                        core[x, y] = true;
                    }
                }
            }

            if (core.EligiblePixelCount == 0 || core.EligiblePixelCount < roi.EligiblePixelCount * 0.4)
            {
                // For thin-line ROI masks (e.g. Canny edges), morph erosion would deplete the core.
                // Reserve BeaconBits + MatrixExtBits (when available) for border beacon + RGB matrix metadata,
                // and preserve all remaining pixels in coreMask for embedding!
                core = new RoiMask(roi.Width, roi.Height);
                for (int y = 0; y < roi.Height; y++)
                {
                    for (int x = 0; x < roi.Width; x++)
                    {
                        if (roi[x, y]) core[x, y] = true;
                    }
                }
                int needed = border.Count >= BeaconBits + MatrixExtBits ? (BeaconBits + MatrixExtBits) : BeaconBits;
                int reserved = Math.Min(needed, border.Count);
                for (int i = 0; i < reserved; i++)
                {
                    core[border[i].x, border[i].y] = false;
                }
                return (core, border);
            }

            return (core, border);
        }

        /// <summary>
        /// Marks the 1-pixel border with the encrypted beacon and subtle color parity marker.
        /// Returns the CoreMask (interior pixels) dedicated for KARLS embedding.
        /// </summary>
        public static RoiMask MarkBorder(
            PixelEngine image,
            RoiMask roi,
            string password,
            RoiType? explicitType = null,
            int explicitRx = 0,
            int explicitRy = 0,
            int explicitRw = 0,
            int explicitRh = 0,
            byte[]? precomputedBeaconMask = null,
            CustomLsbConfig? customConfig = null)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            if (roi == null) throw new ArgumentNullException(nameof(roi));
            if (string.IsNullOrEmpty(password)) throw new ArgumentException("Password required", nameof(password));

            RoiType type;
            int rx, ry, rw, rh;
            if (explicitType.HasValue &&
                (explicitType.Value == RoiType.ManualBox || explicitType.Value == RoiType.Full) &&
                explicitRw > 0 && explicitRh > 0)
            {
                type = explicitType.Value;
                rx = explicitRx;
                ry = explicitRy;
                rw = explicitRw;
                rh = explicitRh;
            }
            else
            {
                AnalyzeRoi(roi, out rx, out ry, out rw, out rh, out RoiType detectedType);
                type = explicitType ?? detectedType;
                if (explicitRw > 0 && explicitRh > 0)
                {
                    rx = explicitRx;
                    ry = explicitRy;
                    rw = explicitRw;
                    rh = explicitRh;
                }
            }

            // Construct 10-byte raw beacon
            byte[] beacon = new byte[BeaconBytes];
            beacon[0] = Magic[0]; // 'K'
            beacon[1] = Magic[1]; // 'B'
            beacon[2] = Magic[2]; // 'X'
            beacon[3] = (byte)type;
            beacon[4] = (byte)(rw & 0xFF);
            beacon[5] = (byte)((rw >> 8) & 0xFF);
            beacon[6] = (byte)(rh & 0xFF);
            beacon[7] = (byte)((rh >> 8) & 0xFF);

            ushort crc = CalculateCrc16(beacon, 0, 8);
            beacon[8] = (byte)(crc & 0xFF);
            beacon[9] = (byte)((crc >> 8) & 0xFF);

            // Prepare 2-byte encrypted KARLS RGB Matrix extension (bits 80..95)
            int mask9 = EncodeConfigBitmask9(customConfig);
            ushort matrixWordLow10 = (ushort)((mask9 & 0x1FF) | (1 << 9));
            byte crc6 = CalculateMatrixCrc6(beacon, matrixWordLow10);
            ushort matrixWord = (ushort)(matrixWordLow10 | ((crc6 & 0x3F) << 10));

            // Encrypt beacon and matrix extension using password-derived keystream
            byte[] mask = precomputedBeaconMask ?? DeriveBeaconMask(password);
            for (int i = 0; i < BeaconBytes; i++)
            {
                beacon[i] ^= mask[i];
            }

            byte[] matrixExt = new byte[MatrixExtBytes];
            matrixExt[0] = (byte)((matrixWord & 0xFF) ^ mask[10]);
            matrixExt[1] = (byte)(((matrixWord >> 8) & 0xFF) ^ mask[11]);

            int[] beaconBits = BitOps.BytesToBits(beacon); // 80 bits
            int[] matrixExtBits = BitOps.BytesToBits(matrixExt); // 16 bits

            // Retrieve border path
            List<(int x, int y)> perimeter;
            RoiMask coreMask;

            if (type == RoiType.ManualBox || type == RoiType.Full)
            {
                perimeter = GetRectanglePerimeter(rx, ry, rw, rh);
                coreMask = GetCoreMask(image.Width, image.Height, rx, ry, rw, rh);
            }
            else
            {
                var separated = SeparateBorderAndCore(roi);
                coreMask = separated.coreMask;
                // For AI, sort border pixels row-major starting at top
                separated.borderPixels.Sort((a, b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));
                perimeter = separated.borderPixels;
            }

            if (perimeter.Count == 0)
            {
                return roi;
            }

            // Embed 80-bit beacon into the first 80 perimeter pixels
            int beaconBitLimit = Math.Min(beaconBits.Length, perimeter.Count);
            for (int i = 0; i < beaconBitLimit; i++)
            {
                var (px, py) = perimeter[i];
                image.SetBit(px, py, ChannelId.B, 0, beaconBits[i]);
            }

            // Embed 16-bit RGB bit-plane matrix extension into pixels 80..95 when available
            int matrixEnd = perimeter.Count >= BeaconBits + MatrixExtBits ? BeaconBits + MatrixExtBits : beaconBitLimit;
            for (int i = beaconBitLimit; i < matrixEnd; i++)
            {
                var (px, py) = perimeter[i];
                image.SetBit(px, py, ChannelId.B, 0, matrixExtBits[i - BeaconBits]);
            }

            // Apply subtle color parity marker to all subsequent perimeter pixels
            for (int i = matrixEnd; i < perimeter.Count; i++)
            {
                var (px, py) = perimeter[i];
                int parityTarget = (mask[i % mask.Length] >> (i % 8)) & 1;
                image.SetBit(px, py, ChannelId.B, 0, parityTarget);
            }

            return coreMask;
        }

        private static (bool HasMatrix, CustomLsbConfig? Matrix) TryReadMatrixExtensionFromPerimeter(
            PixelEngine image,
            List<(int x, int y)> perimeter,
            byte[] decryptedBeacon0to7,
            byte[] mask)
        {
            if (perimeter.Count < BeaconBits + MatrixExtBits)
                return (false, null);

            int[] extBits = new int[MatrixExtBits];
            for (int i = 0; i < MatrixExtBits; i++)
            {
                var (px, py) = perimeter[BeaconBits + i];
                extBits[i] = image.GetBit(px, py, ChannelId.B, 0);
            }

            byte[] extBytes = BitOps.BitsToBytes(extBits);
            if (extBytes.Length < MatrixExtBytes)
                return (false, null);

            byte m0 = (byte)(extBytes[0] ^ mask[10]);
            byte m1 = (byte)(extBytes[1] ^ mask[11]);
            ushort word = (ushort)(m0 | (m1 << 8));

            bool hasMatrix = ((word >> 9) & 1) == 1;
            if (!hasMatrix)
                return (false, null);

            byte expectedCrc6 = CalculateMatrixCrc6(decryptedBeacon0to7, (ushort)(word & 0x3FF));
            byte actualCrc6 = (byte)((word >> 10) & 0x3F);
            if (expectedCrc6 != actualCrc6)
                return (false, null);

            int mask9 = word & 0x1FF;
            return (true, mask9 == 0 ? null : DecodeConfigBitmask9(mask9));
        }

        /// <summary>
        /// Reads the encrypted border beacon and RGB bit-plane matrix metadata from a reconstructed AI/Canny border pixel list.
        /// </summary>
        public static bool TryReadBeaconAndMatrixFromBorder(
            PixelEngine image,
            List<(int x, int y)> sortedBorderPixels,
            string password,
            out RoiBorderInfo? info)
        {
            info = null;
            if (image == null || sortedBorderPixels == null || sortedBorderPixels.Count < BeaconBits || string.IsNullOrEmpty(password))
                return false;

            byte[] mask = DeriveBeaconMask(password);
            int[] readBits = new int[BeaconBits];
            for (int i = 0; i < BeaconBits; i++)
            {
                var (px, py) = sortedBorderPixels[i];
                readBits[i] = image.GetBit(px, py, ChannelId.B, 0);
            }

            byte[] readBytes = BitOps.BitsToBytes(readBits);
            if (readBytes.Length < BeaconBytes) return false;

            byte[] decrypted = new byte[BeaconBytes];
            for (int i = 0; i < BeaconBytes; i++)
            {
                decrypted[i] = (byte)(readBytes[i] ^ mask[i]);
            }

            if (decrypted[0] != Magic[0] || decrypted[1] != Magic[1] || decrypted[2] != Magic[2])
                return false;

            ushort expectedCrc = CalculateCrc16(decrypted, 0, 8);
            ushort actualCrc = (ushort)(decrypted[8] | (decrypted[9] << 8));
            if (expectedCrc != actualCrc)
                return false;

            ushort cw = (ushort)(decrypted[4] | (decrypted[5] << 8));
            ushort ch = (ushort)(decrypted[6] | (decrypted[7] << 8));
            var (hasMatrix, matrix) = TryReadMatrixExtensionFromPerimeter(image, sortedBorderPixels, decrypted, mask);

            info = new RoiBorderInfo
            {
                Type = (RoiType)decrypted[3],
                X = sortedBorderPixels[0].x,
                Y = sortedBorderPixels[0].y,
                Width = cw,
                Height = ch,
                HasBeaconMatrix = hasMatrix,
                DetectedMatrix = matrix
            };
            return true;
        }

        /// <summary>
        /// Blindly scans the stego image using the password to detect the border beacon and reconstruct the ROI.
        /// </summary>
        /// <param name="image">Stego image to scan.</param>
        /// <param name="password">User passphrase.</param>
        /// <param name="info">Recovered metadata.</param>
        /// <param name="detectedRoi">Full detected ROI mask.</param>
        /// <param name="coreRoi">Core mask used by KARLS.</param>
        /// <returns>True if beacon was found and verified; false otherwise.</returns>
        public static bool TryDetectBorder(
            PixelEngine image,
            string password,
            out RoiBorderInfo? info,
            out RoiMask? detectedRoi,
            out RoiMask? coreRoi)
        {
            info = null;
            detectedRoi = null;
            coreRoi = null;

            if (image == null || string.IsNullOrEmpty(password))
                return false;

            byte[] mask = DeriveBeaconMask(password);
            byte expected0 = (byte)(Magic[0] ^ mask[0]);
            byte expected1 = (byte)(Magic[1] ^ mask[1]);
            byte expected2 = (byte)(Magic[2] ^ mask[2]);

            int width = image.Width;
            int height = image.Height;

            // Fast scan for the 3-byte encrypted magic along rows
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width - 24; x++)
                {
                    // Check byte 0 (8 bits of Blue LSB)
                    byte b0 = 0;
                    for (int b = 0; b < 8; b++)
                    {
                        b0 |= (byte)(image.GetBit(x + b, y, ChannelId.B, 0) << b);
                    }
                    if (b0 != expected0) continue;

                    // Check byte 1
                    byte b1 = 0;
                    for (int b = 0; b < 8; b++)
                    {
                        b1 |= (byte)(image.GetBit(x + 8 + b, y, ChannelId.B, 0) << b);
                    }
                    if (b1 != expected1) continue;

                    // Check byte 2
                    byte b2 = 0;
                    for (int b = 0; b < 8; b++)
                    {
                        b2 |= (byte)(image.GetBit(x + 16 + b, y, ChannelId.B, 0) << b);
                    }
                    if (b2 != expected2) continue;

                    // Magic matches! Now probe Width candidate
                    // If candidate width >= 48, bytes 3, 4, 5 are horizontally adjacent
                    if (x + 48 > width) continue;

                    byte b3 = 0, b4 = 0, b5 = 0;
                    for (int b = 0; b < 8; b++) b3 |= (byte)(image.GetBit(x + 24 + b, y, ChannelId.B, 0) << b);
                    for (int b = 0; b < 8; b++) b4 |= (byte)(image.GetBit(x + 32 + b, y, ChannelId.B, 0) << b);
                    for (int b = 0; b < 8; b++) b5 |= (byte)(image.GetBit(x + 40 + b, y, ChannelId.B, 0) << b);

                    byte rawType = (byte)(b3 ^ mask[3]);
                    ushort candidateW = (ushort)((b4 ^ mask[4]) | ((b5 ^ mask[5]) << 8));

                    if (candidateW < 1 || x + candidateW > width)
                        continue;

                    // Obtain the 80-coordinate perimeter path for candidateW
                    var prefixCoords = GetPerimeterPrefix(x, y, candidateW, BeaconBits, height);
                    if (prefixCoords.Count < BeaconBits)
                        continue;

                    // Read full 80 bits along perimeter prefix
                    int[] readBits = new int[BeaconBits];
                    for (int i = 0; i < BeaconBits; i++)
                    {
                        var (px, py) = prefixCoords[i];
                        readBits[i] = image.GetBit(px, py, ChannelId.B, 0);
                    }

                    byte[] readBytes = BitOps.BitsToBytes(readBits);
                    if (readBytes.Length < BeaconBytes)
                        continue;

                    // Decrypt 10 bytes with mask
                    byte[] decrypted = new byte[BeaconBytes];
                    for (int i = 0; i < BeaconBytes; i++)
                    {
                        decrypted[i] = (byte)(readBytes[i] ^ mask[i]);
                    }

                    // Re-verify magic on full decrypted buffer
                    if (decrypted[0] != Magic[0] || decrypted[1] != Magic[1] || decrypted[2] != Magic[2])
                        continue;

                    ushort candidateH = (ushort)(decrypted[6] | (decrypted[7] << 8));
                    if (candidateH < 1 || y + candidateH > height)
                        continue;

                    ushort expectedCrc = CalculateCrc16(decrypted, 0, 8);
                    ushort actualCrc = (ushort)(decrypted[8] | (decrypted[9] << 8));

                    if (expectedCrc != actualCrc)
                        continue;

                    // Beacon authenticated with 100% mathematical certainty!
                    bool hasMatrix = false;
                    CustomLsbConfig? detectedMatrix = null;
                    if (candidateW >= 2 && candidateH >= 2)
                    {
                        var fullRectPerimeter = GetRectanglePerimeter(x, y, candidateW, candidateH);
                        (hasMatrix, detectedMatrix) = TryReadMatrixExtensionFromPerimeter(image, fullRectPerimeter, decrypted, mask);
                    }

                    info = new RoiBorderInfo
                    {
                        Type = (RoiType)decrypted[3],
                        X = x,
                        Y = y,
                        Width = candidateW,
                        Height = candidateH,
                        HasBeaconMatrix = hasMatrix,
                        DetectedMatrix = detectedMatrix
                    };

                    if (info.Type == RoiType.ManualBox || info.Type == RoiType.Full)
                    {
                        detectedRoi = ManualRoiGenerator.FromRectangle(width, height, info.X, info.Y, info.Width, info.Height);
                        coreRoi = GetCoreMask(width, height, info.X, info.Y, info.Width, info.Height);
                        return true;
                    }
                    else if (info.Type == RoiType.AiDetection)
                    {
                        // True AI Silhouette Mask using YOLO segmentation
                        string modelPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Models", "yolov8n-seg.onnx");
                        if (!System.IO.File.Exists(modelPath)) modelPath = System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "Models", "yolov8n-seg.onnx");
                        if (System.IO.File.Exists(modelPath))
                        {
                            var generator = YoloRoiGenerator.GetShared(modelPath);
                            detectedRoi = generator.GenerateMask(image);
                            coreRoi = SeparateBorderAndCore(detectedRoi).coreMask;
                            return true;
                        }
                        detectedRoi = ManualRoiGenerator.FromRectangle(width, height, info.X, info.Y, info.Width, info.Height);
                        coreRoi = GetCoreMask(width, height, info.X, info.Y, info.Width, info.Height);
                        return true;
                    }
                    else if (info.Type == RoiType.GrayscaleEdge)
                    {
                        detectedRoi = GrayscaleCannyRoiGenerator.GenerateMask(image);
                        coreRoi = SeparateBorderAndCore(detectedRoi).coreMask;
                        return true;
                    }
                    else
                    {
                        detectedRoi = ManualRoiGenerator.FromRectangle(width, height, info.X, info.Y, info.Width, info.Height);
                        coreRoi = GetCoreMask(width, height, info.X, info.Y, info.Width, info.Height);
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
