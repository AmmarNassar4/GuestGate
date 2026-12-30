using System;
using System.Text.Json;
namespace GuestGate.Api.Models
{
    public record SessionStartDto(int kid, string? templateId, JsonElement? prefill);
    public record MobileSaveDto(Guid et, JsonElement data);
    public record ConsentCreateDto(JsonElement kid, string? guestName, string? identityNumber, string? language, string? checkInTime, string? termsEn, string? termsAr, string? kind = null,
        // texts.en / texts.ar: the words of the page (the names in ConsentTexts) this document replaces, title included
        Dictionary<string, Dictionary<string, string?>?>? texts = null);
    // signature = raw pen strokes (rendered server-side); signatureImage = legacy
    // pre-rendered data URL, still accepted from older clients.
    public record ConsentSignDto(bool accepted, string? signatureImage, string? language, SignatureStrokesDto? signature);
    // Each stroke is a flat [x0, y0, x1, y1, ...] list in canvas coordinates.
    public record SignatureStrokesDto(double width, double height, double[][]? strokes);
    public record PhoneParseDto(string? value, string? country);
}
