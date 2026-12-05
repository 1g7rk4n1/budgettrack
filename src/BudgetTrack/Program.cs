using System.Threading.RateLimiting;
using BudgetTrack.Models;
using BudgetTrack.Services;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

// Render vb. bulut ortamlarının verdiği dinamik PORT değişkenini dinle
var port = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(port))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
}

// Ters vekil (Reverse Proxy) arkasında HTTPS ve gerçek istemci IP'si
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// DI kayıtları (JWT gizli anahtarı ortam değişkeninden okunur, yoksa güvenli varsayılan kullanılır)
var dataPath = Path.Combine(builder.Environment.ContentRootPath, "data", "finance.json");
var jwtSecret = Environment.GetEnvironmentVariable("JWT_SECRET") ?? "BudgetTrack-2026-Super-Secret-Key-Change-In-Prod!";

builder.Services.AddSingleton<IFinanceRepository>(_ => new JsonFileFinanceRepository(dataPath));
builder.Services.AddSingleton(_ => new JwtTokenService(jwtSecret));
builder.Services.AddSingleton<FinanceService>();

// Giriş/Kayıt uç noktalarında brute-force (şifre deneme) koruması
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
    {
        context.HttpContext.Response.ContentType = "application/json; charset=utf-8";
        await context.HttpContext.Response.WriteAsJsonAsync(new
        {
            error = "Çok fazla giriş denemesi yaptınız. Lütfen 1 dakika sonra tekrar deneyin."
        }, token);
    };

    options.AddPolicy("auth-policy", httpContext =>
    {
        var ip = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(ip, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 15,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        });
    });
});

var app = builder.Build();

app.UseForwardedHeaders();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();

// Bearer JWT başlığını doğrulayan yardımcı fonksiyon
static TokenPayload? Authenticate(HttpRequest request, JwtTokenService jwt)
{
    var authHeader = request.Headers.Authorization.ToString();
    if (string.IsNullOrWhiteSpace(authHeader) || !authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
    {
        return null;
    }

    var token = authHeader["Bearer ".Length..].Trim();
    return jwt.ValidateToken(token);
}

static IResult UnauthorizedJson() =>
    Results.Json(new { error = "Oturumunuz geçersiz veya süresi dolmuş. Lütfen tekrar giriş yapın." }, statusCode: 401);

// Sağlık kontrolü
app.MapGet("/api/health", () => Results.Ok(new
{
    status = "healthy",
    service = "BudgetTrack",
    version = "1.0.0",
    timestampUtc = DateTime.UtcNow
}));

// --- KİMLİK DOĞRULAMA (AUTH) ---
app.MapPost("/api/auth/register", async (RegisterRequest request, FinanceService service) =>
{
    var res = await service.RegisterAsync(request);
    return res.IsSuccess
        ? Results.Json(res.Data, statusCode: 201)
        : Results.Json(new { error = res.Error }, statusCode: res.StatusCode);
}).RequireRateLimiting("auth-policy");

app.MapPost("/api/auth/login", async (LoginRequest request, FinanceService service) =>
{
    var res = await service.LoginAsync(request);
    return res.IsSuccess
        ? Results.Ok(res.Data)
        : Results.Json(new { error = res.Error }, statusCode: res.StatusCode);
}).RequireRateLimiting("auth-policy");

app.MapGet("/api/auth/me", (HttpRequest req, JwtTokenService jwt) =>
{
    var user = Authenticate(req, jwt);
    return user is null ? UnauthorizedJson() : Results.Ok(new { user.UserId, user.FullName, user.Email });
});

// --- GELİR / GİDER İŞLEMLERİ (JWT KORUMALI) ---
app.MapGet("/api/transactions", async (string? month, string? category, string? type, HttpRequest req, JwtTokenService jwt, FinanceService service) =>
{
    var user = Authenticate(req, jwt);
    if (user is null) return UnauthorizedJson();
    var list = await service.GetTransactionsAsync(user.UserId, month, category, type);
    return Results.Ok(list);
});

app.MapPost("/api/transactions", async (CreateTransactionRequest body, HttpRequest req, JwtTokenService jwt, FinanceService service) =>
{
    var user = Authenticate(req, jwt);
    if (user is null) return UnauthorizedJson();
    var res = await service.AddTransactionAsync(user.UserId, body);
    return res.IsSuccess
        ? Results.Json(res.Data, statusCode: 201)
        : Results.Json(new { error = res.Error }, statusCode: res.StatusCode);
});

app.MapDelete("/api/transactions/{id}", async (string id, HttpRequest req, JwtTokenService jwt, FinanceService service) =>
{
    var user = Authenticate(req, jwt);
    if (user is null) return UnauthorizedJson();
    var deleted = await service.DeleteTransactionAsync(user.UserId, id);
    return deleted ? Results.NoContent() : Results.Json(new { error = "İşlem bulunamadı." }, statusCode: 404);
});

// --- AYLIK BÜTÇE LİMİTLERİ VE ÖZET ---
app.MapGet("/api/budgets", async (string? month, HttpRequest req, JwtTokenService jwt, FinanceService service) =>
{
    var user = Authenticate(req, jwt);
    if (user is null) return UnauthorizedJson();
    var monthKey = string.IsNullOrWhiteSpace(month) ? DateTime.UtcNow.ToString("yyyy-MM") : month;
    return Results.Ok(await service.GetBudgetsAsync(user.UserId, monthKey));
});

app.MapPut("/api/budgets", async (SetBudgetRequest body, HttpRequest req, JwtTokenService jwt, FinanceService service) =>
{
    var user = Authenticate(req, jwt);
    if (user is null) return UnauthorizedJson();
    var res = await service.SetBudgetAsync(user.UserId, body);
    return res.IsSuccess
        ? Results.Ok(res.Data)
        : Results.Json(new { error = res.Error }, statusCode: res.StatusCode);
});

app.MapDelete("/api/budgets/{id}", async (string id, HttpRequest req, JwtTokenService jwt, FinanceService service) =>
{
    var user = Authenticate(req, jwt);
    if (user is null) return UnauthorizedJson();
    var deleted = await service.DeleteBudgetAsync(user.UserId, id);
    return deleted ? Results.NoContent() : Results.Json(new { error = "Bütçe limiti bulunamadı." }, statusCode: 404);
});

app.MapGet("/api/summary", async (string? month, HttpRequest req, JwtTokenService jwt, FinanceService service) =>
{
    var user = Authenticate(req, jwt);
    if (user is null) return UnauthorizedJson();
    var monthKey = string.IsNullOrWhiteSpace(month) ? DateTime.UtcNow.ToString("yyyy-MM") : month;
    return Results.Ok(await service.GetMonthlySummaryAsync(user.UserId, monthKey));
});

// --- EXCEL (CSV) RAPOR DIŞA AKTARIM ---
app.MapGet("/api/export/csv", async (string? month, HttpRequest req, JwtTokenService jwt, FinanceService service) =>
{
    var user = Authenticate(req, jwt);
    if (user is null) return UnauthorizedJson();
    var bytes = await service.ExportCsvAsync(user.UserId, month);
    var fileName = string.IsNullOrWhiteSpace(month) ? "budgettrack-rapor.csv" : $"budgettrack-{month}.csv";
    return Results.File(bytes, "text/csv; charset=utf-8", fileName);
});

app.Run();
