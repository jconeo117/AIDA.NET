using Aida.Arms.Health.Setup;
using Xunit;

namespace Aida.Arms.Health.Tests.Setup;

/// <summary>Qué valores acepta cada medida con los rangos y las listas del pack real (N019, §B.1).</summary>
public sealed class MeasureRulesTests
{
    private static readonly MeasureRules _rules = EncounterTemplate.Load(
        Path.Combine(FindRepoRoot(), "packs", "health", "encounter.yaml")).Measures;

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Aida.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("No se encontró la raíz del repositorio.");
    }

    [Theory]
    [InlineData("20/20")]
    [InlineData("20/400")]
    [InlineData("20/25-2")]
    [InlineData(" 20/40 ")]
    [InlineData("Cuenta dedos")]
    [InlineData("20/10")]
    [InlineData("20/40+1")]
    [InlineData("20/40-5")]
    [InlineData("Movimiento de manos")]
    [InlineData("Percepción de luz")]
    [InlineData(" No percibe luz ")]
    [InlineData("Fija, central y mantiene")]
    public void La_agudeza_acepta(string value) => Assert.True(_rules.Accepts(SectionKind.Acuity, value));

    [Theory]
    [InlineData("20/5")]
    [InlineData("20/500")]
    [InlineData("6/6")]
    [InlineData("20/40-7")]
    [InlineData("cuenta dedos")]
    [InlineData("20/")]
    [InlineData("20/9")]
    [InlineData("20/401")]
    [InlineData("20/40-0")]
    [InlineData("20/40-2x")]
    [InlineData("x20/40")]
    [InlineData("20/0400")]
    [InlineData("20/abc")]
    [InlineData("Cuenta")]
    [InlineData("Cuenta dedos.")]
    [InlineData("20/٤٠")]
    [InlineData("")]
    [InlineData("   ")]
    public void La_agudeza_rechaza(string value) => Assert.False(_rules.Accepts(SectionKind.Acuity, value));

    [Theory]
    [InlineData("1")]
    [InlineData("15")]
    [InlineData("80")]
    [InlineData("Normal a la digitopresión")]
    [InlineData(" 21 ")]
    [InlineData("Elevada a la digitopresión")]
    public void La_presion_acepta(string value) => Assert.True(_rules.Accepts(SectionKind.Pressure, value));

    [Theory]
    [InlineData("0")]
    [InlineData("81")]
    [InlineData("15.5")]
    [InlineData("alta")]
    [InlineData("-5")]
    [InlineData("1000")]
    [InlineData("15 mmHg")]
    [InlineData("normal a la digitopresión")]
    [InlineData("١٥")]
    [InlineData("")]
    public void La_presion_rechaza(string value) => Assert.False(_rules.Accepts(SectionKind.Pressure, value));

    [Theory]
    [InlineData(SectionKind.Text, "cualquier texto")]
    [InlineData(SectionKind.Text, "20/abc")]
    [InlineData(SectionKind.Text, "")]
    [InlineData(SectionKind.PerEye, "cualquier texto")]
    [InlineData(SectionKind.PerEye, "81")]
    [InlineData(SectionKind.PerEye, "")]
    public void Un_texto_o_un_texto_por_ojo_siempre_se_acepta(SectionKind kind, string value) =>
        Assert.True(_rules.Accepts(kind, value));

    [Theory]
    [InlineData("J1")]
    [InlineData("J20")]
    [InlineData(" J5 ")]
    public void La_vision_proxima_acepta(string value) => Assert.True(_rules.Accepts(SectionKind.Near, value));

    [Theory]
    [InlineData("J0")]
    [InlineData("J21")]
    [InlineData("j2")]
    [InlineData("J")]
    [InlineData("20/20")]
    [InlineData("J100")]
    [InlineData("J1x")]
    [InlineData("xJ1")]
    [InlineData("")]
    [InlineData("   ")]
    public void La_vision_proxima_rechaza(string value) => Assert.False(_rules.Accepts(SectionKind.Near, value));

    [Fact]
    public void Las_listas_de_valores_son_las_del_pack_en_su_orden()
    {
        Assert.Equal(
            ["Cuenta dedos", "Movimiento de manos", "Percepción de luz", "No percibe luz", "Fija, central y mantiene"],
            _rules.AcuityValues);
        Assert.Equal(["Normal a la digitopresión", "Elevada a la digitopresión"], _rules.PressureValues);
        Assert.Empty(_rules.NearValues);
    }
}
