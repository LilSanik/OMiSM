using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace OMtoSMConverter
{
    /// <summary>
    /// Modal dialog shown when an osu! mapset contains multiple audio files with ~98%+ identical
    /// charts (rates such as 0.9x, 1.0x, 1.1x, 1.2x), asking the user which difficulty is the 1.0x base.
    /// </summary>
    public class BaseDiffSelectorForm : Form
    {
        public enum SelectionAction
        {
            ConvertSelected,
            ConvertAll,
            Cancel
        }

        private readonly ListBox _listBox;
        private readonly Button _btnConvertSelected;
        private readonly Button _btnConvertAll;
        private readonly Button _btnCancel;

        public int SelectedIndex
        {
            get { return _listBox.SelectedIndex; }
        }

        public SelectionAction Action { get; private set; }

        public BaseDiffSelectorForm(string mapTitle, List<Beatmap> diffs)
        {
            this.Action = SelectionAction.Cancel;
            this.Text = "Rate Pack Detected — Select Base Difficulty";
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.StartPosition = FormStartPosition.CenterParent;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.ShowInTaskbar = false;
            this.ClientSize = new Size(500, 310);
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular);

            Label lblInfo = new Label();
            lblInfo.Location = new Point(16, 14);
            lblInfo.Size = new Size(468, 42);
            lblInfo.Text = string.Format(
                "Rate variants (~98%+ similar charts with different audio) were detected in \"{0}\".\r\n" +
                "Please select the base (1.0x) difficulty to convert to StepMania:",
                mapTitle);

            _listBox = new ListBox();
            _listBox.Location = new Point(16, 62);
            _listBox.Size = new Size(468, 190);
            _listBox.DoubleClick += delegate
            {
                if (_listBox.SelectedIndex >= 0)
                {
                    this.Action = SelectionAction.ConvertSelected;
                    this.DialogResult = DialogResult.OK;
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

            _btnConvertSelected = new Button();
            _btnConvertSelected.Location = new Point(16, 266);
            _btnConvertSelected.Size = new Size(150, 30);
            _btnConvertSelected.Text = "Convert Base Only";
            _btnConvertSelected.Click += delegate
            {
                if (_listBox.SelectedIndex >= 0)
                {
                    this.Action = SelectionAction.ConvertSelected;
                    this.DialogResult = DialogResult.OK;
                    this.Close();
                }
            };

            _btnConvertAll = new Button();
            _btnConvertAll.Location = new Point(176, 266);
            _btnConvertAll.Size = new Size(150, 30);
            _btnConvertAll.Text = "Convert All Separately";
            _btnConvertAll.Click += delegate
            {
                this.Action = SelectionAction.ConvertAll;
                this.DialogResult = DialogResult.OK;
                this.Close();
            };

            _btnCancel = new Button();
            _btnCancel.Location = new Point(394, 266);
            _btnCancel.Size = new Size(90, 30);
            _btnCancel.Text = "Skip";
            _btnCancel.Click += delegate
            {
                this.Action = SelectionAction.Cancel;
                this.DialogResult = DialogResult.Cancel;
                this.Close();
            };

            this.AcceptButton = _btnConvertSelected;
            this.CancelButton = _btnCancel;

            this.Controls.Add(lblInfo);
            this.Controls.Add(_listBox);
            this.Controls.Add(_btnConvertSelected);
            this.Controls.Add(_btnConvertAll);
            this.Controls.Add(_btnCancel);
        }
    }
}
