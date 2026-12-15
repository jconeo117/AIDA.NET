using System.Net;
using System.Text.RegularExpressions;
using Aida.Platform.Recovery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Aida.Web.Tests;

public sealed class AccessRecoveryWebTests
{
    private const string AdminPassword = "AdminClave1!";

    [Fact]
    public async Task Recuperacion_en_la_web_no_devuelve_secretos_lleva_atributos_en_frase_y_cierra_sesiones_abiertas()
    {
        await using var harness = await ServerHarness.CreateAsync();
        using var admin = await CreateFirstAdminAsync(harness);
        var (phrase, kitHtml) = await ConfigureAndGeneratePhraseAsync(harness, admin);

        // El kit pinta kit_access y kit_warning
        var decodedKit = WebUtility.HtmlDecode(kitHtml);
        Assert.Contains("Si nadie puede entrar como administrador", decodedKit);
        Assert.Contains("AIDA no tiene llave maestra", decodedKit);

        // En el propio servidor, /entrar muestra el enlace de recuperación
        using var anon = harness.CreateClient(new CookieContainer());
        var loginHtml = WebUtility.HtmlDecode(await (await anon.GetAsync("/entrar")).Content.ReadAsStringAsync());
        Assert.Contains("/recuperar-acceso", loginHtml);
        Assert.Contains("Recuperar el acceso", loginHtml);

        // GET /recuperar-acceso lleva Cache-Control: no-store y campos de frase con autocomplete="off" y spellcheck="false"
        var getRec = await anon.GetAsync("/recuperar-acceso");
        Assert.Equal(HttpStatusCode.OK, getRec.StatusCode);
        Assert.Contains("no-store", getRec.Headers.CacheControl?.ToString() ?? string.Empty);
        var recHtml = await getRec.Content.ReadAsStringAsync();
        Assert.Contains("name=\"Reset.Phrase\" autocomplete=\"off\" spellcheck=\"false\"", recHtml);
        Assert.Contains("name=\"Create.Phrase\" autocomplete=\"off\" spellcheck=\"false\"", recHtml);

        // Tras un error, NI la frase NI las contraseñas vuelven en un value ni en el HTML
        var token = ServerHarness.ExtractAntiforgeryToken(recHtml);
        const string badPhrase = "ABCD-EFGH-JKMN-PQRS-TVWX-YZ01-2345-6789";
        const string typedPassword = "ClaveSecretaError99!";
        var errRes = await anon.PostAsync("/recuperar-acceso", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "recover-reset",
            ["Reset.Phrase"] = badPhrase,
            ["Reset.UserName"] = "admin",
            ["Reset.Password"] = typedPassword,
            ["Reset.Password2"] = typedPassword,
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.OK, errRes.StatusCode);
        var errHtml = await errRes.Content.ReadAsStringAsync();
        Assert.DoesNotContain(badPhrase, errHtml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(typedPassword, errHtml);

        // Recuperar cierra las sesiones abiertas de la cuenta recuperada (admin ya estaba abierta)
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/")).StatusCode);

        var token2 = ServerHarness.ExtractAntiforgeryToken(errHtml);
        var okRes = await anon.PostAsync("/recuperar-acceso", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "recover-reset",
            ["Reset.Phrase"] = phrase.ToLowerInvariant().Replace("-", " ", StringComparison.Ordinal),
            ["Reset.UserName"] = "admin",
            ["Reset.Password"] = "RecuperadaWeb1!",
            ["Reset.Password2"] = "RecuperadaWeb1!",
            ["__RequestVerificationToken"] = token2,
        }));
        Assert.Equal(HttpStatusCode.Redirect, okRes.StatusCode);
        Assert.Equal("/", LocationPath(okRes));

        // La sesión nueva funciona; la sesión anterior de admin quedó cerrada
        Assert.Equal(HttpStatusCode.OK, (await anon.GetAsync("/")).StatusCode);
        var oldSessionRes = await admin.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, oldSessionRes.StatusCode);
        Assert.Equal("/entrar", LocationPath(oldSessionRes));
    }

    [Fact]
    public async Task Desde_otra_direccion_ni_enlace_ni_formulario_ni_efecto_al_mandar_POST_a_mano()
    {
        var remoteMode = new RemoteIpSwitch { UseRemote = false };
        await using var harness = await ServerHarness.CreateAsync(builder =>
        {
            builder.Services.AddSingleton(remoteMode);
            builder.Services.AddTransient<IStartupFilter, RemoteIpStartupFilter>();
        });

        using var admin = await CreateFirstAdminAsync(harness);
        var (phrase, _) = await ConfigureAndGeneratePhraseAsync(harness, admin);

        // Cambiamos a dirección remota (192.168.1.50)
        remoteMode.UseRemote = true;
        using var remote = harness.CreateClient(new CookieContainer());

        // 1. El enlace de /entrar NO se ve desde otra dirección
        var loginRes = await remote.GetAsync("/entrar");
        Assert.Equal(HttpStatusCode.OK, loginRes.StatusCode);
        var loginHtml = await loginRes.Content.ReadAsStringAsync();
        Assert.DoesNotContain("/recuperar-acceso", loginHtml);

        // 2. GET /recuperar-acceso muestra el aviso y ningún formulario
        var recGet = await remote.GetAsync("/recuperar-acceso");
        Assert.Equal(HttpStatusCode.OK, recGet.StatusCode);
        var recHtml = WebUtility.HtmlDecode(await recGet.Content.ReadAsStringAsync());
        Assert.Contains("El acceso solo se recupera desde el propio servidor", recHtml);
        Assert.DoesNotContain("<form", recHtml, StringComparison.OrdinalIgnoreCase);

        // 3. Mandar el POST a mano desde otra dirección (con token antiforgery válido obtenido de /entrar) no hace nada
        var token = ServerHarness.ExtractAntiforgeryToken(loginHtml);
        var auditBefore = harness.Audit.Lines().Count;
        var postReset = await remote.PostAsync("/recuperar-acceso", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "recover-reset",
            ["Reset.Phrase"] = phrase,
            ["Reset.UserName"] = "admin",
            ["Reset.Password"] = "HackeadaRemota1!",
            ["Reset.Password2"] = "HackeadaRemota1!",
            ["__RequestVerificationToken"] = token,
        }));
        Assert.NotEqual(HttpStatusCode.Redirect, postReset.StatusCode);

        // La contraseña de admin NO cambió y no se escribió nada en auditoría ni avisos
        Assert.Equal(auditBefore, harness.Audit.Lines().Count);
        Assert.Equal("admin", harness.Users.Verify("admin", AdminPassword).UserName);
        var adminAccount = harness.Users.List().Single(u => u.UserName == "admin");
        var notices = harness.App.Services.GetRequiredService<AccessRecoveryNotices>();
        Assert.Empty(notices.Pending(adminAccount));
    }

    [Fact]
    public async Task Aviso_lo_ve_quien_gestiona_no_recepcion_recuperada_no_lo_quita_ni_con_POST_salvo_unica_y_visto_dos_veces_deja_una_linea()
    {
        await using var harness = await ServerHarness.CreateAsync();
        using var admin1 = await CreateFirstAdminAsync(harness);
        await CreateUserAsync(admin1, "recep1", "Carlos Recepción", "recepcion", "TempRecep1!");
        var (phrase, _) = await ConfigureAndGeneratePhraseAsync(harness, admin1);

        // Recepción entra y cambia su contraseña temporal
        using var recep = harness.CreateClient(new CookieContainer());
        await LoginAsync(recep, "recep1", "TempRecep1!");
        await ServerHarness.ChangeOwnPasswordAsync(recep, "TempRecep1!", "PropiaRecep1!");

        // Recuperación creando admin2
        using var admin2 = harness.CreateClient(new CookieContainer());
        var recHtml = await (await admin2.GetAsync("/recuperar-acceso")).Content.ReadAsStringAsync();
        var recToken = ServerHarness.ExtractAntiforgeryToken(recHtml);
        var createRes = await admin2.PostAsync("/recuperar-acceso", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "recover-create",
            ["Create.Phrase"] = phrase,
            ["Create.UserName"] = "admin2",
            ["Create.DisplayName"] = "Luis Recuperado",
            ["Create.Password"] = "AdminDosClave1!",
            ["Create.Password2"] = "AdminDosClave1!",
            ["__RequestVerificationToken"] = recToken,
        }));
        Assert.Equal(HttpStatusCode.Redirect, createRes.StatusCode);

        var admin1Acc = harness.Users.List().Single(u => u.UserName == "admin");
        var notices = harness.App.Services.GetRequiredService<AccessRecoveryNotices>();
        var notice = Assert.Single(notices.Pending(admin1Acc));

        // 1. Lo ve administración (admin1 con botón, admin2 sin botón), NO recepción
        var admin1Home = WebUtility.HtmlDecode(await (await admin1.GetAsync("/")).Content.ReadAsStringAsync());
        Assert.Contains("Luis Recuperado", admin1Home);
        Assert.Contains($"/recuperaciones/{notice.Id}/visto", admin1Home);
        Assert.Contains("Marcar como visto", admin1Home);

        var admin2Home = WebUtility.HtmlDecode(await (await admin2.GetAsync("/")).Content.ReadAsStringAsync());
        Assert.Contains("Luis Recuperado", admin2Home);
        Assert.DoesNotContain($"/recuperaciones/{notice.Id}/visto", admin2Home);

        var recepHome = WebUtility.HtmlDecode(await (await recep.GetAsync("/")).Content.ReadAsStringAsync());
        Assert.DoesNotContain("Luis Recuperado", recepHome);
        Assert.DoesNotContain("frase de recuperación", recepHome);

        // 2. La cuenta recuperada (admin2) NO lo quita tampoco con un POST a mano -> 403
        var admin2Token = ServerHarness.ExtractAntiforgeryToken(admin2Home);
        var forbiddenDismiss = await admin2.PostAsync($"/recuperaciones/{notice.Id}/visto", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = admin2Token,
        }));
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenDismiss.StatusCode);
        Assert.Single(notices.Pending(admin1Acc));

        // 3. admin1 lo da por visto dos veces -> desaparece y deja una sola línea access_recovery_seen
        var admin1Token = ServerHarness.ExtractAntiforgeryToken(admin1Home);
        var firstDismiss = await admin1.PostAsync($"/recuperaciones/{notice.Id}/visto", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = admin1Token,
        }));
        Assert.Equal(HttpStatusCode.Redirect, firstDismiss.StatusCode);

        var secondDismiss = await admin1.PostAsync($"/recuperaciones/{notice.Id}/visto", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = admin1Token,
        }));
        Assert.Equal(HttpStatusCode.Redirect, secondDismiss.StatusCode);
        Assert.Empty(notices.Pending(admin1Acc));
        Assert.Single(harness.Audit.Lines(), l => l.Contains("\"kind\": \"access_recovery_seen\""));

        // 4. Si la cuenta recuperada es la única activa que gestiona usuarios, SÍ ve el botón y lo quita
        var admin2Acc = harness.Users.List().Single(u => u.UserName == "admin2");
        harness.Users.Disable(admin2Acc.Id, "127.0.0.1", admin1Acc.Id);

        using var soloRecovery = harness.CreateClient(new CookieContainer());
        var recHtml2 = await (await soloRecovery.GetAsync("/recuperar-acceso")).Content.ReadAsStringAsync();
        var recToken2 = ServerHarness.ExtractAntiforgeryToken(recHtml2);
        var resetSolo = await soloRecovery.PostAsync("/recuperar-acceso", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "recover-reset",
            ["Reset.Phrase"] = phrase,
            ["Reset.UserName"] = "admin2",
            ["Reset.Password"] = "AdminDosNueva1!",
            ["Reset.Password2"] = "AdminDosNueva1!",
            ["__RequestVerificationToken"] = recToken2,
        }));
        Assert.Equal(HttpStatusCode.Redirect, resetSolo.StatusCode);

        var soloNotice = Assert.Single(notices.Pending(admin2Acc));
        var soloHome = WebUtility.HtmlDecode(await (await soloRecovery.GetAsync("/")).Content.ReadAsStringAsync());
        Assert.Contains($"/recuperaciones/{soloNotice.Id}/visto", soloHome);
        var soloToken = ServerHarness.ExtractAntiforgeryToken(soloHome);
        var soloDismiss = await soloRecovery.PostAsync($"/recuperaciones/{soloNotice.Id}/visto", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = soloToken,
        }));
        Assert.Equal(HttpStatusCode.Redirect, soloDismiss.StatusCode);
        Assert.Empty(notices.Pending(admin2Acc));
    }

    private static async Task<(string Phrase, string KitHtml)> ConfigureAndGeneratePhraseAsync(ServerHarness harness, HttpClient admin)
    {
        var backupDir = Path.Combine(harness.TempDir, "copias-rec");
        Directory.CreateDirectory(backupDir);

        var token1 = ServerHarness.ExtractAntiforgeryToken(await (await admin.GetAsync("/ajustes")).Content.ReadAsStringAsync());
        var placeRes = await admin.PostAsync("/ajustes/copias/lugar", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["folder"] = backupDir, ["time"] = "20:00", ["keep"] = "14", ["__RequestVerificationToken"] = token1,
        }));
        Assert.Equal(HttpStatusCode.Redirect, placeRes.StatusCode);

        var token2 = ServerHarness.ExtractAntiforgeryToken(await (await admin.GetAsync("/ajustes")).Content.ReadAsStringAsync());
        var kitRes = await admin.PostAsync("/ajustes/copias/frase", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["password"] = AdminPassword, ["__RequestVerificationToken"] = token2,
        }));
        Assert.Equal(HttpStatusCode.OK, kitRes.StatusCode);
        var kitHtml = await kitRes.Content.ReadAsStringAsync();

        var phraseBlock = Regex.Match(kitHtml, @"<p class=""phrase""[^>]*>(.*?)</p>", RegexOptions.Singleline);
        Assert.True(phraseBlock.Success, "No se encontró el bloque de la frase en el kit.");
        var groups = Regex.Matches(phraseBlock.Groups[1].Value, @"<span[^>]*>([0-9A-Z]{4})</span>")
            .Select(m => m.Groups[1].Value)
            .ToArray();
        Assert.Equal(8, groups.Length);
        return (string.Join('-', groups), kitHtml);
    }

    private static string LocationPath(HttpResponseMessage response) =>
        response.Headers.Location?.IsAbsoluteUri == true
            ? response.Headers.Location.AbsolutePath
            : response.Headers.Location?.OriginalString ?? string.Empty;

    private static async Task<HttpClient> CreateFirstAdminAsync(ServerHarness harness)
    {
        var client = harness.CreateClient(new CookieContainer());
        var getRes = await client.GetAsync("/primer-usuario");
        var token = ServerHarness.ExtractAntiforgeryToken(await getRes.Content.ReadAsStringAsync());
        var postRes = await client.PostAsync("/primer-usuario", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "first",
            ["Form.UserName"] = "admin",
            ["Form.DisplayName"] = "Ana Directora",
            ["Form.Password"] = AdminPassword,
            ["Form.Password2"] = AdminPassword,
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.Redirect, postRes.StatusCode);
        return client;
    }

    private static async Task CreateUserAsync(HttpClient adminClient, string userName, string displayName, string roleId, string password)
    {
        var getRes = await adminClient.GetAsync("/usuarios");
        var token = ServerHarness.ExtractAntiforgeryToken(await getRes.Content.ReadAsStringAsync());
        var postRes = await adminClient.PostAsync("/usuarios", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "create",
            ["NewUser.UserName"] = userName,
            ["NewUser.DisplayName"] = displayName,
            ["NewUser.RoleId"] = roleId,
            ["NewUser.Password"] = password,
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.OK, postRes.StatusCode);
    }

    private static async Task LoginAsync(HttpClient client, string userName, string password)
    {
        var getRes = await client.GetAsync("/entrar");
        var token = ServerHarness.ExtractAntiforgeryToken(await getRes.Content.ReadAsStringAsync());
        var postRes = await client.PostAsync("/entrar", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "login",
            ["Form.UserName"] = userName,
            ["Form.Password"] = password,
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.Redirect, postRes.StatusCode);
    }

    private sealed class RemoteIpSwitch
    {
        public bool UseRemote { get; set; }
    }

    private sealed class RemoteIpStartupFilter(RemoteIpSwitch toggle) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((ctx, nextMiddleware) =>
            {
                if (toggle.UseRemote)
                {
                    ctx.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.50");
                }

                return nextMiddleware();
            });
            next(app);
        };
    }
}
