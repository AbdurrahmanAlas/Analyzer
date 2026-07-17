# Analyzer - BIST Teknik Analiz

Karar destek paneli. **Yatırım tavsiyesi değildir.**

## Hızlı başlat
`Analyzer-Local-Baslat.cmd` → http://127.0.0.1:8788/

Akşam özeti: `AKSAM-OKU.txt`

## Kâr odaklı kullanım
- **Ana sinyal:** **10g = Al / Güçlü Al** (~10 işlem günü)
- Güncel ölçüm (skor ≥85): isabet ~%60, ortalama getiri pozitif (~+%1,4)
- **Bugün (sarı tarih):** aynı gün yön tahmini (Al/Sat/Tut) — her yenilemede güncellenir
- **2g:** iki işlem günü fikir — ana plan değil

## Özellikler
- 81 BIST hissesi (İş Yatırım)
- Canlı panel (~90 sn), backtest, sinyal geçmişi, katılım listesi (BIST XKTUM)
- Veri Yenile → sinyalleri SQL’e kaydet

## Sağlayıcı
`MarketData:Provider` = `IsYatirim` (varsayılan)
