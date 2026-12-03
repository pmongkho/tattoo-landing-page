namespace dotnet_server._Models;

// The Graph profile_picture_url expires. The bytes are refreshed on sync and served by the API.
public class InstagramProfile
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public byte[] Image { get; set; } = [];
    public string ContentType { get; set; } = "image/jpeg";
    public DateTimeOffset UpdatedAt { get; set; }
}
