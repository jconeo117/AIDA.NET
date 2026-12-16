using Aida.Arms.Health.Desk;
using Aida.Arms.Health.Setup;
using Aida.Engine.Actions;
using Aida.Engine.Ontology;
using Aida.Platform.Audit;
using Aida.Platform.Identity;
using Aida.Platform.Keys;
using Aida.Platform.People;
using Aida.Platform.Roles;
using Aida.Platform.Sealing;
using Xunit;

namespace Aida.Arms.Health.Tests.Desk;

public sealed class HealthDeskNoteTests : IDisposable
{
    private readonly TestDatabase _db = new();
    private readonly AuditLog _audit;
    private readonly HealthDesk _desk;
    private readonly ManualTime _time = new();
    private readonly UserAccount _p1;
    private readonly UserAccount _p2;
    private readonly UserAccount _rec;
    private readonly long _personId;

    public HealthDeskNoteTests()
    {
        var repoRoot = FindRepoRoot();
        _audit = new AuditLog(_db.Database, _time, HealthDeclarations.AuditKinds);
        var roles = RoleCatalog.Load(Path.Combine(repoRoot, "packs", "platform", "roles.yaml"), [.. HealthDeclarations.Permissions, "agenda.manage", "agenda.block"]);
        var users = new UserStore(_db.Database, _audit, roles, new PasswordHasher(10), _time);
        var template = EncounterTemplate.Load(Path.Combine(repoRoot, "packs", "health", "encounter.yaml"));
        var manifest = HealthManifest.Load(Path.Combine(repoRoot, "packs", "health", "arm.yaml"));

        var admin = users.CreateFirstAdministrator("admin", "Admin", "Admin1234!", "127.0.0.1");
        _p1 = users.Create(admin.Id, "127.0.0.1", "prof1", "Dr. Uno", "profesional", "temp-contrasena1");
        _p1 = users.ChangeOwnPassword(_p1.Id, "127.0.0.1", "temp-contrasena1", "contrasena1");
        _p2 = users.Create(admin.Id, "127.0.0.1", "prof2", "Dr. Dos", "profesional", "temp-contrasena2");
        _p2 = users.ChangeOwnPassword(_p2.Id, "127.0.0.1", "temp-contrasena2", "contrasena2");
        _rec = users.Create(admin.Id, "127.0.0.1", "rec1", "Recepcionista", "recepcion", "temp-contrasenarec");
        _rec = users.ChangeOwnPassword(_rec.Id, "127.0.0.1", "temp-contrasenarec", "contrasenarec");
        users.SetRegistration(admin.Id, "127.0.0.1", _p1.Id, "RM-1001");
        users.SetRegistration(admin.Id, "127.0.0.1", _p2.Id, "RM-2002");

        var keyPath = Path.Combine(_db.DirectoryPath, "machine.key");
        var key = MachineKey.OpenOrCreate(keyPath, new DevelopmentKeyProtector());
        _desk = new HealthDesk(_db.Database, _audit, roles, users, template, manifest.Actions, Reversibility.Reversible, key, _time);

        using var conn = _db.Database.Open();
        using var tx = conn.BeginTransaction();
        var people = new PersonStore(conn, tx, new Sealer(key), PersonKeys.From(key));
        _personId = people.Add("Persona Completa", "3001112233").Id;
        people.UpdateDetails(_personId, new PersonDetails("CC", "12345678", new DateOnly(1990, 1, 1), "M", "Docente", "Calle 10 # 20-30", "Particular"));
        tx.Commit();
    }

    private long CreateAndSignByP1()
    {
        var recordId = long.Parse(_desk.Create(_p1, "ws1", _personId, null).Data["record"]);
        Assert.Equal(ToolStatus.Done, _desk.Save(_p1, "ws1", recordId, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["motivo_consulta"] = "Control",
            ["agudeza_sin_correccion-right"] = "20/20",
            ["agudeza_sin_correccion-left"] = "20/20",
            ["diagnostico"] = "Ojo sano",
            ["conducta"] = "Control anual",
        }).Status);
        var reasons = _desk.Open(_p1, "ws1", recordId)!.Gaps
            .ToDictionary(gap => gap.Key, _ => "no_aplica", StringComparer.Ordinal);
        Assert.Equal(ToolStatus.Done, _desk.Sign(_p1, "ws1", recordId, "contrasena1", reasons).Status);
        return recordId;
    }

    [Fact]
    public void P1_firma_y_p2_anade_nota_con_su_contrasena()
    {
        var recordId = CreateAndSignByP1();
        var res = _desk.AddNote(_p2, "ws2", recordId, "Se aclara dosis", "Fe de erratas", "contrasena2");
        Assert.Equal(ToolStatus.Done, res.Status);
        Assert.True(res.Data.ContainsKey("note"));

        var view = _desk.Open(_p1, "ws1", recordId);
        Assert.NotNull(view);
        var note = Assert.Single(view.Notes);
        Assert.Equal("Dr. Dos", note.AuthorName);
        Assert.Equal("Se aclara dosis", note.Text);
        Assert.Equal("Fe de erratas", note.Reason);
        Assert.Equal(64, note.ContentHash.Length);
    }

    [Fact]
    public void Nota_con_contrasena_equivocada_da_bad_password_sin_hechos_ni_nota()
    {
        var recordId = CreateAndSignByP1();
        var eventsBefore = _desk.EventLines().Count;

        var res = _desk.AddNote(_p2, "ws2", recordId, "Texto", "Motivo", "contrasena_mala");
        Assert.Equal(ToolStatus.Rejected, res.Status);
        Assert.Equal("bad_password", res.Reason);
        Assert.Equal(eventsBefore, _desk.EventLines().Count);

        var view = _desk.Open(_p1, "ws1", recordId);
        Assert.NotNull(view);
        Assert.Empty(view.Notes);
    }

    [Fact]
    public void Nota_sobre_borrador_da_not_signed()
    {
        var draftId = long.Parse(_desk.Create(_p1, "ws1", _personId, null).Data["record"]);
        var res = _desk.AddNote(_p1, "ws1", draftId, "Aclaración", "Motivo", "contrasena1");
        Assert.Equal(ToolStatus.Rejected, res.Status);
        Assert.Equal("not_signed", res.Reason);
    }

    [Fact]
    public void Nota_sin_motivo_o_sin_texto_da_missing_note()
    {
        var recordId = CreateAndSignByP1();
        var r1 = _desk.AddNote(_p1, "ws1", recordId, "Aclaración", "   ", "contrasena1");
        Assert.Equal("missing_note", r1.Reason);

        var r2 = _desk.AddNote(_p1, "ws1", recordId, "", "Motivo", "contrasena1");
        Assert.Equal("missing_note", r2.Reason);
    }

    [Fact]
    public void Recepcionista_anade_nota_da_forbidden()
    {
        var recordId = CreateAndSignByP1();
        var res = _desk.AddNote(_rec, "ws-rec", recordId, "Texto", "Motivo", "contrasenarec");
        Assert.Equal(ToolStatus.Rejected, res.Status);
        Assert.Equal("forbidden", res.Reason);
    }

    [Fact]
    public void Puerta_y_auditoria_no_exponen_texto_ni_motivo_de_la_nota()
    {
        var recordId = CreateAndSignByP1();
        const string textoSecreto = "TextoPrivadoNota12345";
        const string motivoSecreto = "MotivoPrivadoNota67890";

        var res = _desk.AddNote(_p2, "ws2", recordId, textoSecreto, motivoSecreto, "contrasena2");
        Assert.Equal(ToolStatus.Done, res.Status);
        var noteId = res.Data["note"];

        var events = _desk.EventLines().ToList();
        var reqIdx = events.FindLastIndex(e => e.Contains("action_requested") && e.Contains("aclarar_atencion"));
        var authIdx = events.FindLastIndex(e => e.Contains("action_authorized") && e.Contains(_p2.Actor.Id));
        var compIdx = events.FindLastIndex(e => e.Contains("action_completed") && e.Contains("aclarar_atencion"));

        Assert.True(reqIdx >= 0 && authIdx > reqIdx && compIdx > authIdx);
        Assert.Contains("note_digest", events[reqIdx]);
        Assert.DoesNotContain(events, e => e.Contains(textoSecreto) || e.Contains(motivoSecreto));

        var auditLines = _audit.Lines();
        Assert.Contains(auditLines, l => l.Contains("health_changed") && l.Contains("aclarar_atencion") && l.Contains(noteId));
        Assert.DoesNotContain(auditLines, l => l.Contains(textoSecreto) || l.Contains(motivoSecreto));
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Aida.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("No se encontró la raíz del repositorio.");
    }

    public void Dispose() => _db.Dispose();
}
