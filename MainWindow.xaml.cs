using System;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using FypKarls.Core;
using FypKarls.Roi;
using FypKarls.Workflows;
using FypKarls.Video;
using OpenCvSharp;
using OpenCvSharp.WpfExtensions;

namespace FypKarls
{
    public partial class MainWindow : System.Windows.Window
    {
        private string _currentFilePath = string.Empty;
        private bool _isVideo = false;
        private PixelEngine? _currentImageEngine;
        
        private bool _isDragging = false;
        private System.Windows.Point _dragStartPoint;
        private System.Windows.Rect _selectedImageRect;

        public MainWindow()
        {
            InitializeComponent();
        }

        private void BtnLoad_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog openFileDialog = new OpenFileDialog
            {
                Filter = "Media Files|*.bmp;*.png;*.jpg;*.avi;*.mp4|Image Files|*.bmp;*.png;*.jpg|Video Files|*.avi;*.mp4",
                Title = "Select an Image or Video"
            };

            if (openFileDialog.ShowDialog() == true)
            {
                _currentFilePath = openFileDialog.FileName;
                TxtSourcePath.Text = _currentFilePath;
                
                string ext = Path.GetExtension(_currentFilePath).ToLower();
                _isVideo = ext == ".avi" || ext == ".mp4";

                try
                {
                    if (!_isVideo)
                    {
                        _currentImageEngine = BmpHandler.LoadFromFile(_currentFilePath);
                        using Mat mat = BmpHandler.PixelEngineToMat(_currentImageEngine);
                        // Ensure it's BGR for WriteableBitmap
                        using Mat bgr = new Mat();
                        Cv2.CvtColor(mat, bgr, ColorConversionCodes.BGRA2BGR);
                        ImgPreview.Source = bgr.ToWriteableBitmap();
                        TxtStatus.Text = "Image loaded successfully.";
                    }
                    else
                    {
                        _currentImageEngine = null;
                        // Just show a placeholder or first frame for video
                        using var capture = new VideoCapture(_currentFilePath);
                        using Mat frame = new Mat();
                        if (capture.Read(frame) && !frame.Empty())
                        {
                            ImgPreview.Source = frame.ToWriteableBitmap();
                            TxtStatus.Text = "Video loaded. Previewing first frame.";
                        }
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Error loading file: {ex.Message}");
                }
            }
        }

        private RoiMask GetRoiMask(PixelEngine engine)
        {
            if (CmbRoiType.SelectedIndex == 0) // AI Detection
            {
                string modelPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Models", "yolov8n-seg.onnx");
                // If model is missing in bin, fallback to the project source directory for this prototype
                if (!File.Exists(modelPath))
                {
                    modelPath = Path.Combine(Directory.GetParent(AppDomain.CurrentDomain.BaseDirectory)!.Parent!.Parent!.Parent!.FullName, "Models", "yolov8n-seg.onnx");
                }
                
                using var generator = new YoloRoiGenerator(modelPath);
                return generator.GenerateMask(engine);
            }
            else if (CmbRoiType.SelectedIndex == 2) // Manual Drag Selection
            {
                if (_selectedImageRect.Width <= 0 || _selectedImageRect.Height <= 0)
                {
                    throw new InvalidOperationException("Please draw a valid ROI rectangle on the image first by dragging your mouse over it.");
                }
                
                return ManualRoiGenerator.FromRectangle(
                    engine.Width, engine.Height,
                    (int)_selectedImageRect.X, (int)_selectedImageRect.Y,
                    (int)_selectedImageRect.Width, (int)_selectedImageRect.Height);
            }
            else // Full Image
            {
                var mask = new RoiMask(engine.Width, engine.Height);
                mask.SetAll(true);
                return mask;
            }
        }

        private void BtnPreviewRoi_Click(object sender, RoutedEventArgs e)
        {
            if (_currentImageEngine == null)
            {
                MessageBox.Show("Please load an image first to preview the ROI.");
                return;
            }

            try
            {
                TxtStatus.Text = "Generating AI ROI Preview... Please wait.";
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                    System.Windows.Threading.DispatcherPriority.Background,
                    new Action(delegate { }));

                RoiMask mask = GetRoiMask(_currentImageEngine);
                
                // Clone the image for preview so we don't modify the real engine
                PixelEngine previewEngine = _currentImageEngine.Clone();
                for (int y = 0; y < previewEngine.Height; y++)
                {
                    for (int x = 0; x < previewEngine.Width; x++)
                    {
                        if (mask[x, y])
                        {
                            Pixel32 p = previewEngine.GetPixel(x, y);
                            // Blend with semi-transparent green tint for visibility
                            p.R = (byte)(p.R * 0.5);
                            p.G = (byte)(Math.Min(255, p.G * 0.5 + 128));
                            p.B = (byte)(p.B * 0.5);
                            previewEngine.SetPixel(x, y, p);
                        }
                    }
                }

                using Mat mat = BmpHandler.PixelEngineToMat(previewEngine);
                using Mat bgr = new Mat();
                Cv2.CvtColor(mat, bgr, ColorConversionCodes.BGRA2BGR);
                ImgPreview.Source = bgr.ToWriteableBitmap();
                
                TxtStatus.Text = "ROI Preview generated. Green areas mark the active Region of Interest.";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error previewing ROI: {ex.Message}");
                TxtStatus.Text = "Error during ROI preview.";
            }
        }

        private void BtnEmbed_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_currentFilePath))
            {
                MessageBox.Show("Please load an image or video first.");
                return;
            }

            string password = TxtPassword.Text;
            string payload = TxtPayload.Text;
            if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(payload))
            {
                MessageBox.Show("Password and Payload cannot be empty.");
                return;
            }

            SaveFileDialog saveFileDialog = new SaveFileDialog
            {
                Title = "Save Stego Media"
            };

            try
            {
                TxtStatus.Text = "Processing... Please wait.";
                // Force UI update
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                    System.Windows.Threading.DispatcherPriority.Background,
                    new Action(delegate { }));

                if (!_isVideo && _currentImageEngine != null)
                {
                    saveFileDialog.Filter = "BMP Image|*.bmp|PNG Image|*.png";
                    if (saveFileDialog.ShowDialog() == true)
                    {
                        RoiMask mask = GetRoiMask(_currentImageEngine);
                        var result = EmbedWorkflow.Execute(_currentImageEngine, mask, password, payload);
                        
                        if (result.Success)
                        {
                            BmpHandler.SaveToFile(_currentImageEngine, saveFileDialog.FileName);
                            mask.SaveToFile(saveFileDialog.FileName + ".mask");
                            TxtStatus.Text = $"Embedding successful! Capacity used: {result.PayloadSize}/{result.AvailableCapacity} bytes.";
                        }
                        else
                        {
                            MessageBox.Show($"Embedding failed: {result.ErrorMessage}");
                            TxtStatus.Text = "Embedding failed.";
                        }
                    }
                }
                else if (_isVideo)
                {
                    saveFileDialog.Filter = "AVI Video|*.avi";
                    if (saveFileDialog.ShowDialog() == true)
                    {
                        var processor = new VideoProcessor();
                        
                        // Grab first frame to determine ROI
                        using var capture = new VideoCapture(_currentFilePath);
                        using Mat frame = new Mat();
                        capture.Read(frame);
                        PixelEngine pe = BmpHandler.MatToPixelEngine(frame);
                        RoiMask mask = GetRoiMask(pe);

                        processor.ProcessVideo(_currentFilePath, saveFileDialog.FileName, password, payload, mask);
                        mask.SaveToFile(saveFileDialog.FileName + ".mask");
                        TxtStatus.Text = "Video steganography completed! Saved as uncompressed AVI.";
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error during embedding: {ex.Message}");
                TxtStatus.Text = "Error during embedding.";
            }
        }

        private void BtnExtract_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_currentFilePath))
            {
                MessageBox.Show("Please load a stego image first.");
                return;
            }

            string password = TxtPassword.Text;

            try
            {
                TxtStatus.Text = "Extracting... Please wait.";
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                    System.Windows.Threading.DispatcherPriority.Background,
                    new Action(delegate { }));

                if (!_isVideo && _currentImageEngine != null)
                {
                    RoiMask? mask = null;
                    string maskPath = _currentFilePath + ".mask";
                    if (File.Exists(maskPath))
                    {
                        mask = RoiMask.LoadFromFile(maskPath);
                    }

                    var result = ExtractWorkflow.Execute(_currentImageEngine, mask, password);
                    
                    if (result.Success)
                    {
                        TxtPayload.Text = result.Message;
                        string detectedStr = result.DetectedRoi != null
                            ? $" [Auto-detected ROI: {result.DetectedRoi.Type} ({result.DetectedRoi.Width}x{result.DetectedRoi.Height})]"
                            : "";
                        TxtStatus.Text = $"Extraction successful! Integrity verified.{detectedStr}";
                    }
                    else
                    {
                        MessageBox.Show($"Extraction failed: {result.ErrorMessage}");
                        TxtStatus.Text = "Extraction failed.";
                    }
                }
                else
                {
                    MessageBox.Show("Extraction from video is not fully wired in this MVP UI yet.");
                    TxtStatus.Text = "Ready.";
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error during extraction: {ex.Message}");
                TxtStatus.Text = "Error during extraction.";
            }
        }

        private void BtnOpenInspector_Click(object sender, RoutedEventArgs e)
        {
            var inspector = new ComparatorWindow();
            inspector.Show();
        }

        private void CmbRoiType_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (RoiCanvas != null)
            {
                RoiCanvas.Visibility = CmbRoiType.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
                if (CmbRoiType.SelectedIndex != 2 && SelectionRect != null)
                {
                    SelectionRect.Visibility = Visibility.Collapsed;
                }
            }
        }

        private void RoiCanvas_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (_currentImageEngine == null || CmbRoiType.SelectedIndex != 2) return;
            
            _isDragging = true;
            _dragStartPoint = e.GetPosition(RoiCanvas);
            
            System.Windows.Controls.Canvas.SetLeft(SelectionRect, _dragStartPoint.X);
            System.Windows.Controls.Canvas.SetTop(SelectionRect, _dragStartPoint.Y);
            SelectionRect.Width = 0;
            SelectionRect.Height = 0;
            SelectionRect.Visibility = Visibility.Visible;
            
            RoiCanvas.CaptureMouse();
        }

        private void RoiCanvas_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (!_isDragging) return;
            
            var currentPos = e.GetPosition(RoiCanvas);
            
            double x = Math.Min(currentPos.X, _dragStartPoint.X);
            double y = Math.Min(currentPos.Y, _dragStartPoint.Y);
            double w = Math.Abs(currentPos.X - _dragStartPoint.X);
            double h = Math.Abs(currentPos.Y - _dragStartPoint.Y);
            
            System.Windows.Controls.Canvas.SetLeft(SelectionRect, x);
            System.Windows.Controls.Canvas.SetTop(SelectionRect, y);
            SelectionRect.Width = w;
            SelectionRect.Height = h;
        }

        private void RoiCanvas_MouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (!_isDragging) return;
            _isDragging = false;
            RoiCanvas.ReleaseMouseCapture();
            
            if (_currentImageEngine == null) return;

            // Map UI coordinates to actual Image coordinates
            double imageAspect = (double)_currentImageEngine.Width / _currentImageEngine.Height;
            
            // Use RoiCanvas actual dimensions as the container reference
            double containerWidth = RoiCanvas.ActualWidth;
            double containerHeight = RoiCanvas.ActualHeight;
            
            if (containerWidth <= 0 || containerHeight <= 0)
            {
                // Safety fallback if Canvas dimensions aren't ready
                containerWidth = ImgPreview.ActualWidth;
                containerHeight = ImgPreview.ActualHeight;
            }

            double controlAspect = containerWidth / containerHeight;
            
            double displayWidth, displayHeight;
            double offsetX = 0, offsetY = 0;

            if (imageAspect > controlAspect)
            {
                displayWidth = containerWidth;
                displayHeight = displayWidth / imageAspect;
                offsetY = (containerHeight - displayHeight) / 2;
            }
            else
            {
                displayHeight = containerHeight;
                displayWidth = displayHeight * imageAspect;
                offsetX = (containerWidth - displayWidth) / 2;
            }

            double rectLeft = System.Windows.Controls.Canvas.GetLeft(SelectionRect) - offsetX;
            double rectTop = System.Windows.Controls.Canvas.GetTop(SelectionRect) - offsetY;
            double rectWidth = SelectionRect.Width;
            double rectHeight = SelectionRect.Height;

            // Scale to true pixel dimensions (can be negative or oversize if drawn over letterbox area)
            int unscaledX = (int)((rectLeft / displayWidth) * _currentImageEngine.Width);
            int unscaledY = (int)((rectTop / displayHeight) * _currentImageEngine.Height);
            int unscaledW = (int)((rectWidth / displayWidth) * _currentImageEngine.Width);
            int unscaledH = (int)((rectHeight / displayHeight) * _currentImageEngine.Height);

            // Calculate absolute bounds of the unscaled rectangle
            int rectRight = unscaledX + unscaledW;
            int rectBottom = unscaledY + unscaledH;

            // Use intersection to cleanly crop the box without shifting its origin
            int pixelX = Math.Max(0, unscaledX);
            int pixelY = Math.Max(0, unscaledY);
            int pixelRight = Math.Min(_currentImageEngine.Width, rectRight);
            int pixelBottom = Math.Min(_currentImageEngine.Height, rectBottom);

            int pixelW = pixelRight - pixelX;
            int pixelH = pixelBottom - pixelY;

            if (pixelW > 0 && pixelH > 0)
            {
                _selectedImageRect = new System.Windows.Rect(pixelX, pixelY, pixelW, pixelH);
                TxtStatus.Text = $"Manual ROI Selected: {pixelW}x{pixelH} pixels at ({pixelX}, {pixelY}).";
            }
            else
            {
                SelectionRect.Visibility = Visibility.Collapsed;
                _selectedImageRect = new System.Windows.Rect(0,0,0,0);
                TxtStatus.Text = "Selection is outside the image bounds.";
            }
        }
    }
}
