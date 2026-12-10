using Aida.Arms.Health.Setup;
using Xunit;

namespace Aida.Arms.Health.Tests.Setup;

public sealed class EncounterTemplateTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Aida.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("No se encontró la raíz del repositorio.");
    }

    [Fact]
    public void Carga_el_pack_real_de_encounter_yaml()
    {
        var path = Path.Combine(FindRepoRoot(), "packs", "health", "encounter.yaml");
        var template = EncounterTemplate.Load(path);

        Assert.Equal(5, template.AbsentReasons.Count);
        Assert.Equal(
            ["no_aplica", "no_realizado", "no_colabora", "difiere", "imposibilidad"],
            template.AbsentReasons.Select(reason => reason.Id));
        Assert.Equal("No aplica", template.AbsentReasonOf("no_aplica")?.Label);
        Assert.Equal("Imposibilidad anatómica o clínica", template.AbsentReasonOf("imposibilidad")?.Label);
        Assert.Null(template.AbsentReasonOf("inexistente"));
        Assert.Equal(26, template.Sections.Count);
        Assert.Equal("motivo_consulta", template.Sections[0].Id);
        Assert.True(template.Sections[0].Required);
        Assert.False(template.Sections[0].Reason);
        Assert.Equal("enfermedad_actual", template.Sections[1].Id);
        Assert.Equal("antecedentes_personales", template.Sections[2].Id);
        Assert.Equal("agudeza_sin_correccion", template.Sections[5].Id);
        Assert.False(template.Sections[5].Reason);
        Assert.Equal("diagnostico", template.Sections[21].Id);
        Assert.False(template.Sections[21].Reason);
        Assert.Equal("conducta", template.Sections[22].Id);
        Assert.False(template.Sections[22].Reason);
        Assert.Equal("observaciones", template.Sections[25].Id);
        Assert.False(template.Sections[25].Required);

        Assert.NotEmpty(template["title"]);
        Assert.NotEmpty(template["save_button"]);
        Assert.NotEmpty(template["sign_button"]);
        Assert.NotEmpty(template["password_label"]);
        Assert.NotEmpty(template["notes_title"]);
        Assert.NotEmpty(template["note_add"]);
        Assert.NotEmpty(template["note_sign"]);

        Assert.Equal(template["reason_bad_password"], template.Reason("bad_password"));
        Assert.Equal(template["reason_missing_note"], template.Reason("missing_note"));
        Assert.Equal(template["reason_not_signed"], template.Reason("not_signed"));
        Assert.Equal(template["reason_failed"], template.Reason("motivo_inexistente"));
    }

    [Theory]
    [InlineData("sections: []\ntexts: {}", "falta la lista 'groups'")]
    [InlineData("groups: []\ntexts: {}", "falta la lista 'sections'")]
    [InlineData("groups: []\nsections:\n  - 'no es mapa'\ntexts: {}", "cada apartado es un mapa")]
    [InlineData("groups: [{id: 'g', label: 'G'}]\nsections:\n  - required: 'true'\ntexts: {}", "falta 'id' en un apartado")]
    [InlineData("groups: [{id: 'g', label: 'G'}]\nsections:\n  - id: '123_invalid'\ntexts: {}", "no es un identificador válido")]
    [InlineData("groups: [{id: 'g', label: 'G'}]\nsections:\n  - id: 'dup'\n    group: 'g'\n    required: 'true'\n    label: 'a'\n  - id: 'dup'\ntexts: {}", "aparece dos veces")]
    [InlineData("groups: [{id: 'g', label: 'G'}]\nsections:\n  - id: 'sec'\n    group: 'g'\n    label: 's'\n    required: 'maybe'\ntexts: {}", "'required' de «sec» debe ser true o false")]
    [InlineData("groups: [{id: 'g', label: 'G'}]\nsections:\n  - id: 'sec'\n    group: 'g'\n    required: 'true'\ntexts: {}", "falta 'label' en un apartado")]
    [InlineData("groups: []\nsections: []\nabsent_reasons: [{id: 'r', label: 'R'}]\n", "falta la sección 'texts'")]
    public void Valida_errores_de_estructura(string yaml, string errorEsperado)
    {
        var tempFile = Path.GetTempFileName();
        try
        {
            File.WriteAllText(tempFile, yaml);
            var ex = Assert.Throws<InvalidDataException>(() => EncounterTemplate.Load(tempFile));
            Assert.Contains(tempFile, ex.Message);
            Assert.Contains(errorEsperado, ex.Message);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public void Falla_si_falta_alguna_clave_requerida_en_texts()
    {
        var validYaml = """
            groups:
              - id: "g"
                label: "G"
            absent_reasons:
              - id: "no_aplica"
                label: "No aplica"
            sections:
              - id: "motivo"
                label: "Motivo"
                group: "g"
                required: true
            texts:
              title: "Historia"
            """;

        var tempFile = Path.GetTempFileName();
        try
        {
            File.WriteAllText(tempFile, validYaml);
            var ex = Assert.Throws<InvalidDataException>(() => EncounterTemplate.Load(tempFile));
            Assert.Contains(tempFile, ex.Message);
            Assert.Contains("faltan textos de la atención", ex.Message);
            Assert.Contains("card_link", ex.Message);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    // ---- N019: la plantilla 2 (§B.1) ----

    private static EncounterTemplate RealPack() =>
        EncounterTemplate.Load(Path.Combine(FindRepoRoot(), "packs", "health", "encounter.yaml"));

    private static string Texts() =>
        "texts:\n" + string.Concat(EncounterTemplate.RequiredKeys.Select(key => $"  {key}: \"t-{key}\"\n"));

    /// <summary>Una plantilla 2 mínima y válida: cada caso de error cambia una sola cosa de ella.</summary>
    private const string ValidShape = """
        groups:
          - {id: "primero", label: "Primer grupo"}
          - {id: "segundo", label: "Segundo grupo"}
        absent_reasons:
          - {id: "no_aplica", label: "No aplica"}
          - {id: "no_realizado", label: "No se realizó"}
        sections:
          - {id: "texto", label: "Texto", group: "primero", kind: "text", required: true, carry: true, reason: false}
          - {id: "sin_tipo", label: "Sin tipo", group: "primero", required: false}
          - {id: "ojos", label: "Ojos", group: "segundo", kind: "per_eye", required: false, carry: false}
          - {id: "agudeza", label: "Agudeza", group: "segundo", kind: "acuity", required: true}
          - {id: "presion", label: "Presión", group: "segundo", kind: "pressure", required: true}
          - {id: "proxima", label: "Próxima", group: "segundo", kind: "near", required: false}
        retired:
          - {id: "viejo", label: "Apartado viejo"}
          - {id: "antiguo", label: "Apartado antiguo"}
        measures:
          acuity:
            numerator: 20
            min: 10
            max: 400
            values: ["Cuenta dedos"]
          pressure:
            min: 1
            max: 80
            values: ["Normal"]
          near:
            prefix: "J"
            min: 1
            max: 20
            values: []

        """;

    private static EncounterTemplate LoadText(string yaml, out string path)
    {
        path = Path.GetTempFileName();
        File.WriteAllText(path, yaml);
        return EncounterTemplate.Load(path);
    }

    private static void AssertRejected(string yaml, string expected)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, yaml);
            var ex = Assert.Throws<InvalidDataException>(() => EncounterTemplate.Load(path));
            Assert.Contains(path, ex.Message);
            Assert.Contains(expected, ex.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void El_pack_real_trae_26_apartados_5_motivos_4_grupos_y_3_retirados()
    {
        var template = RealPack();

        Assert.Equal(26, template.Sections.Count);
        Assert.Equal(5, template.AbsentReasons.Count);
        Assert.Equal(
            ["motivo_consulta", "agudeza_sin_correccion", "diagnostico", "conducta"],
            template.Sections.Where(section => !section.Reason).Select(section => section.Id));
        Assert.Equal(
            ["anamnesis", "examen_ocular", "estado_refractivo", "diagnostico_y_plan"],
            template.Groups.Select(group => group.Id));
        Assert.Equal("Examen ocular y visual", template.Groups[1].Label);

        Assert.Equal(["antecedentes", "examen", "plan"], template.Retired.Select(section => section.Id));
        Assert.Equal(["Antecedentes", "Examen oftalmológico", "Plan y conducta"], template.Retired.Select(section => section.Label));
        Assert.All(template.Retired, section =>
        {
            Assert.False(section.Required);
            Assert.Equal(SectionKind.Text, section.Kind);
            Assert.Equal([section.Id], section.FieldKeys);
        });

        Assert.Equal(15, template.Sections.Count(section => section.Required));
        Assert.Equal(
            ["antecedentes_personales", "antecedentes_familiares", "correccion_y_medicamentos", "examenes_complementarios"],
            template.Sections.Where(section => section.Carry).Select(section => section.Id));
        Assert.Equal("examen_ocular", template.Sections.Single(section => section.Id == "gonioscopia").Group);
        Assert.False(template.Sections.Single(section => section.Id == "gonioscopia").Required);
    }

    [Fact]
    public void Las_claves_de_los_campos_siguen_D1()
    {
        var template = RealPack();
        EncounterSection Section(string id) => template.Sections.Single(section => section.Id == id);

        var agudeza = Section("agudeza_sin_correccion");
        Assert.Equal(SectionKind.Acuity, agudeza.Kind);
        Assert.Equal(["agudeza_sin_correccion-right", "agudeza_sin_correccion-left"], agudeza.FieldKeys);

        var proxima = Section("vision_proxima");
        Assert.Equal(SectionKind.Near, proxima.Kind);
        Assert.Equal(["vision_proxima-right", "vision_proxima-left"], proxima.FieldKeys);

        Assert.Equal(SectionKind.PerEye, Section("biomicroscopia").Kind);
        Assert.Equal(["biomicroscopia-right", "biomicroscopia-left"], Section("biomicroscopia").FieldKeys);
        Assert.Equal(SectionKind.Pressure, Section("presion_intraocular").Kind);
        Assert.Equal(["presion_intraocular-right", "presion_intraocular-left"], Section("presion_intraocular").FieldKeys);
        Assert.Equal(SectionKind.Text, Section("motivo_consulta").Kind);
        Assert.Equal(["motivo_consulta"], Section("motivo_consulta").FieldKeys);
    }

    [Fact]
    public void SectionOf_da_el_apartado_vigente_de_una_clave_y_null_si_no_lo_hay()
    {
        var template = RealPack();

        Assert.Equal("agudeza_con_correccion", template.SectionOf("agudeza_con_correccion-left")?.Id);
        Assert.Equal("vision_proxima", template.SectionOf("vision_proxima-right")?.Id);
        Assert.Equal("biomicroscopia", template.SectionOf("biomicroscopia-right")?.Id);
        Assert.Null(template.SectionOf("biomicroscopia"));
        Assert.Null(template.SectionOf("antecedentes"));
        Assert.Null(template.SectionOf("carried.from"));
        Assert.Null(template.SectionOf("absent.motilidad-right"));
    }

    [Fact]
    public void Una_plantilla_2_valida_carga_tipos_grupos_carry_retirados_y_medidas()
    {
        var template = LoadText(ValidShape + Texts(), out var path);
        File.Delete(path);

        Assert.Equal(["primero", "segundo"], template.Groups.Select(group => group.Id));
        Assert.Equal(
            [SectionKind.Text, SectionKind.Text, SectionKind.PerEye, SectionKind.Acuity, SectionKind.Pressure, SectionKind.Near],
            template.Sections.Select(section => section.Kind));
        Assert.Equal(["primero", "primero", "segundo", "segundo", "segundo", "segundo"], template.Sections.Select(section => section.Group));
        Assert.Equal([true, false, false, false, false, false], template.Sections.Select(section => section.Carry));
        Assert.Equal([true, false, false, true, true, false], template.Sections.Select(section => section.Required));
        Assert.Equal([false, true, true, true, true, true], template.Sections.Select(section => section.Reason));
        Assert.Equal(["viejo", "antiguo"], template.Retired.Select(section => section.Id));
        Assert.Equal(["Cuenta dedos"], template.Measures.AcuityValues);
        Assert.Equal(["Normal"], template.Measures.PressureValues);
        Assert.Empty(template.Measures.NearValues);
        Assert.True(template.Measures.Accepts(SectionKind.Acuity, "20/400"));
        Assert.False(template.Measures.Accepts(SectionKind.Acuity, "20/401"));
        Assert.True(template.Measures.Accepts(SectionKind.Near, "J1"));
        Assert.False(template.Measures.Accepts(SectionKind.Near, "J21"));
    }

    [Fact]
    public void Una_plantilla_sin_agudeza_ni_presion_no_necesita_medidas_y_las_rechaza()
    {
        var yaml = """
            groups:
              - {id: "primero", label: "Primer grupo"}
            absent_reasons:
              - {id: "no_aplica", label: "No aplica"}
            sections:
              - {id: "texto", label: "Texto", group: "primero", required: true}

            """ + Texts();
        var template = LoadText(yaml, out var path);
        File.Delete(path);

        Assert.Empty(template.Retired);
        Assert.Empty(template.Measures.AcuityValues);
        Assert.Empty(template.Measures.PressureValues);
        Assert.Empty(template.Measures.NearValues);
        Assert.False(template.Measures.Accepts(SectionKind.Acuity, "20/20"));
        Assert.False(template.Measures.Accepts(SectionKind.Pressure, "15"));
        Assert.False(template.Measures.Accepts(SectionKind.Near, "J1"));
    }

    [Fact]
    public void Un_rango_con_minimo_igual_al_maximo_carga()
    {
        var yaml = ValidShape.Replace("    min: 1\n    max: 80", "    min: 15\n    max: 15", StringComparison.Ordinal);
        Assert.NotEqual(ValidShape, yaml);
        var template = LoadText(yaml + Texts(), out var path);
        File.Delete(path);

        Assert.True(template.Measures.Accepts(SectionKind.Pressure, "15"));
        Assert.False(template.Measures.Accepts(SectionKind.Pressure, "16"));
    }

    [Theory]
    [InlineData("kind: \"text\", required: true, carry: true", "kind: \"lupa\", required: true, carry: true", "el tipo «lupa» de «texto» no existe")]
    [InlineData("group: \"primero\", kind: \"text\"", "group: \"tercero\", kind: \"text\"", "el grupo «tercero» de «texto» no está declarado en 'groups'")]
    [InlineData("group: \"primero\", kind: \"text\"", "kind: \"text\"", "falta 'group' en un apartado")]
    [InlineData("{id: \"viejo\", label", "{id: \"texto\", label", "el apartado retirado «texto» sigue vigente")]
    [InlineData("{id: \"antiguo\", label", "{id: \"viejo\", label", "el apartado retirado «viejo» aparece dos veces")]
    [InlineData("  acuity:\n    numerator: 20\n    min: 10\n    max: 400\n    values: [\"Cuenta dedos\"]\n", "", "hay apartados de agudeza, de presión o de visión próxima y falta su bloque en 'measures'")]
    [InlineData("  pressure:\n    min: 1\n    max: 80\n    values: [\"Normal\"]\n", "", "hay apartados de agudeza, de presión o de visión próxima y falta su bloque en 'measures'")]
    [InlineData("  near:\n    prefix: \"J\"\n    min: 1\n    max: 20\n    values: []\n", "", "hay apartados de agudeza, de presión o de visión próxima y falta su bloque en 'measures'")]
    [InlineData("    min: 10\n    max: 400", "    min: 401\n    max: 400", "el mínimo de la agudeza es mayor que el máximo")]
    [InlineData("    min: 1\n    max: 80", "    min: 81\n    max: 80", "el mínimo de la presión es mayor que el máximo")]
    [InlineData("    min: 1\n    max: 20", "    min: 21\n    max: 20", "el mínimo de la visión próxima es mayor que el máximo")]
    [InlineData("    prefix: \"J\"\n", "    prefix: \"   \"\n", "el 'prefix' de la visión próxima está vacío")]
    [InlineData("[\"Cuenta dedos\"]", "[\"Cuenta dedos\", \"  \"]", "hay un valor vacío en la lista de la agudeza")]
    [InlineData("[\"Normal\"]", "[\"\"]", "hay un valor vacío en la lista de la presión")]
    [InlineData("required: true, carry: true", "required: true, carry: \"si\"", "'carry' de «texto» debe ser true o false")]
    [InlineData("    numerator: 20\n", "    numerator: veinte\n", "'numerator' tiene que ser un número entero")]
    [InlineData("    values: [\"Normal\"]\n", "", "falta la lista 'values' de la presión")]
    [InlineData("absent_reasons:\n  - {id: \"no_aplica\", label: \"No aplica\"}\n  - {id: \"no_realizado\", label: \"No se realizó\"}\n", "absent_reasons: []\n", "la lista 'absent_reasons' está vacía")]
    [InlineData("absent_reasons:\n  - {id: \"no_aplica\", label: \"No aplica\"}\n  - {id: \"no_realizado\", label: \"No se realizó\"}\n", "", "falta la lista 'absent_reasons'")]
    [InlineData("{id: \"no_realizado\", label: \"No se realizó\"}", "{id: \"no_aplica\", label: \"Repetido\"}", "el motivo «no_aplica» aparece dos veces")]
    [InlineData("{id: \"no_realizado\", label: \"No se realizó\"}", "{id: \"no_realizado\", label: \"   \"}", "el texto del motivo «no_realizado» está vacío")]
    [InlineData("{id: \"sin_tipo\", label: \"Sin tipo\", group: \"primero\", required: false}", "{id: \"sin_tipo\", label: \"Sin tipo\", group: \"primero\", required: false, reason: false}", "no puede tener 'reason: false' si es opcional")]
    public void Una_plantilla_mal_formada_no_carga(string original, string replacement, string expected)
    {
        Assert.Contains(original, ValidShape, StringComparison.Ordinal);
        AssertRejected(ValidShape.Replace(original, replacement, StringComparison.Ordinal) + Texts(), expected);
    }

    [Theory]
    [InlineData("eye_right")]
    [InlineData("eye_left")]
    [InlineData("pressure_unit")]
    [InlineData("carried_from")]
    [InlineData("carried_link")]
    [InlineData("reason_bad_measure")]
    [InlineData("reason_unknown_field")]
    [InlineData("gaps_title")]
    [InlineData("gap_choose")]
    [InlineData("core_missing")]
    [InlineData("back_to_edit")]
    [InlineData("reason_missing_reason")]
    [InlineData("reason_missing_core")]
    [InlineData("reason_bad_reason")]
    public void Los_textos_nuevos_son_obligatorios(string key)
    {
        Assert.Contains(key, EncounterTemplate.RequiredKeys);
        var texts = Texts().Replace($"  {key}: \"t-{key}\"\n", string.Empty, StringComparison.Ordinal);
        Assert.NotEqual(Texts(), texts);
        AssertRejected(ValidShape + texts, $"faltan textos de la atención: {key}");
    }

    [Fact]
    public void Los_textos_nuevos_del_pack_real_son_los_del_contrato()
    {
        var template = RealPack();

        Assert.Equal("Ojo derecho", template["eye_right"]);
        Assert.Equal("Ojo izquierdo", template["eye_left"]);
        Assert.Equal("mmHg", template["pressure_unit"]);
        Assert.Equal("Antes de firmar, diga por qué falta cada uno:", template["gaps_title"]);
        Assert.Equal("Elija el motivo", template["gap_choose"]);
        Assert.Equal("Estos apartados no se pueden firmar vacíos. Vuelva a escribirlos:", template["core_missing"]);
        Assert.Equal("Volver a escribir", template["back_to_edit"]);
        Assert.Equal(template["reason_bad_measure"], template.Reason("bad_measure"));
        Assert.Equal(template["reason_unknown_field"], template.Reason("unknown_field"));
        Assert.Equal(template["reason_missing_reason"], template.Reason("missing_reason"));
        Assert.Equal(template["reason_missing_core"], template.Reason("missing_core"));
        Assert.Equal(template["reason_bad_reason"], template.Reason("bad_reason"));
    }
}
