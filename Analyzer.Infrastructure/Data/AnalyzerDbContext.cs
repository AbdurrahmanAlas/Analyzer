using Analyzer.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace Analyzer.Infrastructure.Data;

public class AnalyzerDbContext : DbContext
{
    public AnalyzerDbContext(
        DbContextOptions<AnalyzerDbContext> options)
        : base(options)
    {
    }

    public DbSet<Stock> Stocks => Set<Stock>();

    public DbSet<StockPrice> StockPrices => Set<StockPrice>();

    public DbSet<StockAnalysis> StockAnalyses => Set<StockAnalysis>();

    public DbSet<Signal> Signals => Set<Signal>();

    public DbSet<IntradaySignalChange> IntradaySignalChanges => Set<IntradaySignalChange>();

    public DbSet<IntradaySignalState> IntradaySignalStates => Set<IntradaySignalState>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Stock>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.HasIndex(x => x.Symbol)
                .IsUnique();

            entity.Property(x => x.Symbol)
                .IsRequired()
                .HasMaxLength(20);

            entity.Property(x => x.Name)
                .IsRequired()
                .HasMaxLength(200);
        });

        modelBuilder.Entity<StockPrice>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.HasIndex(x => new { x.StockId, x.Date })
                .IsUnique();

            entity.Property(x => x.Open)
                .HasPrecision(18, 4);

            entity.Property(x => x.High)
                .HasPrecision(18, 4);

            entity.Property(x => x.Low)
                .HasPrecision(18, 4);

            entity.Property(x => x.Close)
                .HasPrecision(18, 4);

            entity.HasOne(x => x.Stock)
                .WithMany()
                .HasForeignKey(x => x.StockId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StockAnalysis>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.HasIndex(x => new { x.StockId, x.AnalysisDate })
                .IsUnique();

            entity.Property(x => x.Rsi)
                .HasPrecision(18, 4);

            entity.Property(x => x.Macd)
                .HasPrecision(18, 4);

            entity.Property(x => x.Ema50)
                .HasPrecision(18, 4);

            entity.Property(x => x.Ema200)
                .HasPrecision(18, 4);

            entity.HasOne(x => x.Stock)
                .WithMany()
                .HasForeignKey(x => x.StockId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Signal>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.HasIndex(x => new { x.StockId, x.SignalDate })
                .IsUnique();

            entity.Property(x => x.SignalType)
                .HasMaxLength(50);

            entity.HasOne(x => x.Stock)
                .WithMany()
                .HasForeignKey(x => x.StockId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<IntradaySignalChange>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.HasIndex(x => new { x.SessionDate, x.ChangedAt });

            entity.Property(x => x.Symbol)
                .IsRequired()
                .HasMaxLength(20);

            entity.Property(x => x.PreviousRecommendation)
                .HasMaxLength(50);

            entity.Property(x => x.NewRecommendation)
                .HasMaxLength(50);

            entity.Property(x => x.ClosePrice)
                .HasPrecision(18, 4);
        });

        modelBuilder.Entity<IntradaySignalState>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.HasIndex(x => new { x.Symbol, x.SessionDate })
                .IsUnique();

            entity.Property(x => x.Symbol)
                .IsRequired()
                .HasMaxLength(20);

            entity.Property(x => x.Recommendation)
                .HasMaxLength(50);

            entity.Property(x => x.ClosePrice)
                .HasPrecision(18, 4);
        });
    }
}