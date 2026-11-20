using GuestGate.Api.Hubs;
using Microsoft.AspNetCore.SignalR;

namespace GuestGate.Api.Services;

internal static class KioskSessionMaintenance
{
    // The link in the kiosk QR code; the mobile page reads et and kid from it.
    public static string BuildScanUrl(string mobileBaseUrl, Guid editToken, int kid)
    {
        var separator = mobileBaseUrl.Contains('?') ? "&" : "?";
        return $"{mobileBaseUrl}{separator}et={editToken}&kid={kid}";
    }

    // Sent whenever a session stops being active (cancelled, purged or expired)
    // so the kiosk drops the QR screen right away.
    public static Task NotifySessionEndedAsync(
        IHubContext<GuestHub> hub,
        int kid,
        int sessionId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        return hub.Clients.Group(GuestHub.KioskGroup(kid)).SendAsync("sessionEnded", new { kid, sessionId, reason }, cancellationToken);
    }
}
