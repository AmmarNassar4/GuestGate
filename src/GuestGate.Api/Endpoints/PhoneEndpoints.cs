using GuestGate.Api.Models;
using GuestGate.Api.Services;

namespace GuestGate.Api.Endpoints;

internal static class PhoneEndpoints
{
    public static IEndpointRouteBuilder MapPhoneEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/phone");

        api.MapGet("/countries", (HttpContext http) =>
        {
            http.Response.Headers.CacheControl = "public, max-age=86400";
            return Results.Ok(new
            {
                defaultCountry = PhoneNumbers.DefaultCountryCode,
                countries = PhoneNumbers.Countries.Select(c => new
                {
                    code = c.Code,
                    name = c.NameAr,
                    nameEn = c.NameEn,
                    dial = c.Dial,
                    flag = c.Flag,
                    search = $"{c.NameAr} {c.NameEn} {c.Dial} {c.Code}".ToLowerInvariant()
                })
            });
        });

        // POST so the number never lands in a URL or the request log.
        api.MapPost("/parse", (PhoneParseDto? body) => Results.Ok(PhoneNumbers.Parse(body?.value, body?.country)));

        return app;
    }
}
