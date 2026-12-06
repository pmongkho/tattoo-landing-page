using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;

namespace dotnet_server._Services;

public sealed class InvalidPortfolioImageException(string message) : Exception(message);

public readonly record struct PreparedPortfolioImage(byte[] Bytes, string ContentType, int Width, int Height);

public static class PortfolioImageProcessor
{
    public const int MaxUploadBytes = 12 * 1024 * 1024;
    public const int MaxEdge = 1600;
    public const int MaxCaptionLength = 140;

    public static async Task<PreparedPortfolioImage> PrepareAsync(Stream input, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var rented = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(rented, ct)) > 0)
        {
            if (buffer.Length + read > MaxUploadBytes)
                throw new InvalidPortfolioImageException("Each image must be 12 MB or smaller.");
            buffer.Write(rented, 0, read);
        }
        if (buffer.Length < 16)
            throw new InvalidPortfolioImageException("The file is not a JPEG, PNG, or WebP image.");
        var bytes = buffer.ToArray();
        if (!IsJpeg(bytes) && !IsPng(bytes) && !IsWebp(bytes))
            throw new InvalidPortfolioImageException("Upload a JPEG, PNG, or WebP photo.");

        using var image = await Image.LoadAsync(new MemoryStream(bytes), ct);
        image.Mutate(x => x.AutoOrient());
        if (Math.Max(image.Width, image.Height) > MaxEdge)
            image.Mutate(x => x.Resize(new ResizeOptions
            {
                Mode = ResizeMode.Max,
                Size = new Size(MaxEdge, MaxEdge)
            }));
        var output = new MemoryStream();
        await image.SaveAsWebpAsync(output, new WebpEncoder { Quality = 80 }, ct);
        return new PreparedPortfolioImage(output.ToArray(), "image/webp", image.Width, image.Height);
    }

    public static string? NormalizeCaption(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = string.Join(' ', value.Split((char[])['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        if (text.Length > MaxCaptionLength)
            throw new InvalidPortfolioImageException($"Captions must be {MaxCaptionLength} characters or fewer.");
        return text;
    }

    public static IReadOnlyList<(string FileName, string? Caption)> ReadCaptionCsv(string csv)
    {
        var rows = new List<(string, string?)>();
        var first = true;
        foreach (var raw in csv.Split('\n'))
        {
            var line = raw.Trim().TrimEnd('\r');
            if (line.Length == 0) continue;
            var comma = line.IndexOf(',');
            var name = (comma < 0 ? line : line[..comma]).Trim().Trim('"');
            var caption = comma < 0 ? null : line[(comma + 1)..].Trim().Trim('"');
            if (first && name.Equals("filename", StringComparison.OrdinalIgnoreCase))
            {
                first = false;
                continue;
            }
            first = false;
            if (name.Length > 0) rows.Add((name, string.IsNullOrWhiteSpace(caption) ? null : caption));
        }
        return rows;
    }

    private static bool IsJpeg(byte[] b) => b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;
    private static bool IsPng(byte[] b) => b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47;
    private static bool IsWebp(byte[] b) => b.Length > 12 && b[0] == (byte)'R' && b[1] == (byte)'I' && b[8] == (byte)'W' && b[9] == (byte)'E';
}
