using System;
using System.IO;
using OpenCvSharp;
using FypKarls.Core;
using FypKarls.Roi;
using FypKarls.Workflows;

namespace FypKarls.Video
{
    /// <summary>Keyframed lossless video steganography encoder embedding once every 30 frames.</summary>
    public class VideoProcessor
    {
        /// <summary>Embeds a secret payload on every 30th frame and writes a lossless AVI video.</summary>
        public void ProcessVideo(
            string inputVideoPath,
            string outputVideoPath,
            string password,
            string payloadString,
            RoiMask baseMask)
        {
            if (!File.Exists(inputVideoPath))
                throw new FileNotFoundException("Input video not found", inputVideoPath);
                
            using var capture = new VideoCapture(inputVideoPath);
            if (!capture.IsOpened())
                throw new InvalidOperationException("Failed to open input video");

            int width = (int)capture.Get(VideoCaptureProperties.FrameWidth);
            int height = (int)capture.Get(VideoCaptureProperties.FrameHeight);
            double fps = capture.Get(VideoCaptureProperties.Fps);
            if (fps <= 0) fps = 30.0;

            // Try strictly lossless codecs first (FFV1 / HuffYUV) before generic fallbacks
            int[] fourccs = new int[]
            {
                VideoWriter.FourCC('F', 'F', 'V', '1'),
                VideoWriter.FourCC('H', 'F', 'Y', 'U'),
                0,
                VideoWriter.FourCC('M', 'J', 'P', 'G')
            };

            VideoWriter? writer = null;
            foreach (var fcc in fourccs)
            {
                try
                {
                    var w = new VideoWriter(outputVideoPath, fcc, fps, new Size(width, height), true);
                    if (w.IsOpened())
                    {
                        writer = w;
                        break;
                    }
                    w.Dispose();
                }
                catch { }
            }

            if (writer == null || !writer.IsOpened())
                throw new InvalidOperationException("Failed to open output video writer");

            using (writer)
            {
                using Mat frame = new Mat();
                int frameIndex = 0;
                int embeddedCount = 0;

                while (capture.Read(frame) && !frame.Empty())
                {
                    // Embed once every 30 frames (Frame 0, 30, 60, 90...)
                    if (frameIndex % 30 == 0)
                    {
                        PixelEngine pe = BmpHandler.MatToPixelEngine(frame);
                        
                        var result = EmbedWorkflow.Execute(pe, baseMask, password, payloadString);
                        if (!result.Success)
                        {
                            throw new InvalidOperationException($"Embedding failed on video frame {frameIndex}: {result.ErrorMessage}");
                        }
                        embeddedCount++;
                        
                        using Mat modifiedFrame = BmpHandler.PixelEngineToMat(pe);
                        using Mat bgrFrame = new Mat();
                        Cv2.CvtColor(modifiedFrame, bgrFrame, ColorConversionCodes.BGRA2BGR);
                        writer.Write(bgrFrame);
                    }
                    else
                    {
                        writer.Write(frame);
                    }
                    frameIndex++;
                }
            }
        }
    }
}
