using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CaptureMpg.Models;
using CaptureMpg.Services;
using Microsoft.Win32;
using DrawingColor = System.Drawing.Color;
using WpfInput = System.Windows.Input;

namespace CaptureMpg.Views;

public partial class AnnotationEditorWindow : Window
{
    private readonly Bitmap _baseBitmap;
    private readonly List<AnnotationItem> _annotations = [];
    private readonly Stack<List<AnnotationItem>> _undoStack = new();
    private readonly Stack<List<AnnotationItem>> _redoStack = new();

    private AnnotationTool _activeTool = AnnotationTool.Arrow;
    private DrawingColor _activeColor = DrawingColor.FromArgb(255, 239, 68, 68);
    private float _strokeWidth = 5f;
    private int _blurIntensity = 14;

    private bool _isDrawing;
    private PointF _startImgPoint;
    private PointF _lastImgPoint;
    private AnnotationItem? _inProgressItem;
    private AnnotationItem? _selectedItem;
    private DispatcherTimer? _toastTimer;

    public AnnotationEditorWindow(Bitmap capturedBitmap)
    {
        InitializeComponent();
        _baseBitmap = ImageRenderer.CloneAs32bppArgb(capturedBitmap);
        TxtDimensions.Text = $"Resolución: {_baseBitmap.Width} × {_baseBitmap.Height} px";
        UpdateToolControls();
        RefreshPreview();
    }

    protected override void OnClosed(EventArgs e)
    {
        _baseBitmap.Dispose();
        base.OnClosed(e);
    }

    private void ToolButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.RadioButton rb && rb.Tag is string tag &&
            Enum.TryParse<AnnotationTool>(tag, out var tool))
        {
            _activeTool = tool;
            if (tool != AnnotationTool.Select)
            {
                _selectedItem = null;
            }
            UpdateToolControls();
            RefreshPreview();
        }
    }

    private void UpdateToolControls()
    {
        bool isBlurTool = _activeTool is AnnotationTool.Blur or AnnotationTool.Pixelate;
        TxtStrengthLabel.Text = isBlurTool ? "Difuminado:" : "Grosor:";
        SliderSize.Minimum = isBlurTool ? 6 : 2;
        SliderSize.Maximum = isBlurTool ? 36 : 24;
        SliderSize.Value = isBlurTool ? _blurIntensity : _strokeWidth;
        TxtSizeValue.Text = ((int)SliderSize.Value).ToString();

        PreviewImage.Cursor = _activeTool switch
        {
            AnnotationTool.Select => WpfInput.Cursors.Hand,
            AnnotationTool.Text => WpfInput.Cursors.IBeam,
            _ => WpfInput.Cursors.Cross
        };
    }

    private void ColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.RadioButton rb && rb.Tag is string hex)
        {
            _activeColor = ColorTranslator.FromHtml(hex);
            if (_selectedItem is not null)
            {
                PushUndoState();
                _selectedItem.StrokeColor = _activeColor;
                RefreshPreview();
            }
        }
    }

    private void SliderSize_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        int val = (int)Math.Round(e.NewValue);
        TxtSizeValue.Text = val.ToString();

        if (_activeTool is AnnotationTool.Blur or AnnotationTool.Pixelate)
        {
            _blurIntensity = val;
            if (_selectedItem is BlurAnnotation blur)
            {
                blur.Intensity = val;
                RefreshPreview();
            }
        }
        else
        {
            _strokeWidth = val;
            if (_selectedItem is not null and not BlurAnnotation)
            {
                _selectedItem.StrokeWidth = val;
                RefreshPreview();
            }
        }
    }

    private void PreviewImage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var pt = ToImagePoint(e.GetPosition(PreviewImage));
        _startImgPoint = pt;
        _lastImgPoint = pt;

        if (_activeTool == AnnotationTool.Select)
        {
            _selectedItem = _annotations.LastOrDefault(a => a.HitTest(pt));
            if (_selectedItem is not null)
            {
                PushUndoState();
                _isDrawing = true;
                PreviewImage.CaptureMouse();
            }
            RefreshPreview();
            return;
        }

        if (_activeTool == AnnotationTool.Text)
        {
            var text = PromptForText();
            if (!string.IsNullOrWhiteSpace(text))
            {
                PushUndoState();
                var item = new TextAnnotation
                {
                    Position = pt,
                    Text = text,
                    FontSize = Math.Max(16f, _strokeWidth * 3.5f),
                    StrokeColor = _activeColor,
                    StrokeWidth = _strokeWidth
                };
                _annotations.Add(item);
                _selectedItem = item;
                RefreshPreview();
            }
            return;
        }

        PushUndoState();
        _isDrawing = true;
        PreviewImage.CaptureMouse();

        _inProgressItem = _activeTool switch
        {
            AnnotationTool.Arrow => new ArrowAnnotation
            {
                Start = pt,
                End = pt,
                StrokeColor = _activeColor,
                StrokeWidth = _strokeWidth
            },
            AnnotationTool.Blur => new BlurAnnotation
            {
                Region = new RectangleF(pt.X, pt.Y, 1, 1),
                IsPixelated = false,
                Intensity = _blurIntensity
            },
            AnnotationTool.Pixelate => new BlurAnnotation
            {
                Region = new RectangleF(pt.X, pt.Y, 1, 1),
                IsPixelated = true,
                Intensity = _blurIntensity
            },
            AnnotationTool.Rectangle => new RectangleAnnotation
            {
                Region = new RectangleF(pt.X, pt.Y, 1, 1),
                IsHighlight = false,
                StrokeColor = _activeColor,
                StrokeWidth = _strokeWidth
            },
            AnnotationTool.Highlight => new RectangleAnnotation
            {
                Region = new RectangleF(pt.X, pt.Y, 1, 1),
                IsHighlight = true,
                StrokeColor = _activeColor,
                StrokeWidth = _strokeWidth
            },
            AnnotationTool.Pen => new PenAnnotation
            {
                Points = [pt],
                StrokeColor = _activeColor,
                StrokeWidth = _strokeWidth
            },
            _ => null
        };

        if (_inProgressItem is not null)
        {
            _annotations.Add(_inProgressItem);
            _selectedItem = _inProgressItem;
            RefreshPreview();
        }
    }

    private void PreviewImage_MouseMove(object sender, WpfInput.MouseEventArgs e)
    {
        if (!_isDrawing) return;

        var pt = ToImagePoint(e.GetPosition(PreviewImage));

        if (_activeTool == AnnotationTool.Select && _selectedItem is not null)
        {
            _selectedItem.MoveBy(pt.X - _lastImgPoint.X, pt.Y - _lastImgPoint.Y);
            _lastImgPoint = pt;
            RefreshPreview();
            return;
        }

        if (_inProgressItem is null) return;

        switch (_inProgressItem)
        {
            case ArrowAnnotation arrow:
                arrow.End = pt;
                break;

            case BlurAnnotation blur:
                blur.Region = NormalizeRect(_startImgPoint, pt);
                break;

            case RectangleAnnotation rect:
                rect.Region = NormalizeRect(_startImgPoint, pt);
                break;

            case PenAnnotation pen:
                pen.Points.Add(pt);
                break;
        }

        RefreshPreview();
    }

    private void PreviewImage_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDrawing) return;

        _isDrawing = false;
        PreviewImage.ReleaseMouseCapture();

        if (_inProgressItem is not null)
        {
            bool tooSmall = _inProgressItem switch
            {
                ArrowAnnotation a => double.Hypot(a.End.X - a.Start.X, a.End.Y - a.Start.Y) < 6,
                BlurAnnotation b => b.Region.Width < 4 || b.Region.Height < 4,
                RectangleAnnotation r => r.Region.Width < 4 || r.Region.Height < 4,
                PenAnnotation p => p.Points.Count < 2,
                _ => false
            };

            if (tooSmall)
            {
                _annotations.Remove(_inProgressItem);
                _selectedItem = null;
                if (_undoStack.Count > 0) _undoStack.Pop();
            }
            _inProgressItem = null;
        }

        RefreshPreview();
    }

    private PointF ToImagePoint(System.Windows.Point uiPoint)
    {
        double w = PreviewImage.ActualWidth;
        double h = PreviewImage.ActualHeight;
        if (w <= 0 || h <= 0) return new PointF(0, 0);

        float x = (float)Math.Clamp(uiPoint.X * _baseBitmap.Width / w, 0, _baseBitmap.Width);
        float y = (float)Math.Clamp(uiPoint.Y * _baseBitmap.Height / h, 0, _baseBitmap.Height);
        return new PointF(x, y);
    }

    private static RectangleF NormalizeRect(PointF a, PointF b)
    {
        float x = Math.Min(a.X, b.X);
        float y = Math.Min(a.Y, b.Y);
        float w = Math.Abs(a.X - b.X);
        float h = Math.Abs(a.Y - b.Y);
        return new RectangleF(x, y, w, h);
    }

    private void RefreshPreview()
    {
        using var rendered = ImageRenderer.RenderCompositeBitmap(
            _baseBitmap,
            _annotations,
            _selectedItem?.Id,
            showEditorSelectionGuides: true);
        PreviewImage.Source = ImageRenderer.ToBitmapSource(rendered);

        BtnUndo.IsEnabled = _undoStack.Count > 0;
        BtnRedo.IsEnabled = _redoStack.Count > 0;
        BtnClear.IsEnabled = _annotations.Count > 0;
    }

    private void PushUndoState()
    {
        _undoStack.Push(_annotations.Select(a => a.Clone()).ToList());
        _redoStack.Clear();
    }

    private void BtnUndo_Click(object sender, RoutedEventArgs e)
    {
        if (_undoStack.Count == 0) return;
        _redoStack.Push(_annotations.Select(a => a.Clone()).ToList());
        var prev = _undoStack.Pop();
        _annotations.Clear();
        _annotations.AddRange(prev);
        _selectedItem = null;
        RefreshPreview();
    }

    private void BtnRedo_Click(object sender, RoutedEventArgs e)
    {
        if (_redoStack.Count == 0) return;
        _undoStack.Push(_annotations.Select(a => a.Clone()).ToList());
        var next = _redoStack.Pop();
        _annotations.Clear();
        _annotations.AddRange(next);
        _selectedItem = null;
        RefreshPreview();
    }

    private void BtnClear_Click(object sender, RoutedEventArgs e)
    {
        if (_annotations.Count == 0) return;
        PushUndoState();
        _annotations.Clear();
        _selectedItem = null;
        RefreshPreview();
    }

    private void BtnCopyPng_Click(object sender, RoutedEventArgs e)
    {
        ImageRenderer.CopyToClipboard(_baseBitmap, _annotations);
        ShowToast("¡PNG copiado al portapapeles!");
    }

    private void BtnSavePng_Click(object sender, RoutedEventArgs e)
    {
        string folder = ScreenCaptureService.GetDefaultScreenshotsFolder();
        string filePath = Path.Combine(folder, $"CaptureMpg_{DateTime.Now:yyyyMMdd_HHmmss}.png");
        ImageRenderer.ExportToPng(_baseBitmap, _annotations, filePath);
        ShowToast($"Guardado en {filePath}");
    }

    private void BtnSaveAs_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Guardar captura PNG",
            Filter = "Imagen PNG (*.png)|*.png",
            InitialDirectory = ScreenCaptureService.GetDefaultScreenshotsFolder(),
            FileName = $"CaptureMpg_{DateTime.Now:yyyyMMdd_HHmmss}.png"
        };

        if (dlg.ShowDialog(this) == true)
        {
            ImageRenderer.ExportToPng(_baseBitmap, _annotations, dlg.FileName);
            ShowToast($"Guardado en {dlg.FileName}");
        }
    }

    private void Window_KeyDown(object sender, WpfInput.KeyEventArgs e)
    {
        if (e.Key == Key.Delete && _selectedItem is not null)
        {
            PushUndoState();
            _annotations.Remove(_selectedItem);
            _selectedItem = null;
            RefreshPreview();
            e.Handled = true;
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.Z:
                    BtnUndo_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    break;
                case Key.Y:
                    BtnRedo_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    break;
                case Key.C:
                    BtnCopyPng_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    break;
                case Key.S:
                    BtnSavePng_Click(this, new RoutedEventArgs());
                    e.Handled = true;
                    break;
            }
        }
    }

    private void ShowToast(string message)
    {
        ToastText.Text = message;
        ToastBanner.Visibility = Visibility.Visible;
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastBanner.Visibility = Visibility.Collapsed;
        };
        _toastTimer.Start();
    }

    private string? PromptForText()
    {
        var dlg = new Window
        {
            Title = "Agregar texto",
            Width = 380,
            Height = 155,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            ResizeMode = ResizeMode.NoResize,
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(15, 23, 42)),
            Foreground = System.Windows.Media.Brushes.White
        };

        var stack = new StackPanel { Margin = new Thickness(16) };
        var box = new System.Windows.Controls.TextBox
        {
            FontSize = 14,
            Padding = new Thickness(8, 6, 8, 6),
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(30, 41, 59)),
            Foreground = System.Windows.Media.Brushes.White,
            BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(56, 189, 248))
        };
        var btns = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        var ok = new System.Windows.Controls.Button { Content = "Agregar", Width = 90, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        var cancel = new System.Windows.Controls.Button { Content = "Cancelar", Width = 80, IsCancel = true };
        ok.Click += (_, _) => dlg.DialogResult = true;
        btns.Children.Add(ok);
        btns.Children.Add(cancel);

        stack.Children.Add(box);
        stack.Children.Add(btns);
        dlg.Content = stack;
        dlg.Loaded += (_, _) => box.Focus();

        return dlg.ShowDialog() == true ? box.Text : null;
    }
}
