using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OaseBridge;

var optionsPath = Environment.GetEnvironmentVariable("OASE_OPTIONS_FILE") ?? "/data/options.json";
string? token = Environment.GetEnvironmentVariable("OASE_API_TOKEN");
if (string.IsNullOrEmpty(token) && File.Exists(optionsPath))
{
    using var options = JsonDocument.Parse(File.ReadAllText(optionsPath));
    if (options.RootElement.TryGetProperty("api_token", out var t)) token = t.GetString();
}
if (string.IsNullOrWhiteSpace(token))
{
    Console.Error.WriteLine("OASE_API_TOKEN or App api_token option is required.");
    return 1;
}
if (args.Contains("--offline-test")) return OfflineCheck.Run();
var builder = WebApplication.CreateBuilder(args);
// Do not log request URLs, headers, bodies, credentials, or vendor exceptions.
builder.Logging.ClearProviders();
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 4096);
var app = builder.Build();
var libraries = new OriginalLibraries(Environment.GetEnvironmentVariable("OASE_DLL_DIR") ?? "/share/oase-dlls");
var gate = new SemaphoreSlim(1, 1);
app.Use(async (ctx, next) =>
{
    var supplied = ctx.Request.Headers.Authorization.ToString();
    var expected = "Bearer " + token;
    if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(supplied)), SHA256.HashData(Encoding.UTF8.GetBytes(expected))))
    {
        ctx.Response.StatusCode = 401;
        await ctx.Response.WriteAsJsonAsync(new { error = "unauthorized" });
        return;
    }
    try { await next(ctx); }
    catch (Exception) when (!ctx.Response.HasStarted)
    {
        ctx.Response.StatusCode = 400;
        await ctx.Response.WriteAsJsonAsync(new { error = "invalid_request" });
    }
});
app.MapGet("/health", () => libraries.Ready
    ? Results.Json(new { ready = true, backend = "original_dll", hardware_verified = false })
    : Results.Json(new { ready = false, error = libraries.Error }, statusCode: 503));
foreach (var operation in new[] { "state", "socket", "dimmer" })
{
    var op = operation;
    app.MapPost("/api/" + op, async (DeviceRequest request, HttpContext ctx) =>
    {
        if (!RequestValidation.Valid(request, op)) return Results.Json(new { error = "invalid_request" }, statusCode: 400);
        if (!libraries.Ready) return Results.Json(new { error = libraries.Error }, statusCode: 503);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        bool held = false;
        try
        {
            await gate.WaitAsync(timeout.Token);
            held = true;
            return Results.Json(await DeviceTransport.Execute(libraries, request, op, Environment.GetEnvironmentVariable("OASE_CERT_DIR") ?? "/data/certs", timeout.Token));
        }
        catch (OperationCanceledException) { return Results.Json(new { error = "device_timeout" }, statusCode: 504); }
        catch (UnauthorizedAccessException) { return Results.Json(new { error = "device_authentication_failed" }, statusCode: 502); }
        catch (Exception) { return Results.Json(new { error = "device_communication_failed" }, statusCode: 502); }
        finally { if (held) gate.Release(); }
    });
}
await app.RunAsync();
return 0;

namespace OaseBridge
{
    public sealed record DeviceRequest(string? Host, string? Password, int? Socket, bool? On, int? Level);
    public sealed record DeviceState(bool[] Sockets, int Dimmer);
    public static class RequestValidation
    {
        public static bool Valid(DeviceRequest r, string operation)
        {
            if (r.Host is null || !IPAddress.TryParse(r.Host, out var address) || address.AddressFamily != AddressFamily.InterNetwork || address.ToString() != r.Host) return false;
            var b = address.GetAddressBytes();
            // RFC1918 and link-local only. Exclude network/broadcast-like endpoints and cloud metadata.
            if (!(b[0] == 10 || b[0] == 172 && b[1] >= 16 && b[1] <= 31 || b[0] == 192 && b[1] == 168 || b[0] == 169 && b[1] == 254)) return false;
            if (b[3] is 0 or 255 || r.Host == "169.254.169.254") return false;
            if (r.Password is null || r.Password.Length > 64 || r.Password.Any(c => c < 32 || c > 126)) return false;
            return operation switch
            {
                "state" => true,
                "socket" => r.Socket is >= 0 and <= 2 && r.On.HasValue,
                "dimmer" => r.Level is >= 0 and <= 255,
                _ => false
            };
        }
    }
}
