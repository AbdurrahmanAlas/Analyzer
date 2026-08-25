namespace Analyzer.Application.Services;

/// <summary>
/// İşlem önerisi için ortak kanıt kapısı.
/// Ham isabet tek başına yeterli sayılmaz: küçük örneklerdeki şans etkisini
/// azaltmak için %95 Wilson alt sınırı da aranır. Bu geçmiş ölçümdür, garanti değildir.
/// </summary>
public static class ValidatedSignalGate
{
    public const int MinimumSamples = 16;
    public const decimal MinimumHitRatePercent = 66m;
    public const decimal MinimumLowerBoundPercent = 46m;

    public const int StrongMinimumSamples = 22;
    public const decimal StrongMinimumHitRatePercent = 71m;
    public const decimal StrongMinimumLowerBoundPercent = 50m;

    public sealed record Verdict(
        bool IsVerified,
        bool IsStrong,
        decimal HitRatePercent,
        int SampleCount,
        decimal WilsonLowerBoundPercent,
        string Summary);

    public static Verdict Evaluate(decimal hitRatePercent, int sampleCount)
    {
        var lowerBound = WilsonLowerBoundPercent(hitRatePercent, sampleCount);
        var strong = sampleCount >= StrongMinimumSamples
            && hitRatePercent >= StrongMinimumHitRatePercent
            && lowerBound >= StrongMinimumLowerBoundPercent;
        var verified = strong || (sampleCount >= MinimumSamples
            && hitRatePercent >= MinimumHitRatePercent
            && lowerBound >= MinimumLowerBoundPercent);

        var summary = verified
            ? $"Geçmiş doğrulama: %{hitRatePercent:N0} ({sampleCount} örnek), temkinli alt sınır %{lowerBound:N0}."
            : $"Doğrulama yetersiz: %{hitRatePercent:N0} ({sampleCount} örnek), alt sınır %{lowerBound:N0}.";

        return new Verdict(verified, strong, hitRatePercent, sampleCount, lowerBound, summary);
    }

    public static decimal WilsonLowerBoundPercent(decimal hitRatePercent, int sampleCount)
    {
        if (sampleCount <= 0) return 0m;

        const double z = 1.96d;
        var n = (double)sampleCount;
        var p = (double)Math.Clamp(hitRatePercent / 100m, 0m, 1m);
        var denominator = 1d + (z * z / n);
        var centre = p + (z * z / (2d * n));
        var margin = z * Math.Sqrt((p * (1d - p) / n) + (z * z / (4d * n)));
        return Math.Round((decimal)(100d * Math.Max(0d, (centre - margin) / denominator)), 1);
    }
}
