namespace BudgetTrack.Models;

/// <summary>
/// Sistemde kayıtlı kullanıcı hesabı. Şifre asla düz metin saklanmaz; salt + PBKDF2 hash tutulur.
/// </summary>
public sealed class UserAccount
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Tek bir gelir (Income) veya gider (Expense) hareketi.
/// </summary>
public sealed class TransactionItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string UserId { get; set; } = string.Empty;
    public string Type { get; set; } = "Expense"; // "Income" veya "Expense"
    public string Category { get; set; } = "Diğer";
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public DateOnly Date { get; set; } = DateOnly.FromDateTime(DateTime.UtcNow);
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Kullanıcının belirli bir kategori ve ay (yyyy-MM) için belirlediği bütçe limiti.
/// </summary>
public sealed class BudgetLimit
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string UserId { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string MonthKey { get; set; } = string.Empty; // "2026-12"
    public decimal MonthlyLimit { get; set; }
}

/// <summary>
/// Diskte tek JSON dosyasında tutulan kök veri konteyneri.
/// </summary>
public sealed class FinanceStoreData
{
    public List<UserAccount> Users { get; set; } = [];
    public List<TransactionItem> Transactions { get; set; } = [];
    public List<BudgetLimit> Budgets { get; set; } = [];
}

// --- API İstek / Cevap DTO'ları ---

public sealed record RegisterRequest(string FullName, string Email, string Password);
public sealed record LoginRequest(string Email, string Password);
public sealed record AuthResponse(string Token, string UserId, string FullName, string Email);

public sealed record CreateTransactionRequest(
    string Type,
    string Category,
    string Description,
    decimal Amount,
    DateOnly? Date = null
);

public sealed record SetBudgetRequest(
    string Category,
    string MonthKey,
    decimal MonthlyLimit
);

public sealed record CategoryBreakdownItem(
    string Category,
    decimal Spent,
    decimal? BudgetLimit,
    double? UsagePercent,
    string Status // "Normal", "Warning" (%80+), "Exceeded" (%100+)
);

public sealed record MonthlySummaryResponse(
    string MonthKey,
    decimal TotalIncome,
    decimal TotalExpense,
    decimal NetBalance,
    double SavingsRatePercent,
    List<CategoryBreakdownItem> CategoryBreakdown,
    List<string> Alerts
);
