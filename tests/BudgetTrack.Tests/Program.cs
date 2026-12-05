using System.Text;
using BudgetTrack.Models;
using BudgetTrack.Services;

int passed = 0;
int failed = 0;

async Task RunTest(string name, Func<Task> test)
{
    try
    {
        await test();
        Console.WriteLine($"[PASS] {name}");
        passed++;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[FAIL] {name} -> {ex.Message}");
        failed++;
    }
}

void Assert(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

var tempDir = Path.Combine(Path.GetTempPath(), $"budgettrack-tests-{Guid.NewGuid():N}");
Directory.CreateDirectory(tempDir);

try
{
    await RunTest("1. PBKDF2 şifre hash'leme, salt benzersizliği ve doğrulama", async () =>
    {
        var h1 = PasswordHasher.Hash("Gizli123!");
        var h2 = PasswordHasher.Hash("Gizli123!");
        Assert(h1 != h2, "Aynı şifre farklı salt ile farklı hash üretmeli.");
        Assert(PasswordHasher.Verify("Gizli123!", h1), "Doğru şifre doğrulanmalı.");
        Assert(!PasswordHasher.Verify("Yanlis123!", h1), "Yanlış şifre reddedilmeli.");
        await Task.CompletedTask;
    });

    await RunTest("2. JWT üretimi, imza doğrulama ve sahte token reddi", async () =>
    {
        var jwt = new JwtTokenService("test-secret-key-2026");
        var token = jwt.GenerateToken("u1", "ali@test.com", "Ali Kaya");
        var payload = jwt.ValidateToken(token);
        Assert(payload is not null && payload.UserId == "u1" && payload.Email == "ali@test.com", "Geçerli token çözülmeli.");

        var tampered = token + "x";
        Assert(jwt.ValidateToken(tampered) is null, "Değiştirilmiş token reddedilmeli.");
        await Task.CompletedTask;
    });

    await RunTest("3. Süresi dolmuş JWT token reddedilmeli", async () =>
    {
        var jwt = new JwtTokenService("test-secret-key-2026");
        var expired = jwt.GenerateToken("u1", "ali@test.com", "Ali", TimeSpan.FromSeconds(-5));
        Assert(jwt.ValidateToken(expired) is null, "Süresi dolmuş token geçersiz olmalı.");
        await Task.CompletedTask;
    });

    await RunTest("4. Kullanıcı kaydı, tekrarlı e-posta (409) ve giriş (200/401)", async () =>
    {
        var repo = new JsonFileFinanceRepository(Path.Combine(tempDir, "t4.json"), seedDemoData: false);
        var svc = new FinanceService(repo, new JwtTokenService("secret"));

        var reg = await svc.RegisterAsync(new("Gürkan Test", "gurkan@test.com", "Sifre123!"));
        var dup = await svc.RegisterAsync(new("Başka Biri", "gurkan@test.com", "Sifre123!"));
        var okLogin = await svc.LoginAsync(new("gurkan@test.com", "Sifre123!"));
        var badLogin = await svc.LoginAsync(new("gurkan@test.com", "Hatali!"));

        Assert(reg.IsSuccess && reg.StatusCode == 201 && !string.IsNullOrEmpty(reg.Data?.Token), "Kayıt 201 dönmeli.");
        Assert(!dup.IsSuccess && dup.StatusCode == 409, "Aynı e-posta 409 dönmeli.");
        Assert(okLogin.IsSuccess && okLogin.StatusCode == 200, "Doğru giriş 200 dönmeli.");
        Assert(!badLogin.IsSuccess && badLogin.StatusCode == 401, "Yanlış şifre 401 dönmeli.");
    });

    await RunTest("5. Kullanıcı izolasyonu (Kullanıcı A, Kullanıcı B'nin verisini görememeli/silememeli)", async () =>
    {
        var repo = new JsonFileFinanceRepository(Path.Combine(tempDir, "t5.json"), seedDemoData: false);
        var svc = new FinanceService(repo, new JwtTokenService("secret"));

        var tx = await svc.AddTransactionAsync("user-a", new("Expense", "Market", "Süt", 100m, new DateOnly(2026, 12, 5)));
        var listB = await svc.GetTransactionsAsync("user-b", "2026-12");
        var delByB = await svc.DeleteTransactionAsync("user-b", tx.Data!.Id);

        Assert(listB.Count == 0, "Kullanıcı B başkasının kaydını görmemeli.");
        Assert(!delByB, "Kullanıcı B başkasının kaydını silememeli.");
    });

    await RunTest("6. Aylık özet hesaplama (Gelir, Gider, Net Bakiye, Tasarruf Oranı)", async () =>
    {
        var repo = new JsonFileFinanceRepository(Path.Combine(tempDir, "t6.json"), seedDemoData: false);
        var svc = new FinanceService(repo, new JwtTokenService("secret"));

        await svc.AddTransactionAsync("u1", new("Income", "Maaş", "Staj", 20000m, new DateOnly(2026, 12, 1)));
        await svc.AddTransactionAsync("u1", new("Expense", "Market", "Alışveriş", 5000m, new DateOnly(2026, 12, 2)));

        var summary = await svc.GetMonthlySummaryAsync("u1", "2026-12");
        Assert(summary.TotalIncome == 20000m && summary.TotalExpense == 5000m, "Toplamlar yanlış.");
        Assert(summary.NetBalance == 15000m && Math.Abs(summary.SavingsRatePercent - 75.0) < 0.01, "Tasarruf oranı %75 olmalı.");
    });

    await RunTest("7. Bütçe uyarı motoru (%80 Warning ve %100+ Exceeded)", async () =>
    {
        var repo = new JsonFileFinanceRepository(Path.Combine(tempDir, "t7.json"), seedDemoData: false);
        var svc = new FinanceService(repo, new JwtTokenService("secret"));

        await svc.SetBudgetAsync("u1", new("Market", "2026-12", 1000m));
        await svc.SetBudgetAsync("u1", new("Ulaşım", "2026-12", 1000m));
        await svc.AddTransactionAsync("u1", new("Expense", "Market", "Harcama", 1100m, new DateOnly(2026, 12, 3)));
        await svc.AddTransactionAsync("u1", new("Expense", "Ulaşım", "Kart", 850m, new DateOnly(2026, 12, 3)));

        var summary = await svc.GetMonthlySummaryAsync("u1", "2026-12");
        var market = summary.CategoryBreakdown.First(c => c.Category == "Market");
        var ulasim = summary.CategoryBreakdown.First(c => c.Category == "Ulaşım");

        Assert(market.Status == "Exceeded" && ulasim.Status == "Warning", "Bütçe durumları yanlış.");
        Assert(summary.Alerts.Count == 2, "2 uyarı üretilmeliydi.");
    });

    await RunTest("8. Geçersiz tutar ve ay formatı 400 ile reddedilmeli", async () =>
    {
        var repo = new JsonFileFinanceRepository(Path.Combine(tempDir, "t8.json"), seedDemoData: false);
        var svc = new FinanceService(repo, new JwtTokenService("secret"));

        var badTx = await svc.AddTransactionAsync("u1", new("Expense", "Market", "Test", -50m));
        var badBudget = await svc.SetBudgetAsync("u1", new("Market", "2026-13", 1000m));

        Assert(!badTx.IsSuccess && badTx.StatusCode == 400, "Negatif tutar 400 dönmeli.");
        Assert(!badBudget.IsSuccess && badBudget.StatusCode == 400, "Geçersiz ay 400 dönmeli.");
    });

    await RunTest("9. CSV dışa aktarım (UTF-8 BOM + Excel Formül Enjeksiyon Koruması)", async () =>
    {
        var repo = new JsonFileFinanceRepository(Path.Combine(tempDir, "t9.json"), seedDemoData: false);
        var svc = new FinanceService(repo, new JwtTokenService("secret"));

        await svc.AddTransactionAsync("u1", new("Expense", "Diğer", "=SUM(A1:A5)", 250m, new DateOnly(2026, 12, 5)));
        var bytes = await svc.ExportCsvAsync("u1", "2026-12");

        Assert(bytes.Length > 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "UTF-8 BOM içermeli.");
        var csv = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert(csv.Contains("'=SUM(A1:A5)"), "Excel formül enjeksiyonu tek tırnak ile etkisizleştirilmeli.");
    });

    await RunTest("10. Demo hesap otomatik kurulumu (seed) ve kalıcı disk kaydı", async () =>
    {
        var path = Path.Combine(tempDir, "t10.json");
        var repo1 = new JsonFileFinanceRepository(path, seedDemoData: true);
        var svc1 = new FinanceService(repo1, new JwtTokenService("secret"));

        var login = await svc1.LoginAsync(new("demo@budgettrack.app", "Demo1234!"));
        Assert(login.IsSuccess, "Demo hesabı ile giriş başarılı olmalı.");

        // Diske yeniden yükleme testi
        var repo2 = new JsonFileFinanceRepository(path, seedDemoData: false);
        var txList = await repo2.GetTransactionsAsync("demo-user-01");
        Assert(txList.Count >= 6, "Demo işlemler diskten eksiksiz okunmalı.");
    });
}
finally
{
    if (Directory.Exists(tempDir))
    {
        Directory.Delete(tempDir, recursive: true);
    }
}

Console.WriteLine($"\nTest Özeti: {passed} geçti, {failed} başarısız.");
Environment.Exit(failed == 0 ? 0 : 1);
