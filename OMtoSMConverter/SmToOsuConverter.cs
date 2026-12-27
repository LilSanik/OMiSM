using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;

namespace OMtoSMConverter
{
    /// <summary>
    /// Converts StepMania / Etterna (.sm / .ssc) charts and full song packs into osu!mania (.osz) packages
    /// while preserving exact audio synchronization using AudioOffsetDetector's inverse engine lag compensation.
    /// </summary>
    internal static class SmToOsuConverter
    {
        private struct BeatValue
        {
            public double Beat;
            public double Value;
        }

        private struct WarpSegment
        {
            public double StartBeat;
            public double EndBeat;
        }

        private class ParsedChart
        {
            public string SourceDir;
            public string SourceFile;
            public string Title;
            public string Subtitle;
            public string Artist;
            public string Genre;
            public string Credit;
            public string Description;
            public string DifficultyName;
            public string StepsType;
            public string AudioFile;
            public string BackgroundFile;
            public string BannerFile;
            public double OffsetSec;
            public double SampleStartSec;
            public List<BeatValue> Bpms = new List<BeatValue>();
            public List<BeatValue> Stops = new List<BeatValue>();
            public List<BeatValue> Delays = new List<BeatValue>();
            public List<WarpSegment> Warps = new List<WarpSegment>();
            public string NotesData;
            public int KeyCount;
        }

        private class OsuHitObject
        {
            public int X;
            public int Column;
            public int StartTime;
            public int EndTime;
            public bool IsHold;
        }

        private class OsuTimingPoint
        {
            public double TimeMs;
            public double MsPerBeat;
            public bool Uninherited = true;
        }

        // ─── Public Entry Points ────────────────────────────────────────────────

        /// <summary>
        /// Converts a single StepMania/Etterna chart folder (or .sm/.ssc file) into an individual .osz file.
        /// </summary>
        public static void ConvertSingleChart(string chartPath, Action<string> log, IConversionProgress progress = null)
        {
            string chartDir = Directory.Exists(chartPath) ? chartPath : Path.GetDirectoryName(chartPath);
            if (progress != null) progress.ResetForNewTask(new DirectoryInfo(chartDir).Name, 1);

            List<string> simfiles = FindSimfilesInFolder(chartPath);
            if (simfiles.Count == 0)
            {
                log("No .sm or .ssc files found in: " + chartPath);
                return;
            }

            List<ParsedChart> charts = new List<ParsedChart>();
            foreach (string sim in simfiles)
            {
                charts.AddRange(ParseSimfile(sim));
            }
            charts = DeduplicateCharts(charts);

            if (charts.Count == 0)
            {
                log("No supported charts found in: " + Path.GetFileName(chartPath));
                return;
            }

            string baseTitle = !string.IsNullOrWhiteSpace(charts[0].Title)
                ? charts[0].Title
                : new DirectoryInfo(chartDir).Name;
            string credit = GetEffectiveCredit(charts[0]);
            string oszName = string.IsNullOrWhiteSpace(credit)
                ? baseTitle
                : string.Format("{0} ({1})", baseTitle, credit);

            BuildOsz(charts, oszName, isPack: false, packTitle: baseTitle, log: log, progress: progress);
        }

        /// <summary>
        /// Converts an entire Etterna/StepMania pack folder into a single .osz where every chart
        /// becomes a difficulty named "ChartTitle (Credit)".
        /// </summary>
        public static void ConvertPack(string packDir, Action<string> log, IConversionProgress progress = null)
        {
            string packName = new DirectoryInfo(packDir).Name;
            if (progress != null) progress.ResetForNewTask(packName, 1);
            log(string.Format("Scanning Etterna pack '{0}'...", packName));

            List<ParsedChart> allCharts = new List<ParsedChart>();
            string[] subDirs = Directory.GetDirectories(packDir, "*", SearchOption.AllDirectories);

            // Sort directories alphabetically for clean ordering
            Array.Sort(subDirs, StringComparer.OrdinalIgnoreCase);

            foreach (string subDir in subDirs)
            {
                if (progress != null && progress.IsCancelled)
                {
                    log("Conversion cancelled by user.");
                    return;
                }

                List<string> simfiles = FindSimfilesInFolder(subDir);
                List<ParsedChart> dirCharts = new List<ParsedChart>();
                foreach (string sim in simfiles)
                {
                    List<ParsedChart> parsed = ParseSimfile(sim);
                    if (parsed.Count > 0)
                    {
                        dirCharts.AddRange(parsed);
                    }
                }
                if (dirCharts.Count > 0)
                {
                    allCharts.AddRange(DeduplicateCharts(dirCharts));
                }
            }

            // Also check root in case any loose simfile is at root
            List<string> rootSimfiles = FindSimfilesInFolder(packDir);
            List<ParsedChart> rootCharts = new List<ParsedChart>();
            foreach (string sim in rootSimfiles)
            {
                rootCharts.AddRange(ParseSimfile(sim));
            }
            if (rootCharts.Count > 0)
            {
                allCharts.AddRange(DeduplicateCharts(rootCharts));
            }

            if (allCharts.Count == 0)
            {
                log("No supported charts found in pack: " + packName);
                return;
            }

            log(string.Format("Found {0} charts in pack '{1}'. Packaging into single .osz...", allCharts.Count, packName));
            BuildOsz(allCharts, packName, isPack: true, packTitle: packName, log: log, progress: progress);
        }

        // ─── Simfile Discovery ──────────────────────────────────────────────────

        private static List<string> FindSimfilesInFolder(string path)
        {
            List<string> result = new List<string>();
            if (File.Exists(path))
            {
                result.Add(path);
                return result;
            }
            if (!Directory.Exists(path))
                return result;

            // Prefer .ssc over .sm in the same chart folder to avoid duplicating the same chart
            string[] sscFiles = Directory.GetFiles(path, "*.ssc", SearchOption.TopDirectoryOnly);
            if (sscFiles.Length > 0)
            {
                result.AddRange(sscFiles);
                return result;
            }

            string[] smFiles = Directory.GetFiles(path, "*.sm", SearchOption.TopDirectoryOnly);
            if (smFiles.Length > 0)
            {
                Array.Sort(smFiles, StringComparer.OrdinalIgnoreCase);
                result.AddRange(smFiles);
            }
            return result;
        }

        private static List<ParsedChart> DeduplicateCharts(List<ParsedChart> charts)
        {
            List<ParsedChart> unique = new List<ParsedChart>(charts.Count);
            HashSet<string> seenSignatures = new HashSet<string>(StringComparer.Ordinal);

            foreach (ParsedChart c in charts)
            {
                string normNotes = NormalizeNotesSignature(c.NotesData);
                string sig = c.KeyCount.ToString(CultureInfo.InvariantCulture) + "|" + normNotes;
                if (seenSignatures.Add(sig))
                {
                    unique.Add(c);
                }
            }

            return unique;
        }

        private static string NormalizeNotesSignature(string notesData)
        {
            if (string.IsNullOrEmpty(notesData)) return "";
            StringBuilder sb = new StringBuilder(notesData.Length);
            foreach (char ch in notesData)
            {
                if (!char.IsWhiteSpace(ch))
                    sb.Append(ch);
            }
            return sb.ToString();
        }

        // ─── .sm / .ssc Parser ──────────────────────────────────────────────────

        private static List<ParsedChart> ParseSimfile(string filePath)
        {
            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            string raw = File.ReadAllText(filePath, Encoding.UTF8);
            string cleaned = StripComments(raw);
            List<KeyValuePair<string, string>> tokens = ParseTagTokens(cleaned);

            if (ext == ".ssc")
                return ParseSsc(filePath, tokens);
            else
                return ParseSm(filePath, tokens);
        }

        private static string StripComments(string text)
        {
            StringBuilder sb = new StringBuilder(text.Length);
            using (StringReader reader = new StringReader(text))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    int commentIdx = line.IndexOf("//", StringComparison.Ordinal);
                    if (commentIdx >= 0)
                        line = line.Substring(0, commentIdx);
                    sb.AppendLine(line);
                }
            }
            return sb.ToString();
        }

        private static List<KeyValuePair<string, string>> ParseTagTokens(string text)
        {
            List<KeyValuePair<string, string>> tokens = new List<KeyValuePair<string, string>>();
            int i = 0;
            int len = text.Length;

            while (i < len)
            {
                int hashIdx = text.IndexOf('#', i);
                if (hashIdx < 0) break;

                int colonIdx = text.IndexOf(':', hashIdx + 1);
                if (colonIdx < 0) break;

                int semiIdx = text.IndexOf(';', colonIdx + 1);
                if (semiIdx < 0)
                    semiIdx = len;

                string tag = text.Substring(hashIdx + 1, colonIdx - hashIdx - 1).Trim().ToUpperInvariant();
                string val = text.Substring(colonIdx + 1, semiIdx - colonIdx - 1);
                tokens.Add(new KeyValuePair<string, string>(tag, val));

                i = semiIdx + 1;
            }

            return tokens;
        }

        private static List<ParsedChart> ParseSm(string filePath, List<KeyValuePair<string, string>> tokens)
        {
            Dictionary<string, string> global = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<string> noteBlocks = new List<string>();

            foreach (KeyValuePair<string, string> kv in tokens)
            {
                if (kv.Key == "NOTES" || kv.Key == "NOTES2")
                    noteBlocks.Add(kv.Value);
                else
                    global[kv.Key] = kv.Value.Trim();
            }

            List<ParsedChart> charts = new List<ParsedChart>();
            string dir = Path.GetDirectoryName(filePath);

            foreach (string block in noteBlocks)
            {
                string[] parts = block.Split(':');
                if (parts.Length < 6) continue;

                string stepsType = parts[0].Trim();
                string description = parts[1].Trim();
                string diffName = parts[2].Trim();
                // parts[3] = meter, parts[4] = radar
                string notesData = string.Join(":", parts.Skip(5)).Trim();

                int keyCount = DetermineKeyCount(stepsType, notesData);
                if (keyCount <= 0) continue;

                ParsedChart chart = BuildChartFromTags(dir, filePath, global, stepsType, description, diffName, notesData, keyCount);
                charts.Add(chart);
            }

            return charts;
        }

        private static List<ParsedChart> ParseSsc(string filePath, List<KeyValuePair<string, string>> tokens)
        {
            Dictionary<string, string> global = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> current = null;
            List<ParsedChart> charts = new List<ParsedChart>();
            string dir = Path.GetDirectoryName(filePath);

            foreach (KeyValuePair<string, string> kv in tokens)
            {
                if (kv.Key == "NOTEDATA")
                {
                    if (current != null)
                        TryFinalizeSscChart(dir, filePath, global, current, charts);
                    current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                }
                else if (current == null)
                {
                    global[kv.Key] = kv.Value.Trim();
                }
                else
                {
                    current[kv.Key] = kv.Value.Trim();
                }
            }

            if (current != null)
                TryFinalizeSscChart(dir, filePath, global, current, charts);

            return charts;
        }

        private static void TryFinalizeSscChart(
            string dir,
            string filePath,
            Dictionary<string, string> global,
            Dictionary<string, string> local,
            List<ParsedChart> charts)
        {
            string notesData = null;
            if (local.ContainsKey("NOTES")) notesData = local["NOTES"];
            else if (local.ContainsKey("NOTES2")) notesData = local["NOTES2"];

            if (string.IsNullOrWhiteSpace(notesData)) return;

            Dictionary<string, string> merged = new Dictionary<string, string>(global, StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, string> kv in local)
            {
                if (!string.IsNullOrWhiteSpace(kv.Value) || kv.Key == "CREDIT" || kv.Key == "DESCRIPTION")
                    merged[kv.Key] = kv.Value;
            }

            string stepsType = merged.ContainsKey("STEPSTYPE") ? merged["STEPSTYPE"] : "dance-single";
            string description = merged.ContainsKey("DESCRIPTION") ? merged["DESCRIPTION"] : "";
            string diffName = merged.ContainsKey("DIFFICULTY") ? merged["DIFFICULTY"] : "Challenge";

            int keyCount = DetermineKeyCount(stepsType, notesData);
            if (keyCount <= 0) return;

            charts.Add(BuildChartFromTags(dir, filePath, merged, stepsType, description, diffName, notesData, keyCount));
        }

        private static ParsedChart BuildChartFromTags(
            string dir,
            string filePath,
            Dictionary<string, string> tags,
            string stepsType,
            string description,
            string diffName,
            string notesData,
            int keyCount)
        {
            ParsedChart chart = new ParsedChart();
            chart.SourceDir = dir;
            chart.SourceFile = filePath;
            chart.Title = GetTag(tags, "TITLE");
            chart.Subtitle = GetTag(tags, "SUBTITLE");
            chart.Artist = GetTag(tags, "ARTIST");
            chart.Genre = GetTag(tags, "GENRE");
            chart.Credit = GetTag(tags, "CREDIT");
            chart.Description = description;
            chart.DifficultyName = diffName;
            chart.StepsType = stepsType;
            chart.AudioFile = GetTag(tags, "MUSIC");
            chart.BackgroundFile = GetTag(tags, "BACKGROUND");
            chart.BannerFile = GetTag(tags, "BANNER");

            chart.OffsetSec = ParseDouble(GetTag(tags, "OFFSET"), 0.0);
            chart.SampleStartSec = ParseDouble(GetTag(tags, "SAMPLESTART"), -1.0);
            chart.Bpms = ParseBeatValues(GetTag(tags, "BPMS"));
            if (chart.Bpms.Count == 0)
            {
                BeatValue def = new BeatValue();
                def.Beat = 0.0;
                def.Value = 120.0;
                chart.Bpms.Add(def);
            }
            chart.Stops = ParseBeatValues(GetTag(tags, "STOPS"));
            chart.Delays = ParseBeatValues(GetTag(tags, "DELAYS"));
            chart.Warps = ParseWarps(GetTag(tags, "WARPS"));
            chart.NotesData = notesData;
            chart.KeyCount = keyCount;
            return chart;
        }

        private static string GetTag(Dictionary<string, string> tags, string key)
        {
            string val;
            return tags.TryGetValue(key, out val) ? val.Trim() : "";
        }

        private static int DetermineKeyCount(string stepsType, string notesData)
        {
            string st = (stepsType ?? "").ToLowerInvariant();
            if (st == "dance-single") return 4;
            if (st == "pump-single") return 5;
            if (st == "dance-solo") return 6;
            if (st == "kb7-single") return 7;
            if (st == "dance-double") return 8;
            if (st == "pump-double") return 10;

            // Fallback: inspect first non-empty row in note data
            using (StringReader reader = new StringReader(notesData ?? ""))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string t = line.Trim();
                    if (t.Length > 0 && t != "," && t != ";")
                    {
                        if (t.Length >= 1 && t.Length <= 18)
                            return t.Length;
                        break;
                    }
                }
            }
            return 0;
        }

        private static double ParseDouble(string s, double fallback)
        {
            double val;
            if (double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out val))
                return val;
            return fallback;
        }

        private static List<BeatValue> ParseBeatValues(string raw)
        {
            List<BeatValue> list = new List<BeatValue>();
            if (string.IsNullOrWhiteSpace(raw)) return list;

            string[] items = raw.Split(',');
            foreach (string item in items)
            {
                int eq = item.IndexOf('=');
                if (eq <= 0) continue;
                double beat = ParseDouble(item.Substring(0, eq), double.NaN);
                double val = ParseDouble(item.Substring(eq + 1), double.NaN);
                if (!double.IsNaN(beat) && !double.IsNaN(val))
                {
                    BeatValue bv = new BeatValue();
                    bv.Beat = beat;
                    bv.Value = val;
                    list.Add(bv);
                }
            }

            list.Sort((a, b) => a.Beat.CompareTo(b.Beat));
            return list;
        }

        private static List<WarpSegment> ParseWarps(string raw)
        {
            List<WarpSegment> list = new List<WarpSegment>();
            foreach (BeatValue bv in ParseBeatValues(raw))
            {
                if (bv.Value > 0)
                {
                    WarpSegment ws = new WarpSegment();
                    ws.StartBeat = bv.Beat;
                    ws.EndBeat = bv.Beat + bv.Value;
                    list.Add(ws);
                }
            }
            return list;
        }

        // ─── Timing & Beat-to-Ms Conversion ─────────────────────────────────────

        private class TimingCalculator
        {
            private readonly double _startMs;
            private readonly List<BeatValue> _bpms;
            private readonly List<BeatValue> _stops;
            private readonly List<BeatValue> _delays;
            private readonly List<WarpSegment> _warps;

            public TimingCalculator(double startMs, ParsedChart chart)
            {
                _startMs = startMs;
                _bpms = chart.Bpms;
                _stops = chart.Stops;
                _delays = chart.Delays;
                _warps = chart.Warps;
            }

            public double BeatToMs(double targetBeat)
            {
                if (targetBeat <= 0.0)
                {
                    double t0 = _startMs;
                    foreach (BeatValue d in _delays)
                    {
                        if (Math.Abs(d.Beat - 0.0) < 1e-6) t0 += d.Value * 1000.0;
                    }
                    return t0;
                }

                // Collect all BPM change breakpoints in (0, targetBeat)
                List<double> breaks = new List<double>();
                breaks.Add(0.0);
                foreach (BeatValue b in _bpms)
                {
                    if (b.Beat > 0.0 && b.Beat < targetBeat)
                        breaks.Add(b.Beat);
                }
                breaks.Add(targetBeat);
                breaks.Sort();

                double elapsedMs = 0.0;
                for (int i = 0; i < breaks.Count - 1; i++)
                {
                    double b0 = breaks[i];
                    double b1 = breaks[i + 1];
                    if (b1 - b0 <= 1e-9) continue;

                    double bpm = GetBpmAt(b0);
                    if (bpm <= 0.0) continue;

                    double effectiveBeats = SubtractWarpedBeats(b0, b1);
                    double msPerBeat = double.Parse((60000.0 / bpm).ToString("0.############", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
                    elapsedMs += effectiveBeats * msPerBeat;
                }

                // Add stops strictly before targetBeat
                foreach (BeatValue s in _stops)
                {
                    if (s.Beat < targetBeat - 1e-6)
                        elapsedMs += s.Value * 1000.0;
                }

                // Add delays at or before targetBeat
                foreach (BeatValue d in _delays)
                {
                    if (d.Beat <= targetBeat + 1e-6)
                        elapsedMs += d.Value * 1000.0;
                }

                return _startMs + elapsedMs;
            }

            private double GetBpmAt(double beat)
            {
                double bpm = _bpms[0].Value;
                for (int i = 0; i < _bpms.Count; i++)
                {
                    if (_bpms[i].Beat <= beat + 1e-6)
                        bpm = _bpms[i].Value;
                    else
                        break;
                }
                return bpm;
            }

            private double SubtractWarpedBeats(double b0, double b1)
            {
                double len = b1 - b0;
                if (_warps.Count == 0) return len;

                double warped = 0.0;
                foreach (WarpSegment w in _warps)
                {
                    double ovStart = Math.Max(b0, w.StartBeat);
                    double ovEnd = Math.Min(b1, w.EndBeat);
                    if (ovEnd > ovStart)
                        warped += (ovEnd - ovStart);
                }
                return Math.Max(0.0, len - warped);
            }
        }

        // ─── Note Conversion ────────────────────────────────────────────────────

        private static List<OsuHitObject> ConvertNotes(ParsedChart chart, TimingCalculator timing)
        {
            List<OsuHitObject> hitObjects = new List<OsuHitObject>();
            double[] holdStartMs = new double[chart.KeyCount];
            bool[] holdActive = new bool[chart.KeyCount];

            string[] measures = (chart.NotesData ?? "").Split(',');

            for (int m = 0; m < measures.Length; m++)
            {
                List<string> rows = new List<string>();
                using (StringReader sr = new StringReader(measures[m]))
                {
                    string line;
                    while ((line = sr.ReadLine()) != null)
                    {
                        string t = line.Trim();
                        if (t.Length > 0)
                            rows.Add(t);
                    }
                }

                int rowCount = rows.Count;
                if (rowCount == 0) continue;

                for (int r = 0; r < rowCount; r++)
                {
                    string row = rows[r];
                    double beat = m * 4.0 + (4.0 * r) / rowCount;
                    double timeMs = timing.BeatToMs(beat);
                    int timeInt = (int)timeMs;

                    int cols = Math.Min(row.Length, chart.KeyCount);
                    for (int c = 0; c < cols; c++)
                    {
                        char ch = row[c];
                        int x = (int)Math.Round((c + 0.5) * 512.0 / chart.KeyCount);

                        if (ch == '1')
                        {
                            OsuHitObject ho = new OsuHitObject();
                            ho.X = x;
                            ho.Column = c;
                            ho.StartTime = timeInt;
                            ho.EndTime = timeInt;
                            ho.IsHold = false;
                            hitObjects.Add(ho);
                        }
                        else if (ch == '2' || ch == '4')
                        {
                            // Hold or Roll head
                            holdStartMs[c] = timeMs;
                            holdActive[c] = true;
                        }
                        else if (ch == '3')
                        {
                            if (holdActive[c])
                            {
                                int startInt = (int)holdStartMs[c];
                                OsuHitObject ho = new OsuHitObject();
                                ho.X = x;
                                ho.Column = c;
                                ho.StartTime = startInt;
                                ho.EndTime = Math.Max(startInt + 1, timeInt);
                                ho.IsHold = true;
                                hitObjects.Add(ho);
                                holdActive[c] = false;
                            }
                        }
                    }
                }
            }

            hitObjects.Sort((a, b) =>
            {
                int cmp = a.StartTime.CompareTo(b.StartTime);
                return (cmp != 0) ? cmp : a.Column.CompareTo(b.Column);
            });

            return hitObjects;
        }

        // ─── .osu Generation & .osz Packaging ───────────────────────────────────

        private static void BuildOsz(
            List<ParsedChart> charts,
            string oszBaseName,
            bool isPack,
            string packTitle,
            Action<string> log,
            IConversionProgress progress = null)
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory ?? ".";
            string safeOszName = SanitizeFileName(oszBaseName).Trim();
            if (string.IsNullOrWhiteSpace(safeOszName))
                safeOszName = "ConvertedPack";

            string oszPath = Path.Combine(exeDir, safeOszName + ".osz");
            if (oszPath.Length > 235)
            {
                int maxBase = Math.Max(8, 235 - exeDir.Length - 5);
                if (safeOszName.Length > maxBase)
                    safeOszName = safeOszName.Substring(0, maxBase).Trim();
                oszPath = Path.Combine(exeDir, safeOszName + ".osz");
            }
            string tempOszPath = oszPath + ".tmp";

            int totalSteps = charts.Count;
            if (progress != null)
                progress.ResetForNewTask(oszBaseName, totalSteps);

            bool success = false;
            try
            {
                // Count charts per source simfile to know if a single simfile has multiple difficulties
                Dictionary<string, int> chartsPerSimfile = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (ParsedChart c in charts)
                {
                    int cnt;
                    chartsPerSimfile.TryGetValue(c.SourceFile, out cnt);
                    chartsPerSimfile[c.SourceFile] = cnt + 1;
                }

                // Track copied assets to avoid duplicating identical source files, while disambiguating collisions
                Dictionary<string, string> copiedAssets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                HashSet<string> usedDestNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                HashSet<string> usedVersions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int osuWrittenCount = 0;

                using (FileStream zipStream = new FileStream(tempOszPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536))
                using (ZipArchive archive = new ZipArchive(zipStream, ZipArchiveMode.Create, false, Encoding.UTF8))
                {
                    Encoding utf8NoBom = new UTF8Encoding(false);
                    int chartIdx = 0;
                    foreach (ParsedChart chart in charts)
                    {
                        if (progress != null && progress.IsCancelled)
                        {
                            log("Conversion cancelled by user.");
                            return;
                        }

                        chartIdx++;

                        // Resolve audio file
                        string srcAudio = ResolveAssetPath(chart.SourceDir, chart.AudioFile);
                        if (string.IsNullOrEmpty(srcAudio))
                        {
                            srcAudio = FindFallbackAudio(chart.SourceDir);
                        }

                        string destAudioName = "audio.ogg";
                        double lagMs = 19.0; // Default BASS baseline
                        if (!string.IsNullOrEmpty(srcAudio) && File.Exists(srcAudio))
                        {
                            lagMs = AudioOffsetDetector.GetEngineLagMs(srcAudio);
                            destAudioName = StageAssetToZip(srcAudio, archive, isPack ? chartIdx : 0, copiedAssets, usedDestNames);
                        }

                        // Resolve background file: #BACKGROUND -> bg/background/dimension-classified image -> #BANNER
                        string srcBg = ResolveAssetPath(chart.SourceDir, chart.BackgroundFile);
                        if (string.IsNullOrEmpty(srcBg))
                            srcBg = FindFallbackBackground(chart.SourceDir);
                        if (string.IsNullOrEmpty(srcBg))
                            srcBg = ResolveAssetPath(chart.SourceDir, chart.BannerFile);

                        string destBgName = "";
                        if (!string.IsNullOrEmpty(srcBg) && File.Exists(srcBg))
                        {
                            destBgName = StageAssetToZip(srcBg, archive, isPack ? chartIdx : 0, copiedAssets, usedDestNames);
                        }

                    // Compute exact osu! start time in ms (inverse of osu! -> SM), rounded to integer ms
                    // so osu! TimingPoints and integer HitObjects share the exact same snap grid.
                    double osuStartMs = Math.Round((-chart.OffsetSec * 1000.0) - lagMs, MidpointRounding.AwayFromZero);
                    TimingCalculator timing = new TimingCalculator(osuStartMs, chart);
                    List<OsuHitObject> hitObjects = ConvertNotes(chart, timing);

                    if (hitObjects.Count == 0)
                    {
                        log("Skipped empty chart: " + (string.IsNullOrWhiteSpace(chart.Title) ? chart.SourceDir : chart.Title));
                        continue;
                    }

                    // Build timing points for osu! and compensate BPM changes with inherited SV points
                    List<OsuTimingPoint> redTps = new List<OsuTimingPoint>();
                    foreach (BeatValue bv in chart.Bpms)
                    {
                        // Skip absurd warp BPMs (e.g. 10000000000) in visual timing points
                        if (bv.Value > 0.0 && bv.Value < 100000.0)
                        {
                            OsuTimingPoint tp = new OsuTimingPoint();
                            tp.TimeMs = Math.Round(timing.BeatToMs(bv.Beat), MidpointRounding.AwayFromZero);
                            tp.MsPerBeat = 60000.0 / bv.Value;
                            tp.Uninherited = true;
                            redTps.Add(tp);
                        }
                    }

                    // Re-anchor osu!'s beat grid after any StepMania #STOPS
                    foreach (BeatValue s in chart.Stops)
                    {
                        if (Math.Abs(s.Value) > 1e-6)
                        {
                            double bpmAtStop = GetBpmAtBeat(chart.Bpms, s.Beat);
                            if (bpmAtStop > 0.0 && bpmAtStop < 100000.0)
                            {
                                OsuTimingPoint tp = new OsuTimingPoint();
                                tp.TimeMs = Math.Round(timing.BeatToMs(s.Beat) + s.Value * 1000.0, MidpointRounding.AwayFromZero);
                                tp.MsPerBeat = 60000.0 / bpmAtStop;
                                tp.Uninherited = true;
                                redTps.Add(tp);
                            }
                        }
                    }

                    redTps.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));

                    if (redTps.Count == 0)
                    {
                        OsuTimingPoint defTp = new OsuTimingPoint();
                        defTp.TimeMs = osuStartMs;
                        defTp.MsPerBeat = 500.0;
                        defTp.Uninherited = true;
                        redTps.Add(defTp);
                    }

                    int lastNoteTimeMs = hitObjects[hitObjects.Count - 1].EndTime;
                    List<OsuTimingPoint> osuTps = NormalizeBpmTimingPoints(redTps, lastNoteTimeMs);

                    // Determine difficulty name: "Name del chart (Credit)"
                    string chartTitle = !string.IsNullOrWhiteSpace(chart.Title)
                        ? chart.Title
                        : new DirectoryInfo(chart.SourceDir).Name;
                    string credit = GetEffectiveCredit(chart);
                    int simCount = chartsPerSimfile[chart.SourceFile];

                    string versionBase;
                    if (simCount > 1 && !string.IsNullOrWhiteSpace(chart.DifficultyName))
                    {
                        versionBase = string.IsNullOrWhiteSpace(credit)
                            ? string.Format("{0} [{1}]", chartTitle, chart.DifficultyName)
                            : string.Format("{0} [{1}] ({2})", chartTitle, chart.DifficultyName, credit);
                    }
                    else
                    {
                        versionBase = string.IsNullOrWhiteSpace(credit)
                            ? chartTitle
                            : string.Format("{0} ({1})", chartTitle, credit);
                    }

                    string version = MakeUniqueName(versionBase, usedVersions);

                    // Metadata for .osu
                    string osuTitle = isPack ? packTitle : chartTitle;
                    string osuArtist = isPack
                        ? (!string.IsNullOrWhiteSpace(chart.Artist) ? chart.Artist : "Various Artists")
                        : (!string.IsNullOrWhiteSpace(chart.Artist) ? chart.Artist : "Unknown");
                    string osuCreator = !string.IsNullOrWhiteSpace(credit) ? credit : "Etterna";

                    int previewMs = (chart.SampleStartSec > 0)
                        ? (int)Math.Round((chart.SampleStartSec * 1000.0) - lagMs)
                        : -1;

                    string osuContent = BuildOsuFileContent(
                        destAudioName,
                        previewMs,
                        osuTitle,
                        osuArtist,
                        osuCreator,
                        version,
                        chart.Genre,
                        chart.KeyCount,
                        destBgName,
                        osuTps,
                        hitObjects);

                        string osuFileName = SanitizeFileName(
                            string.Format("{0} - {1} ({2}) [{3}].osu", osuArtist, osuTitle, osuCreator, version));
                        if (osuFileName.Length > 150)
                        {
                            osuFileName = SanitizeFileName(string.Format("{0:D3} [{1}].osu", chartIdx, version));
                            if (osuFileName.Length > 150)
                                osuFileName = string.Format("chart_{0:D4}.osu", chartIdx);
                        }

                        ZipArchiveEntry osuEntry = archive.CreateEntry(osuFileName, CompressionLevel.Fastest);
                        using (Stream entryStream = osuEntry.Open())
                        {
                            byte[] osuBytes = utf8NoBom.GetBytes(osuContent);
                            entryStream.Write(osuBytes, 0, osuBytes.Length);
                        }
                        osuWrittenCount++;

                        if (progress != null)
                            progress.ReportProgress(chartIdx, totalSteps, string.Format("Converted chart: {0}", version));
                    }
                }

                if (progress != null && progress.IsCancelled)
                {
                    log("Conversion cancelled by user.");
                    return;
                }

                if (osuWrittenCount == 0)
                {
                    log("No valid .osu files were generated.");
                    return;
                }

                if (File.Exists(oszPath))
                    File.Delete(oszPath);

                File.Move(tempOszPath, oszPath);
                success = true;

                if (progress != null)
                    progress.ReportProgress(totalSteps, totalSteps, "Completed: " + Path.GetFileName(oszPath));

                log("Created .osz: " + Path.GetFileName(oszPath));
            }
            finally
            {
                if (!success)
                {
                    try
                    {
                        if (File.Exists(tempOszPath))
                            File.Delete(tempOszPath);
                    }
                    catch { }
                }
            }
        }

        private static double GetBpmAtBeat(List<BeatValue> bpms, double beat)
        {
            if (bpms == null || bpms.Count == 0) return 120.0;
            double bpm = bpms[0].Value;
            for (int i = 0; i < bpms.Count; i++)
            {
                if (bpms[i].Beat <= beat + 1e-6)
                    bpm = bpms[i].Value;
                else
                    break;
            }
            return bpm;
        }

        private static List<OsuTimingPoint> NormalizeBpmTimingPoints(List<OsuTimingPoint> redPoints, int lastNoteTimeMs)
        {
            if (redPoints.Count <= 1)
                return redPoints;

            bool hasVariation = false;
            double firstMsPerBeat = redPoints[0].MsPerBeat;
            for (int i = 1; i < redPoints.Count; i++)
            {
                if (Math.Abs(redPoints[i].MsPerBeat - firstMsPerBeat) > 0.01)
                {
                    hasVariation = true;
                    break;
                }
            }
            if (!hasVariation)
                return redPoints;

            // Find the dominant (longest duration) BPM to use as osu!'s base scroll speed
            Dictionary<int, double> bpmDurations = new Dictionary<int, double>();
            Dictionary<int, double> keyToBpm = new Dictionary<int, double>();
            for (int i = 0; i < redPoints.Count; i++)
            {
                double bpm = 60000.0 / redPoints[i].MsPerBeat;
                double endMs = (i + 1 < redPoints.Count)
                    ? redPoints[i + 1].TimeMs
                    : Math.Max(redPoints[i].TimeMs + 1.0, lastNoteTimeMs);
                double dur = Math.Max(0.0, endMs - redPoints[i].TimeMs);

                int key = (int)Math.Round(bpm * 1000.0);
                double prev;
                bpmDurations.TryGetValue(key, out prev);
                bpmDurations[key] = prev + dur;
                if (!keyToBpm.ContainsKey(key))
                    keyToBpm[key] = bpm;
            }

            double baseBpm = 60000.0 / firstMsPerBeat;
            double maxDur = -1.0;
            foreach (KeyValuePair<int, double> kv in bpmDurations)
            {
                if (kv.Value > maxDur)
                {
                    maxDur = kv.Value;
                    baseBpm = keyToBpm[kv.Key];
                }
            }

            // Emit each uninherited red line followed by an inherited green SV line at the same timestamp
            // so that effective scroll speed remains constant (baseBpm) across all BPM changes.
            List<OsuTimingPoint> result = new List<OsuTimingPoint>(redPoints.Count * 2);
            foreach (OsuTimingPoint red in redPoints)
            {
                result.Add(red);

                double currentBpm = 60000.0 / red.MsPerBeat;
                double sv = baseBpm / currentBpm;
                if (sv < 0.01) sv = 0.01;
                if (sv > 10.0) sv = 10.0;

                OsuTimingPoint green = new OsuTimingPoint();
                green.TimeMs = red.TimeMs;
                green.MsPerBeat = -100.0 / sv;
                green.Uninherited = false;
                result.Add(green);
            }

            return result;
        }

        private static string GetEffectiveCredit(ParsedChart chart)
        {
            if (!string.IsNullOrWhiteSpace(chart.Credit))
                return chart.Credit.Trim();
            if (!string.IsNullOrWhiteSpace(chart.Description))
                return chart.Description.Trim();
            return "";
        }

        private static string MakeUniqueName(string baseName, HashSet<string> used)
        {
            string candidate = baseName;
            int idx = 2;
            while (used.Contains(candidate))
            {
                candidate = string.Format("{0} ({1})", baseName, idx);
                idx++;
            }
            used.Add(candidate);
            return candidate;
        }

        private static string ResolveAssetPath(string sourceDir, string relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath)) return null;
            string clean = relativePath.Replace('/', Path.DirectorySeparatorChar).Trim();
            string combined = Path.GetFullPath(Path.Combine(sourceDir, clean));
            if (File.Exists(combined)) return combined;

            // Try matching filename in sourceDir case-insensitively
            string fileName = Path.GetFileName(clean);
            if (!string.IsNullOrEmpty(fileName) && Directory.Exists(sourceDir))
            {
                foreach (string f in Directory.GetFiles(sourceDir))
                {
                    if (string.Equals(Path.GetFileName(f), fileName, StringComparison.OrdinalIgnoreCase))
                        return f;
                }
            }
            return null;
        }

        private static string FindFallbackAudio(string sourceDir)
        {
            if (!Directory.Exists(sourceDir)) return null;
            string[] exts = { ".ogg", ".mp3", ".wav", ".flac" };
            foreach (string f in Directory.GetFiles(sourceDir))
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (exts.Contains(ext)) return f;
            }
            return null;
        }

        private static string FindFallbackBackground(string sourceDir)
        {
            if (!Directory.Exists(sourceDir)) return null;
            string[] imgExts = { ".png", ".jpg", ".jpeg", ".bmp" };
            List<string> images = new List<string>();
            foreach (string f in Directory.GetFiles(sourceDir))
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (imgExts.Contains(ext))
                    images.Add(f);
            }
            if (images.Count == 0) return null;

            images.Sort(StringComparer.OrdinalIgnoreCase);

            // Step 1 (Etterna Song::TidyUpData): Filename hint matching
            // Priority 1a: Exact name "bg" or "background"
            foreach (string f in images)
            {
                string name = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                if (name == "bg" || name == "background")
                    return f;
            }

            // Priority 1b: Filename containing "background" or ending with "bg"
            foreach (string f in images)
            {
                string name = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                if (name.Contains("background") || name.EndsWith("bg"))
                    return f;
            }

            // Step 2 (Etterna Song::TidyUpData): Classify other non-BG roles so we skip them,
            // then inspect image dimensions of remaining images (width >= 320 && height >= 240).
            foreach (string f in images)
            {
                string name = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                if (name.Contains("banner") || name.EndsWith("bn") ||
                    name.Contains("cdtitle") || name.EndsWith("-cd") ||
                    name.StartsWith("jk_") || name.Contains("jacket") || name.Contains("albumart") ||
                    name.EndsWith(" disc") || name.EndsWith(" title"))
                {
                    continue;
                }

                int width, height;
                if (TryGetImageDimensions(f, out width, out height))
                {
                    // Skip wide banner aspect ratios (> 2:1) unless very tall, matching Etterna's banner vs BG heuristic
                    if (width >= 320 && height >= 240)
                    {
                        double aspect = (double)width / height;
                        if (aspect <= 2.0 || height >= 360)
                            return f;
                    }
                }
            }

            return null;
        }

        private static string SanitizeFileName(string bad)
        {
            if (string.IsNullOrEmpty(bad)) return "";
            return string.Join("_", bad.Split(Path.GetInvalidFileNameChars()));
        }

        private static bool TryGetImageDimensions(string path, out int width, out int height)
        {
            width = 0;
            height = 0;
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    byte[] hdr = br.ReadBytes(24);
                    if (hdr.Length < 10) return false;

                    // PNG: 89 50 4E 47 0D 0A 1A 0A, IHDR width/height at offsets 16..23 (big-endian)
                    if (hdr.Length >= 24 && hdr[0] == 0x89 && hdr[1] == 0x50 && hdr[2] == 0x4E && hdr[3] == 0x47)
                    {
                        width = (hdr[16] << 24) | (hdr[17] << 16) | (hdr[18] << 8) | hdr[19];
                        height = (hdr[20] << 24) | (hdr[21] << 16) | (hdr[22] << 8) | hdr[23];
                        return width > 0 && height > 0;
                    }

                    // BMP: 'BM', width/height at offsets 18..25 (little-endian)
                    if (hdr[0] == 0x42 && hdr[1] == 0x4D)
                    {
                        fs.Seek(18, SeekOrigin.Begin);
                        width = br.ReadInt32();
                        height = Math.Abs(br.ReadInt32());
                        return width > 0 && height > 0;
                    }

                    // JPEG: FF D8
                    if (hdr[0] == 0xFF && hdr[1] == 0xD8)
                    {
                        fs.Seek(2, SeekOrigin.Begin);
                        while (fs.Position < fs.Length)
                        {
                            int markerPrefix = fs.ReadByte();
                            if (markerPrefix != 0xFF) break;
                            int marker = fs.ReadByte();
                            while (marker == 0xFF) marker = fs.ReadByte();
                            if (marker < 0 || marker == 0xD9 || marker == 0xDA) break;
                            if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7)) continue;

                            int hi = fs.ReadByte();
                            int lo = fs.ReadByte();
                            if (hi < 0 || lo < 0) break;
                            int segLen = (hi << 8) | lo;
                            if (segLen < 2) break;

                            if ((marker >= 0xC0 && marker <= 0xC3) || (marker >= 0xC5 && marker <= 0xC7) ||
                                (marker >= 0xC9 && marker <= 0xCB) || (marker >= 0xCD && marker <= 0xCF))
                            {
                                fs.ReadByte(); // precision
                                int hHi = fs.ReadByte();
                                int hLo = fs.ReadByte();
                                int wHi = fs.ReadByte();
                                int wLo = fs.ReadByte();
                                if (wLo < 0) break;
                                height = (hHi << 8) | hLo;
                                width = (wHi << 8) | wLo;
                                return width > 0 && height > 0;
                            }
                            fs.Seek(segLen - 2, SeekOrigin.Current);
                        }
                    }
                }
            }
            catch { }
            return false;
        }

        private static string StageAssetToZip(
            string srcPath,
            ZipArchive archive,
            int packPrefixIdx,
            Dictionary<string, string> copiedAssets,
            HashSet<string> usedDestNames)
        {
            string existingDest;
            if (copiedAssets.TryGetValue(srcPath, out existingDest))
                return existingDest;

            string origName = SanitizeFileName(Path.GetFileName(srcPath));
            string destName = (packPrefixIdx > 0)
                ? string.Format("{0:D3}_{1}", packPrefixIdx, origName)
                : origName;

            string nameNoExt = Path.GetFileNameWithoutExtension(destName);
            string ext = Path.GetExtension(destName);

            int maxNameLen = 140;
            if (nameNoExt.Length > maxNameLen)
            {
                nameNoExt = nameNoExt.Substring(0, maxNameLen).Trim();
                destName = nameNoExt + ext;
            }

            int dup = 2;
            while (usedDestNames.Contains(destName))
            {
                destName = string.Format("{0}_{1}{2}", nameNoExt, dup, ext);
                dup++;
            }

            string extLower = ext.ToLowerInvariant();
            CompressionLevel level = (extLower == ".wav" || extLower == ".bmp")
                ? CompressionLevel.Fastest
                : CompressionLevel.NoCompression;

            ZipArchiveEntry entry = archive.CreateEntry(destName, level);
            using (Stream entryStream = entry.Open())
            using (FileStream fs = new FileStream(srcPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 65536))
            {
                fs.CopyTo(entryStream, 65536);
            }

            copiedAssets[srcPath] = destName;
            usedDestNames.Add(destName);
            return destName;
        }

        private static string BuildOsuFileContent(
            string audioFilename,
            int previewTimeMs,
            string title,
            string artist,
            string creator,
            string version,
            string genre,
            int keyCount,
            string bgFilename,
            List<OsuTimingPoint> timingPoints,
            List<OsuHitObject> hitObjects)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("osu file format v14");
            sb.AppendLine();

            sb.AppendLine("[General]");
            sb.AppendLine("AudioFilename: " + audioFilename);
            sb.AppendLine("AudioLeadIn: 0");
            sb.AppendLine("PreviewTime: " + previewTimeMs.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("Countdown: 0");
            sb.AppendLine("SampleSet: Soft");
            sb.AppendLine("StackLeniency: 0.7");
            sb.AppendLine("Mode: 3");
            sb.AppendLine("LetterboxInBreaks: 0");
            sb.AppendLine("SpecialStyle: 0");
            sb.AppendLine("WidescreenStoryboard: 0");
            sb.AppendLine();

            sb.AppendLine("[Metadata]");
            sb.AppendLine("Title:" + title);
            sb.AppendLine("TitleUnicode:" + title);
            sb.AppendLine("Artist:" + artist);
            sb.AppendLine("ArtistUnicode:" + artist);
            sb.AppendLine("Creator:" + creator);
            sb.AppendLine("Version:" + version);
            sb.AppendLine("Source:Etterna");
            sb.AppendLine("Tags:" + ((genre ?? "") + " Etterna StepMania").Trim());
            sb.AppendLine("BeatmapID:0");
            sb.AppendLine("BeatmapSetID:-1");
            sb.AppendLine();

            sb.AppendLine("[Difficulty]");
            sb.AppendLine("HPDrainRate:8");
            sb.AppendLine("CircleSize:" + keyCount.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("OverallDifficulty:8");
            sb.AppendLine("ApproachRate:5");
            sb.AppendLine("SliderMultiplier:1.4");
            sb.AppendLine("SliderTickRate:1");
            sb.AppendLine();

            sb.AppendLine("[Events]");
            sb.AppendLine("//Background and Video events");
            if (!string.IsNullOrEmpty(bgFilename))
            {
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "0,0,\"{0}\",0,0", bgFilename));
            }
            sb.AppendLine();

            sb.AppendLine("[TimingPoints]");
            foreach (OsuTimingPoint tp in timingPoints)
            {
                sb.AppendLine(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0:0.###},{1:0.############},4,2,0,100,{2},0",
                    tp.TimeMs,
                    tp.MsPerBeat,
                    tp.Uninherited ? 1 : 0));
            }
            sb.AppendLine();

            sb.AppendLine("[HitObjects]");
            foreach (OsuHitObject ho in hitObjects)
            {
                if (ho.IsHold)
                {
                    sb.AppendLine(string.Format(
                        CultureInfo.InvariantCulture,
                        "{0},192,{1},128,0,{2}:0:0:0:0:",
                        ho.X, ho.StartTime, ho.EndTime));
                }
                else
                {
                    sb.AppendLine(string.Format(
                        CultureInfo.InvariantCulture,
                        "{0},192,{1},1,0,0:0:0:0:",
                        ho.X, ho.StartTime));
                }
            }

            return sb.ToString();
        }
    }
}
