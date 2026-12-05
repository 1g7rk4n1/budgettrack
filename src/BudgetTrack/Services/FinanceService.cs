using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using BudgetTrack.Models;

namespace BudgetTrack.Services;

public sealed record FinanceResult<T>(bool IsSuccess, T? Data, string? Error = null, int StatusCode = 200);

/// <summary>
/// Kimlik doğrulama (Auth), gelir/gider yönetimi, bütçe limit uyarı motoru ve CSV raporlama servisi.
/// </summary>
public sealed partial class FinanceService
{
    private readonly IFinanceRepository _repository;
    private readonly JwtTokenService _jwt;

    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailRegex();

    [GeneratedRegex(@"^\d{4}-(0[1-9]|1[0-2])$")]
    private static partial Regex MonthKeyRegex();

    public FinanceService(IFinanceRepository repository, JwtTokenService jwt)
    {
        _repository = repository;
        _jwt = jwt;
    }

    public async Task<FinanceResult<AuthResponse>> RegisterAsync(RegisterRequest req)
    {
        var name = req.FullName?.Trim() ?? "";
        var email = req.Email?.Trim().ToLowerInvariant() ?? "";
        var password = req.Password ?? "";

        if (name.Length < 2)
            return new(false, null, "Ad Soyad en az 2 karakter olmalıdır.", 400);
        if (!EmailRegex().IsMatch(email))
            return new(false, null, "Geçerli bir e-posta adresi girin.", 400);
        if (password.Length < 6)
            return new(false, null, "Şifre en az 6 karakter olmalıdır.", 400);

        if (await _repository.GetUserByEmailAsync(email) is not null)
            return new(false, null, "Bu e-posta adresi zaten kayıtlı.", 409);

        var user = new UserAccount
        {
            FullName = name,
            Email = email,
            PasswordHash = PasswordHasher.Hash(password),
            CreatedAtUtc = DateTime.UtcNow
        };

        await _repository.AddUserAsync(user);
        var token = _jwt.GenerateToken(user.Id, user.Email, user.FullName);

        return new(true, new AuthResponse(token, user.Id, user.FullName, user.Email), StatusCode: 201);
    }

    public async Task<FinanceResult<AuthResponse>> LoginAsync(LoginRequest req)
    {
        var email = req.Email?.Trim().ToLowerInvariant() ?? "";
        var password = req.Password ?? "";

        var user = await _repository.GetUserByEmailAsync(email);
        if (user is null || !PasswordHasher.Verify(password, user.PasswordHash))
        {
            return new(false, null, "E-posta veya şifre hatalı.", 401);
        }

        var token = _jwt.GenerateToken(user.Id, user.Email, user.FullName);
        return new(true, new AuthResponse(token, user.Id, user.FullName, user.Email), StatusCode: 200);
    }

    public async Task<FinanceResult<TransactionItem>> AddTransactionAsync(string userId, CreateTransactionRequest req)
    {
        var type = req.Type?.Trim() ?? "";
        if (!type.Equals("Income", StringComparison.OrdinalIgnoreCase) &&
            !type.Equals("Expense", StringComparison.OrdinalIgnoreCase))
        {
            return new(false, null, "İşlem türü 'Income' (Gelir) veya 'Expense' (Gider) olmalıdır.", 400);
        }

        var normalizedType = type.Equals("Income", StringComparison.OrdinalIgnoreCase) ? "Income" : "Expense";
        var category = req.Category?.Trim() ?? "";
        if (category.Length < 2 || category.Length > 40)
            return new(false, null, "Kategori 2 ile 40 karakter arasında olmalıdır.", 400);

        if (req.Amount <= 0 || req.Amount > 100_000_000m)
            return new(false, null, "Tutar 0'dan büyük olmalıdır.", 400);

        var item = new TransactionItem
        {
            UserId = userId,
            Type = normalizedType,
            Category = category,
            Description = req.Description?.Trim() ?? "",
            Amount = Math.Round(req.Amount, 2),
            Date = req.Date ?? DateOnly.FromDateTime(DateTime.UtcNow),
            CreatedAtUtc = DateTime.UtcNow
        };

        await _repository.AddTransactionAsync(item);
        return new(true, item, StatusCode: 201);
    }

    public Task<IReadOnlyList<TransactionItem>> GetTransactionsAsync(
        string userId, string? monthKey = null, string? category = null, string? type = null) =>
        _repository.GetTransactionsAsync(userId, monthKey, category, type);

    public Task<bool> DeleteTransactionAsync(string userId, string id) =>
        _repository.DeleteTransactionAsync(userId, id);

    public async Task<FinanceResult<BudgetLimit>> SetBudgetAsync(string userId, SetBudgetRequest req)
    {
        var category = req.Category?.Trim() ?? "";
        var monthKey = req.MonthKey?.Trim() ?? "";

        if (category.Length < 2)
            return new(false, null, "Kategori adı en az 2 karakter olmalıdır.", 400);
        if (!MonthKeyRegex().IsMatch(monthKey))
            return new(false, null, "Ay formatı yyyy-MM olmalıdır (örn. 2026-12).", 400);
        if (req.MonthlyLimit <= 0)
            return new(false, null, "Bütçe limiti 0'dan büyük olmalıdır.", 400);

        var budget = new BudgetLimit
        {
            UserId = userId,
            Category = category,
            MonthKey = monthKey,
            MonthlyLimit = Math.Round(req.MonthlyLimit, 2)
        };

        await _repository.UpsertBudgetAsync(budget);
        return new(true, budget, StatusCode: 200);
    }

    public Task<IReadOnlyList<BudgetLimit>> GetBudgetsAsync(string userId, string monthKey) =>
        _repository.GetBudgetsAsync(userId, monthKey);

    public Task<bool> DeleteBudgetAsync(string userId, string budgetId) =>
        _repository.DeleteBudgetAsync(userId, budgetId);

    public async Task<MonthlySummaryResponse> GetMonthlySummaryAsync(string userId, string monthKey)
    {
        var transactions = await _repository.GetTransactionsAsync(userId, monthKey);
        var budgets = await _repository.GetBudgetsAsync(userId, monthKey);

        var totalIncome = transactions.Where(t => t.Type == "Income").Sum(t => t.Amount);
        var totalExpense = transactions.Where(t => t.Type == "Expense").Sum(t => t.Amount);
        var netBalance = totalIncome - totalExpense;
        var savingsRate = totalIncome > 0
            ? Math.Round((double)(netBalance / totalIncome) * 100.0, 1)
            : 0.0;

        var spentByCategory = transactions
            .Where(t => t.Type == "Expense")
            .GroupBy(t => t.Category, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount), StringComparer.OrdinalIgnoreCase);

        var budgetByCategory = budgets
            .ToDictionary(b => b.Category, b => b.MonthlyLimit, StringComparer.OrdinalIgnoreCase);

        var allCategories = spentByCategory.Keys
            .Union(budgetByCategory.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(c => spentByCategory.GetValueOrDefault(c, 0m))
            .ToList();

        var breakdown = new List<CategoryBreakdownItem>();
        var alerts = new List<string>();

        foreach (var cat in allCategories)
        {
            var spent = spentByCategory.GetValueOrDefault(cat, 0m);
            decimal? limit = budgetByCategory.TryGetValue(cat, out var l) ? l : null;
            double? usage = limit.HasValue && limit.Value > 0
                ? Math.Round((double)(spent / limit.Value) * 100.0, 1)
                : null;

            string status = "Normal";
            if (usage >= 100.0)
            {
                status = "Exceeded";
                alerts.Add($"Bütçe Aşımı: '{cat}' kategorisinde limitin %{usage:F0}'ine ulaştınız ({spent:N0} ₺ / {limit:N0} ₺).");
            }
            else if (usage >= 80.0)
            {
                status = "Warning";
                alerts.Add($"Bütçe Uyarısı: '{cat}' kategorisinde aylık limitinizin %{usage:F0}'ini harcadınız.");
            }

            breakdown.Add(new CategoryBreakdownItem(cat, spent, limit, usage, status));
        }

        return new MonthlySummaryResponse(
            monthKey,
            totalIncome,
            totalExpense,
            netBalance,
            savingsRate,
            breakdown,
            alerts
        );
    }

    /// <summary>
    /// Türkçe Excel uyumlu (UTF-8 BOM) ve CSV Formula Injection korumalı dışa aktarım üretir.
    /// </summary>
    public async Task<byte[]> ExportCsvAsync(string userId, string? monthKey = null)
    {
        var items = await _repository.GetTransactionsAsync(userId, monthKey);
        var sb = new StringBuilder();
        sb.AppendLine("Tarih,Tur,Kategori,Aciklama,Tutar");

        foreach (var t in items)
        {
            var tur = t.Type == "Income" ? "Gelir" : "Gider";
            var amount = t.Amount.ToString("0.00", CultureInfo.InvariantCulture);
            sb.AppendLine($"{t.Date:yyyy-MM-dd},{tur},{EscapeCsv(t.Category)},{EscapeCsv(t.Description)},{amount}");
        }

        var preamble = Encoding.UTF8.GetPreamble();
        var body = Encoding.UTF8.GetBytes(sb.ToString());
        var result = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
        return result;
    }

    private static string EscapeCsv(string value)
    {
        // Excel formül enjeksiyonu (=, +, -, @) güvenliği
        var safe = value;
        if (safe.Length > 0 && (safe[0] == '=' || safe[0] == '+' || safe[0] == '-' || safe[0] == '@'))
        {
            safe = "'" + safe;
        }

        if (safe.Contains(',') || safe.Contains('"') || safe.Contains('\n') || safe.Contains('\r'))
        {
            return $"\"{safe.Replace("\"", "\"\"")}\"";
        }

        return safe;
    }
}
