namespace TransactionProcessorACL.Bootstrapper
{
    using TransactionProcessing.ClientProxyBase;
    using Lamar;
    using Microsoft.Extensions.DependencyInjection;
    using SecurityService.Client;
    using TransactionProcessing.Shared.General;
    using TransactionProcessing.Shared.Serialisation;
    using System;
    using System.Diagnostics.CodeAnalysis;
    using System.Net.Http;
    using System.Net.Security;
    using Microsoft.Extensions.Hosting;
    using TransactionProcessorACL.BusinessLogic.BackendAPI;
    using TransactionProcessorACL.Common;
    using TransactionProcessor.Client;

    /// <summary>
    /// 
    /// </summary>
    /// <seealso cref="Lamar.ServiceRegistry" />
    [ExcludeFromCodeCoverage]
    public class ClientRegistry : ServiceRegistry
    {
        private readonly Boolean AllowInvalidCertificates;

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientRegistry"/> class.
        /// </summary>
        public ClientRegistry() : this(false)
        {
        }

        public ClientRegistry(IHostEnvironment hostEnvironment) : this(hostEnvironment.IsEnvironment("IntegrationTest"))
        {
        }

        private ClientRegistry(Boolean allowInvalidCertificates)
        {
            this.AllowInvalidCertificates = allowInvalidCertificates;
            this.AddHttpContextAccessor();
            this.AddSingleton<RequestAuditContextAccessor>();
            this.AddTransient<CorrelationHeaderDelegatingHandler>();
            this.AddTransient<EstateReportingAuthorizationDiagnosticsHandler>();
            this.ConfigureHttpClientDefaults(builder =>
                builder.ConfigurePrimaryHttpMessageHandler(this.CreateHttpClientHandler)
                       .AddHttpMessageHandler<EstateReportingAuthorizationDiagnosticsHandler>());
            this.RegisterHttpClient<ISecurityServiceClient, SecurityServiceClient>()
                .ConfigurePrimaryHttpMessageHandler(this.CreateHttpClientHandler)
                .AddHttpMessageHandler<CorrelationHeaderDelegatingHandler>();
            this.RegisterHttpClient<ITransactionProcessorClient, TransactionProcessorClient>()
                .ConfigurePrimaryHttpMessageHandler(this.CreateHttpClientHandler)
                .AddHttpMessageHandler<CorrelationHeaderDelegatingHandler>();
            this.RegisterHttpClient<IEstateReportingApiClient, EstateReportingApiClient>()
                .ConfigurePrimaryHttpMessageHandler(this.CreateHttpClientHandler)
                .AddHttpMessageHandler<CorrelationHeaderDelegatingHandler>();
            Func<String, String> resolver(IServiceProvider container) => serviceName => ConfigurationReader.GetBaseServerUri(serviceName).OriginalString;
            this.AddSingleton<Func<String, String>>(resolver);
        }

        private HttpClientHandler CreateHttpClientHandler() => new()
        {
            ServerCertificateCustomValidationCallback = (message, certificate, chain, errors) =>
                this.AllowInvalidCertificates || errors == SslPolicyErrors.None
        };

        #endregion
    }

    [ExcludeFromCodeCoverage]
    public class SerialiserRegistry : ServiceRegistry
    {
        public SerialiserRegistry()
        {
            this.AddSingleton<IStringSerialiser, SystemTextJsonSerializer>();
            this.AddSingleton<Func<Object, String>>(_ => obj => StringSerialiser.Serialise(obj));
            this.AddSingleton<Func<String, Type, Object>>(_ => (str, type) => StringSerialiser.DeserializeObject<Object>(str, type));

            var serialiserSettings = SystemTextJsonSerializer.GetDefaultJsonSerializerOptions();

            this.AddSingleton(serialiserSettings);
        }
    }
}
