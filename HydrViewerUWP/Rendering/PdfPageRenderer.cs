using System;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Pdf;
using Windows.Storage.Streams;
using Windows.UI.Xaml.Media.Imaging;

namespace HydrViewerUWP.Rendering
{
    /// <summary>
    /// Renders individual pages of a PDF document into <see cref="BitmapImage"/>
    /// instances suitable for display in an <see cref="Windows.UI.Xaml.Controls.Image"/>
    /// control, at an arbitrary target width (used to implement zoom).
    /// </summary>
    /// <remarks>
    /// This uses the built-in <c>Windows.Data.Pdf</c> API, which is the native UWP
    /// PDF rendering path. The page's aspect ratio is preserved by deriving the
    /// destination height from the page's own width/height ratio.
    /// </remarks>
    public sealed class PdfPageRenderer
    {
        /// <summary>
        /// Renders <paramref name="page"/> to a bitmap whose pixel width is
        /// <paramref name="targetWidthPixels"/>. Returns <c>null</c> if the page
        /// cannot be rendered (e.g. a corrupt page), so callers can show a placeholder.
        /// </summary>
        public async Task<BitmapImage> RenderAsync(
            PdfPage page,
            uint targetWidthPixels,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (page == null)
            {
                throw new ArgumentNullException(nameof(page));
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (targetWidthPixels == 0)
            {
                targetWidthPixels = 1;
            }

            try
            {
                // Preserve the page's aspect ratio. Guard against a zero width.
                double aspect = page.Size.Width > 0
                    ? page.Size.Height / page.Size.Width
                    : 1.3333333; // fallback to portrait letter ratio

                uint targetHeightPixels = (uint)Math.Max(1, Math.Round(targetWidthPixels * aspect));

                var options = new PdfPageRenderOptions
                {
                    DestinationWidth = targetWidthPixels,
                    DestinationHeight = targetHeightPixels
                };

                using (var stream = new InMemoryRandomAccessStream())
                {
                    await page.RenderToStreamAsync(stream, options);
                    stream.Seek(0);

                    var bitmap = new BitmapImage();
                    await bitmap.SetSourceAsync(stream);
                    return bitmap;
                }
            }
            catch (OperationCanceledException)
            {
                // Propagate cancellation so the caller can distinguish it from a render failure.
                throw;
            }
            catch (Exception)
            {
                // Rendering can fail for malformed pages; surface null rather than crashing.
                return null;
            }
        }
    }
}