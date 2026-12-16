using Lamar;
using Lamar.Microsoft.DependencyInjection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NLog;
using NLog.Extensions.Logging;
using TransactionProcessing.Shared.General;
using TransactionProcessing.Shared.Extensions;
using TransactionProcessing.Shared.Logger;
using TransactionProcessing.Shared.Middleware;
using TransactionProcessing.Shared.Serialisation;
using Sentry.Extensibility;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection;
using TransactionProcessorACL.Bootstrapper;
using TransactionProcessorACL.Endpoints;
using TransactionProcessorACL.Middleware;
using HealthChecks.UI.Client;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using TransactionProcessing.ApiDefaults;
using TransactionProcessing.CertificateDefaults;
using Microsoft.Extensions.Configuration.Memory;
using TransactionProcessing.ConfigurationService;
using TransactionProcessing.UnionResults.AspNetCore;
using TransactionProcessorACL.Common;

namespace TransactionProcessorACL;

[ExcludeFromCodeCoverage]
public class Program
{
    public static void Main(string[] args)
    {
        WebApplication app = CreateWebApplication(args);
        app.Run();
    }

    public static WebApplication CreateWebApplication(string[] args)
    {
        string contentRoot = Directory.GetCurrentDirectory();
        string nlogConfigPath = Path.Combine(contentRoot, "nlog.config");

        LogManager.Setup(builder =>
        {
            builder.SetupLogFactory(setup =>
            {
                setup.AddCallSiteHiddenAssembly(typeof(NlogLogger).Assembly);
                setup.AddCallSiteHiddenAssembly(typeof(TransactionProcessing.Shared.Logger.Logger).Assembly);
                setup.AddCallSiteHiddenAssembly(typeof(TenantMiddleware).Assembly);
            });
            builder.LoadConfigurationFromFile(nlogConfigPath);
        });

        WebApplicationBuilder appBuilder = WebApplication.CreateBuilder(args);
        appBuilder.Host.UseWindowsService();
        appBuilder.Host.UseLamar();
        appBuilder.Logging.AddConsole();
        appBuilder.Logging.AddNLog();

        // Supply a default that deployment configuration can override.
        appBuilder.Configuration.Sources.Insert(0, new MemoryConfigurationSource
        {
            InitialData = new Dictionary<string, string?>
            {
                ["ServiceOptions:KestrelOptions:ReloadEnabled"] = "true"
            }
        });
        appBuilder.WebHost.ConfigureTransactionProcessingHttps();

        bool isIntegrationTest = appBuilder.Environment.IsEnvironment("IntegrationTest");
        IReadOnlySet<IConfigurationProvider> trackedProviders = appBuilder.Configuration.TrackConfigurationProviders(configuration => {
            configuration.AddConfigurationService(options => {
                string? configServiceUrl = Environment.GetEnvironmentVariable("CONFIG_SERVICE_URL");
                string baseAddress = string.IsNullOrWhiteSpace(configServiceUrl)
                    ? configuration["ConfigurationHost:BaseAddress"]!
                    : configServiceUrl;
                options.BaseAddress = new Uri(baseAddress);
                options.ServiceId = configuration["ConfigurationHost:ServiceId"]!;
                options.ApiKey = configuration["ConfigurationHost:ApiKey"]!;

                if (isIntegrationTest) {
                    options.HttpClient = new HttpClient(new HttpClientHandler {
                                                                                  ServerCertificateCustomValidationCallback = (message, cert, chain, errors) => true
                                                                              });
                }
            });

            configuration.AddInMemoryCollection(new Dictionary<string, string?> {
                                                                                    ["HealthMonitoring:Service:Version"] =
                                                                                        Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "0.0.0.0"
                                                                                });

            // Add any other sources you want the endpoint to include here.

        });
        appBuilder.Configuration.AddEnvironmentVariables();

        IConfigurationRoot configuration = appBuilder.Configuration;
        ConfigurationReader.Initialise(configuration);
        ConfigureServices(appBuilder, configuration);
        ConfigureSentry(appBuilder, configuration);

        WebApplication app = appBuilder.Build();
        StringSerialiser.Initialise(app.Services.GetRequiredService<IStringSerialiser>());
        ConfigurePipeline(app, configuration, trackedProviders);

        return app;
    }
    
    private static void ConfigureServices(WebApplicationBuilder appBuilder, IConfiguration configuration)
    {
        appBuilder.Services.AddUnionResults();
        appBuilder.Host.ConfigureContainer<ServiceRegistry>((_, services) =>
        {
            services.IncludeRegistry(new MiddlewareRegistry(configuration, appBuilder.Environment));
            services.IncludeRegistry<ApplicationServiceRegistry>();
            services.IncludeRegistry(new ClientRegistry(appBuilder.Environment));
            services.IncludeRegistry(new MediatorRegistry(configuration));
            services.IncludeRegistry<MiscRegistry>();
            services.IncludeRegistry<SerialiserRegistry>();
        });
    }

    private static void ConfigureSentry(WebApplicationBuilder appBuilder, IConfiguration configuration)
    {
        IConfigurationSection sentrySection = configuration.GetSection("SentryConfiguration");
        if (sentrySection.Exists() && appBuilder.Environment.IsDevelopment() == false)
        {
            appBuilder.WebHost.UseSentry(options =>
            {
                options.Dsn = configuration["SentryConfiguration:Dsn"];
                options.SendDefaultPii = true;
                options.MaxRequestBodySize = RequestSize.Always;
                options.CaptureBlockingCalls = ConfigurationReader.GetValueOrDefault("SentryConfiguration", "CaptureBlockingCalls", false);
                options.IncludeActivityData = ConfigurationReader.GetValueOrDefault("SentryConfiguration", "IncludeActivityData", false);
                options.Release = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "unknown";
            });
        }
    }

    private static void ConfigurePipeline(WebApplication app, IConfigurationRoot configuration, IReadOnlySet<IConfigurationProvider> trackedProviders)
    {
        if (app.Environment.IsDevelopment())
        {
            app.UseDeveloperExceptionPage();
        }

        LogManager.Setup().LoadConfigurationFromFile("NLog.config");
        NLog.Logger logger = LogManager.GetLogger("TransactionProcessorACL");
        TransactionProcessing.Shared.Logger.Logger.Initialise(logger, "TransactionProcessorACL");
        configuration.LogConfiguration(TransactionProcessing.Shared.Logger.Logger.LogWarning);

        app.UseMiddleware<TenantMiddleware>();
        app.AddRequestResponseLogging();
        app.AddExceptionHandler();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseMiddleware<RequestAuditMiddleware>();
        app.UseMiddleware<VersionCheckMiddleware>();
        app.MapConfigurationEndpoint(trackedProviders);
        MapEndpoints(app);
        
        app.UseApiDefaults();
    }

    private static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapMerchantEndpoints();
        endpoints.MapReportingEndpoints();
        endpoints.MapTransactionEndpoints();
        endpoints.MapVoucherEndpoints();
        endpoints.MapHealthChecks("health", CreateHealthCheckOptions(TransactionProcessing.Shared.HealthChecks.HealthCheckMiddleware.WriteResponse))
            .WithName("Health")
            .WithTags("Health")
            .WithSummary("Check service health")
            .WithDescription("Runs the configured service health checks and returns their aggregate status. This route does not require an applicationVersion.")
            .WithMetadata(new ProducesResponseTypeMetadata(StatusCodes.Status200OK, typeof(object), new[] { EndpointDocumentationConstants.JsonMediaType }))
            .WithMetadata(new ProducesResponseTypeMetadata(StatusCodes.Status503ServiceUnavailable, typeof(object), new[] { EndpointDocumentationConstants.JsonMediaType }));
        endpoints.MapHealthChecks("healthui", CreateHealthCheckOptions(UIResponseWriter.WriteHealthCheckUIResponse))
            .WithName("HealthUi")
            .WithTags("Health")
            .WithSummary("Get health check details")
            .WithDescription("Runs all configured service health checks and returns the detailed Health Checks UI response. This route does not require an applicationVersion.")
            .WithMetadata(new ProducesResponseTypeMetadata(StatusCodes.Status200OK, typeof(object), new[] { EndpointDocumentationConstants.JsonMediaType }))
            .WithMetadata(new ProducesResponseTypeMetadata(StatusCodes.Status503ServiceUnavailable, typeof(object), new[] { EndpointDocumentationConstants.JsonMediaType }));
    }

    private static HealthCheckOptions CreateHealthCheckOptions(Func<HttpContext, HealthReport, Task> responseWriter)
    {
        return new HealthCheckOptions
        {
            Predicate = _ => true,
            ResponseWriter = responseWriter
        };
    }
}
