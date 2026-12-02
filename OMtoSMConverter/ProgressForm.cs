using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace OMtoSMConverter
{
    /// <summary>
    /// Audacity-style progress dialog displaying a green progress bar, current action status,
    /// elapsed time, and estimated remaining time. Resets cleanly for each pack/chart in a batch.
    /// </summary>
    public class ProgressForm : Form, IConversionProgress
    {
        private readonly Label _lblHeader;
        private readonly Label _lblStatus;
        private readonly ProgressBar _progressBar;
        private readonly Label _lblCount;
        private readonly Label _lblElapsed;
        private readonly Label _lblRemaining;
        private readonly Button _btnCancel;
        private readonly Timer _uiTimer;
        private readonly Stopwatch _stopwatch;

        private int _currentItem;
        private int _totalItems;
        private volatile bool _isCancelled;

        public bool IsCancelled
        {
            get { return _isCancelled; }
        }

        public ProgressForm()
        {
            this.Text = "Converting...";
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.StartPosition = FormStartPosition.CenterParent;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.ShowInTaskbar = false;
            this.ClientSize = new Size(460, 195);
            this.Font = new Font("Segoe UI", 9F, FontStyle.Regular);

            _lblHeader = new Label();
            _lblHeader.Location = new Point(16, 14);
            _lblHeader.Size = new Size(428, 22);
            _lblHeader.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            _lblHeader.AutoEllipsis = true;
            _lblHeader.Text = "Preparing conversion...";

            _lblStatus = new Label();
            _lblStatus.Location = new Point(16, 40);
            _lblStatus.Size = new Size(428, 20);
            _lblStatus.AutoEllipsis = true;
            _lblStatus.Text = "Scanning files...";

            _progressBar = new ProgressBar();
            _progressBar.Location = new Point(16, 68);
            _progressBar.Size = new Size(428, 24);
            _progressBar.Minimum = 0;
            _progressBar.Maximum = 1000;
            _progressBar.Style = ProgressBarStyle.Continuous;

            _lblCount = new Label();
            _lblCount.Location = new Point(16, 98);
            _lblCount.Size = new Size(428, 18);
            _lblCount.TextAlign = ContentAlignment.MiddleRight;
            _lblCount.Text = "0%";

            _lblElapsed = new Label();
            _lblElapsed.Location = new Point(16, 122);
            _lblElapsed.Size = new Size(210, 20);
            _lblElapsed.Text = "Elapsed Time: 00:00:00";

            _lblRemaining = new Label();
            _lblRemaining.Location = new Point(234, 122);
            _lblRemaining.Size = new Size(210, 20);
            _lblRemaining.TextAlign = ContentAlignment.MiddleRight;
            _lblRemaining.Text = "Remaining Time: Calculating...";

            _btnCancel = new Button();
            _btnCancel.Location = new Point(359, 154);
            _btnCancel.Size = new Size(85, 28);
            _btnCancel.Text = "Cancel";
            _btnCancel.Click += OnCancelClick;

            this.Controls.Add(_lblHeader);
            this.Controls.Add(_lblStatus);
            this.Controls.Add(_progressBar);
            this.Controls.Add(_lblCount);
            this.Controls.Add(_lblElapsed);
            this.Controls.Add(_lblRemaining);
            this.Controls.Add(_btnCancel);

            _stopwatch = new Stopwatch();
            _uiTimer = new Timer();
            _uiTimer.Interval = 200;
            _uiTimer.Tick += OnTimerTick;
            _uiTimer.Start();

            this.FormClosing += OnFormClosing;
        }

        private void OnCancelClick(object sender, EventArgs e)
        {
            _isCancelled = true;
            _btnCancel.Enabled = false;
            _btnCancel.Text = "Cancelling...";
            _lblStatus.Text = "Cancelling conversion...";
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && _uiTimer.Enabled)
            {
                _isCancelled = true;
            }
            _uiTimer.Stop();
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            UpdateTimeLabels();
        }

        private void UpdateTimeLabels()
        {
            TimeSpan elapsed = _stopwatch.Elapsed;
            _lblElapsed.Text = "Elapsed Time: " + FormatTime(elapsed);

            if (_currentItem > 0 && _totalItems > 0 && _currentItem < _totalItems && elapsed.TotalSeconds >= 0.3)
            {
                double fraction = (double)_currentItem / _totalItems;
                double totalEstSec = elapsed.TotalSeconds / fraction;
                double remSec = Math.Max(0.0, totalEstSec - elapsed.TotalSeconds);
                _lblRemaining.Text = "Remaining Time: " + FormatTime(TimeSpan.FromSeconds(remSec));
            }
            else if (_currentItem >= _totalItems && _totalItems > 0)
            {
                _lblRemaining.Text = "Remaining Time: 00:00:00";
            }
            else
            {
                _lblRemaining.Text = "Remaining Time: Calculating...";
            }
        }

        private static string FormatTime(TimeSpan ts)
        {
            return string.Format("{0:D2}:{1:D2}:{2:D2}", (int)ts.TotalHours, ts.Minutes, ts.Seconds);
        }

        public void ResetForNewTask(string taskName, int totalItems)
        {
            if (this.IsDisposed) return;
            if (this.InvokeRequired)
            {
                this.Invoke(new Action<string, int>(ResetForNewTask), taskName, totalItems);
                return;
            }

            _currentItem = 0;
            _totalItems = Math.Max(1, totalItems);
            _stopwatch.Restart();

            this.Text = "Converting: " + taskName;
            _lblHeader.Text = taskName;
            _lblStatus.Text = "Starting conversion...";
            _progressBar.Value = 0;
            _lblCount.Text = string.Format("0 / {0} (0%)", _totalItems);
            _lblElapsed.Text = "Elapsed Time: 00:00:00";
            _lblRemaining.Text = "Remaining Time: Calculating...";
        }

        public void ReportProgress(int currentItem, int totalItems, string statusText)
        {
            if (this.IsDisposed) return;
            if (this.InvokeRequired)
            {
                this.BeginInvoke(new Action<int, int, string>(ReportProgress), currentItem, totalItems, statusText);
                return;
            }

            _currentItem = currentItem;
            _totalItems = Math.Max(1, totalItems);

            int permille = (int)Math.Round(((double)_currentItem / _totalItems) * 1000.0);
            if (permille < 0) permille = 0;
            if (permille > 1000) permille = 1000;

            _progressBar.Value = permille;
            _lblStatus.Text = statusText ?? "";
            int pct = (int)Math.Round(((double)_currentItem / _totalItems) * 100.0);
            _lblCount.Text = string.Format("{0} / {1} ({2}%)", _currentItem, _totalItems, pct);
            UpdateTimeLabels();
        }

        public void ReportPhase(string statusText)
        {
            if (this.IsDisposed) return;
            if (this.InvokeRequired)
            {
                this.BeginInvoke(new Action<string>(ReportPhase), statusText);
                return;
            }

            _lblStatus.Text = statusText ?? "";
            UpdateTimeLabels();
        }

        public void CompleteAndClose()
        {
            if (this.IsDisposed) return;
            if (this.InvokeRequired)
            {
                this.BeginInvoke(new Action(CompleteAndClose));
                return;
            }

            _uiTimer.Stop();
            _stopwatch.Stop();
            this.Close();
        }
    }
}
