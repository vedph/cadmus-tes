using Cadmus.Api.Config;
using Cadmus.Api.Config.Services;
using Cadmus.Api.Controllers;
using Cadmus.Api.Controllers.Import;
using Cadmus.Api.Services;
using Cadmus.Api.Services.Seeding;
using Cadmus.Core;
using Cadmus.Core.Config;
using Cadmus.Seed;
using Cadmus.Tes.Services;
using Fusi.Api.DataServices.Mvc;
using Iconclass.Api.Controllers;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pleiades.Api.Controllers;
using Scalar.AspNetCore;
using Serilog;
using Serilog.Events;
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using TaxoStore.Api.Controllers.Services;

namespace CadmusTesApi;

/// <summary>
/// Program.
/// </summary>
public static class Program
{
    // startup log file name, Serilog is configured later via appsettings.json
    private const string STARTUP_LOG_NAME = "startup.log";

    private static void ConfigureAppServices(IServiceCollection services,
        IConfiguration config)
    {
        // Cadmus repository
        string dataCS = string.Format(
        config.GetConnectionString("Default")!,
            config.GetValue<string>("DatabaseNames:Data"));
        services.AddSingleton<IRepositoryProvider>(
            _ => new TesRepositoryProvider { ConnectionString = dataCS });

        // part seeder factory provider
        services.AddSingleton<IPartSeederFactoryProvider,
            TesPartSeederFactoryProvider>();

        // item browser factory provider
        services.AddSingleton<IItemBrowserFactoryProvider>(_ =>
        new StandardItemBrowserFactoryProvider(
                config.GetConnectionString("Default")!));

        // metadata builder factory provider
        services.AddSingleton<IItemMetadataBuilderFactoryProvider>(_ =>
            new StandardItemMetadataBuilderFactoryProvider(
                config.GetConnectionString("Default")!));

        // index and graph
        ServiceConfigurator.ConfigureIndexServices(services, config);
        ServiceConfigurator.ConfigureGraphServices(services, config);

        // previewer
        services.AddSingleton(p => ServiceConfigurator.GetPreviewer(p, config));

        // data services (see Fusi.Api.DataServices): each reads its options
        // from the homonymous configuration section and connection string,
        // and registers its repository, controllers, status, health check,
        // and background initialization, which seeds its data when missing
        // without blocking the startup. Each initializes independently:
        // until its data are ready, its endpoints return 503. These calls
        // must precede AddControllersAsServices (see Main), so that their
        // controllers are registered as services.

        // TaxoStore (section TaxoStore, ConnectionStrings:TaxoStore; seeded
        // from wwwroot/taxo/*.csv only when the database is created)
        services.AddTaxoStoreServices(config);

        // Iconclass (section Iconclass, ConnectionStrings:Iconclass; seeded
        // from the data files in Iconclass:DataDirectory)
        services.AddIconclassServices(config);

        // Pleiades (section Pleiades, ConnectionStrings:Pleiades; requires
        // PostGIS; seeded from the binary dumps in Pleiades:DataDirectory)
        services.AddPleiadesServices(config);
    }

    /// <summary>
    /// Entry point.
    /// </summary>
    /// <param name="args">The arguments.</param>
    public static async Task<int> Main(string[] args)
    {
        // early startup logging to ensure we catch any exceptions
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .MinimumLevel.Override("Microsoft", LogEventLevel.Information)
            .Enrich.FromLogContext()
            .WriteTo.Console()
#if DEBUG
            .WriteTo.File(STARTUP_LOG_NAME, rollingInterval: RollingInterval.Day)
#endif
            .CreateLogger();

        try
        {
            Log.Information("Starting Cadmus API host");
            ServiceConfigurator.DumpEnvironmentVars();

            WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
            ServiceConfigurator.ConfigureLogger(builder);

            IConfiguration config = new ConfigurationService(builder.Environment)
                .Configuration;

            ServiceConfigurator.ConfigureServices(builder.Services, config,
                builder.Environment);
            ConfigureAppServices(builder.Services, config);

            builder.Services.AddOpenApi();

            // controllers from libraries: Cadmus.Api.Controllers(.Import); the
            // data services (TaxoStore, Iconclass) add their own controllers
            // in ConfigureAppServices, before this call
            builder.Services.AddControllers()
                .AddApplicationPart(typeof(ItemController).Assembly)
                .AddApplicationPart(typeof(ThesaurusImportController).Assembly)
                .AddControllersAsServices();

            WebApplication app = builder.Build();

            // security pipeline (see ServiceConfigurator.UseSecurityPipeline in
            // Cadmus.Api.Config): forwarded headers, security headers, exception
            // handler, HTTPS (HSTS and redirection), CORS, authentication, rate
            // limiter, authorization. It is configured via the ForwardedHeaders,
            // SecurityHeaders, Server, AllowedOrigins and RateLimit settings: see
            // the Cadmus deployment documentation.
            ServiceConfigurator.UseSecurityPipeline(app, config);
            // proxy
            app.UseResponseCaching();

            // seed auth database (via Services/HostAuthSeedExtensions)
            await app.SeedAuthAsync();

            // seed Cadmus database (via Services/HostSeedExtension)
            await app.SeedAsync();

            // map controllers and Scalar API
            app.MapControllers();
            // health checks: all (/health), and data services only (/health/data)
            app.MapHealthChecks("/health");
            app.MapDataServicesHealthChecks();
            // status of all the data services (api/data-services/status)
            app.MapDataServicesStatus();
            app.MapOpenApi();
            app.MapScalarApiReference(options =>
            {
                options.WithTitle("Cadmus TES API")
                       .AddPreferredSecuritySchemes("Bearer");
            });

            Log.Information("Running API");
            await app.RunAsync();

            return 0;
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Cadmus API host terminated unexpectedly");
            Debug.WriteLine(ex.ToString());
            Console.WriteLine(ex.ToString());
            return 1;
        }
        finally
        {
            await Log.CloseAndFlushAsync();
        }
    }
}
