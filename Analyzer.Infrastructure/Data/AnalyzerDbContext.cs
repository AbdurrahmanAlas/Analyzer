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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Stock>(entity =>
        {
            entity.HasKey(x => x.Id);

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

            entity.HasOne(x => x.Stock)
                .WithMany()
                .HasForeignKey(x => x.StockId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StockAnalysis>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.HasOne(x => x.Stock)
                .WithMany()
                .HasForeignKey(x => x.StockId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Signal>(entity =>
        {
            entity.HasKey(x => x.Id);

            entity.Property(x => x.SignalType)
                .HasMaxLength(50);

            entity.HasOne(x => x.Stock)
                .WithMany()
                .HasForeignKey(x => x.StockId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}