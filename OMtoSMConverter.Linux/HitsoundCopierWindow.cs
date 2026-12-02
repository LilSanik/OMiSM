using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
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
        private readonly TextBlock _lblStatus;

        public HitsoundCopierWindow()
        {
            this.Title = "Hitsound Copier";
            this.Width = 480;
            this.Height = 290;
            this.CanResize = false;
            this.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            _lblSource = new TextBlock { Text = "Drop or click to select Source .osu", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Border srcBox = new Border
            {
                Height = 56,
                BorderBrush = Brushes.Gray,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Child = _lblSource,
                Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            DragDrop.SetAllowDrop(srcBox, true);
            srcBox.AddHandler(DragDrop.DragOverEvent, (s, e) =>
            {
                e.DragEffects = (e.Data.Contains(DataFormats.Files) || e.Data.Contains("text/uri-list")) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
            srcBox.AddHandler(DragDrop.DropEvent, (s, e) =>
            {
                e.Handled = true;
                var files = e.Data.GetFiles();
                if (files == null) return;
                string p = files.Select(f => f.TryGetLocalPath()).FirstOrDefault(x => !string.IsNullOrEmpty(x) && x.EndsWith(".osu", StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(p))
                {
                    _sourcePath = p;
                    _lblSource.Text = Path.GetFileName(p);
                }
            }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
            srcBox.PointerPressed += async (s, e) =>
            {
                if (this.StorageProvider == null) return;
                var files = await this.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Select Source .osu",
                    AllowMultiple = false,
                    FileTypeFilter = new[] { new FilePickerFileType("osu! beatmap") { Patterns = new[] { "*.osu" } } }
                });
                if (files != null && files.Count > 0)
                {
                    string p = files[0].TryGetLocalPath();
                    if (!string.IsNullOrEmpty(p))
                    {
                        _sourcePath = p;
                        _lblSource.Text = Path.GetFileName(p);
                    }
                }
            };

            _lblDest = new TextBlock { Text = "Drop or click to select Destination .osu", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            Border dstBox = new Border
            {
                Height = 56,
                BorderBrush = Brushes.Gray,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Child = _lblDest,
                Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            DragDrop.SetAllowDrop(dstBox, true);
            dstBox.AddHandler(DragDrop.DragOverEvent, (s, e) =>
            {
                e.DragEffects = (e.Data.Contains(DataFormats.Files) || e.Data.Contains("text/uri-list")) ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
            dstBox.AddHandler(DragDrop.DropEvent, (s, e) =>
            {
                e.Handled = true;
                var files = e.Data.GetFiles();
                if (files == null) return;
                string p = files.Select(f => f.TryGetLocalPath()).FirstOrDefault(x => !string.IsNullOrEmpty(x) && x.EndsWith(".osu", StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(p))
                {
                    _destPath = p;
                    _lblDest.Text = Path.GetFileName(p);
                }
            }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
            dstBox.PointerPressed += async (s, e) =>
            {
                if (this.StorageProvider == null) return;
                var files = await this.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Select Destination .osu",
                    AllowMultiple = false,
                    FileTypeFilter = new[] { new FilePickerFileType("osu! beatmap") { Patterns = new[] { "*.osu" } } }
                });
                if (files != null && files.Count > 0)
                {
                    string p = files[0].TryGetLocalPath();
                    if (!string.IsNullOrEmpty(p))
                    {
                        _destPath = p;
                        _lblDest.Text = Path.GetFileName(p);
                    }
                }
            };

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
                    _lblStatus.Text = "Please select both .osu files first.";
                    return;
                }
                try
                {
                    string folder = Path.GetDirectoryName(_destPath) ?? ".";
                    Beatmap srcMap = Beatmap.getRawOsuFile(_sourcePath);
                    Beatmap dstMap = Beatmap.getRawOsuFile(_destPath);
                    dstMap.backup(folder);
                    dstMap.copyHS(srcMap);
                    dstMap.writeOut(folder);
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
                Spacing = 12
            };
            root.Children.Add(srcBox);
            root.Children.Add(dstBox);
            root.Children.Add(_lblStatus);
            root.Children.Add(btnCopy);

            this.Content = root;
        }
    }
}
