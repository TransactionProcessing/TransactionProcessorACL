using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace TransactionProcessorACL.BusinessLogic.BackendAPI;

/// <summary>
/// Captures the diagnostic details returned when Estate Reporting rejects a request.
/// Authorization headers and request bodies are deliberately never logged.
/// </summary>
public sealed class EstateReportingAuthorizationDiagnosticsHandler : DelegatingHandler
{
    private const Int32 MaximumLoggedResponseBodyLength = 2048;
    private readonly ILogger<EstateReportingAuthorizationDiagnosticsHandler> Logger;
    private readonly Boolean IsIntegrationTestEnvironment;

    public EstateReportingAuthorizationDiagnosticsHandler(
        ILogger<EstateReportingAuthorizationDiagnosticsHandler> logger,
        IHostEnvironment hostEnvironment)
    {
        this.Logger = logger;
        this.IsIntegrationTestEnvironment = hostEnvironment.IsEnvironment("IntegrationTest");
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        HttpResponseMessage response = await base.SendAsync(request, cancellationToken);
        String? path = request.RequestUri?.AbsolutePath;
        Boolean isEstateReportingRequest = path is
            "/api/transactions/merchantdailyperformancesummary" or
            "/api/transactions/transactionmixsummary" or
            "/api/transactions/recentactivityreceiptreport";

        Boolean isUnauthorized = response.StatusCode == HttpStatusCode.Unauthorized;
        Boolean isServerError = (Int32)response.StatusCode >= 500;

        if ((isUnauthorized || isServerError) && isEstateReportingRequest)
        {
            String challenge = String.Join(", ", response.Headers.WwwAuthenticate.Select(value => value.ToString()));
            String responseBody = String.Empty;
            if (response.Content is not null && (isUnauthorized || this.IsIntegrationTestEnvironment))
            {
                responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            }

            if (responseBody.Length > MaximumLoggedResponseBodyLength)
            {
                responseBody = responseBody[..MaximumLoggedResponseBodyLength] + " [truncated]";
            }

            responseBody = responseBody.Replace('\r', ' ').Replace('\n', ' ');

            this.Logger.LogWarning(
                "Estate Reporting returned HTTP {StatusCode} for {Method} {Path}. WWW-Authenticate: {Challenge}. Response body: {ResponseBody}",
                (Int32)response.StatusCode,
                request.Method,
                request.RequestUri?.PathAndQuery,
                String.IsNullOrWhiteSpace(challenge) ? "<none>" : challenge,
                String.IsNullOrWhiteSpace(responseBody)
                    ? (isServerError && !this.IsIntegrationTestEnvironment ? "<omitted outside IntegrationTest>" : "<empty>")
                    : responseBody);
        }

        return response;
    }
}
