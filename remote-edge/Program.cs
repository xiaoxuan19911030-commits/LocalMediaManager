using System.Net;
using System.Security.Cryptography.X509Certificates;

var builder = WebApplication.CreateBuilder(args);
// Request and HttpClient information logs include query strings; stream tickets must never reach logs.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
builder.Logging.AddFilter("System.Net.Http.HttpClient.upstream", LogLevel.Warning);
string upstream = (Environment.GetEnvironmentVariable("LMM_EDGE_SERVER_ORIGIN") ?? "http://localmediamanager-server:47831").TrimEnd('/');
string listen = Environment.GetEnvironmentVariable("LMM_EDGE_URL") ?? "https://0.0.0.0:47931";
bool allowHttpTest = Environment.GetEnvironmentVariable("LMM_EDGE_ALLOW_HTTP_TEST") == "1";
if (listen.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !allowHttpTest)
    throw new InvalidOperationException("Remote Edge 必须使用 HTTPS；仅隔离测试可设置 LMM_EDGE_ALLOW_HTTP_TEST=1。");
if (!allowHttpTest)
{
    string certificatePath = Environment.GetEnvironmentVariable("LMM_EDGE_CERTIFICATE_PATH") ?? "/certs/edge.crt";
    string certificateKeyPath = Environment.GetEnvironmentVariable("LMM_EDGE_CERTIFICATE_KEY_PATH") ?? "/certs/edge.key";
    if (!File.Exists(certificatePath) || !File.Exists(certificateKeyPath))
        throw new InvalidOperationException("Remote Edge HTTPS 证书不存在。");
    X509Certificate2 certificate = X509Certificate2.CreateFromPemFile(certificatePath, certificateKeyPath);
    builder.WebHost.ConfigureKestrel(options => options.ConfigureHttpsDefaults(https => https.ServerCertificate = certificate));
}
builder.WebHost.UseUrls(listen);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 64 * 1024 * 1024);
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins("http://tauri.localhost", "https://tauri.localhost", "tauri://localhost")
    .AllowAnyHeader().AllowAnyMethod()));
builder.Services.AddHttpClient("upstream", client => client.BaseAddress = new Uri(upstream));
var app = builder.Build();
var window = new RateWindow(60, TimeSpan.FromMinutes(1));
app.UseCors();
app.Use(async (context, next) => {
    if (!window.TryEnter()) { context.Response.StatusCode = 429; await context.Response.WriteAsJsonAsync(new { code = "EDGE_RATE_LIMIT" }); return; }
    if (context.Request.ContentLength is > 64 * 1024 * 1024) { context.Response.StatusCode = 413; return; }
    context.Request.Headers.Remove("X-LMM-Session");
    foreach (string header in context.Request.Headers.Keys.Where(k => k.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase) || k.Equals("Forwarded", StringComparison.OrdinalIgnoreCase)).ToArray()) context.Request.Headers.Remove(header);
    await next();
});
app.Run(async context => {
    if (!(context.Request.Path.StartsWithSegments("/api") || context.Request.Path.Equals("/health"))) { context.Response.StatusCode = 404; return; }
    var client = context.RequestServices.GetRequiredService<IHttpClientFactory>().CreateClient("upstream");
    using var request = new HttpRequestMessage(new HttpMethod(context.Request.Method), context.Request.PathBase + context.Request.Path + context.Request.QueryString);
    if (context.Request.ContentLength is > 0 || context.Request.Headers.ContainsKey("Transfer-Encoding")) request.Content = new StreamContent(context.Request.Body);
    foreach (var pair in context.Request.Headers) {
        if (pair.Key.Equals("Host", StringComparison.OrdinalIgnoreCase) || pair.Key.Equals("X-LMM-Session", StringComparison.OrdinalIgnoreCase) || pair.Key.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase) || pair.Key.Equals("Forwarded", StringComparison.OrdinalIgnoreCase)) continue;
        if (!request.Headers.TryAddWithoutValidation(pair.Key, pair.Value.ToArray()) && request.Content is not null) request.Content.Headers.TryAddWithoutValidation(pair.Key, pair.Value.ToArray());
    }
    using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, context.RequestAborted);
    context.Response.StatusCode = (int)response.StatusCode;
    foreach (var pair in response.Headers) context.Response.Headers[pair.Key] = pair.Value.ToArray();
    foreach (var pair in response.Content.Headers) context.Response.Headers[pair.Key] = pair.Value.ToArray();
    context.Response.Headers.Remove("transfer-encoding");
    if (context.Request.Method.Equals("HEAD", StringComparison.OrdinalIgnoreCase)) return;
    await response.Content.CopyToAsync(context.Response.Body, context.RequestAborted);
});
await app.RunAsync();

sealed class RateWindow
{
    private readonly int _limit; private readonly TimeSpan _period; private int _count; private DateTimeOffset _reset = DateTimeOffset.UtcNow;
    public RateWindow(int limit, TimeSpan period) { _limit = limit; _period = period; }
    public bool TryEnter() { lock (this) { if (DateTimeOffset.UtcNow >= _reset + _period) { _count = 0; _reset = DateTimeOffset.UtcNow; } return ++_count <= _limit; } }
}
