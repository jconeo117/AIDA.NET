using System.Net;
using Xunit;

namespace Aida.Web.Tests;

public sealed class HealthWebTests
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
            ["NewUser.Password"] = password,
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
            ["Form.Password"] = password,
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.Redirect, postRes.StatusCode);
    }

    private static async Task AgendarYCompletarPersonaAsync(HttpClient client, string dia, string name, string phone)
    {
        var getRes = await client.GetAsync($"/agenda?dia={dia}&nueva=control");
        var token = ServerHarness.ExtractAntiforgeryToken(await getRes.Content.ReadAsStringAsync());

        await client.PostAsync($"/agenda?dia={dia}&nueva=control", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "agenda-action",
            ["Command.Action"] = "agendar",
            ["Command.Client"] = "new",
            ["Command.Service"] = "control",
            ["Command.Name"] = name,
            ["Command.Phone"] = phone,
            ["Command.Slot"] = $"consultorio_1|{dia}T08:00:00-05:00",
            ["__RequestVerificationToken"] = token,
        }));

        var getContacto = await client.GetAsync($"/agenda?dia={dia}&contacto=1");
        var tokenContacto = ServerHarness.ExtractAntiforgeryToken(await getContacto.Content.ReadAsStringAsync());

        await client.PostAsync($"/agenda?dia={dia}&contacto=1", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "agenda-action",
            ["Command.Action"] = "editar_contacto",
            ["Command.Client"] = "1",
            ["Command.Name"] = name,
            ["Command.Phone"] = phone,
            ["Command.DocumentType"] = "CC",
            ["Command.DocumentNumber"] = "12345678",
            ["Command.BirthDate"] = "1990-01-01",
            ["Command.Sex"] = "M",
            ["Command.Occupation"] = "Docente",
            ["Command.Address"] = "Calle 10 # 20-30",
            ["Command.Payer"] = "Particular",
            ["__RequestVerificationToken"] = tokenContacto,
        }));
    }

    [Fact]
    public async Task Profesional_ve_enlace_en_ficha_y_recepcionista_no_y_403()
    {
        await using var harness = await ServerHarness.CreateAsync();
        var adminClient = await CreateFirstAdminAsync(harness);
        await CreateUserAsync(adminClient, "prof1", "Dr. Uno", "profesional", "contrasena123");
        await CreateUserAsync(adminClient, "rec1", "Recep", "recepcion", "contrasena123");

        using var recClient = harness.CreateClient(new CookieContainer());
        await LoginAsync(recClient, "rec1", "contrasena123");
        await AgendarYCompletarPersonaAsync(recClient, "2026-11-20", "Ana Perez", "3001234567");

        // Recepcionista ve ficha sin enlace a historia
        var fichaRec = await recClient.GetAsync("/agenda?dia=2026-11-20&ficha=1");
        var htmlRec = await fichaRec.Content.ReadAsStringAsync();
        Assert.DoesNotContain("/historia/1", htmlRec);

        // Recepcionista intenta entrar a /historia/1 -> 403
        var histRec = await recClient.GetAsync("/historia/1");
        Assert.Equal(HttpStatusCode.Forbidden, histRec.StatusCode);

        // Profesional ve la ficha con enlace a historia
        using var profClient = harness.CreateClient(new CookieContainer());
        await LoginAsync(profClient, "prof1", "contrasena123");
        var fichaProf = await profClient.GetAsync("/agenda?dia=2026-11-20&ficha=1");
        var htmlProf = await fichaProf.Content.ReadAsStringAsync();
        Assert.Contains("/historia/1", htmlProf);

        // Profesional entra a /historia/1 -> 200 OK
        var histProf = await profClient.GetAsync("/historia/1");
        Assert.Equal(HttpStatusCode.OK, histProf.StatusCode);
    }

    [Fact]
    public async Task Ciclo_completo_nueva_guardar_revisar_y_firmar_sin_filtrar_contrasena()
    {
        await using var harness = await ServerHarness.CreateAsync();
        var adminClient = await CreateFirstAdminAsync(harness);
        const string profPass = "MiClaveSecreta987!";
        await CreateUserAsync(adminClient, "prof1", "Dr. Uno", "profesional", profPass);
        await SetRegistrationAsync(adminClient, 2, "RM-1001");
        await CreateUserAsync(adminClient, "rec1", "Recep", "recepcion", "contrasena123");

        using var recClient = harness.CreateClient(new CookieContainer());
        await LoginAsync(recClient, "rec1", "contrasena123");
        await AgendarYCompletarPersonaAsync(recClient, "2026-11-20", "Carlos Ruiz", "3009876543");

        using var profClient = harness.CreateClient(new CookieContainer());
        await LoginAsync(profClient, "prof1", profPass);

        // 1. GET /historia/1
        var getHist = await profClient.GetAsync("/historia/1");
        var tokenHist = ServerHarness.ExtractAntiforgeryToken(await getHist.Content.ReadAsStringAsync());

        // 2. POST nueva atención -> redirect /historia/atencion/{id}
        var createRes = await profClient.PostAsync("/historia/1", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-create",
            ["__RequestVerificationToken"] = tokenHist,
        }));
        Assert.Equal(HttpStatusCode.Redirect, createRes.StatusCode);
        var atencionUrl = Location(createRes);
        Assert.StartsWith("/historia/atencion/", atencionUrl);

        // 3. GET /historia/atencion/{id}
        var getAten = await profClient.GetAsync(atencionUrl);
        Assert.Equal(HttpStatusCode.OK, getAten.StatusCode);
        var tokenAten = ServerHarness.ExtractAntiforgeryToken(await getAten.Content.ReadAsStringAsync());

        // 4. POST guardar
        var saveRes = await profClient.PostAsync(atencionUrl, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-encounter",
            ["Encounter.Step"] = "save",
            ["Encounter.Fields[motivo_consulta]"] = "Cefalea persistente",
            ["__RequestVerificationToken"] = tokenAten,
        }));
        Assert.Equal(HttpStatusCode.OK, saveRes.StatusCode);
        var saveHtml = await saveRes.Content.ReadAsStringAsync();
        tokenAten = ServerHarness.ExtractAntiforgeryToken(saveHtml);

        // 5. POST revisar -> muestra vista previa y aviso de faltantes
        var revRes = await profClient.PostAsync(atencionUrl, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-encounter",
            ["Encounter.Step"] = "review",
            ["Encounter.Fields[motivo_consulta]"] = "Cefalea persistente",
            ["__RequestVerificationToken"] = tokenAten,
        }));
        Assert.Equal(HttpStatusCode.OK, revRes.StatusCode);
        var revHtml = await revRes.Content.ReadAsStringAsync();
        Assert.Contains("Cefalea persistente", revHtml);
        tokenAten = ServerHarness.ExtractAntiforgeryToken(revHtml);

        // 6. POST firmar con contraseña
        var signRes = await profClient.PostAsync(atencionUrl, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-encounter",
            ["Encounter.Step"] = "sign",
            ["Encounter.Fields[motivo_consulta]"] = "Cefalea persistente",
            ["Encounter.Password"] = profPass,
            ["__RequestVerificationToken"] = tokenAten,
        }));
        Assert.Equal(HttpStatusCode.Redirect, signRes.StatusCode);

        // 7. GET atencion firmada
        var signedRes = await profClient.GetAsync(Location(signRes));
        var signedHtml = await signedRes.Content.ReadAsStringAsync();
        Assert.Contains("Huella", signedHtml);
        Assert.Contains("Firmada por", signedHtml);

        // Verificación crítica: La contraseña NO aparece en ninguna respuesta HTML
        Assert.DoesNotContain(profPass, saveHtml);
        Assert.DoesNotContain(profPass, revHtml);
        Assert.DoesNotContain(profPass, signedHtml);
    }

    [Fact]
    public async Task Borrador_ajeno_da_404()
    {
        await using var harness = await ServerHarness.CreateAsync();
        var adminClient = await CreateFirstAdminAsync(harness);
        await CreateUserAsync(adminClient, "prof1", "Dr. Uno", "profesional", "contrasena123");
        await CreateUserAsync(adminClient, "prof2", "Dr. Dos", "profesional", "contrasena123");
        await CreateUserAsync(adminClient, "rec1", "Recep", "recepcion", "contrasena123");

        using var recClient = harness.CreateClient(new CookieContainer());
        await LoginAsync(recClient, "rec1", "contrasena123");
        await AgendarYCompletarPersonaAsync(recClient, "2026-11-20", "Elena Diaz", "3007654321");

        // prof1 crea un borrador
        using var prof1Client = harness.CreateClient(new CookieContainer());
        await LoginAsync(prof1Client, "prof1", "contrasena123");
        var getHist = await prof1Client.GetAsync("/historia/1");
        var tokenHist = ServerHarness.ExtractAntiforgeryToken(await getHist.Content.ReadAsStringAsync());

        var createRes = await prof1Client.PostAsync("/historia/1", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-create",
            ["__RequestVerificationToken"] = tokenHist,
        }));
        var atencionUrl = Location(createRes);

        // prof2 intenta abrir el borrador de prof1 -> 404
        using var prof2Client = harness.CreateClient(new CookieContainer());
        await LoginAsync(prof2Client, "prof2", "contrasena123");
        var resProf2 = await prof2Client.GetAsync(atencionUrl);
        Assert.Equal(HttpStatusCode.NotFound, resProf2.StatusCode);
    }

    [Fact]
    public async Task Atencion_muestra_identificacion_y_firmar_sin_registro_muestra_aviso()
    {
        await using var harness = await ServerHarness.CreateAsync();
        var adminClient = await CreateFirstAdminAsync(harness);
        const string profPass = "MiClaveProfesional9!";
        await CreateUserAsync(adminClient, "prof1", "Dr. Uno", "profesional", profPass);
        await CreateUserAsync(adminClient, "rec1", "Recep", "recepcion", "contrasena123");

        using var recClient = harness.CreateClient(new CookieContainer());
        await LoginAsync(recClient, "rec1", "contrasena123");
        await AgendarYCompletarPersonaAsync(recClient, "2026-11-20", "Laura Soto", "3008887766");

        using var profClient = harness.CreateClient(new CookieContainer());
        await LoginAsync(profClient, "prof1", profPass);

        var getHist = await profClient.GetAsync("/historia/1");
        var tokenHist = ServerHarness.ExtractAntiforgeryToken(await getHist.Content.ReadAsStringAsync());

        var createRes = await profClient.PostAsync("/historia/1", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-create",
            ["__RequestVerificationToken"] = tokenHist,
        }));
        Assert.Equal(HttpStatusCode.Redirect, createRes.StatusCode);
        var atencionUrl = Location(createRes);

        var getAten = await profClient.GetAsync(atencionUrl);
        Assert.Equal(HttpStatusCode.OK, getAten.StatusCode);
        var atenHtml = await getAten.Content.ReadAsStringAsync();
        var atenDecoded = WebUtility.HtmlDecode(atenHtml);
        Assert.Contains("Identificación", atenDecoded);
        Assert.Contains("Cédula de ciudadanía 12345678", atenDecoded);
        Assert.Contains("1990-01-01", atenDecoded);
        Assert.Contains("Mujer", atenDecoded);
        Assert.Contains("3008887766", atenDecoded);
        Assert.Contains("Docente", atenDecoded);
        Assert.Contains("Calle 10 # 20-30", atenDecoded);
        Assert.Contains("Particular", atenDecoded);
        var tokenAten = ServerHarness.ExtractAntiforgeryToken(atenHtml);

        // Intentar firmar sin registro profesional muestra reason_missing_registration
        var signNoReg = await profClient.PostAsync(atencionUrl, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-encounter",
            ["Encounter.Step"] = "sign",
            ["Encounter.Fields[motivo_consulta]"] = "Control",
            ["Encounter.Password"] = profPass,
            ["__RequestVerificationToken"] = tokenAten,
        }));
        Assert.Equal(HttpStatusCode.OK, signNoReg.StatusCode);
        var noRegHtml = await signNoReg.Content.ReadAsStringAsync();
        var noRegDecoded = WebUtility.HtmlDecode(noRegHtml);
        Assert.Contains("Su cuenta no tiene registro profesional. Pídale a administración que lo anote en Usuarios.", noRegDecoded);
        Assert.DoesNotContain(profPass, noRegHtml);

        // Tras anotar el registro en /usuarios, se puede firmar y la página firmada muestra el registro
        await SetRegistrationAsync(adminClient, 2, "RM-55443");
        tokenAten = ServerHarness.ExtractAntiforgeryToken(noRegHtml);
        var signOk = await profClient.PostAsync(atencionUrl, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-encounter",
            ["Encounter.Step"] = "sign",
            ["Encounter.Fields[motivo_consulta]"] = "Control",
            ["Encounter.Password"] = profPass,
            ["__RequestVerificationToken"] = tokenAten,
        }));
        Assert.Equal(HttpStatusCode.Redirect, signOk.StatusCode);

        var signedGet = await profClient.GetAsync(Location(signOk));
        var signedDecoded = WebUtility.HtmlDecode(await signedGet.Content.ReadAsStringAsync());
        Assert.Contains("Registro profesional: RM-55443", signedDecoded);
        Assert.Contains("Calle 10 # 20-30", signedDecoded);
    }

    // ---- N019: el examen de oftalmología en la web (§B.3) ----

    [Fact]
    public async Task Formulario_muestra_grupos_campos_por_ojo_listas_y_repinta_lo_escrito_con_bad_measure()
    {
        await using var harness = await ServerHarness.CreateAsync();
        var adminClient = await CreateFirstAdminAsync(harness);
        const string profPass = "ClaveExamenN019!";
        await CreateUserAsync(adminClient, "prof1", "Dr. Uno", "profesional", profPass);
        await SetRegistrationAsync(adminClient, 2, "RM-1001");
        await CreateUserAsync(adminClient, "rec1", "Recep", "recepcion", "contrasena123");

        using var recClient = harness.CreateClient(new CookieContainer());
        await LoginAsync(recClient, "rec1", "contrasena123");
        await AgendarYCompletarPersonaAsync(recClient, "2026-11-20", "Sofía Gómez", "3005554433");

        using var profClient = harness.CreateClient(new CookieContainer());
        await LoginAsync(profClient, "prof1", profPass);

        var getHist = await profClient.GetAsync("/historia/1");
        var tokenHist = ServerHarness.ExtractAntiforgeryToken(await getHist.Content.ReadAsStringAsync());
        var createRes = await profClient.PostAsync("/historia/1", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-create",
            ["__RequestVerificationToken"] = tokenHist,
        }));
        Assert.Equal(HttpStatusCode.Redirect, createRes.StatusCode);
        var atencionUrl = Location(createRes);

        // 1. El formulario tiene los campos por ojo y de agudeza, los dos datalist y los cuatro encabezados de grupo
        var getAten = await profClient.GetAsync(atencionUrl);
        Assert.Equal(HttpStatusCode.OK, getAten.StatusCode);
        var html = await getAten.Content.ReadAsStringAsync();
        var decoded = WebUtility.HtmlDecode(html);
        Assert.Contains("Encounter.Fields[biomicroscopia-right]", html);
        Assert.Contains("Encounter.Fields[agudeza_visual-left-corrected]", html);
        Assert.Contains("<datalist id=\"acuity-values\">", html);
        Assert.Contains("<datalist id=\"pressure-values\">", html);
        Assert.Contains("Cuenta dedos", decoded);
        Assert.Contains("Normal a la digitopresión", decoded);
        Assert.Contains("<h2>Anamnesis</h2>", decoded);
        Assert.Contains("<h2>Examen ocular y visual</h2>", decoded);
        Assert.Contains("<h2>Estado refractivo y motor</h2>", decoded);
        Assert.Contains("<h2>Diagnóstico y plan de manejo</h2>", decoded);

        // 2. Con bad_measure al guardar, repinta lo escrito y no pierde los demás campos ni filtra la contraseña (D6)
        var token = ServerHarness.ExtractAntiforgeryToken(html);
        var badSaveRes = await profClient.PostAsync(atencionUrl, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-encounter",
            ["Encounter.Step"] = "save",
            ["Encounter.Fields[motivo_consulta]"] = "Ardor ocular bilateral",
            ["Encounter.Fields[agudeza_visual-right-uncorrected]"] = "20/abc",
            ["Encounter.Fields[biomicroscopia-right]"] = "Córnea clara",
            ["Encounter.Password"] = profPass,
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.OK, badSaveRes.StatusCode);
        var badSaveHtml = await badSaveRes.Content.ReadAsStringAsync();
        var badSaveDecoded = WebUtility.HtmlDecode(badSaveHtml);
        Assert.Contains("Revise la agudeza visual", badSaveDecoded);
        Assert.Contains("Ardor ocular bilateral", badSaveDecoded);
        Assert.Contains("20/abc", badSaveDecoded);
        Assert.Contains("Córnea clara", badSaveDecoded);
        Assert.DoesNotContain(profPass, badSaveHtml);

        // 3. Con bad_measure al intentar firmar, repinta lo escrito y nunca repinta la contraseña
        token = ServerHarness.ExtractAntiforgeryToken(badSaveHtml);
        var badSignRes = await profClient.PostAsync(atencionUrl, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-encounter",
            ["Encounter.Step"] = "sign",
            ["Encounter.Fields[motivo_consulta]"] = "Ardor ocular bilateral",
            ["Encounter.Fields[presion_intraocular-right]"] = "99",
            ["Encounter.Password"] = profPass,
            ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.OK, badSignRes.StatusCode);
        var badSignHtml = await badSignRes.Content.ReadAsStringAsync();
        var badSignDecoded = WebUtility.HtmlDecode(badSignHtml);
        Assert.Contains("Revise la agudeza visual", badSignDecoded);
        Assert.Contains("Ardor ocular bilateral", badSignDecoded);
        Assert.Contains("99", badSignDecoded);
        Assert.DoesNotContain(profPass, badSignHtml);
    }

    [Fact]
    public async Task Revision_muestra_No_consta_en_ojo_vacio_y_borrador_traido_muestra_aviso_y_enlace()
    {
        await using var harness = await ServerHarness.CreateAsync();
        var adminClient = await CreateFirstAdminAsync(harness);
        const string profPass = "ClaveRevisionN019!";
        await CreateUserAsync(adminClient, "prof1", "Dr. Uno", "profesional", profPass);
        await SetRegistrationAsync(adminClient, 2, "RM-1001");
        await CreateUserAsync(adminClient, "rec1", "Recep", "recepcion", "contrasena123");

        using var recClient = harness.CreateClient(new CookieContainer());
        await LoginAsync(recClient, "rec1", "contrasena123");
        await AgendarYCompletarPersonaAsync(recClient, "2026-11-20", "Mateo León", "3002223344");

        using var profClient = harness.CreateClient(new CookieContainer());
        await LoginAsync(profClient, "prof1", profPass);

        // 1. Primera atención: antecedentes escritos y solo ojo derecho de biomicroscopía
        var getHist = await profClient.GetAsync("/historia/1");
        var tokenHist = ServerHarness.ExtractAntiforgeryToken(await getHist.Content.ReadAsStringAsync());
        var create1 = await profClient.PostAsync("/historia/1", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-create",
            ["__RequestVerificationToken"] = tokenHist,
        }));
        var url1 = Location(create1);
        var get1 = await profClient.GetAsync(url1);
        var token1 = ServerHarness.ExtractAntiforgeryToken(await get1.Content.ReadAsStringAsync());

        // 2. Revisar: muestra "Ojo derecho: Córnea transparente" y "Ojo izquierdo: No consta."
        var revRes = await profClient.PostAsync(url1, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-encounter",
            ["Encounter.Step"] = "review",
            ["Encounter.Fields[antecedentes_personales]"] = "Cirugía de catarata OD 2024",
            ["Encounter.Fields[biomicroscopia-right]"] = "Córnea transparente",
            ["Encounter.Fields[biomicroscopia-left]"] = "",
            ["__RequestVerificationToken"] = token1,
        }));
        Assert.Equal(HttpStatusCode.OK, revRes.StatusCode);
        var revHtml = await revRes.Content.ReadAsStringAsync();
        var revDecoded = WebUtility.HtmlDecode(revHtml);
        Assert.Contains("Ojo derecho: Córnea transparente", revDecoded);
        Assert.Contains("Ojo izquierdo: No consta.", revDecoded);
        Assert.Contains("Biomicroscopía (segmento anterior)", revDecoded);

        // 3. Firmar la primera atención
        token1 = ServerHarness.ExtractAntiforgeryToken(revHtml);
        var signRes = await profClient.PostAsync(url1, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-encounter",
            ["Encounter.Step"] = "sign",
            ["Encounter.Fields[antecedentes_personales]"] = "Cirugía de catarata OD 2024",
            ["Encounter.Fields[biomicroscopia-right]"] = "Córnea transparente",
            ["Encounter.Fields[biomicroscopia-left]"] = "",
            ["Encounter.Password"] = profPass,
            ["__RequestVerificationToken"] = token1,
        }));
        Assert.Equal(HttpStatusCode.Redirect, signRes.StatusCode);

        // 4. Crear segunda atención: borrador traído muestra carried_from, enlace a origen y el antecedente copiado
        var getHist2 = await profClient.GetAsync("/historia/1");
        var tokenHist2 = ServerHarness.ExtractAntiforgeryToken(await getHist2.Content.ReadAsStringAsync());
        var create2 = await profClient.PostAsync("/historia/1", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-create",
            ["__RequestVerificationToken"] = tokenHist2,
        }));
        Assert.Equal(HttpStatusCode.Redirect, create2.StatusCode);
        var url2 = Location(create2);
        Assert.NotEqual(url1, url2);

        var get2 = await profClient.GetAsync(url2);
        Assert.Equal(HttpStatusCode.OK, get2.StatusCode);
        var html2 = await get2.Content.ReadAsStringAsync();
        var decoded2 = WebUtility.HtmlDecode(html2);
        Assert.Contains("Algunos apartados se copiaron de una atención firmada anterior. Revíselos antes de firmar.", decoded2);
        Assert.Contains($"href=\"{url1}\"", html2);
        Assert.Contains("Ver la atención de origen", decoded2);
        Assert.Contains("Cirugía de catarata OD 2024", decoded2);
    }
}
