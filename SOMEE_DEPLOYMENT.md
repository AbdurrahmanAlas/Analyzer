# Somee Ucretsiz Hosting Yayini

Bu dosya Analyzer uygulamasini Somee.com uzerinde ucretsiz ASP.NET hosting olarak calistirmak icin hazirlandi.

## Hazir Paket

Somee icin hazirlanacak paket:

```text
Analyzer-Somee.zip
```

Bu paket Windows exe paketi degildir. Somee paneline yuklenecek web sitesi paketidir.

## 1. Somee Hesabi Ac

1. `https://somee.com` adresine gir.
2. Ucretsiz ASP.NET hosting hesabi olustur.
3. Bir site olustur.
4. Panelde verilen site adresini not al.

Ornek:

```text
https://seninsiten.somee.com
```

## 2. SQL Server Bilgilerini Al

Somee panelinde SQL Server veritabani olustur.

Su bilgileri not al:

```text
SQL Server
Database
User
Password
```

## 3. Baglanti Ayarini Degistir

`Analyzer/appsettings.Somee.json` dosyasindaki su alani Somee SQL bilgilerinden gelen degerlerle degistir:

```json
"DefaultConnection": "Server=YOUR_SOMEE_SQL_SERVER;Database=YOUR_SOMEE_DATABASE;User Id=YOUR_SOMEE_USER;Password=YOUR_SOMEE_PASSWORD;TrustServerCertificate=True;MultipleActiveResultSets=True"
```

Ornek format:

```json
"DefaultConnection": "Server=SQLSERVER_ADI;Database=DB_ADI;User Id=KULLANICI;Password=SIFRE;TrustServerCertificate=True;MultipleActiveResultSets=True"
```

## 4. Paketi Yeniden Olustur

SQL bilgilerini girdikten sonra terminalde:

```powershell
dotnet publish "Analyzer/Analyzer.csproj" -c Release -r win-x64 --self-contained true -p:EnvironmentName=Somee -o "dist/Analyzer-Somee"
```

Sonra zip olustur:

```powershell
Compress-Archive -Path "dist/Analyzer-Somee/*" -DestinationPath "Analyzer-Somee.zip" -Force
```

## 5. Somee'ye Yukle

Somee panelinde File Manager veya FTP bolumunden:

1. Sitenin `wwwroot` klasorunu ac.
2. Eski dosyalari temizle.
3. `Analyzer-Somee.zip` icindeki dosyalari `wwwroot` icine yukle.
4. `Analyzer.exe`, `web.config`, `appsettings.json`, `appsettings.Somee.json` ayni klasorde olmali.

## 6. Siteyi Ac

Tarayicidan Somee linkini ac:

```text
https://seninsiten.somee.com
```

Ilk acilista veritabani tablolari otomatik olusturulur.

## Notlar

- Somee ucretsiz hosting yavas olabilir.
- Ucretsiz hosting uyku moduna gecebilir.
- Hangfire arka plan sunucusu Somee paketinde kapali tutuldu.
- Ilk paket `Mock` veriyle acilir. Gercek veri icin `appsettings.Somee.json` icinde `MarketData:Provider` degerini `Yahoo` yapabilirsin.
- Yahoo Finance bazen `429 Too Many Requests` dondugu icin ilk kurulumda `Mock` daha sorunsuzdur.
