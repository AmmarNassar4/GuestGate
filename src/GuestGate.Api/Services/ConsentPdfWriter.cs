using GuestGate.Api.Models;
using System.Globalization;
using System.Text;

namespace GuestGate.Api.Services
{
    public interface IConsentPdfWriter
    {
        string CreateDownloadPath(ConsentRequest request);
        byte[] Build(ConsentRequest request);
    }

    // The PDF is never stored on disk: CreateDownloadPath only mints the URL kept in
    // ConsentRequest.PdfPath, and the /consents/{fileName} endpoint regenerates the
    // document from the database row on every download.
    public class ConsentPdfWriter : IConsentPdfWriter
    {
        public string CreateDownloadPath(ConsentRequest request)
        {
            return $"/consents/consent-{request.Id}-{DateTime.UtcNow:yyyyMMddHHmmss}.pdf";
        }

        public byte[] Build(ConsentRequest request) => BuildPdf(request);

        private static byte[] BuildPdf(ConsentRequest request)
        {
            var terms = string.Equals(request.Language, "ar", StringComparison.OrdinalIgnoreCase)
                ? request.TermsAr
                : request.TermsEn;
            if (string.IsNullOrWhiteSpace(terms)) terms = request.TermsEn;
            if (string.IsNullOrWhiteSpace(terms)) terms = request.TermsAr;

            var lines = new List<string>
            {
                "GuestGate Consent Agreement",
                $"Request ID: {request.Id}",
                $"Kiosk: {request.Kid}",
                $"Guest: {request.GuestName}",
                $"Language: {request.Language}",
                $"Accepted: {(request.Accepted ? "Yes" : "No")}",
                $"Signed at UTC: {(request.SignedAt ?? DateTime.UtcNow).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}",
                string.Empty,
                "Terms and conditions:"
            };
            lines.AddRange(WrapForPdf(terms, 92));

            var signature = TryReadSignatureImage(TryReadDataUrlImage(request.SignatureImageDataUrl));
            var hasSignature = signature is not null;

            var content = new StringBuilder();
            content.AppendLine("BT");
            content.AppendLine("/F1 18 Tf 50 792 Td");
            var first = true;
            foreach (var line in lines.Take(38))
            {
                if (!first) content.AppendLine("0 -18 Td");
                content.Append('<').Append(ToPdfUnicodeHex(line)).AppendLine("> Tj");
                first = false;
            }
            content.AppendLine("ET");
            const double sigBoxX = 50;
            const double sigBoxY = 168;
            const double sigBoxW = 250;
            const double sigBoxH = 70;
            const double sigPad = 5;

            content.AppendLine(FormattableString.Invariant($"0 0 0 RG {sigBoxX} {sigBoxY} {sigBoxW} {sigBoxH} re S"));
            content.AppendLine($"BT /F1 12 Tf 50 150 Td <{ToPdfUnicodeHex("Guest signature:")}> Tj ET");
            if (signature is { } sig)
            {
                var fitted = FitInside(sig.Width, sig.Height, sigBoxX + sigPad, sigBoxY + sigPad, sigBoxW - sigPad * 2, sigBoxH - sigPad * 2);
                content.AppendLine(FormattableString.Invariant($"q {fitted.W:0.###} 0 0 {fitted.H:0.###} {fitted.X:0.###} {fitted.Y:0.###} cm /Sig Do Q"));
            }

            var objects = new List<byte[]>();
            objects.Add(Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>"));
            objects.Add(Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [3 0 R] /Count 1 >>"));

            var resources = hasSignature
                ? "<< /Font << /F1 4 0 R >> /XObject << /Sig 6 0 R >> >>"
                : "<< /Font << /F1 4 0 R >> >>";
            objects.Add(Encoding.ASCII.GetBytes($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 842] /Resources {resources} /Contents 5 0 R >>"));
            objects.Add(Encoding.ASCII.GetBytes("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"));

            var contentBytes = Encoding.UTF8.GetBytes(content.ToString());
            objects.Add(StreamObject(contentBytes, ""));

            if (signature is { } image)
            {
                objects.Add(StreamObject(image.Data, $" /Type /XObject /Subtype /Image /Width {image.Width} /Height {image.Height}{image.Dictionary}"));
            }

            return ComposePdf(objects);
        }


        private static (double X, double Y, double W, double H) FitInside(int imageWidth, int imageHeight, double boxX, double boxY, double boxW, double boxH)
        {
            var scale = Math.Min(boxW / imageWidth, boxH / imageHeight);
            var w = imageWidth * scale;
            var h = imageHeight * scale;
            return (boxX + (boxW - w) / 2, boxY + (boxH - h) / 2, w, h);
        }

        private sealed record SignatureImage(byte[] Data, int Width, int Height, string Dictionary);

        // JPEG = legacy browser-rendered signatures; PNG = signatures rendered by
        // SignatureRenderer. PNG pixel data is embedded as-is: PDF's Flate filter
        // with the PNG predictor reads IDAT data directly.
        private static SignatureImage? TryReadSignatureImage(byte[] bytes)
        {
            if (TryGetJpegSize(bytes) is { } jpeg)
            {
                return new SignatureImage(bytes, jpeg.Width, jpeg.Height, " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode");
            }

            return TryReadPng(bytes);
        }

        private static SignatureImage? TryReadPng(byte[] bytes)
        {
            ReadOnlySpan<byte> magic = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
            if (bytes.Length < 33 || !bytes.AsSpan(0, 8).SequenceEqual(magic)) return null;

            int width = 0, height = 0, colors = 0;
            using var idat = new MemoryStream();
            var i = 8;
            while (i + 8 <= bytes.Length)
            {
                var length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(i));
                var type = Encoding.ASCII.GetString(bytes, i + 4, 4);
                var dataStart = i + 8;
                if (length < 0 || dataStart + length + 4 > bytes.Length) return null;

                if (type == "IHDR")
                {
                    width = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(dataStart));
                    height = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(dataStart + 4));
                    var bitDepth = bytes[dataStart + 8];
                    var colorType = bytes[dataStart + 9];
                    var interlace = bytes[dataStart + 12];
                    colors = colorType switch { 0 => 1, 2 => 3, _ => 0 };
                    if (bitDepth != 8 || colors == 0 || interlace != 0) return null;
                }
                else if (type == "IDAT")
                {
                    idat.Write(bytes, dataStart, length);
                }
                else if (type == "IEND")
                {
                    break;
                }

                i = dataStart + length + 4;
            }

            if (width <= 0 || height <= 0 || idat.Length == 0) return null;
            var colorSpace = colors == 1 ? "/DeviceGray" : "/DeviceRGB";
            return new SignatureImage(idat.ToArray(), width, height,
                $" /ColorSpace {colorSpace} /BitsPerComponent 8 /Filter /FlateDecode /DecodeParms << /Predictor 15 /Colors {colors} /BitsPerComponent 8 /Columns {width} >>");
        }

        private static (int Width, int Height)? TryGetJpegSize(byte[] bytes)
        {
            if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8) return null;

            var i = 2;
            while (i + 9 < bytes.Length)
            {
                if (bytes[i] != 0xFF)
                {
                    i++;
                    continue;
                }

                while (i < bytes.Length && bytes[i] == 0xFF) i++;
                if (i >= bytes.Length) return null;

                var marker = bytes[i++];
                if (marker == 0xD9 || marker == 0xDA) return null;
                if (i + 1 >= bytes.Length) return null;

                var length = (bytes[i] << 8) + bytes[i + 1];
                if (length < 2 || i + length > bytes.Length) return null;

                var isSof =
                    (marker >= 0xC0 && marker <= 0xC3) ||
                    (marker >= 0xC5 && marker <= 0xC7) ||
                    (marker >= 0xC9 && marker <= 0xCB) ||
                    (marker >= 0xCD && marker <= 0xCF);

                if (isSof)
                {
                    var height = (bytes[i + 3] << 8) + bytes[i + 4];
                    var width = (bytes[i + 5] << 8) + bytes[i + 6];
                    return (width, height);
                }

                i += length;
            }

            return null;
        }

        private static IEnumerable<string> WrapForPdf(string? value, int max)
        {
            var normalized = (value ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
            foreach (var paragraph in normalized.Split('\n'))
            {
                var line = paragraph.Trim();
                while (line.Length > max)
                {
                    var breakAt = line.LastIndexOf(' ', Math.Min(max, line.Length - 1));
                    if (breakAt < max / 2) breakAt = max;
                    yield return line[..breakAt].Trim();
                    line = line[breakAt..].Trim();
                }
                yield return line;
            }
        }

        private static byte[] TryReadDataUrlImage(string? dataUrl)
        {
            if (string.IsNullOrWhiteSpace(dataUrl)) return Array.Empty<byte>();
            var comma = dataUrl.IndexOf(',');
            var raw = comma >= 0 ? dataUrl[(comma + 1)..] : dataUrl;
            try { return Convert.FromBase64String(raw); }
            catch { return Array.Empty<byte>(); }
        }

        private static string ToPdfUnicodeHex(string? text)
        {
            var bytes = Encoding.BigEndianUnicode.GetBytes("\uFEFF" + (text ?? string.Empty));
            return Convert.ToHexString(bytes);
        }

        private static byte[] StreamObject(byte[] content, string dictionary)
        {
            var prefix = Encoding.ASCII.GetBytes($"<< /Length {content.Length}{dictionary} >>\nstream\n");
            var suffix = Encoding.ASCII.GetBytes("\nendstream");
            return prefix.Concat(content).Concat(suffix).ToArray();
        }

        private static byte[] ComposePdf(IReadOnlyList<byte[]> objects)
        {
            using var ms = new MemoryStream();
            void WriteAscii(string value) => ms.Write(Encoding.ASCII.GetBytes(value));

            WriteAscii("%PDF-1.4\n");
            var offsets = new List<long> { 0 };
            for (var i = 0; i < objects.Count; i++)
            {
                offsets.Add(ms.Position);
                WriteAscii($"{i + 1} 0 obj\n");
                ms.Write(objects[i]);
                WriteAscii("\nendobj\n");
            }

            var xref = ms.Position;
            WriteAscii($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
            foreach (var offset in offsets.Skip(1)) WriteAscii($"{offset:0000000000} 00000 n \n");
            WriteAscii($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
            return ms.ToArray();
        }
    }
}
