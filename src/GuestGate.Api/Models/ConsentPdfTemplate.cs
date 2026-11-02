namespace GuestGate.Api.Models
{
    // A blank consent card uploaded from /admin. The PDF bytes never change after
    // upload; only the layout (where each value is written) is edited.
    public class ConsentPdfTemplate
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public byte[] PdfBytes { get; set; } = Array.Empty<byte>();
        public string LayoutJson { get; set; } = "{}";
        public int PageCount { get; set; }
        public bool IsActive { get; set; }
        // Archived = deleted from /admin but still referenced by signed consents.
        public bool IsArchived { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
    }

    // Where values go on the card, in PDF points from the page's top-left corner.
    public class ConsentPdfLayout
    {
        public List<ConsentPdfLayoutText> Texts { get; set; } = new();
        public ConsentPdfLayoutBox? Signature { get; set; }
    }

    public class ConsentPdfLayoutText
    {
        public string Field { get; set; } = string.Empty;
        public string? Text { get; set; }
        public int Page { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double FontSize { get; set; } = 10;
    }

    public class ConsentPdfLayoutBox
    {
        public int Page { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
    }
}
