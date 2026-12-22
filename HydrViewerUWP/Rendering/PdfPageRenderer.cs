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

                // NOTE: the render stream is deliberately NOT disposed on success.
                // BitmapImage.SetSource decodes lazily - the image reads from this
                // stream when it is first drawn (and whenever it is re-scaled), so
                // the stream must outlive this method. Ownership transfers to the
                // returned BitmapImage, which holds an internal reference to it;
                // when the caller replaces or drops the bitmap (page turn, zoom,
                // document close) the stream becomes unreachable and its WinRT
                // finalizer releases the backing buffer. Disposing it here (the
                // old "using" block) risked blank pages from a half-decoded image.
                var stream = new InMemoryRandomAccessStream();
                try
                {
                    await page.RenderToStreamAsync(stream, options);
                    stream.Seek(0);

                    var bitmap = new BitmapImage();
                    bitmap.SetSource(stream);
                    return bitmap;
                }
                catch
                {
                    // Render or SetSource failed before the bitmap took ownership;
                    // release the partially-filled stream now instead of leaking it.
                    stream.Dispose();
                    throw;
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