using System.Net;
using Xunit;

namespace Aida.Web.Tests;

public sealed class UserAdminWebTests
{
    private static async Task<HttpClient> CreateFirstAdminAsync(ServerHarness harness)
    {
        var client = harness.CreateClient(new CookieContainer());
        var getRes = await client.GetAsync("/primer-usuario");
        var token = ServerHarness.ExtractAntiforgeryToken(await getRes.Content.ReadAsStringAsync());

        var postRes = await client.PostAsync("/primer-usuario", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "first",
            ["Form.UserName"] = "admin",
            ["Form.DisplayName"] = "Admin",
            ["Form.Password"] = "contrasena123",
            ["Form.Password2"] = "contrasena123",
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

    [Fact]
    public async Task Quien_gestiona_usuarios_anota_registro_lo_ve_en_tabla_y_41_caracteres_muestran_error()
    {
        await using var harness = await ServerHarness.CreateAsync();
        using var adminClient = await CreateFirstAdminAsync(harness);
        await CreateUserAsync(adminClient, "prof1", "Dra. Uno", "profesional", "contrasena123");

        var getInitial = await adminClient.GetAsync("/usuarios");
        Assert.Equal(HttpStatusCode.OK, getInitial.StatusCode);
        var initialHtml = await getInitial.Content.ReadAsStringAsync();
        Assert.Contains("<td>—</td>", WebUtility.HtmlDecode(initialHtml));
        var token = ServerHarness.ExtractAntiforgeryToken(initialHtml);

        // Anota un registro válido y lo ve en la tabla
        var postValid = await adminClient.PostAsync("/usuarios", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "manage",
            ["Target.UserId"] = "2",
            ["Target.Action"] = "registration",
            ["Target.Registration"] = "RM-77889",
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.OK, postValid.StatusCode);
        var validHtml = await postValid.Content.ReadAsStringAsync();
        var validDecoded = WebUtility.HtmlDecode(validHtml);
        Assert.Contains("Registro profesional guardado.", validDecoded);
        Assert.Contains("<td>RM-77889</td>", validDecoded);
        Assert.Contains(harness.Audit.Lines(), line => line.Contains("\"kind\": \"user_registration_changed\"") && !line.Contains("RM-77889"));

        // 41 caracteres muestran identity_registration_format y no cambian el registro
        token = ServerHarness.ExtractAntiforgeryToken(validHtml);
        var postTooLong = await adminClient.PostAsync("/usuarios", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "manage",
            ["Target.UserId"] = "2",
            ["Target.Action"] = "registration",
            ["Target.Registration"] = new string('9', 41),
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.OK, postTooLong.StatusCode);
        var longDecoded = WebUtility.HtmlDecode(await postTooLong.Content.ReadAsStringAsync());
        Assert.Contains("El registro profesional tiene como máximo 40 caracteres.", longDecoded);
        Assert.Contains("<td>RM-77889</td>", longDecoded);
    }
}
