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

public sealed class TemporaryPasswordSigningTests : IDisposable
{
    private readonly TestDatabase _db = new();
    private readonly AuditLog _audit;
    private readonly UserStore _users;
    private readonly HealthDesk _desk;
    private readonly ManualTime _time = new();
    private readonly UserAccount _admin;
    private readonly long _personId;

    public TemporaryPasswordSigningTests()
    {
        var repoRoot = FindRepoRoot();
        _audit = new AuditLog(_db.Database, _time, HealthDeclarations.AuditKinds);
        var roles = RoleCatalog.Load(Path.Combine(repoRoot, "packs", "platform", "roles.yaml"), [.. HealthDeclarations.Permissions, "agenda.manage", "agenda.block"]);
        _users = new UserStore(_db.Database, _audit, roles, new PasswordHasher(10), _time);
        var template = EncounterTemplate.Load(Path.Combine(repoRoot, "packs", "health", "encounter.yaml"));
        var manifest = HealthManifest.Load(Path.Combine(repoRoot, "packs", "health", "arm.yaml"));

        _admin = _users.CreateFirstAdministrator("admin", "Admin", "Admin1234!", "127.0.0.1");

        var keyPath = Path.Combine(_db.DirectoryPath, "machine.key");
        var key = MachineKey.OpenOrCreate(keyPath, new DevelopmentKeyProtector());
        _desk = new HealthDesk(_db.Database, _audit, roles, _users, template, manifest.Actions, Reversibility.Reversible, key, _time);

        using var conn = _db.Database.Open();
        using var tx = conn.BeginTransaction();
        var people = new PersonStore(conn, tx, new Sealer(key), PersonKeys.From(key));
        _personId = people.Add("Paciente Firma", "3001112233").Id;
        people.UpdateDetails(_personId, new PersonDetails("CC", "12345678", new DateOnly(1990, 1, 1), "F", "Docente", "Calle 10 # 20-30", "Particular"));
        tx.Commit();
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Contrasena_temporal_con_registro_rechaza_Sign_y_AddNote_con_temporary_password_sin_gastar_intento_y_tras_cambiarla_firma()
    {
        // Profesional con contraseña temporal y registro profesional
        var prof = _users.Create(_admin.Id, "127.0.0.1", "prof_temp", "Dra. Temporal", "profesional", "Temporal123!");
        _users.SetRegistration(_admin.Id, "127.0.0.1", prof.Id, "RM-5555");

        var recordId = long.Parse(_desk.Create(prof, "ws1", _personId, null).Data["record"]);
        Assert.Equal(ToolStatus.Done, _desk.Save(prof, "ws1", recordId, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["motivo_consulta"] = "Control",
            ["agudeza_sin_correccion-right"] = "20/20",
            ["agudeza_sin_correccion-left"] = "20/20",
            ["diagnostico"] = "Ojo sano",
            ["conducta"] = "Control anual",
        }).Status);
        var reasons = _desk.Open(prof, "ws1", recordId)!.Gaps
            .Where(g => g.ReasonAllowed)
            .ToDictionary(g => g.Key, _ => "no_aplica", StringComparer.Ordinal);

        var attemptsBefore = _users.AttemptsLeft("prof_temp");
        var eventsBefore = _desk.EventLines().Count;

        // Sign con contraseña temporal (incluso equivocada) -> temporary_password, sin gastar intento, sigue borrador
        var signRejected = _desk.Sign(prof, "ws1", recordId, "clave_cualquiera", reasons);
        Assert.Equal(ToolStatus.Rejected, signRejected.Status);
        Assert.Equal("temporary_password", signRejected.Reason);
        Assert.Equal(attemptsBefore, _users.AttemptsLeft("prof_temp"));
        Assert.Equal(eventsBefore, _desk.EventLines().Count);
        Assert.Equal(RecordStatus.Draft, _desk.Open(prof, "ws1", recordId)!.Status);

        // También falla con la contraseña temporal correcta
        var signRejectedCorrect = _desk.Sign(prof, "ws1", recordId, "Temporal123!", reasons);
        Assert.Equal(ToolStatus.Rejected, signRejectedCorrect.Status);
        Assert.Equal("temporary_password", signRejectedCorrect.Reason);
        Assert.Equal(attemptsBefore, _users.AttemptsLeft("prof_temp"));
        Assert.Equal(RecordStatus.Draft, _desk.Open(prof, "ws1", recordId)!.Status);

        // Cambia la contraseña a propia -> ahora firma
        var own = _users.ChangeOwnPassword(prof.Id, "127.0.0.1", "Temporal123!", "PropiaSegura1!");
        var signed = _desk.Sign(own, "ws1", recordId, "PropiaSegura1!", reasons);
        Assert.Equal(ToolStatus.Done, signed.Status);
        Assert.Equal(RecordStatus.Signed, _desk.Open(own, "ws1", recordId)!.Status);

        // Otro profesional con contraseña temporal y registro intenta añadir nota -> temporary_password, sin gastar intento ni nota
        var prof2 = _users.Create(_admin.Id, "127.0.0.1", "prof_temp2", "Dr. Temporal Dos", "profesional", "Temporal456!");
        _users.SetRegistration(_admin.Id, "127.0.0.1", prof2.Id, "RM-6666");
        var attempts2Before = _users.AttemptsLeft("prof_temp2");
        var eventsBeforeNote = _desk.EventLines().Count;

        var noteRejected = _desk.AddNote(prof2, "ws2", recordId, "Aclaración", "Motivo", "equivocada");
        Assert.Equal(ToolStatus.Rejected, noteRejected.Status);
        Assert.Equal("temporary_password", noteRejected.Reason);
        Assert.Equal(attempts2Before, _users.AttemptsLeft("prof_temp2"));
        Assert.Equal(eventsBeforeNote, _desk.EventLines().Count);
        Assert.Empty(_desk.Open(own, "ws1", recordId)!.Notes);

        // Al cambiarla por una propia, sí añade la nota
        var own2 = _users.ChangeOwnPassword(prof2.Id, "127.0.0.1", "Temporal456!", "PropiaSegura2!");
        var noteDone = _desk.AddNote(own2, "ws2", recordId, "Aclaración", "Motivo", "PropiaSegura2!");
        Assert.Equal(ToolStatus.Done, noteDone.Status);
        Assert.Single(_desk.Open(own, "ws1", recordId)!.Notes);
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
