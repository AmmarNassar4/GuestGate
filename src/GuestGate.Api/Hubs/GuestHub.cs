using Microsoft.AspNetCore.SignalR;

namespace GuestGate.Api.Hubs
{
    public class GuestHub : Hub
    {
        // Accepts "3", "K3", "KIOSK3" and "KIOSK-3" so every page and the hub agree
        // on which kiosk group a client belongs to.
        public static bool TryParseKid(string? kid, out int value)
        {
            value = 0;
            var text = (kid ?? string.Empty).Trim();
            if (text.StartsWith("KIOSK-", StringComparison.OrdinalIgnoreCase)) text = text[6..];
            else if (text.StartsWith("KIOSK", StringComparison.OrdinalIgnoreCase)) text = text[5..];
            else if (text.StartsWith("K", StringComparison.OrdinalIgnoreCase)) text = text[1..];
            return int.TryParse(text, out value) && value > 0;
        }

        public static string KioskGroup(int kid) => $"kiosk:{kid}";

        public override async Task OnConnectedAsync()
        {
            if (TryParseKid(Context.GetHttpContext()?.Request.Query["kid"].ToString(), out var kid))
                await Groups.AddToGroupAsync(Context.ConnectionId, KioskGroup(kid));
            await base.OnConnectedAsync();
        }
    }
}
