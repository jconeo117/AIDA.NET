using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Aida.Platform.Paths;
using Aida.Platform.Snapshots;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Aida.Web.Tests;

public sealed class AutoSnapshotWebTests
{
    private const string AdminPassword = "contrasena123";

    [Fact]
    public async Task Panel_sale_con_permiso_snapshot_create_y_sin_permiso_los_endpoints_dan_403()
    {
        await using var harness = await ServerHarness.CreateAsync();
        var admin = await CreateAdminAsync(harness);

        // Administración ve el panel de copias automáticas en /ajustes
        var adminRes = await admin.GetAsync("/ajustes");
        Assert.Equal(HttpStatusCode.OK, adminRes.StatusCode);
        var adminHtml = WebUtility.HtmlDecode(await adminRes.Content.ReadAsStringAsync());
        Assert.Contains("Copias automáticas", adminHtml);
        Assert.Contains("Generar frase de recuperación", adminHtml);
        Assert.Contains("/ajustes/copias/constancia.csv", adminHtml);

        // Recepción no tiene snapshot.create -> 403 en todos los endpoints de copias automáticas
        await CreateUserAsync(admin, "recep1", "Recepcionista", "recepcion", "contrasena123");
        using var recep = harness.CreateClient(new CookieContainer());
        await LoginAsync(recep, "recep1", "contrasena123");
        await ServerHarness.ChangeOwnPasswordAsync(recep, "contrasena123", "propia-recep1");

        var recepAjustes = await recep.GetAsync("/ajustes");
        Assert.True(recepAjustes.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Redirect);

        var recepCsv = await recep.GetAsync("/ajustes/copias/constancia.csv");
        Assert.True(recepCsv.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Redirect);

        var token = ServerHarness.ExtractAntiforgeryToken(await (await recep.GetAsync("/agenda")).Content.ReadAsStringAsync());

        var resLugar = await recep.PostAsync("/ajustes/copias/lugar", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["folder"] = harness.TempDir, ["time"] = "20:00", ["keep"] = "14", ["__RequestVerificationToken"] = token,
        }));
        Assert.True(resLugar.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Redirect);

        var resFrase = await recep.PostAsync("/ajustes/copias/frase", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["password"] = "contrasena123", ["__RequestVerificationToken"] = token,
        }));
        Assert.True(resFrase.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Redirect);

        var resAhora = await recep.PostAsync("/ajustes/copias/ahora", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
        }));
        Assert.True(resAhora.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Redirect);
        Assert.DoesNotContain("auto_snapshot_", string.Join("\n", harness.Audit.Lines()));
    }

    [Fact]
    public async Task Post_frase_con_contrasena_mala_no_genera_y_con_la_buena_devuelve_kit_sin_value_ni_url()
    {
        await using var harness = await ServerHarness.CreateAsync();
        var admin = await CreateAdminAsync(harness);
        var backupDir = Path.Combine(harness.TempDir, "copias-auto");
        Directory.CreateDirectory(backupDir);

        // Guardamos el lugar primero
        var token = await GetAjustesTokenAsync(admin);
        var lugarRes = await admin.PostAsync("/ajustes/copias/lugar", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["folder"] = backupDir, ["time"] = "21:00", ["keep"] = "14", ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.Redirect, lugarRes.StatusCode);
        Assert.Equal("/ajustes?auto=saved", Location(lugarRes));

        // Contraseña mala: redirige con ?auto=bad_password y no genera frase
        token = await GetAjustesTokenAsync(admin);
        var badRes = await admin.PostAsync("/ajustes/copias/frase", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["password"] = "contrasena_incorrecta", ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.Redirect, badRes.StatusCode);
        Assert.Equal("/ajustes?auto=bad_password", Location(badRes));

        var store = harness.App.Services.GetRequiredService<AutoSnapshotStore>();
        Assert.False(store.Settings()?.HasPhrase ?? false);
        Assert.DoesNotContain("auto_snapshot_phrase_set", string.Join("\n", harness.Audit.Lines()));

        // Contraseña buena: devuelve el kit con la frase, sin caché, y ningún value= ni URL la contiene
        token = await GetAjustesTokenAsync(admin);
        var goodRes = await admin.PostAsync("/ajustes/copias/frase", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["password"] = AdminPassword, ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.OK, goodRes.StatusCode);
        Assert.Contains("no-store", goodRes.Headers.CacheControl?.ToString() ?? string.Empty);

        var kitHtml = await goodRes.Content.ReadAsStringAsync();
        Assert.Contains("Kit de recuperación de AIDA", WebUtility.HtmlDecode(kitHtml));

        // Extraemos los 8 grupos de la frase pintada en <p class="phrase"><span>...</span>...</p>
        var phraseBlock = Regex.Match(kitHtml, @"<p class=""phrase""[^>]*>(.*?)</p>", RegexOptions.Singleline);
        Assert.True(phraseBlock.Success, "El kit no contiene el bloque de la frase.");
        var groups = Regex.Matches(phraseBlock.Groups[1].Value, @"<span[^>]*>([0-9A-Z]{4})</span>")
            .Select(m => m.Groups[1].Value)
            .ToArray();
        Assert.Equal(8, groups.Length);

        var fullPhrase = string.Join('-', groups);
        Assert.True(RecoveryPhrase.TryNormalize(fullPhrase, out var normalized));

        // Ningún value="..." ni href/action/src contiene la frase ni su forma normalizada
        foreach (Match attr in Regex.Matches(kitHtml, @"(?:value|href|action|src)\s*=\s*""([^""]*)""", RegexOptions.IgnoreCase))
        {
            var val = attr.Groups[1].Value;
            Assert.DoesNotContain(fullPhrase, val, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(normalized, val, StringComparison.OrdinalIgnoreCase);
            foreach (var group in groups)
            {
                Assert.DoesNotContain(group, val, StringComparison.OrdinalIgnoreCase);
            }
        }

        Assert.True(store.Settings()?.HasPhrase ?? false);
    }

    [Fact]
    public async Task Banner_sale_para_administracion_y_no_para_recepcion()
    {
        await using var harness = await ServerHarness.CreateAsync();
        var admin = await CreateAdminAsync(harness);
        await CreateUserAsync(admin, "recep1", "Recepcionista", "recepcion", "contrasena123");

        // Sin frase: administración ve el banner en /agenda (tiene enlace a /ajustes y texto del pack)
        var adminAgenda = WebUtility.HtmlDecode(await (await admin.GetAsync("/agenda")).Content.ReadAsStringAsync());
        Assert.Contains("Las copias automáticas no están activas", adminAgenda);
        Assert.Contains("Ir a las copias", adminAgenda);

        // Recepción NO ve el banner en /agenda
        using var recep = harness.CreateClient(new CookieContainer());
        await LoginAsync(recep, "recep1", "contrasena123");
        await ServerHarness.ChangeOwnPasswordAsync(recep, "contrasena123", "propia-recep1");
        var recepAgenda = WebUtility.HtmlDecode(await (await recep.GetAsync("/agenda")).Content.ReadAsStringAsync());
        Assert.DoesNotContain("Las copias automáticas no están activas", recepAgenda);
        Assert.DoesNotContain("Ir a las copias", recepAgenda);
    }

    [Fact]
    public async Task Constancia_csv_tiene_bom_cabecera_del_pack_y_una_fila_por_intento()
    {
        await using var harness = await ServerHarness.CreateAsync();
        var admin = await CreateAdminAsync(harness);
        var backupDir = Path.Combine(harness.TempDir, "copias-csv");
        Directory.CreateDirectory(backupDir);

        // 1. Lugar
        var token = await GetAjustesTokenAsync(admin);
        await admin.PostAsync("/ajustes/copias/lugar", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["folder"] = backupDir, ["time"] = "20:00", ["keep"] = "14", ["__RequestVerificationToken"] = token,
        }));

        // 2. Intento fallido (sin frase -> no_phrase)
        token = await GetAjustesTokenAsync(admin);
        var failNow = await admin.PostAsync("/ajustes/copias/ahora", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal("/ajustes?auto=no_phrase", Location(failNow));

        // 3. Generamos frase y hacemos una copia buena
        token = await GetAjustesTokenAsync(admin);
        var kitRes = await admin.PostAsync("/ajustes/copias/frase", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["password"] = AdminPassword, ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.OK, kitRes.StatusCode);

        harness.Time.Advance(TimeSpan.FromMinutes(1));
        token = await GetAjustesTokenAsync(admin);
        var okNow = await admin.PostAsync("/ajustes/copias/ahora", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal("/ajustes?auto=saved", Location(okNow));

        // 4. Descargamos el CSV
        var csvRes = await admin.GetAsync("/ajustes/copias/constancia.csv");
        Assert.Equal(HttpStatusCode.OK, csvRes.StatusCode);
        Assert.Equal("text/csv", csvRes.Content.Headers.ContentType?.MediaType);

        var rawBytes = await csvRes.Content.ReadAsByteArrayAsync();
        // UTF-8 BOM: EF BB BF
        Assert.True(rawBytes.Length >= 3);
        Assert.Equal(0xEF, rawBytes[0]);
        Assert.Equal(0xBB, rawBytes[1]);
        Assert.Equal(0xBF, rawBytes[2]);

        var text = Encoding.UTF8.GetString(rawBytes, 3, rawBytes.Length - 3).ReplaceLineEndings("\n");
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length); // cabecera + 2 intentos
        Assert.Equal("inicio,fin,resultado,archivo,bytes,motivo,disparo,quien", lines[0]);
        Assert.Contains(",ok,aida-", lines[1]);
        Assert.Contains(",manual,1", lines[1]);
        Assert.Contains(",failed,,,no_phrase,manual,1", lines[2]);
    }

    [Fact]
    public async Task Con_clave_ocupada_agenda_y_ajustes_dan_200_con_aviso_de_bloqueo_y_sin_archivo_piden_frase()
    {
        const string blockedText = "AIDA no puede abrir el archivo de la clave de las copias, y no está copiando. Puede tenerlo ocupado otro programa, como un antivirus. No genere otra frase: la que tiene guardada puede seguir valiendo. Reinicie AIDA y, si el aviso sigue, pida ayuda a soporte.";
        const string missingText = "La frase de recuperación hay que generarla de nuevo en este equipo.";

        await using var harness = await ServerHarness.CreateAsync();
        var admin = await CreateAdminAsync(harness);
        var backupDir = Path.Combine(harness.TempDir, "copias-bloqueo");
        Directory.CreateDirectory(backupDir);

        var token = await GetAjustesTokenAsync(admin);
        var lugarRes = await admin.PostAsync("/ajustes/copias/lugar", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["folder"] = backupDir, ["time"] = "20:00", ["keep"] = "14", ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.Redirect, lugarRes.StatusCode);

        token = await GetAjustesTokenAsync(admin);
        var fraseRes = await admin.PostAsync("/ajustes/copias/frase", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["password"] = AdminPassword, ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.OK, fraseRes.StatusCode);

        var keyFile = harness.App.Services.GetRequiredService<ServerPaths>().SnapshotKeyFile;
        Assert.True(File.Exists(keyFile));

        // Con la clave ocupada (FileShare.None): /agenda y /ajustes dan 200 con auto_snapshot_key_blocked y NO auto_snapshot_key_missing
        using (new FileStream(keyFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var agendaBlockedRes = await admin.GetAsync("/agenda");
            Assert.Equal(HttpStatusCode.OK, agendaBlockedRes.StatusCode);
            var agendaBlockedHtml = WebUtility.HtmlDecode(await agendaBlockedRes.Content.ReadAsStringAsync());
            Assert.Contains(blockedText, agendaBlockedHtml);
            Assert.DoesNotContain(missingText, agendaBlockedHtml);

            var ajustesBlockedRes = await admin.GetAsync("/ajustes");
            Assert.Equal(HttpStatusCode.OK, ajustesBlockedRes.StatusCode);
            var ajustesBlockedHtml = WebUtility.HtmlDecode(await ajustesBlockedRes.Content.ReadAsStringAsync());
            Assert.Contains(blockedText, ajustesBlockedHtml);
            Assert.DoesNotContain(missingText, ajustesBlockedHtml);
        }

        // Sin archivo: al revés (muestran auto_snapshot_key_missing y NO auto_snapshot_key_blocked)
        File.Delete(keyFile);

        var agendaMissingRes = await admin.GetAsync("/agenda");
        Assert.Equal(HttpStatusCode.OK, agendaMissingRes.StatusCode);
        var agendaMissingHtml = WebUtility.HtmlDecode(await agendaMissingRes.Content.ReadAsStringAsync());
        Assert.Contains(missingText, agendaMissingHtml);
        Assert.DoesNotContain(blockedText, agendaMissingHtml);

        var ajustesMissingRes = await admin.GetAsync("/ajustes");
        Assert.Equal(HttpStatusCode.OK, ajustesMissingRes.StatusCode);
        var ajustesMissingHtml = WebUtility.HtmlDecode(await ajustesMissingRes.Content.ReadAsStringAsync());
        Assert.Contains(missingText, ajustesMissingHtml);
        Assert.DoesNotContain(blockedText, ajustesMissingHtml);
    }

    private static async Task<string> GetAjustesTokenAsync(HttpClient client)
    {
        var res = await client.GetAsync("/ajustes");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return ServerHarness.ExtractAntiforgeryToken(await res.Content.ReadAsStringAsync());
    }

    private static string Location(HttpResponseMessage res) =>
        res.Headers.Location?.IsAbsoluteUri == true ? res.Headers.Location.PathAndQuery : res.Headers.Location?.ToString() ?? string.Empty;

    private static async Task<HttpClient> CreateAdminAsync(ServerHarness harness)
    {
        var client = harness.CreateClient(new CookieContainer());
        var getRes = await client.GetAsync("/primer-usuario");
        var token = ServerHarness.ExtractAntiforgeryToken(await getRes.Content.ReadAsStringAsync());
        var postRes = await client.PostAsync("/primer-usuario", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "first", ["Form.UserName"] = "admin", ["Form.DisplayName"] = "Admin", ["Form.Password"] = AdminPassword, ["Form.Password2"] = AdminPassword, ["__RequestVerificationToken"] = token,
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
            ["_handler"] = "create", ["NewUser.UserName"] = userName, ["NewUser.DisplayName"] = displayName, ["NewUser.RoleId"] = roleId, ["NewUser.Password"] = password, ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.OK, postRes.StatusCode);
    }

    private static async Task LoginAsync(HttpClient client, string userName, string password)
    {
        var getRes = await client.GetAsync("/entrar");
        var token = ServerHarness.ExtractAntiforgeryToken(await getRes.Content.ReadAsStringAsync());
        var postRes = await client.PostAsync("/entrar", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "login", ["Form.UserName"] = userName, ["Form.Password"] = password, ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.Redirect, postRes.StatusCode);
    }
}
