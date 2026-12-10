using Aida.Arms.Health.Actions;
using Aida.Arms.Health.Setup;
using Aida.Engine.Actions;
using Xunit;

namespace Aida.Arms.Health.Tests.Actions;

public sealed class EncounterGapsTests : IDisposable
{
    private readonly string _templatePath;
    private readonly EncounterTemplate _template;

    public EncounterGapsTests()
    {
        var texts = "texts:\n" + string.Concat(EncounterTemplate.RequiredKeys.Select(key => $"  {key}: \"t-{key}\"\n"));
        var yaml = """
            groups:
              - {id: "g", label: "Grupo"}
            absent_reasons:
              - {id: "no_aplica", label: "No aplica"}
              - {id: "no_realizado", label: "No se realizó (criterio clínico)"}
            sections:
              - {id: "nucleo", label: "Núcleo", group: "g", kind: "text", required: true, reason: false}
              - {id: "obligatorio_texto", label: "Obligatorio texto", group: "g", kind: "text", required: true}
              - {id: "obligatorio_ojos", label: "Obligatorio ojos", group: "g", kind: "per_eye", required: true}
              - {id: "opcional_texto", label: "Opcional texto", group: "g", kind: "text", required: false}
              - {id: "opcional_ojos", label: "Opcional ojos", group: "g", kind: "per_eye", required: false}

            """ + texts;

        _templatePath = Path.GetTempFileName();
        File.WriteAllText(_templatePath, yaml);
        _template = EncounterTemplate.Load(_templatePath);
    }

    public void Dispose()
    {
        if (File.Exists(_templatePath))
        {
            File.Delete(_templatePath);
        }
    }

    private static Dictionary<string, string> BaseFilled() => new(StringComparer.Ordinal)
    {
        ["nucleo"] = "Motivo real",
        ["obligatorio_texto"] = "Texto obligatorio",
        ["obligatorio_ojos-right"] = "OD normal",
        ["obligatorio_ojos-left"] = "OI normal",
    };

    [Fact]
    public void Of_un_obligatorio_entero_vacio_da_un_hueco_con_la_clave_del_apartado_y_todos_sus_campos()
    {
        var fields = BaseFilled();
        fields.Remove("obligatorio_ojos-right");
        fields.Remove("obligatorio_ojos-left");

        var gaps = EncounterGaps.Of(_template, fields);

        var gap = Assert.Single(gaps);
        Assert.Equal("obligatorio_ojos", gap.Key);
        Assert.Equal("obligatorio_ojos", gap.Section.Id);
        Assert.Equal(["obligatorio_ojos-right", "obligatorio_ojos-left"], gap.FieldKeys);
        Assert.True(gap.ReasonAllowed);
    }

    [Fact]
    public void Of_un_obligatorio_por_ojo_con_un_ojo_escrito_da_un_hueco_del_ojo_vacio()
    {
        var fields = BaseFilled();
        fields["obligatorio_ojos-left"] = "   ";

        var gaps = EncounterGaps.Of(_template, fields);

        var gap = Assert.Single(gaps);
        Assert.Equal("obligatorio_ojos-left", gap.Key);
        Assert.Equal("obligatorio_ojos", gap.Section.Id);
        Assert.Equal(["obligatorio_ojos-left"], gap.FieldKeys);
        Assert.True(gap.ReasonAllowed);
    }

    [Fact]
    public void Of_un_opcional_entero_vacio_no_da_hueco()
    {
        var fields = BaseFilled();

        var gaps = EncounterGaps.Of(_template, fields);

        Assert.Empty(gaps);
    }

    [Fact]
    public void Of_un_opcional_por_ojo_con_un_ojo_escrito_da_un_hueco_del_ojo_vacio()
    {
        var fields = BaseFilled();
        fields["opcional_ojos-right"] = "Hallazgo OD";

        var gaps = EncounterGaps.Of(_template, fields);

        var gap = Assert.Single(gaps);
        Assert.Equal("opcional_ojos-left", gap.Key);
        Assert.Equal("opcional_ojos", gap.Section.Id);
        Assert.Equal(["opcional_ojos-left"], gap.FieldKeys);
        Assert.True(gap.ReasonAllowed);
    }

    [Fact]
    public void Of_un_nucleo_vacio_da_un_hueco_con_ReasonAllowed_false()
    {
        var fields = BaseFilled();
        fields["nucleo"] = "  ";

        var gaps = EncounterGaps.Of(_template, fields);

        var gap = Assert.Single(gaps);
        Assert.Equal("nucleo", gap.Key);
        Assert.Equal(["nucleo"], gap.FieldKeys);
        Assert.False(gap.ReasonAllowed);
    }

    [Fact]
    public void Of_varios_huecos_a_la_vez_salen_en_el_orden_de_la_plantilla_y_de_FieldKeys()
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["obligatorio_ojos-right"] = "OD",
            ["opcional_ojos-left"] = "OI",
        };

        var gaps = EncounterGaps.Of(_template, fields);

        Assert.Equal(
            ["nucleo", "obligatorio_texto", "obligatorio_ojos-left", "opcional_ojos-right"],
            gaps.Select(gap => gap.Key));
        Assert.Equal([false, true, true, true], gaps.Select(gap => gap.ReasonAllowed));
    }

    [Fact]
    public void Apply_missing_core_gana_a_bad_reason_y_missing_reason()
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        var reasons = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["nucleo"] = "no_aplica",
            ["clave_que_no_es_hueco"] = "codigo_inexistente",
        };

        var res = EncounterGaps.Apply(_template, fields, reasons);

        Assert.NotNull(res);
        Assert.Equal(ToolStatus.Rejected, res.Status);
        Assert.Equal("missing_core", res.Reason);
        Assert.Empty(fields);
    }

    [Fact]
    public void Apply_motivo_para_clave_que_no_es_hueco_da_bad_reason()
    {
        var fields = BaseFilled();
        fields.Remove("obligatorio_texto");
        var reasons = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["obligatorio_texto"] = "no_aplica",
            ["opcional_texto"] = "no_aplica",
        };

        var res = EncounterGaps.Apply(_template, fields, reasons);

        Assert.NotNull(res);
        Assert.Equal(ToolStatus.Rejected, res.Status);
        Assert.Equal("bad_reason", res.Reason);
        Assert.False(fields.ContainsKey("obligatorio_texto"));
        Assert.False(fields.ContainsKey("absent.obligatorio_texto"));
    }

    [Fact]
    public void Apply_codigo_que_no_esta_en_la_lista_da_bad_reason()
    {
        var fields = BaseFilled();
        fields.Remove("obligatorio_texto");
        var reasons = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["obligatorio_texto"] = "inventado",
        };

        var res = EncounterGaps.Apply(_template, fields, reasons);

        Assert.NotNull(res);
        Assert.Equal(ToolStatus.Rejected, res.Status);
        Assert.Equal("bad_reason", res.Reason);
        Assert.False(fields.ContainsKey("obligatorio_texto"));
    }

    [Fact]
    public void Apply_hueco_sin_motivo_o_con_motivo_en_blanco_da_missing_reason()
    {
        var fields = BaseFilled();
        fields.Remove("obligatorio_texto");

        var missing = EncounterGaps.Apply(_template, fields, new Dictionary<string, string>(StringComparer.Ordinal));
        Assert.NotNull(missing);
        Assert.Equal(ToolStatus.Rejected, missing.Status);
        Assert.Equal("missing_reason", missing.Reason);

        var blank = EncounterGaps.Apply(_template, fields, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["obligatorio_texto"] = "   ",
        });
        Assert.NotNull(blank);
        Assert.Equal(ToolStatus.Rejected, blank.Status);
        Assert.Equal("missing_reason", blank.Reason);
        Assert.False(fields.ContainsKey("obligatorio_texto"));
    }

    [Fact]
    public void Apply_con_todos_los_motivos_escribe_el_texto_y_absent_con_el_codigo()
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["nucleo"] = "Motivo escrito",
            ["opcional_ojos-right"] = "OD opcional",
        };
        var reasons = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["obligatorio_texto"] = " no_aplica ",
            ["obligatorio_ojos"] = "no_realizado",
            ["opcional_ojos-left"] = "no_aplica",
            ["opcional_texto"] = "   ",
        };

        var res = EncounterGaps.Apply(_template, fields, reasons);

        Assert.Null(res);
        Assert.Equal("Motivo escrito", fields["nucleo"]);
        Assert.False(fields.ContainsKey("absent.nucleo"));

        Assert.Equal("No aplica", fields["obligatorio_texto"]);
        Assert.Equal("no_aplica", fields["absent.obligatorio_texto"]);

        Assert.Equal("No se realizó (criterio clínico)", fields["obligatorio_ojos-right"]);
        Assert.Equal("no_realizado", fields["absent.obligatorio_ojos-right"]);
        Assert.Equal("No se realizó (criterio clínico)", fields["obligatorio_ojos-left"]);
        Assert.Equal("no_realizado", fields["absent.obligatorio_ojos-left"]);

        Assert.Equal("OD opcional", fields["opcional_ojos-right"]);
        Assert.False(fields.ContainsKey("absent.opcional_ojos-right"));
        Assert.Equal("No aplica", fields["opcional_ojos-left"]);
        Assert.Equal("no_aplica", fields["absent.opcional_ojos-left"]);
    }
}
