# BudgetTrack — Kişisel Finans, Bütçe Limiti ve Harcama Analiz Web Uygulaması

**ASP.NET Core 10 (C#)** arka yüzü ve modern tek sayfa ön yüzü ile geliştirilmiş; **PBKDF2 şifre güvenliği**, **JWT (HS256) kimlik doğrulama**, **kategori bazlı aylık bütçe uyarı motoru**, **canlı SVG grafikler** ve **Excel (CSV) dışa aktarım** özelliklerine sahip Full-Stack web uygulamasıdır.

## Öne Çıkan Özellikler

- **Güvenli Kimlik Doğrulama (Auth):** Şifreler 100.000 iterasyonlu **PBKDF2-SHA256** ve rastgele tuz (salt) ile özetlenir; sabit zamanlı (`FixedTimeEquals`) karşılaştırma yapılır. Oturumlar **HMAC-SHA256 JWT Bearer Token** ile doğrulanır ve giriş uç noktaları **Rate Limiter** (15 istek/dk) ile brute-force saldırılarına karşı korunur.
- **Kullanıcı Bazlı Veri İzolasyonu:** Her kullanıcı yalnızca kendi gelir/gider kayıtlarını ve bütçe limitlerini görebilir ve yönetebilir.
- **Akıllı Bütçe Limit & Uyarı Motoru:** Kategori bazlı aylık limitlerde harcama **%80**'i geçtiğinde sarı uyarı, **%100**'ü geçtiğinde kırmızı aşım uyarısı üretir.
- **Canlı Görselleştirme & Tek Tıkla Demo:** Aylık gelir/gider/net bakiye/tasarruf oranı kartları, dinamik SVG pasta grafiği, bütçe ilerleme çubukları ve hızlı inceleme için **Tek Tıkla Demo Hesap** girişi.
- **Excel (CSV) Rapor Dışa Aktarım:** Türkçe karakter uyumlu (**UTF-8 BOM**) ve **CSV Formula Injection** (`=`, `+`, `-`, `@`) korumalı rapor indirme.
- **Otomatik Test & Bulut Hazırlığı:** 10 senaryoluk otomatik test paketi, Multi-Stage `Dockerfile` ve `render.yaml` ile tek tıkla Render bulut yayını.

## Mimari Akış

```mermaid
flowchart LR
    UI["Web Arayüzü (HTML/CSS/JS + SVG)"] -->|Bearer JWT| API["ASP.NET Core 10 Minimal API"]
    API --> Auth["JwtTokenService + PasswordHasher"]
    API --> Svc["FinanceService (Özet, Uyarı, CSV)"]
    Svc --> Repo["IFinanceRepository"]
    Repo --> Disk["Atomik JSON Depo (finance.json)"]
```

## API Uç Noktaları

| Metot | Yol | Açıklama | Yetki |
| :--- | :--- | :--- | :--- |
| `GET` | `/api/health` | Sağlık kontrolü | Açık |
| `POST` | `/api/auth/register` | Yeni hesap oluştur *(Rate Limit)* | Açık |
| `POST` | `/api/auth/login` | Giriş yap ve JWT al *(Rate Limit)* | Açık |
| `GET` | `/api/transactions` | Aylık/kategori/tür filtreli işlemler | JWT |
| `POST` | `/api/transactions` | Yeni gelir veya gider ekle | JWT |
| `DELETE` | `/api/transactions/{id}` | İşlemi sil | JWT |
| `GET / PUT` | `/api/budgets` | Aylık bütçe limitlerini listele / güncelle | JWT |
| `GET` | `/api/summary` | Aylık özet, tasarruf oranı ve bütçe uyarıları | JWT |
| `GET` | `/api/export/csv` | UTF-8 BOM'lu Excel (CSV) raporu indir | JWT |

## Kurulum ve Çalıştırma

```bash
# 1. Uygulamayı çalıştır
dotnet run --project src/BudgetTrack/BudgetTrack.csproj --urls http://localhost:5001

# 2. 10 otomatik testi çalıştır
dotnet run --project tests/BudgetTrack.Tests/BudgetTrack.Tests.csproj

# 3. Docker ile çalıştır
docker build -t budgettrack .
docker run -p 10000:10000 budgettrack
```
