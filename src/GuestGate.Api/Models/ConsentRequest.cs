using System;

namespace GuestGate.Api.Models
{
    public class ConsentRequest
    {
        public int Id { get; set; }
        public int Kid { get; set; }
        public string GuestName { get; set; } = string.Empty;
        public string IdentityNumber { get; set; } = string.Empty;
        public string CheckInTime { get; set; } = string.Empty;
        public string Language { get; set; } = "en";
        public string TermsEn { get; set; } = string.Empty;
        public string TermsAr { get; set; } = string.Empty;
        // What is being signed, named by the sender (e.g. "paidout"): its PDF is the sender's.
        // Null = the registration card, the one document GuestGate has a PDF for.
        public string? Kind { get; set; }
        // The words of the signature page the sender replaced, title included (ConsentTexts).
        public string? TextsJson { get; set; }
        public ConsentStatus Status { get; set; } = ConsentStatus.Waiting;
        public bool Accepted { get; set; }
        public string? SignatureImageDataUrl { get; set; }
        public string? PdfPath { get; set; }
        // Card and layout in force when the guest signed, so later edits in /admin never
        // change an already-signed consent. Null = signed before templates were managed.
        public int? TemplateId { get; set; }
        public string? TemplateLayoutJson { get; set; }
        public DateTime? SignedAt { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}
