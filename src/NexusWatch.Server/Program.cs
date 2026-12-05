using System.Text.Json.Serialization;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using NexusWatch.Server.Data;
using NexusWatch.Server.Hosting;
using NexusWatch.Server.Services;
using Serilog;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

builder.Host.UseSerilog((context, logger) => logger.ReadFrom.Configuration(context.Configuration)
    .Enrich.FromLogContext()
    .WriteTo.Console(formatProvider: System.Globalization.CultureInfo.InvariantCulture));

builder.ConfigureNexusKestrel();

builder.Services.AddDbContext<NexusDbContext>((sp, options) =>
    options.UseNpgsql(sp.GetRequiredService<IConfiguration>().GetConnectionString("Database")
        ?? throw new InvalidOperationException("ConnectionStrings:Database is not configured.")));

builder.AddNexusSecurity();
builder.Services.AddNexusRateLimiting();

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.SerializerOptions.Converters.Add(new NulStrippingStringConverter());
});
builder.Services.AddSignalR().AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddHttpContextAccessor();
builder.Services.AddValidatorsFromAssemblyContaining<Program>();
builder.Services.Configure<SmtpOptions>(config.GetSection("Smtp"));

builder.Services.AddNexusServices();
builder.Services.AddNexusWorkersAndHealth(config);

var app = builder.Build();
if (await app.RunLocalAgentCommandAsync(args)) return;
if (await app.InitializeDatabaseAsync(args)) return;

app.UseNexusPipeline();
app.MapNexusRoutes();
app.Run();

public partial class Program;
