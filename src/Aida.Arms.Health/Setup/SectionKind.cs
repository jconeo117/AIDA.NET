namespace Aida.Arms.Health.Setup;

/// <summary>Cómo se escribe un apartado: un texto, un texto por ojo, la agudeza visual, la presión intraocular o la visión próxima.</summary>
/// <remarks>El tipo decide los campos del apartado (<see cref="EncounterSection.FieldKeys"/>), cómo se pinta en la pantalla y si
/// su valor se valida al guardar. Un texto libre no se valida; la agudeza, la presión y la visión próxima sí, porque un valor mal
/// escrito acaba firmado como un dato clínico que nadie puede leer.</remarks>
public enum SectionKind
{
    /// <summary>Un solo texto libre.</summary>
    Text,

    /// <summary>Un texto por ojo: derecho e izquierdo.</summary>
    PerEye,

    /// <summary>La agudeza visual en notación de Snellen: un valor por ojo.</summary>
    Acuity,

    /// <summary>La presión intraocular: un valor por ojo, en mmHg o de la lista.</summary>
    Pressure,

    /// <summary>La visión próxima: un valor por ojo, en la notación del pack.</summary>
    Near,
}
