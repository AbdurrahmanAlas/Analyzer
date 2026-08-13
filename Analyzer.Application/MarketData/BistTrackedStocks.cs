using Analyzer.Application.Models;

namespace Analyzer.Application.MarketData;

public static class BistTrackedStocks
{
    public static readonly IReadOnlyList<BistStockDefinition> All =
    [
        // Banka
        new("AKBNK", "Akbank", "Banka"),
        new("GARAN", "Garanti BBVA", "Banka"),
        new("ISCTR", "Is Bankasi C", "Banka"),
        new("YKBNK", "Yapi Kredi Bankasi", "Banka"),
        new("HALKB", "Halkbank", "Banka"),
        new("VAKBN", "Vakifbank", "Banka"),
        new("SKBNK", "Sekerbank", "Banka"),

        // Savunma / teknoloji
        new("ASELS", "Aselsan", "Savunma"),
        new("VESTL", "Vestel", "Teknoloji"),
        new("MIATK", "Mia Teknoloji", "Teknoloji"),
        new("KONTR", "Kontrolmatik Teknoloji", "Teknoloji"),
        new("YEOTK", "Yeo Teknoloji", "Teknoloji"),
        new("LOGO", "Logo Yazilim", "Teknoloji"),

        // Enerji
        new("TUPRS", "Tupras", "Enerji"),
        new("AKSEN", "Aksa Enerji", "Enerji"),
        new("ASTOR", "Astor Enerji", "Enerji"),
        new("ODAS", "Odas Elektrik", "Enerji"),
        new("GWIND", "Galata Wind", "Enerji"),
        new("CWENE", "CW Enerji", "Enerji"),
        new("SMRTG", "Smart Gunes Enerjisi", "Enerji"),
        new("EUPWR", "Europower Enerji", "Enerji"),
        new("ALFAS", "Alfa Solar Enerji", "Enerji"),
        new("ENJSA", "Enerjisa Enerji", "Enerji"),
        new("ZOREN", "Zorlu Enerji", "Enerji"),
        new("CANTE", "Can2 Termik", "Enerji"),
        new("BIOEN", "Biotrend Cevre", "Enerji"),
        new("AYDEM", "Aydem Yenilenebilir", "Enerji"),
        new("AKENR", "Akenerji", "Enerji"),
        new("EGEEN", "Ege Endustri", "Enerji"),
        new("AYEN", "Ayen Enerji", "Enerji"),
        new("GESAN", "Girisim Elektrik", "Enerji"),

        // Holding / ulastirma / otomotiv
        new("KCHOL", "Koc Holding", "Holding"),
        new("SAHOL", "Sabanci Holding", "Holding"),
        new("ALARK", "Alarko Holding", "Holding"),
        new("DOHOL", "Dogan Holding", "Holding"),
        new("THYAO", "Turk Hava Yollari", "Ulastirma"),
        new("PGSUS", "Pegasus", "Ulastirma"),
        new("TAVHL", "TAV Havalimanlari", "Ulastirma"),
        new("CLEBI", "Celebi Hava Servisi", "Ulastirma"),
        new("FROTO", "Ford Otosan", "Otomotiv"),
        new("TOASO", "Tofas", "Otomotiv"),
        new("DOAS", "Dogus Otomotiv", "Otomotiv"),

        // Metal / sanayi / cimento
        new("EREGL", "Eregli Demir Celik", "Metal"),
        new("KRDMD", "Kardemir D", "Metal"),
        new("KCAER", "Kocaer Celik", "Metal"),
        new("ISDMR", "Iskenderun Demir Celik", "Metal"),
        new("BRSAN", "Borusan Birlesik Boru", "Metal"),
        new("CEMAS", "Cemas Dokum", "Metal"),
        new("SISE", "Sisecam", "Sanayi"),
        new("KLSER", "Kaleseramik", "Sanayi"),
        new("CIMSA", "Cimsa", "Cimento"),
        new("OYAKC", "Oyak Cimento", "Cimento"),
        new("AFYON", "Afyon Cimento", "Cimento"),
        new("BUCIM", "Bursa Cimento", "Cimento"),
        new("BTCIM", "Batıcim", "Cimento"),
        new("ENKAI", "Enka Insaat", "Insaat"),
        new("TKFEN", "Tekfen Holding", "Insaat"),

        // Madencilik / kimya / tarim
        new("TRALT", "Turk Altin Isletmeleri", "Madencilik"),
        new("TRMET", "TR Anadolu Metal Madencilik", "Madencilik"),
        new("PETKM", "Petkim", "Kimya"),
        new("SASA", "Sasa Polyester", "Kimya"),
        new("GUBRF", "Gubre Fabrikalari", "Kimya"),
        new("HEKTS", "Hektas", "Tarim"),
        new("PARSN", "Parsan Makina", "Sanayi"),
        new("QUAGR", "Qua Granite", "Sanayi"),

        // Perakende / gida / tekstil
        new("BIMAS", "Bim Magazalar", "Perakende"),
        new("MGROS", "Migros", "Perakende"),
        new("SOKM", "Sok Marketler", "Perakende"),
        new("ULKER", "Ulker", "Gida"),
        new("CCOLA", "Coca-Cola Icecek", "Gida"),
        new("TATGD", "Tat Gida", "Gida"),
        new("PNSUT", "Pinar Sut", "Gida"),
        new("OTKAR", "Otokar", "Otomotiv"),
        new("MAVI", "Mavi Giyim", "Tekstil"),

        // Telekom / dayanikli / GYO / diger
        new("TCELL", "Turkcell", "Telekom"),
        new("TTKOM", "Turk Telekom", "Telekom"),
        new("ARCLK", "Arcelik", "Dayanikli Tuketim"),
        new("EKGYO", "Emlak Konut GYO", "GYO"),
        new("ISGYO", "Is GYO", "GYO"),
        new("VKGYO", "Vakif GYO", "GYO"),
        new("GENIL", "Gen Ilac", "Saglik"),
        new("KTLEV", "Katilimevim", "Finansman")
    ];

    public static int GetStockId(string symbol)
    {
        return All.ToList().FindIndex(x => x.Symbol == symbol) + 1;
    }
}
