using GuestGate.Api.Models;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf.IO;
using System.Globalization;

namespace GuestGate.Api.Services
{
    public interface IConsentPdfWriter
    {
        string CreateDownloadPath(ConsentRequest request);
        byte[] Build(ConsentRequest request);
    }

    // Fills in the hotel's registration card (templates/consent-template.pdf). The card
    // already carries the Arabic and English terms, so only the times, the print date
    // and the guest's signature are written on top of it, at fixed places.
    // The PDF is never stored on disk: CreateDownloadPath only mints the URL kept in
    // ConsentRequest.PdfPath, and the /consents/{fileName} endpoint regenerates the
    // document from the database row on every download.
    public class ConsentPdfWriter : IConsentPdfWriter
    {
        private static readonly Lazy<byte[]> Template = new(() =>
            File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "templates", "consent-template.pdf")));

        static ConsentPdfWriter()
        {
            // Arial for the filled-in values comes from the Windows font folder.
            GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        }

        public string CreateDownloadPath(ConsentRequest request)
        {
            return $"/consents/consent-{request.Id}-{DateTime.UtcNow:yyyyMMddHHmmss}.pdf";
        }

        public byte[] Build(ConsentRequest request) => BuildPdf(request);

        private static byte[] BuildPdf(ConsentRequest request)
        {
            using var document = PdfReader.Open(new MemoryStream(Template.Value), PdfDocumentOpenMode.Modify);
            using (var gfx = XGraphics.FromPdfPage(document.Pages[0], XGraphicsPdfPageOptions.Append))
            {
                var font = new XFont("Arial", 10, XFontStyleEx.Regular);
                var smallFont = new XFont("Arial", 9, XFontStyleEx.Regular);

                // SignedAt is stored in UTC; the card shows the hotel's local time.
                var printedAt = DateTime.SpecifyKind(request.SignedAt ?? DateTime.UtcNow, DateTimeKind.Utc).ToLocalTime();
                DrawLeft(gfx, smallFont, "Print Date/Time:", 30, 77);
                DrawLeft(gfx, smallFont, printedAt.ToString("MM/dd/yyyy  hh:mm tt", CultureInfo.InvariantCulture).ToLowerInvariant(), 30, 89);

                // Arrival time in the table, then the blank after "Check in at" in the
                // English terms and after "تم تسجيل الدخول الساعة" in the Arabic terms.
                DrawLeft(gfx, font, request.CheckInTime, 204, 132);
                DrawLeft(gfx, smallFont, request.CheckInTime, 90, 426);
                DrawLeft(gfx, smallFont, request.CheckInTime, 475, 428);

                DrawSignature(gfx, TryReadDataUrlImage(request.SignatureImageDataUrl), new XRect(360, 720, 190, 45));
            }

            using var output = new MemoryStream();
            document.Save(output);
            return output.ToArray();
        }

        private static void DrawLeft(XGraphics gfx, XFont font, string? text, double x, double y)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            gfx.DrawString(text.Trim(), font, XBrushes.Black, new XRect(x, y, 200, 14), XStringFormats.TopLeft);
        }

        // Scaled to fit the box above the "Guest Signature" line, keeping its proportions.
        private static void DrawSignature(XGraphics gfx, byte[] imageBytes, XRect box)
        {
            if (imageBytes.Length == 0) return;

            using var image = TryLoadImage(imageBytes);
            if (image is null) return;

            var scale = Math.Min(box.Width / image.PixelWidth, box.Height / image.PixelHeight);
            var width = image.PixelWidth * scale;
            var height = image.PixelHeight * scale;
            gfx.DrawImage(image, box.X + (box.Width - width) / 2, box.Y + (box.Height - height) / 2, width, height);
        }

        // A stored image PDFsharp cannot read (e.g. a truncated legacy upload) must not
        // break the download: the card is produced without the signature instead.
        private static XImage? TryLoadImage(byte[] imageBytes)
        {
            try { return XImage.FromStream(new MemoryStream(imageBytes)); }
            catch (InvalidOperationException) { return null; }
        }

        private static byte[] TryReadDataUrlImage(string? dataUrl)
        {
            if (string.IsNullOrWhiteSpace(dataUrl)) return Array.Empty<byte>();
            var comma = dataUrl.IndexOf(',');
            var raw = comma >= 0 ? dataUrl[(comma + 1)..] : dataUrl;
            try { return Convert.FromBase64String(raw); }
            catch { return Array.Empty<byte>(); }
        }
    }
}
