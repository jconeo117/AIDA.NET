namespace Aida.Arms.Health.Setup;

/// <summary>Cómo se escribe un apartado: un texto, un texto por ojo, la agudeza visual o la presión intraocular.</summary>
/// <remarks>El tipo decide los campos del apartado (<see cref="EncounterSection.FieldKeys"/>), cómo se pinta en la pantalla y si
/// su valor se valida al guardar. Un texto libre no se valida; la agudeza y la presión sí, porque un valor mal escrito acaba
/// firmado como un dato clínico que nadie puede leer.</remarks>
public enum SectionKind
{
    /// <summary>Un solo texto libre.</summary>
    Text,

    /// <summary>Un texto por ojo: derecho e izquierdo.</summary>
    PerEye,

    /// <summary>La agudeza visual: sin corrección y con corrección, por ojo.</summary>
    Acuity,

    /// <summary>La presión intraocular: un valor por ojo, en mmHg o de la lista.</summary>
    Pressure,
}
