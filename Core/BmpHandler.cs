using System;
using System.IO;
using OpenCvSharp;

namespace FypKarls.Core
{
    /// <summary>
    /// BMP/PNG file I/O handler.
    /// 
    /// Bridges OpenCvSharp Mat (BGRA channel order) and PixelEngine (RGBA channel order).
    /// This is the primary component interfacing with file and memory image operations.
    /// 
    /// Channel order conversions:
    ///   Load: File → OpenCV Mat (BGRA) → Convert → PixelEngine (RGBA)
    ///   Save: PixelEngine (RGBA) → Convert → OpenCV Mat (BGRA) → File
    /// </summary>
    public static class BmpHandler
    {
        /// <summary>
        /// Loads an image from file and initializes a PixelEngine.
        /// Supports standard image formats supported by OpenCvSharp (BMP, PNG, JPG, etc.).
        /// Image buffer is converted to standardized RGBA order.
        /// </summary>
        /// <param name="filePath">Image file path.</param>
        /// <returns>PixelEngine populated with image data.</returns>
        /// <exception cref="FileNotFoundException">Thrown when file does not exist.</exception>
        /// <exception cref="InvalidOperationException">Thrown when image cannot be read.</exception>
        public static PixelEngine LoadFromFile(string filePath)
        {
            if (!File.Exists(filePath))
                throw new FileNotFoundException($"Image file not found: {filePath}", filePath);

            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            bool isJpeg = ext == ".jpg" || ext == ".jpeg";
            var mode = isJpeg ? ImreadModes.Color : ImreadModes.Unchanged;

            using Mat mat = Cv2.ImRead(filePath, mode);
            if (mat.Empty())
                throw new InvalidOperationException($"Unable to load image: {filePath}");

            return MatToPixelEngine(mat);
        }

        /// <summary>
        /// Decodes an image from a byte array and initializes a PixelEngine.
        /// </summary>
        public static PixelEngine LoadFromBytes(byte[] imageBytes)
        {
            if (imageBytes == null || imageBytes.Length == 0)
                throw new ArgumentException("Image bytes cannot be null or empty", nameof(imageBytes));

            // Standardize JPEG decoding: force ImreadModes.Color for JPEGs to ensure clean 3-channel BGR.
            // This prevents mobile photo CMYK/YCCK color cast, green channel corruption, and subsampling anomalies.
            bool isJpeg = imageBytes.Length > 2 && imageBytes[0] == 0xFF && imageBytes[1] == 0xD8;
            var mode = isJpeg ? ImreadModes.Color : ImreadModes.Unchanged;

            using Mat mat = Cv2.ImDecode(imageBytes, mode);
            if (mat.Empty())
                throw new InvalidOperationException("Failed to decode image from provided bytes.");

            return MatToPixelEngine(mat);
        }

        /// <summary>
        /// Exports the PixelEngine into a lossless PNG byte array.
        /// </summary>
        public static byte[] ToPngBytes(PixelEngine engine)
        {
            if (engine == null) throw new ArgumentNullException(nameof(engine));
            using Mat mat = PixelEngineToMat(engine);
            Cv2.ImEncode(".png", mat, out byte[] buf, new ImageEncodingParam(ImwriteFlags.PngCompression, 3));
            return buf;
        }

        /// <summary>
        /// Exports the PixelEngine into a standard BMP byte array.
        /// </summary>
        public static byte[] ToBmpBytes(PixelEngine engine)
        {
            if (engine == null) throw new ArgumentNullException(nameof(engine));
            using Mat mat = PixelEngineToMat(engine);
            Cv2.ImEncode(".bmp", mat, out byte[] buf);
            return buf;
        }

        /// <summary>
        /// Saves the PixelEngine content to a file.
        /// Automatically selects encoding based on the file extension.
        /// </summary>
        /// <param name="engine">PixelEngine instance.</param>
        /// <param name="filePath">Target output file path.</param>
        public static void SaveToFile(PixelEngine engine, string filePath)
        {
            if (engine == null) throw new ArgumentNullException(nameof(engine));
            if (string.IsNullOrEmpty(filePath)) throw new ArgumentException("File path cannot be empty", nameof(filePath));

            // Ensure destination directory exists
            string? dir = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            using Mat mat = PixelEngineToMat(engine);
            
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            if (ext == ".bmp")
            {
                // BMP format: uncompressed, pixel-perfect
                Cv2.ImWrite(filePath, mat);
            }
            else if (ext == ".png")
            {
                // PNG format: lossless compression, preserves alpha
                Cv2.ImWrite(filePath, mat, new ImageEncodingParam(ImwriteFlags.PngCompression, 3));
            }
            else
            {
                // Fallback: direct write
                Cv2.ImWrite(filePath, mat);
            }
        }

        /// <summary>
        /// Converts an OpenCvSharp Mat object into a PixelEngine instance.
        /// Handles varying input channel configurations (grayscale, BGR, BGRA).
        /// </summary>
        /// <param name="mat">OpenCvSharp Mat object.</param>
        /// <returns>PixelEngine instance.</returns>
        public static PixelEngine MatToPixelEngine(Mat mat)
        {
            if (mat == null || mat.Empty())
                throw new ArgumentException("Mat object is null or empty");

            Mat processed = mat;
            bool disposeProcessed = false;

            // Normalize bit depth: convert 16-bit or float images into standard 8-bit unsigned
            // to prevent memory stride misalignments and byte-offset color shifts.
            if (mat.Depth() != MatType.CV_8U)
            {
                processed = new Mat();
                double scale = mat.Depth() == MatType.CV_16U ? (255.0 / 65535.0) : 1.0;
                mat.ConvertTo(processed, MatType.MakeType(MatType.CV_8U, mat.Channels()), scale);
                disposeProcessed = true;
            }

            Mat bgra;
            bool needsDispose = false;

            // Standardize into 4-channel BGRA
            switch (processed.Channels())
            {
                case 1: // Grayscale
                    bgra = new Mat();
                    Cv2.CvtColor(processed, bgra, ColorConversionCodes.GRAY2BGRA);
                    needsDispose = true;
                    break;
                case 3: // BGR
                    bgra = new Mat();
                    Cv2.CvtColor(processed, bgra, ColorConversionCodes.BGR2BGRA);
                    needsDispose = true;
                    break;
                case 4: // BGRA — already target channel count
                    bgra = processed;
                    break;
                default:
                    throw new NotSupportedException($"Unsupported channel count: {processed.Channels()}");
            }

            try
            {
                int width = bgra.Width;
                int height = bgra.Height;
                int totalBytes = width * height * 4;
                byte[] rgbaBuffer = new byte[totalBytes];

                // Pixel extraction and BGRA → RGBA swap
                unsafe
                {
                    byte* srcPtr = (byte*)bgra.DataPointer;
                    long srcStep = bgra.Step();

                    for (int y = 0; y < height; y++)
                    {
                        byte* srcRow = srcPtr + y * srcStep;
                        int dstRowOffset = y * width * 4;

                        for (int x = 0; x < width; x++)
                        {
                            int srcIdx = x * 4;
                            int dstIdx = dstRowOffset + x * 4;

                            // BGRA → RGBA: swap B and R
                            rgbaBuffer[dstIdx + 0] = srcRow[srcIdx + 2]; // R ← B location
                            rgbaBuffer[dstIdx + 1] = srcRow[srcIdx + 1]; // G ← G location
                            rgbaBuffer[dstIdx + 2] = srcRow[srcIdx + 0]; // B ← R location
                            rgbaBuffer[dstIdx + 3] = srcRow[srcIdx + 3]; // A ← A location
                        }
                    }
                }

                return PixelEngine.CreateFromOwnedBuffer(width, height, rgbaBuffer);
            }
            finally
            {
                if (needsDispose)
                    bgra.Dispose();
                if (disposeProcessed)
                    processed.Dispose();
            }
        }

        /// <summary>
        /// Converts a PixelEngine instance to an OpenCvSharp Mat (BGRA format).
        /// </summary>
        /// <param name="engine">PixelEngine instance.</param>
        /// <returns>OpenCvSharp Mat object (BGRA). Caller is responsible for disposal.</returns>
        public static Mat PixelEngineToMat(PixelEngine engine)
        {
            if (engine == null) throw new ArgumentNullException(nameof(engine));

            int width = engine.Width;
            int height = engine.Height;
            byte[] rgbaBuffer = engine.GetRawBufferDirect();

            Mat mat = new Mat(height, width, MatType.CV_8UC4);

            unsafe
            {
                byte* dstPtr = (byte*)mat.DataPointer;
                long dstStep = mat.Step();

                for (int y = 0; y < height; y++)
                {
                    byte* dstRow = dstPtr + y * dstStep;
                    int srcRowOffset = y * width * 4;

                    for (int x = 0; x < width; x++)
                    {
                        int srcIdx = srcRowOffset + x * 4;
                        int dstIdx = x * 4;

                        // RGBA → BGRA: swap R and B
                        dstRow[dstIdx + 0] = rgbaBuffer[srcIdx + 2]; // B ← R location
                        dstRow[dstIdx + 1] = rgbaBuffer[srcIdx + 1]; // G ← G location
                        dstRow[dstIdx + 2] = rgbaBuffer[srcIdx + 0]; // R ← B location
                        dstRow[dstIdx + 3] = rgbaBuffer[srcIdx + 3]; // A ← A location
                    }
                }
            }

            return mat;
        }
    }
}
