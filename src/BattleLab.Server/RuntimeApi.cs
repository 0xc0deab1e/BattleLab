using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BattleLab.Runtime;
using Microsoft.AspNetCore.Http.Features;

namespace BattleLab.Server;

internal sealed record RuntimeExecution(string Response, string Engine, double HandleMilliseconds);

internal sealed class RuntimeExecutor
{
    private readonly SemaphoreSlim slots = new(Math.Clamp(Environment.ProcessorCount / 2, 1, 4));

    public RuntimeExecution? Execute(RuntimeSession runtime, string request, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (!slots.Wait(0)) return null;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            var start = Stopwatch.GetTimestamp();
            var result = runtime.Handle(request);
            return new(result, runtime.EngineVersion, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        finally
        {
            slots.Release();
        }
    }
}

internal static class RuntimeApi
{
    internal const long ImportBytes = 24 * 1024 * 1024;
    private const long StandardBytes = 2_000_000;
    internal static readonly string[] Stateless = ["ping", "validate", "catalog", "batch", "analyze_turn_order",
        "analyze_prefix", "diagnose_analysis", "analyze_conditions", "inverse_search", "optimize_gear", "optimize_party", "import_outerplane",
        "optimize_joint", "optimize_multi_party", "evaluate_opponents", "evaluate_opponent_team_specs", "find_battle_boundaries", "search_policy"];
    private static readonly string[] Stateful = ["prepare", "advance", "submit", "inspect", "release", "search_policy_from_decision"];

    public static void Map(WebApplication app)
    {
        var api = app.MapGroup("/api/v1");
        foreach (var operation in Stateless)
        {
            api.MapPost($"/execute/{operation}", (HttpContext context, RuntimeExecutor executor) =>
                Call(context, executor, operation, null))
                .WithName(operation).WithTags("Runtime").Accepts<JsonElement>("application/json")
                .Produces<JsonElement>().ProducesProblem(400).ProducesProblem(413).ProducesProblem(415).ProducesProblem(503);
        }
        api.MapPost("/sessions", (SessionStore sessions) => sessions.Create() is { } info
            ? Results.Json(info, statusCode: 201) : Problem(429))
            .WithName("CreateSession").WithTags("Sessions").Produces<SessionInfo>(201).ProducesProblem(429);
        api.MapDelete("/sessions/{id:guid}", (Guid id, SessionStore sessions) =>
            sessions.Delete(id) is var status && status == 204 ? Results.NoContent() : Problem(status))
            .WithName("DeleteSession").WithTags("Sessions").Produces(204).ProducesProblem(404).ProducesProblem(409);
        foreach (var operation in Stateful)
        {
            api.MapPost($"/sessions/{{id:guid}}/execute/{operation}",
                (Guid id, HttpContext context, RuntimeExecutor executor, SessionStore sessions) =>
                    Call(context, executor, operation, () => sessions.Acquire(id)))
                .WithName(operation).WithTags("Sessions").Accepts<JsonElement>("application/json")
                .Produces<JsonElement>().ProducesProblem(400).ProducesProblem(404).ProducesProblem(409)
                .ProducesProblem(413).ProducesProblem(415).ProducesProblem(503);
        }
    }

    internal static string Hash(JsonElement data) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(data.GetRawText())));

    private static IResult Problem(int status) => Results.Problem(statusCode: status, title: status switch
    {
        400 => "Invalid JSON request or operation.",
        404 => "Unknown or expired execution session.",
        409 => "Execution session is busy.",
        413 => "HTTP request exceeds the size limit.",
        415 => "Use application/json.",
        429 => "Execution session capacity reached.",
        _ => "Runtime execution capacity reached."
    });

    private static async Task<IResult> Call(HttpContext context, RuntimeExecutor executor, string operation,
        Func<(SessionStore.Lease? Lease, int Error)>? acquire)
    {
        if (!context.Request.HasJsonContentType()) return Problem(415);
        var bytes = operation is "import_outerplane" or "optimize_gear" or "optimize_joint" or "optimize_multi_party" or "evaluate_opponent_team_specs"
            ? ImportBytes : StandardBytes;
        if (context.Request.ContentLength > bytes) return Problem(413);
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = bytes;
        var started = Stopwatch.GetTimestamp();
        JsonDocument document;
        try { document = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted); }
        catch (BadHttpRequestException error) when (error.StatusCode == 413) { return Problem(413); }
        catch (JsonException) { return Problem(400); }
        using (document)
        {
            var payload = document.RootElement;
            if (payload.ValueKind != JsonValueKind.Object) return Problem(400);
            var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var property in payload.EnumerateObject())
                if (!fields.TryAdd(property.Name, property.Value)) return Problem(400);
            if (fields.TryGetValue("op", out var supplied) &&
                (supplied.ValueKind != JsonValueKind.String || !supplied.ValueEquals(operation))) return Problem(400);
            var request = fields.ContainsKey("op") ? payload.GetRawText() : "{" + JsonSerializer.Serialize("op") + ":" +
                JsonSerializer.Serialize(operation) + (fields.Count == 0 ? "}" : "," + payload.GetRawText()[1..]);
            var admission = acquire?.Invoke();
            if (admission is { Lease: null } denied) return Problem(denied.Error);
            using var lease = admission?.Lease;
            var execution = executor.Execute(lease?.Runtime ?? new RuntimeSession(), request, context.RequestAborted);
            if (execution is null) return Problem(503);
            context.Response.Headers["X-BattleLab-Engine"] = execution.Engine;
            if (fields.TryGetValue("documents", out var documents))
                context.Response.Headers["X-BattleLab-Content"] = Hash(documents);
            var total = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            context.Response.Headers["Server-Timing"] = FormattableString.Invariant(
                $"runtime;dur={execution.HandleMilliseconds:F3}, app;dur={total:F3}");
            var log = context.RequestServices.GetRequiredService<ILogger<RuntimeExecutor>>();
            log.LogInformation("Runtime {Operation}, stateful {Stateful}, execution {DurationMs:F3} ms, request {RequestId}",
                operation, lease is not null, execution.HandleMilliseconds, context.TraceIdentifier);
            return Results.Content(execution.Response, "application/json", Encoding.UTF8);
        }
    }
}
