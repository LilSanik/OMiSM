using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace OMtoSMConverter
{
    public class BaseDiffSelectorWindow : Window
    {
        public enum SelectionAction
        {
            ConvertSelected,
            ConvertAll,
            Cancel
        }

        private readonly ListBox _listBox;

        public int SelectedIndex
        {
            get { return _listBox.SelectedIndex; }
        }

        public SelectionAction Action { get; private set; }

        public BaseDiffSelectorWindow(string mapTitle, List<Beatmap> diffs)
        {
            this.Action = SelectionAction.Cancel;
            this.Title = "Rate Pack Detected — Select Base Difficulty";
            this.Width = 520;
            this.Height = 340;
            this.CanResize = false;
            this.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            TextBlock lblInfo = new TextBlock
            {
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                Text = string.Format(
                    "Rate variants (~98%+ similar charts with different audio) were detected in \"{0}\".\n" +
                    "Please select the base (1.0x) difficulty to convert to StepMania:",
                    mapTitle)
            };

            _listBox = new ListBox
            {
                Height = 190
            };
            _listBox.DoubleTapped += (s, e) =>
            {
                if (_listBox.SelectedIndex >= 0)
                {
                    this.Action = SelectionAction.ConvertSelected;
                    this.Close();
                }
            };

            int defaultIdx = 0;
            bool foundExplicitBase = false;
            for (int i = 0; i < diffs.Count; i++)
            {
                Beatmap b = diffs[i];
                string version = b.oMetadata.ContainsKey("Version") ? b.oMetadata["Version"] : ("Diff " + (i + 1));
                string audio = Path.GetFileName(b.audioPath ?? "");
                double bpm = (b.oTimingPoints != null && b.oTimingPoints.Count > 0 && b.oTimingPoints[0].MSPerBeat > 0)
                    ? Math.Round(60000.0 / b.oTimingPoints[0].MSPerBeat, 2)
                    : 0;
                int notes = (b.oHitObjects != null) ? b.oHitObjects.Count : 0;

                _listBox.Items.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}   [{1} BPM, {2} notes, {3}]",
                    version, bpm, notes, audio));

                if (!foundExplicitBase)
                {
                    if (Regex.IsMatch(version, @"\b1\.0+x?\b", RegexOptions.IgnoreCase) ||
                        !Regex.IsMatch(version, @"(0\.[0-9]+|1\.[1-9][0-9]*|2\.[0-9]+)x?\b|x(0\.[0-9]+|1\.[1-9][0-9]*|2\.[0-9]+)", RegexOptions.IgnoreCase))
                    {
                        defaultIdx = i;
                        if (Regex.IsMatch(version, @"\b1\.0+x?\b", RegexOptions.IgnoreCase))
                            foundExplicitBase = true;
                    }
                }
            }

            if (_listBox.Items.Count > 0)
                _listBox.SelectedIndex = defaultIdx;

            Button btnConvertBase = new Button
            {
                Content = "Convert Base Only",
                Width = 155,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            btnConvertBase.Click += (s, e) =>
            {
                if (_listBox.SelectedIndex >= 0)
                {
                    this.Action = SelectionAction.ConvertSelected;
                    this.Close();
                }
            };

            Button btnConvertAll = new Button
            {
                Content = "Convert All Separately",
                Width = 165,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            btnConvertAll.Click += (s, e) =>
            {
                this.Action = SelectionAction.ConvertAll;
                this.Close();
            };

            Button btnSkip = new Button
            {
                Content = "Skip",
                Width = 90,
                HorizontalAlignment = HorizontalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            btnSkip.Click += (s, e) =>
            {
                this.Action = SelectionAction.Cancel;
                this.Close();
            };

            StackPanel btnRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10
            };
            btnRow.Children.Add(btnConvertBase);
            btnRow.Children.Add(btnConvertAll);
            btnRow.Children.Add(btnSkip);

            StackPanel root = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 12
            };
            root.Children.Add(lblInfo);
            root.Children.Add(_listBox);
            root.Children.Add(btnRow);

            this.Content = root;
        }
    }
}
