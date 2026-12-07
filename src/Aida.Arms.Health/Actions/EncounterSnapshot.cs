using System.Globalization;
using Aida.Arms.Health.Desk;
using Aida.Platform.Identity;
using Aida.Platform.People;

namespace Aida.Arms.Health.Actions;

/// <summary>La copia de la identificación y del firmante que lleva lo firmado, con sus claves (ADR 0041).</summary>
/// <remarks>
/// <para>Lo firmado lleva quién era la persona y quién firmó, porque la historia no puede cambiar cuando cambia la ficha: si la
/// persona se muda, la historia de antes sigue diciendo dónde vivía. La copia son campos más del documento, así que la huella
/// la cubre y nadie puede cambiarla sin que la verificación falle.</para>
/// <para>Las claves llevan un punto (<c>person.name</c>, <c>signer.registration</c>). Ningún apartado puede tener ese nombre y
/// <c>guardar_atencion</c> lo rechaza como campo desconocido: así nadie escribe a mano una identificación que no es la suya.</para>
/// </remarks>
internal static class EncounterSnapshot
{
    /// <summary>El nombre de la persona.</summary>
    internal const string PersonName = "person.name";

    /// <summary>El teléfono de la persona.</summary>
    internal const string PersonPhone = "person.phone";

    /// <summary>El id del tipo de documento de la persona.</summary>
    internal const string PersonDocumentType = "person.document_type";

    /// <summary>El número de documento de la persona.</summary>
    internal const string PersonDocumentNumber = "person.document_number";

    /// <summary>La fecha de nacimiento de la persona, en <c>yyyy-MM-dd</c> invariante.</summary>
    internal const string PersonBirthDate = "person.birth_date";

    /// <summary>El id del sexo de la persona, de <c>people.yaml</c>.</summary>
    internal const string PersonSex = "person.sex";

    /// <summary>La ocupación de la persona.</summary>
    internal const string PersonOccupation = "person.occupation";

    /// <summary>La dirección de la persona.</summary>
    internal const string PersonAddress = "person.address";

    /// <summary>Quién paga por la persona.</summary>
    internal const string PersonPayer = "person.payer";

    /// <summary>El nombre de quien firma, el de <c>UserAccount.DisplayName</c>.</summary>
    internal const string SignerName = "signer.name";

    /// <summary>El registro profesional de quien firma, el de <c>UserAccount.ProfessionalRegistration</c>.</summary>
    internal const string SignerRegistration = "signer.registration";

    private const string BirthFormat = "yyyy-MM-dd";

    /// <summary>Si la persona tiene todos los datos que pide la historia.</summary>
    /// <param name="details">Los datos de la persona.</param>
    /// <returns><see langword="true"/> si ninguno de los siete es <see langword="null"/>.</returns>
    /// <remarks>Se comprueba al crear y al firmar, no solo una vez: entre las dos cosas pudo borrarse la dirección desde la ficha.</remarks>
    internal static bool IsComplete(PersonDetails details) =>
        details.DocumentType is not null && details.DocumentNumber is not null && details.BirthDate is not null
        && details.Sex is not null && details.Occupation is not null && details.Address is not null && details.Payer is not null;

    /// <summary>Las claves <c>person.*</c> de una persona completa, para copiarlas a lo firmado.</summary>
    /// <param name="person">La persona; tiene que estar completa.</param>
    /// <returns>Las nueve claves con sus valores.</returns>
    /// <exception cref="InvalidOperationException">Si la persona no está completa: quien llama comprueba <see cref="IsComplete"/> antes.</exception>
    internal static Dictionary<string, string> Of(Person person)
    {
        var details = person.Details;
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [PersonName] = person.Name,
            [PersonPhone] = person.Phone,
            [PersonDocumentType] = Required(details.DocumentType),
            [PersonDocumentNumber] = Required(details.DocumentNumber),
            [PersonBirthDate] = Required(details.BirthDate?.ToString(BirthFormat, CultureInfo.InvariantCulture)),
            [PersonSex] = Required(details.Sex),
            [PersonOccupation] = Required(details.Occupation),
            [PersonAddress] = Required(details.Address),
            [PersonPayer] = Required(details.Payer),
        };
    }

    /// <summary>Las claves <c>signer.*</c> de quien firma.</summary>
    /// <param name="signer">La cuenta de quien firma; tiene que tener registro profesional.</param>
    /// <returns>Las dos claves con sus valores.</returns>
    /// <exception cref="InvalidOperationException">Si la cuenta no tiene registro: quien llama lo comprueba antes.</exception>
    internal static Dictionary<string, string> Of(UserAccount signer) => new(StringComparer.Ordinal)
    {
        [SignerName] = signer.DisplayName,
        [SignerRegistration] = Required(signer.ProfessionalRegistration),
    };

    /// <summary>La identificación que quedó copiada en lo firmado.</summary>
    /// <param name="fields">Los campos del documento, con sus claves <c>person.*</c>.</param>
    /// <returns>La identificación, o <see langword="null"/> si el documento no lleva la copia (firmado antes de N018).</returns>
    internal static EncounterIdentity? Identity(IReadOnlyDictionary<string, string> fields)
    {
        if (!fields.TryGetValue(PersonName, out var name))
        {
            return null;
        }

        var birth = fields.TryGetValue(PersonBirthDate, out var text)
            ? DateOnly.ParseExact(text, BirthFormat, CultureInfo.InvariantCulture)
            : (DateOnly?)null;
        return new EncounterIdentity(name, fields.GetValueOrDefault(PersonPhone, string.Empty), Optional(fields, PersonDocumentType),
            Optional(fields, PersonDocumentNumber), birth, Optional(fields, PersonSex), Optional(fields, PersonOccupation),
            Optional(fields, PersonAddress), Optional(fields, PersonPayer));
    }

    /// <summary>La identificación de la persona de hoy.</summary>
    /// <param name="person">La persona.</param>
    /// <returns>La identificación, con los datos que tenga cada campo.</returns>
    internal static EncounterIdentity Identity(Person person) => new(person.Name, person.Phone, person.Details.DocumentType,
        person.Details.DocumentNumber, person.Details.BirthDate, person.Details.Sex, person.Details.Occupation,
        person.Details.Address, person.Details.Payer);

    private static string Required(string? value) =>
        value ?? throw new InvalidOperationException("la copia de lo firmado necesita un dato que falta; quien llama comprueba antes");

    private static string? Optional(IReadOnlyDictionary<string, string> fields, string key) =>
        fields.TryGetValue(key, out var value) ? value : null;
}
