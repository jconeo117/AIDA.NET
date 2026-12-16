using System.Net;
using Aida.Platform.Paths;
using Aida.Platform.Snapshots;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Aida.Web.Tests;

public sealed class OwnPasswordWebTests
{
    [Fact]
    public async Task Contrasena_temporal_encierra_paginas_bloquea_posts_de_copias_permite_salir_y_encierra_sesion_abierta_al_restablecer()
    {
        await using var harness = await ServerHarness.CreateAsync();
        var admin = await CreateFirstAdminAsync(harness);

        // Creamos una segunda administradora (queda con contraseña temporal) para probar todos los POST de copias con su rol
        await CreateUserAsync(admin, "admin2", "Segunda Admin", "administracion", "Temporal123!");
        using var tempAdmin = harness.CreateClient(new CookieContainer());
        await LoginAsync(tempAdmin, "admin2", "Temporal123!");

        // 1. Todas las páginas llevan a /mi-contrasena
        foreach (var route in new[] { "/", "/agenda", "/usuarios", "/ajustes", "/historia/1" })
        {
            var res = await tempAdmin.GetAsync(route);
            Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
            Assert.Equal("/mi-contrasena", LocationPath(res));
        }

        // 2. Los POST de /ajustes/copias/* y /ajustes/copia NO hacen nada (ni cambian estado ni escriben auditoría)
        var myPassGet = await tempAdmin.GetAsync("/mi-contrasena");
        Assert.Equal(HttpStatusCode.OK, myPassGet.StatusCode);
        var myPassHtml = WebUtility.HtmlDecode(await myPassGet.Content.ReadAsStringAsync());
        Assert.Contains("Esta contraseña se la puso otra persona", myPassHtml);
        var token = ServerHarness.ExtractAntiforgeryToken(myPassHtml);

        var backupDir = Path.Combine(harness.TempDir, "copias-temp");
        Directory.CreateDirectory(backupDir);
        var store = harness.App.Services.GetRequiredService<AutoSnapshotStore>();
        var auditBefore = harness.Audit.Lines().Count;

        var postLugar = await tempAdmin.PostAsync("/ajustes/copias/lugar", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["folder"] = backupDir, ["time"] = "20:00", ["keep"] = "14", ["__RequestVerificationToken"] = token,
        }));
        Assert.True(postLugar.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Redirect);

        var postFrase = await tempAdmin.PostAsync("/ajustes/copias/frase", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["password"] = "Temporal123!", ["__RequestVerificationToken"] = token,
        }));
        Assert.True(postFrase.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Redirect);

        var postAhora = await tempAdmin.PostAsync("/ajustes/copias/ahora", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
        }));
        Assert.True(postAhora.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Redirect);

        var postCopia = await tempAdmin.PostAsync("/ajustes/copia", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["passphrase"] = "frase_manual_valida_12", ["passphrase2"] = "frase_manual_valida_12", ["__RequestVerificationToken"] = token,
        }));
        Assert.True(postCopia.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Redirect);

        Assert.Null(store.Settings());
        Assert.Empty(store.Runs());
        Assert.Equal(auditBefore, harness.Audit.Lines().Count);

        // 3. Salir funciona desde el encierro
        var logout = await tempAdmin.PostAsync("/salir", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        Assert.Equal("/entrar", LocationPath(logout));

        // 4. Vuelve a entrar, cambia la contraseña (comprobando que un error no repite contraseñas en value) y entra en /
        await LoginAsync(tempAdmin, "admin2", "Temporal123!");
        var errToken = ServerHarness.ExtractAntiforgeryToken(await (await tempAdmin.GetAsync("/mi-contrasena")).Content.ReadAsStringAsync());
        const string secretTyped = "ClaveSecretaNoRepetir99!";
        var badChange = await tempAdmin.PostAsync("/mi-contrasena", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "password",
            ["Form.Current"] = "MalaActual1!",
            ["Form.Password"] = secretTyped,
            ["Form.Password2"] = secretTyped,
            ["__RequestVerificationToken"] = errToken,
        }));
        Assert.Equal(HttpStatusCode.OK, badChange.StatusCode);
        var badHtml = await badChange.Content.ReadAsStringAsync();
        Assert.DoesNotContain(secretTyped, badHtml);
        Assert.DoesNotContain("MalaActual1!", badHtml);

        // Abrimos una segunda sesión de admin2 antes de cambiar la contraseña para comprobar CloseAllOf
        using var otherSession = harness.CreateClient(new CookieContainer());
        await LoginAsync(otherSession, "admin2", "Temporal123!");

        await ServerHarness.ChangeOwnPasswordAsync(tempAdmin, "Temporal123!", "PropiaAdmin2!");
        Assert.Equal(HttpStatusCode.OK, (await tempAdmin.GetAsync("/")).StatusCode);
        // La otra sesión se cerró al cambiar la contraseña
        var otherRes = await otherSession.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, otherRes.StatusCode);
        Assert.Equal("/entrar", LocationPath(otherRes));

        // 5. La sesión que ya estaba abierta queda igual de encerrada cuando administración restablece la contraseña
        var admin2Account = harness.Users.List().Single(u => u.UserName == "admin2");
        var usersGet = await admin.GetAsync("/usuarios");
        var usersToken = ServerHarness.ExtractAntiforgeryToken(await usersGet.Content.ReadAsStringAsync());
        var resetRes = await admin.PostAsync("/usuarios", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "manage",
            ["Target.UserId"] = admin2Account.Id.ToString(),
            ["Target.Action"] = "reset",
            ["Target.Password"] = "Restablecida1!",
            ["__RequestVerificationToken"] = usersToken,
        }));
        Assert.Equal(HttpStatusCode.OK, resetRes.StatusCode);

        // Sin cerrar sesión, la misma sesión ya abierta de admin2 queda encerrada en /mi-contrasena
        var afterReset = await tempAdmin.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, afterReset.StatusCode);
        Assert.Equal("/mi-contrasena", LocationPath(afterReset));
    }

    [Fact]
    public async Task Copia_manual_con_carpeta_de_paso_imposible_de_crear_redirige_con_not_prepared()
    {
        await using var harness = await ServerHarness.CreateAsync();
        var admin = await CreateFirstAdminAsync(harness);
        var paths = harness.App.Services.GetRequiredService<ServerPaths>();

        // Reemplazamos la carpeta de paso por un archivo con su nombre (falla igual en Linux y Windows)
        if (Directory.Exists(paths.TemporaryDirectory))
        {
            Directory.Delete(paths.TemporaryDirectory, true);
        }

        File.WriteAllText(paths.TemporaryDirectory, "bloqueo");

        var getAjustes = await admin.GetAsync("/ajustes");
        var token = ServerHarness.ExtractAntiforgeryToken(await getAjustes.Content.ReadAsStringAsync());

        var postRes = await admin.PostAsync("/ajustes/copia", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["passphrase"] = "frase_manual_valida_12",
            ["passphrase2"] = "frase_manual_valida_12",
            ["__RequestVerificationToken"] = token,
        }));

        Assert.Equal(HttpStatusCode.Redirect, postRes.StatusCode);
        Assert.Equal("/ajustes?error=not_prepared", postRes.Headers.Location?.OriginalString);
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
            ["Form.Password"] = "AdminClave1!",
            ["Form.Password2"] = "AdminClave1!",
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
}
