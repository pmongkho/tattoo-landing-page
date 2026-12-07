using System.Text.Json;
using dotnet_server._Data;
using dotnet_server._Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;

namespace dotnet_server._Services;

public static class PortfolioSeed
{
    public static string? LocateDirectory(IWebHostEnvironment env)
    {
        foreach (var root in new[] { env.ContentRootPath, AppContext.BaseDirectory })
        {
            var path = Path.Combine(root, "Seed", "portfolio");
            if (File.Exists(Path.Combine(path, "portfolio.json"))) return path;
        }
        return null;
    }

    public static async Task<SeedResult> ApplyAsync(AppDbContext db, string directory, CancellationToken ct)
    {
        var entries = ReadManifest(directory);
        var existing = await db.TattooPortfolioImages
            .Where(x => x.SourceName != null)
            .Select(x => x.SourceName!)
            .ToListAsync(ct);
        var have = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        var pending = entries.Where(x => !have.Contains(x.FileName)).ToList();
        if (pending.Count == 0) return new SeedResult(0, entries.Count);

        var next = (await db.TattooPortfolioImages.MaxAsync(x => (int?)x.SortOrder, ct) ?? -1) + 1;
        foreach (var entry in pending)
        {
            await using var stream = File.OpenRead(Path.Combine(directory, entry.FileName));
            var prepared = await PortfolioImageProcessor.PrepareAsync(stream, ct);
            db.TattooPortfolioImages.Add(new TattooPortfolioImage
            {
                Id = Guid.NewGuid(),
                SortOrder = next++,
                Caption = PortfolioImageProcessor.NormalizeCaption(entry.Caption),
                ContentType = prepared.ContentType,
                Image = prepared.Bytes,
                Width = prepared.Width,
                Height = prepared.Height,
                CreatedAt = DateTimeOffset.UtcNow,
                SourceName = entry.FileName
            });
        }
        await db.SaveChangesAsync(ct);
        return new SeedResult(pending.Count, entries.Count - pending.Count);
    }

    public static IReadOnlyList<SeedEntry> ReadManifest(string directory)
    {
        var json = File.ReadAllText(Path.Combine(directory, "portfolio.json"));
        var items = JsonSerializer.Deserialize<List<SeedFile>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("portfolio.json is empty.");
        var list = new List<SeedEntry>();
        foreach (var item in items)
        {
            var name = item.Src ?? "";
            if (name.Length == 0 || Path.GetFileName(name) != name)
                throw new InvalidOperationException("Each seed src must be a file name.");
            if (!File.Exists(Path.Combine(directory, name)))
                throw new InvalidOperationException($"Missing seed image {name}.");
            list.Add(new SeedEntry(name, item.Caption));
        }
        return list.OrderBy(x => x.FileName, StringComparer.Ordinal).ToList();
    }

    private sealed class SeedFile
    {
        public string? Src { get; set; }
        public string? Caption { get; set; }
    }
}

public readonly record struct SeedEntry(string FileName, string? Caption);
public readonly record struct SeedResult(int Added, int Skipped);
