using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

/* A quick description of the algorithm
 * 
 * OM -> SM:
 * Timing points will be treated as the beginning of the measure always. 
 * The BPM will change a lot more than needed, but we can make up for this by using a higher quantization.
 * Notes will be placed according to their location in the BPM space.
 */

/* TODO
 * Bug with #fairy dancing in lake
 * Standardize header data
 * Proper notification of inability to copy files
 * Copy mp3s asynchronously (createSingleSMFile())
 * Figure out what's causing the lag
 * Completely fails when there are more than five diffs of the same keycount in the same file
 * 
 * 
 * DONE
 * Multiple directory support
 * Multiple mp3s/files at a time support.
 * Standardize the sm Start time across all difficulties.
 */

namespace OMtoSMConverter
{
    public partial class Form1 : Form
    {
        //Initializations
        public Form1()
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo("en-US");
            InitializeComponent();
            beginInstructions();

        }

        //Stuff that happens
        public void processOsuFiles(IEnumerable<string> filepaths, ProgressForm progress = null)
        {
            List<Beatmap> allParsed = new List<Beatmap>();
            int count = 0;

            //Parse all dropped files that are osu files
            foreach (var filepath in filepaths)
            {
                if (progress != null && progress.IsCancelled) return;
                if (filepath.Split('.').Last() == "osu")
                {
                    Beatmap newParse = Beatmap.getRawOsuFile(filepath);
                    count++;
                    allParsed.Add(newParse);
                }
            }

            // Group beatmaps by their mapset folder (sourcePath)
            var mapGroups = allParsed.GroupBy(b => b.sourcePath);

            boxInform(string.Format("{0} total osu files found.", count));

            foreach (var mapGroup in mapGroups)
            {
                if (progress != null && progress.IsCancelled) break;

                var mapBeatmaps = mapGroup.ToList();
                bool hasMultipleOsu = mapBeatmaps.Count > 1;

                // Group by audioPath within this mapset
                var audioGroups = mapBeatmaps.GroupBy(b => b.audioPath).ToList();

                // If this map has multiple .osu files and they do NOT share the same audio file:
                // treat as a pack with different songs (Title = Version, Subtitle = Map Title)
                bool isPackWithDifferentAudios = hasMultipleOsu && (audioGroups.Count > 1);

                string mapName = mapBeatmaps[0].oMetadata.ContainsKey("Title")
                    ? mapBeatmaps[0].oMetadata["Title"]
                    : Path.GetFileName(mapGroup.Key);

                if (isPackWithDifferentAudios)
                {
                    var groupReps = audioGroups.Select(g => g.First()).ToList();
                    if (AreRateVariants(groupReps))
                    {
                        boxInform("Rate variants detected (>= 98% chart similarity across different audios) in: " + mapName);

                        if (progress != null && !progress.IsDisposed)
                        {
                            BaseDiffSelectorForm.SelectionAction action = BaseDiffSelectorForm.SelectionAction.ConvertAll;
                            int selectedIdx = 0;

                            progress.Invoke(new Action(() =>
                            {
                                using (BaseDiffSelectorForm dlg = new BaseDiffSelectorForm(mapName, groupReps))
                                {
                                    dlg.ShowDialog(progress);
                                    action = dlg.Action;
                                    selectedIdx = dlg.SelectedIndex;
                                }
                            }));

                            if (action == BaseDiffSelectorForm.SelectionAction.Cancel)
                            {
                                boxInform("Skipped rate mapset: " + mapName);
                                continue;
                            }
                            else if (action == BaseDiffSelectorForm.SelectionAction.ConvertSelected &&
                                     selectedIdx >= 0 && selectedIdx < audioGroups.Count)
                            {
                                audioGroups = new List<IGrouping<string, Beatmap>> { audioGroups[selectedIdx] };
                                isPackWithDifferentAudios = false;
                            }
                        }
                    }
                }

                if (progress != null)
                    progress.ResetForNewTask(mapName, audioGroups.Count);

                int groupIdx = 0;
                foreach (var audioGroup in audioGroups)
                {
                    if (progress != null && progress.IsCancelled) break;
                    groupIdx++;
                    boxInform("Now processing:", audioGroup.Key);
                    createSingleSMFile(audioGroup, isPackWithDifferentAudios, progress, groupIdx, audioGroups.Count);
                }
            }
            boxInform("All conversions complete!");
        }

        /// <summary>
        /// Checks whether a list of beatmaps with different audio files are rate variants
        /// of the same chart (>= 98% similarity in note column sequence).
        /// </summary>
        public static bool AreRateVariants(List<Beatmap> diffs)
        {
            if (diffs == null || diffs.Count < 2)
                return false;

            int keyCount = diffs[0].KeyCount;
            if (keyCount <= 0 || diffs[0].oHitObjects == null || diffs[0].oHitObjects.Count == 0)
                return false;

            int[] refSeq = ExtractColumnSequence(diffs[0], keyCount);

            for (int i = 1; i < diffs.Count; i++)
            {
                Beatmap b = diffs[i];
                if (b.KeyCount != keyCount || b.oHitObjects == null || b.oHitObjects.Count == 0)
                    return false;

                int[] seq = ExtractColumnSequence(b, keyCount);
                int maxLen = Math.Max(refSeq.Length, seq.Length);
                int minLen = Math.Min(refSeq.Length, seq.Length);
                if (minLen < maxLen * 0.98)
                    return false;

                int maxEdits = (int)Math.Floor(maxLen * 0.02);
                int dist = ComputeBandedEditDistance(refSeq, seq, maxEdits);
                double similarity = 1.0 - ((double)dist / maxLen);
                if (similarity < 0.98)
                    return false;
            }

            return true;
        }

        private static int[] ExtractColumnSequence(Beatmap b, int keyCount)
        {
            int[] seq = new int[b.oHitObjects.Count];
            for (int i = 0; i < b.oHitObjects.Count; i++)
            {
                int col = (int)Math.Floor(b.oHitObjects[i].Xpos * keyCount / 512.0);
                if (col < 0) col = 0;
                if (col >= keyCount) col = keyCount - 1;
                seq[i] = col;
            }
            return seq;
        }

        private static int ComputeBandedEditDistance(int[] a, int[] b, int maxEdits)
        {
            int n = a.Length;
            int m = b.Length;
            if (Math.Abs(n - m) > maxEdits)
                return maxEdits + 1;

            int band = maxEdits + 2;
            int inf = maxEdits + 100;
            int[] prev = new int[m + 1];
            int[] curr = new int[m + 1];

            for (int j = 0; j <= m; j++)
                prev[j] = (j <= band) ? j : inf;

            for (int i = 1; i <= n; i++)
            {
                int jStart = Math.Max(1, i - band);
                int jEnd = Math.Min(m, i + band);

                for (int j = 0; j <= m; j++)
                    curr[j] = inf;

                if (i <= band)
                    curr[0] = i;

                int rowMin = curr[0];
                for (int j = jStart; j <= jEnd; j++)
                {
                    int cost = (a[i - 1] == b[j - 1]) ? 0 : 1;
                    int del = prev[j] + 1;
                    int ins = curr[j - 1] + 1;
                    int sub = prev[j - 1] + cost;

                    int best = del < ins ? del : ins;
                    if (sub < best) best = sub;
                    curr[j] = best;
                    if (best < rowMin) rowMin = best;
                }

                if (rowMin > maxEdits)
                    return maxEdits + 1;

                int[] tmp = prev;
                prev = curr;
                curr = tmp;
            }

            return prev[m];
        }
        public void createSingleSMFile(
            IEnumerable<Beatmap> diffs,
            bool isPackWithDifferentAudios = false,
            ProgressForm progress = null,
            int groupIdx = 1,
            int totalGroups = 1)
        {
            //Create a new smFile ready to use
            smFile file = new smFile();

            //First, add raw diffs to smFile
            foreach (Beatmap diff in diffs)
            {
                //Goes ahead and standardizes the starting point of all difficulties.
                file.Add(diff);

            }
            //Figure out where to put the diffs. Also kills all non-mania maps.
            file.AutoSortDiffs();

            //Checks and breaks if there is no files
            if (file.AllDiffs.Count == 0)
            {
                boxInform("No osu!mania beatmaps found!");
                return;
            }

            //Inform user of progress
            string progMsg = file.AllDiffs.Count().ToString() + " osu!mania beatmaps determined.";
            boxInform(progMsg);

            //Convert all diffs
            foreach (Beatmap diff in file.AllDiffs)
            {
                string diffName = diff.oMetadata["Version"];
                boxInform("Converting: " + diffName);
                if (progress != null)
                    progress.ReportPhase("Converting difficulty: " + diffName);

                if (diff.smKeyType() != "")
                {
                    file.hasSubstamce = true;
                    Thread converterThread = new Thread(() => diff.fillSMfromOSU());
                    converterThread.Start();
                    while (converterThread.IsAlive) Thread.Sleep(1);
                }
                else
                {
                    boxInform("Unsupported key count, beatmap not converted.");
                }
            }

            //Write to file
            boxInform("Exporting the Stepmania files, copying the mp3s might take a while...");
            if (progress != null)
                progress.ReportPhase("Exporting StepMania files and audio...");

            file.SetHeaderData(0, isPackWithDifferentAudios);
            file.writeEverythingToFolder(msg => boxInform(msg));

            if (progress != null)
                progress.ReportProgress(groupIdx, totalGroups, "Completed: " + file.HeaderData[smSetting.TITLE]);

            //Inform of Completion
            boxInform("File complete!");
        }


        //Events
        private void label1_Click(object sender, EventArgs e)
        {
            outBox.Items.Clear();
            outBox.Items.Add("This works");
            Console.WriteLine("weedless");
        }
        private void fileBeg_dragDrop(object sender, DragEventArgs e)
        {
            //Activate the window to focus it on front
            this.Activate();

            //Get the filenames of the dropped stuff
            object data = e.Data.GetData(DataFormats.FileDrop);
            string[] allDroppedFiles = (string[])data;
            boxInform(allDroppedFiles.Count().ToString() + " files dropped.");

            ProgressForm progressForm = new ProgressForm();
            progressForm.Shown += (s, ev) =>
            {
                Thread worker = new Thread(() =>
                {
                    Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
                    Thread.CurrentThread.CurrentUICulture = CultureInfo.InvariantCulture;
                    try
                    {
                        processDroppedPaths(allDroppedFiles, progressForm);
                    }
                    catch (Exception ex)
                    {
                        boxInform("Error during conversion: " + ex.Message);
                    }
                    finally
                    {
                        progressForm.CompleteAndClose();
                    }
                });
                worker.IsBackground = true;
                worker.Start();
            };

            progressForm.ShowDialog(this);
        }

        public void processDroppedPaths(string[] allDroppedFiles, ProgressForm progress = null)
        {
            List<string> osuInputs = new List<string>();
            bool convertedAnySm = false;

            foreach (string path in allDroppedFiles)
            {
                if (progress != null && progress.IsCancelled) break;

                if (File.Exists(path))
                {
                    if (path.EndsWith(".sm", StringComparison.OrdinalIgnoreCase) ||
                        path.EndsWith(".ssc", StringComparison.OrdinalIgnoreCase))
                    {
                        SmToOsuConverter.ConvertSingleChart(path, msg => boxInform(msg), progress);
                        convertedAnySm = true;
                    }
                    else
                    {
                        osuInputs.Add(path);
                    }
                }
                else if (Directory.Exists(path))
                {
                    bool hasTopSimfile =
                        Directory.GetFiles(path, "*.sm", SearchOption.TopDirectoryOnly).Length > 0 ||
                        Directory.GetFiles(path, "*.ssc", SearchOption.TopDirectoryOnly).Length > 0;

                    if (hasTopSimfile)
                    {
                        SmToOsuConverter.ConvertSingleChart(path, msg => boxInform(msg), progress);
                        convertedAnySm = true;
                        continue;
                    }

                    int nestedSimCount =
                        Directory.GetFiles(path, "*.sm", SearchOption.AllDirectories).Length +
                        Directory.GetFiles(path, "*.ssc", SearchOption.AllDirectories).Length;

                    int osuCount =
                        Directory.GetFiles(path, "*.osu", SearchOption.AllDirectories).Length +
                        Directory.GetFiles(path, "*.osz", SearchOption.AllDirectories).Length;

                    if (nestedSimCount > 0 && nestedSimCount >= osuCount)
                    {
                        SmToOsuConverter.ConvertPack(path, msg => boxInform(msg), progress);
                        convertedAnySm = true;
                    }
                    else
                    {
                        osuInputs.Add(path);
                    }
                }
            }

            if (osuInputs.Count > 0 && (progress == null || !progress.IsCancelled))
            {
                if (progress != null)
                    progress.ReportPhase("Scanning osu! files...");

                //Search all directories for files and remove all directories
                HashSet<string> allFoundFiles = foundFiles(osuInputs.ToArray());

                //Begin processing the files
                processOsuFiles(allFoundFiles, progress);
            }
            else if (convertedAnySm)
            {
                boxInform("All conversions complete!");
            }
        }
        private void fileBeg_dragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effect = DragDropEffects.Copy;
            else
                e.Effect = DragDropEffects.None;
        }
        private void WinKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyData == Keys.Space) boxClear();
        }
        private void WinKeyPress(object sender, KeyPressEventArgs e)
        {
            if (e.KeyChar == 'e') boxClear();
            if (e.KeyChar == 'h')
            {
                hsCopier();
            }
                
        }

        //GUI I/O
        public void boxInform(string progress, bool verbose=false)
        {
            Console.WriteLine(progress);
            if (outBox != null)
            {
                if (outBox.InvokeRequired)
                {
                    try { outBox.BeginInvoke(new Action<string, bool>(boxInform), progress, verbose); } catch { }
                    return;
                }
                try
                {
                    outBox.Items.Add(progress);
                    if (outBox.ItemHeight > 0)
                    {
                        int visibleItems = outBox.ClientSize.Height / outBox.ItemHeight;
                        outBox.TopIndex = Math.Max(outBox.Items.Count - visibleItems + 1, 0);
                        outBox.Update();
                    }
                }
                catch { }
            }
        }
        public void boxInform(params string[] progresses)
        {
            foreach (string progress in progresses)
            {
                boxInform(progress);
            }
        }
        public void beginInstructions()
        {
            boxInform("Drag and drop .osu/.osz (to SM) or Etterna charts/packs (to .osz) here!",
            "Press 'e' to clear this status box.",
            "Press 'h' to copy hitsounds");
        }
        private void boxClear()
        {
            outBox.Items.Clear();
            beginInstructions();
        }
        public void hsCopier()
        {
            Form2 hitsoundCopier = new Form2();
            hitsoundCopier.Show();
            hitsoundCopier.parent = this;
            this.Hide();
        }

        //File Handling
        public HashSet<string> foundFiles(string[] allDroppedFiles)
        {
            //Search all directories for files and remove all directories from the set
            HashSet<string> outFiles = new HashSet<string>();
            foreach (string path in allDroppedFiles)
            {
                if (File.Exists(path))
                {
                    if (path.EndsWith(".osz", StringComparison.OrdinalIgnoreCase))
                    {
                        ExtractOszAndAdd(path, outFiles);
                    }
                    else
                    {
                        outFiles.Add(path);
                    }
                }
                else if (Directory.Exists(path))
                {
                    string[] filenames = Directory.GetFiles(path, "*", SearchOption.AllDirectories);
                    foreach (string file in filenames)
                    {
                        if (file.EndsWith(".osz", StringComparison.OrdinalIgnoreCase))
                        {
                            ExtractOszAndAdd(file, outFiles);
                        }
                        else
                        {
                            outFiles.Add(file);
                        }
                    }
                }
            }
            return outFiles;
        }

        private void ExtractOszAndAdd(string oszPath, HashSet<string> outFiles)
        {
            try
            {
                string oszName = Path.GetFileNameWithoutExtension(oszPath);
                string extractDir = Path.Combine(Path.GetTempPath(), "OMtoSMConverter", "osz", oszName);
                if (Directory.Exists(extractDir))
                {
                    try { Directory.Delete(extractDir, true); } catch { }
                }
                Directory.CreateDirectory(extractDir);
                System.IO.Compression.ZipFile.ExtractToDirectory(oszPath, extractDir);

                boxInform("Extracted .osz: " + Path.GetFileName(oszPath));
                string[] extractedFiles = Directory.GetFiles(extractDir, "*", SearchOption.AllDirectories);
                outFiles.UnionWith(extractedFiles);
            }
            catch (Exception ex)
            {
                boxInform("Error extracting " + Path.GetFileName(oszPath) + ": " + ex.Message);
            }
        }
        public static string dirnameSanitize(string bad)
        {
            //HashSet<char> invalid = new HashSet<char>(Path.GetInvalidFileNameChars());
            return string.Join("_", bad.Split(Path.GetInvalidPathChars()));
        }
        public static string filenameSanitize(string bad)
        {
            //HashSet<char> invalid = new HashSet<char>(Path.GetInvalidFileNameChars());
            return string.Join("_", bad.Split(Path.GetInvalidFileNameChars()));
        }

        private void Form1_Load(object sender, EventArgs e)
        {

        }

        private void outBox_SelectedIndexChanged(object sender, EventArgs e)
        {

        }
    }
}
