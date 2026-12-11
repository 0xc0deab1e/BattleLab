using System.Net;
using BattleLab.Server;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);
var port = builder.Configuration.GetValue("BattleLab:Port", 5080);
var browserOrigin = builder.Configuration["BattleLab:BrowserOrigin"];
if (browserOrigin is not null &&
    (!Uri.TryCreate(browserOrigin, UriKind.Absolute, out var origin) || !origin.IsLoopback ||
     origin.Scheme is not ("http" or "https") || origin.GetLeftPart(UriPartial.Authority) != browserOrigin))
    throw new InvalidOperationException("BattleLab:BrowserOrigin must be an exact loopback HTTP origin.");

// Ignore configured Kestrel endpoints. This host has one loopback listener.
builder.WebHost.ConfigureKestrel(options =>
{
    options.Configure(new ConfigurationBuilder().Build());
    options.Listen(IPAddress.Loopback, port);
    options.Limits.MaxRequestBodySize = RuntimeApi.ImportBytes;
});
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<RuntimeExecutor>();
builder.Services.AddSingleton<SessionStore>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<SessionStore>());
builder.Services.AddSingleton<ArtifactStore>();
var app = builder.Build();
app.UseExceptionHandler();
app.Use(async (context, next) =>
{
    var host = context.Request.Host.Host;
    if (!IPAddress.IsLoopback(context.Connection.RemoteIpAddress ?? IPAddress.None) ||
        !(host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host == "127.0.0.1" || host == "[::1]"))
    {
        await Results.Problem(statusCode: 403, title: "Loopback access required.").ExecuteAsync(context);
        return;
    }
    var clientOrigin = context.Request.Headers.Origin.ToString();
    var ownOrigin = $"{context.Request.Scheme}://{context.Request.Host}";
    if ((clientOrigin.Length != 0 && clientOrigin != ownOrigin && clientOrigin != browserOrigin) ||
        (context.Request.Headers["Sec-Fetch-Site"] == "cross-site" && (browserOrigin is null || clientOrigin != browserOrigin)))
    {
        await Results.Problem(statusCode: 403, title: "Browser origin rejected.").ExecuteAsync(context);
        return;
    }
    context.Response.Headers.CacheControl = "no-store";
    await next(context);
});

app.MapOpenApi();
RuntimeApi.Map(app);
ArtifactApi.Map(app);
if (builder.Configuration["BattleLab:StaticRoot"] is { Length: > 0 } staticRoot)
{
    var webRoot = new PhysicalFileProvider(Path.GetFullPath(staticRoot));
    app.Lifetime.ApplicationStopped.Register(webRoot.Dispose);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = webRoot });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = webRoot });
}
app.Services.GetRequiredService<ArtifactStore>().Migrate();
app.Run();
