using System.Globalization;
using Aida.Arms.Health.Actions;
using Aida.Arms.Health.Setup;
using Aida.Engine.Actions;
using Aida.Engine.Ontology;
using Aida.Platform.Identity;
using Aida.Platform.Keys;
using Aida.Platform.People;
using Aida.Platform.Records;
using Aida.Platform.Sealing;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Aida.Arms.Health.Tests.Actions;

public sealed class HealthToolTests : IDisposable
{
    private readonly TestDatabase _db;
    private readonly SqliteConnection _conn;
    private readonly SqliteTransaction _tx;
    private readonly Sealer _sealer;
    private readonly PersonKeys _keys;
    private readonly EncounterTemplate _template;
    private readonly ManualTime _time;
    private readonly PersonStore _people;
    private readonly RecordStore _records;

    public HealthToolTests()
    {
        _db = new TestDatabase();
        _conn = _db.Database.Open();
        _tx = _conn.BeginTransaction();
        var keyPath = Path.Combine(_db.DirectoryPath, "machine.key");
        var key = MachineKey.OpenOrCreate(keyPath, new DevelopmentKeyProtector());
        _sealer = new Sealer(key);
        _keys = PersonKeys.From(key);
        _time = new ManualTime();

        var repoRoot = FindRepoRoot();
        _template = EncounterTemplate.Load(Path.Combine(repoRoot, "packs", "health", "encounter.yaml"));
        _people = new PersonStore(_conn, _tx, _sealer, _keys);
        _records = new RecordStore(_conn, _tx, _sealer);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Aida.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("No se encontró la raíz del repositorio.");
    }

    public void Dispose()
    {
        _tx.Dispose();
        _conn.Dispose();
        _db.Dispose();
    }

    private static readonly UserAccount _defaultSigner = new(1, "prof1", "Dr. Uno", "profesional", true, "RM-12345");

    private long CreateCompletePerson()
    {
        var p = _people.Add("Ana Lopez", "3001234567");
        _people.UpdateDetails(p.Id, new PersonDetails("CC", "12345678", new DateOnly(1990, 5, 20), "F", "Docente", "Calle 10 # 20-30", "Particular"));
        return p.Id;
    }

    private HealthTool CreateTool(IReadOnlyDictionary<string, string>? fields = null, string workstation = "test-ws", UserAccount? signer = null) =>
        new(_records, _people, _template, fields ?? new Dictionary<string, string>(), workstation, _time, signer ?? _defaultSigner);

    [Fact]
    public void Accion_desconocida_rechaza()
    {
        var tool = CreateTool();
        var res = tool.Execute(new ActionId("inexistente"), new Dictionary<string, string>());
        Assert.Equal(ToolStatus.Rejected, res.Status);
        Assert.Equal("unknown_action", res.Reason);
    }

    [Fact]
    public void Crear_atencion_rechaza_por_orden()
    {
        var tool = CreateTool();

        // 1. unknown_person: persona inexistente o id inválido
        var r1 = tool.Execute(new ActionId("crear_atencion"), new Dictionary<string, string> { ["person"] = "9999", ["by"] = "prof1" });
        Assert.Equal(ToolStatus.Rejected, r1.Status);
        Assert.Equal("unknown_person", r1.Reason);

        // 2. incomplete_person: persona sin detalles completos
        var incompletePerson = _people.Add("Sin Datos", "3009998877").Id;
        var r2 = tool.Execute(new ActionId("crear_atencion"), new Dictionary<string, string> { ["person"] = incompletePerson.ToString(), ["by"] = "prof1" });
        Assert.Equal(ToolStatus.Rejected, r2.Status);
        Assert.Equal("incomplete_person", r2.Reason);

        // 3. Éxito con persona completa
        var completePerson = CreateCompletePerson();
        var r3 = tool.Execute(new ActionId("crear_atencion"), new Dictionary<string, string>
        {
            ["person"] = completePerson.ToString(),
            ["by"] = "prof1",
            ["reference"] = "agenda:42",
        });
        Assert.Equal(ToolStatus.Done, r3.Status);
        var recordId = long.Parse(r3.Data["record"]);
        var created = _records.Open(recordId);
        Assert.NotNull(created);
        Assert.Equal("agenda:42", created.Summary.Reference);

        // 4. Éxito con reference en blanco guarda null
        var r4 = tool.Execute(new ActionId("crear_atencion"), new Dictionary<string, string>
        {
            ["person"] = completePerson.ToString(),
            ["by"] = "prof1",
            ["reference"] = "   ",
        });
        Assert.Equal(ToolStatus.Done, r4.Status);
        var created4 = _records.Open(long.Parse(r4.Data["record"]));
        Assert.NotNull(created4);
        Assert.Null(created4.Summary.Reference);
    }

    [Fact]
    public void Guardar_atencion_rechaza_por_orden()
    {
        var person = CreateCompletePerson();
        var recordId = _records.CreateDraft(HealthDeclarations.RecordKind, person, "prof1", null, _time.Now);
        var fields = new Dictionary<string, string> { ["motivo_consulta"] = "Dolor", ["plan"] = "Reposo" };
        var digest = RecordFields.Digest(fields);

        // 1. unknown_record
        var tool1 = CreateTool(fields);
        var r1 = tool1.Execute(new ActionId("guardar_atencion"), new Dictionary<string, string>
        {
            ["record"] = "9999",
            ["by"] = "prof1",
            ["fields_digest"] = digest,
        });
        Assert.Equal("unknown_record", r1.Reason);

        // 2. not_draft: lo firmamos primero para probar
        var signedId = _records.CreateDraft(HealthDeclarations.RecordKind, person, "prof1", null, _time.Now);
        _records.Sign(signedId, "ws", _time.Now);
        var r2 = tool1.Execute(new ActionId("guardar_atencion"), new Dictionary<string, string>
        {
            ["record"] = signedId.ToString(),
            ["by"] = "prof1",
            ["fields_digest"] = digest,
        });
        Assert.Equal("not_draft", r2.Reason);

        // 3. not_author
        var r3 = tool1.Execute(new ActionId("guardar_atencion"), new Dictionary<string, string>
        {
            ["record"] = recordId.ToString(),
            ["by"] = "otro_prof",
            ["fields_digest"] = digest,
        });
        Assert.Equal("not_author", r3.Reason);

        // 4. unknown_field (incluso si viene con un campo válido)
        var badFields = new Dictionary<string, string> { ["motivo_consulta"] = "ok", ["campo_inventado"] = "123" };
        var toolBad = CreateTool(badFields);
        var r4 = toolBad.Execute(new ActionId("guardar_atencion"), new Dictionary<string, string>
        {
            ["record"] = recordId.ToString(),
            ["by"] = "prof1",
            ["fields_digest"] = RecordFields.Digest(badFields),
        });
        Assert.Equal("unknown_field", r4.Reason);

        // 5. bad_digest
        var r5 = tool1.Execute(new ActionId("guardar_atencion"), new Dictionary<string, string>
        {
            ["record"] = recordId.ToString(),
            ["by"] = "prof1",
            ["fields_digest"] = "digest_incorrecto",
        });
        Assert.Equal("bad_digest", r5.Reason);

        // 6. Éxito
        var r6 = tool1.Execute(new ActionId("guardar_atencion"), new Dictionary<string, string>
        {
            ["record"] = recordId.ToString(),
            ["by"] = "prof1",
            ["fields_digest"] = digest,
        });
        Assert.Equal(ToolStatus.Done, r6.Status);
        Assert.Equal(recordId.ToString(), r6.Data["record"]);
    }

    [Fact]
    public void Firmar_atencion_rechaza_por_orden_y_rellena_obligatorios()
    {
        var person = CreateCompletePerson();
        var recordId = _records.CreateDraft(HealthDeclarations.RecordKind, person, "prof1", null, _time.Now);

        // 1. unknown_record
        var tool = CreateTool();
        var r1 = tool.Execute(new ActionId("firmar_atencion"), new Dictionary<string, string>
        {
            ["record"] = "9999",
            ["by"] = "prof1",
        });
        Assert.Equal("unknown_record", r1.Reason);

        // 2. not_draft
        var signedId = _records.CreateDraft(HealthDeclarations.RecordKind, person, "prof1", null, _time.Now);
        _records.Sign(signedId, "ws", _time.Now);
        var r2 = tool.Execute(new ActionId("firmar_atencion"), new Dictionary<string, string>
        {
            ["record"] = signedId.ToString(),
            ["by"] = "prof1",
        });
        Assert.Equal("not_draft", r2.Reason);

        // 3. not_author
        var r3 = tool.Execute(new ActionId("firmar_atencion"), new Dictionary<string, string>
        {
            ["record"] = recordId.ToString(),
            ["by"] = "otro_prof",
        });
        Assert.Equal("not_author", r3.Reason);

        // 4. Éxito: solo guardamos motivo_consulta; los demás obligatorios deben quedar con "No consta."
        _records.SaveDraft(recordId, new Dictionary<string, string> { ["motivo_consulta"] = "Consulta de control" }, _time.Now);
        var r4 = tool.Execute(new ActionId("firmar_atencion"), new Dictionary<string, string>
        {
            ["record"] = recordId.ToString(),
            ["by"] = "prof1",
        });
        Assert.Equal(ToolStatus.Done, r4.Status);

        var signed = _records.Open(recordId);
        Assert.NotNull(signed);
        Assert.Equal(RecordStatus.Signed, signed.Summary.Status);
        Assert.NotNull(signed.ContentHash);
        Assert.Equal("Consulta de control", signed.Fields["motivo_consulta"]);
        Assert.Equal("No consta.", signed.Fields["enfermedad_actual"]);
        Assert.Equal("No consta.", signed.Fields["antecedentes"]);
        Assert.Equal("No consta.", signed.Fields["examen"]);
        Assert.Equal("No consta.", signed.Fields["diagnostico"]);
        Assert.Equal("No consta.", signed.Fields["plan"]);
    }

    [Fact]
    public void Aclarar_atencion_rechaza_por_orden_y_anade_nota()
    {
        var person = CreateCompletePerson();
        var draftId = _records.CreateDraft(HealthDeclarations.RecordKind, person, "prof1", null, _time.Now);
        var signedId = _records.CreateDraft(HealthDeclarations.RecordKind, person, "prof1", null, _time.Now);
        _records.Sign(signedId, "ws", _time.Now);

        var fields = new Dictionary<string, string> { ["text"] = "  Texto aclaratorio  ", ["reason"] = "  Motivo válido  " };
        var digest = RecordFields.Digest(fields);
        var tool = CreateTool(fields, "ws-nota");

        // 1. unknown_record (no existe o distinto RecordKind)
        var otherKindId = _records.CreateDraft("otro_tipo", person, "prof1", null, _time.Now);
        Assert.Equal("unknown_record", tool.Execute(new ActionId("aclarar_atencion"),
            new Dictionary<string, string> { ["record"] = "9999", ["by"] = "prof2", ["note_digest"] = digest }).Reason);
        Assert.Equal("unknown_record", tool.Execute(new ActionId("aclarar_atencion"),
            new Dictionary<string, string> { ["record"] = otherKindId.ToString(), ["by"] = "prof2", ["note_digest"] = digest }).Reason);

        // 2. not_signed
        Assert.Equal("not_signed", tool.Execute(new ActionId("aclarar_atencion"),
            new Dictionary<string, string> { ["record"] = draftId.ToString(), ["by"] = "prof2", ["note_digest"] = digest }).Reason);

        // 3. missing_note
        var emptyTool = CreateTool(new Dictionary<string, string> { ["text"] = "Texto", ["reason"] = "   " }, "ws-nota");
        Assert.Equal("missing_note", emptyTool.Execute(new ActionId("aclarar_atencion"),
            new Dictionary<string, string> { ["record"] = signedId.ToString(), ["by"] = "prof2", ["note_digest"] = "x" }).Reason);

        // 4. bad_digest
        Assert.Equal("bad_digest", tool.Execute(new ActionId("aclarar_atencion"),
            new Dictionary<string, string> { ["record"] = signedId.ToString(), ["by"] = "prof2", ["note_digest"] = "bad" }).Reason);

        // 5. Éxito: cualquiera puede aclarar una atención firmada y recorta texto y motivo
        var done = tool.Execute(new ActionId("aclarar_atencion"),
            new Dictionary<string, string> { ["record"] = signedId.ToString(), ["by"] = "prof2", ["note_digest"] = digest });
        Assert.Equal(ToolStatus.Done, done.Status);
        Assert.Equal(signedId.ToString(), done.Data["record"]);
        var notes = _records.Notes.For(signedId);
        var note = Assert.Single(notes);
        Assert.Equal(note.Id.ToString(), done.Data["note"]);
        Assert.Equal("Texto aclaratorio", note.Fields["text"]);
        Assert.Equal("Motivo válido", note.Fields["reason"]);
    }

    [Theory]
    [InlineData("occupation")]
    [InlineData("address")]
    [InlineData("payer")]
    public void Crear_atencion_sin_ocupacion_direccion_o_aseguradora_da_incomplete_person(string missingField)
    {
        var person = _people.Add("Ana Incompleta", "3001230000");
        var details = new PersonDetails(
            "CC",
            "87654321",
            new DateOnly(1992, 3, 14),
            "M",
            missingField == "occupation" ? null : "Docente",
            missingField == "address" ? null : "Calle 10 # 20-30",
            missingField == "payer" ? null : "Particular");
        _people.UpdateDetails(person.Id, details);

        var tool = CreateTool();
        var res = tool.Execute(new ActionId("crear_atencion"), new Dictionary<string, string>
        {
            ["person"] = person.Id.ToString(),
            ["by"] = "prof1",
        });

        Assert.Equal(ToolStatus.Rejected, res.Status);
        Assert.Equal("incomplete_person", res.Reason);
    }

    [Fact]
    public void Firmar_atencion_con_direccion_borrada_despues_de_crear_da_incomplete_person()
    {
        var personId = CreateCompletePerson();
        var tool = CreateTool();
        var created = tool.Execute(new ActionId("crear_atencion"), new Dictionary<string, string>
        {
            ["person"] = personId.ToString(),
            ["by"] = "prof1",
        });
        Assert.Equal(ToolStatus.Done, created.Status);
        var recordId = long.Parse(created.Data["record"]);

        _people.UpdateDetails(personId, new PersonDetails("CC", "12345678", new DateOnly(1990, 5, 20), "F", "Docente", null, "Particular"));

        var res = tool.Execute(new ActionId("firmar_atencion"), new Dictionary<string, string>
        {
            ["record"] = recordId.ToString(),
            ["by"] = "prof1",
        });

        Assert.Equal(ToolStatus.Rejected, res.Status);
        Assert.Equal("incomplete_person", res.Reason);
        Assert.Equal(RecordStatus.Draft, _records.Open(recordId)!.Summary.Status);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void Firmar_atencion_con_firmante_sin_registro_da_missing_registration(string? registration)
    {
        var personId = CreateCompletePerson();
        var recordId = _records.CreateDraft(HealthDeclarations.RecordKind, personId, "prof1", null, _time.Now);
        var withoutReg = new UserAccount(1, "prof1", "Dr. Uno", "profesional", true, registration);
        var tool = CreateTool(signer: withoutReg);

        var res = tool.Execute(new ActionId("firmar_atencion"), new Dictionary<string, string>
        {
            ["record"] = recordId.ToString(),
            ["by"] = "prof1",
        });

        Assert.Equal(ToolStatus.Rejected, res.Status);
        Assert.Equal("missing_registration", res.Reason);
        Assert.Equal(RecordStatus.Draft, _records.Open(recordId)!.Summary.Status);
    }

    [Fact]
    public void Firmar_atencion_guarda_las_once_claves_de_la_copia_y_la_huella_coincide()
    {
        var personId = CreateCompletePerson();
        var recordId = _records.CreateDraft(HealthDeclarations.RecordKind, personId, "prof1", null, _time.Now);
        _records.SaveDraft(recordId, new Dictionary<string, string> { ["motivo_consulta"] = "Control visual" }, _time.Now);

        var signer = new UserAccount(1, "prof1", "Dr. Uno", "profesional", true, "RM-12345");
        var tool = CreateTool(signer: signer);

        var res = tool.Execute(new ActionId("firmar_atencion"), new Dictionary<string, string>
        {
            ["record"] = recordId.ToString(),
            ["by"] = "prof1",
        });
        Assert.Equal(ToolStatus.Done, res.Status);

        var signed = _records.Open(recordId);
        Assert.NotNull(signed);
        Assert.Equal(RecordStatus.Signed, signed.Summary.Status);
        Assert.NotNull(signed.Summary.SignedAt);

        Assert.Equal("Ana Lopez", signed.Fields["person.name"]);
        Assert.Equal("3001234567", signed.Fields["person.phone"]);
        Assert.Equal("CC", signed.Fields["person.document_type"]);
        Assert.Equal("12345678", signed.Fields["person.document_number"]);
        Assert.Equal("1990-05-20", signed.Fields["person.birth_date"]);
        Assert.Equal("F", signed.Fields["person.sex"]);
        Assert.Equal("Docente", signed.Fields["person.occupation"]);
        Assert.Equal("Calle 10 # 20-30", signed.Fields["person.address"]);
        Assert.Equal("Particular", signed.Fields["person.payer"]);
        Assert.Equal("Dr. Uno", signed.Fields["signer.name"]);
        Assert.Equal("RM-12345", signed.Fields["signer.registration"]);

        var expectedHash = RecordFields.Digest(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["author"] = signed.Summary.Author,
            ["fields"] = RecordFields.Canonical(signed.Fields),
            ["kind"] = signed.Summary.Kind,
            ["person"] = signed.Summary.Person.ToString(CultureInfo.InvariantCulture),
            ["signed_at"] = signed.Summary.SignedAt.Value.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture),
        });
        Assert.Equal(expectedHash, signed.ContentHash);
    }

    [Fact]
    public void Guardar_atencion_con_clave_person_address_da_unknown_field()
    {
        var personId = CreateCompletePerson();
        var recordId = _records.CreateDraft(HealthDeclarations.RecordKind, personId, "prof1", null, _time.Now);
        var forged = new Dictionary<string, string> { ["person.address"] = "Calle Falsa 123" };
        var tool = CreateTool(forged);

        var res = tool.Execute(new ActionId("guardar_atencion"), new Dictionary<string, string>
        {
            ["record"] = recordId.ToString(),
            ["by"] = "prof1",
            ["fields_digest"] = RecordFields.Digest(forged),
        });

        Assert.Equal(ToolStatus.Rejected, res.Status);
        Assert.Equal("unknown_field", res.Reason);
    }

    [Fact]
    public void Aclarar_atencion_sin_registro_da_missing_registration_y_con_registro_guarda_signer()
    {
        var personId = CreateCompletePerson();
        var signedId = _records.CreateDraft(HealthDeclarations.RecordKind, personId, "prof1", null, _time.Now);
        _records.Sign(signedId, "ws", _time.Now);

        var fields = new Dictionary<string, string> { ["text"] = "Aclaración", ["reason"] = "Detalle" };
        var digest = RecordFields.Digest(fields);

        var signerWithoutReg = new UserAccount(2, "prof2", "Dr. Dos", "profesional", true, null);
        var toolNoReg = CreateTool(fields, "ws-nota", signerWithoutReg);
        var rej = toolNoReg.Execute(new ActionId("aclarar_atencion"), new Dictionary<string, string>
        {
            ["record"] = signedId.ToString(),
            ["by"] = "prof2",
            ["note_digest"] = digest,
        });
        Assert.Equal(ToolStatus.Rejected, rej.Status);
        Assert.Equal("missing_registration", rej.Reason);
        Assert.Empty(_records.Notes.For(signedId));

        var signerWithReg = new UserAccount(2, "prof2", "Dr. Dos", "profesional", true, "RM-99999");
        var toolWithReg = CreateTool(fields, "ws-nota", signerWithReg);
        var done = toolWithReg.Execute(new ActionId("aclarar_atencion"), new Dictionary<string, string>
        {
            ["record"] = signedId.ToString(),
            ["by"] = "prof2",
            ["note_digest"] = digest,
        });
        Assert.Equal(ToolStatus.Done, done.Status);

        var note = Assert.Single(_records.Notes.For(signedId));
        Assert.Equal("Dr. Dos", note.Fields["signer.name"]);
        Assert.Equal("RM-99999", note.Fields["signer.registration"]);
    }
}
