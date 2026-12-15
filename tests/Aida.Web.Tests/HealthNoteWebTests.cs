using System.Net;
using System.Text.RegularExpressions;
using Aida.Arms.Agenda;
using Aida.Arms.Health;
using Aida.Platform.Roles;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Aida.Web.Tests;

public sealed class HealthNoteWebTests
{
    private static string Location(HttpResponseMessage response) =>
        response.Headers.Location?.IsAbsoluteUri == true
            ? response.Headers.Location.PathAndQuery
            : response.Headers.Location?.ToString() ?? string.Empty;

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
            ["NewUser.Password"] = $"temp-{password}",
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.OK, postRes.StatusCode);
    }

    private static async Task SetRegistrationAsync(HttpClient adminClient, long userId, string registration)
    {
        var getRes = await adminClient.GetAsync("/usuarios");
        var token = ServerHarness.ExtractAntiforgeryToken(await getRes.Content.ReadAsStringAsync());

        var postRes = await adminClient.PostAsync("/usuarios", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "manage",
            ["Target.UserId"] = userId.ToString(),
            ["Target.Action"] = "registration",
            ["Target.Registration"] = registration,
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
            ["Form.Password"] = $"temp-{password}",
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.Redirect, postRes.StatusCode);
        await ServerHarness.ChangeOwnPasswordAsync(client, $"temp-{password}", password);
    }

    private static async Task<string> CrearYFirmarAtencionAsync(HttpClient recClient, HttpClient profClient, string profPass)
    {
        var getAgenda = await recClient.GetAsync("/agenda?dia=2026-11-20&nueva=control");
        var tokenAgenda = ServerHarness.ExtractAntiforgeryToken(await getAgenda.Content.ReadAsStringAsync());

        await recClient.PostAsync("/agenda?dia=2026-11-20&nueva=control", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "agenda-action",
            ["Command.Action"] = "agendar",
            ["Command.Client"] = "new",
            ["Command.Service"] = "control",
            ["Command.Name"] = "Lucia Gomez",
            ["Command.Phone"] = "3005551234",
            ["Command.Slot"] = "consultorio_1|2026-11-20T09:00:00-05:00",
            ["__RequestVerificationToken"] = tokenAgenda,
        }));

        var getContacto = await recClient.GetAsync("/agenda?dia=2026-11-20&contacto=1");
        var tokenContacto = ServerHarness.ExtractAntiforgeryToken(await getContacto.Content.ReadAsStringAsync());
        await recClient.PostAsync("/agenda?dia=2026-11-20&contacto=1", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "agenda-action",
            ["Command.Action"] = "editar_contacto",
            ["Command.Client"] = "1",
            ["Command.Name"] = "Lucia Gomez",
            ["Command.Phone"] = "3005551234",
            ["Command.DocumentType"] = "CC",
            ["Command.DocumentNumber"] = "98765432",
            ["Command.BirthDate"] = "1988-03-10",
            ["Command.Sex"] = "M",
            ["Command.Occupation"] = "Docente",
            ["Command.Address"] = "Calle 10 # 20-30",
            ["Command.Payer"] = "Particular",
            ["__RequestVerificationToken"] = tokenContacto,
        }));

        var getHist = await profClient.GetAsync("/historia/1");
        var tokenHist = ServerHarness.ExtractAntiforgeryToken(await getHist.Content.ReadAsStringAsync());
        var createRes = await profClient.PostAsync("/historia/1", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-create",
            ["__RequestVerificationToken"] = tokenHist,
        }));
        var atencionUrl = Location(createRes);

        var getAten = await profClient.GetAsync(atencionUrl);
        var tokenAten = ServerHarness.ExtractAntiforgeryToken(await getAten.Content.ReadAsStringAsync());
        var signRes = await profClient.PostAsync(atencionUrl, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-encounter",
            ["Encounter.Step"] = "sign",
            ["Encounter.Fields[motivo_consulta]"] = "Control",
            ["Encounter.Fields[agudeza_sin_correccion-right]"] = "20/20",
            ["Encounter.Fields[agudeza_sin_correccion-left]"] = "20/20",
            ["Encounter.Fields[diagnostico]"] = "Ojo sano",
            ["Encounter.Fields[conducta]"] = "Control anual",
            ["Encounter.Reasons[enfermedad_actual]"] = "no_aplica",
            ["Encounter.Reasons[antecedentes_personales]"] = "no_aplica",
            ["Encounter.Reasons[antecedentes_familiares]"] = "no_aplica",
            ["Encounter.Reasons[correccion_y_medicamentos]"] = "no_aplica",
            ["Encounter.Reasons[examen_externo]"] = "no_aplica",
            ["Encounter.Reasons[motilidad]"] = "no_aplica",
            ["Encounter.Reasons[pupilas]"] = "no_aplica",
            ["Encounter.Reasons[biomicroscopia]"] = "no_aplica",
            ["Encounter.Reasons[presion_intraocular]"] = "no_aplica",
            ["Encounter.Reasons[fondo_de_ojo]"] = "no_aplica",
            ["Encounter.Reasons[control]"] = "no_aplica",
            ["Encounter.Password"] = profPass,
            ["__RequestVerificationToken"] = tokenAten,
        }));
        Assert.Equal(HttpStatusCode.Redirect, signRes.StatusCode);
        return Location(signRes);
    }

    [Fact]
    public async Task Profesional_ve_formulario_nota_recepcionista_no_anade_y_repinta_sin_contrasena()
    {
        await using var harness = await ServerHarness.CreateAsync();
        var adminClient = await CreateFirstAdminAsync(harness);
        const string p1Pass = "ClaveNotaUno123!";
        const string p2Pass = "ClaveNotaDos456!";
        await CreateUserAsync(adminClient, "prof1", "Dr. Uno", "profesional", p1Pass);
        await SetRegistrationAsync(adminClient, 2, "RM-1001");
        await CreateUserAsync(adminClient, "prof2", "Dr. Dos", "profesional", p2Pass);
        await SetRegistrationAsync(adminClient, 3, "RM-2002");
        await CreateUserAsync(adminClient, "rec1", "Recep", "recepcion", "contrasena123");

        using var recClient = harness.CreateClient(new CookieContainer());
        await LoginAsync(recClient, "rec1", "contrasena123");
        using var prof1Client = harness.CreateClient(new CookieContainer());
        await LoginAsync(prof1Client, "prof1", p1Pass);
        using var prof2Client = harness.CreateClient(new CookieContainer());
        await LoginAsync(prof2Client, "prof2", p2Pass);

        var atencionUrl = await CrearYFirmarAtencionAsync(recClient, prof1Client, p1Pass);

        // 1. Recepcionista no ve formulario de la nota (403) y profesional sí lo ve
        var recView = await recClient.GetAsync(atencionUrl);
        Assert.Equal(HttpStatusCode.Forbidden, recView.StatusCode);
        var recHtml = await recView.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Encounter.NoteText", recHtml);

        var profGet = await prof2Client.GetAsync(atencionUrl);
        Assert.Equal(HttpStatusCode.OK, profGet.StatusCode);
        var profHtml = await profGet.Content.ReadAsStringAsync();
        Assert.Contains("Encounter.NoteText", profHtml);
        Assert.Contains("Encounter.NoteReason", profHtml);
        Assert.Contains("Firmar la nota", profHtml);
        var token = ServerHarness.ExtractAntiforgeryToken(profHtml);

        // 2. Con contraseña equivocada, el texto y motivo se repintan y la contraseña NO
        const string malaClave = "ClaveErroneaSuperSecreta!";
        var badRes = await prof2Client.PostAsync(atencionUrl, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-encounter",
            ["Encounter.Step"] = "note",
            ["Encounter.NoteText"] = "Aclaracion conservada",
            ["Encounter.NoteReason"] = "Motivo conservado",
            ["Encounter.Password"] = malaClave,
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.OK, badRes.StatusCode);
        var badHtml = await badRes.Content.ReadAsStringAsync();
        var badDecoded = WebUtility.HtmlDecode(badHtml);
        Assert.Contains("Aclaracion conservada", badDecoded);
        Assert.Contains("Motivo conservado", badDecoded);
        Assert.Contains("La contraseña no es correcta.", badDecoded);
        Assert.DoesNotContain(malaClave, badHtml);
        Assert.DoesNotContain(malaClave, badDecoded);
        var passwordInput = Regex.Match(badHtml, @"<input[^>]*type=""password""[^>]*>");
        Assert.True(passwordInput.Success);
        Assert.DoesNotContain("value=", passwordInput.Value, StringComparison.OrdinalIgnoreCase);
        token = ServerHarness.ExtractAntiforgeryToken(badHtml);

        // 3. Añadir nota con contraseña correcta redirige y la muestra debajo
        var okRes = await prof2Client.PostAsync(atencionUrl, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-encounter",
            ["Encounter.Step"] = "note",
            ["Encounter.NoteText"] = "Ajuste de diagnóstico confirmado",
            ["Encounter.NoteReason"] = "Resultado de laboratorio",
            ["Encounter.Password"] = p2Pass,
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.Redirect, okRes.StatusCode);

        var finalGet = await prof1Client.GetAsync(Location(okRes));
        var finalHtml = await finalGet.Content.ReadAsStringAsync();
        var finalDecoded = WebUtility.HtmlDecode(finalHtml);
        Assert.Contains("Notas aclaratorias", finalDecoded);
        Assert.Contains("Nota de Dr. Dos, 2026-11-15 10:20", finalDecoded);
        Assert.Contains("Dr. Dos", finalDecoded);
        Assert.Contains("Ajuste de diagnóstico confirmado", finalDecoded);
        Assert.Contains("Resultado de laboratorio", finalDecoded);
        Assert.DoesNotContain(p2Pass, finalHtml);
    }

    [Fact]
    public async Task Quien_lee_sin_firmar_ve_las_notas_y_no_el_formulario()
    {
        var rolesPath = Path.Combine(Path.GetTempPath(), $"aida-roles-read-only-{Guid.NewGuid():n}.yaml");
        await File.WriteAllTextAsync(rolesPath, """
            roles:
              - id: administracion
                label: "Administración"
                permissions: [users.manage, snapshot.create, agenda.manage, agenda.block]
              - id: recepcion
                label: "Recepción"
                permissions: [agenda.manage, agenda.block]
              - id: profesional
                label: "Profesional"
                permissions: [agenda.manage, health.read, health.record, health.sign]
              - id: lector_salud
                label: "Solo lectura de historia"
                permissions: [health.read]
            """);

        try
        {
            await using var harness = await ServerHarness.CreateAsync(builder =>
            {
                builder.Services.AddSingleton(_ => RoleCatalog.Load(
                    rolesPath,
                    AgendaDeclarations.Permissions.Concat(HealthDeclarations.Permissions)));
            });

            var adminClient = await CreateFirstAdminAsync(harness);
            const string profPass = "ClaveProfNotas9!";
            const string readerPass = "ClaveLectorNotas9!";
            await CreateUserAsync(adminClient, "prof1", "Dr. Uno", "profesional", profPass);
            await SetRegistrationAsync(adminClient, 2, "RM-1001");
            await CreateUserAsync(adminClient, "rec1", "Recep", "recepcion", "contrasena123");
            await CreateUserAsync(adminClient, "lector1", "Auditora", "lector_salud", readerPass);

            using var recClient = harness.CreateClient(new CookieContainer());
            await LoginAsync(recClient, "rec1", "contrasena123");
            using var profClient = harness.CreateClient(new CookieContainer());
            await LoginAsync(profClient, "prof1", profPass);

            var atencionUrl = await CrearYFirmarAtencionAsync(recClient, profClient, profPass);

            // El profesional añade una nota aclaratoria
            var getSigned = await profClient.GetAsync(atencionUrl);
            var token = ServerHarness.ExtractAntiforgeryToken(await getSigned.Content.ReadAsStringAsync());
            var addNote = await profClient.PostAsync(atencionUrl, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["_handler"] = "health-encounter",
                ["Encounter.Step"] = "note",
                ["Encounter.NoteText"] = "Se confirma agudeza con estenopeico",
                ["Encounter.NoteReason"] = "Aclaración de registro",
                ["Encounter.Password"] = profPass,
                ["__RequestVerificationToken"] = token,
            }));
            Assert.Equal(HttpStatusCode.Redirect, addNote.StatusCode);

            // Quien tiene health.read y NO health.sign ve las notas completas y NO ve el formulario de alta (MF1)
            using var readerClient = harness.CreateClient(new CookieContainer());
            await LoginAsync(readerClient, "lector1", readerPass);
            var readerGet = await readerClient.GetAsync(atencionUrl);
            Assert.Equal(HttpStatusCode.OK, readerGet.StatusCode);
            var readerHtml = await readerGet.Content.ReadAsStringAsync();
            var readerDecoded = WebUtility.HtmlDecode(readerHtml);

            Assert.Contains("Notas aclaratorias", readerDecoded);
            Assert.Contains("Nota de Dr. Uno, 2026-11-15 10:20", readerDecoded);
            Assert.Contains("Registro profesional: RM-1001", readerDecoded);
            Assert.Contains("Aclaración de registro", readerDecoded);
            Assert.Contains("Se confirma agudeza con estenopeico", readerDecoded);
            Assert.Matches(@"Huella:\s*<code>[0-9a-f]{64}</code>", readerHtml);

            Assert.DoesNotContain("Encounter.NoteText", readerHtml);
            Assert.DoesNotContain("Encounter.NoteReason", readerHtml);
            Assert.DoesNotContain("Firmar la nota", readerDecoded);
            Assert.DoesNotContain("Añadir una nota aclaratoria", readerDecoded);
        }
        finally
        {
            if (File.Exists(rolesPath))
            {
                File.Delete(rolesPath);
            }
        }
    }
}
