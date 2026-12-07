namespace dotnet_server._Models;

public class InstagramMedia
{
    public string Id { get; set; } = "";
    public string MediaUrl { get; set; } = "";
    public string? ThumbnailUrl { get; set; }
    public string MediaType { get; set; } = "IMAGE";
    public bool IsReel { get; set; }
    public bool IsPortrait { get; set; }
    // null follows the automatic portrait classification. True or false is the admin's choice.
    public bool? PortraitOverride { get; set; }
    public string Caption { get; set; } = "";
    public string Permalink { get; set; } = "";
    public DateTimeOffset PublishedAt { get; set; }
    public DateTimeOffset SyncedAt { get; set; }
    public bool Visible { get; set; } = true;
    public bool Pinned { get; set; }
    public int DisplayOrder { get; set; }
    public int? LikeCount { get; set; }
    public int? ViewCount { get; set; }
    // A pin created from a pasted link, with its cover stored here instead of an Instagram CDN file.
    public bool IsManual { get; set; }
    public string? CoverContentType { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public byte[]? CoverImage { get; set; }
}
