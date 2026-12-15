using System.Net;
using System.Text.RegularExpressions;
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

    private static readonly string[] MandatoryGapKeys =
    [
        "enfermedad_actual",
        "antecedentes_personales",
        "antecedentes_familiares",
        "correccion_y_medicamentos",
        "examen_externo",
        "motilidad",
        "pupilas",
        "biomicroscopia",
        "presion_intraocular",
        "fondo_de_ojo",
        "control",
    ];

    private static Dictionary<string, string> CoreFormFields(string step, string token, params (string Key, string Value)[] extra)
    {
        var form = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["_handler"] = "health-encounter",
            ["Encounter.Step"] = step,
            ["Encounter.Fields[motivo_consulta]"] = "Control",
            ["Encounter.Fields[agudeza_sin_correccion-right]"] = "20/20",
            ["Encounter.Fields[agudeza_sin_correccion-left]"] = "20/20",
            ["Encounter.Fields[diagnostico]"] = "Ojo sano",
            ["Encounter.Fields[conducta]"] = "Control anual",
            ["__RequestVerificationToken"] = token,
        };
        foreach (var (key, value) in extra)
        {
            form[key] = value;
        }

        return form;
    }

    private static void AddDefaultReasons(Dictionary<string, string> form, string defaultCode = "no_aplica", params string[] skipKeys)
    {
        var skip = new HashSet<string>(skipKeys, StringComparer.Ordinal);
        foreach (var key in MandatoryGapKeys)
        {
            if (!skip.Contains(key))
            {
                form[$"Encounter.Reasons[{key}]"] = defaultCode;
            }
        }
    }

    private static Dictionary<string, string> AllMandatoryExceptTwoFields(string step, string token) => new(StringComparer.Ordinal)
    {
        ["_handler"] = "health-encounter",
        ["Encounter.Step"] = step,
        ["Encounter.Fields[motivo_consulta]"] = "Control",
        ["Encounter.Fields[enfermedad_actual]"] = "Sin síntomas",
        ["Encounter.Fields[antecedentes_personales]"] = "Ninguno",
        ["Encounter.Fields[antecedentes_familiares]"] = "Ninguno",
        ["Encounter.Fields[correccion_y_medicamentos]"] = "Ninguno",
        ["Encounter.Fields[agudeza_sin_correccion-right]"] = "20/20",
        ["Encounter.Fields[agudeza_sin_correccion-left]"] = "20/20",
        ["Encounter.Fields[examen_externo-right]"] = "Normal",
        ["Encounter.Fields[examen_externo-left]"] = "Normal",
        ["Encounter.Fields[pupilas-right]"] = "Isocóricas",
        ["Encounter.Fields[pupilas-left]"] = "Isocóricas",
        ["Encounter.Fields[biomicroscopia-right]"] = "Córnea transparente",
        ["Encounter.Fields[biomicroscopia-left]"] = "",
        ["Encounter.Fields[presion_intraocular-right]"] = "15",
        ["Encounter.Fields[presion_intraocular-left]"] = "16",
        ["Encounter.Fields[fondo_de_ojo-right]"] = "Normal",
        ["Encounter.Fields[fondo_de_ojo-left]"] = "Normal",
        ["Encounter.Fields[diagnostico]"] = "Ojo sano",
        ["Encounter.Fields[conducta]"] = "Control anual",
        ["Encounter.Fields[control]"] = "En un año",
        ["__RequestVerificationToken"] = token,
    };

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
        var saveRes = await profClient.PostAsync(atencionUrl, new FormUrlEncodedContent(
            CoreFormFields("save", tokenAten, ("Encounter.Fields[motivo_consulta]", "Cefalea persistente"))));
        Assert.Equal(HttpStatusCode.OK, saveRes.StatusCode);
        var saveHtml = await saveRes.Content.ReadAsStringAsync();
        tokenAten = ServerHarness.ExtractAntiforgeryToken(saveHtml);

        // 5. POST revisar -> muestra vista previa y selectores de motivo
        var revRes = await profClient.PostAsync(atencionUrl, new FormUrlEncodedContent(
            CoreFormFields("review", tokenAten, ("Encounter.Fields[motivo_consulta]", "Cefalea persistente"))));
        Assert.Equal(HttpStatusCode.OK, revRes.StatusCode);
        var revHtml = await revRes.Content.ReadAsStringAsync();
        Assert.Contains("Cefalea persistente", revHtml);
        tokenAten = ServerHarness.ExtractAntiforgeryToken(revHtml);

        // 6. POST firmar con contraseña y motivos para los huecos
        var signForm = CoreFormFields("sign", tokenAten,
            ("Encounter.Fields[motivo_consulta]", "Cefalea persistente"),
            ("Encounter.Password", profPass));
        AddDefaultReasons(signForm);
        var signRes = await profClient.PostAsync(atencionUrl, new FormUrlEncodedContent(signForm));
        Assert.Equal(HttpStatusCode.Redirect, signRes.StatusCode);

        // 7. GET atencion firmada
        var signedRes = await profClient.GetAsync(Location(signRes));
        var signedHtml = await signedRes.Content.ReadAsStringAsync();
        var signedDecoded = WebUtility.HtmlDecode(signedHtml);
        Assert.Contains("Huella", signedHtml);
        Assert.Contains("Firmada por", signedHtml);
        Assert.DoesNotContain("No consta.", signedDecoded);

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
        var signNoRegForm = CoreFormFields("sign", tokenAten, ("Encounter.Password", profPass));
        AddDefaultReasons(signNoRegForm);
        var signNoReg = await profClient.PostAsync(atencionUrl, new FormUrlEncodedContent(signNoRegForm));
        Assert.Equal(HttpStatusCode.OK, signNoReg.StatusCode);
        var noRegHtml = await signNoReg.Content.ReadAsStringAsync();
        var noRegDecoded = WebUtility.HtmlDecode(noRegHtml);
        Assert.Contains("Su cuenta no tiene registro profesional. Pídale a administración que lo anote en Usuarios.", noRegDecoded);
        Assert.DoesNotContain(profPass, noRegHtml);

        // Tras anotar el registro en /usuarios, se puede firmar y la página firmada muestra el registro
        await SetRegistrationAsync(adminClient, 2, "RM-55443");
        tokenAten = ServerHarness.ExtractAntiforgeryToken(noRegHtml);
        var signOkForm = CoreFormFields("sign", tokenAten, ("Encounter.Password", profPass));
        AddDefaultReasons(signOkForm);
        var signOk = await profClient.PostAsync(atencionUrl, new FormUrlEncodedContent(signOkForm));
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

        // 1. El formulario tiene los campos por ojo, de agudeza y visión próxima, los tres datalist y los cuatro encabezados de grupo
        var getAten = await profClient.GetAsync(atencionUrl);
        Assert.Equal(HttpStatusCode.OK, getAten.StatusCode);
        var html = await getAten.Content.ReadAsStringAsync();
        var decoded = WebUtility.HtmlDecode(html);
        Assert.Contains("Encounter.Fields[biomicroscopia-right]", html);
        Assert.Contains("Encounter.Fields[agudeza_sin_correccion-right]", html);
        Assert.Contains("Encounter.Fields[agudeza_con_correccion-left]", html);
        Assert.Contains("Encounter.Fields[vision_proxima-right]", html);
        Assert.Contains("<datalist id=\"acuity-values\">", html);
        Assert.Contains("<datalist id=\"pressure-values\">", html);
        Assert.Contains("<datalist id=\"near-values\">", html);
        Assert.Contains("Cuenta dedos", decoded);
        Assert.Contains("Fija, central y mantiene", decoded);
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
            ["Encounter.Fields[agudeza_sin_correccion-right]"] = "20/abc",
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
    public async Task Revision_muestra_motivo_en_ojo_vacio_y_borrador_traido_muestra_aviso_y_enlace()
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

        // 2. Revisar: muestra "Ojo derecho: Córnea transparente", "Ojo izquierdo: —" y selector para biomicroscopia-left
        var revRes = await profClient.PostAsync(url1, new FormUrlEncodedContent(CoreFormFields("review", token1,
            ("Encounter.Fields[antecedentes_personales]", "Cirugía de catarata OD 2024"),
            ("Encounter.Fields[biomicroscopia-right]", "Córnea transparente"),
            ("Encounter.Fields[biomicroscopia-left]", ""))));
        Assert.Equal(HttpStatusCode.OK, revRes.StatusCode);
        var revHtml = await revRes.Content.ReadAsStringAsync();
        var revDecoded = WebUtility.HtmlDecode(revHtml);
        Assert.Contains("Ojo derecho: Córnea transparente", revDecoded);
        Assert.Contains("Ojo izquierdo: —", revDecoded);
        Assert.Contains("Biomicroscopía (segmento anterior)", revDecoded);
        Assert.Contains("name=\"Encounter.Reasons[biomicroscopia-left]\"", revHtml);

        // 3. Firmar la primera atención con motivo elegido en el ojo vacío
        token1 = ServerHarness.ExtractAntiforgeryToken(revHtml);
        var signForm = CoreFormFields("sign", token1,
            ("Encounter.Fields[antecedentes_personales]", "Cirugía de catarata OD 2024"),
            ("Encounter.Fields[biomicroscopia-right]", "Córnea transparente"),
            ("Encounter.Fields[biomicroscopia-left]", ""),
            ("Encounter.Reasons[biomicroscopia-left]", "no_realizado"),
            ("Encounter.Password", profPass));
        AddDefaultReasons(signForm, "no_aplica", "antecedentes_personales", "biomicroscopia");
        var signRes = await profClient.PostAsync(url1, new FormUrlEncodedContent(signForm));
        Assert.Equal(HttpStatusCode.Redirect, signRes.StatusCode);

        var signedGet = await profClient.GetAsync(Location(signRes));
        var signedDecoded = WebUtility.HtmlDecode(await signedGet.Content.ReadAsStringAsync());
        Assert.Contains("Ojo derecho: Córnea transparente", signedDecoded);
        Assert.Contains("Ojo izquierdo: No se realizó (criterio clínico)", signedDecoded);
        Assert.DoesNotContain("No consta.", signedDecoded);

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

    // ---- N020: el motivo de lo vacío en la web (§T.3) ----

    [Fact]
    public async Task Revision_con_dos_huecos_muestra_dos_select_required_repinta_motivos_en_rechazo_y_firma_sin_No_consta()
    {
        await using var harness = await ServerHarness.CreateAsync();
        var adminClient = await CreateFirstAdminAsync(harness);
        const string profPass = "ClaveMotivosN020!";
        await CreateUserAsync(adminClient, "prof1", "Dr. Uno", "profesional", profPass);
        await SetRegistrationAsync(adminClient, 2, "RM-1001");
        await CreateUserAsync(adminClient, "rec1", "Recep", "recepcion", "contrasena123");

        using var recClient = harness.CreateClient(new CookieContainer());
        await LoginAsync(recClient, "rec1", "contrasena123");
        await AgendarYCompletarPersonaAsync(recClient, "2026-11-20", "Camila Vega", "3004445566");

        using var profClient = harness.CreateClient(new CookieContainer());
        await LoginAsync(profClient, "prof1", profPass);

        var getHist = await profClient.GetAsync("/historia/1");
        var tokenHist = ServerHarness.ExtractAntiforgeryToken(await getHist.Content.ReadAsStringAsync());
        var createRes = await profClient.PostAsync("/historia/1", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-create",
            ["__RequestVerificationToken"] = tokenHist,
        }));
        var atencionUrl = Location(createRes);
        var getAten = await profClient.GetAsync(atencionUrl);
        var token = ServerHarness.ExtractAntiforgeryToken(await getAten.Content.ReadAsStringAsync());

        // 1. Revisión con exactamente dos huecos (motilidad y biomicroscopia-left): dos <select ... required> con los 5 motivos
        var revRes = await profClient.PostAsync(atencionUrl, new FormUrlEncodedContent(
            AllMandatoryExceptTwoFields("review", token)));
        Assert.Equal(HttpStatusCode.OK, revRes.StatusCode);
        var revHtml = await revRes.Content.ReadAsStringAsync();
        var revDecoded = WebUtility.HtmlDecode(revHtml);

        var selects = Regex.Matches(revHtml, @"<select\s+name=""Encounter\.Reasons\[([^\]]+)\]""\s+required(?:\s*=\s*""[^""]*"")?\s*>([\s\S]*?)</select>");
        Assert.Equal(2, selects.Count);
        Assert.Equal("motilidad", selects[0].Groups[1].Value);
        Assert.Equal("biomicroscopia-left", selects[1].Groups[1].Value);

        string[] reasonIds = ["no_aplica", "no_realizado", "no_colabora", "difiere", "imposibilidad"];
        string[] reasonLabels =
        [
            "No aplica",
            "No se realizó (criterio clínico)",
            "Paciente no colabora",
            "Difiere a próximo control",
            "Imposibilidad anatómica o clínica",
        ];
        foreach (Match select in selects)
        {
            var body = WebUtility.HtmlDecode(select.Groups[2].Value);
            Assert.Contains("Elija el motivo", body);
            foreach (var id in reasonIds)
            {
                Assert.Contains($"value=\"{id}\"", body);
            }

            foreach (var label in reasonLabels)
            {
                Assert.Contains(label, body);
            }
        }

        Assert.Contains("Encounter.Password", revHtml);
        Assert.Contains("value=\"sign\"", revHtml);

        // 2. Un rechazo (contraseña errónea) repinta los motivos elegidos y no la contraseña
        token = ServerHarness.ExtractAntiforgeryToken(revHtml);
        const string badPass = "ClaveIncorrectaN020!";
        var badForm = AllMandatoryExceptTwoFields("sign", token);
        badForm["Encounter.Reasons[motilidad]"] = "difiere";
        badForm["Encounter.Reasons[biomicroscopia-left]"] = "no_realizado";
        badForm["Encounter.Password"] = badPass;
        var badRes = await profClient.PostAsync(atencionUrl, new FormUrlEncodedContent(badForm));
        Assert.Equal(HttpStatusCode.OK, badRes.StatusCode);
        var badHtml = await badRes.Content.ReadAsStringAsync();
        var badDecoded = WebUtility.HtmlDecode(badHtml);
        Assert.Contains("La contraseña no es correcta.", badDecoded);
        Assert.DoesNotContain(badPass, badHtml);
        Assert.Matches(@"<select\s+name=""Encounter\.Reasons\[motilidad\]""[^>]*>[\s\S]*?<option\s+value=""difiere""\s+selected", badHtml);
        Assert.Matches(@"<select\s+name=""Encounter\.Reasons\[biomicroscopia-left\]""[^>]*>[\s\S]*?<option\s+value=""no_realizado""\s+selected", badHtml);

        // 3. Con la contraseña correcta se firma, muestra los motivos elegidos y no aparece "No consta."
        token = ServerHarness.ExtractAntiforgeryToken(badHtml);
        var okForm = AllMandatoryExceptTwoFields("sign", token);
        okForm["Encounter.Reasons[motilidad]"] = "difiere";
        okForm["Encounter.Reasons[biomicroscopia-left]"] = "no_realizado";
        okForm["Encounter.Password"] = profPass;
        var okRes = await profClient.PostAsync(atencionUrl, new FormUrlEncodedContent(okForm));
        Assert.Equal(HttpStatusCode.Redirect, okRes.StatusCode);

        var signedRes = await profClient.GetAsync(Location(okRes));
        var signedHtml = await signedRes.Content.ReadAsStringAsync();
        var signedDecoded = WebUtility.HtmlDecode(signedHtml);
        Assert.Contains("Difiere a próximo control", signedDecoded);
        Assert.Contains("No se realizó (criterio clínico)", signedDecoded);
        Assert.DoesNotContain("No consta.", signedDecoded);
        Assert.DoesNotContain(profPass, signedHtml);
    }

    [Fact]
    public async Task Revision_con_nucleo_vacio_oculta_contrasena_y_boton_firmar_y_muestra_volver_a_escribir()
    {
        await using var harness = await ServerHarness.CreateAsync();
        var adminClient = await CreateFirstAdminAsync(harness);
        const string profPass = "ClaveNucleoN020!";
        await CreateUserAsync(adminClient, "prof1", "Dr. Uno", "profesional", profPass);
        await SetRegistrationAsync(adminClient, 2, "RM-1001");
        await CreateUserAsync(adminClient, "rec1", "Recep", "recepcion", "contrasena123");

        using var recClient = harness.CreateClient(new CookieContainer());
        await LoginAsync(recClient, "rec1", "contrasena123");
        await AgendarYCompletarPersonaAsync(recClient, "2026-11-20", "Diego Mora", "3007778899");

        using var profClient = harness.CreateClient(new CookieContainer());
        await LoginAsync(profClient, "prof1", profPass);

        var getHist = await profClient.GetAsync("/historia/1");
        var tokenHist = ServerHarness.ExtractAntiforgeryToken(await getHist.Content.ReadAsStringAsync());
        var createRes = await profClient.PostAsync("/historia/1", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["_handler"] = "health-create",
            ["__RequestVerificationToken"] = tokenHist,
        }));
        var atencionUrl = Location(createRes);
        var getAten = await profClient.GetAsync(atencionUrl);
        var token = ServerHarness.ExtractAntiforgeryToken(await getAten.Content.ReadAsStringAsync());

        // Dejar diagnóstico (núcleo, reason: false) vacío y revisar
        var form = AllMandatoryExceptTwoFields("review", token);
        form["Encounter.Fields[diagnostico]"] = "";
        var revRes = await profClient.PostAsync(atencionUrl, new FormUrlEncodedContent(form));
        Assert.Equal(HttpStatusCode.OK, revRes.StatusCode);
        var revHtml = await revRes.Content.ReadAsStringAsync();
        var revDecoded = WebUtility.HtmlDecode(revHtml);

        Assert.Contains("Estos apartados no se pueden firmar vacíos. Vuelva a escribirlos:", revDecoded);
        Assert.Contains("Impresión diagnóstica", revDecoded);
        Assert.Contains($"href=\"{atencionUrl}\"", revHtml);
        Assert.Contains("Volver a escribir", revDecoded);
        Assert.DoesNotContain("Encounter.Password", revHtml);
        Assert.DoesNotContain("value=\"sign\"", revHtml);
    }
}
