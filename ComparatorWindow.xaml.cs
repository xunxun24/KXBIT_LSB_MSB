using System;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using FypKarls.Core;
using OpenCvSharp;
using OpenCvSharp.WpfExtensions;

namespace FypKarls
{
    public partial class ComparatorWindow : System.Windows.Window
    {
        private PixelEngine? _originalEngine;
        private PixelEngine? _stegoEngine;
        private PixelEngine? _diffEngine;
        
        public ComparatorWindow()
        {
            InitializeComponent();
        }

        private void BtnLoadOriginal_Click(object sender, RoutedEventArgs e)
        {
            string? file = LoadFile("Select Original Image");
            if (file != null)
            {
                TxtOriginalPath.Text = file;
                _originalEngine = BmpHandler.LoadFromFile(file);
            }
        }

        private void BtnLoadStego_Click(object sender, RoutedEventArgs e)
        {
            string? file = LoadFile("Select Stego Image");
            if (file != null)
            {
                TxtStegoPath.Text = file;
                _stegoEngine = BmpHandler.LoadFromFile(file);
            }
        }

        private string? LoadFile(string title)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog
            {
                Filter = "Image Files|*.bmp;*.png;*.jpg",
                Title = title
            };
            if (openFileDialog.ShowDialog() == true)
            {
                return openFileDialog.FileName;
            }
            return null;
        }

        private void BtnCompare_Click(object sender, RoutedEventArgs e)
        {
            if (_originalEngine == null || _stegoEngine == null)
            {
                MessageBox.Show("Please load both Original and Stego images first.");
                return;
            }

            if (_originalEngine.Width != _stegoEngine.Width || _originalEngine.Height != _stegoEngine.Height)
            {
                MessageBox.Show("Images must have the exact same dimensions to compare!");
                return;
            }

            TxtPreviewPlaceholder.Visibility = Visibility.Collapsed;
            
            // Create Diff Engine
            _diffEngine = new PixelEngine(_originalEngine.Width, _originalEngine.Height);
            
            for (int y = 0; y < _originalEngine.Height; y++)
            {
                for (int x = 0; x < _originalEngine.Width; x++)
                {
                    Pixel32 orig = _originalEngine.GetPixel(x, y);
                    Pixel32 stego = _stegoEngine.GetPixel(x, y);

                    if (orig.Equals(stego))
                    {
                        // Unchanged: Grayscale context
                        byte gray = (byte)(0.299 * orig.R + 0.587 * orig.G + 0.114 * orig.B);
                        // Dim it to 50% so highlights pop out
                        gray = (byte)(gray * 0.5);
                        _diffEngine.SetPixel(x, y, new Pixel32(gray, gray, gray, 255));
                    }
                    else
                    {
                        // Modified: Highlight in bright red, keep original luminance for shape
                        // Or just pure neon red
                        _diffEngine.SetPixel(x, y, new Pixel32(255, 0, 0, 255));
                    }
                }
            }

            using Mat mat = BmpHandler.PixelEngineToMat(_diffEngine);
            using Mat bgr = new Mat();
            Cv2.CvtColor(mat, bgr, ColorConversionCodes.BGRA2BGR);
            ImgDiff.Source = bgr.ToWriteableBitmap();
        }

        private void ImgDiff_MouseMove(object sender, MouseEventArgs e)
        {
            if (_originalEngine == null || _stegoEngine == null || _diffEngine == null) return;
            if (ImgDiff.Source == null) return;

            // Calculate exact pixel coordinate considering Uniform Stretch letterboxing
            System.Windows.Point position = e.GetPosition(ImgDiff);
            
            double imageAspect = (double)_originalEngine.Width / _originalEngine.Height;
            double controlAspect = ImgDiff.ActualWidth / ImgDiff.ActualHeight;
            
            double displayWidth, displayHeight;
            double offsetX = 0, offsetY = 0;

            if (imageAspect > controlAspect)
            {
                // Letterboxed top and bottom
                displayWidth = ImgDiff.ActualWidth;
                displayHeight = displayWidth / imageAspect;
                offsetY = (ImgDiff.ActualHeight - displayHeight) / 2;
            }
            else
            {
                // Pillarboxed left and right
                displayHeight = ImgDiff.ActualHeight;
                displayWidth = displayHeight * imageAspect;
                offsetX = (ImgDiff.ActualWidth - displayWidth) / 2;
            }

            // Adjust position for letterbox offsets
            double adjX = position.X - offsetX;
            double adjY = position.Y - offsetY;

            // Check if cursor is actually over the image and not the letterbox bounds
            if (adjX < 0 || adjX >= displayWidth || adjY < 0 || adjY >= displayHeight)
            {
                TxtCoord.Text = "X: - , Y: -";
                TxtOriginalPixel.Text = "-";
                TxtStegoPixel.Text = "-";
                TxtDelta.Text = "-";
                return;
            }

            // Scale to actual image pixels
            int pixelX = (int)((adjX / displayWidth) * _originalEngine.Width);
            int pixelY = (int)((adjY / displayHeight) * _originalEngine.Height);

            // Clamp to avoid edge-case crashes
            pixelX = Math.Max(0, Math.Min(pixelX, _originalEngine.Width - 1));
            pixelY = Math.Max(0, Math.Min(pixelY, _originalEngine.Height - 1));

            // Display Info
            TxtCoord.Text = $"X: {pixelX}, Y: {pixelY}";

            Pixel32 orig = _originalEngine.GetPixel(pixelX, pixelY);
            Pixel32 stego = _stegoEngine.GetPixel(pixelX, pixelY);

            TxtOriginalPixel.Text = $"R:{orig.R,-3} G:{orig.G,-3} B:{orig.B,-3} A:{orig.A,-3}";
            TxtStegoPixel.Text = $"R:{stego.R,-3} G:{stego.G,-3} B:{stego.B,-3} A:{stego.A,-3}";

            if (orig.Equals(stego))
            {
                TxtDelta.Text = "Unchanged";
                TxtDelta.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(148, 163, 184)); // gray
            }
            else
            {
                int dr = stego.R - orig.R;
                int dg = stego.G - orig.G;
                int db = stego.B - orig.B;
                
                string formatDelta(int d) => d == 0 ? "0" : (d > 0 ? $"+{d}" : $"{d}");
                
                TxtDelta.Text = $"ΔR:{formatDelta(dr),-3} ΔG:{formatDelta(dg),-3} ΔB:{formatDelta(db),-3}";
                TxtDelta.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(248, 113, 113)); // red
            }
        }
    }
}
