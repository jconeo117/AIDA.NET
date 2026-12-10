namespace Aida.Arms.Health.Setup;

/// <summary>Un motivo por el que un campo vacío se firma así: «No aplica», «Paciente no colabora»…, de <c>absent_reasons</c>.</summary>
/// <remarks>La lista la edita la clínica en el pack, y no en el código: lo que se firma como motivo lo decide quien firma, con
/// las palabras de su consulta (ADR 0042). El código es el que se guarda aparte, en <c>absent.&lt;campo&gt;</c>, para que el
/// registro pueda leer el motivo sin depender del texto.</remarks>
/// <param name="Id">El código del motivo (<c>^[a-z][a-z_]*$</c>); es el que llega en la petición y el que se guarda.</param>
/// <param name="Label">El texto del motivo; es el que queda escrito en el campo firmado.</param>
public sealed record AbsentReason(string Id, string Label);
