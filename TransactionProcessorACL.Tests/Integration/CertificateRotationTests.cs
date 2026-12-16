using System;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using TransactionProcessing.CertificateDefaults;
using Xunit;

namespace TransactionProcessorACL.Tests.Integration;

public class CertificateRotationTests
{
    [Fact]
    public async Task ReplacingPfxRetainsValidCertificateUntilRenewalCanBeLoaded()
    {
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            using RSA authorityKey = RSA.Create(2048);
            CertificateRequest authorityRequest = new("CN=Rotation Test CA", authorityKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            authorityRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            authorityRequest.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign, true));
            using X509Certificate2 authority = authorityRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(2));
            using X509Certificate2 original = CreateServerCertificate(authority, DateTimeOffset.UtcNow.AddMinutes(30));
            using X509Certificate2 renewed = CreateServerCertificate(authority, DateTimeOffset.UtcNow.AddDays(1));
            string path = Path.Combine(directory, "server.pfx");
            WritePfx(path, original, authority);

            WebApplicationBuilder builder = WebApplication.CreateBuilder();
            builder.Configuration.AddInMemoryCollection(new System.Collections.Generic.Dictionary<string, string>
            {
                ["ServiceOptions:KestrelOptions:Path"] = path,
                ["ServiceOptions:KestrelOptions:Password"] = "test-password",
                ["ServiceOptions:KestrelOptions:ReloadEnabled"] = "true"
            });
            builder.WebHost.UseUrls("https://127.0.0.1:0");
            builder.WebHost.ConfigureTransactionProcessingHttps();
            await using WebApplication app = builder.Build();
            app.MapGet("/", () => "OK");
            await app.StartAsync();
            string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>().Addresses is { } addresses
                ? System.Linq.Enumerable.Single(addresses)
                : throw new InvalidOperationException("No server address.");
            int port = new Uri(address).Port;

            using TcpClient existingClient = new();
            await existingClient.ConnectAsync("127.0.0.1", port);
            using SslStream existing = new(existingClient.GetStream(), false, (_, _, _, _) => true);
            await existing.AuthenticateAsClientAsync("localhost");
            existing.RemoteCertificate.GetCertHashString().ShouldBe(original.Thumbprint);

            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            await Task.Delay(TimeSpan.FromSeconds(7));
            (await GetThumbprint(port)).ShouldBe(original.Thumbprint);
            File.Delete(path);
            await Task.Delay(TimeSpan.FromSeconds(6));
            (await GetThumbprint(port)).ShouldBe(original.Thumbprint);

            WritePfx(path, renewed, authority);
            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(30);
            string thumbprint;
            do
            {
                await Task.Delay(TimeSpan.FromSeconds(1));
                thumbprint = await GetThumbprint(port);
            } while (thumbprint != renewed.Thumbprint && DateTimeOffset.UtcNow < deadline);
            thumbprint.ShouldBe(renewed.Thumbprint);

            // The connection established before rotation continues to carry HTTP traffic.
            await existing.WriteAsync(System.Text.Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: localhost\r\nConnection: close\r\n\r\n"));
            using StreamReader reader = new(existing);
            (await reader.ReadToEndAsync()).ShouldContain("200 OK");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    private static X509Certificate2 CreateServerCertificate(X509Certificate2 authority, DateTimeOffset expiry)
    {
        using RSA key = RSA.Create(2048);
        CertificateRequest request = new("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        SubjectAlternativeNameBuilder names = new();
        names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        using X509Certificate2 certificate = request.Create(authority, DateTimeOffset.UtcNow.AddMinutes(-1), expiry, RandomNumberGenerator.GetBytes(16));
        return certificate.CopyWithPrivateKey(key);
    }

    private static void WritePfx(string path, X509Certificate2 certificate, X509Certificate2 authority)
    {
        using X509Certificate2 publicAuthority = X509CertificateLoader.LoadCertificate(authority.Export(X509ContentType.Cert));
        X509Certificate2Collection certificates = new() { certificate, publicAuthority };
        File.WriteAllBytes(path, certificates.Export(X509ContentType.Pkcs12, "test-password"));
    }

    private static async Task<string> GetThumbprint(int port)
    {
        using TcpClient client = new();
        await client.ConnectAsync("127.0.0.1", port);
        using SslStream stream = new(client.GetStream(), false, (_, _, _, _) => true);
        await stream.AuthenticateAsClientAsync("localhost");
        return stream.RemoteCertificate.GetCertHashString();
    }
}
