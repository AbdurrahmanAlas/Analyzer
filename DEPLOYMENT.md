# Analyzer Yayınlama Rehberi

Bu rehber uygulamayı internete açıp telefondan kullanabilmen için hazırlanmıştır.

## Önerilen Kurulum

- Web uygulaması: Azure App Service
- Veritabanı: Azure SQL Database
- Runtime: .NET 8
- Ortam: Production

Yayın sonrası uygulama şu tarz bir linkten açılır:

```text
https://senin-uygulama-adin.azurewebsites.net
```

## 1. Azure Kaynaklarını Oluştur

Azure Portal içinde şunları oluştur:

1. Azure SQL Database
2. Azure App Service
3. App Service için .NET 8 runtime seç
4. SQL Server firewall ayarlarında App Service bağlantısına izin ver

## 2. Production Ayarları

Projede `Analyzer/appsettings.Production.json` dosyası eklendi.

Production ortamında varsayılan veri sağlayıcı Yahoo Finance olarak ayarlandı:

```json
"MarketData": {
  "Provider": "Yahoo"
}
```

Hangfire dashboard üretimde kapalıdır:

```json
"Hangfire": {
  "EnableDashboard": false
}
```

Bu önemlidir, çünkü `/jobs` paneli public internete açık kalmamalıdır.

## 3. SQL Bağlantısını Azure'a Gir

SQL bağlantı bilgisini dosyaya yazma. Azure Portal içinde:

```text
App Service > Settings > Environment variables > Connection strings
```

alanına şu isimle ekle:

```text
DefaultConnection
```

Örnek bağlantı formatı:

```text
Server=tcp:SERVER_ADI.database.windows.net,1433;Initial Catalog=AnalyzerDb;Persist Security Info=False;User ID=KULLANICI;Password=SIFRE;MultipleActiveResultSets=False;Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;
```

Type olarak:

```text
SQLAzure
```

seç.

## 4. Ortam Değişkenlerini Kontrol Et

Azure App Service içinde şu ayar bulunmalı:

```text
ASPNETCORE_ENVIRONMENT=Production
```

İstersen bu ayarları da Azure üzerinden override edebilirsin:

```text
MarketData__Provider=Yahoo
Hangfire__EnableServer=true
Hangfire__EnableDashboard=false
Database__MigrateOnStartup=true
```

## 5. Yayınlama

Terminalden yayın paketi oluştur:

```powershell
dotnet publish Analyzer/Analyzer.csproj -c Release -o ./.publish
```

Visual Studio veya Azure App Service publish ile `.publish` çıktısını yayına gönder.

Alternatif olarak Visual Studio'da:

```text
Analyzer projesine sağ tık > Publish > Azure App Service
```

adımlarını takip edebilirsin.

## 6. İlk Açılış

`Database:MigrateOnStartup=true` olduğu için uygulama ilk açıldığında EF Core migration'ları çalıştırır ve tabloları oluşturur.

İlk açılıştan sonra şu sayfaları kontrol et:

```text
/
/Data/Refresh
/Backtest
/Participation
/Signals/History
```

Canlı link telefondan açıldığında artık local bilgisayarına bağlı kalmaz.

## Önemli Not

Bu uygulama yatırım tavsiyesi vermez. Sinyaller teknik analiz ve puanlama ile karar destek amacıyla üretilir.
