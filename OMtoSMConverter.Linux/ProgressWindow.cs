using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace OMtoSMConverter
{
    public class ProgressWindow : Window, IConversionProgress
    {
        private readonly TextBlock _lblHeader;
        private readonly TextBlock _lblStatus;
        private readonly ProgressBar _progressBar;
        private readonly TextBlock _lblCount;
        private readonly TextBlock _lblElapsed;
        private readonly TextBlock _lblRemaining;
        private readonly Button _btnCancel;
        private readonly DispatcherTimer _uiTimer;
        private readonly Stopwatch _stopwatch;

        private int _currentItem;
        private int _totalItems;
        private volatile bool _isCancelled;

        public bool IsCancelled
        {
            get { return _isCancelled; }
        }

        public ProgressWindow()
        {
            this.Title = "Converting...";
            this.Width = 480;
            this.Height = 215;
            this.CanResize = false;
            this.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            _lblHeader = new TextBlock
            {
                FontWeight = FontWeight.Bold,
                FontSize = 14,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Text = "Preparing conversion..."
            };

            _lblStatus = new TextBlock
            {
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Text = "Scanning files..."
            };

            _progressBar = new ProgressBar
            {
                Minimum = 0,
                Maximum = 1000,
                Height = 22,
                Foreground = Brushes.ForestGreen
            };

            _lblCount = new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                FontSize = 12,
                Text = "0%"
            };

            _lblElapsed = new TextBlock
            {
                FontSize = 12,
                Text = "Elapsed Time: 00:00:00"
            };

            _lblRemaining = new TextBlock
            {
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Right,
                Text = "Remaining Time: Calculating..."
            };

            Grid timeGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,*")
            };
            Grid.SetColumn(_lblElapsed, 0);
            Grid.SetColumn(_lblRemaining, 1);
            timeGrid.Children.Add(_lblElapsed);
            timeGrid.Children.Add(_lblRemaining);

            _btnCancel = new Button
            {
                Content = "Cancel",
                Width = 90,
                HorizontalAlignment = HorizontalAlignment.Right,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            _btnCancel.Click += (s, e) =>
            {
                _isCancelled = true;
                _btnCancel.IsEnabled = false;
                _btnCancel.Content = "Cancelling...";
                _lblStatus.Text = "Cancelling conversion...";
            };

            StackPanel root = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 8
            };
            root.Children.Add(_lblHeader);
            root.Children.Add(_lblStatus);
            root.Children.Add(_progressBar);
            root.Children.Add(_lblCount);
            root.Children.Add(timeGrid);
            root.Children.Add(_btnCancel);

            this.Content = root;

            _stopwatch = new Stopwatch();
            _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _uiTimer.Tick += (s, e) => UpdateTimeLabels();
            _uiTimer.Start();

            this.Closing += (s, e) =>
            {
                if (_uiTimer.IsEnabled)
                    _isCancelled = true;
                _uiTimer.Stop();
            };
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
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.InvokeAsync(() => ResetForNewTask(taskName, totalItems)).Wait();
                return;
            }

            _currentItem = 0;
            _totalItems = Math.Max(1, totalItems);
            _stopwatch.Restart();

            this.Title = "Converting: " + taskName;
            _lblHeader.Text = taskName;
            _lblStatus.Text = "Starting conversion...";
            _progressBar.Value = 0;
            _lblCount.Text = string.Format("0 / {0} (0%)", _totalItems);
            _lblElapsed.Text = "Elapsed Time: 00:00:00";
            _lblRemaining.Text = "Remaining Time: Calculating...";
        }

        public void ReportProgress(int currentItem, int totalItems, string statusText)
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(() => ReportProgress(currentItem, totalItems, statusText));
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
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(() => ReportPhase(statusText));
                return;
            }

            _lblStatus.Text = statusText ?? "";
            UpdateTimeLabels();
        }

        public void CompleteAndClose()
        {
            if (!Dispatcher.UIThread.CheckAccess())
            {
                Dispatcher.UIThread.Post(CompleteAndClose);
                return;
            }

            _uiTimer.Stop();
            _stopwatch.Stop();
            this.Close();
        }
    }
}
