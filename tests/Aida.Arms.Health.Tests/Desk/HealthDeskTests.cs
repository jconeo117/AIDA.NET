using System.Text.Json;
using Aida.Arms.Health;
using Aida.Arms.Health.Desk;
using Aida.Arms.Health.Setup;
using Aida.Engine.Actions;
using Aida.Engine.Ontology;
using Aida.Platform.Audit;
using Aida.Platform.Identity;
using Aida.Platform.Keys;
using Aida.Platform.People;
using Aida.Platform.Records;
using Aida.Platform.Roles;
using Aida.Platform.Sealing;
using Xunit;

namespace Aida.Arms.Health.Tests.Desk;

public sealed class HealthDeskTests : IDisposable
{
    private readonly TestDatabase _db;
    private readonly AuditLog _audit;
    private readonly RoleCatalog _roles;
    private readonly UserStore _users;
    private readonly EncounterTemplate _template;
    private readonly HealthDesk _desk;
    private readonly ManualTime _time;
    private readonly MachineKey _key;
    private readonly UserAccount _admin;
    private readonly UserAccount _p1;
    private readonly UserAccount _p2;
    private readonly UserAccount _rec;
    private readonly long _personComplete;
    private readonly long _personIncomplete;

    public HealthDeskTests()
    {
        _db = new TestDatabase();
        _time = new ManualTime();
        _audit = new AuditLog(_db.Database, _time, HealthDeclarations.AuditKinds);

        var repoRoot = FindRepoRoot();
        _roles = RoleCatalog.Load(Path.Combine(repoRoot, "packs", "platform", "roles.yaml"), [.. HealthDeclarations.Permissions, "agenda.manage", "agenda.block"]);
        _users = new UserStore(_db.Database, _audit, _roles, new PasswordHasher(10), _time);
        _template = EncounterTemplate.Load(Path.Combine(repoRoot, "packs", "health", "encounter.yaml"));
        var manifest = HealthManifest.Load(Path.Combine(repoRoot, "packs", "health", "arm.yaml"));

        _admin = _users.CreateFirstAdministrator("admin", "Admin", "Admin1234!", "127.0.0.1");
        _p1 = CreateWithOwnPassword("prof1", "Dr. Uno", "profesional", "contrasena1");
        _p2 = CreateWithOwnPassword("prof2", "Dr. Dos", "profesional", "contrasena2");
        _rec = CreateWithOwnPassword("rec1", "Recepcionista", "recepcion", "contrasenarec");
        _users.SetRegistration(_admin.Id, "127.0.0.1", _p1.Id, "RM-1001");
        _users.SetRegistration(_admin.Id, "127.0.0.1", _p2.Id, "RM-2002");

        var keyPath = Path.Combine(_db.DirectoryPath, "machine.key");
        _key = MachineKey.OpenOrCreate(keyPath, new DevelopmentKeyProtector());
        _desk = new HealthDesk(_db.Database, _audit, _roles, _users, _template, manifest.Actions, Reversibility.Reversible, _key, _time);

        using var conn = _db.Database.Open();
        using var tx = conn.BeginTransaction();
        var people = new PersonStore(conn, tx, new Sealer(_key), PersonKeys.From(_key));
        _personComplete = people.Add("Persona Completa", "3001112233").Id;
        people.UpdateDetails(_personComplete, new PersonDetails("CC", "12345678", new DateOnly(1990, 1, 1), "F", "Docente", "Calle 10 # 20-30", "Particular"));
        _personIncomplete = people.Add("Persona Incompleta", "3004445566").Id;
        tx.Commit();
    }

    private UserAccount CreateWithOwnPassword(string userName, string displayName, string roleId, string password)
    {
        var temp = $"temp-{password}";
        var created = _users.Create(_admin.Id, "127.0.0.1", userName, displayName, roleId, temp);
        return _users.ChangeOwnPassword(created.Id, "127.0.0.1", temp, password);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Aida.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("No se encontró la raíz del repositorio.");
    }

    public void Dispose() => _db.Dispose();

    private static string Value(EncounterView view, string key) =>
        view.Entries.SelectMany(entry => entry.Values).First(pair => pair.Key == key).Value;

    private static Dictionary<string, string> CoreFields(params (string Key, string Value)[] extra)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["motivo_consulta"] = "Control",
            ["agudeza_sin_correccion-right"] = "20/20",
            ["agudeza_sin_correccion-left"] = "20/20",
            ["diagnostico"] = "Ojo sano",
            ["conducta"] = "Control anual",
        };
        foreach (var (key, value) in extra)
        {
            fields[key] = value;
        }

        return fields;
    }

    private Dictionary<string, string> ReasonsFor(UserAccount user, long recordId, string defaultCode = "no_aplica",
        params (string Key, string Code)[] overrides)
    {
        var view = _desk.Open(user, "ws1", recordId)!;
        var map = view.Gaps
            .Where(gap => gap.ReasonAllowed)
            .ToDictionary(gap => gap.Key, _ => defaultCode, StringComparer.Ordinal);
        foreach (var (key, code) in overrides)
        {
            map[key] = code;
        }

        return map;
    }

    private ToolResult SaveCoreAndSign(UserAccount user, string workstation, long recordId, string password,
        params (string Key, string Value)[] extraFields)
    {
        Assert.Equal(ToolStatus.Done, _desk.Save(user, workstation, recordId, CoreFields(extraFields)).Status);
        var reasons = ReasonsFor(user, recordId);
        return _desk.Sign(user, workstation, recordId, password, reasons);
    }

    [Fact]
    public void P1_crea_guarda_y_firma_con_su_contrasena()
    {
        var cRes = _desk.Create(_p1, "ws1", _personComplete, null);
        Assert.Equal(ToolStatus.Done, cRes.Status);
        var recordId = long.Parse(cRes.Data["record"]);

        var sRes = _desk.Save(_p1, "ws1", recordId, CoreFields(("motivo_consulta", "Fiebre alta")));
        Assert.Equal(ToolStatus.Done, sRes.Status);

        var reasons = ReasonsFor(_p1, recordId, "no_aplica", ("enfermedad_actual", "no_realizado"));
        var signRes = _desk.Sign(_p1, "ws1", recordId, "contrasena1", reasons);
        Assert.Equal(ToolStatus.Done, signRes.Status);

        var view = _desk.Open(_p1, "ws1", recordId);
        Assert.NotNull(view);
        Assert.Equal(RecordStatus.Signed, view.Status);
        Assert.NotNull(view.ContentHash);
        Assert.Empty(view.Gaps);
        Assert.False(view.CanEdit);
        Assert.Equal("Fiebre alta", Value(view, "motivo_consulta"));
        Assert.Equal("No se realizó (criterio clínico)", Value(view, "enfermedad_actual"));
    }

    [Fact]
    public void P1_firma_con_contrasena_equivocada_da_bad_password_y_sigue_borrador()
    {
        var cRes = _desk.Create(_p1, "ws1", _personComplete, null);
        var recordId = long.Parse(cRes.Data["record"]);
        var eventsBefore = _desk.EventLines().Count;

        var res = _desk.Sign(_p1, "ws1", recordId, "pass_incorrecta");
        Assert.Equal(ToolStatus.Rejected, res.Status);
        Assert.Equal("bad_password", res.Reason);
        Assert.Equal(eventsBefore, _desk.EventLines().Count);

        var view = _desk.Open(_p1, "ws1", recordId);
        Assert.NotNull(view);
        Assert.Equal(RecordStatus.Draft, view.Status);
    }

    [Fact]
    public void Cinco_contrasenas_equivocadas_da_wait()
    {
        var recordId = long.Parse(_desk.Create(_p1, "ws1", _personComplete, null).Data["record"]);
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal("bad_password", _desk.Sign(_p1, "ws1", recordId, "contrasenamala").Reason);
        }

        var r5 = _desk.Sign(_p1, "ws1", recordId, "contrasenamala");
        Assert.Equal("wait", r5.Reason);
    }

    [Fact]
    public void P2_abre_borrador_de_p1_da_null_y_List_muestra_Mine_false()
    {
        var recordId = long.Parse(_desk.Create(_p1, "ws1", _personComplete, null).Data["record"]);
        Assert.Null(_desk.Open(_p2, "ws1", recordId));

        var list = _desk.List(_p2, "ws1", _personComplete);
        Assert.NotNull(list);
        var line = Assert.Single(list.Lines);
        Assert.False(line.Mine);
    }

    [Fact]
    public void P2_guarda_o_firma_borrador_de_p1_da_not_author()
    {
        var recordId = long.Parse(_desk.Create(_p1, "ws1", _personComplete, null).Data["record"]);
        var sRes = _desk.Save(_p2, "ws1", recordId, new Dictionary<string, string> { ["motivo_consulta"] = "X" });
        Assert.Equal("not_author", sRes.Reason);

        var fRes = _desk.Sign(_p2, "ws1", recordId, "contrasena2");
        Assert.Equal("not_author", fRes.Reason);
    }

    [Fact]
    public void Recepcionista_hace_List_Open_Create_Sign_da_null_o_forbidden()
    {
        var recordId = long.Parse(_desk.Create(_p1, "ws1", _personComplete, null).Data["record"]);
        Assert.Null(_desk.List(_rec, "ws1", _personComplete));
        Assert.Null(_desk.Open(_rec, "ws1", recordId));
        Assert.Equal("forbidden", _desk.Create(_rec, "ws1", _personComplete, null).Reason);
        Assert.Equal("forbidden", _desk.Save(_rec, "ws1", recordId, new Dictionary<string, string>()).Reason);
        Assert.Equal("forbidden", _desk.Sign(_rec, "ws1", recordId, "contrasenarec").Reason);
    }

    [Fact]
    public void Create_con_persona_sin_documento_da_incomplete_person()
    {
        var res = _desk.Create(_p1, "ws1", _personIncomplete, null);
        Assert.Equal(ToolStatus.Rejected, res.Status);
        Assert.Equal("incomplete_person", res.Reason);
    }

    [Fact]
    public void Save_no_deja_texto_en_los_hechos_de_la_puerta()
    {
        var recordId = long.Parse(_desk.Create(_p1, "ws1", _personComplete, null).Data["record"]);
        const string secreto = "DiagnosticoSuperPrivado999";
        _desk.Save(_p1, "ws1", recordId, new Dictionary<string, string> { ["motivo_consulta"] = secreto });

        var events = _desk.EventLines();
        Assert.Contains(events, e => e.Contains("fields_digest"));
        Assert.DoesNotContain(events, e => e.Contains(secreto));
    }

    [Fact]
    public void List_y_Open_dejan_records_listed_y_record_viewed_en_auditoria_sin_contenido()
    {
        var recordId = long.Parse(_desk.Create(_p1, "ws1", _personComplete, null).Data["record"]);
        const string secreto = "TextoOcultoAuditoria";
        _desk.Save(_p1, "ws1", recordId, new Dictionary<string, string> { ["motivo_consulta"] = secreto });

        _desk.List(_p1, "ws1", _personComplete);
        _desk.Open(_p1, "ws1", recordId);

        var auditLines = _audit.Lines();
        Assert.Contains(auditLines, l => l.Contains("\"kind\": \"records_listed\"") && l.Contains(_personComplete.ToString()));
        Assert.Contains(auditLines, l => l.Contains("\"kind\": \"record_viewed\"") && l.Contains(recordId.ToString()));
        Assert.DoesNotContain(auditLines, l => l.Contains(secreto));
    }

    [Fact]
    public void Firmar_emite_requested_authorized_y_completed()
    {
        var recordId = long.Parse(_desk.Create(_p1, "ws1", _personComplete, null).Data["record"]);
        Assert.Equal(ToolStatus.Done, SaveCoreAndSign(_p1, "ws1", recordId, "contrasena1").Status);

        var events = _desk.EventLines().ToList();
        var signReqIndex = events.FindLastIndex(e => e.Contains("action_requested") && e.Contains("firmar_atencion"));
        var authIndex = events.FindLastIndex(e => e.Contains("action_authorized") && e.Contains(_p1.Actor.Id));
        var compIndex = events.FindLastIndex(e => e.Contains("action_completed") && e.Contains("firmar_atencion"));

        Assert.True(signReqIndex >= 0 && authIndex > signReqIndex && compIndex > authIndex);
        Assert.Contains("reasons_digest", events[signReqIndex]);
        Assert.DoesNotContain("no_aplica", events[signReqIndex]);
        Assert.DoesNotContain("enfermedad_actual", events[signReqIndex]);
    }

    [Fact]
    public void CanRead_CanRecord_CanSign_verifican_permisos()
    {
        Assert.True(_desk.CanRead(_p1));
        Assert.True(_desk.CanRecord(_p1));
        Assert.True(_desk.CanSign(_p1));
        Assert.False(_desk.CanRead(_rec));
        Assert.False(_desk.CanRecord(_rec));
        Assert.False(_desk.CanSign(_rec));
    }

    [Fact]
    public void Profesional_sin_registro_firma_con_contrasena_equivocada_da_missing_registration_sin_gastar_intento()
    {
        var sinReg = _users.Create(_admin.Id, "127.0.0.1", "prof3", "Dr. Tres", "profesional", "contrasena3");
        var recordId = long.Parse(_desk.Create(sinReg, "ws1", _personComplete, null).Data["record"]);
        var eventsBefore = _desk.EventLines().Count;
        var attemptsBefore = _users.AttemptsLeft("prof3");

        var res = _desk.Sign(sinReg, "ws1", recordId, "contrasena_equivocada");
        Assert.Equal(ToolStatus.Rejected, res.Status);
        Assert.Equal("missing_registration", res.Reason);
        Assert.Equal(eventsBefore, _desk.EventLines().Count);
        Assert.Equal(attemptsBefore, _users.AttemptsLeft("prof3"));

        // Tampoco gasta intento ni emite hechos al intentar añadir nota
        var signedId = long.Parse(_desk.Create(_p1, "ws1", _personComplete, null).Data["record"]);
        Assert.Equal(ToolStatus.Done, SaveCoreAndSign(_p1, "ws1", signedId, "contrasena1").Status);
        var eventsBeforeNote = _desk.EventLines().Count;

        var noteRes = _desk.AddNote(sinReg, "ws1", signedId, "Aclaración", "Motivo", "contrasena_equivocada");
        Assert.Equal(ToolStatus.Rejected, noteRes.Status);
        Assert.Equal("missing_registration", noteRes.Reason);
        Assert.Equal(eventsBeforeNote, _desk.EventLines().Count);
        Assert.Equal(attemptsBefore, _users.AttemptsLeft("prof3"));
    }

    [Fact]
    public void Registro_anotado_despues_de_crear_sesion_permite_firmar_con_objeto_viejo()
    {
        var oldSession = CreateWithOwnPassword("prof4", "Dr. Cuatro", "profesional", "contrasena4");
        Assert.Null(oldSession.ProfessionalRegistration);

        _users.SetRegistration(_admin.Id, "127.0.0.1", oldSession.Id, "RM-NUEVO-44");
        var recordId = long.Parse(_desk.Create(oldSession, "ws1", _personComplete, null).Data["record"]);

        var signRes = SaveCoreAndSign(oldSession, "ws1", recordId, "contrasena4");
        Assert.Equal(ToolStatus.Done, signRes.Status);

        var view = _desk.Open(oldSession, "ws1", recordId);
        Assert.NotNull(view);
        Assert.Equal("RM-NUEVO-44", view.SignerRegistration);
    }

    [Fact]
    public void Tras_firmar_cambiar_direccion_y_registro_conserva_lo_firmado_y_actualiza_borrador_nuevo()
    {
        var signedId = long.Parse(_desk.Create(_p1, "ws1", _personComplete, null).Data["record"]);
        Assert.Equal(ToolStatus.Done, SaveCoreAndSign(_p1, "ws1", signedId, "contrasena1").Status);

        using (var conn = _db.Database.Open())
        using (var tx = conn.BeginTransaction())
        {
            var people = new PersonStore(conn, tx, new Sealer(_key), PersonKeys.From(_key));
            people.UpdateDetails(_personComplete, new PersonDetails("CC", "12345678", new DateOnly(1990, 1, 1), "F", "Docente", "Avenida Nueva 999", "Particular"));
            tx.Commit();
        }

        _users.SetRegistration(_admin.Id, "127.0.0.1", _p1.Id, "RM-CAMBIADO-99");

        var signedView = _desk.Open(_p1, "ws1", signedId);
        Assert.NotNull(signedView);
        Assert.Equal("Calle 10 # 20-30", signedView.Identity.Address);
        Assert.Equal("RM-1001", signedView.SignerRegistration);

        var newDraftId = long.Parse(_desk.Create(_p1, "ws1", _personComplete, null).Data["record"]);
        var draftView = _desk.Open(_p1, "ws1", newDraftId);
        Assert.NotNull(draftView);
        Assert.Equal("Avenida Nueva 999", draftView.Identity.Address);
        Assert.Null(draftView.SignerRegistration);
    }

    [Fact]
    public void Documento_firmado_sin_copia_toma_la_identidad_de_la_persona()
    {
        long legacyId;
        using (var conn = _db.Database.Open())
        using (var tx = conn.BeginTransaction())
        {
            var records = new RecordStore(conn, tx, new Sealer(_key));
            legacyId = records.CreateDraft(HealthDeclarations.RecordKind, _personComplete, _p1.Actor.Id, null, _time.Now);
            records.SaveDraft(legacyId, new Dictionary<string, string> { ["motivo_consulta"] = "Consulta previa N016" }, _time.Now);
            records.Sign(legacyId, "ws-legacy", _time.Now);
            tx.Commit();
        }

        var view = _desk.Open(_p1, "ws1", legacyId);
        Assert.NotNull(view);
        Assert.Equal(RecordStatus.Signed, view.Status);
        Assert.Equal("Persona Completa", view.PersonName);
        Assert.Equal("Persona Completa", view.Identity.Name);
        Assert.Equal("3001112233", view.Identity.Phone);
        Assert.Equal("CC", view.Identity.DocumentType);
        Assert.Equal("12345678", view.Identity.DocumentNumber);
        Assert.Equal(new DateOnly(1990, 1, 1), view.Identity.BirthDate);
        Assert.Equal("F", view.Identity.Sex);
        Assert.Equal("Docente", view.Identity.Occupation);
        Assert.Equal("Calle 10 # 20-30", view.Identity.Address);
        Assert.Equal("Particular", view.Identity.Payer);
        Assert.Null(view.SignerRegistration);
    }

    [Fact]
    public void Firmado_con_observaciones_vacio_omite_el_apartado_y_conserva_obligatorios_con_su_motivo()
    {
        var recordId = long.Parse(_desk.Create(_p1, "ws1", _personComplete, null).Data["record"]);
        Assert.Equal(ToolStatus.Done, _desk.Save(_p1, "ws1", recordId, CoreFields(("observaciones", "   "))).Status);

        var draftView = _desk.Open(_p1, "ws1", recordId);
        Assert.NotNull(draftView);
        Assert.Contains(draftView.Entries, e => e.Section.Id == "observaciones");

        var reasons = ReasonsFor(_p1, recordId, "no_aplica", ("enfermedad_actual", "no_realizado"));
        Assert.Equal(ToolStatus.Done, _desk.Sign(_p1, "ws1", recordId, "contrasena1", reasons).Status);

        var signedView = _desk.Open(_p1, "ws1", recordId);
        Assert.NotNull(signedView);
        Assert.DoesNotContain(signedView.Entries, e => e.Section.Id == "observaciones");
        Assert.Equal("Control", Value(signedView, "motivo_consulta"));
        Assert.Equal("No se realizó (criterio clínico)", Value(signedView, "enfermedad_actual"));
        Assert.Equal("No aplica", Value(signedView, "antecedentes_personales"));
        Assert.Equal("No aplica", Value(signedView, "biomicroscopia-right"));
        Assert.Equal("Ojo sano", Value(signedView, "diagnostico"));
        Assert.Equal("Control anual", Value(signedView, "conducta"));

        // Si observaciones sí tiene texto, aparece en lo firmado
        var recordWithObs = long.Parse(_desk.Create(_p1, "ws1", _personComplete, null).Data["record"]);
        Assert.Equal(ToolStatus.Done, SaveCoreAndSign(_p1, "ws1", recordWithObs, "contrasena1", ("observaciones", "Revisar en un mes")).Status);
        var signedWithObs = _desk.Open(_p1, "ws1", recordWithObs);
        Assert.NotNull(signedWithObs);
        Assert.Equal("Revisar en un mes", Value(signedWithObs, "observaciones"));
    }

    [Fact]
    public void La_nota_de_p2_lleva_su_registro_en_AuthorRegistration()
    {
        var recordId = long.Parse(_desk.Create(_p1, "ws1", _personComplete, null).Data["record"]);
        Assert.Equal(ToolStatus.Done, SaveCoreAndSign(_p1, "ws1", recordId, "contrasena1").Status);

        var noteRes = _desk.AddNote(_p2, "ws2", recordId, "Se corrige dosis", "Fe de erratas", "contrasena2");
        Assert.Equal(ToolStatus.Done, noteRes.Status);

        var view = _desk.Open(_p1, "ws1", recordId);
        Assert.NotNull(view);
        var note = Assert.Single(view.Notes);
        Assert.Equal("RM-2002", note.AuthorRegistration);
    }

    // ---- N019: examen de oftalmología en el mostrador (§B.2) ----

    [Fact]
    public void Crear_con_rol_solo_record_y_sin_read_no_copia_de_la_anterior()
    {
        // 1. El profesional crea y firma una atención con antecedentes (carry=true)
        const string secreto = "Glaucoma cronico confidencial";
        var signedId = long.Parse(_desk.Create(_p1, "ws1", _personComplete, null).Data["record"]);
        Assert.Equal(ToolStatus.Done, SaveCoreAndSign(_p1, "ws1", signedId, "contrasena1", ("antecedentes_personales", secreto)).Status);

        // 2. Rol de test con health.record pero SIN health.read (N019, D4 / M5)
        var rolesPath = Path.Combine(_db.DirectoryPath, "roles-sin-read.yaml");
        File.WriteAllText(rolesPath, """
            roles:
              - id: administracion
                label: "Administración"
                permissions: [users.manage]
              - id: solo_escritura
                label: "Solo escritura"
                permissions: [health.record]
            """);
        var customRoles = RoleCatalog.Load(rolesPath, [.. HealthDeclarations.Permissions, "users.manage"]);
        var repoRoot = FindRepoRoot();
        var manifest = HealthManifest.Load(Path.Combine(repoRoot, "packs", "health", "arm.yaml"));
        var customDesk = new HealthDesk(_db.Database, _audit, customRoles, _users, _template, manifest.Actions, Reversibility.Reversible, _key, _time);

        var writerOnly = new UserAccount(99, "writer1", "Auxiliar", "solo_escritura", true, null);
        Assert.True(customDesk.CanRecord(writerOnly));
        Assert.False(customDesk.CanRead(writerOnly));

        var created = customDesk.Create(writerOnly, "ws2", _personComplete, null);
        Assert.Equal(ToolStatus.Done, created.Status);
        Assert.False(created.Data.ContainsKey("carried_from"));

        var newId = long.Parse(created.Data["record"]);
        using var conn = _db.Database.Open();
        using var tx = conn.BeginTransaction();
        var stored = new RecordStore(conn, tx, new Sealer(_key)).Open(newId)!;
        Assert.Empty(stored.Fields);
        Assert.DoesNotContain(secreto, stored.Fields.Values);
    }

    [Fact]
    public void Crear_con_firmada_anterior_deja_carried_from_en_auditoria_y_sin_texto_en_la_puerta()
    {
        const string antecedentePrivado = "AntecedentePrivadoCarry777";
        var signedId = long.Parse(_desk.Create(_p1, "ws1", _personComplete, null).Data["record"]);
        Assert.Equal(ToolStatus.Done, SaveCoreAndSign(_p1, "ws1", signedId, "contrasena1", ("antecedentes_personales", antecedentePrivado)).Status);

        _time.Advance(TimeSpan.FromDays(7));
        var created = _desk.Create(_p1, "ws1", _personComplete, "agenda:10");
        Assert.Equal(ToolStatus.Done, created.Status);
        var draftId = long.Parse(created.Data["record"]);
        Assert.Equal(signedId.ToString(), created.Data["carried_from"]);

        // Auditoría health_changed lleva carried_from y ningún texto clínico
        var auditLines = _audit.Lines();
        Assert.Contains(auditLines, l =>
        {
            using var doc = JsonDocument.Parse(l);
            var root = doc.RootElement;
            if (root.GetProperty("kind").GetString() != "health_changed"
                || !root.TryGetProperty("data", out var dataProp)
                || dataProp.GetString() is not { } dataJson)
            {
                return false;
            }

            using var dataDoc = JsonDocument.Parse(dataJson);
            var data = dataDoc.RootElement;
            return data.TryGetProperty("action", out var act) && act.GetString() == "crear_atencion"
                && data.TryGetProperty("record", out var rec) && rec.GetString() == draftId.ToString()
                && data.TryGetProperty("carried_from", out var cf) && cf.GetString() == signedId.ToString();
        });
        Assert.DoesNotContain(auditLines, l => l.Contains(antecedentePrivado));

        // La puerta de crear_atencion lleva carry=yes y nunca el texto copiado
        var events = _desk.EventLines();
        Assert.Contains(events, e => e.Contains("crear_atencion") && e.Contains("\"carry\"") && e.Contains("\"yes\""));
        Assert.DoesNotContain(events, e => e.Contains(antecedentePrivado));

        // CarriedFrom aparece tanto en el borrador como tras firmar
        var draftView = _desk.Open(_p1, "ws1", draftId);
        Assert.NotNull(draftView);
        Assert.Equal(signedId, draftView.CarriedFrom);
        Assert.Equal(antecedentePrivado, Value(draftView, "antecedentes_personales"));

        Assert.Equal(ToolStatus.Done, SaveCoreAndSign(_p1, "ws1", draftId, "contrasena1").Status);
        var signedView = _desk.Open(_p1, "ws1", draftId);
        Assert.NotNull(signedView);
        Assert.Equal(signedId, signedView.CarriedFrom);
        Assert.Equal(antecedentePrivado, Value(signedView, "antecedentes_personales"));
    }

    [Fact]
    public void Atencion_firmada_con_plantilla_1_muestra_vigentes_y_despues_los_tres_retirados()
    {
        long legacyId;
        using (var conn = _db.Database.Open())
        using (var tx = conn.BeginTransaction())
        {
            var records = new RecordStore(conn, tx, new Sealer(_key));
            legacyId = records.CreateDraft(HealthDeclarations.RecordKind, _personComplete, _p1.Actor.Id, null, _time.Now);
            records.SaveDraft(legacyId, new Dictionary<string, string>
            {
                ["motivo_consulta"] = "Visión borrosa",
                ["enfermedad_actual"] = "Desde hace tres días",
                ["antecedentes"] = "Sin antecedentes relevantes",
                ["examen"] = "Segmento anterior sin alteraciones",
                ["diagnostico"] = "Miopía",
                ["plan"] = "Corrección óptica",
            }, _time.Now);
            records.Sign(legacyId, "ws-legacy", _time.Now);
            tx.Commit();
        }

        var view = _desk.Open(_p1, "ws1", legacyId);
        Assert.NotNull(view);
        Assert.Null(view.CarriedFrom);

        // Primero vigentes, después los tres retirados
        var retired = view.Entries.Where(entry => entry.Retired).ToList();
        Assert.Equal(3, retired.Count);
        Assert.Equal(["antecedentes", "examen", "plan"], retired.Select(entry => entry.Section.Id));
        Assert.Equal(["Antecedentes", "Examen oftalmológico", "Plan y conducta"], retired.Select(entry => entry.Section.Label));
        Assert.Equal("Sin antecedentes relevantes", retired[0].Values[0].Value);
        Assert.Equal("Segmento anterior sin alteraciones", retired[1].Values[0].Value);
        Assert.Equal("Corrección óptica", retired[2].Values[0].Value);

        // Los retirados van después de todos los vigentes
        var lastCurrentIndex = view.Entries.ToList().FindLastIndex(entry => !entry.Retired);
        var firstRetiredIndex = view.Entries.ToList().FindIndex(entry => entry.Retired);
        Assert.True(lastCurrentIndex >= 0 && firstRetiredIndex > lastCurrentIndex);

        // Los vigentes con texto están presentes
        Assert.Equal("Visión borrosa", Value(view, "motivo_consulta"));
        Assert.Equal("Miopía", Value(view, "diagnostico"));
    }

    [Fact]
    public void Borrador_con_agudeza_a_medias_la_incluye_en_Gaps_hasta_completar_ambos_ojos()
    {
        var draftId = long.Parse(_desk.Create(_p1, "ws1", _personComplete, null).Data["record"]);

        Assert.Equal(ToolStatus.Done, _desk.Save(_p1, "ws1", draftId, new Dictionary<string, string>
        {
            ["agudeza_sin_correccion-right"] = "20/20",
        }).Status);

        var partialView = _desk.Open(_p1, "ws1", draftId);
        Assert.NotNull(partialView);
        var gap = Assert.Single(partialView.Gaps, item => item.Section.Id == "agudeza_sin_correccion");
        Assert.Equal("agudeza_sin_correccion-left", gap.Key);
        Assert.False(gap.ReasonAllowed);

        Assert.Equal(ToolStatus.Done, _desk.Save(_p1, "ws1", draftId, new Dictionary<string, string>
        {
            ["agudeza_sin_correccion-left"] = "20/25",
        }).Status);

        var fullAcuityView = _desk.Open(_p1, "ws1", draftId);
        Assert.NotNull(fullAcuityView);
        Assert.DoesNotContain(fullAcuityView.Gaps, item => item.Section.Id == "agudeza_sin_correccion");
    }
}
