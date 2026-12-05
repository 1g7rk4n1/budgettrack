using System.Text.Json;
using BudgetTrack.Models;

namespace BudgetTrack.Services;

/// <summary>
/// Finans verileri için Repository Pattern sözleşmesi.
/// </summary>
public interface IFinanceRepository
{
    Task<UserAccount?> GetUserByEmailAsync(string email);
    Task<UserAccount?> GetUserByIdAsync(string userId);
    Task AddUserAsync(UserAccount user);

    Task<IReadOnlyList<TransactionItem>> GetTransactionsAsync(string userId, string? monthKey = null, string? category = null, string? type = null);
    Task AddTransactionAsync(TransactionItem item);
    Task<bool> DeleteTransactionAsync(string userId, string transactionId);

    Task<IReadOnlyList<BudgetLimit>> GetBudgetsAsync(string userId, string monthKey);
    Task UpsertBudgetAsync(BudgetLimit budget);
    Task<bool> DeleteBudgetAsync(string userId, string budgetId);
}

/// <summary>
/// Thread-safe ve atomik dosya yazılı JSON finans deposu.
/// İlk açılışta İK / değerlendiricinin tek tıkla inceleyebilmesi için hazır bir demo hesabı oluşturur.
/// </summary>
public sealed class JsonFileFinanceRepository : IFinanceRepository
{
    private readonly string _filePath;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private FinanceStoreData _data = new();

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public JsonFileFinanceRepository(string filePath, bool seedDemoData = true)
    {
        _filePath = filePath;
        LoadFromDisk();
        if (seedDemoData && _data.Users.Count == 0)
        {
            SeedDemoAccount();
        }
    }

    private void LoadFromDisk()
    {
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        if (!File.Exists(_filePath))
        {
            return;
        }

        var json = File.ReadAllText(_filePath);
        if (string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        _data = JsonSerializer.Deserialize<FinanceStoreData>(json, JsonOptions) ?? new FinanceStoreData();
    }

    private void SeedDemoAccount()
    {
        var demoUser = new UserAccount
        {
            Id = "demo-user-01",
            FullName = "Demo Öğrenci",
            Email = "demo@budgettrack.app",
            PasswordHash = PasswordHasher.Hash("Demo1234!"),
            CreatedAtUtc = DateTime.UtcNow
        };
        _data.Users.Add(demoUser);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var monthKey = today.ToString("yyyy-MM");
        var firstDay = new DateOnly(today.Year, today.Month, 1);

        _data.Transactions.AddRange([
            new TransactionItem { UserId = demoUser.Id, Type = "Income", Category = "Burs / Maaş", Description = "Aylık Staj & Burs Geliri", Amount = 24000m, Date = firstDay },
            new TransactionItem { UserId = demoUser.Id, Type = "Income", Category = "Freelance", Description = "Web Arayüz Projesi", Amount = 6500m, Date = firstDay.AddDays(2) },
            new TransactionItem { UserId = demoUser.Id, Type = "Expense", Category = "Kira & Fatura", Description = "Yurt / Kira + İnternet", Amount = 9500m, Date = firstDay.AddDays(1) },
            new TransactionItem { UserId = demoUser.Id, Type = "Expense", Category = "Market", Description = "Haftalık Market Alışverişi", Amount = 3200m, Date = firstDay.AddDays(2) },
            new TransactionItem { UserId = demoUser.Id, Type = "Expense", Category = "Market", Description = "Manav & Temel Gıda", Amount = 1950m, Date = firstDay.AddDays(3) },
            new TransactionItem { UserId = demoUser.Id, Type = "Expense", Category = "Ulaşım", Description = "Aylık Öğrenci Abonman", Amount = 950m, Date = firstDay.AddDays(1) },
            new TransactionItem { UserId = demoUser.Id, Type = "Expense", Category = "Eğitim", Description = "Teknik Kitap & Kurs", Amount = 1400m, Date = firstDay.AddDays(3) },
            new TransactionItem { UserId = demoUser.Id, Type = "Expense", Category = "Yeme-İçme", Description = "Kampüs Yemek & Kahve", Amount = 2150m, Date = today }
        ]);

        _data.Budgets.AddRange([
            new BudgetLimit { UserId = demoUser.Id, Category = "Market", MonthKey = monthKey, MonthlyLimit = 5000m }, // %103 -> Aşım uyarısı!
            new BudgetLimit { UserId = demoUser.Id, Category = "Yeme-İçme", MonthKey = monthKey, MonthlyLimit = 2500m }, // %86 -> Sarı uyarı!
            new BudgetLimit { UserId = demoUser.Id, Category = "Kira & Fatura", MonthKey = monthKey, MonthlyLimit = 10000m },
            new BudgetLimit { UserId = demoUser.Id, Category = "Eğitim", MonthKey = monthKey, MonthlyLimit = 2000m }
        ]);

        PersistSync();
    }

    private void PersistSync()
    {
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tempFile = _filePath + ".tmp";
        File.WriteAllText(tempFile, JsonSerializer.Serialize(_data, JsonOptions));
        File.Move(tempFile, _filePath, overwrite: true);
    }

    private async Task PersistAsync()
    {
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tempFile = _filePath + ".tmp";
        var json = JsonSerializer.Serialize(_data, JsonOptions);
        await File.WriteAllTextAsync(tempFile, json);
        File.Move(tempFile, _filePath, overwrite: true);
    }

    public async Task<UserAccount?> GetUserByEmailAsync(string email)
    {
        await _lock.WaitAsync();
        try
        {
            return _data.Users.FirstOrDefault(u => u.Email.Equals(email, StringComparison.OrdinalIgnoreCase));
        }
        finally { _lock.Release(); }
    }

    public async Task<UserAccount?> GetUserByIdAsync(string userId)
    {
        await _lock.WaitAsync();
        try
        {
            return _data.Users.FirstOrDefault(u => u.Id == userId);
        }
        finally { _lock.Release(); }
    }

    public async Task AddUserAsync(UserAccount user)
    {
        await _lock.WaitAsync();
        try
        {
            _data.Users.Add(user);
            await PersistAsync();
        }
        finally { _lock.Release(); }
    }

    public async Task<IReadOnlyList<TransactionItem>> GetTransactionsAsync(
        string userId, string? monthKey = null, string? category = null, string? type = null)
    {
        await _lock.WaitAsync();
        try
        {
            IEnumerable<TransactionItem> query = _data.Transactions.Where(t => t.UserId == userId);

            if (!string.IsNullOrWhiteSpace(monthKey))
            {
                query = query.Where(t => t.Date.ToString("yyyy-MM") == monthKey);
            }
            if (!string.IsNullOrWhiteSpace(category))
            {
                query = query.Where(t => t.Category.Equals(category, StringComparison.OrdinalIgnoreCase));
            }
            if (!string.IsNullOrWhiteSpace(type))
            {
                query = query.Where(t => t.Type.Equals(type, StringComparison.OrdinalIgnoreCase));
            }

            return query
                .OrderByDescending(t => t.Date)
                .ThenByDescending(t => t.CreatedAtUtc)
                .ToList();
        }
        finally { _lock.Release(); }
    }

    public async Task AddTransactionAsync(TransactionItem item)
    {
        await _lock.WaitAsync();
        try
        {
            _data.Transactions.Add(item);
            await PersistAsync();
        }
        finally { _lock.Release(); }
    }

    public async Task<bool> DeleteTransactionAsync(string userId, string transactionId)
    {
        await _lock.WaitAsync();
        try
        {
            var removed = _data.Transactions.RemoveAll(t => t.UserId == userId && t.Id == transactionId);
            if (removed == 0) return false;
            await PersistAsync();
            return true;
        }
        finally { _lock.Release(); }
    }

    public async Task<IReadOnlyList<BudgetLimit>> GetBudgetsAsync(string userId, string monthKey)
    {
        await _lock.WaitAsync();
        try
        {
            return _data.Budgets
                .Where(b => b.UserId == userId && b.MonthKey == monthKey)
                .OrderBy(b => b.Category)
                .ToList();
        }
        finally { _lock.Release(); }
    }

    public async Task UpsertBudgetAsync(BudgetLimit budget)
    {
        await _lock.WaitAsync();
        try
        {
            var existing = _data.Budgets.FirstOrDefault(b =>
                b.UserId == budget.UserId &&
                b.MonthKey == budget.MonthKey &&
                b.Category.Equals(budget.Category, StringComparison.OrdinalIgnoreCase));

            if (existing is not null)
            {
                existing.MonthlyLimit = budget.MonthlyLimit;
            }
            else
            {
                _data.Budgets.Add(budget);
            }

            await PersistAsync();
        }
        finally { _lock.Release(); }
    }

    public async Task<bool> DeleteBudgetAsync(string userId, string budgetId)
    {
        await _lock.WaitAsync();
        try
        {
            var removed = _data.Budgets.RemoveAll(b => b.UserId == userId && b.Id == budgetId);
            if (removed == 0) return false;
            await PersistAsync();
            return true;
        }
        finally { _lock.Release(); }
    }
}
