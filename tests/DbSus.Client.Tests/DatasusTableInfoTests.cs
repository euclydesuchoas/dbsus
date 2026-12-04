using Xunit;

namespace DbSus.Client.Tests;

public class DatasusTableInfoTests
{
    private const string Dados = "/SIASUS/200801_/Dados";

    [Fact]
    public void Parts_CannotBeChangedThroughACast_NorThroughTheListTheTableWasMadeFrom()
    {
        var a = new DatasusFileInfo(Dados + "/PAMG2407a.dbc", "PAMG2407a.dbc", 10, null, isDirectory: false);
        var b = new DatasusFileInfo(Dados + "/PAMG2407b.dbc", "PAMG2407b.dbc", 20, null, isDirectory: false);
        var parts = new[] { a, b };
        var table = new DatasusTableInfo(DatasusCatalog.SiaSus.PA, DatasusUf.MG, DatasusPeriod.OfMonth(2024, 7), isPreliminary: false, Dados + "/PAMG2407.dbc", parts);

        parts[1] = a;

        Assert.Equal([a, b], table.Parts);
        Assert.Equal(30, table.Size);
        Assert.False(table.Parts is DatasusFileInfo[]);
        Assert.False(table.Parts is List<DatasusFileInfo>);
        var list = Assert.IsAssignableFrom<IList<DatasusFileInfo>>(table.Parts);
        Assert.True(list.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => list[0] = b);
        Assert.Throws<NotSupportedException>(() => list.Add(a));
    }
}
