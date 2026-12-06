namespace dotnet_server._Models;

public class TattooPortfolioImage
{
    public Guid Id { get; set; }
    public int SortOrder { get; set; }
    public string? Caption { get; set; }
    public string ContentType { get; set; } = "image/webp";
    public byte[] Image { get; set; } = [];
    public int Width { get; set; }
    public int Height { get; set; }
    public string? SourceName { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
