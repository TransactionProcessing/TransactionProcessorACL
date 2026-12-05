using HealthMonitoring.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using TransactionProcessing.Shared.Authorisation;
using TransactionProcessing.ApiDefaults;

namespace TransactionProcessorACL.Bootstrapper
{
    using Lamar;
    using Microsoft.Extensions.DependencyInjection;
    using OpenIddict.Validation.AspNetCore;
    using TransactionProcessing.Shared.Extensions;
    using TransactionProcessing.Shared.General;
    using TransactionProcessing.Shared.Serialisation;
    using System;
    using System.ComponentModel;
    using System.Diagnostics.CodeAnalysis;
    using System.Linq;
    using System.Net.Http;
    using System.Net.Security;
    using System.Reflection;
    using System.Text.Json;
    using System.Threading.Tasks;
    using Microsoft.AspNetCore.OpenApi;

    /// <summary>
    /// 
    /// </summary>
    /// <seealso cref="Lamar.ServiceRegistry" />
    [ExcludeFromCodeCoverage]
    public class MiddlewareRegistry : ServiceRegistry
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="MiddlewareRegistry"/> class.
        /// </summary>
        public MiddlewareRegistry(IConfiguration configuration, IHostEnvironment hostEnvironment)
        {
            this.ConfigureHealthChecks();
            this.ConfigureAuthentication(hostEnvironment);
            this.ConfigurePasswordTokenHandling();
            this.ConfigureJsonOptions();
            this.ConfigureControllers();
            this.AddHealthMonitoringRegistration(configuration);
            this.AddApiDefaults(options => {
                options.Title = "Transaction Processor ACL";
                options.Description = "Anti Corruption Layer for Transaction Processing";
            });
            this.ConfigureAll<OpenApiOptions>(options => options.AddSchemaTransformer((schema, context, _) =>
            {
                DescriptionAttribute? description = context.JsonPropertyInfo?.AttributeProvider?
                    .GetCustomAttributes(typeof(DescriptionAttribute), inherit: true)
                    .OfType<DescriptionAttribute>()
                    .FirstOrDefault();

                if (description is not null)
                    schema.Description = description.Description;

                return Task.CompletedTask;
            }));
        }

        /// <summary>
        /// APIs the endpoint HTTP handler.
        /// </summary>
        /// <param name="serviceProvider">The service provider.</param>
        /// <returns></returns>
        private HttpClientHandler ApiEndpointHttpHandler(IServiceProvider serviceProvider)
        {
            IHostEnvironment hostEnvironment = serviceProvider.GetRequiredService<IHostEnvironment>();

            return new HttpClientHandler {
                                             ServerCertificateCustomValidationCallback = (message,
                                                                                          cert,
                                                                                          chain,
                                                                                          errors) =>
                                             {
                                                 return hostEnvironment.IsEnvironment("IntegrationTest") || errors == SslPolicyErrors.None;
                                             }
                                         };
        }

        private void ConfigureAuthentication(IHostEnvironment hostEnvironment)
        {
            this.AddAuthentication(options =>
            {
                options.DefaultScheme = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;
            });

            this.AddOpenIddict()
                .AddValidation(options =>
                {
                    // Same as your Authority
                    options.SetIssuer(new Uri(ConfigurationReader.GetValue("SecurityConfiguration", "Authority")));

                    // Enables discovery and HTTP backchannel support. Integration tests use
                    // self-signed certificates; retain normal certificate validation elsewhere.
                    options.UseSystemNetHttp()
                        .ConfigureHttpClientHandler(handler =>
                        {
                            handler.ServerCertificateCustomValidationCallback = (message, certificate, chain, errors) =>
                                hostEnvironment.IsEnvironment("IntegrationTest") || errors == SslPolicyErrors.None;
                        });

                    // Register the ASP.NET Core integration
                    options.UseAspNetCore();

                    // Optionally set expected audience(s):
                    options.AddAudiences(ConfigurationReader.GetValue("SecurityConfiguration", "ApiName"));



                });

            this.AddAuthorization();
        }

        private void ConfigureControllers()
        {
            this.AddControllers();
            Assembly assembly = this.GetType().GetTypeInfo().Assembly;
            this.AddMvcCore().AddApplicationPart(assembly).AddControllersAsServices();
        }

        private void ConfigureHealthChecks()
        {
            this.AddHealthChecks()
                .AddSecurityService(this.ApiEndpointHttpHandler)
                .AddTransactionProcessorService(this.ApiEndpointHttpHandler);
        }

        private void ConfigureJsonOptions()
        {
            this.ConfigureHttpJsonOptions(options => {
                JsonSerializerConfiguration.ConfigureMinimalApi(options.SerializerOptions);
            });
        }

        private void ConfigurePasswordTokenHandling()
        {
            this.AddPasswordTokenPolicy();
            this.AddPasswordTokenHandler();            
        }
    }

    public static class JsonSerializerConfiguration
    {
        public static void ConfigureMinimalApi(JsonSerializerOptions serializerOptions)
        {
            var defaultOptions = SystemTextJsonSerializer.GetDefaultJsonSerializerOptions();
            serializerOptions.PropertyNamingPolicy = defaultOptions.PropertyNamingPolicy;
            serializerOptions.DictionaryKeyPolicy = defaultOptions.DictionaryKeyPolicy;
            serializerOptions.ReferenceHandler = defaultOptions.ReferenceHandler;
            serializerOptions.WriteIndented = defaultOptions.WriteIndented;
            serializerOptions.Converters.Add(new DateTimeSpaceConverter());
        }
    }
}
