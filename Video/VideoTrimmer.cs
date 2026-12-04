using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using OpenCvSharp;

namespace FypKarls.Video
{
    /// <summary>Result metadata and file path returned after trimming a carrier video clip.</summary>
    public record VideoTrimResult(
        bool Success,
        string OutputPath,
        int Width,
        int Height,
        double Fps,
        int TotalFrames,
        double DurationSec,
        bool UsedFfmpeg,
        string? ErrorMessage = null);

    /// <summary>Cuts a carrier video to [startSec, endSec] using FFmpeg H.264/AAC with OpenCV lossless AVI fallback.</summary>
    public static class VideoTrimmer
    {
        /// <summary>Trims a time window from sourceVideoPath and probes the resulting stream geometry.</summary>
        public static VideoTrimResult TrimVideoSegment(
            string sourceVideoPath,
            string outputMp4Path,
            double requestedStartSec,
            double requestedEndSec,
            string? ffmpegPathOverride = null)
        {
            if (string.IsNullOrWhiteSpace(sourceVideoPath) || !File.Exists(sourceVideoPath))
            {
                return new VideoTrimResult(false, outputMp4Path, 0, 0, 0, 0, 0, false, "Source video file does not exist.");
            }

            int srcWidth;
            int srcHeight;
            double srcFps;
            int srcFrames;
            double srcDuration;

            using (var probeCap = new VideoCapture(sourceVideoPath))
            {
                if (!probeCap.IsOpened())
                {
                    return new VideoTrimResult(false, outputMp4Path, 0, 0, 0, 0, 0, false, "Could not open source video stream.");
                }
                srcWidth = (int)probeCap.Get(VideoCaptureProperties.FrameWidth);
                srcHeight = (int)probeCap.Get(VideoCaptureProperties.FrameHeight);
                srcFps = probeCap.Get(VideoCaptureProperties.Fps);
                if (srcFps <= 0) srcFps = 30.0;
                srcFrames = (int)probeCap.Get(VideoCaptureProperties.FrameCount);
                srcDuration = srcFrames > 0 ? srcFrames / srcFps : 0.0;
            }

            double startSec = Math.Max(0.0, requestedStartSec);
            double endSec = requestedEndSec > 0 ? requestedEndSec : srcDuration;
            if (srcDuration > 0)
            {
                startSec = Math.Min(startSec, Math.Max(0.0, srcDuration - 0.1));
                endSec = Math.Min(srcDuration, Math.Max(startSec + 0.1, endSec));
            }
            else if (endSec <= startSec)
            {
                endSec = startSec + 1.0;
            }

            double trimDuration = Math.Max(0.1, endSec - startSec);
            string startStr = startSec.ToString("0.###", CultureInfo.InvariantCulture);
            string durStr = trimDuration.ToString("0.###", CultureInfo.InvariantCulture);

            string ffmpeg = string.IsNullOrWhiteSpace(ffmpegPathOverride)
                ? VideoAudioPreserver.ResolveFfmpegPath()
                : ffmpegPathOverride;

            string? ffmpegErr = null;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = ffmpeg,
                    Arguments = $"-y -ss {startStr} -i \"{sourceVideoPath}\" -t {durStr} -map 0:v:0 -map 0:a? -c:v libx264 -pix_fmt yuv420p -crf 14 -preset ultrafast -c:a aac -b:a 128k -movflags +faststart \"{outputMp4Path}\"",
                    RedirectStandardOutput = false,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };

                using var proc = Process.Start(psi);
                if (proc != null)
                {
                    string stderr = proc.StandardError.ReadToEnd();
                    bool exited = proc.WaitForExit(60000);
                    if (!exited)
                    {
                        try { proc.Kill(); } catch { }
                        ffmpegErr = "FFmpeg trim timed out.";
                    }
                    else if (proc.ExitCode == 0 && File.Exists(outputMp4Path) && new FileInfo(outputMp4Path).Length > 0)
                    {
                        return InspectResultVideo(outputMp4Path, true, srcWidth, srcHeight, srcFps);
                    }
                    else
                    {
                        ffmpegErr = $"FFmpeg exited with code {proc.ExitCode}: {stderr}";
                    }
                }
            }
            catch (Exception ex)
            {
                ffmpegErr = ex.Message;
            }

            // Fallback: frame-accurate OpenCV trim to lossless AVI if FFmpeg is unavailable
            string fallbackAviPath = Path.ChangeExtension(outputMp4Path, ".avi");
            try
            {
                using var cap = new VideoCapture(sourceVideoPath);
                if (!cap.IsOpened())
                {
                    return new VideoTrimResult(false, outputMp4Path, 0, 0, 0, 0, 0, false, ffmpegErr ?? "Could not open video for fallback trim.");
                }

                int startFrame = Math.Max(0, (int)Math.Round(startSec * srcFps));
                int endFrame = srcFrames > 0
                    ? Math.Min(srcFrames - 1, Math.Max(startFrame, (int)Math.Round(endSec * srcFps) - 1))
                    : startFrame + Math.Max(1, (int)Math.Round(trimDuration * srcFps)) - 1;

                if (startFrame > 0)
                {
                    cap.Set(VideoCaptureProperties.PosFrames, startFrame);
                }

                var engine = new VideoForensicEngine();
                using var writer = engine.CreateLosslessVideoWriter(fallbackAviPath, srcFps, srcWidth, srcHeight);
                using var frame = new Mat();
                int current = startFrame;
                int written = 0;
                while (current <= endFrame && cap.Read(frame) && !frame.Empty())
                {
                    writer.Write(frame);
                    written++;
                    current++;
                }
                writer.Release();

                if (written > 0 && File.Exists(fallbackAviPath) && new FileInfo(fallbackAviPath).Length > 0)
                {
                    return InspectResultVideo(fallbackAviPath, false, srcWidth, srcHeight, srcFps);
                }

                return new VideoTrimResult(false, fallbackAviPath, 0, 0, 0, 0, 0, false, ffmpegErr ?? "No frames written during fallback trim.");
            }
            catch (Exception ex)
            {
                return new VideoTrimResult(false, outputMp4Path, 0, 0, 0, 0, 0, false, $"{ffmpegErr} | Fallback error: {ex.Message}");
            }
        }

        /// <summary>Probes output video stream dimensions, FPS, frame count, and duration via OpenCV.</summary>
        private static VideoTrimResult InspectResultVideo(string path, bool usedFfmpeg, int fallbackW, int fallbackH, double fallbackFps)
        {
            using var outCap = new VideoCapture(path);
            if (!outCap.IsOpened())
            {
                return new VideoTrimResult(false, path, 0, 0, 0, 0, 0, usedFfmpeg, "Trimmed video could not be decoded.");
            }

            int w = (int)outCap.Get(VideoCaptureProperties.FrameWidth);
            int h = (int)outCap.Get(VideoCaptureProperties.FrameHeight);
            double fps = outCap.Get(VideoCaptureProperties.Fps);
            int frames = (int)outCap.Get(VideoCaptureProperties.FrameCount);

            if (w <= 0) w = fallbackW;
            if (h <= 0) h = fallbackH;
            if (fps <= 0) fps = fallbackFps > 0 ? fallbackFps : 30.0;
            double dur = frames > 0 ? frames / fps : 0.0;

            return new VideoTrimResult(true, path, w, h, Math.Round(fps, 2), frames, Math.Round(dur, 2), usedFfmpeg);
        }
    }
}
