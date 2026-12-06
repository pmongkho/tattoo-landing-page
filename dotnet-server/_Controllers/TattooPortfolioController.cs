using dotnet_server._Data;
using dotnet_server._Models;
using dotnet_server._Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace dotnet_server._Controllers;

[ApiController]
[Route("api/tattoo-portfolio")]
public class TattooPortfolioController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        Response.Headers.CacheControl = "public, max-age=60";
        return Ok(await TattooPortfolioStore.Catalog(db, ct));
    }

    [HttpGet("{id:guid}/image")]
    public async Task<IActionResult> Image(Guid id, CancellationToken ct)
    {
        var row = await db.TattooPortfolioImages.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new { x.Image, x.ContentType })
            .FirstOrDefaultAsync(ct);
        if (row is null) return NotFound();
        Response.Headers.CacheControl = "public, max-age=86400, immutable";
        return File(row.Image, row.ContentType);
    }
}

[ApiController]
[Authorize(Roles = "Admin")]
[Route("api/admin/tattoo-portfolio")]
public class AdminTattooPortfolioController(AppDbContext db, IWebHostEnvironment env) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Manage(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(await TattooPortfolioStore.Catalog(db, ct));
    }

    [HttpPost]
    [RequestSizeLimit(40_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 40_000_000)]
    public Task<IActionResult> Upload(List<IFormFile> files, CancellationToken ct) =>
        files.Count == 0
            ? Task.FromResult<IActionResult>(Problem("Choose at least one image.", statusCode: 400))
            : TattooPortfolioStore.SaveFiles(db, this, files, new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase), recordSource: false, ct);

    [HttpPost("import")]
    [RequestSizeLimit(80_000_000)]
    [RequestFormLimits(MultipartBodyLengthLimit = 80_000_000)]
    public async Task<IActionResult> Import(List<IFormFile> files, IFormFile? csv, CancellationToken ct)
    {
        var captions = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        if (csv is not null)
        {
            using var reader = new StreamReader(csv.OpenReadStream());
            foreach (var (name, caption) in PortfolioImageProcessor.ReadCaptionCsv(await reader.ReadToEndAsync(ct)))
            {
                captions[name] = caption;
                order.Add(name);
            }
        }
        if (order.Count == 0)
            order.AddRange(files.Select(x => x.FileName).OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
        var byName = files.ToDictionary(x => x.FileName, x => x, StringComparer.OrdinalIgnoreCase);
        var ordered = new List<IFormFile>();
        foreach (var name in order)
        {
            if (!byName.TryGetValue(name, out var file))
                return Problem($"Missing image file {name}.", statusCode: 400);
            ordered.Add(file);
        }
        return await TattooPortfolioStore.SaveFiles(db, this, ordered, captions, recordSource: true, ct);
    }

    [HttpPost("seed")]
    public async Task<IActionResult> Seed(CancellationToken ct)
    {
        var directory = PortfolioSeed.LocateDirectory(env);
        if (directory is null)
            return Problem("The portfolio seed folder is not on this server.", statusCode: 404);
        try
        {
            var result = await PortfolioSeed.ApplyAsync(db, directory, ct);
            return Ok(new { added = result.Added, skipped = result.Skipped });
        }
        catch (InvalidPortfolioImageException ex)
        {
            return Problem(ex.Message, statusCode: 400);
        }
    }

    [HttpPatch("{id:guid}")]
    public async Task<IActionResult> UpdateCaption(Guid id, CaptionRequest request, CancellationToken ct)
    {
        var row = await db.TattooPortfolioImages.FindAsync([id], ct);
        if (row is null) return NotFound();
        try { row.Caption = PortfolioImageProcessor.NormalizeCaption(request.Caption); }
        catch (InvalidPortfolioImageException ex) { return Problem(ex.Message, statusCode: 400); }
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("reorder")]
    public async Task<IActionResult> Reorder(ReorderRequest request, CancellationToken ct)
    {
        if (request.Ids is null) return Problem("Send every portfolio image id, once.", statusCode: 400);
        var rows = await db.TattooPortfolioImages.ToListAsync(ct);
        if (request.Ids.Length != rows.Count || request.Ids.Distinct().Count() != rows.Count || rows.Any(x => !request.Ids.Contains(x.Id)))
            return Problem("Send every portfolio image id, once.", statusCode: 400);
        var order = request.Ids.Select((id, index) => (id, index)).ToDictionary(x => x.id, x => x.index);
        foreach (var row in rows) row.SortOrder = order[row.Id];
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var row = await db.TattooPortfolioImages.FindAsync([id], ct);
        if (row is null) return NotFound();
        db.TattooPortfolioImages.Remove(row);
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    public record CaptionRequest(string? Caption);
    public record ReorderRequest(Guid[] Ids);
}

static class TattooPortfolioStore
{
    public static Task<List<PortfolioCard>> Catalog(AppDbContext db, CancellationToken ct) =>
        db.TattooPortfolioImages.AsNoTracking()
            .OrderBy(x => x.SortOrder)
            .Select(x => new PortfolioCard(x.Id, x.Caption, x.SortOrder, x.Width, x.Height))
            .ToListAsync(ct);

    public static async Task<IActionResult> SaveFiles(AppDbContext db, ControllerBase controller, IReadOnlyList<IFormFile> files,
        IReadOnlyDictionary<string, string?> captions, bool recordSource, CancellationToken ct)
    {
        var have = recordSource
            ? (await db.TattooPortfolioImages.Where(x => x.SourceName != null).Select(x => x.SourceName!).ToListAsync(ct))
                .ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var next = (await db.TattooPortfolioImages.MaxAsync(x => (int?)x.SortOrder, ct) ?? -1) + 1;
        var created = new List<Guid>();
        var skipped = 0;
        foreach (var file in files)
        {
            var sourceName = Path.GetFileName(file.FileName);
            if (recordSource && have.Contains(sourceName))
            {
                skipped++;
                continue;
            }
            try
            {
                await using var stream = file.OpenReadStream();
                var prepared = await PortfolioImageProcessor.PrepareAsync(stream, ct);
                captions.TryGetValue(file.FileName, out var rawCaption);
                var row = new TattooPortfolioImage
                {
                    Id = Guid.NewGuid(),
                    SortOrder = next++,
                    Caption = PortfolioImageProcessor.NormalizeCaption(rawCaption),
                    ContentType = prepared.ContentType,
                    Image = prepared.Bytes,
                    Width = prepared.Width,
                    Height = prepared.Height,
                    CreatedAt = DateTimeOffset.UtcNow,
                    SourceName = recordSource ? sourceName : null
                };
                db.TattooPortfolioImages.Add(row);
                created.Add(row.Id);
                if (recordSource) have.Add(sourceName);
            }
            catch (InvalidPortfolioImageException ex)
            {
                return controller.Problem($"{file.FileName}: {ex.Message}", statusCode: 400);
            }
        }
        await db.SaveChangesAsync(ct);
        return controller.Ok(new { ids = created, added = created.Count, skipped });
    }
}

public record PortfolioCard(Guid Id, string? Caption, int SortOrder, int Width, int Height);
