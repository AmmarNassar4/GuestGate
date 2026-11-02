using GuestGate.Api.Data;
using GuestGate.Api.Models;
using GuestGate.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GuestGate.Api.Endpoints;

// Consent card management for /admin: upload, delete, activate, and edit where each
// value is written. Every call needs the X-Admin-Key header to match Admin:ApiKey;
// with no key configured the whole API stays closed.
internal static class AdminConsentTemplatesEndpoints
{
    private const long MaxUploadBytes = 10 * 1024 * 1024;

    private static readonly Lazy<byte[]> SampleSignature = new(() =>
    {
        var wave = Enumerable.Range(0, 200).SelectMany(i => new[] { 250 + i * 3.5, 180 + Math.Sin(i / 9.0) * 70 }).ToArray();
        SignatureRenderer.TryRender(new SignatureStrokesDto(1200, 360, new[] { wave }), out var dataUrl);
        return ConsentPdfWriter.TryReadDataUrlImage(dataUrl);
    });

    public static IEndpointRouteBuilder MapAdminConsentTemplatesEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/admin", () => Results.Redirect("/admin.html"));

        var api = app.MapGroup("/api/admin/consent-templates").AddEndpointFilter(RequireAdminKey);

        api.MapGet("/fields", () => Results.Ok(ConsentPdfWriter.Fields));

        api.MapGet("/", async (AppDb db, CancellationToken ct) =>
        {
            var templates = await db.ConsentPdfTemplates.AsNoTracking()
                .Where(x => !x.IsArchived)
                .OrderByDescending(x => x.IsActive).ThenByDescending(x => x.Id)
                .Select(x => new
                {
                    id = x.Id,
                    name = x.Name,
                    fileName = x.FileName,
                    pageCount = x.PageCount,
                    sizeKb = x.PdfBytes.Length / 1024,
                    isActive = x.IsActive,
                    createdAt = x.CreatedAt,
                    updatedAt = x.UpdatedAt,
                    signedCount = db.ConsentRequests.Count(c => c.TemplateId == x.Id)
                })
                .ToListAsync(ct);
            return Results.Ok(templates);
        });

        api.MapGet("/{id:int}", async Task<IResult> (int id, AppDb db, CancellationToken ct) =>
        {
            var t = await db.ConsentPdfTemplates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && !x.IsArchived, ct);
            if (t is null) return NotFound();

            return Results.Ok(new
            {
                id = t.Id,
                name = t.Name,
                fileName = t.FileName,
                isActive = t.IsActive,
                pages = ConsentPdfWriter.ReadPageSizes(t.PdfBytes).Select(p => new { width = p.Width, height = p.Height }),
                layout = ConsentPdfWriter.ParseLayout(t.LayoutJson) ?? new ConsentPdfLayout(),
                fields = ConsentPdfWriter.Fields,
                samples = ConsentPdfWriter.SampleValues()
            });
        });

        api.MapGet("/{id:int}/file", async Task<IResult> (int id, AppDb db, CancellationToken ct) =>
        {
            var bytes = await ConsentPdfWriter.GetTemplatePdfAsync(db, id, ct);
            return bytes is null ? NotFound() : Results.File(bytes, "application/pdf");
        });

        api.MapPost("/", async Task<IResult> (IFormFile? file, [FromForm] string? name, AppDb db, CancellationToken ct) =>
        {
            if (file is null || file.Length == 0) return Results.BadRequest(new { error = "Choose a PDF file to upload." });
            if (file.Length > MaxUploadBytes) return Results.BadRequest(new { error = "The file is larger than 10 MB." });

            byte[] bytes;
            using (var ms = new MemoryStream())
            {
                await file.CopyToAsync(ms, ct);
                bytes = ms.ToArray();
            }

            if (!bytes.AsSpan().StartsWith("%PDF-"u8)) return Results.BadRequest(new { error = "The file is not a PDF." });

            IReadOnlyList<(double Width, double Height)> pages;
            try { pages = ConsentPdfWriter.ReadPageSizes(bytes); }
            catch (Exception) { return Results.BadRequest(new { error = "This PDF cannot be filled in (it may be damaged or password-protected)." }); }
            if (pages.Count == 0) return Results.BadRequest(new { error = "The PDF has no pages." });

            // Start from the active card's positions: most uploads are a revised version of
            // the same card, and everything stays editable.
            var active = await db.ConsentPdfTemplates.AsNoTracking()
                .Where(x => x.IsActive && !x.IsArchived)
                .Select(x => x.LayoutJson)
                .FirstOrDefaultAsync(ct);

            var template = new ConsentPdfTemplate
            {
                Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(file.FileName) : name.Trim(),
                FileName = Path.GetFileName(file.FileName),
                PdfBytes = bytes,
                LayoutJson = active ?? JsonSerializer.Serialize(new ConsentPdfLayout(), ConsentPdfWriter.LayoutJson),
                PageCount = pages.Count,
                IsActive = active is null
            };
            if (template.Name.Length > 200) template.Name = template.Name[..200];
            if (template.FileName.Length > 260) template.FileName = template.FileName[^260..];

            db.ConsentPdfTemplates.Add(template);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { id = template.Id, message = "Template uploaded. Check the positions, then activate it." });
        })
        .DisableAntiforgery(); // header-key auth; a browser cannot send it cross-site

        api.MapPut("/{id:int}/layout", async Task<IResult> (int id, ConsentPdfLayout? layout, AppDb db, CancellationToken ct) =>
        {
            var t = await db.ConsentPdfTemplates.FirstOrDefaultAsync(x => x.Id == id && !x.IsArchived, ct);
            if (t is null) return NotFound();

            var error = ConsentPdfWriter.ValidateLayout(layout, ConsentPdfWriter.ReadPageSizes(t.PdfBytes));
            if (error is not null) return Results.BadRequest(new { error });

            t.LayoutJson = JsonSerializer.Serialize(layout, ConsentPdfWriter.LayoutJson);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { ok = true, message = "Positions saved. New consents will use them; signed ones keep theirs." });
        });

        // Renders the card with sample values and a sample signature, from the layout in
        // the editor (saved or not).
        api.MapPost("/{id:int}/preview", async Task<IResult> (int id, ConsentPdfLayout? layout, AppDb db, CancellationToken ct) =>
        {
            var bytes = await ConsentPdfWriter.GetTemplatePdfAsync(db, id, ct);
            if (bytes is null) return NotFound();

            var error = ConsentPdfWriter.ValidateLayout(layout, ConsentPdfWriter.ReadPageSizes(bytes));
            if (error is not null) return Results.BadRequest(new { error });

            var pdf = ConsentPdfWriter.Render(bytes, layout!, ConsentPdfWriter.SampleValues(), SampleSignature.Value);
            return Results.File(pdf, "application/pdf", $"preview-{id}.pdf");
        });

        api.MapPost("/{id:int}/activate", async Task<IResult> (int id, AppDb db, CancellationToken ct) =>
        {
            if (!await db.ConsentPdfTemplates.AnyAsync(x => x.Id == id && !x.IsArchived, ct)) return NotFound();

            await db.ConsentPdfTemplates.Where(x => x.IsActive && x.Id != id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false).SetProperty(x => x.UpdatedAt, DateTime.UtcNow), ct);
            await db.ConsentPdfTemplates.Where(x => x.Id == id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, true).SetProperty(x => x.UpdatedAt, DateTime.UtcNow), ct);
            return Results.Ok(new { ok = true, message = "Template activated. New consents will use it." });
        });

        // DELETE, with a POST alias for proxies that block DELETE (as elsewhere in the API).
        static async Task<IResult> DeleteAsync(int id, AppDb db, CancellationToken ct)
        {
            var t = await db.ConsentPdfTemplates.FirstOrDefaultAsync(x => x.Id == id && !x.IsArchived, ct);
            if (t is null) return NotFound();
            if (t.IsActive) return Results.Conflict(new { error = "This is the active template. Activate another one first." });

            // Signed consents are re-rendered from their card on every download, so a card
            // they use is only hidden, never removed.
            if (await db.ConsentRequests.AnyAsync(c => c.TemplateId == id, ct))
            {
                t.IsArchived = true;
                await db.SaveChangesAsync(ct);
                return Results.Ok(new { ok = true, archived = true, message = "Removed from the list. Signed consents that use it keep their copy." });
            }

            db.ConsentPdfTemplates.Remove(t);
            await db.SaveChangesAsync(ct);
            ConsentPdfWriter.ForgetTemplate(id);
            return Results.Ok(new { ok = true, archived = false, message = "Template deleted." });
        }

        api.MapDelete("/{id:int}", DeleteAsync);
        api.MapPost("/{id:int}/delete", DeleteAsync);

        return app;
    }

    private static IResult NotFound() => Results.NotFound(new { error = "Template not found." });

    private static async ValueTask<object?> RequireAdminKey(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var expected = http.RequestServices.GetRequiredService<IConfiguration>()["Admin:ApiKey"];
        if (string.IsNullOrWhiteSpace(expected))
        {
            return Results.Json(new { error = "Admin access is disabled. Set Admin:ApiKey on the server." }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var given = http.Request.Headers["X-Admin-Key"].ToString();
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected)))
        {
            return Results.Json(new { error = "Wrong admin key." }, statusCode: StatusCodes.Status401Unauthorized);
        }

        return await next(context);
    }
}
