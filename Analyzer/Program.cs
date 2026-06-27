using Analyzer.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Analyzer.Application.Interfaces;
using Analyzer.Infrastructure.Repositories;

var builder = WebApplication.CreateBuilder(args);

// Razor Pages
builder.Services.AddRazorPages();
builder.Services.AddScoped<IStockRepository, StockRepository>();
// DbContext
builder.Services.AddDbContext<AnalyzerDbContext>(options =>
{
    options.UseSqlServer(
    builder.Configuration.GetConnectionString("DefaultConnection"));
});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseAuthorization();

app.MapRazorPages();

app.Run();
