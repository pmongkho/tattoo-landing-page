using System.Text.Json.Serialization;

namespace dotnet_server._Models;

// Single-row store for the refreshed Instagram user token. The Render environment
// keeps the original seed; this row holds the latest long-lived token. Never return it from an API.
public class InstagramCredential
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;

    [JsonIgnore]
    public string SeedToken { get; set; } = "";

    [JsonIgnore]
    public string AccessToken { get; set; } = "";

    public DateTimeOffset? ExpiresAt { get; set; }
    public DateTimeOffset? LastAttemptAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
