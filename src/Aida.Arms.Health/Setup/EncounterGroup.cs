namespace Aida.Arms.Health.Setup;

/// <summary>Un grupo de apartados, con el nombre que se ve como encabezado en la atención.</summary>
/// <remarks>Los grupos ordenan la pantalla: la persona que examina recorre la anamnesis, el examen y el plan en ese orden. Cada
/// apartado declara su grupo, y el archivo debe declararlo antes de usarlo (ver <see cref="EncounterTemplateReader"/>).</remarks>
/// <param name="Id">El identificador del grupo (<c>^[a-z][a-z_]*$</c>).</param>
/// <param name="Label">El encabezado que ve quien escribe.</param>
public sealed record EncounterGroup(string Id, string Label);
