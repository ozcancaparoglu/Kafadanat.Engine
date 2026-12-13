using Application;
using Infrastructure;
using Occanc.Logging;
using Occanc.Logging.Elasticsearch;
using Occanc.Telemetry;
using Serilog;
using Web.Api.Extensions;

var builder = WebApplication.CreateBuilder(args);

// Console as well as Elasticsearch, so `kubectl logs` shows errors without a port-forward to ES.
builder.Host.UseLogging((cfg, ctx) => cfg
    .WriteToElasticsearch(ctx)
    .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}"));

// Traces and metrics over OTLP. Nothing is exported until Occanc__Telemetry__OtlpEndpoint (or OTEL_EXPORTER_OTLP_ENDPOINT) is set.
builder.Services.AddOccancTelemetry(builder.Configuration);

builder.Services
    .AddApplication()
    .AddInfrastructure(builder.Configuration);

builder.Services
    .AddHealthChecks()
    .AddNpgSql(builder.Configuration.GetConnectionString("Database")!);

var app = builder.Build();

app.UseSerilogRequestLogging();

app.MapHealthChecks("/health");

app.ApplyMigrations();

app.Run();
