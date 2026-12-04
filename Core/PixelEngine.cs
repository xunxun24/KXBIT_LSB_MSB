using System;

namespace FypKarls.Core
{
    /// <summary>
    /// Pixel Engine — provides pixel-level and bit-level access to 32-bit RGBA images.
    /// 
    /// Core design principles:
    ///   1. Internal byte[] buffer formatted in RGBA order.
    ///   2. Provides GetPixel/SetPixel for pixel-level access.
    ///   3. Provides channel-level and bit-level access via Pixel32 structure.
    ///   4. Decoupled from heavy image libraries (OpenCvSharp used strictly during load/save).
    /// 
    /// Buffer layout:
    ///   buffer[y * width * 4 + x * 4 + 0] = R
    ///   buffer[y * width * 4 + x * 4 + 1] = G
    ///   buffer[y * width * 4 + x * 4 + 2] = B
    ///   buffer[y * width * 4 + x * 4 + 3] = A
    /// </summary>
    public class PixelEngine
    {
        private readonly byte[] _buffer;
        private readonly int _width;
        private readonly int _height;
        private const int BytesPerPixel = 4; // RGBA

        /// <summary>Image width in pixels.</summary>
        public int Width => _width;

        /// <summary>Image height in pixels.</summary>
        public int Height => _height;

        /// <summary>Total pixel count.</summary>
        public int TotalPixels => _width * _height;

        /// <summary>
        /// Initializes a new PixelEngine instance with specified dimensions and optional initial buffer.
        /// </summary>
        /// <param name="width">Image width.</param>
        /// <param name="height">Image height.</param>
        /// <param name="rgbaBuffer">Optional initial RGBA buffer. If null, initializes as black opaque image.</param>
        private PixelEngine(int width, int height, byte[] ownedBuffer, bool takeOwnership)
        {
            _width = width;
            _height = height;
            _buffer = ownedBuffer;
        }

        internal static PixelEngine CreateFromOwnedBuffer(int width, int height, byte[] ownedRgbaBuffer)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Width must be greater than 0");
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), "Height must be greater than 0");
            if (ownedRgbaBuffer == null || ownedRgbaBuffer.Length != width * height * BytesPerPixel)
                throw new ArgumentException("Invalid owned RGBA buffer size.", nameof(ownedRgbaBuffer));
            return new PixelEngine(width, height, ownedRgbaBuffer, takeOwnership: true);
        }

        public PixelEngine(int width, int height, byte[]? rgbaBuffer = null)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Width must be greater than 0");
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), "Height must be greater than 0");

            _width = width;
            _height = height;
            int expectedLength = width * height * BytesPerPixel;

            if (rgbaBuffer != null)
            {
                if (rgbaBuffer.Length != expectedLength)
                    throw new ArgumentException(
                        $"Buffer size mismatch. Expected {expectedLength} bytes, actual: {rgbaBuffer.Length} bytes.",
                        nameof(rgbaBuffer));
                _buffer = (byte[])rgbaBuffer.Clone();
            }
            else
            {
                _buffer = new byte[expectedLength];
                // Initialize as black opaque (R=0, G=0, B=0, A=255)
                for (int i = 0; i < expectedLength; i += BytesPerPixel)
                {
                    _buffer[i + 3] = 255; // A = 255
                }
            }
        }

        /// <summary>
        /// Validates whether coordinates fall within the image boundary.
        /// </summary>
        private void ValidateCoordinates(int x, int y)
        {
            if (x < 0 || x >= _width)
                throw new ArgumentOutOfRangeException(nameof(x),
                    $"X coordinate {x} out of range [0, {_width - 1}]");
            if (y < 0 || y >= _height)
                throw new ArgumentOutOfRangeException(nameof(y),
                    $"Y coordinate {y} out of range [0, {_height - 1}]");
        }

        /// <summary>
        /// Calculates the buffer offset for pixel (x, y).
        /// </summary>
        private int GetOffset(int x, int y)
        {
            return (y * _width + x) * BytesPerPixel;
        }

        /// <summary>
        /// Retrieves the pixel at the specified coordinate.
        /// </summary>
        /// <param name="x">X coordinate (0 to Width-1).</param>
        /// <param name="y">Y coordinate (0 to Height-1).</param>
        /// <returns>The 32-bit RGBA pixel at the location.</returns>
        public Pixel32 GetPixel(int x, int y)
        {
            ValidateCoordinates(x, y);
            int offset = GetOffset(x, y);

            return new Pixel32(
                _buffer[offset],     // R
                _buffer[offset + 1], // G
                _buffer[offset + 2], // B
                _buffer[offset + 3]  // A
            );
        }

        /// <summary>
        /// Sets the pixel at the specified coordinate.
        /// </summary>
        /// <param name="x">X coordinate (0 to Width-1).</param>
        /// <param name="y">Y coordinate (0 to Height-1).</param>
        /// <param name="pixel">The 32-bit RGBA pixel to set.</param>
        public void SetPixel(int x, int y, Pixel32 pixel)
        {
            ValidateCoordinates(x, y);
            int offset = GetOffset(x, y);

            _buffer[offset] = pixel.R;
            _buffer[offset + 1] = pixel.G;
            _buffer[offset + 2] = pixel.B;
            _buffer[offset + 3] = pixel.A;
        }

        /// <summary>
        /// Retrieves the value of a specific channel for pixel (x, y).
        /// </summary>
        public byte GetChannelValue(int x, int y, ChannelId channel)
        {
            ValidateCoordinates(x, y);
            int offset = GetOffset(x, y) + (int)channel;
            return _buffer[offset];
        }

        /// <summary>
        /// Sets the value of a specific channel for pixel (x, y).
        /// </summary>
        public void SetChannelValue(int x, int y, ChannelId channel, byte value)
        {
            ValidateCoordinates(x, y);
            int offset = GetOffset(x, y) + (int)channel;
            _buffer[offset] = value;
        }

        /// <summary>
        /// Retrieves a specific bit from a channel of pixel (x, y).
        /// </summary>
        /// <param name="x">X coordinate.</param>
        /// <param name="y">Y coordinate.</param>
        /// <param name="channel">Target color channel.</param>
        /// <param name="bitPosition">Bit index (0=LSB, 7=MSB).</param>
        /// <returns>Bit value: 0 or 1.</returns>
        public int GetBit(int x, int y, ChannelId channel, int bitPosition)
        {
            byte channelValue = GetChannelValue(x, y, channel);
            return BitOps.GetBit(channelValue, bitPosition);
        }

        /// <summary>
        /// Sets a specific bit in a channel of pixel (x, y).
        /// </summary>
        /// <param name="x">X coordinate.</param>
        /// <param name="y">Y coordinate.</param>
        /// <param name="channel">Target color channel.</param>
        /// <param name="bitPosition">Bit index (0=LSB, 7=MSB).</param>
        /// <param name="bitValue">Bit value to write: 0 or 1.</param>
        public void SetBit(int x, int y, ChannelId channel, int bitPosition, int bitValue)
        {
            byte channelValue = GetChannelValue(x, y, channel);
            byte newValue = BitOps.SetBit(channelValue, bitPosition, bitValue);
            SetChannelValue(x, y, channel, newValue);
        }

        /// <summary>
        /// Returns a clone of the raw RGBA buffer.
        /// </summary>
        public byte[] GetRawBuffer()
        {
            return (byte[])_buffer.Clone();
        }

        /// <summary>
        /// Returns direct reference to the raw RGBA buffer (for high performance).
        /// </summary>
        internal byte[] GetRawBufferDirect()
        {
            return _buffer;
        }

        /// <summary>
        /// Creates a deep copy of this PixelEngine instance.
        /// </summary>
        public PixelEngine Clone()
        {
            return new PixelEngine(_width, _height, _buffer);
        }

        /// <summary>
        /// Compares whether two PixelEngine instances have identical buffer content.
        /// </summary>
        public bool ContentEquals(PixelEngine other)
        {
            if (other == null) return false;
            if (_width != other._width || _height != other._height) return false;
            return _buffer.AsSpan().SequenceEqual(other._buffer.AsSpan());
        }
    }
}
