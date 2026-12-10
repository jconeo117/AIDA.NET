using Aida.Arms.Health.Setup;
using Aida.Platform.Records;

namespace Aida.Arms.Health.Desk;

/// <summary>Una atención abierta: sus apartados, su estado, su huella, su identificación y, si está firmada, sus notas.</summary>
/// <remarks>Abrirla deja <c>record_viewed</c> en la auditoría (ADR 0040). Un borrador solo lo abre su autor; un firmado lo
/// abre cualquiera con permiso de lectura, y no se puede cambiar. <c>CanEdit</c> es lo que decide si la pantalla muestra
/// los campos para escribir o para leer. Las notas no dejan línea propia: se ven con la atención.</remarks>
/// <param name="Id">El documento.</param>
/// <param name="Person">La persona a la que es.</param>
/// <param name="PersonName">Su nombre, para el encabezado.</param>
/// <param name="Status">Si es borrador o está firmado.</param>
/// <param name="AuthorName">El nombre de quien la escribió.</param>
/// <param name="CreatedAt">Cuándo se creó.</param>
/// <param name="SignedAt">Cuándo se firmó; <see langword="null"/> si es borrador.</param>
/// <param name="ContentHash">La huella de la firma; <see langword="null"/> si es borrador.</param>
/// <param name="Entries">Cada apartado, en el orden de la plantilla y después los retirados que tengan texto.</param>
/// <param name="Gaps">Los huecos que hay que explicar con un motivo antes de firmar, o los que no admiten motivo y hay que escribir. Vacío en lo firmado.</param>
/// <param name="CanEdit">Si quien mira es el autor de un borrador.</param>
/// <param name="Notes">Las notas aclaratorias, la más antigua primero; vacío en un borrador.</param>
/// <param name="Identity">La identificación que pinta la cabecera: la copia de lo firmado, o la persona de hoy en un borrador.</param>
/// <param name="SignerRegistration">El registro profesional de quien firmó; <see langword="null"/> en un borrador o si el documento es anterior a la copia.</param>
/// <param name="CarriedFrom">La atención de la que se trajeron algunos apartados; <see langword="null"/> si no se trajo nada.</param>
public sealed record EncounterView(long Id, long Person, string PersonName, RecordStatus Status, string AuthorName,
    DateTimeOffset CreatedAt, DateTimeOffset? SignedAt, string? ContentHash,
    IReadOnlyList<EncounterEntry> Entries, IReadOnlyList<EncounterGap> Gaps, bool CanEdit,
    IReadOnlyList<EncounterNote> Notes, EncounterIdentity Identity, string? SignerRegistration, long? CarriedFrom);
