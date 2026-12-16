using System;
using System.Globalization;
using System.IO;

namespace OMtoSMConverter
{
    /// <summary>
    /// Pure Managed Audio Container & Offset Detector for osu!mania <-> StepMania / Etterna conversion.
    ///
    /// 100% Pure C#, Portable & Zero Native Dropper Risk:
    ///   - Parses MP3 ID3v2, MPEG frame sync, sample rate, and Xing/Info/LAME headers natively.
    ///   - Detects OGG/Vorbis, WAV, and FLAC containers cleanly.
    ///   - No embedded DLLs, no %TEMP% binary extraction, and no Win32 LoadLibrary P/Invoke.
    /// </summary>
    internal static class AudioOffsetDetector
    {
        /// <summary>
        /// Returns the empirical engine lag (in ms) between osu! (BASS) and StepMania/Arrow Vortex decoding
        /// for the given audio file, or 0.0 if it cannot be determined.
        /// </summary>
        public static double GetEngineLagMs(string audioPath)
        {
            try
            {
                double lagMs;
                if (TryGetEngineLag(audioPath, out lagMs))
                    return lagMs;
            }
            catch (Exception ex)
            {
                Console.WriteLine("[AudioOffsetDetector] Error: " + ex.Message);
            }
            return 0.0;
        }

        /// <summary>
        /// Returns the empirical engine lag (in ms) when converting FROM Etterna/StepMania TO osu! (BASS).
        /// </summary>
        public static double GetEtternaToOsuLagMs(string audioPath)
        {
            try
            {
                if (string.IsNullOrEmpty(audioPath) || !File.Exists(audioPath))
                    return 19.0;

                string audioExt = Path.GetExtension(audioPath).ToLowerInvariant();
                if (audioExt == ".ogg" || audioExt == ".wav" || audioExt == ".flac")
                    return 19.0;

                int sampleRate = 44100;
                bool hasXing = false;
                if (TryInspectMp3(audioPath, out sampleRate, out hasXing))
                {
                    if (!hasXing)
                        return 19.0;

                    double mdctDelayMs = (sampleRate == 48000) ? 23.0 : 25.0;
                    return mdctDelayMs + 19.0;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[AudioOffsetDetector] Error: " + ex.Message);
            }
            return 19.0;
        }

        /// <summary>
        /// Calculates the StepMania #OFFSET empirically adjusted from the audio file.
        /// </summary>
        /// <param name="audioPath">Path to the audio file (MP3/OGG).</param>
        /// <param name="smStartMs">Start time of Measure 0 in ms (as computed by OMiSM).</param>
        /// <returns>#OFFSET in seconds (negative).</returns>
        public static double CalculateSmOffset(string audioPath, double smStartMs)
        {
            try
            {
                double lagMs;
                if (TryGetEngineLag(audioPath, out lagMs))
                {
                    double correctedStartMs = smStartMs + lagMs;
                    return -(correctedStartMs / 1000.0);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[AudioOffsetDetector] Error: " + ex.Message);
            }

            // Fallback: no correction available
            return -(smStartMs / 1000.0);
        }

        /// <summary>
        /// Determines the empirical lag between osu! (BASS) and StepMania audio decoding.
        /// </summary>
        private static bool TryGetEngineLag(string audioPath, out double lagMs)
        {
            lagMs = 0.0;
            if (string.IsNullOrEmpty(audioPath) || !File.Exists(audioPath))
                return false;

            string audioExt = Path.GetExtension(audioPath).ToLowerInvariant();
            if (audioExt == ".ogg" || audioExt == ".wav" || audioExt == ".flac")
            {
                // Vorbis, FLAC and WAV contain no MP3 encoder delay padding in their headers.
                // However, osu!'s audio engine (BASS) introduces an intrinsic ~19ms playback latency,
                // meaning that timing points authored in osu! have a 19ms baseline shift relative
                // to StepMania / Arrow Vortex decoders.
                lagMs = 19.0;
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "[AudioOffsetDetector] '{0}': Container ({1}) -> Baseline Lag=19.0ms",
                    Path.GetFileName(audioPath), audioExt));
                return true;
            }

            int sampleRate = 44100;
            bool hasXing = false;

            if (TryInspectMp3(audioPath, out sampleRate, out hasXing))
            {
                // Without Xing/Info frame: raw DAW export with no container padding -> 19 ms.
                // With Xing/Info frame (standard LAME / Lavf encoder delay padding):
                // - At 48000 Hz: lag = 76 ms
                // - At 44100 Hz: lag = 69 ms
                if (!hasXing)
                {
                    lagMs = 19.0;
                }
                else
                {
                    lagMs = (sampleRate == 48000) ? 76.0 : 69.0;
                }

                Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                    "[AudioOffsetDetector] '{0}': Native MP3 Freq={1}, HasXing={2} -> Lag={3:F1}ms",
                    Path.GetFileName(audioPath), sampleRate, hasXing, lagMs));
                return true;
            }

            // Default fallback
            lagMs = 69.0;
            return true;
        }

        /// <summary>
        /// Pure C# MP3 header parser. Reads the ID3v2 synchsafe length, syncs to the first MPEG Layer III frame
        /// and detects the presence of a Xing/Info header and the sample rate.
        /// </summary>
        private static bool TryInspectMp3(string audioPath, out int sampleRate, out bool hasXingHeader)
        {
            sampleRate = 44100;
            hasXingHeader = false;

            try
            {
                using (FileStream fs = new FileStream(audioPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    byte[] id3Header = new byte[10];
                    int read = fs.Read(id3Header, 0, 10);
                    if (read == 10 && id3Header[0] == (byte)'I' && id3Header[1] == (byte)'D' && id3Header[2] == (byte)'3')
                    {
                        // Synchsafe integer (7 bits per byte)
                        int size = ((id3Header[6] & 0x7F) << 21) |
                                   ((id3Header[7] & 0x7F) << 14) |
                                   ((id3Header[8] & 0x7F) << 7)  |
                                   (id3Header[9] & 0x7F);
                        long afterId3 = 10L + size;
                        if (afterId3 < fs.Length)
                            fs.Seek(afterId3, SeekOrigin.Begin);
                    }
                    else
                    {
                        fs.Seek(0, SeekOrigin.Begin);
                    }

                    // Read up to 256 KB of audio data after ID3v2
                    byte[] buffer = new byte[262144];
                    int bytesRead = fs.Read(buffer, 0, buffer.Length);
                    if (bytesRead < 4) return false;

                    // Scan for sync word 0xFFE0 (MPEG-1/2 Audio Layer III)
                    for (int i = 0; i < bytesRead - 4; i++)
                    {
                        if (buffer[i] == 0xFF && (buffer[i + 1] & 0xE0) == 0xE0)
                        {
                            uint hdr = ((uint)buffer[i] << 24) |
                                       ((uint)buffer[i + 1] << 16) |
                                       ((uint)buffer[i + 2] << 8) |
                                       ((uint)buffer[i + 3]);

                            uint version = (hdr >> 19) & 3;
                            uint layer = (hdr >> 17) & 3;
                            uint bitrateIdx = (hdr >> 12) & 15;
                            uint srIdx = (hdr >> 10) & 3;

                            if (version != 1 && layer == 1 && bitrateIdx != 0 && bitrateIdx != 15 && srIdx != 3)
                            {
                                int[] ratesMpeg1 = { 44100, 48000, 32000 };
                                int[] ratesMpeg2 = { 22050, 24000, 16000 };
                                int[] ratesMpeg25 = { 11025, 12000, 8000 };

                                if (version == 3) sampleRate = ratesMpeg1[srIdx];
                                else if (version == 2) sampleRate = ratesMpeg2[srIdx];
                                else sampleRate = ratesMpeg25[srIdx];

                                // Scan frame chunk for "Xing" or "Info" token
                                int frameLen = Math.Min(bytesRead - i, 1500);
                                for (int j = i; j < i + frameLen - 4; j++)
                                {
                                    if ((buffer[j] == 'X' && buffer[j + 1] == 'i' && buffer[j + 2] == 'n' && buffer[j + 3] == 'g') ||
                                        (buffer[j] == 'I' && buffer[j + 1] == 'n' && buffer[j + 2] == 'f' && buffer[j + 3] == 'o'))
                                    {
                                        hasXingHeader = true;
                                        break;
                                    }
                                }

                                return true;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[AudioOffsetDetector] Error in native MP3 parser: " + ex.Message);
            }

            return false;
        }
    }
}
