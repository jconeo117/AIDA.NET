using Aida.Arms.Health.Setup;

namespace Aida.Arms.Health.Desk;

/// <summary>Un hueco de una atención: lo que está vacío y necesita un motivo para firmarse (ADR 0042).</summary>
/// <remarks>Un apartado entero vacío es un solo hueco, para que el profesional diga una vez por qué falta; un apartado por ojo a
/// medias da un hueco por ojo, porque el otro ojo sí se examinó y no debe firmarse con su motivo. Por eso la pantalla pide el
/// motivo por hueco y no por campo.</remarks>
/// <param name="Key">El id del apartado si está entero vacío, o la clave del campo si es un ojo de un apartado empezado.</param>
/// <param name="Section">El apartado.</param>
/// <param name="FieldKeys">Los campos que cubre, en el orden de <see cref="EncounterSection.FieldKeys"/>.</param>
/// <param name="ReasonAllowed">Si admite un motivo; si no, hay que escribirlo para firmar.</param>
public sealed record EncounterGap(string Key, EncounterSection Section, IReadOnlyList<string> FieldKeys, bool ReasonAllowed);
