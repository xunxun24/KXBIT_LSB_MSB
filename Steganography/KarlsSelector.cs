using System;
using System.Security.Cryptography;
using FypKarls.Core;

namespace FypKarls.Steganography
{
    /// <summary>
    /// KARLS Embedding Decision Structure.
    /// Specifies how a specific pixel should be processed — target channels, bit counts, and bit positions.
    /// </summary>
    public struct EmbeddingDecision
    {
        /// <summary>Whether this pixel should be skipped (no data embedded).</summary>
        public bool Skip;

        /// <summary>Total number of bits embeddable by this decision.</summary>
        public int TotalBits;

        /// <summary>Per-channel embedding parameters.</summary>
        public ChannelDecision[] Channels;
    }

    /// <summary>
    /// Channel-level embedding decision.
    /// </summary>
    public struct ChannelDecision
    {
        /// <summary>Channel identifier (R, G, B).</summary>
        public ChannelId Channel;

        /// <summary>Number of bits embedded in this channel (0-3).</summary>
        public int BitCount;

        /// <summary>Bit positions utilized (selected deterministically from {0, 1, 2}).</summary>
        public int[] BitPositions;
    }

    /// <summary>
    /// KARLS Core Selection Function — Deterministically dictates embedding patterns per pixel.
    /// 
    /// Function signature:
    ///   F(secretKey, x, y, complexity) → EmbeddingDecision
    /// 
    /// Invariants:
    ///   - Identical inputs must deterministically produce identical output decisions.
    ///   - Shared between embedding and extraction engines.
    ///   - Different keys produce distinct pseudorandom embedding patterns.
    /// 
    /// Algorithm:
    ///   1. Computes HMAC-SHA256(secretKey, x || y) → 32-byte digest.
    ///   2. Extracts skip flag, channel combinations, and bit positions from digest bytes.
    ///   3. Local complexity modulates maximum permissible bits per channel.
    ///   4. Alpha channel remains strictly protected.
    /// </summary>
    public static class KarlsSelector
    {
        /// <summary>Skip denominator (higher value = fewer skipped pixels). Default: 5 (~20% skipped).</summary>
        public static int SkipDenominator { get; set; } = 5;

        /// <summary>Maximum permissible bit index (0, 1, 2 = lowest 3 bit planes).</summary>
        public static int MaxBitPosition { get; set; } = 2;

        // Available RGB channel combinations
        private static readonly ChannelId[][] ChannelCombinations = new[]
        {
            new[] { ChannelId.R },
            new[] { ChannelId.G },
            new[] { ChannelId.B },
            new[] { ChannelId.R, ChannelId.G },
            new[] { ChannelId.G, ChannelId.B },
            new[] { ChannelId.R, ChannelId.B },
        };

        private static readonly int[][] CachedBitPositions1 = new int[][]
        {
            new int[] { 0 },
            new int[] { 1 },
            new int[] { 2 }
        };

        private static readonly int[][] CachedBitPositions2 = new int[][]
        {
            new int[] { 0, 1 },
            new int[] { 0, 2 },
            new int[] { 1, 2 }
        };

        private static readonly int[] CachedBitPositions3 = new int[] { 0, 1, 2 };

        /// <summary>
        /// Core deterministic selection function.
        /// 
        /// Returns a deterministic EmbeddingDecision for a given key, coordinate, complexity,
        /// and optional custom bit-plane and channel matrix constraints (Configurable KARLS).
        /// </summary>
        /// <param name="secretKey">Derived secret key bytes.</param>
        /// <param name="x">Pixel X coordinate.</param>
        /// <param name="y">Pixel Y coordinate.</param>
        /// <param name="complexity">Pixel local complexity level.</param>
        /// <param name="customConfig">Optional user-defined bit-plane and channel matrix constraints.</param>
        /// <returns>Deterministic EmbeddingDecision.</returns>
        public static EmbeddingDecision Decide(byte[] secretKey, int x, int y, ComplexityLevel complexity, CustomLsbConfig? customConfig = null)
        {
            if (secretKey == null || secretKey.Length == 0)
                throw new ArgumentException("Secret key cannot be null or empty", nameof(secretKey));

            // Step 1: Compute per-pixel HMAC with zero allocation stackalloc
            Span<byte> input = stackalloc byte[8];
            BitConverter.TryWriteBytes(input.Slice(0, 4), x);
            BitConverter.TryWriteBytes(input.Slice(4, 4), y);

            Span<byte> hash = stackalloc byte[32];
            HMACSHA256.HashData(secretKey, input, hash);

            // Step 2: Extract decision components
            // 2a: Skip decision — using hash[0]
            bool skip = (hash[0] % SkipDenominator) == 0;
            if (skip)
            {
                return new EmbeddingDecision { Skip = true, TotalBits = 0, Channels = Array.Empty<ChannelDecision>() };
            }

            // ---------------- Standard Unconstrained KARLS Fast Path ----------------
            if (customConfig == null)
            {
                int comboIndex = hash[1] % ChannelCombinations.Length;
                ChannelId[] selectedChannels = ChannelCombinations[comboIndex];

                int maxBitsPerChannel = complexity switch
                {
                    ComplexityLevel.Low => 1,
                    ComplexityLevel.Medium => 2,
                    ComplexityLevel.High => 3,
                    _ => 1
                };

                var channelDecisions = new ChannelDecision[selectedChannels.Length];
                int totalBits = 0;
                int hashOffset = 2;

                for (int i = 0; i < selectedChannels.Length; i++)
                {
                    int bitsForChannel;
                    if (hashOffset < hash.Length)
                    {
                        bitsForChannel = (hash[hashOffset] % maxBitsPerChannel) + 1;
                        bitsForChannel = Math.Min(bitsForChannel, maxBitsPerChannel);
                        hashOffset++;
                    }
                    else
                    {
                        bitsForChannel = 1;
                    }

                    int[] bitPositions = SelectBitPositions(hash, ref hashOffset, bitsForChannel);

                    channelDecisions[i] = new ChannelDecision
                    {
                        Channel = selectedChannels[i],
                        BitCount = bitsForChannel,
                        BitPositions = bitPositions
                    };
                    totalBits += bitsForChannel;
                }

                return new EmbeddingDecision
                {
                    Skip = false,
                    TotalBits = totalBits,
                    Channels = channelDecisions
                };
            }

            // ---------------- Configurable Constrained KARLS Path ----------------
            // Strictly clamp bits to [0, 2] to 100% guarantee Grayscale Canny 0xF8 Invariance!
            int[] validBitsR = customConfig.EnableR && customConfig.BitsR != null 
                ? customConfig.BitsR.Where(b => b >= 0 && b <= 2).Distinct().OrderBy(b => b).ToArray() 
                : Array.Empty<int>();
            int[] validBitsG = customConfig.EnableG && customConfig.BitsG != null 
                ? customConfig.BitsG.Where(b => b >= 0 && b <= 2).Distinct().OrderBy(b => b).ToArray() 
                : Array.Empty<int>();
            int[] validBitsB = customConfig.EnableB && customConfig.BitsB != null 
                ? customConfig.BitsB.Where(b => b >= 0 && b <= 2).Distinct().OrderBy(b => b).ToArray() 
                : Array.Empty<int>();

            bool canR = validBitsR.Length > 0;
            bool canG = validBitsG.Length > 0;
            bool canB = validBitsB.Length > 0;

            if (!canR && !canG && !canB)
            {
                return new EmbeddingDecision { Skip = true, TotalBits = 0, Channels = Array.Empty<ChannelDecision>() };
            }

            ChannelId[][] candidateCombos;
            if (canR && canG && canB)
            {
                candidateCombos = ChannelCombinations;
            }
            else
            {
                var combos = new List<ChannelId[]>();
                if (canR) combos.Add(new[] { ChannelId.R });
                if (canG) combos.Add(new[] { ChannelId.G });
                if (canB) combos.Add(new[] { ChannelId.B });
                if (canR && canG) combos.Add(new[] { ChannelId.R, ChannelId.G });
                if (canG && canB) combos.Add(new[] { ChannelId.G, ChannelId.B });
                if (canR && canB) combos.Add(new[] { ChannelId.R, ChannelId.B });
                candidateCombos = combos.ToArray();
            }

            int customComboIndex = hash[1] % candidateCombos.Length;
            ChannelId[] customSelectedChannels = candidateCombos[customComboIndex];

            int complexityMaxBits = complexity switch
            {
                ComplexityLevel.Low => 1,
                ComplexityLevel.Medium => 2,
                ComplexityLevel.High => 3,
                _ => 1
            };

            var customChannelDecisions = new List<ChannelDecision>(customSelectedChannels.Length);
            int customTotalBits = 0;
            int cHashOffset = 2;

            for (int i = 0; i < customSelectedChannels.Length; i++)
            {
                ChannelId ch = customSelectedChannels[i];
                int[] chBits = ch switch
                {
                    ChannelId.R => validBitsR,
                    ChannelId.G => validBitsG,
                    ChannelId.B => validBitsB,
                    _ => Array.Empty<int>()
                };

                if (chBits.Length == 0) continue;

                int maxAllowedForCh = Math.Min(chBits.Length, complexityMaxBits);
                int bitsForChannel;
                if (cHashOffset < hash.Length)
                {
                    bitsForChannel = (hash[cHashOffset] % maxAllowedForCh) + 1;
                    cHashOffset++;
                }
                else
                {
                    bitsForChannel = 1;
                }
                bitsForChannel = Math.Min(bitsForChannel, maxAllowedForCh);

                int[] bitPositions;
                if (bitsForChannel == chBits.Length)
                {
                    bitPositions = chBits;
                }
                else
                {
                    var pool = new List<int>(chBits);
                    bitPositions = new int[bitsForChannel];
                    for (int k = 0; k < bitsForChannel; k++)
                    {
                        byte bVal = cHashOffset < hash.Length ? hash[cHashOffset++] : (byte)k;
                        int idx = bVal % pool.Count;
                        bitPositions[k] = pool[idx];
                        pool.RemoveAt(idx);
                    }
                    Array.Sort(bitPositions);
                }

                customChannelDecisions.Add(new ChannelDecision
                {
                    Channel = ch,
                    BitCount = bitsForChannel,
                    BitPositions = bitPositions
                });
                customTotalBits += bitsForChannel;
            }

            if (customTotalBits == 0)
            {
                return new EmbeddingDecision { Skip = true, TotalBits = 0, Channels = Array.Empty<ChannelDecision>() };
            }

            return new EmbeddingDecision
            {
                Skip = false,
                TotalBits = customTotalBits,
                Channels = customChannelDecisions.ToArray()
            };
        }

        public sealed class NormalizedCustomConfig
        {
            public readonly int[] ValidBitsR;
            public readonly int[] ValidBitsG;
            public readonly int[] ValidBitsB;
            public readonly ChannelId[][] CandidateCombos;
            public readonly bool HasAnyChannel;

            public NormalizedCustomConfig(CustomLsbConfig config)
            {
                ValidBitsR = config.EnableR && config.BitsR != null
                    ? config.BitsR.Where(b => b >= 0 && b <= 2).Distinct().OrderBy(b => b).ToArray()
                    : Array.Empty<int>();
                ValidBitsG = config.EnableG && config.BitsG != null
                    ? config.BitsG.Where(b => b >= 0 && b <= 2).Distinct().OrderBy(b => b).ToArray()
                    : Array.Empty<int>();
                ValidBitsB = config.EnableB && config.BitsB != null
                    ? config.BitsB.Where(b => b >= 0 && b <= 2).Distinct().OrderBy(b => b).ToArray()
                    : Array.Empty<int>();

                bool canR = ValidBitsR.Length > 0;
                bool canG = ValidBitsG.Length > 0;
                bool canB = ValidBitsB.Length > 0;
                HasAnyChannel = canR || canG || canB;

                if (canR && canG && canB)
                {
                    CandidateCombos = ChannelCombinations;
                }
                else if (HasAnyChannel)
                {
                    var combos = new List<ChannelId[]>();
                    if (canR) combos.Add(new[] { ChannelId.R });
                    if (canG) combos.Add(new[] { ChannelId.G });
                    if (canB) combos.Add(new[] { ChannelId.B });
                    if (canR && canG) combos.Add(new[] { ChannelId.R, ChannelId.G });
                    if (canG && canB) combos.Add(new[] { ChannelId.G, ChannelId.B });
                    if (canR && canB) combos.Add(new[] { ChannelId.R, ChannelId.B });
                    CandidateCombos = combos.ToArray();
                }
                else
                {
                    CandidateCombos = Array.Empty<ChannelId[]>();
                }
            }
        }

        /// <summary>
        /// Zero-allocation bit-count calculation matching Decide(...).TotalBits identically.
        /// Used by CapacityCalculator for fast multi-frame video scanning.
        /// </summary>
        public static int DecideTotalBits(byte[] secretKey, int x, int y, ComplexityLevel complexity, NormalizedCustomConfig? normalizedConfig = null)
        {
            if (secretKey == null || secretKey.Length == 0)
                throw new ArgumentException("Secret key cannot be null or empty", nameof(secretKey));

            Span<byte> input = stackalloc byte[8];
            BitConverter.TryWriteBytes(input.Slice(0, 4), x);
            BitConverter.TryWriteBytes(input.Slice(4, 4), y);

            Span<byte> hash = stackalloc byte[32];
            HMACSHA256.HashData(secretKey, input, hash);

            if ((hash[0] % SkipDenominator) == 0)
            {
                return 0;
            }

            int maxBitsPerChannel = complexity switch
            {
                ComplexityLevel.Low => 1,
                ComplexityLevel.Medium => 2,
                ComplexityLevel.High => 3,
                _ => 1
            };

            if (normalizedConfig == null)
            {
                ChannelId[] selectedChannels = ChannelCombinations[hash[1] % ChannelCombinations.Length];
                int totalBits = 0;
                int hashOffset = 2;

                for (int i = 0; i < selectedChannels.Length; i++)
                {
                    int bitsForChannel;
                    if (hashOffset < hash.Length)
                    {
                        bitsForChannel = (hash[hashOffset] % maxBitsPerChannel) + 1;
                        if (bitsForChannel > maxBitsPerChannel) bitsForChannel = maxBitsPerChannel;
                        hashOffset++;
                    }
                    else
                    {
                        bitsForChannel = 1;
                    }

                    if (bitsForChannel != 3)
                    {
                        hashOffset += bitsForChannel;
                    }
                    totalBits += bitsForChannel;
                }

                return totalBits;
            }

            if (!normalizedConfig.HasAnyChannel)
            {
                return 0;
            }

            ChannelId[] customSelectedChannels = normalizedConfig.CandidateCombos[hash[1] % normalizedConfig.CandidateCombos.Length];
            int customTotalBits = 0;
            int cHashOffset = 2;

            for (int i = 0; i < customSelectedChannels.Length; i++)
            {
                int[] chBits = customSelectedChannels[i] switch
                {
                    ChannelId.R => normalizedConfig.ValidBitsR,
                    ChannelId.G => normalizedConfig.ValidBitsG,
                    ChannelId.B => normalizedConfig.ValidBitsB,
                    _ => Array.Empty<int>()
                };

                if (chBits.Length == 0) continue;

                int maxAllowedForCh = Math.Min(chBits.Length, maxBitsPerChannel);
                int bitsForChannel;
                if (cHashOffset < hash.Length)
                {
                    bitsForChannel = (hash[cHashOffset] % maxAllowedForCh) + 1;
                    cHashOffset++;
                }
                else
                {
                    bitsForChannel = 1;
                }
                if (bitsForChannel > maxAllowedForCh) bitsForChannel = maxAllowedForCh;

                if (bitsForChannel != chBits.Length)
                {
                    cHashOffset += bitsForChannel;
                }

                customTotalBits += bitsForChannel;
            }

            return customTotalBits;
        }

        /// <summary>
        /// Computes HMACSHA256 once for pixel (x, y) and packs the resulting bit counts for
        /// ComplexityLevel.Low (bits 0..3), Medium (bits 4..7), and High (bits 8..11) into a single ushort.
        /// Produces values mathematically identical to DecideTotalBits across all 3 complexity tiers.
        /// </summary>
        public static ushort DecideTotalBitsPacked(byte[] secretKey, int x, int y, NormalizedCustomConfig? normalizedConfig = null)
        {
            if (secretKey == null || secretKey.Length == 0)
                throw new ArgumentException("Secret key cannot be null or empty", nameof(secretKey));

            Span<byte> input = stackalloc byte[8];
            BitConverter.TryWriteBytes(input.Slice(0, 4), x);
            BitConverter.TryWriteBytes(input.Slice(4, 4), y);

            Span<byte> hash = stackalloc byte[32];
            HMACSHA256.HashData(secretKey, input, hash);

            if ((hash[0] % SkipDenominator) == 0)
            {
                return 0;
            }

            if (normalizedConfig == null)
            {
                ChannelId[] selectedChannels = ChannelCombinations[hash[1] % ChannelCombinations.Length];
                int packed = 0;
                for (int c = 0; c < 3; c++)
                {
                    int maxBitsPerChannel = c + 1;
                    int totalBits = 0;
                    int hashOffset = 2;
                    for (int i = 0; i < selectedChannels.Length; i++)
                    {
                        int bitsForChannel;
                        if (hashOffset < hash.Length)
                        {
                            bitsForChannel = (hash[hashOffset] % maxBitsPerChannel) + 1;
                            if (bitsForChannel > maxBitsPerChannel) bitsForChannel = maxBitsPerChannel;
                            hashOffset++;
                        }
                        else
                        {
                            bitsForChannel = 1;
                        }

                        if (bitsForChannel != 3)
                        {
                            hashOffset += bitsForChannel;
                        }
                        totalBits += bitsForChannel;
                    }
                    packed |= (totalBits & 0xF) << (c * 4);
                }
                return (ushort)packed;
            }

            if (!normalizedConfig.HasAnyChannel)
            {
                return 0;
            }

            ChannelId[] customSelectedChannels = normalizedConfig.CandidateCombos[hash[1] % normalizedConfig.CandidateCombos.Length];
            int customPacked = 0;
            for (int c = 0; c < 3; c++)
            {
                int maxBitsPerChannel = c + 1;
                int customTotalBits = 0;
                int cHashOffset = 2;

                for (int i = 0; i < customSelectedChannels.Length; i++)
                {
                    int[] chBits = customSelectedChannels[i] switch
                    {
                        ChannelId.R => normalizedConfig.ValidBitsR,
                        ChannelId.G => normalizedConfig.ValidBitsG,
                        ChannelId.B => normalizedConfig.ValidBitsB,
                        _ => Array.Empty<int>()
                    };

                    if (chBits.Length == 0) continue;

                    int maxAllowedForCh = Math.Min(chBits.Length, maxBitsPerChannel);
                    int bitsForChannel;
                    if (cHashOffset < hash.Length)
                    {
                        bitsForChannel = (hash[cHashOffset] % maxAllowedForCh) + 1;
                        cHashOffset++;
                    }
                    else
                    {
                        bitsForChannel = 1;
                    }
                    if (bitsForChannel > maxAllowedForCh) bitsForChannel = maxAllowedForCh;

                    if (bitsForChannel != chBits.Length)
                    {
                        cHashOffset += bitsForChannel;
                    }

                    customTotalBits += bitsForChannel;
                }
                customPacked |= (customTotalBits & 0xF) << (c * 4);
            }

            return (ushort)customPacked;
        }

        /// <summary>
        /// Selects bit positions deterministically based on HMAC hash bytes.
        /// </summary>
        private static int[] SelectBitPositions(ReadOnlySpan<byte> hash, ref int hashOffset, int count)
        {
            if (count <= 0) return Array.Empty<int>();
            if (count == 3) return CachedBitPositions3;

            int maxPos = MaxBitPosition + 1; // 0, 1, 2 → maxPos=3

            Span<int> positions = stackalloc int[count];
            Span<bool> used = stackalloc bool[maxPos];

            for (int i = 0; i < count; i++)
            {
                byte hashByte = hashOffset < hash.Length ? hash[hashOffset] : (byte)i;
                hashOffset++;

                int start = hashByte % maxPos;
                int pos = start;
                int attempts = 0;
                while (used[pos] && attempts < maxPos)
                {
                    pos = (pos + 1) % maxPos;
                    attempts++;
                }

                if (used[pos])
                {
                    pos = i % maxPos;
                }

                used[pos] = true;
                positions[i] = pos;
            }

            // Sort positions to ensure deterministic ordering
            if (count == 1)
            {
                return CachedBitPositions1[positions[0]];
            }
            else if (count == 2)
            {
                int p0 = Math.Min(positions[0], positions[1]);
                int p1 = Math.Max(positions[0], positions[1]);
                if (p0 == 0 && p1 == 1) return CachedBitPositions2[0];
                if (p0 == 0 && p1 == 2) return CachedBitPositions2[1];
                return CachedBitPositions2[2];
            }

            int[] result = positions.ToArray();
            Array.Sort(result);
            return result;
        }
    }
}
