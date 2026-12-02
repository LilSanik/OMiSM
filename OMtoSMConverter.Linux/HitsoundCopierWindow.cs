using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace OMtoSMConverter
{
    public class HitsoundCopierWindow : Window
    {
        private string _sourcePath = "";
        private string _destPath = "";
        private readonly TextBlock _lblSource;
        private readonly TextBlock _lblDest;
        private readonly CheckBox _chkStoryboard;
        private readonly TextBlock _lblStatus;

        public HitsoundCopierWindow()
        {
            this.Title = "Hitsound Copier";
            this.Width = 460;
            this.Height = 290;
            this.CanResize = false;
            this.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            _lblSource = new TextBlock { Text = "Drop Source .osu here", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Border srcBox = new Border
            {
                Height = 56,
                BorderBrush = Brushes.Gray,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Child = _lblSource,
                Background = Brushes.Transparent
            };
            DragDrop.SetAllowDrop(srcBox, true);
            srcBox.AddHandler(DragDrop.DragOverEvent, (s, e) =>
            {
                e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None;
            });
            srcBox.AddHandler(DragDrop.DropEvent, (s, e) =>
            {
                var files = e.Data.GetFiles();
                if (files == null) return;
                string p = files.Select(f => f.TryGetLocalPath()).FirstOrDefault(x => !string.IsNullOrEmpty(x) && x.EndsWith(".osu", StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(p))
                {
                    _sourcePath = p;
                    _lblSource.Text = Path.GetFileName(p);
                }
            });

            _lblDest = new TextBlock { Text = "Drop Destination .osu here", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Border dstBox = new Border
            {
                Height = 56,
                BorderBrush = Brushes.Gray,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Child = _lblDest,
                Background = Brushes.Transparent
            };
            DragDrop.SetAllowDrop(dstBox, true);
            dstBox.AddHandler(DragDrop.DragOverEvent, (s, e) =>
            {
                e.DragEffects = e.Data.Contains(DataFormats.Files) ? DragDropEffects.Copy : DragDropEffects.None;
            });
            dstBox.AddHandler(DragDrop.DropEvent, (s, e) =>
            {
                var files = e.Data.GetFiles();
                if (files == null) return;
                string p = files.Select(f => f.TryGetLocalPath()).FirstOrDefault(x => !string.IsNullOrEmpty(x) && x.EndsWith(".osu", StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(p))
                {
                    _destPath = p;
                    _lblDest.Text = Path.GetFileName(p);
                }
            });

            _chkStoryboard = new CheckBox { Content = "Copy unused hitsounds to Storyboard" };
            _lblStatus = new TextBlock { Text = "", Foreground = Brushes.DarkGreen };

            Button btnCopy = new Button
            {
                Content = "Copy Hitsounds",
                Width = 140,
                HorizontalAlignment = HorizontalAlignment.Right,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            btnCopy.Click += (s, e) =>
            {
                if (!File.Exists(_sourcePath) || !File.Exists(_destPath))
                {
                    _lblStatus.Text = "Please drop both .osu files first.";
                    return;
                }
                try
                {
                    Beatmap srcMap = Beatmap.getRawOsuFile(_sourcePath);
                    Beatmap dstMap = Beatmap.getRawOsuFile(_destPath);
                    dstMap.copyHS(srcMap, _chkStoryboard.IsChecked == true);
                    dstMap.writeOut(Path.GetDirectoryName(_destPath));
                    _lblStatus.Text = "Hitsounds copied successfully!";
                }
                catch (Exception ex)
                {
                    _lblStatus.Text = "Error: " + ex.Message;
                }
            };

            StackPanel root = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 10
            };
            root.Children.Add(srcBox);
            root.Children.Add(dstBox);
            root.Children.Add(_chkStoryboard);
            root.Children.Add(_lblStatus);
            root.Children.Add(btnCopy);

            this.Content = root;
        }
    }
}
