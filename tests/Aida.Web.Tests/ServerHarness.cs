using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Aida.Platform.Audit;
using Aida.Platform.Identity;
using Aida.Platform.Keys;
using Aida.Platform.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Aida.Web.Tests;

internal sealed class ServerHarness : IAsyncDisposable
{
    public WebApplication App { get; }
    public string TempDir { get; }
    public string HttpsBaseUrl { get; }
    public string HttpBaseUrl { get; }
    public ManualTime Time { get; }
    public string DataDir { get; }
    private readonly bool _deleteOnDispose;
    public AuditLog Audit => App.Services.GetRequiredService<AuditLog>();
    public UserStore Users => App.Services.GetRequiredService<UserStore>();

    private ServerHarness(WebApplication app, string tempDir, string dataDir, string httpsBaseUrl, string httpBaseUrl, ManualTime time, bool deleteOnDispose)
    {
        App = app;
        TempDir = tempDir;
        DataDir = dataDir;
        HttpsBaseUrl = httpsBaseUrl;
        HttpBaseUrl = httpBaseUrl;
        Time = time;
        _deleteOnDispose = deleteOnDispose;
    }

    public static async Task<ServerHarness> CreateAsync(
        Action<WebApplicationBuilder>? configure = null,
        bool withDevelopmentKeyProtector = true,
        string? existingTempDir = null,
        bool deleteOnDispose = true)
    {
        var tempDir = existingTempDir ?? Path.Combine(Path.GetTempPath(), "aida-web-test-" + Guid.NewGuid().ToString("n"));
        var dataDir = Path.Combine(tempDir, "data");
        Directory.CreateDirectory(dataDir);

        var repoRoot = FindRepoRoot();
        var packsDir = Path.Combine(repoRoot, "packs");

        var cert = CreateCertificate();
        var time = new ManualTime();

        var app = AidaWebApp.Build(
            [
                "--urls=http://127.0.0.1:0",
                $"--Aida:PacksDirectory={packsDir}",
                $"--Aida:DataDirectory={dataDir}",
                "--environment=Production",
            ],
            builder =>
            {
                builder.WebHost.ConfigureKestrel(k => k.ConfigureHttpsDefaults(h => h.ServerCertificate = cert));
                builder.Services.AddSingleton<TimeProvider>(time);
                builder.Services.AddSingleton(new PasswordHasher(10));
                if (withDevelopmentKeyProtector)
                {
                    builder.Services.AddSingleton<IKeyProtector>(new DevelopmentKeyProtector());
                }

                configure?.Invoke(builder);
            });

        await app.StartAsync();

        var server = app.Services.GetRequiredService<IServer>();
        var addresses = server.Features.Get<IServerAddressesFeature>()!.Addresses;
        var boundHttp = addresses.First();
        var boundHttps = boundHttp.Replace("http://", "https://");

        return new ServerHarness(app, tempDir, dataDir, boundHttps, boundHttp, time, deleteOnDispose);
    }

    public HttpClient CreateClient(CookieContainer? cookies = null)
    {
        var container = cookies ?? new CookieContainer();
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            CookieContainer = container,
            UseProxy = false,
            ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator,
        };
        return new HttpClient(handler) { BaseAddress = new Uri(HttpsBaseUrl) };
    }

    public static string ExtractAntiforgeryToken(string html)
    {
        var match = Regex.Match(html, @"name=""__RequestVerificationToken""[^>]*value=""([^""]+)""");
        if (!match.Success)
        {
            match = Regex.Match(html, @"value=""([^""]+)""[^>]*name=""__RequestVerificationToken""");
        }

        if (!match.Success)
        {
            throw new InvalidOperationException($"No se encontró __RequestVerificationToken en el HTML:\n{html}");
        }

        return match.Groups[1].Value;
    }

    /// <summary>Cambia la contraseña de la sesión abierta por el formulario de /mi-contrasena, como una persona.</summary>
    public static async Task ChangeOwnPasswordAsync(HttpClient client, string current, string next)
    {
        var getRes = await client.GetAsync("/mi-contrasena");
        if (getRes.StatusCode != HttpStatusCode.OK)
        {
            throw new InvalidOperationException($"GET /mi-contrasena respondió {(int)getRes.StatusCode}");
        }

        var token = ExtractAntiforgeryToken(await getRes.Content.ReadAsStringAsync());
        var postRes = await client.PostAsync("/mi-contrasena", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "password",
            ["Form.Current"] = current,
            ["Form.Password"] = next,
            ["Form.Password2"] = next,
            ["__RequestVerificationToken"] = token,
        }));
        var location = postRes.Headers.Location?.IsAbsoluteUri == true
            ? postRes.Headers.Location.AbsolutePath
            : postRes.Headers.Location?.OriginalString;
        if (postRes.StatusCode != HttpStatusCode.Redirect || location != "/")
        {
            throw new InvalidOperationException($"POST /mi-contrasena respondió {(int)postRes.StatusCode} ({postRes.Headers.Location})");
        }
    }

    public async ValueTask DisposeAsync()
    {
        await App.StopAsync();
        await App.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (_deleteOnDispose && Directory.Exists(TempDir))
            {
                Directory.Delete(TempDir, true);
            }
        }
        catch
        {
        }
    }

    private static X509Certificate2 CreateCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=127.0.0.1", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var pfx = cert.Export(X509ContentType.Pfx);
        return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.Exportable);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Aida.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("No se encontró la raíz del repositorio.");
    }
}
