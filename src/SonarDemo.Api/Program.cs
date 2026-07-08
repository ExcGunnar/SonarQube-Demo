using SonarDemo.Api.Clients;
using SonarDemo.Api.Data;
using SonarDemo.Api.Options;
using SonarDemo.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddControllers();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.Configure<WeatherOptions>(builder.Configuration.GetSection(WeatherOptions.SectionName));

builder.Services.AddHttpClient<IWeatherClient, OpenMeteoClient>();

var dbPath = Path.Combine(builder.Environment.ContentRootPath, "weatherhistory.db");
var connectionString = $"Data Source={dbPath}";
builder.Services.AddSingleton<ILookupHistoryRepository>(_ => new LookupHistoryRepository(connectionString));

builder.Services.AddScoped<IWeatherService, WeatherService>();

var app = builder.Build();

// Ensure the SQLite database and schema exist before serving traffic.
using (var scope = app.Services.CreateScope())
{
    var historyRepository = scope.ServiceProvider.GetRequiredService<ILookupHistoryRepository>();
    await historyRepository.InitializeAsync();
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();

app.UseAuthorization();

app.MapControllers();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

await app.RunAsync();

/// <summary>
/// Exposes the generated Program class for WebApplicationFactory-based integration tests.
/// </summary>
public partial class Program { }
