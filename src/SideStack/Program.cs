using SideStack.Configuration;
using SideStack.Contracts;
using SideStack.Runtime;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddOptions<SideStackOptions>()
    .BindConfiguration(SideStackOptions.SectionName);
builder.Services.AddHttpClient();
builder.Services.AddSingleton<CompatibilityStartupState>();
builder.Services.AddSingleton<IApiDocumentSourceReader, ApiDocumentSourceReader>();
builder.Services.AddSingleton<CompatibilityBootstrapper>();
builder.Services.AddHostedService<CompatibilityInitializationHostedService>();
builder.Services.AddSingleton<ApiMappedOperationRouter>();
builder.Services.AddSingleton<DownstreamTargetResolver>();
builder.Services.AddSingleton<RequestCompatibilityTransformer>();
builder.Services.AddSingleton<ResponseCompatibilityTransformer>();
builder.Services.AddSingleton<ProxyForwarder>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/healthz", () => Results.Ok(new { status = "healthy" }));

app.MapGet("/readyz", (CompatibilityStartupState startupState) =>
{
    var summary = startupState.GetSummary();
    return summary.IsReady
        ? Results.Ok(summary)
        : Results.Json(summary, statusCode: StatusCodes.Status503ServiceUnavailable);
});

app.MapGet("/diagnostics/compatibility", (CompatibilityStartupState startupState) =>
{
    var report = startupState.GetDiagnosticsReport();
    return report.HasCompletedInitialization
        ? Results.Ok(report)
        : Results.Json(report, statusCode: StatusCodes.Status503ServiceUnavailable);
});

app.MapGet("/", (CompatibilityStartupState startupState) => Results.Ok(new
{
    name = "SideStack",
    ready = startupState.IsReady,
    initialized = startupState.HasCompletedInitialization
}));

app.MapMethods("/{**path}", ["GET", "POST", "PUT", "DELETE", "PATCH", "HEAD", "OPTIONS"], async (
    HttpContext context,
    CompatibilityStartupState startupState,
    ApiMappedOperationRouter router,
    ProxyForwarder forwarder,
    CancellationToken cancellationToken) =>
{
    if (startupState.Cache is null || !startupState.IsReady)
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await context.Response.WriteAsJsonAsync(startupState.GetSummary(), cancellationToken);
        return;
    }

    var routeMatch = router.TryMatch(
        startupState.Cache,
        context.Request.Method,
        context.Request.Path.Value ?? "/");

    if (routeMatch is null)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    var forwardedResponse = await forwarder.ForwardAsync(context, startupState.Cache, routeMatch, cancellationToken);
    await forwardedResponse.WriteToAsync(context, cancellationToken);
});

app.Run();
