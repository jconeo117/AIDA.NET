namespace Aida.Arms.Health.Desk;

/// <summary>La identificación de la persona tal como la pinta una atención: lo que pide la historia firmada (A8, ADR 0041).</summary>
/// <remarks>En una atención firmada es la copia que se hizo al firmar; en un borrador, o en una firmada antes de que existiera
/// la copia, es la de la persona de hoy. Los campos opcionales van a <see langword="null"/> si faltan, y la pantalla los pinta
/// como «—».</remarks>
/// <param name="Name">El nombre.</param>
/// <param name="Phone">El teléfono.</param>
/// <param name="DocumentType">El id del tipo de documento, de <c>people.yaml</c>.</param>
/// <param name="DocumentNumber">El número de documento.</param>
/// <param name="BirthDate">La fecha de nacimiento.</param>
/// <param name="Sex">El id del sexo, de <c>people.yaml</c>.</param>
/// <param name="Occupation">La ocupación.</param>
/// <param name="Address">La dirección.</param>
/// <param name="Payer">Quién paga: el nombre de la aseguradora, o «Particular».</param>
public sealed record EncounterIdentity(string Name, string Phone, string? DocumentType, string? DocumentNumber,
    DateOnly? BirthDate, string? Sex, string? Occupation, string? Address, string? Payer);
