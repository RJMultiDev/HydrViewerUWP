using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Graphics.Display;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using HydrViewerUWP.Rendering;

namespace HydrViewerUWP
{
    /// <summary>
    /// The main PDF viewer page. Reproduces the core EdgeHTML-era Edge PDF
    /// experience: continuous scrolling, fit-to-width / fit-to-page, zoom,
    /// page navigation, a thumbnail sidebar, rotation, light/dark themes and a
    /// presentation (chrome-free) mode.
    /// </summary>
    public sealed partial class MainPage : Page
    {
        private const double MinZoom = 0.25;
        private const double MaxZoom = 4.0;
        private const double ZoomStep = 1.25;
        private const int VisibleBufferPages = 2;
        private const double PageGap = 8;
        private const double LayoutPadding = 32;

        private enum FitMode { Width, Page }

        private PdfDocument _document;
        private readonly PdfPageRenderer _renderer = new PdfPageRenderer();
        private readonly List<PageView> _pages = new List<PageView>();

        private double _zoom = 1.0;
        private FitMode _fitMode = FitMode.Width;
        private int _rotationDegrees;
        private bool _thumbnailsVisible;
        private bool _presentationMode;
        private bool _thumbnailsRendered;
        private double _renderScale = 1.0;
        private int _currentPageIndex;

        private CancellationTokenSource _renderCts;
        private CancellationTokenSource _scheduleCts;
        private bool _isRenderingVisible;
        private bool _scrollDirty;
        private bool _pageNumberBoxFocused;
        private bool _isDarkTheme;

        /// <summary>Per-page view state (layout + cached bitmaps + thumbnail).</summary>
        private sealed class PageView
        {
            public int Index;
            public Border Container;
            public Image Image;
            public RotateTransform Rotation;
            public double Aspect;            // height / width (unrotated)
            public double DisplayWidth;      // current layout width (DIP)
            public double DisplayHeight;     // current layout height (DIP)
            public BitmapImage Bitmap;       // cached full render
            public uint RenderedWidthPixels; // pixel width the cache was made at
            public bool IsRendering;
            public Border ThumbContainer;
            public Image ThumbImage;
        }

        public MainPage()
        {
            this.InitializeComponent();
            PageNumberBox.GotFocus += PageNumberBox_GotFocus;
            UpdateRenderScale();
            UpdateZoomLabel();
        }

        private void PageNumberBox_GotFocus(object sender, RoutedEventArgs e)
        {
            _pageNumberBoxFocused = true;
        }

        // The App forwards launch arguments (a file path or URI) here so a PDF can
        // be opened immediately on launch. Best-effort; failures are ignored.
        protected override void OnNavigatedTo(Windows.UI.Xaml.Navigation.NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            var arg = e.Parameter as string;
            if (!string.IsNullOrWhiteSpace(arg))
            {
                _ = TryOpenFromArgumentAsync(arg);
            }
        }

        // ---------------------------------------------------------------------
        // Opening documents
        // ---------------------------------------------------------------------

        private async void OpenButton_Click(object sender, RoutedEventArgs e)
        {
            await OpenPdfAsync();
        }

        private async Task OpenPdfAsync()
        {
            var openPicker = new FileOpenPicker
            {
                ViewMode = PickerViewMode.List,
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary
            };
            openPicker.FileTypeFilter.Add(".pdf");

            var file = await openPicker.PickSingleFileAsync();
            if (file != null)
            {
                await LoadFromStorageFileAsync(file);
            }
        }

        private async Task LoadFromStorageFileAsync(StorageFile file)
        {
            LoadingBar.Visibility = Visibility.Visible;
            try
            {
                var doc = await PdfDocument.OpenFromStorageFileAsync(file);
                await InitializeDocumentAsync(doc, file.Name);
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Could not open the PDF: " + ex.Message);
            }
            finally
            {
                LoadingBar.Visibility = Visibility.Collapsed;
            }
        }

        private async Task TryOpenFromArgumentAsync(string arg)
        {
            try
            {
                if (arg.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                    arg.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    await LoadFromUrlAsync(arg);
                }
                else
                {
                    var file = await StorageFile.GetFileFromPathAsync(arg);
                    await LoadFromStorageFileAsync(file);
                }
            }
            catch
            {
                // Launch-argument opening is best-effort; ignore failures.
            }
        }

        private async Task LoadFromUrlAsync(string url)
        {
            LoadingBar.Visibility = Visibility.Visible;
            try
            {
                using (var client = new System.Net.Http.HttpClient())
                {
                    var bytes = await client.GetByteArrayAsync(url);
                    using (var stream = new InMemoryRandomAccessStream())
                    {
                        var writer = new DataWriter(stream);
                        writer.WriteBytes(bytes);
                        await writer.StoreAsync();
                        writer.DetachStream();
                        stream.Seek(0);

                        var doc = await PdfDocument.OpenFromStreamAsync(stream);
                        await InitializeDocumentAsync(doc, System.IO.Path.GetFileName(url.Split('?')[0]));
                    }
                }
            }
            catch (Exception ex)
            {
                await ShowErrorAsync("Could not download the PDF: " + ex.Message);
            }
            finally
            {
                LoadingBar.Visibility = Visibility.Collapsed;
            }
        }

        // ---------------------------------------------------------------------
        // Document initialization
        // ---------------------------------------------------------------------

        private async Task InitializeDocumentAsync(PdfDocument doc, string title)
        {
            _renderCts?.Cancel();
            _renderCts = new CancellationTokenSource();

            _document = doc;
            _pages.Clear();
            PagesPanel.Children.Clear();
            ThumbList.Children.Clear();
            _thumbnailsRendered = false;

            _zoom = 1.0;
            _fitMode = FitMode.Width;
            _rotationDegrees = 0;
            UpdateZoomLabel();

            TitleText.Text = title;
            PageCountText.Text = "/ " + doc.PageCount.ToString();
            PageNumberBox.Text = "1";
            _currentPageIndex = 0;

            EmptyState.Visibility = Visibility.Collapsed;

            // Build a placeholder + read each page's aspect ratio so the scroll
            // extent is correct before any page has been rendered.
            for (uint i = 0; i < doc.PageCount; i++)
            {
                double aspect = 1.4142; // default: A4 portrait
                try
                {
                    var page = await doc.GetPageAsync(i);
                    if (page != null && page.Size.Width > 0)
                    {
                        aspect = page.Size.Height / page.Size.Width;
                    }
                }
                catch
                {
                    // Keep the default aspect for this page.
                }

                var pv = new PageView { Index = (int)i, Aspect = aspect };

                pv.Container = new Border
                {
                    Background = new SolidColorBrush(Colors.White),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x22, 0, 0, 0)),
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(0, 0, 0, PageGap),
                    HorizontalAlignment = HorizontalAlignment.Center
                };

                pv.Image = new Image
                {
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                pv.Rotation = new RotateTransform { Angle = 0 };
                pv.Image.RenderTransform = pv.Rotation;
                pv.Container.Child = pv.Image;

                PagesPanel.Children.Add(pv.Container);
                _pages.Add(pv);
            }

            RelayoutPages();
            ScheduleRenderVisible();
        }

        // ---------------------------------------------------------------------
        // Layout
        // ---------------------------------------------------------------------

        private void RelayoutPages()
        {
            if (_pages.Count == 0)
            {
                return;
            }

            double availableWidth = PageScroller.ActualWidth;
            double availableHeight = PageScroller.ActualHeight;
            if (availableWidth <= 0 || availableHeight <= 0)
            {
                return; // Wait for the first layout pass; SizeChanged will re-trigger.
            }

            availableWidth = Math.Max(50, availableWidth - LayoutPadding);
            availableHeight = Math.Max(50, availableHeight - LayoutPadding);

            bool rotated = (_rotationDegrees % 180) != 0;

            foreach (var pv in _pages)
            {
                double w;
                if (_fitMode == FitMode.Width)
                {
                    w = availableWidth;
                }
                else
                {
                    // Fit the whole page inside the viewport.
                    w = Math.Min(availableWidth, availableHeight / pv.Aspect);
                }

                w = Math.Max(20, w * _zoom);
                double h = w * pv.Aspect;

                pv.DisplayWidth = w;
                pv.DisplayHeight = h;

                if (rotated)
                {
                    pv.Container.Width = h;
                    pv.Container.Height = w;
                }
                else
                {
                    pv.Container.Width = w;
                    pv.Container.Height = h;
                }

                pv.Image.Width = w;
                pv.Image.Height = h;
                pv.Rotation.Angle = _rotationDegrees;
                pv.Rotation.CenterX = w / 2;
                pv.Rotation.CenterY = h / 2;
            }
        }

        private uint ComputeTargetPixelWidth(PageView pv)
        {
            double px = pv.DisplayWidth * _renderScale;
            return (uint)Math.Max(1, Math.Round(px));
        }

        private void UpdateRenderScale()
        {
            try
            {
                var info = DisplayInformation.GetForCurrentView();
                if (info != null && info.LogicalDpi > 0)
                {
                    _renderScale = info.LogicalDpi / 96.0;
                }
            }
            catch
            {
                _renderScale = 1.0;
            }
        }

        // ---------------------------------------------------------------------
        // Rendering
        // ---------------------------------------------------------------------

        private void ScheduleRenderVisible()
        {
            _scheduleCts?.Cancel();
            var cts = new CancellationTokenSource();
            _scheduleCts = cts;
            _ = RenderVisibleDelayedAsync(cts.Token);
        }

        private async Task RenderVisibleDelayedAsync(CancellationToken token)
        {
            try
            {
                await Task.Delay(100, token);
                await RenderVisiblePagesAsync();
            }
            catch (TaskCanceledException)
            {
            }
        }

        private async Task RenderVisiblePagesAsync()
        {
            if (_document == null || _pages.Count == 0)
            {
                return;
            }

            if (_isRenderingVisible)
            {
                _scrollDirty = true;
                return;
            }

            _isRenderingVisible = true;
            try
            {
                do
                {
                    _scrollDirty = false;
                    int first, last;
                    ComputeVisibleRange(out first, out last);
                    for (int i = first; i <= last; i++)
                    {
                        await EnsurePageRenderedAsync(i);
                    }
                }
                while (_scrollDirty);
            }
            finally
            {
                _isRenderingVisible = false;
            }
        }

        private async Task EnsurePageRenderedAsync(int index)
        {
            if (_document == null || index < 0 || index >= _pages.Count)
            {
                return;
            }

            var pv = _pages[index];
            if (pv.DisplayWidth <= 0)
            {
                return; // Not laid out yet.
            }

            uint targetWidth = ComputeTargetPixelWidth(pv);

            // Reuse a close-enough cached render.
            if (pv.Bitmap != null &&
                Math.Abs((double)pv.RenderedWidthPixels - targetWidth) <= targetWidth * 0.2)
            {
                if (pv.Image.Source == null)
                {
                    pv.Image.Source = pv.Bitmap;
                }
                return;
            }

            if (pv.IsRendering)
            {
                return;
            }

            pv.IsRendering = true;
            try
            {
                var token = _renderCts != null ? _renderCts.Token : CancellationToken.None;
                var page = await _document.GetPageAsync((uint)index);
                var bmp = await _renderer.RenderAsync(page, targetWidth, token);
                if (bmp != null)
                {
                    pv.Bitmap = bmp;
                    pv.RenderedWidthPixels = targetWidth;
                    pv.Image.Source = bmp;
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
                // Leave the white placeholder; the page may be corrupt.
            }
            finally
            {
                pv.IsRendering = false;
            }
        }

        private void ComputeVisibleRange(out int first, out int last)
        {
            first = 0;
            last = -1;

            double offset = PageScroller.VerticalOffset;
            double viewportHeight = PageScroller.ActualHeight;
            if (viewportHeight <= 0)
            {
                viewportHeight = 800;
            }

            double cumulative = 0;
            for (int i = 0; i < _pages.Count; i++)
            {
                double h = _pages[i].DisplayHeight;
                double top = cumulative;
                double bottom = cumulative + h;

                if (last == -1 && bottom > offset)
                {
                    first = i;
                }

                if (top < offset + viewportHeight)
                {
                    last = i;
                }
                else
                {
                    break;
                }

                cumulative = bottom + PageGap;
            }

            if (last == -1)
            {
                last = first;
            }

            first = Math.Max(0, first - VisibleBufferPages);
            last = Math.Min(_pages.Count - 1, last + VisibleBufferPages);
        }

        private void UpdateCurrentPageIndicator()
        {
            if (_pages.Count == 0)
            {
                return;
            }

            int first, last;
            ComputeVisibleRange(out first, out last);
            if (first >= 0 && first < _pages.Count)
            {
                _currentPageIndex = first;
                if (!_pageNumberBoxFocused)
                {
                    PageNumberBox.Text = (first + 1).ToString();
                }
            }
        }

        // ---------------------------------------------------------------------
        // Navigation
        // ---------------------------------------------------------------------

        private void GoToPage(int index)
        {
            if (_pages.Count == 0)
            {
                return;
            }

            index = Math.Max(0, Math.Min(_pages.Count - 1, index));

            double offset = 0;
            for (int i = 0; i < index; i++)
            {
                offset += _pages[i].DisplayHeight + PageGap;
            }

            PageScroller.ChangeView(null, offset, null);
            _currentPageIndex = index;
            PageNumberBox.Text = (index + 1).ToString();

            _ = EnsurePageRenderedAsync(index);
        }

        private void PrevPageButton_Click(object sender, RoutedEventArgs e) => GoToPage(_currentPageIndex - 1);
        private void NextPageButton_Click(object sender, RoutedEventArgs e) => GoToPage(_currentPageIndex + 1);

        private void PageNumberBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                CommitPageNumber();
                e.Handled = true;
            }
        }

        private void PageNumberBox_LostFocus(object sender, RoutedEventArgs e)
        {
            _pageNumberBoxFocused = false;
            CommitPageNumber();
        }

        private void CommitPageNumber()
        {
            int value;
            if (int.TryParse(PageNumberBox.Text, out value))
            {
                GoToPage(value - 1);
            }
            else
            {
                PageNumberBox.Text = (_currentPageIndex + 1).ToString();
            }
        }

        // ---------------------------------------------------------------------
        // Zoom / fit / rotate
        // ---------------------------------------------------------------------

        private async void ZoomInButton_Click(object sender, RoutedEventArgs e) => await ApplyZoom(_zoom * ZoomStep);
        private async void ZoomOutButton_Click(object sender, RoutedEventArgs e) => await ApplyZoom(_zoom / ZoomStep);

        private async Task ApplyZoom(double zoom)
        {
            _zoom = Math.Max(MinZoom, Math.Min(MaxZoom, zoom));
            UpdateZoomLabel();
            RelayoutPages();
            await RenderVisiblePagesAsync();
        }

        private void UpdateZoomLabel()
        {
            ZoomText.Text = ((int)Math.Round(_zoom * 100)).ToString() + "%";
        }

        private void HideFitFlyout()
        {
            var flyout = FlyoutBase.GetAttachedFlyout(FitButton) as Flyout;
            flyout?.Hide();
        }

        private async void FitWidthButton_Click(object sender, RoutedEventArgs e)
        {
            HideFitFlyout();
            _fitMode = FitMode.Width;
            _zoom = 1.0;
            UpdateZoomLabel();
            RelayoutPages();
            await RenderVisiblePagesAsync();
        }

        private async void FitPageButton_Click(object sender, RoutedEventArgs e)
        {
            HideFitFlyout();
            _fitMode = FitMode.Page;
            _zoom = 1.0;
            UpdateZoomLabel();
            RelayoutPages();
            await RenderVisiblePagesAsync();
        }

        private void RotateButton_Click(object sender, RoutedEventArgs e) => RotatePage();

        private void RotatePage()
        {
            _rotationDegrees = (_rotationDegrees + 90) % 360;
            RelayoutPages();
        }

        // ---------------------------------------------------------------------
        // Thumbnails
        // ---------------------------------------------------------------------

        private void ThumbsButton_Click(object sender, RoutedEventArgs e) => ToggleThumbnails();

        private void ToggleThumbnails()
        {
            _thumbnailsVisible = !_thumbnailsVisible;
            if (_thumbnailsVisible)
            {
                ThumbPanelBorder.Visibility = Visibility.Visible;
                ThumbColumn.Width = new GridLength(200);
                _ = EnsureThumbnailsRenderedAsync();
            }
            else
            {
                ThumbColumn.Width = new GridLength(0);
                ThumbPanelBorder.Visibility = Visibility.Collapsed;
            }
        }

        private async Task EnsureThumbnailsRenderedAsync()
        {
            if (_thumbnailsRendered || _document == null)
            {
                return;
            }
            _thumbnailsRendered = true;

            foreach (var pv in _pages)
            {
                if (pv.ThumbImage != null)
                {
                    continue;
                }

                var thumbBorder = new Border
                {
                    Width = 168,
                    Height = 120,
                    Background = new SolidColorBrush(Colors.White),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0, 0, 0)),
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(0, 0, 0, 8),
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                var thumbImage = new Image { Stretch = Stretch.Uniform };
                thumbBorder.Child = thumbImage;

                int idx = pv.Index;
                thumbBorder.Tapped += (s, args) => GoToPage(idx);

                ThumbList.Children.Add(thumbBorder);
                pv.ThumbContainer = thumbBorder;
                pv.ThumbImage = thumbImage;

                try
                {
                    var page = await _document.GetPageAsync((uint)idx);
                    var bmp = await _renderer.RenderAsync(page, 336, CancellationToken.None);
                    if (bmp != null)
                    {
                        thumbImage.Source = bmp;
                        thumbBorder.Height = Math.Max(40, 168 * pv.Aspect);
                    }
                }
                catch
                {
                    // Ignore thumbnail failures.
                }
            }
        }

        // ---------------------------------------------------------------------
        // Theme / presentation
        // ---------------------------------------------------------------------

        private void ThemeButton_Click(object sender, RoutedEventArgs e)
        {
            _isDarkTheme = !_isDarkTheme;
            this.RequestedTheme = _isDarkTheme ? ElementTheme.Dark : ElementTheme.Light;
        }

        private void FullscreenButton_Click(object sender, RoutedEventArgs e) => TogglePresentation();

        private void TogglePresentation()
        {
            _presentationMode = !_presentationMode;
            if (_presentationMode)
            {
                if (_thumbnailsVisible)
                {
                    ToggleThumbnails();
                }
                TopBar.Visibility = Visibility.Collapsed;
            }
            else
            {
                TopBar.Visibility = Visibility.Visible;
            }
        }

        // ---------------------------------------------------------------------
        // Scrolling
        // ---------------------------------------------------------------------

        private void PageScroller_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
        {
            UpdateCurrentPageIndicator();
            _ = RenderVisiblePagesAsync();
        }

        // ---------------------------------------------------------------------
        // Keyboard
        // ---------------------------------------------------------------------

        private static bool IsCtrlPressed()
        {
            var coreWindow = Window.Current != null ? Window.Current.CoreWindow : null;
            if (coreWindow == null)
            {
                return false;
            }
            return (coreWindow.GetKeyState(Windows.System.VirtualKey.Control) & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;
        }

        private void Page_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            // Don't hijack keys while the user is typing a page number.
            if (e.OriginalSource is TextBox)
            {
                return;
            }

            var key = e.Key;

            if (IsCtrlPressed())
            {
                switch (key)
                {
                    case Windows.System.VirtualKey.O:
                        _ = OpenPdfAsync();
                        e.Handled = true;
                        return;
                    case Windows.System.VirtualKey.Add:
                        _ = ApplyZoom(_zoom * ZoomStep);
                        e.Handled = true;
                        return;
                    case Windows.System.VirtualKey.Subtract:
                        _ = ApplyZoom(_zoom / ZoomStep);
                        e.Handled = true;
                        return;
                }
            }

            switch (key)
            {
                case Windows.System.VirtualKey.PageUp:
                    GoToPage(_currentPageIndex - 1);
                    e.Handled = true;
                    break;
                case Windows.System.VirtualKey.PageDown:
                    GoToPage(_currentPageIndex + 1);
                    e.Handled = true;
                    break;
                case Windows.System.VirtualKey.Home:
                    GoToPage(0);
                    e.Handled = true;
                    break;
                case Windows.System.VirtualKey.End:
                    GoToPage(_pages.Count - 1);
                    e.Handled = true;
                    break;
                case Windows.System.VirtualKey.F11:
                    TogglePresentation();
                    e.Handled = true;
                    break;
                case Windows.System.VirtualKey.Escape:
                    if (_presentationMode)
                    {
                        TogglePresentation();
                        e.Handled = true;
                    }
                    break;
                case Windows.System.VirtualKey.T:
                    ToggleThumbnails();
                    e.Handled = true;
                    break;
                case Windows.System.VirtualKey.R:
                    RotatePage();
                    e.Handled = true;
                    break;
            }
        }

        // ---------------------------------------------------------------------
        // Drag & drop
        // ---------------------------------------------------------------------

        private void Page_DragOver(object sender, DragEventArgs e)
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                e.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
            }
            else
            {
                e.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.None;
            }
        }

        private async void Page_Drop(object sender, DragEventArgs e)
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                return;
            }

            var deferral = e.GetDeferral();
            try
            {
                var items = await e.DataView.GetStorageItemsAsync();
                var file = items.OfType<StorageFile>()
                                .FirstOrDefault(f => f.FileType.Equals(".pdf", StringComparison.OrdinalIgnoreCase));
                if (file != null)
                {
                    await LoadFromStorageFileAsync(file);
                }
                else
                {
                    await ShowErrorAsync("Please drop a PDF file.");
                }
            }
            catch (Exception ex)
            {
                await ShowErrorAsync(ex.Message);
            }
            finally
            {
                deferral.Complete();
            }
        }

        // ---------------------------------------------------------------------
        // Misc
        // ---------------------------------------------------------------------

        private async Task ShowErrorAsync(string message)
        {
            var dialog = new MessageDialog(message, "Hydr Viewer");
            await dialog.ShowAsync();
        }
    }
}