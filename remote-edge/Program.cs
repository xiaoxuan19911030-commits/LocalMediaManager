using System.Net;
using Microsoft.AspNetCore.Http.Features;
using LocalMediaManager.RemoteEdge;

var builder = WebApplication.CreateBuilder(args);
// Request and HttpClient information logs include query strings; stream tickets must never reach logs.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
builder.Logging.AddFilter("System.Net.Http.HttpClient.upstream", LogLevel.Warning);
string upstream = (Environment.GetEnvironmentVariable("LMM_EDGE_SERVER_ORIGIN") ?? "http://localmediamanager-server:47831").TrimEnd('/');
string listen = Environment.GetEnvironmentVariable("LMM_EDGE_URL") ?? "https://0.0.0.0:47931";
bool allowHttpTest = Environment.GetEnvironmentVariable("LMM_EDGE_ALLOW_HTTP_TEST") == "1";
bool lanOnly = Environment.GetEnvironmentVariable("LMM_EDGE_LAN_ONLY") != "0";
if (listen.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !allowHttpTest)
    throw new InvalidOperationException("Remote Edge 必须使用 HTTPS；仅隔离测试可设置 LMM_EDGE_ALLOW_HTTP_TEST=1。");

EdgeCertificateManager? certManager = null;
if (!allowHttpTest)
{
    string caCertPath = Environment.GetEnvironmentVariable("LMM_EDGE_CA_CERTIFICATE_PATH") ?? "/certs/lmm-local-ca.crt";
    string caKeyPath = Environment.GetEnvironmentVariable("LMM_EDGE_CA_CERTIFICATE_KEY_PATH") ?? "/certs/lmm-local-ca.key";
    string certificatePath = Environment.GetEnvironmentVariable("LMM_EDGE_CERTIFICATE_PATH") ?? "/certs/edge-ca.crt";
    string certificateKeyPath = Environment.GetEnvironmentVariable("LMM_EDGE_CERTIFICATE_KEY_PATH") ?? "/certs/edge-ca.key";
    string[] configuredHosts = (Environment.GetEnvironmentVariable("LMM_EDGE_CERTIFICATE_HOSTNAMES") ?? "localmediamanager-remote-edge")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    certManager = new EdgeCertificateManager(caCertPath, caKeyPath, certificatePath, certificateKeyPath, configuredHosts);
    builder.WebHost.ConfigureKestrel(options => options.ConfigureHttpsDefaults(https =>
    {
        https.ServerCertificateSelector = (_, hostName) => certManager.SelectCertificate(hostName);
    }));
}
builder.WebHost.UseUrls(listen);
// Enforce path-scoped request limits explicitly in middleware (2 GiB backup upload, 65 MiB image upload, 64 MiB default).
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = null);
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins("http://tauri.localhost", "https://tauri.localhost", "tauri://localhost")
    .AllowAnyHeader().AllowAnyMethod()));
builder.Services.AddHttpClient("upstream", client =>
{
    client.BaseAddress = new Uri(upstream);
    client.Timeout = Timeout.InfiniteTimeSpan;
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    UseCookies = false,
    AllowAutoRedirect = false,
    ConnectTimeout = TimeSpan.FromSeconds(10),
    PooledConnectionLifetime = TimeSpan.FromMinutes(2),
});

var app = builder.Build();
if (certManager is not null)
{
    app.Lifetime.ApplicationStopping.Register(() => certManager.Dispose());
    var leaf = certManager.CurrentLeafCertificate;
    var ca = certManager.RootCaCertificate;
    app.Logger.LogInformation(
        "Remote Edge TLS ready. leafThumbprint={LeafThumbprint} leafExpiresUtc={LeafExpires:O} caThumbprint={CaThumbprint} caExpiresUtc={CaExpires:O}",
        leaf.Thumbprint, leaf.NotAfter.ToUniversalTime(), ca?.Thumbprint ?? "external", ca?.NotAfter.ToUniversalTime());
}

var rateLimiter = new EdgeRateLimiter();
app.UseCors();
app.Use(async (context, next) =>
{
    string clientAddress = context.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "unknown";
    if (lanOnly && !EdgeLanAccess.IsAllowed(context.Connection.RemoteIpAddress))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new { code = "LAN_ONLY", message = "Remote Bridge 仅允许局域网访问。" });
        return;
    }
    if (certManager is not null && context.Request.Host.HasValue)
    {
        if (certManager.EnsurePrivateIpSan(context.Request.Host.Value))
            app.Logger.LogInformation("Remote Edge renewed leaf certificate to include LAN host {Host}.", context.Request.Host.Host);
    }
    EdgeRateLimitDecision decision = rateLimiter.TryEnter(clientAddress, context.Request.Path.Value);
    if (!decision.Allowed)
    {
        app.Logger.LogWarning(
            "Remote Edge rate limit rejected {Category} request. path={Path} count={Count} limit={Limit} windowSeconds={WindowSeconds}",
            decision.Category, context.Request.Path.Value, decision.Count, decision.Limit, decision.Window.TotalSeconds);
        context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        context.Response.Headers.RetryAfter = Math.Max(1, Math.Ceiling(decision.RetryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        await context.Response.WriteAsJsonAsync(new { code = "EDGE_RATE_LIMIT" });
        return;
    }
    long maxBodyBytes = EdgeRequestPolicy.MaxBodyBytesForPath(context.Request.Path.Value);
    var bodySizeFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
    if (bodySizeFeature is { IsReadOnly: false }) bodySizeFeature.MaxRequestBodySize = maxBodyBytes;
    if (context.Request.ContentLength is long contentLength && contentLength > maxBodyBytes)
    {
        context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        return;
    }
    context.Request.Headers.Remove("X-LMM-Session");
    context.Request.Headers.Remove("X-LMM-LAN-ACCESS");
    foreach (string header in context.Request.Headers.Keys.Where(k => k.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase) || k.Equals("Forwarded", StringComparison.OrdinalIgnoreCase)).ToArray())
        context.Request.Headers.Remove(header);
    await next();
});

app.Run(async context =>
{
    // Read-only public CA certificate download (LAN-gated, never serves private keys)
    // so Windows clients can import the 20-year private Root CA once.
    if (context.Request.Path.Equals("/ca.crt", StringComparison.OrdinalIgnoreCase)
        && HttpMethods.IsGet(context.Request.Method)
        && certManager is not null
        && File.Exists(certManager.CaCertificatePath))
    {
        context.Response.ContentType = "application/x-x509-ca-cert";
        context.Response.Headers.ContentDisposition = "attachment; filename=\"lmm-local-ca.crt\"";
        context.Response.Headers.CacheControl = "no-store";
        await context.Response.SendFileAsync(certManager.CaCertificatePath, context.RequestAborted);
        return;
    }
    if (!(context.Request.Path.StartsWithSegments("/api") || context.Request.Path.Equals("/health")))
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }
    var client = context.RequestServices.GetRequiredService<IHttpClientFactory>().CreateClient("upstream");
    using var request = new HttpRequestMessage(new HttpMethod(context.Request.Method), context.Request.PathBase + context.Request.Path + context.Request.QueryString);
    if (context.Request.ContentLength is > 0 || context.Request.Headers.ContainsKey("Transfer-Encoding"))
        request.Content = new StreamContent(context.Request.Body);
    foreach (var pair in context.Request.Headers)
    {
        if (pair.Key.Equals("Host", StringComparison.OrdinalIgnoreCase) || pair.Key.Equals("X-LMM-Session", StringComparison.OrdinalIgnoreCase) || pair.Key.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase) || pair.Key.Equals("Forwarded", StringComparison.OrdinalIgnoreCase)) continue;
        if (!request.Headers.TryAddWithoutValidation(pair.Key, pair.Value.ToArray()) && request.Content is not null)
            request.Content.Headers.TryAddWithoutValidation(pair.Key, pair.Value.ToArray());
    }
    request.Headers.TryAddWithoutValidation("X-LMM-LAN-ACCESS", "1");
    try
    {
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, context.RequestAborted);
        context.Response.StatusCode = (int)response.StatusCode;
        foreach (var pair in response.Headers) context.Response.Headers[pair.Key] = pair.Value.ToArray();
        foreach (var pair in response.Content.Headers) context.Response.Headers[pair.Key] = pair.Value.ToArray();
        context.Response.Headers.Remove("transfer-encoding");
        if (context.Request.Method.Equals("HEAD", StringComparison.OrdinalIgnoreCase)) return;
        await response.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
    }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
    {
        // Client closed connection (e.g., stopped video stream or navigated away).
    }
    catch (HttpRequestException error)
    {
        app.Logger.LogWarning("Remote Edge upstream request failed for {Path}: {Error}", context.Request.Path.Value, error.Message);
        if (!context.Response.HasStarted)
        {
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
            await context.Response.WriteAsJsonAsync(new { code = "UPSTREAM_UNAVAILABLE", message = "上游媒体服务暂时不可用，请稍后重试。" });
        }
    }
});
await app.RunAsync();
