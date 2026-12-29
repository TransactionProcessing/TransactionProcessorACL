using DotNet.Testcontainers.Builders;
using EventStore.Client;
using KurrentDB.Client;
using SecurityService.DataTransferObjects;
using Shouldly;
using System.Linq;
using System.Text.Json;
using TransactionProcessing.Shared.IntegrationTesting;
using TransactionProcessing.Shared.IntegrationTesting.TestContainers;
using TransactionProcessing.Shared.Serialisation;
using TransactionProcessing.UnionResults;

namespace TransactionProcessor.IntegrationTests.Common {
    using Client;
    using SecurityService.Client;
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Net.Http;
    using System.Threading;
    using System.Threading.Tasks;
    using TestHosts.Clients;
    
    /// <summary>
    /// 
    /// </summary>
    /// <seealso cref="Shared.IntegrationTesting.DockerHelper" />
    public class DockerHelper : global::TransactionProcessing.Shared.IntegrationTesting.Docker.NewDockerHelper {
        #region Fields

        /// <summary>
        /// The HTTP client
        /// </summary>
        public HttpClient HttpClient;

        public HttpClient TestHostHttpClient;

        /// <summary>
        /// The security service client
        /// </summary>
        public ISecurityServiceClient SecurityServiceClient;

        /// <summary>
        /// The transaction processor client
        /// </summary>
        public ITransactionProcessorClient TransactionProcessorClient;

        private const String MinimumSupportedApplicationVersion = "1.0.5";

        private readonly TestingContext TestingContext;

        public KurrentDBProjectionManagementClient ProjectionManagementClient;

        public IAgencyBankingClient AgencyBankingClient;

        #endregion

        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="DockerHelper"/> class.
        /// </summary>
        /// <param name="logger">The logger.</param>
        public DockerHelper() {
            //this.IsSecureKurrentDb = false;
            this.TestingContext = new TestingContext();
            StringSerialiser.Initialise((IStringSerialiser)new SystemTextJsonSerializer(SystemTextJsonSerializer.GetDefaultJsonSerializerOptions()));
        }

        #endregion

        #region Methods

        //public override ContainerBuilder SetupTransactionProcessorAclContainer() {
        //    IntegrationTestCertificate certificate = this.IntegrationTestCertificate
        //        ?? throw new InvalidOperationException("The integration test certificate was not initialized before ACL container setup.");

        //    Dictionary<String, String> environmentVariables = this.GetCommonEnvironmentVariables();
        //    environmentVariables["ASPNETCORE_ENVIRONMENT"] = "IntegrationTest";
        //    environmentVariables["urls"] = $"https://*:{DockerPorts.TransactionProcessorAclDockerPort}";
        //    environmentVariables["ServiceOptions__KestrelOptions__Path"] = certificate.GetContainerCertificatePath();
        //    environmentVariables["ServiceOptions__KestrelOptions__Password"] = certificate.Password;

        //    foreach (KeyValuePair<String, String> additionalVariable in this.GetAdditionalVariables(ContainerType.TransactionProcessorAcl)) {
        //        environmentVariables[additionalVariable.Key] = additionalVariable.Value;
        //    }

        //    (String imageName, Boolean useLatest) imageDetails = this.GetImageDetails(ContainerType.TransactionProcessorAcl)
        //        .Value.ShouldBeOfType<Success<(String imageName, Boolean useLatest)>>().Value;

        //    return new ContainerBuilder(imageDetails.imageName)
        //        .WithName(this.TransactionProcessorAclContainerName)
        //        .WithEnvironment(environmentVariables)
        //        .MountHostFolder(this.HostTraceFolder)
        //        .MountHostFolder(certificate.CertificateDirectory, certificate.ContainerCertificateDirectory)
        //        .WithPortBinding(DockerPorts.TransactionProcessorAclDockerPort, true);
        //}

        //protected override String GenerateKurrentDbConnectionString(String userName = "admin", String password = "changeit") {
        //    String eventStoreAddress = $"esdb://{userName}:{password}@{this.KurrentDbContainerName}:{DockerPorts.KurrentDbHttpDockerPort}?tls=false&defaultDeadline=240000";

        //    return eventStoreAddress;
        //}

        protected override async Task<Result> CreateSubscription(EndpointDefinition endpointDefinition, String indexName, String tag, CancellationToken cancellationToken) {
            if (endpointDefinition == null) {
                return Results.Fail("Endpoint definition must not be null");
            }

            if (this.SubscriptionServiceClient == null) {
                return Results.Fail("SubscriptionServiceClient needs initialised");
            }

            // Check if the endpoint exists already
            SubscriptionApiResponse<IReadOnlyCollection<EndpointDefinition>> existingEndpoints = await this.SubscriptionServiceClient.GetEndpointsAsync(cancellationToken);
            if (existingEndpoints.IsSuccessStatusCode == false) {
                return Results.Fail($"Error getting existing endpoints Status Code = {existingEndpoints.StatusCode}");
            }


            if (existingEndpoints.Value.SingleOrDefault(s => s.Url == endpointDefinition.Url) == null) {
                // Need to create a new endpoint here
                SubscriptionApiResponse<EndpointDefinition> result = await this.SubscriptionServiceClient.CreateEndpointAsync(endpointDefinition, cancellationToken);
                if (result.IsSuccessStatusCode == false)
                    return Results.Fail($"Error creating endpoint name {endpointDefinition.Name} Status Code = {result.StatusCode}");
            }

            String subscriptionId = $"{indexName}_{endpointDefinition.Name}_{tag}";

            SubscriptionApiResponse<IReadOnlyCollection<SubscriptionDefinition>> subscriptionConfigList = await this.SubscriptionServiceClient.GetSubscriptionConfigurationsAsync(cancellationToken);

            if (!subscriptionConfigList.IsSuccessStatusCode)
                return Results.Fail($"Error getting subscription configurations Status Code = {subscriptionConfigList.StatusCode}");

            if (subscriptionConfigList.Value.SingleOrDefault(x => x.SubscriptionId == subscriptionId) == null) {
                SubscriptionConfigurationRequest subscriptionConfigurationRequest = new();
                subscriptionConfigurationRequest = subscriptionConfigurationRequest with {
                    ContinueOnParked = true,
                    CheckpointBatchSize = 100,
                    EndpointUrl = endpointDefinition.Url,
                    RetryDelaySeconds = 5,
                    RetryMaxAttempts = 2,
                    SecondaryIndexName = indexName,
                    SoftDeleteParked = true,
                    SubscriptionId = subscriptionId,
                    Tag = tag,
                    TimeoutSeconds = 60,
                };

                SubscriptionApiResponse<SubscriptionDefinition> result = await this.SubscriptionServiceClient.CreateSubscriptionConfigurationAsync(subscriptionConfigurationRequest, cancellationToken);
                if (result.IsSuccessStatusCode == false)
                    return Results.Fail($"Error subscription configuration id {subscriptionConfigurationRequest.SubscriptionId} Status Code = {result.StatusCode}");
            }

            return Results.Ok();
        }

        //public override Dictionary<String, String> GetCommonEnvironmentVariables() {
        //    Dictionary<String, String> environmentVariables = base.GetCommonEnvironmentVariables();
        //    environmentVariables["AppSettings:TransactionProcessorApi"] =
        //        $"https://{this.TransactionProcessorContainerName}:{DockerPorts.TransactionProcessorDockerPort}";
        //    environmentVariables["AppSettings:MessagingServiceApi"] =
        //        $"https://{this.MessagingServiceContainerName}:{DockerPorts.MessagingServiceDockerPort}";
        //    return environmentVariables;
        //}

        //public override ContainerBuilder SetupTransactionProcessorContainer() {
        //    if (this.AdditionalVariables.TryGetValue(ContainerType.TransactionProcessor, out Dictionary<String, String> additionalVariables) == false) {
        //        additionalVariables = new Dictionary<String, String>();
        //        this.AdditionalVariables.Add(ContainerType.TransactionProcessor, additionalVariables);
        //    }

        //    additionalVariables["AppSettings:HttpClientIgnoreCertificateErrors"] = "true";

        //    return base.SetupTransactionProcessorContainer();
        //}

        /// <summary>
        /// Starts the containers for scenario run.
        /// </summary>
        /// <param name="scenarioName">Name of the scenario.</param>
        public override async Task StartContainersForScenarioRun(String scenarioName, DockerServices dockerServices, CancellationToken cancellationToken) {
            this.HostTraceFolder = Path.Combine(Directory.GetCurrentDirectory(), "trace");
            await base.StartContainersForScenarioRun(scenarioName, dockerServices, cancellationToken);

            //// The shared helper cannot probe this container over HTTPS. Wait for its HTTPS endpoint directly
            //// so scenarios do not send requests while Kestrel is still starting.
            //using (HttpClient healthCheckClient = new HttpClient(new HttpClientHandler {
            //    ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            //})) {
            //    await Retry.ForEventually(async () => {
            //        using HttpResponseMessage response = await healthCheckClient.GetAsync(
            //            $"https://127.0.0.1:{this.TransactionProcessorPort}/health",
            //            cancellationToken);
            //        response.EnsureSuccessStatusCode();
            //    }, TimeSpan.FromMinutes(3));
            //}

            // Setup the base address resolvers
            String SecurityServiceBaseAddressResolver(String api) => $"https://127.0.0.1:{this.HostPorts[ContainerType.SecurityService]}";
            String TransactionProcessorBaseAddressResolver(String api) => $"https://127.0.0.1:{this.HostPorts[ContainerType.TransactionProcessor]}";
            String TransactionProcessorAclBaseAddressResolver(String api) => $"https://127.0.0.1:{this.HostPorts[ContainerType.TransactionProcessorAcl]}";
            String TestHostServiceBaseAddressResolver(String api) => $"https://127.0.0.1:{this.HostPorts[ContainerType.TestHost]}";

            HttpClientHandler clientHandler = new HttpClientHandler {
                ServerCertificateCustomValidationCallback = (message,
                                                             certificate2,
                                                             arg3,
                                                             arg4) =>
                {
                    return true;
                }
            };
            HttpClient httpClient = new(clientHandler);
            this.SecurityServiceClient = new SecurityServiceClient(SecurityServiceBaseAddressResolver, httpClient, Serialise, Deserialise);
            this.TransactionProcessorClient = new TransactionProcessorClient(TransactionProcessorBaseAddressResolver, httpClient, Serialise, Deserialise);
            this.TestHostHttpClient = new HttpClient(clientHandler);
            this.TestHostHttpClient.BaseAddress = new Uri($"https://127.0.0.1:{this.HostPorts[ContainerType.TestHost]}");
            this.AgencyBankingClient = new AgencyBankingClient(TestHostServiceBaseAddressResolver, httpClient, Serialise_CamelCase, this.Deserialise_CamelCase);
            this.HttpClient = new HttpClient(clientHandler);
            this.HttpClient.BaseAddress = new Uri(TransactionProcessorAclBaseAddressResolver(String.Empty));
            this.HttpClient.Timeout = TimeSpan.FromMinutes(5);

            //this.Trace("About to configure Test Bank");
            //String callbackUrl = $"https://{this.CallbackHandlerContainerName}:{DockerPorts.CallbackHandlerDockerPort}/api/callbacks";
            //await this.ConfigureTestBank(DockerHelper.TestBankSortCode, DockerHelper.TestBankAccountNumber, callbackUrl);
            //this.Trace("Test Bank Configured");

            this.ProjectionManagementClient = new KurrentDBProjectionManagementClient(this.ConfigureKurrentDbSettings());

            Result<TokenResponse> bootstrapToken = await this.SecurityServiceClient.GetToken("management-bootstrap", "management-bootstrap-secret", CancellationToken.None);

            if (bootstrapToken.IsSuccess() == false) {
                throw new InvalidOperationException("Unable to obtain the integration-test management bootstrap token.");
            }

            this.AccessToken = bootstrapToken.Value switch {
                                   Success<TokenResponse> t => t.Value.AccessToken,
                                   _ => throw new InvalidOperationException("Unable to obtain the integration-test management bootstrap token.")
                               };
        }

        public String AccessToken;

        //private async Task WaitForHttpsHealthCheck(DockerServices service, Int32 port, CancellationToken cancellationToken) {
        //    DateTimeOffset deadline = DateTimeOffset.UtcNow.AddMinutes(3);
        //    Exception lastException = null;

        //    while (DateTimeOffset.UtcNow < deadline) {
        //        cancellationToken.ThrowIfCancellationRequested();
        //        try {
        //            Result<String> result = await this.HealthCheckClient.PerformHealthCheck(
        //                "https",
        //                "127.0.0.1",
        //                port,
        //                cancellationToken);

        //            if (result.Value is not Success<String> success) {
        //                String message = result.GetErrors().FirstOrDefault()?.Message ?? "Health check returned no result.";
        //                throw new InvalidOperationException($"HTTPS health check failed for {service} [{message}]");
        //            }

        //            using JsonDocument healthResponse = JsonDocument.Parse(success.Value);
        //            String status = healthResponse.RootElement.GetProperty("status").GetString();
        //            if (status == "Healthy") {
        //                return;
        //            }

        //                throw new InvalidOperationException($"{service} health status was [{status}]");
        //        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
        //            throw;
        //        } catch (Exception exception) {
        //            lastException = exception;
        //        }

        //        TimeSpan remaining = deadline - DateTimeOffset.UtcNow;
        //        if (remaining > TimeSpan.Zero) {
        //            await Task.Delay(TimeSpan.FromSeconds(Math.Min(20, remaining.TotalSeconds)), cancellationToken);
        //        }
        //    }

        //    throw new InvalidOperationException($"{service} did not become healthy over HTTPS within three minutes.", lastException);
        //}

        //private async Task WaitForFileProcessorResponse(CancellationToken cancellationToken) {
        //    DateTimeOffset deadline = DateTimeOffset.UtcNow.AddMinutes(3);
        //    Exception lastException = null;

        //    using HttpClient client = new();
        //    while (DateTimeOffset.UtcNow < deadline) {
        //        cancellationToken.ThrowIfCancellationRequested();
        //        try {
        //            using HttpResponseMessage response = await client.GetAsync(
        //                $"http://127.0.0.1:{this.FileProcessorPort}/healthui",
        //                cancellationToken);

        //            if ((Int32)response.StatusCode < 500 || (Int32)response.StatusCode == 503) {
        //                return;
        //            }

        //            lastException = new HttpRequestException(
        //                $"FileProcessor readiness endpoint returned HTTP {(Int32)response.StatusCode}.");
        //        } catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
        //            throw;
        //        } catch (Exception exception) {
        //            lastException = exception;
        //        }

        //        await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
        //    }

        //    throw new InvalidOperationException("FileProcessor did not respond over HTTP within three minutes.", lastException);
        //}

        //private void DumpDockerContainerState() {
        //    ProcessStartInfo startInfo = new ProcessStartInfo {
        //        FileName = "docker",
        //        Arguments = "ps -a --no-trunc --format \"table {{.ID}}\\t{{.Names}}\\t{{.Status}}\\t{{.Image}}\\t{{.Ports}}\"",
        //        RedirectStandardOutput = true,
        //        RedirectStandardError = true,
        //        UseShellExecute = false,
        //        CreateNoWindow = true
        //    };

        //    using Process process = Process.Start(startInfo);
        //    if (process == null) {
        //        Console.WriteLine("Unable to start docker diagnostics process.");
        //        return;
        //    }

        //    String output = process.StandardOutput.ReadToEnd();
        //    String error = process.StandardError.ReadToEnd();
        //    process.WaitForExit();

        //    Console.WriteLine("Docker containers at container startup failure:");
        //    Console.WriteLine(output);
        //    if (String.IsNullOrWhiteSpace(error) == false) {
        //        Console.WriteLine("Docker diagnostics error:");
        //        Console.WriteLine(error);
        //    }
        //}

        String Serialise(Object arg) {
            return StringSerialiser.Serialise<Object>(arg, new SerialiserOptions(SerialiserPropertyFormat.SnakeCase));
        }

        Object Deserialise(String arg, Type type) {
            return StringSerialiser.DeserializeObject<Object>(arg, type, new SerialiserOptions(SerialiserPropertyFormat.SnakeCase));
        }

        String Serialise_CamelCase(Object arg) {
            return StringSerialiser.Serialise<Object>(arg, new SerialiserOptions(SerialiserPropertyFormat.CamelCase));
        }

        Object Deserialise_CamelCase(String arg, Type type) {
            return StringSerialiser.DeserializeObject<Object>(arg, type, new SerialiserOptions(SerialiserPropertyFormat.CamelCase));
        }

        //public override Dictionary<String, String> GetAdditionalVariables(ContainerType containerType) {
        //    Dictionary<String, String> additionalVariables = base.GetAdditionalVariables(containerType);

        //    if (containerType == ContainerType.TransactionProcessorAcl &&
        //        (this.RequiredDockerServices & DockerServices.EstateReporting) == DockerServices.EstateReporting) {
        //        additionalVariables["AppSettings:EstateReportingApi"] =
        //            $"https://{this.EstateReportingContainerName}:{DockerPorts.EstateReportingDockerPort}";
        //    }

        //    if (containerType == ContainerType.TransactionProcessorAcl) {
        //        additionalVariables["AppSettings:HttpClientIgnoreCertificateErrors"] = "true";
        //        additionalVariables["Logging:LogLevel:Microsoft.AspNetCore.Authorization"] = "Debug";
        //    }
            
        //    if (containerType == ContainerType.EstateReporting) {
        //        additionalVariables["ConnectionStrings:TransactionProcessorReadModel"] = this.SetConnectionString("TransactionProcessorReadModel", this.UseSecureSqlServerDatabase);
        //    }

        //    additionalVariables["CONFIG_SERVICE_URL"] = $"https://{this.ConfigServiceContainerName}:{DockerPorts.ConfigServiceDockerPort}";

        //    return additionalVariables;
        //}

        //public override ContainerBuilder SetupSecurityServiceContainer() {
        //    Dictionary<String, String> additionalVariables = new();
        //    additionalVariables.Add("ServiceOptions:OAuth:LegacyGrantTypeClients:password:1", "estateClient");
        //    additionalVariables.Add("ServiceOptions:OAuth:LegacyGrantTypeClients:password:2", "redemptionClient");
        //    additionalVariables.Add("ServiceOptions:UserOptions:UseProvidedPasswordForEmailUsers", "true");

        //    this.AdditionalVariables.Add(ContainerType.SecurityService, additionalVariables);

        //    return base.SetupSecurityServiceContainer();
        //}

        #endregion
    }


}
