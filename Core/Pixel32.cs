using System;

namespace FypKarls.Core
{
    /// <summary>
    /// 32-bit RGBA pixel representation.
    /// 
    /// Each pixel consists of four 8-bit channels:
    ///   R = 8 bits (Red)
    ///   G = 8 bits (Green)
    ///   B = 8 bits (Blue)
    ///   A = 8 bits (Alpha / Transparency)
    ///   Total = 32 bits
    /// 
    /// Example:
    ///   R = 00100011
    ///   G = 01011010
    ///   B = 10111100
    ///   A = 11111111
    /// 
    ///   Full Pixel: 00100011 01011010 10111100 11111111
    ///                   R        G        B        A
    /// </summary>
    public struct Pixel32 : IEquatable<Pixel32>
    {
        /// <summary>Red channel (0-255)</summary>
        public byte R;

        /// <summary>Green channel (0-255)</summary>
        public byte G;

        /// <summary>Blue channel (0-255)</summary>
        public byte B;

        /// <summary>Alpha / Opacity channel (0-255), 255=Fully Opaque</summary>
        public byte A;

        /// <summary>
        /// Creates a new 32-bit RGBA pixel.
        /// </summary>
        public Pixel32(byte r, byte g, byte b, byte a)
        {
            R = r;
            G = g;
            B = b;
            A = a;
        }

        /// <summary>
        /// Creates a fully opaque RGB pixel (A=255).
        /// </summary>
        public Pixel32(byte r, byte g, byte b) : this(r, g, b, 255) { }

        /// <summary>
        /// Gets the value of a specific color channel.
        /// </summary>
        public byte GetChannel(ChannelId channel)
        {
            return channel switch
            {
                ChannelId.R => R,
                ChannelId.G => G,
                ChannelId.B => B,
                ChannelId.A => A,
                _ => throw new ArgumentOutOfRangeException(nameof(channel))
            };
        }

        /// <summary>
        /// Sets the value of a specific color channel.
        /// </summary>
        public void SetChannel(ChannelId channel, byte value)
        {
            switch (channel)
            {
                case ChannelId.R: R = value; break;
                case ChannelId.G: G = value; break;
                case ChannelId.B: B = value; break;
                case ChannelId.A: A = value; break;
                default: throw new ArgumentOutOfRangeException(nameof(channel));
            }
        }

        public bool Equals(Pixel32 other) =>
            R == other.R && G == other.G && B == other.B && A == other.A;

        public override bool Equals(object? obj) =>
            obj is Pixel32 other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(R, G, B, A);

        public static bool operator ==(Pixel32 left, Pixel32 right) => left.Equals(right);
        public static bool operator !=(Pixel32 left, Pixel32 right) => !left.Equals(right);

        public override string ToString() =>
            $"Pixel32(R={R}, G={G}, B={B}, A={A})";

        /// <summary>
        /// Returns the binary bit string representation of the pixel.
        /// Example: "00100011 01011010 10111100 11111111"
        /// </summary>
        public string ToBinaryString() =>
            $"{Convert.ToString(R, 2).PadLeft(8, '0')} " +
            $"{Convert.ToString(G, 2).PadLeft(8, '0')} " +
            $"{Convert.ToString(B, 2).PadLeft(8, '0')} " +
            $"{Convert.ToString(A, 2).PadLeft(8, '0')}";
    }

    /// <summary>
    /// Pixel color channel identifier.
    /// </summary>
    public enum ChannelId
    {
        /// <summary>Red channel</summary>
        R = 0,
        /// <summary>Green channel</summary>
        G = 1,
        /// <summary>Blue channel</summary>
        B = 2,
        /// <summary>Alpha channel (protected by default, not used for embedding)</summary>
        A = 3
    }
}
