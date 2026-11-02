using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using GuestGate.Api.Models;

namespace GuestGate.Api.Services;

// Turns the raw pen strokes captured on the kiosk canvas into the signature image
// stored with the consent: crops to the ink, scales it into a fixed frame and encodes
// a grayscale PNG. The browser only records where the pen went.
internal static class SignatureRenderer
{
    public const int OutputWidth = 900;
    public const int OutputHeight = 270;

    private const int MaxStrokes = 500;
    private const int MaxPoints = 20000;
    private const double PenWidth = 5;        // canvas units, matches the kiosk pen
    private const double CropPadding = 35;    // canvas units kept around the ink
    private const double FrameMargin = 18;    // output pixels kept free on every side
    private const byte InkLevel = 0x11;
    private const double MaxInkLength = 100_000; // output pixels of pen travel
    private const double MaxPieceLength = 8;     // output pixels per drawn piece

    // False when there is nothing that would show up as ink (no stroke with at least
    // two points) or the payload is outside sane limits.
    public static bool TryRender(SignatureStrokesDto? input, out string dataUrl)
    {
        dataUrl = string.Empty;
        if (input?.strokes is not { Length: > 0 and <= MaxStrokes } strokes) return false;
        if (strokes.Sum(s => s?.Length ?? 0) / 2 > MaxPoints) return false;

        var canvasW = input.width > 0 ? input.width : double.MaxValue;
        var canvasH = input.height > 0 ? input.height : double.MaxValue;

        var paths = new List<(double X, double Y)[]>();
        foreach (var stroke in strokes)
        {
            if (stroke is null || stroke.Length < 4) continue;
            var points = new List<(double, double)>(stroke.Length / 2);
            for (var i = 0; i + 1 < stroke.Length; i += 2)
            {
                if (!double.IsFinite(stroke[i]) || !double.IsFinite(stroke[i + 1])) return false;
                points.Add((Math.Clamp(stroke[i], 0, canvasW), Math.Clamp(stroke[i + 1], 0, canvasH)));
            }
            if (points.Count >= 2) paths.Add(points.ToArray());
        }
        if (paths.Count == 0) return false;

        var all = paths.SelectMany(p => p).ToList();
        var minX = Math.Max(0, all.Min(p => p.X) - PenWidth / 2 - CropPadding);
        var minY = Math.Max(0, all.Min(p => p.Y) - PenWidth / 2 - CropPadding);
        var maxX = Math.Min(canvasW, all.Max(p => p.X) + PenWidth / 2 + CropPadding);
        var maxY = Math.Min(canvasH, all.Max(p => p.Y) + PenWidth / 2 + CropPadding);
        var cropW = Math.Max(1, maxX - minX);
        var cropH = Math.Max(1, maxY - minY);

        var scale = Math.Min((OutputWidth - FrameMargin * 2) / cropW, (OutputHeight - FrameMargin * 2) / cropH);
        var offsetX = (OutputWidth - cropW * scale) / 2;
        var offsetY = (OutputHeight - cropH * scale) / 2;
        var radius = Math.Max(0.75, PenWidth / 2 * scale);

        // Drawing cost grows with the ink length, so a crafted payload of thousands of
        // frame-wide strokes is refused before it can tie up the CPU. A real signature
        // stays far below this (a few frame widths of ink).
        var segments = paths.SelectMany(p => p.Zip(p.Skip(1), (a, b) => (
            X0: offsetX + (a.X - minX) * scale, Y0: offsetY + (a.Y - minY) * scale,
            X1: offsetX + (b.X - minX) * scale, Y1: offsetY + (b.Y - minY) * scale))).ToList();
        if (segments.Sum(s => Math.Sqrt((s.X1 - s.X0) * (s.X1 - s.X0) + (s.Y1 - s.Y0) * (s.Y1 - s.Y0))) > MaxInkLength) return false;

        var pixels = new byte[OutputWidth * OutputHeight];
        Array.Fill(pixels, (byte)255);
        foreach (var s in segments)
        {
            // Long segments are drawn in short pieces so each piece only scans a small box.
            var length = Math.Sqrt((s.X1 - s.X0) * (s.X1 - s.X0) + (s.Y1 - s.Y0) * (s.Y1 - s.Y0));
            var pieces = Math.Max(1, (int)Math.Ceiling(length / MaxPieceLength));
            for (var k = 0; k < pieces; k++)
            {
                double t0 = (double)k / pieces, t1 = (double)(k + 1) / pieces;
                DrawSegment(pixels,
                    s.X0 + (s.X1 - s.X0) * t0, s.Y0 + (s.Y1 - s.Y0) * t0,
                    s.X0 + (s.X1 - s.X0) * t1, s.Y0 + (s.Y1 - s.Y0) * t1,
                    radius);
            }
        }

        dataUrl = "data:image/png;base64," + Convert.ToBase64String(EncodeGrayPng(pixels, OutputWidth, OutputHeight));
        return true;
    }

    // Anti-aliased capsule (thick line with round caps); overlapping capsules give
    // round joins, same as the canvas pen.
    private static void DrawSegment(byte[] pixels, double x0, double y0, double x1, double y1, double radius)
    {
        var left = Math.Max(0, (int)Math.Floor(Math.Min(x0, x1) - radius - 1));
        var right = Math.Min(OutputWidth - 1, (int)Math.Ceiling(Math.Max(x0, x1) + radius + 1));
        var top = Math.Max(0, (int)Math.Floor(Math.Min(y0, y1) - radius - 1));
        var bottom = Math.Min(OutputHeight - 1, (int)Math.Ceiling(Math.Max(y0, y1) + radius + 1));

        var dx = x1 - x0;
        var dy = y1 - y0;
        var lengthSq = dx * dx + dy * dy;

        for (var py = top; py <= bottom; py++)
        {
            for (var px = left; px <= right; px++)
            {
                var cx = px + 0.5;
                var cy = py + 0.5;
                var t = lengthSq > 0 ? Math.Clamp(((cx - x0) * dx + (cy - y0) * dy) / lengthSq, 0, 1) : 0;
                var ex = cx - (x0 + t * dx);
                var ey = cy - (y0 + t * dy);
                var coverage = Math.Clamp(radius + 0.5 - Math.Sqrt(ex * ex + ey * ey), 0, 1);
                if (coverage <= 0) continue;

                var value = (byte)Math.Round(255 - coverage * (255 - InkLevel));
                var index = py * OutputWidth + px;
                if (value < pixels[index]) pixels[index] = value;
            }
        }
    }

    private static byte[] EncodeGrayPng(byte[] pixels, int width, int height)
    {
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (var y = 0; y < height; y++)
            {
                z.WriteByte(0); // filter: none
                z.Write(pixels, y * width, width);
            }
        }

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0), width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;  // bit depth
        header[9] = 0;  // color type: grayscale
        // compression, filter and interlace methods stay 0

        using var png = new MemoryStream();
        png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        WriteChunk(png, "IHDR", header);
        WriteChunk(png, "IDAT", raw.ToArray());
        WriteChunk(png, "IEND", Array.Empty<byte>());
        return png.ToArray();
    }

    private static void WriteChunk(Stream output, string type, byte[] data)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, data.Length);
        output.Write(buffer);

        var typeBytes = Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);

        var crc = Crc32(Crc32(0xFFFFFFFFu, typeBytes), data) ^ 0xFFFFFFFFu;
        BinaryPrimitives.WriteUInt32BigEndian(buffer, crc);
        output.Write(buffer);
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc32(uint crc, byte[] data)
    {
        foreach (var b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }
}
