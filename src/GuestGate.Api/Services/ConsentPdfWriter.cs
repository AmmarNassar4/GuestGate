using GuestGate.Api.Data;
using GuestGate.Api.Models;
using Microsoft.EntityFrameworkCore;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf.IO;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace GuestGate.Api.Services
{
    public interface IConsentPdfWriter
    {
        string CreateDownloadPath(ConsentRequest request);
        Task<byte[]> BuildAsync(ConsentRequest request, CancellationToken cancellationToken = default);
        // Pins the active card and its layout on a consent that is being signed.
        Task AttachActiveTemplateAsync(ConsentRequest request, CancellationToken cancellationToken = default);
    }

    // Fills in the hotel's registration card. The card already carries the Arabic and
    // English terms, so only the values listed in its layout (times, print date, guest
    // details) and the guest's signature are written on top of it. Cards and layouts are
    // managed from /admin; consents signed before that use the bundled card with
    // DefaultLayout.
    // The PDF is never stored on disk: CreateDownloadPath only mints the URL kept in
    // ConsentRequest.PdfPath, and the /consents/{fileName} endpoint regenerates the
    // document from the database row on every download.
    public class ConsentPdfWriter : IConsentPdfWriter
    {
        public const string BundledFileName = "consent-template.pdf";

        private static readonly Lazy<byte[]> BundledTemplate = new(() =>
            File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "templates", BundledFileName)));

        // Template PDFs never change after upload, so they can be cached by id.
        private static readonly ConcurrentDictionary<int, byte[]> TemplateCache = new();

        public static readonly JsonSerializerOptions LayoutJson = new(JsonSerializerDefaults.Web);

        public static readonly IReadOnlyList<ConsentPdfField> Fields = new ConsentPdfField[]
        {
            new("checkInTime", "Check-in time", "14:00"),
            new("printDateTime", "Print date/time", "11/02/2026  09:30 am"),
            new("guestName", "Guest name", "محمد أحمد"),
            new("identityNumber", "ID / passport number", "1234567890"),
            new("consentId", "Consent number", "123"),
            new("kiosk", "Kiosk", "1"),
            new("text", "Fixed text", "")
        };

        private readonly AppDb _db;

        static ConsentPdfWriter()
        {
            // Arial for the filled-in values comes from the Windows font folder.
            GlobalFontSettings.UseWindowsFontsUnderWindows = true;
        }

        public ConsentPdfWriter(AppDb db)
        {
            _db = db;
        }

        public string CreateDownloadPath(ConsentRequest request)
        {
            return $"/consents/consent-{request.Id}-{DateTime.UtcNow:yyyyMMddHHmmss}.pdf";
        }

        public async Task<byte[]> BuildAsync(ConsentRequest request, CancellationToken cancellationToken = default)
        {
            var template = request.TemplateId is int id
                ? await GetTemplatePdfAsync(_db, id, cancellationToken) ?? BundledTemplate.Value
                : BundledTemplate.Value;
            var layout = ParseLayout(request.TemplateLayoutJson) ?? DefaultLayout();
            return Render(template, layout, ValuesFor(request), TryReadDataUrlImage(request.SignatureImageDataUrl));
        }

        public async Task AttachActiveTemplateAsync(ConsentRequest request, CancellationToken cancellationToken = default)
        {
            var active = await _db.ConsentPdfTemplates.AsNoTracking()
                .Where(x => x.IsActive && !x.IsArchived)
                .Select(x => new { x.Id, x.LayoutJson })
                .FirstOrDefaultAsync(cancellationToken);
            if (active is null) return;

            request.TemplateId = active.Id;
            request.TemplateLayoutJson = active.LayoutJson;
        }

        public static async Task<byte[]?> GetTemplatePdfAsync(AppDb db, int id, CancellationToken cancellationToken)
        {
            if (TemplateCache.TryGetValue(id, out var cached)) return cached;
            var bytes = await db.ConsentPdfTemplates.AsNoTracking()
                .Where(x => x.Id == id)
                .Select(x => x.PdfBytes)
                .FirstOrDefaultAsync(cancellationToken);
            if (bytes is not null) TemplateCache[id] = bytes;
            return bytes;
        }

        public static void ForgetTemplate(int id) => TemplateCache.TryRemove(id, out _);

        // First start with the template table: register the bundled card as the active
        // template, with the positions it has always used.
        public static async Task EnsureSeededAsync(AppDb db)
        {
            if (await db.ConsentPdfTemplates.AnyAsync()) return;

            var path = Path.Combine(AppContext.BaseDirectory, "templates", BundledFileName);
            if (!File.Exists(path)) return;

            var bytes = await File.ReadAllBytesAsync(path);
            db.ConsentPdfTemplates.Add(new ConsentPdfTemplate
            {
                Name = "Registration card",
                FileName = BundledFileName,
                PdfBytes = bytes,
                LayoutJson = JsonSerializer.Serialize(DefaultLayout(), LayoutJson),
                PageCount = ReadPageSizes(bytes).Count,
                IsActive = true
            });
            await db.SaveChangesAsync();
        }

        // Positions on the bundled Ramada card: print date/time top-left, arrival time in
        // the table, then the blanks after "Check in at" (English terms) and after
        // "تم تسجيل الدخول الساعة" (Arabic terms), and the box above "Guest Signature".
        public static ConsentPdfLayout DefaultLayout() => new()
        {
            Texts =
            {
                new() { Field = "text", Text = "Print Date/Time:", X = 30, Y = 77, FontSize = 9 },
                new() { Field = "printDateTime", X = 30, Y = 89, FontSize = 9 },
                new() { Field = "checkInTime", X = 204, Y = 132, FontSize = 10 },
                new() { Field = "checkInTime", X = 90, Y = 426, FontSize = 9 },
                new() { Field = "checkInTime", X = 475, Y = 428, FontSize = 9 }
            },
            Signature = new() { X = 360, Y = 720, Width = 190, Height = 45 }
        };

        public static ConsentPdfLayout? ParseLayout(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JsonSerializer.Deserialize<ConsentPdfLayout>(json, LayoutJson); }
            catch (JsonException) { return null; }
        }

        // Page sizes in points; throws when the bytes are not a PDF that can be filled in.
        public static IReadOnlyList<(double Width, double Height)> ReadPageSizes(byte[] pdf)
        {
            using var document = PdfReader.Open(new MemoryStream(pdf), PdfDocumentOpenMode.Modify);
            return document.Pages.Cast<PdfSharp.Pdf.PdfPage>().Select(p => (p.Width.Point, p.Height.Point)).ToList();
        }

        public static string? ValidateLayout(ConsentPdfLayout? layout, IReadOnlyList<(double Width, double Height)> pages)
        {
            if (layout is null) return "Layout is required.";
            if (layout.Texts.Count > 100) return "A layout can hold at most 100 values.";

            foreach (var t in layout.Texts)
            {
                if (Fields.All(f => f.Key != t.Field)) return $"Unknown value '{t.Field}'.";
                if (t.Field == "text" && string.IsNullOrWhiteSpace(t.Text)) return "Fixed text cannot be empty.";
                if ((t.Text?.Length ?? 0) > 200) return "Fixed text is limited to 200 characters.";
                if (t.FontSize is < 4 or > 72) return "Font size must be between 4 and 72.";
                if (!OnPage(t.Page, t.X, t.Y, 0, 0, pages)) return $"'{Label(t.Field)}' is outside the page.";
            }

            if (layout.Signature is { } s)
            {
                if (s.Width < 10 || s.Height < 10) return "The signature box is too small.";
                if (!OnPage(s.Page, s.X, s.Y, s.Width, s.Height, pages)) return "The signature box is outside the page.";
            }

            return null;
        }

        public static Dictionary<string, string?> SampleValues()
        {
            var values = Fields.ToDictionary(f => f.Key, f => (string?)f.Sample);
            values["printDateTime"] = FormatPrintDate(DateTime.UtcNow);
            return values;
        }

        public static byte[] Render(byte[] template, ConsentPdfLayout layout, IReadOnlyDictionary<string, string?> values, byte[] signatureImage)
        {
            using var document = PdfReader.Open(new MemoryStream(template), PdfDocumentOpenMode.Modify);
            var pages = document.Pages.Cast<PdfSharp.Pdf.PdfPage>().ToList();
            var graphics = new Dictionary<int, XGraphics>();
            XGraphics PageGraphics(int page) =>
                graphics.TryGetValue(page, out var g) ? g : graphics[page] = XGraphics.FromPdfPage(pages[page], XGraphicsPdfPageOptions.Append);

            try
            {
                foreach (var t in layout.Texts.Where(t => t.Page >= 0 && t.Page < pages.Count))
                {
                    var text = t.Field == "text" ? t.Text : values.GetValueOrDefault(t.Field);
                    if (string.IsNullOrWhiteSpace(text)) continue;

                    var font = new XFont("Arial", t.FontSize, XFontStyleEx.Regular);
                    var gfx = PageGraphics(t.Page);
                    gfx.DrawString(ArabicShaper.Shape(text.Trim()), font, XBrushes.Black,
                        new XRect(t.X, t.Y, Math.Max(1, pages[t.Page].Width.Point - t.X), t.FontSize * 1.6), XStringFormats.TopLeft);
                }

                if (layout.Signature is { } box && box.Page >= 0 && box.Page < pages.Count)
                {
                    DrawSignature(PageGraphics(box.Page), signatureImage, new XRect(box.X, box.Y, box.Width, box.Height));
                }
            }
            finally
            {
                foreach (var g in graphics.Values) g.Dispose();
            }

            using var output = new MemoryStream();
            document.Save(output);
            return output.ToArray();
        }

        private static Dictionary<string, string?> ValuesFor(ConsentRequest request) => new()
        {
            ["checkInTime"] = request.CheckInTime,
            ["printDateTime"] = FormatPrintDate(request.SignedAt ?? DateTime.UtcNow),
            ["guestName"] = request.GuestName,
            ["identityNumber"] = request.IdentityNumber,
            ["consentId"] = request.Id.ToString(CultureInfo.InvariantCulture),
            ["kiosk"] = request.Kid.ToString(CultureInfo.InvariantCulture)
        };

        // SignedAt is stored in UTC; the card shows the hotel's local time.
        private static string FormatPrintDate(DateTime utc) =>
            DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime()
                .ToString("MM/dd/yyyy  hh:mm tt", CultureInfo.InvariantCulture).ToLowerInvariant();

        private static string Label(string field) => Fields.FirstOrDefault(f => f.Key == field)?.Label ?? field;

        private static bool OnPage(int page, double x, double y, double width, double height, IReadOnlyList<(double Width, double Height)> pages) =>
            page >= 0 && page < pages.Count && x >= 0 && y >= 0 && x + width <= pages[page].Width + 0.5 && y + height <= pages[page].Height + 0.5;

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

        public static byte[] TryReadDataUrlImage(string? dataUrl)
        {
            if (string.IsNullOrWhiteSpace(dataUrl)) return Array.Empty<byte>();
            var comma = dataUrl.IndexOf(',');
            var raw = comma >= 0 ? dataUrl[(comma + 1)..] : dataUrl;
            try { return Convert.FromBase64String(raw); }
            catch { return Array.Empty<byte>(); }
        }
    }

    public sealed record ConsentPdfField(string Key, string Label, string Sample);
}
