using System.IO.Compression;
using System.Xml.Linq;
using Xunit;

public class PlanillaTests
{
    const string Empleador = "30-71234567-1";

    static Renglon R(string nombre, string cuil, int? modalidad = 8, string? baja = null, string? alta = null) =>
        new(new Empleado(cuil, nombre, modalidad), Firma.Falta, [], [], baja, alta);

    static Revision Noviembre(params Renglon[] renglones) =>
        new("PEREZ", 11, 2026, null, new Nomina("nomina.pdf", 11, "2026", [.. renglones.Select(r => r.Empleado)], Empleador), null, [.. renglones], [], []);

    // La regla del PER: afuera los regularizados (704 a 706) y los que se fueron el 1 del mes o antes. Los demás van, también
    // los que entraron o se fueron en el mes, con la novedad para la app; el alta de antes no es novedad.
    [Fact]
    public void Arma_la_hoja_de_un_cliente_con_la_regla_del_PER()
    {
        var h = Planilla.Armar(Noviembre(
            R("SOSA ELENA", "27-11111111-1"),
            R("VEGA IRENE", "27-22222222-2", modalidad: 704),
            R("RUIZ LUIS", "20-33333333-3", baja: "01/11/2026"),
            R("ROJAS PABLO", "20-44444444-4", baja: "31/10/2026"),
            R("LOPEZ ANA", "27-55555555-5", baja: "15/11/2026"),
            R("GOMEZ LUCIA", "27-66666666-6", alta: "05/11/2026"),
            R("PEREZ JUAN", "20-77777777-7", alta: "20/10/2026"),
            R("ANA SOSA", "27-88888888-8", baja: "")));

        Assert.Equal(Empleador, h.Cuit);
        Assert.Equal(["ANA SOSA", "GOMEZ LUCIA", "LOPEZ ANA", "PEREZ JUAN", "SOSA ELENA"], h.Filas.Select(f => f.Nombre));
        Assert.Equal(new Planilla.Fila("ANA SOSA", "27-88888888-8", "baja, sin la fecha"), h.Filas[0]);
        Assert.Equal(new Planilla.Fila("GOMEZ LUCIA", "27-66666666-6", "alta el 05/11"), h.Filas[1]);
        Assert.Equal(new Planilla.Fila("LOPEZ ANA", "27-55555555-5", "baja el 15/11"), h.Filas[2]);
        Assert.Equal(new Planilla.Fila("PEREZ JUAN", "20-77777777-7", null), h.Filas[3]);
        Assert.Equal(["ROJAS PABLO", "RUIZ LUIS", "VEGA IRENE"], h.Afuera.Select(a => a.Nombre));
        Assert.Contains("PER", h.Afuera[2].PorQue);
        Assert.Equal("baja el 01/11/2026", h.Afuera[1].PorQue);
    }

    [Fact]
    public void Cruza_las_carpetas_de_InfoControl_con_las_de_los_clientes()
    {
        string[] clientes = [@"Z:\C\VEGA", @"Z:\C\VEGA ROJAS", @"Z:\C\SOSA ELENA", @"Z:\C\LOPEZ ANA LUZ",
            @"Z:\C\LOPEZ PABLO", @"Z:\C\RUIZ SRL", @"Z:\C\PEREYRA"];
        string[] deInfoControl = [@"Z:\IC\UNO\VEGA", @"Z:\IC\DOS\ELENA MARIA SOSA PAZ", @"Z:\IC\TRES\LOPEZ",
            @"Z:\IC\CUATRO\13. ANA", @"Z:\IC\UNO\RUIZ", @"Z:\IC\UNO\PEREIRA"];
        var cruce = Planilla.Cruzar(deInfoControl, clientes);
        Assert.Equal(@"Z:\C\VEGA", cruce[@"Z:\IC\UNO\VEGA"]);
        Assert.Equal(@"Z:\C\SOSA ELENA", cruce[@"Z:\IC\DOS\ELENA MARIA SOSA PAZ"]);
        Assert.Equal(@"Z:\C\LOPEZ ANA LUZ", cruce[@"Z:\IC\CUATRO\13. ANA"]);
        Assert.Equal(@"Z:\C\LOPEZ PABLO", cruce[@"Z:\IC\TRES\LOPEZ"]);
        Assert.Equal(@"Z:\C\RUIZ SRL", cruce[@"Z:\IC\UNO\RUIZ"]);
        // Una letra de diferencia no es el mismo nombre: que lo corrija el estudio.
        Assert.Null(cruce[@"Z:\IC\UNO\PEREIRA"]);
    }

    [Fact]
    public void Encuentra_la_carpeta_de_InfoControl_al_lado_de_la_de_los_clientes()
    {
        var arriba = Directory.CreateTempSubdirectory().FullName;
        var raiz = Directory.CreateDirectory(Path.Combine(arriba, "0 - ESTUDIO 2026")).FullName;
        var activos = Path.Combine(arriba, "14- INFO CONTROL", "CLIENTES ACTIVOS EN INFO CONTROL");
        foreach (var c in new[] { @"1 - ANA INFOCONTROL\PEREZ", @"1 - ANA INFOCONTROL\SOSA -NO VA MAS-", @"2 - LUIS INFOCONTROL\VEGA", @"BAJAS\GOMEZ" })
            Directory.CreateDirectory(Path.Combine(activos, c));
        Assert.Equal(activos, Planilla.CarpetaInfoControl(raiz));
        Assert.Equal(["PEREZ", "VEGA"], Planilla.DeInfoControl(activos).Select(Path.GetFileName).Order());
        Assert.Null(Planilla.CarpetaInfoControl(Directory.CreateTempSubdirectory().FullName));
    }

    [Fact]
    public void Nombra_las_hojas_como_las_acepta_Excel()
    {
        var nombres = Planilla.NombresDeHojas(["PEREZ", "perez", "RESUMEN", "A/B: C?", new string('X', 40), new string('X', 40)]);
        Assert.Equal(["PEREZ", "perez 2", "RESUMEN 2", "A B  C", new string('X', 31), new string('X', 28) + " 2"], nombres);
    }

    // El libro abre como ZIP, cada parte es XML, y adentro están el resumen con su vínculo y la hoja del cliente con sus empleados.
    [Fact]
    public void Arma_un_libro_de_Excel_valido()
    {
        var h = Planilla.Armar(Noviembre(R("SOSA ELENA", "27-11111111-1"), R("LOPEZ ANA", "27-55555555-5", baja: "15/11/2026")));
        var bytes = Planilla.Libro(11, 2026, [h], new DateTime(2026, 12, 18));
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var partes = zip.Entries.ToDictionary(e => e.FullName, e => XDocument.Load(e.Open()));
        Assert.Equal(["[Content_Types].xml", "_rels/.rels", "xl/_rels/workbook.xml.rels", "xl/styles.xml", "xl/workbook.xml",
            "xl/worksheets/sheet1.xml", "xl/worksheets/sheet2.xml"], partes.Keys.Order(StringComparer.Ordinal));
        XNamespace m = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        Assert.Equal(["Resumen", "PEREZ"], partes["xl/workbook.xml"].Descendants(m + "sheet").Select(s => (string)s.Attribute("name")!));
        var resumen = partes["xl/worksheets/sheet1.xml"];
        Assert.Equal("'PEREZ'!A1", (string)resumen.Descendants(m + "hyperlink").Single().Attribute("location")!);
        Assert.Contains(resumen.Descendants(m + "f"), f => f.Value == "COUNTIF('PEREZ'!$D$5:$D$1000,\"SI\")");
        var hoja = partes["xl/worksheets/sheet2.xml"];
        var textos = hoja.Descendants(m + "t").Select(t => t.Value).ToList();
        Assert.Contains("NOV.26", textos);
        Assert.Contains("27-11111111-1", textos);
        // Todos con «SI», también el que se fue en el mes, y sin la columna de la novedad.
        Assert.Equal(2, textos.Count(t => t == "SI"));
        Assert.DoesNotContain("baja el 15/11", textos);
        Assert.Contains(resumen.Descendants(m + "t"), t => t.Value == "1 baja");
        // Las celdas de cada fila, de izquierda a derecha: si no, Excel pide reparar el archivo.
        foreach (var fila in hoja.Descendants(m + "row"))
        {
            var columnas = fila.Elements(m + "c").Select(c => ((string)c.Attribute("r")!)[0]).ToList();
            Assert.Equal(columnas.Order(), columnas);
        }
    }

    // El certificado del mes: en su carpeta o más adentro, también adentro de la del año, con CERT y ART en el nombre; el de
    // la cláusula de no repetición, solo si no hay otro.
    [Fact]
    public void Encuentra_el_certificado_de_cobertura_del_mes()
    {
        var cliente = Directory.CreateTempSubdirectory().FullName;
        string Pdf(string ruta, int dias = 0)
        {
            var f = Path.Combine(cliente, ruta);
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            File.WriteAllText(f, "");
            File.SetLastWriteTimeUtc(f, new DateTime(2026, 12, 1).AddDays(dias));
            return f;
        }
        var nomina = Pdf(@"09 2026\SUBIR INFO\PEREZ cert_ART NOMINA 09 2026.pdf");
        Pdf(@"09 2026\PEREZ cert CLAUSULA NO REPETICION ART 09 2026.pdf", dias: 3);
        Pdf(@"09 2026\GOMEZ LUCIA_cert.pdf", dias: 5);
        Pdf(@"10 2026\PEREZ CERTIFICADO PYME 2026.pdf");
        var delAnio = Pdf(@"2026\11 2026\PEREZ CERT ART2.pdf");
        var junto = Pdf(@"122026\CertificadodeCoberturA ART.pdf");
        Assert.Equal(nomina, Planilla.Certificado(cliente, 9, 2026));
        Assert.Null(Planilla.Certificado(cliente, 10, 2026));
        Assert.Equal(delAnio, Planilla.Certificado(cliente, 11, 2026));
        Assert.Equal(junto, Planilla.Certificado(cliente, 12, 2026));
    }

    // Faltan los que van y no figuran; de más, los que figuran sin estar en la nómina (el del PER también). Con guiones o sin.
    // No cuentan el empleador, las empresas (la aseguradora) ni un CUIL mal leído. El que se fue en el mes también va.
    [Fact]
    public void Compara_el_certificado_con_la_nomina()
    {
        var h = Planilla.Armar(Noviembre(R("SOSA ELENA", "20-40000001-9"), R("VEGA IRENE", "27-40000002-1"),
            R("RUIZ LUIS", "20-40000003-5", baja: "15/11/2026"), R("LOPEZ ANA", "27-40000004-8", modalidad: 704)));
        var texto = $"Asegurado {Empleador} Aseguradora 30-70000000-8 SOSA ELENA 20-40000001-9 LOPEZ ANA 27-40000004-8 ROJAS PABLO 23400000050 20-12345678-0 20123456780";
        var (faltan, deMas) = Planilla.Comparar(h, Planilla.Cubiertos(texto, Empleador));
        Assert.Equal(["RUIZ LUIS", "VEGA IRENE"], faltan.Select(f => f.Nombre));
        Assert.Equal(2, deMas);
    }
}
