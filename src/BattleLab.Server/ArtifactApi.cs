using System.Globalization;
using System.Text.Json;
using BattleLab.Runtime;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;

namespace BattleLab.Server;

internal static class ArtifactApi
{
    private static readonly string[] Kinds = ["content", "lineup", "scenario", "analysis-definition", "analysis",
        "inverse-search", "gear-optimization", "kifu", "account-snapshot", "execution"];

    public static void Map(WebApplication app)
    {
        var routes = app.MapGroup("/api/v1/resources").WithTags("Saved resources");
        routes.MapGet("", List).WithName("ListArtifacts").Produces<ArtifactPage>().ProducesProblem(400);
        routes.MapGet("/{id:guid}", Get).WithName("GetArtifact").Produces<Artifact>().ProducesProblem(404);
        routes.MapPost("", Create).WithName("CreateArtifact").Produces<Artifact>(201).ProducesProblem(400)
            .ProducesProblem(422).ProducesProblem(503);
        routes.MapPut("/{id:guid}", Update).WithName("UpdateArtifact").Produces<Artifact>().ProducesProblem(400)
            .ProducesProblem(404).ProducesProblem(409).ProducesProblem(412).ProducesProblem(422)
            .ProducesProblem(428).ProducesProblem(503);
        routes.MapDelete("/{id:guid}", Delete).WithName("DeleteArtifact").Produces(204).ProducesProblem(400)
            .ProducesProblem(404).ProducesProblem(409).ProducesProblem(412).ProducesProblem(428).ProducesProblem(503);
        routes.MapPost("/{id:guid}/rerun", Rerun).WithName("RerunArtifact").Produces<RunRecord>(201)
            .ProducesProblem(404).ProducesProblem(409).ProducesProblem(503);
        routes.AddEndpointFilter(async (context, next) =>
        {
            try { return await next(context); }
            catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6 or 10 or 13 or 14 or 8)
            {
                return Problem(503, "Local SQLite storage is unavailable.");
            }
        });
    }

    private static IResult List(ArtifactStore store, string? kind, int? offset, int? limit)
    {
        if ((kind is not null && !Kinds.Contains(kind)) || offset is < 0 or > 1_000_000 || limit is < 1 or > 100)
            return Problem(400, "Invalid kind or page range.");
        return Results.Ok(store.List(kind, offset ?? 0, limit ?? 20));
    }

    private static IResult Get(Guid id, ArtifactStore store, HttpContext ctx) =>
        store.Get(id) is { } artifact ? Output(ctx, artifact, 200) : Problem(404, "Saved resource not found.");

    private static IResult Create(ArtifactInput input, ArtifactStore store, RuntimeExecutor executor, HttpContext ctx) =>
        Save(input, store, executor, ctx, null, null);

    private static IResult Update(Guid id, ArtifactInput input, ArtifactStore store, RuntimeExecutor executor, HttpContext ctx,
        [FromHeader(Name = "If-Match")] string? ifMatch) =>
        ExpectedVersion(ifMatch, out var version) is { } error ? error : Save(input, store, executor, ctx, id, version);

    private static IResult Delete(Guid id, ArtifactStore store, [FromHeader(Name = "If-Match")] string? ifMatch)
    {
        if (ExpectedVersion(ifMatch, out var version) is { } error) return error;
        var status = store.Delete(id, version);
        return status == 204 ? Results.NoContent() : MutationError(status);
    }

    private static IResult Save(ArtifactInput input, ArtifactStore store, RuntimeExecutor executor, HttpContext ctx,
        Guid? id, long? version)
    {
        if (input.Kind is "execution" || !Kinds.Contains(input.Kind) || string.IsNullOrWhiteSpace(input.Name) ||
            input.Name.Length > 160 || input.Description?.Length > 2000)
            return Problem(400, "Invalid resource kind, name or description.");
        if (input.Body is { ValueKind: not (JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.Null) })
            return Problem(400, "Artifact body must be a JSON object or array.");
        if (input.Kind == "kifu" && (input.Body is not { ValueKind: JsonValueKind.Object } kifu ||
            !kifu.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String ||
            !format.ValueEquals("battlelab-kifu")))
            return Problem(400, "Supply the battlelab-kifu body and a batch replay request.");
        try
        {
            if (input.Body is { } body) ReplayPayload.CheckPrivateFields(body);
            if (input.Kind == "account-snapshot" && input.Body is { ValueKind: not JsonValueKind.Null })
                return Problem(400, "Account snapshots are built from the allowlisted Import request.");
            input = input with { Request = ReplayPayload.Request(input.Kind, input.Request) };
        }
        catch (Exception error) when (error is ArgumentException or JsonException or InvalidOperationException
                                      or KeyNotFoundException or FormatException or OverflowException)
        {
            return Problem(400, "Invalid archive payload or replay request.");
        }
        JsonElement? result = null;
        string? engine = null;
        if (input.Kind == "kifu" && input.Body is { } record && record.TryGetProperty("engine", out var recordedEngine) &&
            recordedEngine.ValueKind == JsonValueKind.String && recordedEngine.GetString() is { Length: <= 160 } metadata)
            engine = metadata;
        if (input.Kind == "account-snapshot")
        {
            var run = executor.Execute(new RuntimeSession(), input.Request!.Value.GetRawText(), ctx.RequestAborted);
            if (run is null) return Problem(503, "Runtime execution capacity reached.");
            using var envelope = JsonDocument.Parse(run.Response);
            if (!envelope.RootElement.GetProperty("ok").GetBoolean())
                return Problem(422, "The account snapshot could not be imported.");
            result = envelope.RootElement.Clone();
            engine = run.Engine;
        }
        var hash = ContentHash(input.Request);
        if (id is null) return Output(ctx, store.Create(input, result, engine, hash)!, 201);
        var update = store.Update(id.Value, version!.Value, input, result, engine, hash);
        return update.Artifact is { } artifact ? Output(ctx, artifact, 200) : MutationError(update.Status);
    }

    private static IResult Rerun(Guid id, ArtifactStore store, RuntimeExecutor executor, HttpContext context)
    {
        var original = store.Get(id);
        if (original is null) return Problem(404, "Saved resource not found.");
        if (original.Request is not { } request) return Problem(409, "The resource has no executable replay request.");
        var execution = executor.Execute(new RuntimeSession(), request.GetRawText(), context.RequestAborted);
        if (execution is null) return Problem(503, "Runtime execution capacity reached.");
        context.RequestAborted.ThrowIfCancellationRequested();
        using var response = JsonDocument.Parse(execution.Response);
        var hash = ContentHash(request);
        var result = store.Create(new ArtifactInput("execution", original.Metadata.Name, original.Metadata.Description, null, request),
            response.RootElement, execution.Engine, hash, original.Metadata);
        if (result is null) return Problem(409, "The source changed while the replay was running.");
        var observedHash = original.Metadata.SourceId is { } prior ? store.Get(prior)?.Metadata.ContentHash : original.Metadata.ContentHash;
        context.Response.Headers.ETag = Tag(result.Metadata.Version);
        context.Response.Headers.Location = $"/api/v1/resources/{result.Metadata.Id}";
        return Results.Json(new RunRecord(result, original.Metadata.Engine is { } engine ? engine != execution.Engine : null,
            observedHash is { } previous ? previous != hash : null), statusCode: 201);
    }

    private static string? ContentHash(JsonElement? request)
    {
        if (request is not { } value) return null;
        if (!value.TryGetProperty("documents", out var documents))
            return value.TryGetProperty("files", out var files) ? RuntimeApi.Hash(files) : null;
        if (value.TryGetProperty("inventory", out var inventory))
            return RuntimeApi.Hash(JsonSerializer.SerializeToElement(new { documents, inventory }));
        return RuntimeApi.Hash(documents);
    }

    private static IResult Output(HttpContext context, Artifact artifact, int status)
    {
        context.Response.Headers.ETag = Tag(artifact.Metadata.Version);
        if (status == 201) context.Response.Headers.Location = $"/api/v1/resources/{artifact.Metadata.Id}";
        return Results.Json(artifact, statusCode: status);
    }

    private static string Tag(long version) => $"\"{version.ToString(CultureInfo.InvariantCulture)}\"";
    private static IResult? ExpectedVersion(string? raw, out long version)
    {
        version = 0;
        if (string.IsNullOrEmpty(raw)) return Problem(428, "Supply a version using If-Match.");
        if (raw.Length < 3 || raw[0] != '"' || raw[^1] != '"' ||
            !long.TryParse(raw.AsSpan(1, raw.Length - 2), NumberStyles.None, CultureInfo.InvariantCulture, out version) ||
            version <= 0 || raw != Tag(version)) return Problem(400, "If-Match must contain one strong resource version.");
        return null;
    }

    private static IResult MutationError(int status) => status switch
    {
        404 => Problem(404, "Saved resource not found."),
        412 => Problem(412, "Saved resource version has changed."),
        _ => Problem(409, "Resource has dependents or its kind is immutable.")
    };

    private static IResult Problem(int status, string title) => Results.Problem(statusCode: status, title: title);
}
