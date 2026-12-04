using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;

namespace FypKarls.Video
{
    /// <summary>Outcome of lossless audio stream muxing alongside an FFV1 stego video track.</summary>
    public record AudioPreserveResult(
        bool AudioPreserved,
        bool SourceHasAudio,
        string AudioCodecInfo,
        string? ErrorMessage = null);

    /// <summary>Remuxes the original audio track into an FFV1 AVI via `-c:v copy` so LSB pixels remain untouched.</summary>
    public static class VideoAudioPreserver
    {
        private static readonly HashSet<string> AviNativeCopyCodecs = new(StringComparer.OrdinalIgnoreCase)
        {
            "mp3", "ac3", "pcm_s16le", "pcm_u8", "pcm_s24le", "pcm_s32le", "wmav2", "mp2"
        };

        private static readonly Regex AudioStreamRegex = new(
            @"Stream\s+#\d+:\d+(?:\[[^\]]+\])?(?:\([^)]*\))?:\s+Audio:\s+([a-zA-Z0-9_]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Locates ffmpeg binary on standard Windows paths or system PATH (Docker/Linux).</summary>
        public static string ResolveFfmpegPath()
        {
            string[] candidates =
            {
                @"C:\ffmpeg\bin\ffmpeg.exe",
                @"C:\Program Files\ffmpeg\bin\ffmpeg.exe",
                "ffmpeg.exe",
                "ffmpeg"
            };

            foreach (var c in candidates)
            {
                if (File.Exists(c)) return c;
            }
            return "ffmpeg";
        }

        /// <summary>Probes the first audio codec name in sourceVideoPath using FFmpeg banner output.</summary>
        public static string? DetectSourceAudioCodec(string sourceVideoPath, string? ffmpegPath = null)
        {
            if (string.IsNullOrWhiteSpace(sourceVideoPath) || !File.Exists(sourceVideoPath))
                return null;

            string ffmpeg = string.IsNullOrWhiteSpace(ffmpegPath) ? ResolveFfmpegPath() : ffmpegPath;
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments = $"-hide_banner -i \"{sourceVideoPath}\"",
                RedirectStandardOutput = false,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi);
            if (proc == null) return null;

            string stderr = proc.StandardError.ReadToEnd();
            if (!proc.WaitForExit(10000))
            {
                try { proc.Kill(); } catch { }
            }

            var match = AudioStreamRegex.Match(stderr);
            return match.Success ? match.Groups[1].Value.ToLowerInvariant() : null;
        }

        /// <summary>Muxes original audio onto videoOnlyAviPath using stream-copy video (-c:v copy) and PCM/MP3 fallback.</summary>
        public static AudioPreserveResult TryPreserveAudio(
            string videoOnlyAviPath,
            string sourceVideoPath,
            string? ffmpegPathOverride = null)
        {
            if (!File.Exists(videoOnlyAviPath) || !File.Exists(sourceVideoPath))
            {
                return new AudioPreserveResult(false, false, "Missing input/output video file", "Input or output video file does not exist.");
            }

            string ffmpeg = string.IsNullOrWhiteSpace(ffmpegPathOverride) ? ResolveFfmpegPath() : ffmpegPathOverride;
            string? sourceCodec;
            try
            {
                sourceCodec = DetectSourceAudioCodec(sourceVideoPath, ffmpeg);
            }
            catch (Exception ex)
            {
                return new AudioPreserveResult(false, false, "FFmpeg unavailable", ex.Message);
            }

            if (string.IsNullOrEmpty(sourceCodec))
            {
                return new AudioPreserveResult(false, false, "No audio track in source video");
            }

            var attempts = new List<(string AudioArgs, string Label)>();
            if (AviNativeCopyCodecs.Contains(sourceCodec))
            {
                attempts.Add(("-c:a copy", $"Lossless Stream Copy ({sourceCodec})"));
            }
            // Lossless uncompressed PCM is universally supported inside AVI and keeps 100% audio fidelity.
            attempts.Add(("-c:a pcm_s16le", $"Lossless PCM ({sourceCodec} -> pcm_s16le)"));
            if (!AviNativeCopyCodecs.Contains(sourceCodec))
            {
                attempts.Add(("-c:a libmp3lame -q:a 2", $"MP3 ({sourceCodec} -> mp3)"));
            }

            string? lastError = null;
            foreach (var (audioArgs, label) in attempts)
            {
                string tempMuxPath = Path.Combine(Path.GetTempPath(), $"karls_vmux_{Guid.NewGuid():N}.avi");
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = ffmpeg,
                        Arguments = $"-y -threads 1 -i \"{videoOnlyAviPath}\" -i \"{sourceVideoPath}\" -map 0:v:0 -map 1:a:0 -c:v copy {audioArgs} \"{tempMuxPath}\"",
                        RedirectStandardOutput = false,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };

                    using var proc = Process.Start(psi);
                    if (proc == null) continue;

                    string stderr = proc.StandardError.ReadToEnd();
                    if (!proc.WaitForExit(30000))
                    {
                        try { proc.Kill(); } catch { }
                        lastError = "FFmpeg audio mux timed out.";
                        continue;
                    }

                    if (proc.ExitCode == 0 && File.Exists(tempMuxPath) && new FileInfo(tempMuxPath).Length > 0)
                    {
                        File.Move(tempMuxPath, videoOnlyAviPath, overwrite: true);
                        return new AudioPreserveResult(true, true, label);
                    }

                    lastError = $"FFmpeg exited with code {proc.ExitCode}: {stderr}";
                }
                catch (Exception ex)
                {
                    lastError = ex.Message;
                }
                finally
                {
                    if (File.Exists(tempMuxPath))
                    {
                        try { File.Delete(tempMuxPath); } catch { }
                    }
                }
            }

            return new AudioPreserveResult(false, true, $"Fallback Silent ({sourceCodec} mux failed)", lastError);
        }
    }
}
