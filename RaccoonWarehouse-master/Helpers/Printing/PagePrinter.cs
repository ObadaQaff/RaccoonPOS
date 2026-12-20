using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using System.IO;
using System.Printing;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Xps.Packaging;

namespace RaccoonWarehouse.Helpers.Printing
{
    /// <summary>
    /// Renders and prints QuestPDF documents inside the app (no external PDF reader needed).
    /// </summary>
    public static class PagePrinter
    {
        /// <summary>PNG bytes of every page; safe to call from a background thread.</summary>
        public static IReadOnlyList<byte[]> RenderPages(IDocument document, int dpi)
            => document.GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = dpi }).ToList();

        public static BitmapImage ToBitmap(byte[] png)
        {
            var bitmap = new BitmapImage();
            using var stream = new MemoryStream(png);
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }

        /// <summary>Shows the Windows print dialog and prints. Returns false when the user cancels.</summary>
        public static bool Print(IDocument document, string jobName, bool landscape)
        {
            var dialog = new PrintDialog();
            if (landscape)
                dialog.PrintTicket.PageOrientation = PageOrientation.Landscape;
            if (dialog.ShowDialog() != true)
                return false;

            var path = Path.Combine(Path.GetTempPath(), $"print_{Guid.NewGuid():N}.xps");
            try
            {
                // Vector output (sharp text); falls back to page images if XPS is not available.
                document.GenerateXps(path);
                using var xps = new XpsDocument(path, FileAccess.Read);
                dialog.PrintDocument(xps.GetFixedDocumentSequence().DocumentPaginator, jobName);
            }
            catch (Exception) when (!File.Exists(path) || new FileInfo(path).Length == 0)
            {
                PrintImages(dialog, document, jobName);
            }
            finally
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { /* temp file, ignore */ }
            }

            return true;
        }

        private static void PrintImages(PrintDialog dialog, IDocument document, string jobName)
        {
            var width = dialog.PrintableAreaWidth;
            var height = dialog.PrintableAreaHeight;
            var fixedDocument = new FixedDocument();
            foreach (var png in RenderPages(document, 200))
            {
                var page = new FixedPage { Width = width, Height = height };
                page.Children.Add(new System.Windows.Controls.Image
                {
                    Source = ToBitmap(png),
                    Width = width,
                    Height = height,
                    Stretch = Stretch.Uniform
                });
                var content = new PageContent();
                ((IAddChild)content).AddChild(page);
                fixedDocument.Pages.Add(content);
            }

            dialog.PrintDocument(fixedDocument.DocumentPaginator, jobName);
        }
    }
}
