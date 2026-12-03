using Commerce.Infrastructure.Services;

namespace Commerce.Api.Endpoints;

public static class MediaEndpoints
{
    public static void MapMediaEndpoints(this IEndpointRouteBuilder app)
    {
        var media = app.MapGroup("/api/v1/media").WithTags("Media");

        media.MapGet("", async (MediaService service, CancellationToken ct) =>
            Results.Ok(await service.ListAsync(ct))).RequireAuthorization("Member");

        media.MapPost("", async (HttpRequest request, MediaService service, CancellationToken ct) =>
        {
            if (!request.HasFormContentType)
                return Results.BadRequest(new
                {
                    error = new { code = "VALIDATION_ERROR", message = "Send a multipart form with an image file." }
                });

            var form = await request.ReadFormAsync(ct);
            var file = form.Files.GetFile("file");
            if (file is null || file.Length == 0)
                return Results.BadRequest(new
                {
                    error = new { code = "VALIDATION_ERROR", message = "Attach an image in the 'file' field." }
                });

            await using var stream = file.OpenReadStream();
            var asset = await service.SaveAsync(stream, file.FileName, file.ContentType, file.Length,
                form["altText"], ct);
            return Results.Created($"/api/v1/media/{asset.Id}", asset);
        }).RequireAuthorization("Manager");

        media.MapDelete("/{id:guid}", async (Guid id, MediaService service, CancellationToken ct) =>
        {
            await service.DeleteAsync(id, ct);
            return Results.NoContent();
        }).RequireAuthorization("Manager");
    }
}
