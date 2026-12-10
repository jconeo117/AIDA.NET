using System.Globalization;
using Aida.Arms.Health;
using Aida.Arms.Health.Setup;
using Aida.Engine.Actions;
using Aida.Engine.Ontology;
using Aida.Platform.Identity;
using Aida.Platform.People;
using Aida.Platform.Records;

namespace Aida.Arms.Health.Actions;

/// <summary>Las reglas de cada acción de la historia clínica, detrás de la puerta del motor.</summary>
/// <remarks>
/// <para>Cuatro acciones, con sus rechazos en el orden de la tabla del contrato: la primera regla que falla es la que se explica
/// a quien pidió. No registra ni audita nada: eso es de la puerta y de <c>HealthDesk</c>.</para>
/// <para>El texto clínico no viaja en los argumentos (ADR 0029): <c>guardar_atencion</c> y <c>aclarar_atencion</c> llevan solo la
/// huella de lo que escriben, y el texto llega a la herramienta por su constructor. La herramienta comprueba que la huella es la
/// de lo que recibió; si no lo es, <c>bad_digest</c>. Así la auditoría de la puerta nunca tiene texto de los apartados ni de la nota.</para>
/// <para>El puesto va en el constructor y no en los argumentos: la firma lo guarda, pero no es algo que pida quien firma, sino
/// desde qué equipo se firma.</para>
/// </remarks>
internal sealed class HealthTool : IToolPort
{
    private readonly RecordStore _records;
    private readonly PersonStore _people;
    private readonly EncounterTemplate _template;
    private readonly IReadOnlyDictionary<string, string> _fields;
    private readonly string _workstation;
    private readonly TimeProvider _time;
    private readonly UserAccount _signer;

    internal HealthTool(RecordStore records, PersonStore people, EncounterTemplate template, IReadOnlyDictionary<string, string> fields, string workstation, TimeProvider time, UserAccount signer)
    {
        _records = records;
        _people = people;
        _template = template;
        _fields = fields;
        _workstation = workstation;
        _time = time;
        _signer = signer;
    }

    /// <inheritdoc/>
    public ToolResult Execute(ActionId action, IReadOnlyDictionary<string, string> arguments) => action.Value switch
    {
        "crear_atencion" => Create(arguments),
        "guardar_atencion" => Save(arguments),
        "firmar_atencion" => Sign(arguments),
        "aclarar_atencion" => Clarify(arguments),
        _ => ToolResult.Rejected("unknown_action"),
    };

    private ToolResult Create(IReadOnlyDictionary<string, string> arguments)
    {
        if (!long.TryParse(Text(arguments, "person"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var person)
            || _people.Find(person) is not { } found)
        {
            return ToolResult.Rejected("unknown_person");
        }

        if (!EncounterSnapshot.IsComplete(found.Details))
        {
            return ToolResult.Rejected("incomplete_person");
        }

        var reference = Text(arguments, "reference").Trim();
        var now = _time.GetLocalNow();
        var record = _records.CreateDraft(HealthDeclarations.RecordKind, person, Text(arguments, "by"),
            reference.Length == 0 ? null : reference, now);

        // Traer lo anterior solo si quien crea puede leer historias: lo decide HealthDesk, no la puerta (N019, D4).
        var carried = Text(arguments, "carry") == "yes" ? EncounterCarry.Into(_records, _template, person, record, now) : null;
        return Done(record, carried);
    }

    private ToolResult Save(IReadOnlyDictionary<string, string> arguments)
    {
        if (Draft(arguments, out var draft) is { } rejection)
        {
            return rejection;
        }

        if (_fields.Keys.Any(key => _template.SectionOf(key) is null))
        {
            return ToolResult.Rejected("unknown_field");
        }

        if (RecordFields.Digest(_fields) != Text(arguments, "fields_digest"))
        {
            return ToolResult.Rejected("bad_digest");
        }

        if (Measures() is { } measure)
        {
            return measure;
        }

        // Los campos que llegan sustituyen a los suyos; los que no llegan conservan lo que tenían, también los retirados.
        var merged = new Dictionary<string, string>(_records.Open(draft.Id)!.Fields, StringComparer.Ordinal);
        foreach (var (key, value) in _fields)
        {
            merged[key] = IsMeasure(key) ? value.Trim() : value;
        }

        _records.SaveDraft(draft.Id, merged, _time.GetLocalNow());
        return Done(draft.Id);
    }

    private ToolResult Sign(IReadOnlyDictionary<string, string> arguments)
    {
        if (Draft(arguments, out var draft) is { } rejection)
        {
            return rejection;
        }

        if (_people.Find(draft.Person) is not { } person || !EncounterSnapshot.IsComplete(person.Details))
        {
            return ToolResult.Rejected("incomplete_person");
        }

        if (string.IsNullOrWhiteSpace(_signer.ProfessionalRegistration))
        {
            return ToolResult.Rejected("missing_registration");
        }

        // Los motivos llegan por el constructor, como el texto: la huella los cubre, y los huecos no admiten un motivo vacío (ADR 0042).
        if (RecordFields.Digest(_fields) != Text(arguments, "reasons_digest"))
        {
            return ToolResult.Rejected("bad_digest");
        }

        var fields = new Dictionary<string, string>(_records.Open(draft.Id)!.Fields, StringComparer.Ordinal);
        if (EncounterGaps.Apply(_template, fields, _fields) is { } gap)
        {
            return gap;
        }

        // Lo firmado lleva quién era la persona y quién firmó: la huella los cubre (ADR 0041).
        CopyInto(fields, EncounterSnapshot.Of(person));
        CopyInto(fields, EncounterSnapshot.Of(_signer));
        var now = _time.GetLocalNow();
        _records.SaveDraft(draft.Id, fields, now);
        _records.Sign(draft.Id, _workstation, now);
        return Done(draft.Id);
    }

    /// <summary>Añade una nota firmada a una atención firmada: el texto y el motivo llegan por el constructor.</summary>
    /// <param name="arguments">Los argumentos, con <c>record</c>, <c>note_digest</c> y <c>by</c>.</param>
    /// <returns>El resultado: <c>Done</c> con el documento y la nota, o el primer rechazo en el orden del contrato.</returns>
    private ToolResult Clarify(IReadOnlyDictionary<string, string> arguments)
    {
        if (Record(arguments, out var record) is { } unknown)
        {
            return unknown;
        }

        if (record.Status != RecordStatus.Signed)
        {
            return ToolResult.Rejected("not_signed");
        }

        var text = _fields.GetValueOrDefault("text", string.Empty).Trim();
        var reason = _fields.GetValueOrDefault("reason", string.Empty).Trim();
        if (text.Length == 0 || reason.Length == 0)
        {
            return ToolResult.Rejected("missing_note");
        }

        if (RecordFields.Digest(_fields) != Text(arguments, "note_digest"))
        {
            return ToolResult.Rejected("bad_digest");
        }

        if (string.IsNullOrWhiteSpace(_signer.ProfessionalRegistration))
        {
            return ToolResult.Rejected("missing_registration");
        }

        // La nota lleva a quien la firma, con su registro, como la atención (ADR 0041).
        var noteFields = new Dictionary<string, string>(StringComparer.Ordinal) { ["text"] = text, ["reason"] = reason };
        CopyInto(noteFields, EncounterSnapshot.Of(_signer));
        var note = _records.Notes.Add(record.Id, Text(arguments, "by"), noteFields, _workstation, _time.GetLocalNow());
        return ToolResult.Done(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["record"] = record.Id.ToString(CultureInfo.InvariantCulture),
            ["note"] = note.Id.ToString(CultureInfo.InvariantCulture),
        });
    }

    /// <summary>Comprueba que cada agudeza y cada presión escritas se aceptan (N019, D3).</summary>
    /// <returns>El rechazo <c>bad_measure</c>, o <see langword="null"/> si todas son válidas o están vacías.</returns>
    /// <remarks>Un campo de medida vacío no se valida: vacío es «no examinado», y eso lo dice el motivo al firmar.</remarks>
    private ToolResult? Measures()
    {
        foreach (var (key, value) in _fields)
        {
            if (_template.SectionOf(key) is { Kind: SectionKind.Acuity or SectionKind.Pressure or SectionKind.Near } section
                && value.Trim().Length > 0
                && !_template.Measures.Accepts(section.Kind, value))
            {
                return ToolResult.Rejected("bad_measure");
            }
        }

        return null;
    }

    private bool IsMeasure(string key) => _template.SectionOf(key) is { Kind: SectionKind.Acuity or SectionKind.Pressure or SectionKind.Near };

    /// <summary>Comprueba que el documento existe y es de la clase de la historia.</summary>
    /// <param name="arguments">Los argumentos, con <c>record</c>.</param>
    /// <param name="found">El resumen del documento, si no hay rechazo.</param>
    /// <returns>El rechazo <c>unknown_record</c>, o <see langword="null"/> si existe.</returns>
    private ToolResult? Record(IReadOnlyDictionary<string, string> arguments, out RecordSummary found)
    {
        found = null!;
        if (!long.TryParse(Text(arguments, "record"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)
            || _records.Summary(id) is not { } summary
            || summary.Kind != HealthDeclarations.RecordKind)
        {
            return ToolResult.Rejected("unknown_record");
        }

        found = summary;
        return null;
    }

    /// <summary>Comprueba que la atención existe, es un borrador y es de quien la pide.</summary>
    /// <param name="arguments">Los argumentos, con <c>record</c> y <c>by</c>.</param>
    /// <param name="draft">El resumen del borrador, si no hay rechazo.</param>
    /// <returns>El rechazo <c>unknown_record</c>, <c>not_draft</c> o <c>not_author</c>, o <see langword="null"/> si es suyo.</returns>
    private ToolResult? Draft(IReadOnlyDictionary<string, string> arguments, out RecordSummary draft)
    {
        if (Record(arguments, out draft) is { } unknown)
        {
            return unknown;
        }

        if (draft.Status != RecordStatus.Draft)
        {
            return ToolResult.Rejected("not_draft");
        }

        if (draft.Author != Text(arguments, "by"))
        {
            return ToolResult.Rejected("not_author");
        }

        return null;
    }

    private static ToolResult Done(long record, long? carriedFrom = null)
    {
        var data = new Dictionary<string, string>(StringComparer.Ordinal) { ["record"] = record.ToString(CultureInfo.InvariantCulture) };
        if (carriedFrom is { } origin)
        {
            data["carried_from"] = origin.ToString(CultureInfo.InvariantCulture);
        }

        return ToolResult.Done(data);
    }

    private static string Text(IReadOnlyDictionary<string, string> arguments, string key) =>
        arguments.TryGetValue(key, out var value) ? value : string.Empty;

    private static void CopyInto(Dictionary<string, string> target, IEnumerable<KeyValuePair<string, string>> source)
    {
        foreach (var (key, value) in source)
        {
            target[key] = value;
        }
    }
}
