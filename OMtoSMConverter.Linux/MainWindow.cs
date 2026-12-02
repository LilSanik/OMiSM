using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace OMtoSMConverter
{
    public class MainWindow : Window
    {
        private readonly ListBox _outBox;

        public MainWindow()
        {
            this.Title = "BilliumMoto's OM to SM Converter (LilSanik Offset Fix)";
            this.Width = 580;
            this.Height = 420;
            this.WindowStartupLocation = WindowStartupLocation.CenterScreen;

            Button btnFiles = new Button
            {
                Content = "Select File(s)...",
                Padding = new Thickness(10, 6)
            };
            btnFiles.Click += OnSelectFilesClick;

            Button btnFolder = new Button
            {
                Content = "Select Folder (Map / Pack)...",
                Padding = new Thickness(10, 6)
            };
            btnFolder.Click += OnSelectFolderClick;

            Button btnHitsounds = new Button
            {
                Content = "Hitsounds (H)",
                Padding = new Thickness(10, 6)
            };
            btnHitsounds.Click += (s, e) => OpenHitsoundCopier();

            Button btnClear = new Button
            {
                Content = "Clear (E)",
                Padding = new Thickness(10, 6)
            };
            btnClear.Click += (s, e) => ClearLog();

            StackPanel topBar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                Margin = new Thickness(8, 8, 8, 4)
            };
            topBar.Children.Add(btnFiles);
            topBar.Children.Add(btnFolder);
            topBar.Children.Add(btnHitsounds);
            topBar.Children.Add(btnClear);

            _outBox = new ListBox
            {
                Margin = new Thickness(8, 4, 8, 8),
                Background = Brushes.White,
                Foreground = Brushes.Black
            };

            Grid rootGrid = new Grid
            {
                RowDefinitions = new RowDefinitions("Auto,*"),
                Background = Brushes.Transparent
            };
            Grid.SetRow(topBar, 0);
            Grid.SetRow(_outBox, 1);
            rootGrid.Children.Add(topBar);
            rootGrid.Children.Add(_outBox);

            this.Content = rootGrid;

            DragDrop.SetAllowDrop(this, true);
            DragDrop.SetAllowDrop(rootGrid, true);
            DragDrop.SetAllowDrop(_outBox, true);

            this.AddHandler(DragDrop.DragOverEvent, OnDragOver, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
            this.AddHandler(DragDrop.DropEvent, OnDrop, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
            this.KeyDown += OnKeyDown;

            BeginInstructions();
        }

        private void BeginInstructions()
        {
            Log("Drag and drop .osu/.osz (to SM) or Etterna charts/packs (to .osz) here, or use the buttons above!");
            Log("Press 'e' to clear this status box.");
            Log("Press 'h' to copy hitsounds");
        }

        private void ClearLog()
        {
            _outBox.Items.Clear();
            BeginInstructions();
        }

        private void OpenHitsoundCopier()
        {
            HitsoundCopierWindow win = new HitsoundCopierWindow();
            win.Show(this);
        }

        private void Log(string msg)
        {
            Console.WriteLine(msg);
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(() => Log(msg));
                return;
            }

            _outBox.Items.Add(msg);
            if (_outBox.Items.Count > 0)
                _outBox.ScrollIntoView(_outBox.Items.Count - 1);
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.E || e.Key == Key.Space)
            {
                ClearLog();
            }
            else if (e.Key == Key.H)
            {
                OpenHitsoundCopier();
            }
        }

        private async void OnSelectFilesClick(object sender, RoutedEventArgs e)
        {
            if (this.StorageProvider == null) return;

            FilePickerFileType supportedFilter = new FilePickerFileType("Supported Rhythm Files")
            {
                Patterns = new[] { "*.osu", "*.osz", "*.sm", "*.ssc" }
            };

            var files = await this.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Select .osu, .osz, .sm, or .ssc file(s)",
                AllowMultiple = true,
                FileTypeFilter = new[] { supportedFilter, FilePickerFileTypes.All }
            });

            if (files == null || files.Count == 0) return;

            string[] paths = files
                .Select(f => f.TryGetLocalPath())
                .Where(p => !string.IsNullOrEmpty(p))
                .ToArray();

            if (paths.Length > 0)
                StartConversion(paths);
        }

        private async void OnSelectFolderClick(object sender, RoutedEventArgs e)
        {
            if (this.StorageProvider == null) return;

            var folders = await this.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Select Chart or Pack Folder(s)",
                AllowMultiple = true
            });

            if (folders == null || folders.Count == 0) return;

            string[] paths = folders
                .Select(f => f.TryGetLocalPath())
                .Where(p => !string.IsNullOrEmpty(p))
                .ToArray();

            if (paths.Length > 0)
                StartConversion(paths);
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            if (e.Data.Contains(DataFormats.Files) || e.Data.Contains("text/uri-list"))
                e.DragEffects = DragDropEffects.Copy;
            else
                e.DragEffects = DragDropEffects.None;

            e.Handled = true;
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            List<string> paths = new List<string>();

            var files = e.Data.GetFiles();
            if (files != null)
            {
                foreach (var f in files)
                {
                    string local = f.TryGetLocalPath();
                    if (!string.IsNullOrEmpty(local))
                        paths.Add(local);
                }
            }

            // Fallback for X11 file managers (e.g. Thunar/XFCE) that send text/uri-list directly
            if (paths.Count == 0 && e.Data.Contains("text/uri-list"))
            {
                object raw = e.Data.Get("text/uri-list");
                string uriText = raw as string;
                if (uriText == null && raw is byte[])
                    uriText = System.Text.Encoding.UTF8.GetString((byte[])raw);

                if (!string.IsNullOrWhiteSpace(uriText))
                {
                    foreach (string line in uriText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string trimmed = line.Trim();
                        if (trimmed.StartsWith("#")) continue;
                        try
                        {
                            Uri uri = new Uri(trimmed);
                            if (uri.IsFile && !string.IsNullOrEmpty(uri.LocalPath))
                                paths.Add(uri.LocalPath);
                        }
                        catch { }
                    }
                }
            }

            if (paths.Count == 0) return;
            StartConversion(paths.ToArray());
        }

        private void StartConversion(string[] paths)
        {
            Log(paths.Length + " item(s) selected.");

            ProgressWindow progressWin = new ProgressWindow();
            progressWin.Opened += (s, ev) =>
            {
                Thread worker = new Thread(() =>
                {
                    Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
                    Thread.CurrentThread.CurrentUICulture = CultureInfo.InvariantCulture;
                    try
                    {
                        ProcessDroppedPaths(paths, progressWin, Log, this);
                    }
                    catch (Exception ex)
                    {
                        Log("Error during conversion: " + ex.Message);
                    }
                    finally
                    {
                        progressWin.CompleteAndClose();
                    }
                });
                worker.IsBackground = true;
                worker.Start();
            };

            progressWin.ShowDialog(this);
        }

        public static void ProcessPathsHeadless(string[] paths)
        {
            ProcessDroppedPaths(paths, null, msg => Console.WriteLine(msg), null);
        }

        private static void ProcessDroppedPaths(
            string[] allDroppedFiles,
            ProgressWindow progress,
            Action<string> log,
            Window owner)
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
                        SmToOsuConverter.ConvertSingleChart(path, log, progress);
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
                        SmToOsuConverter.ConvertSingleChart(path, log, progress);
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
                        SmToOsuConverter.ConvertPack(path, log, progress);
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

                HashSet<string> allFoundFiles = FoundFiles(osuInputs.ToArray(), log);
                ProcessOsuFiles(allFoundFiles, progress, log, owner);
            }
            else if (convertedAnySm)
            {
                log("All conversions complete!");
            }
        }

        private static HashSet<string> FoundFiles(string[] allDroppedFiles, Action<string> log)
        {
            HashSet<string> outFiles = new HashSet<string>();
            foreach (string path in allDroppedFiles)
            {
                if (File.Exists(path))
                {
                    if (path.EndsWith(".osz", StringComparison.OrdinalIgnoreCase))
                        ExtractOszAndAdd(path, outFiles, log);
                    else
                        outFiles.Add(path);
                }
                else if (Directory.Exists(path))
                {
                    foreach (string file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
                    {
                        if (file.EndsWith(".osz", StringComparison.OrdinalIgnoreCase))
                            ExtractOszAndAdd(file, outFiles, log);
                        else
                            outFiles.Add(file);
                    }
                }
            }
            return outFiles;
        }

        private static void ExtractOszAndAdd(string oszPath, HashSet<string> outFiles, Action<string> log)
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
                ZipFile.ExtractToDirectory(oszPath, extractDir);

                log("Extracted .osz: " + Path.GetFileName(oszPath));
                outFiles.UnionWith(Directory.GetFiles(extractDir, "*", SearchOption.AllDirectories));
            }
            catch (Exception ex)
            {
                log("Error extracting " + Path.GetFileName(oszPath) + ": " + ex.Message);
            }
        }

        private static void ProcessOsuFiles(
            IEnumerable<string> filepaths,
            ProgressWindow progress,
            Action<string> log,
            Window owner)
        {
            List<Beatmap> allParsed = new List<Beatmap>();
            int count = 0;

            foreach (string filepath in filepaths)
            {
                if (progress != null && progress.IsCancelled) return;
                if (filepath.EndsWith(".osu", StringComparison.OrdinalIgnoreCase))
                {
                    allParsed.Add(Beatmap.getRawOsuFile(filepath));
                    count++;
                }
            }

            var mapGroups = allParsed.GroupBy(b => b.sourcePath);
            log(string.Format("{0} total osu files found.", count));

            foreach (var mapGroup in mapGroups)
            {
                if (progress != null && progress.IsCancelled) break;

                var mapBeatmaps = mapGroup.ToList();
                bool hasMultipleOsu = mapBeatmaps.Count > 1;
                var audioGroups = mapBeatmaps.GroupBy(b => b.audioPath).ToList();
                bool isPackWithDifferentAudios = hasMultipleOsu && (audioGroups.Count > 1);

                string mapName = mapBeatmaps[0].oMetadata.ContainsKey("Title")
                    ? mapBeatmaps[0].oMetadata["Title"]
                    : Path.GetFileName(mapGroup.Key);

                if (isPackWithDifferentAudios)
                {
                    var groupReps = audioGroups.Select(g => g.First()).ToList();
                    if (AreRateVariants(groupReps))
                    {
                        log("Rate variants detected (>= 98% chart similarity across different audios) in: " + mapName);

                        if (progress != null)
                        {
                            BaseDiffSelectorWindow.SelectionAction action = BaseDiffSelectorWindow.SelectionAction.ConvertAll;
                            int selectedIdx = 0;

                            Dispatcher.UIThread.InvokeAsync(async () =>
                            {
                                BaseDiffSelectorWindow dlg = new BaseDiffSelectorWindow(mapName, groupReps);
                                await dlg.ShowDialog(progress);
                                action = dlg.Action;
                                selectedIdx = dlg.SelectedIndex;
                            }).Wait();

                            if (action == BaseDiffSelectorWindow.SelectionAction.Cancel)
                            {
                                log("Skipped rate mapset: " + mapName);
                                continue;
                            }
                            else if (action == BaseDiffSelectorWindow.SelectionAction.ConvertSelected &&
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
                    log("Now processing: " + audioGroup.Key);
                    CreateSingleSMFile(audioGroup, isPackWithDifferentAudios, progress, groupIdx, audioGroups.Count, log);
                }
            }

            log("All conversions complete!");
        }

        private static void CreateSingleSMFile(
            IEnumerable<Beatmap> diffs,
            bool isPackWithDifferentAudios,
            ProgressWindow progress,
            int groupIdx,
            int totalGroups,
            Action<string> log)
        {
            smFile file = new smFile();
            foreach (Beatmap diff in diffs)
                file.Add(diff);

            file.AutoSortDiffs();
            if (file.AllDiffs.Count == 0)
            {
                log("No osu!mania beatmaps found!");
                return;
            }

            log(file.AllDiffs.Count + " osu!mania beatmaps determined.");

            foreach (Beatmap diff in file.AllDiffs)
            {
                string diffName = diff.oMetadata["Version"];
                log("Converting: " + diffName);
                if (progress != null)
                    progress.ReportPhase("Converting difficulty: " + diffName);

                if (diff.smKeyType() != "")
                {
                    file.hasSubstamce = true;
                    diff.fillSMfromOSU();
                }
                else
                {
                    log("Unsupported key count, beatmap not converted.");
                }
            }

            log("Exporting StepMania files...");
            if (progress != null)
                progress.ReportPhase("Exporting StepMania files and audio...");

            file.SetHeaderData(0, isPackWithDifferentAudios);
            file.writeEverythingToFolder(log);

            if (progress != null)
                progress.ReportProgress(groupIdx, totalGroups, "Completed: " + file.HeaderData[smSetting.TITLE]);

            log("File complete!");
        }

        private static bool AreRateVariants(List<Beatmap> diffs)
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
                if (1.0 - ((double)dist / maxLen) < 0.98)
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
                for (int j = 0; j <= m; j++) curr[j] = inf;
                if (i <= band) curr[0] = i;

                int rowMin = curr[0];
                for (int j = jStart; j <= jEnd; j++)
                {
                    int cost = (a[i - 1] == b[j - 1]) ? 0 : 1;
                    int best = Math.Min(Math.Min(prev[j] + 1, curr[j - 1] + 1), prev[j - 1] + cost);
                    curr[j] = best;
                    if (best < rowMin) rowMin = best;
                }
                if (rowMin > maxEdits) return maxEdits + 1;

                int[] tmp = prev;
                prev = curr;
                curr = tmp;
            }
            return prev[m];
        }
    }
}
