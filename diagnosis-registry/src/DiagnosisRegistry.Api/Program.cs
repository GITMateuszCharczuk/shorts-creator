using System.Text.Json;
using System.Text.Json.Serialization;
using DiagnosisRegistry.Api.Api;
using DiagnosisRegistry.Api.Application;
using DiagnosisRegistry.Api.Application.Reporting;
using DiagnosisRegistry.Api.Application.Validation;
using DiagnosisRegistry.Api.Application.ValueSets;
using DiagnosisRegistry.Api.GraphQL;
using DiagnosisRegistry.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
});

// Awarie wracają do klienta jako generyczny application/problem+json —
// treść wyjątku i stack trace zostają w logu serwera.
builder.Services.AddProblemDetails();

builder.Services.Configure<RegistryOptions>(
    builder.Configuration.GetSection(RegistryOptions.SectionName));
// Binder konfiguracji dokleja wartości tablicy do domyślnych — usuwamy duplikaty.
builder.Services.PostConfigure<RegistryOptions>(options =>
    options.SourceSystems = options.SourceSystems.Distinct(StringComparer.Ordinal).ToArray());
builder.Services.Configure<ReportingOptions>(
    builder.Configuration.GetSection(ReportingOptions.SectionName));

var connectionString = builder.Configuration.GetConnectionString("Registry")
    ?? "Data Source=diagnosis-registry.db";
builder.Services.AddDbContextFactory<RegistryDbContext>(options => options.UseSqlite(connectionString));
builder.Services.AddScoped(sp =>
    sp.GetRequiredService<IDbContextFactory<RegistryDbContext>>().CreateDbContext());

builder.Services.AddSingleton(TimeProvider.System);

// Zbiór dopuszczalnych kodów: statyczny zasób ValueSet wczytany raz przy starcie —
// brak pliku lub zły kształt zatrzymuje aplikację, zamiast psuć walidację po cichu.
builder.Services.AddSingleton<IValueSet>(_ =>
{
    var configuredPath = builder.Configuration["ValueSet:Path"] ?? "Resources/valueset-icd10.json";
    var path = new[]
        {
            System.IO.Path.Combine(builder.Environment.ContentRootPath, configuredPath),
            System.IO.Path.Combine(AppContext.BaseDirectory, configuredPath),
        }
        .FirstOrDefault(File.Exists)
        ?? throw new FileNotFoundException($"Nie znaleziono zasobu ValueSet: {configuredPath}");
    return JsonFileValueSet.LoadFromFile(path);
});

builder.Services.AddScoped<RegisterDiagnosisValidator>();
builder.Services.AddScoped<DiagnosisRegistrationService>();
builder.Services.AddScoped<ReportingService>();
builder.Services.AddScoped<DiagnosisRegistrationWorkflow>();
builder.Services.AddScoped<PatientService>();
builder.Services.AddScoped<DiagnosisQueryService>();
builder.Services.AddScoped<DiagnosisStatusService>();
builder.Services.AddSingleton<DiagnosisStatsRepository>();
builder.Services.AddSingleton<MockRegistryState>();
builder.Services.AddHostedService<SeedRunner>();

// Rozmowa z rejestrem sprawozdawczym idzie po HTTP — atrapy nie wolno obchodzić.
builder.Services.AddHttpClient<IReportingRegistryClient, ReportingRegistryHttpClient>((sp, http) =>
{
    var options = sp.GetRequiredService<IOptions<ReportingOptions>>().Value;
    http.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
    http.Timeout = TimeSpan.FromSeconds(10);
});

builder.Services
    .AddGraphQLServer()
    .AddQueryType<Query>()
    .AddMutationType<Mutation>();

var app = builder.Build();

// Schemat zakładany migracją przy starcie (nie EnsureCreated).
using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<RegistryDbContext>().Database.Migrate();
}

app.UseExceptionHandler();

app.MapPatientEndpoints();
app.MapDiagnosisEndpoints();
app.MapStatsEndpoints();
app.MapMockRegistryEndpoints();
app.MapGraphQL("/graphql");

app.Run();
