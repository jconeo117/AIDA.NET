using Aida.Arms.Health.Setup;

namespace Aida.Arms.Health.Desk;

/// <summary>Un apartado tal como se pinta: sus campos en su orden y si viene de una plantilla anterior.</summary>
/// <remarks>Un apartado retirado se ve con su nombre de entonces, sin campo para escribir: lo firmado con la plantilla 1 se
/// lee tal cual se firmó (ADR 0040). Los campos llevan su clave del documento, que es la que usa la pantalla al guardar.</remarks>
/// <param name="Section">El apartado, con su nombre, su tipo y si es obligatorio.</param>
/// <param name="Values">Cada campo del apartado, con su clave del documento, en el orden de <see cref="EncounterSection.FieldKeys"/>.</param>
/// <param name="Retired">Si es un apartado de la plantilla 1 que ya no se usa.</param>
public sealed record EncounterEntry(EncounterSection Section, IReadOnlyList<KeyValuePair<string, string>> Values, bool Retired);
