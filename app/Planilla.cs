using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

// La planilla que el estudio manda a quien arma el certificado de ART con nómina de los clientes de InfoControl: una
// hoja por cliente con los empleados de la nómina de ARCA del mes, y un resumen adelante. Antes se armaba a mano copiando
// la del mes anterior, y arrastraba errores: CUIL mal escritos, bajas que seguían, empleados nuevos que faltaban.
public static class Planilla
{
    /// <summary>Un empleado en la hoja de su cliente. Va: lleva «SI» en la columna del mes; sin él (se fue en el mes),
    /// decide el estudio. Novedad: «alta el 05/11», «baja el 15/11».</summary>
    public record Fila(string Nombre, string Cuil, bool Va, string? Novedad);

    /// <summary>Uno de la nómina que no va en el certificado, y por qué. Se muestra solo en la app: la planilla va a un
    /// tercero, y que un cliente regularizó empleados con el PER no es cosa suya.</summary>
    public record Afuera(string Nombre, string Cuil, string PorQue);

    public record Hoja(string Cliente, string? Cuit, List<Fila> Filas, List<Afuera> Afuera);

    /// <summary>La hoja de un cliente con la nómina del mes. Afuera: los declarados con la modalidad del PER (704 a 706: el
    /// mes es uno regularizado) y los que se fueron el 1 del mes o antes, que están en la nómina solo por la liquidación
    /// final (así quedaron los cuatro del PER de un cliente en noviembre de 2026). Los que se van más adelante en el mes
    /// quedan sin «SI», para que decida el estudio.</summary>
    public static Hoja Armar(Revision r)
    {
        var primero = new DateTime(r.Anio, r.Mes, 1);
        var filas = new List<Fila>();
        var afuera = new List<Afuera>();
        foreach (var x in r.Renglones.OrderBy(x => x.Nombre, StringComparer.Create(new CultureInfo("es-AR"), true)))
        {
            var cuil = x.Empleado.Cuil;
            var cese = Fecha(x.Baja);
            if (x.Empleado.Modalidad is >= 704 and <= 706)
                afuera.Add(new(x.Nombre, cuil, $"modalidad {x.Empleado.Modalidad} (PER)"));
            else if (cese is { } c && c <= primero)
                afuera.Add(new(x.Nombre, cuil, $"baja el {c:dd/MM/yyyy}"));
            else if (x.Baja is not null)
                filas.Add(new(x.Nombre, cuil, false, cese is { } d ? $"baja el {d:dd/MM}" : "baja, sin la fecha"));
            else
                filas.Add(new(x.Nombre, cuil, true, Fecha(x.Alta) is { } a && a >= primero ? $"alta el {a:dd/MM}" : null));
        }
        return new(r.Cliente, r.Nomina?.Cuit, filas, afuera);
    }

    static DateTime? Fecha(string? s) =>
        DateTime.TryParseExact(s, "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    static string Junto(string carpeta) => Clientes.Normal(Path.GetFileName(carpeta)).Replace(" ", "");

    static string[] Subcarpetas(string carpeta)
    {
        try { return Directory.GetDirectories(carpeta); }
        catch { return []; } // sin permiso o desconectada: como si estuviera vacía
    }

    /// <summary>La carpeta de los clientes de InfoControl: en la de los clientes o más arriba, la que nombra «INFO CONTROL»,
    /// y adentro la de los activos si la hay («CLIENTES ACTIVOS EN INFO CONTROL»). null si no está.</summary>
    // shortcut: se busca por el nombre que le puso el estudio; si lo cambia, la planilla dice que no la encuentra.
    public static string? CarpetaInfoControl(string raiz)
    {
        var c = raiz.TrimEnd('\\', '/');
        for (var nivel = 0; c is not null && nivel < 3; nivel++, c = Path.GetDirectoryName(c))
            if (Subcarpetas(c).FirstOrDefault(s => Junto(s).Contains("INFOCONTROL")) is { } ic)
                return Subcarpetas(ic).FirstOrDefault(s => Junto(s).Contains("ACTIVOS")) ?? ic;
        return null;
    }

    /// <summary>Los clientes de InfoControl: la carpeta de cada uno adentro de la de la persona del estudio que lo lleva
    /// («2 - ANA INFOCONTROL\PEREZ»), sin las bajas ni las que dicen «NO VA MAS».</summary>
    public static List<string> DeInfoControl(string carpeta) => [.. Subcarpetas(carpeta)
        .Where(p => !Clientes.Normal(Path.GetFileName(p)).Contains("BAJA"))
        .SelectMany(Subcarpetas)
        .Where(c => !Regex.IsMatch(Junto(c), "NOVAMAS"))];

    static HashSet<string> Palabras(string carpeta) => [.. Regex.Split(Clientes.Normal(Path.GetFileName(carpeta)), "[^A-ZÑ]+")
        .Where(p => p.Length > 1 && p is not ("DE" or "DEL" or "LA" or "LOS" or "SRL" or "SA" or "SAS" or "INFOCONTROL"))];

    /// <summary>A qué carpeta de la de los clientes corresponde cada una de InfoControl: la que tiene las mismas palabras, o
    /// si no hay, la que tiene todas las de la otra («ELENA MARIA SOSA PAZ» y «SOSA ELENA»). Si son varias, la
    /// que ninguna otra tomó: «LOPEZ», con «ANA» ya de «LOPEZ ANA LUZ», es el otro LOPEZ. null: ninguna, o más de
    /// una.</summary>
    public static Dictionary<string, string?> Cruzar(IReadOnlyList<string> deInfoControl, IReadOnlyList<string> clientes)
    {
        var suyas = clientes.ToDictionary(k => k, Palabras);
        var candidatos = deInfoControl.ToDictionary(c => c, c =>
        {
            var p = Palabras(c);
            if (p.Count == 0) return [];
            var iguales = clientes.Where(k => suyas[k].SetEquals(p)).ToList();
            return iguales.Count > 0 ? iguales : clientes.Where(k => suyas[k].Count > 0 && (suyas[k].IsSubsetOf(p) || p.IsSubsetOf(suyas[k]))).ToList();
        });
        var tomados = new HashSet<string>();
        for (var cambio = true; cambio;)
        {
            cambio = false;
            foreach (var ks in candidatos.Values.Where(ks => ks.Count == 1)) cambio |= tomados.Add(ks[0]);
            foreach (var ks in candidatos.Values.Where(ks => ks.Count > 1)) cambio |= ks.RemoveAll(tomados.Contains) > 0;
        }
        return candidatos.ToDictionary(c => c.Key, c => c.Value.Count == 1 ? c.Value[0] : null);
    }

    /// <summary>El certificado de cobertura de un mes, en la carpeta de InfoControl del cliente: un PDF con «CERT» y «ART» en
    /// el nombre («CERT ART 09 2026», «cert_ART NOMINA», «CertificadodeCoberturA ART»), en la carpeta del mes («09 2026»,
    /// «092026», también adentro de una «2026») o más adentro, como «SUBIR INFO». El de la cláusula de no repetición, solo
    /// si no hay otro: no siempre nombra a todos. Si hay varios, el más nuevo. null si no está.</summary>
    public static string? Certificado(string carpeta, int mes, int anio)
    {
        bool DelMes(string c) => Clientes.EsDelMes(Path.GetFileName(c), mes, anio) || Junto(c) == $"{mes:00}{anio}";
        var meses = Subcarpetas(carpeta).Concat(Subcarpetas(carpeta).Where(c => Junto(c) == $"{anio}").SelectMany(Subcarpetas)).Where(DelMes);
        return meses.SelectMany(Clientes.Archivos).Where(f => Clientes.EsPdf(f) && EsCertificado(f.Name))
            .OrderBy(f => Clientes.Normal(f.Name).Contains("REPETICION")).ThenByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault()?.FullName;
    }

    // Con «CERT» solo no alcanza: en InfoControl también están el «…_cert.pdf» de cada empleado y el «CERTIFICADO PYME».
    static bool EsCertificado(string nombre)
    {
        var n = Regex.Replace(Clientes.Normal(Path.GetFileNameWithoutExtension(nombre)), "[^A-Z0-9]+", " ");
        return n.Contains("CERT") && Regex.IsMatch(n, @"\bART\d?\b");
    }

    /// <summary>Los CUIL de las personas en el texto de un certificado (los que empiezan con 2): sin el CUIT del empleador, que
    /// puede ser una persona, ni los de empresas, que aparecen como asegurado, aseguradora o productor.</summary>
    // Con guiones y también los 11 números seguidos: así los escriben casi todas las aseguradoras (cinco de seis certificados
    // mirados el 18/12/2026), y solo con guiones uno de ellos parecía una imagen.
    public static HashSet<string> Cubiertos(string texto, string? cuit) =>
        [.. Recibos.Cuils(texto)
            .Concat(Regex.Matches(texto, @"(?<!\d)(2\d)(\d{8})(\d)(?!\d)").Select(m => $"{m.Groups[1]}-{m.Groups[2]}-{m.Groups[3]}").Where(Recibos.CuilValido))
            .Where(c => c != cuit && c.StartsWith('2'))];

    /// <summary>El certificado contra la hoja del cliente: los que van y no figuran, y cuántos figuran sin estar en la nómina
    /// (bajas de antes que siguen cubiertas, o los del PER). Los que se fueron en el mes pueden estar o no.</summary>
    public static (List<Fila> Faltan, int DeMas) Comparar(Hoja h, IReadOnlySet<string> cubiertos) =>
        ([.. h.Filas.Where(f => f.Va && !cubiertos.Contains(f.Cuil))], cubiertos.Count(c => !h.Filas.Any(f => f.Cuil == c)));

    /// <summary>«NOV.26»: como titula el estudio la columna del mes.</summary>
    public static string Columna(int mes, int anio) => $"{Clientes.NombreMes(mes)[..3]}.{anio % 100:00}";

    /// <summary>Cómo se llama el archivo, como los que arma el estudio («11 2026 ART Y SEGURO INFOCONTROL.xlsx»).</summary>
    public static string Archivo(int mes, int anio) => $"{mes:00} {anio} ART Y SEGURO INFOCONTROL.xlsx";

    // ---- El libro de Excel ----

    // Los colores: el petróleo de los títulos y encabezados, el verde de las altas y el ámbar de las bajas, con un fondo
    // claro de su color; los separadores, grises apenas azulados.
    const string Petroleo = "FF12505F", Tinta = "FF1F2A30", Gris = "FF5B6770", GrisClaro = "FF8A969D", Separador = "FFD3DDE1",
        Verde = "FF1B6E3A", FondoVerde = "FFE6F4EA", Ambar = "FF8A5300", FondoAmbar = "FFFDF1DC", PestanaAmbar = "FFE8A33D";

    // Los estilos de las celdas, por su número en cellXfs (ver Estilos).
    const int Titulo = 1, Subtitulo = 2, Encabezado = 3, EncabezadoCentro = 4, Texto = 5, Centro = 6, Si = 7, Alta = 8,
        Baja = 9, Vinculo = 10, Numero = 11, Total = 12, TotalCentro = 13, Nota = 14, Volver = 15, TituloCliente = 16;

    static string Estilos()
    {
        string Fuente(double tam, string color, bool negrita = false, bool cursiva = false, bool subrayado = false) =>
            $"<font>{(negrita ? "<b/>" : "")}{(cursiva ? "<i/>" : "")}{(subrayado ? "<u/>" : "")}<sz val=\"{tam.ToString(CultureInfo.InvariantCulture)}\"/><color rgb=\"{color}\"/><name val=\"Calibri\"/><family val=\"2\"/></font>";
        string[] fuentes =
        [
            Fuente(11, Tinta), Fuente(20, Petroleo, negrita: true), Fuente(10, Gris), Fuente(10, "FFFFFFFF", negrita: true),
            Fuente(11, Petroleo, negrita: true), Fuente(10, Verde, negrita: true), Fuente(10, Ambar, negrita: true),
            Fuente(11, Petroleo, subrayado: true), Fuente(10, GrisClaro), Fuente(11, Tinta, negrita: true),
            Fuente(9, GrisClaro, cursiva: true), Fuente(18, Petroleo, negrita: true),
        ];
        string Relleno(string color) => $"<fill><patternFill patternType=\"solid\"><fgColor rgb=\"{color}\"/><bgColor indexed=\"64\"/></patternFill></fill>";
        // Los dos primeros los exige Excel así, aunque no se usen.
        string[] rellenos = ["<fill><patternFill patternType=\"none\"/></fill>", "<fill><patternFill patternType=\"gray125\"/></fill>",
            Relleno(Petroleo), Relleno(FondoVerde), Relleno(FondoAmbar)];
        string[] bordes =
        [
            "<border><left/><right/><top/><bottom/><diagonal/></border>",
            $"<border><left/><right/><top/><bottom style=\"thin\"><color rgb=\"{Separador}\"/></bottom><diagonal/></border>",
            $"<border><left/><right/><top style=\"medium\"><color rgb=\"{Petroleo}\"/></top><bottom/><diagonal/></border>",
        ];
        string Xf(int fuente, int relleno, int borde, string horizontal = "general", int sangria = 0) =>
            $"<xf numFmtId=\"0\" fontId=\"{fuente}\" fillId=\"{relleno}\" borderId=\"{borde}\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\">" +
            $"<alignment horizontal=\"{horizontal}\" vertical=\"center\"{(sangria > 0 ? $" indent=\"{sangria}\"" : "")}/></xf>";
        string[] xfs =
        [
            Xf(0, 0, 0),                     // 0: lo de siempre
            Xf(1, 0, 0),                     // Titulo
            Xf(2, 0, 0),                     // Subtitulo
            Xf(3, 2, 0, "left", 1),          // Encabezado
            Xf(3, 2, 0, "center"),           // EncabezadoCentro
            Xf(0, 0, 1, "left", 1),          // Texto
            Xf(0, 0, 1, "center"),           // Centro
            Xf(4, 0, 1, "center"),           // Si
            Xf(5, 3, 1, "center"),           // Alta
            Xf(6, 4, 1, "center"),           // Baja
            Xf(7, 0, 1, "left", 1),          // Vinculo
            Xf(8, 0, 1, "center"),           // Numero
            Xf(9, 0, 2, "left", 1),          // Total
            Xf(9, 0, 2, "center"),           // TotalCentro
            Xf(10, 0, 0),                    // Nota
            Xf(7, 0, 0, "right"),            // Volver
            Xf(11, 0, 0),                    // TituloCliente
        ];
        return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
            $"<fonts count=\"{fuentes.Length}\">{string.Concat(fuentes)}</fonts>" +
            $"<fills count=\"{rellenos.Length}\">{string.Concat(rellenos)}</fills>" +
            $"<borders count=\"{bordes.Length}\">{string.Concat(bordes)}</borders>" +
            "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
            $"<cellXfs count=\"{xfs.Length}\">{string.Concat(xfs)}</cellXfs>" +
            "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>";
    }

    // Lo que no puede ir en un XML (un carácter de control que dejó un OCR) se saca; lo demás, escapado.
    static string Esc(string s) => Regex.Replace(s, @"[\x00-\x08\x0B\x0C\x0E-\x1F]", "")
        .Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    static string Celda(string donde, string? texto, int estilo) => texto is null
        ? $"<c r=\"{donde}\" s=\"{estilo}\"/>"
        : $"<c r=\"{donde}\" s=\"{estilo}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Esc(texto)}</t></is></c>";

    // Con la fórmula va también su resultado: así se ve bien aunque el programa que lo abra no recalcule.
    static string Cuenta(string donde, int valor, int estilo, string? formula = null) =>
        $"<c r=\"{donde}\" s=\"{estilo}\">{(formula is null ? "" : $"<f>{Esc(formula)}</f>")}<v>{valor}</v></c>";

    static string Renglon(int fila, double alto, params string[] celdas) =>
        $"<row r=\"{fila}\" ht=\"{alto.ToString(CultureInfo.InvariantCulture)}\" customHeight=\"1\">{string.Concat(celdas)}</row>";

    // Una hoja: el orden de los elementos lo fija el formato, y Excel pide reparar el archivo si cambia.
    static string XmlDeHoja(bool primera, string? pestana, double[] anchos, IEnumerable<string> filas, string[] unidas, IEnumerable<(string Donde, string Hacia, string Texto)> vinculos) =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
        "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
        $"<sheetPr>{(pestana is null ? "" : $"<tabColor rgb=\"{pestana}\"/>")}<pageSetUpPr fitToPage=\"1\"/></sheetPr>" +
        $"<sheetViews><sheetView{(primera ? " tabSelected=\"1\"" : "")} showGridLines=\"0\" workbookViewId=\"0\"><pane ySplit=\"4\" topLeftCell=\"A5\" activePane=\"bottomLeft\" state=\"frozen\"/>" +
        "<selection pane=\"bottomLeft\" activeCell=\"A5\" sqref=\"A5\"/></sheetView></sheetViews>" +
        "<sheetFormatPr defaultRowHeight=\"15\"/>" +
        $"<cols>{string.Concat(anchos.Select((a, i) => $"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{a.ToString(CultureInfo.InvariantCulture)}\" customWidth=\"1\"/>"))}</cols>" +
        $"<sheetData>{string.Concat(filas)}</sheetData>" +
        $"<mergeCells count=\"{unidas.Length}\">{string.Concat(unidas.Select(u => $"<mergeCell ref=\"{u}\"/>"))}</mergeCells>" +
        // Sin vínculos no va el elemento: vacío, Excel lo da por roto.
        (vinculos.Any() ? $"<hyperlinks>{string.Concat(vinculos.Select(v => $"<hyperlink ref=\"{v.Donde}\" location=\"{Esc(v.Hacia)}\" display=\"{Esc(v.Texto)}\"/>"))}</hyperlinks>" : "") +
        "<pageMargins left=\"0.5\" right=\"0.5\" top=\"0.6\" bottom=\"0.6\" header=\"0.3\" footer=\"0.3\"/>" +
        "<pageSetup paperSize=\"9\" orientation=\"portrait\" fitToWidth=\"1\" fitToHeight=\"0\"/></worksheet>";

    /// <summary>Los nombres de las hojas como los acepta Excel: hasta 31 letras, sin []:*?/\ y distintos entre sí, sin
    /// importar mayúsculas. «Resumen» es la primera.</summary>
    public static List<string> NombresDeHojas(IEnumerable<string> clientes)
    {
        var usados = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Resumen" };
        var nombres = new List<string>();
        foreach (var c in clientes)
        {
            var limpio = Regex.Replace(c, @"[\[\]:*?/\\]", " ").Trim().Trim('\'').Trim();
            if (limpio.Length == 0) limpio = "Cliente";
            var nombre = limpio.Length > 31 ? limpio[..31].TrimEnd() : limpio;
            for (var n = 2; !usados.Add(nombre); n++)
                nombre = $"{(limpio.Length > 28 ? limpio[..28].TrimEnd() : limpio)} {n}";
            nombres.Add(nombre);
        }
        return nombres;
    }

    // Una hoja en una fórmula o un vínculo: entre comillas simples, y las de adentro, dobles.
    static string Ref(string hoja, string celda) => $"'{hoja.Replace("'", "''")}'!{celda}";

    /// <summary>El libro: el resumen adelante, con un vínculo a cada hoja, y una hoja por cliente con los empleados que van
    /// al certificado. Escrito a mano (un ZIP con XML adentro) para no sumar una biblioteca por un archivo.</summary>
    public static byte[] Libro(int mes, int anio, IReadOnlyList<Hoja> hojas, DateTime hoy)
    {
        var columna = Columna(mes, anio);
        var nombreMes = Clientes.NombreMes(mes).ToLowerInvariant();
        var mesTitulo = $"{char.ToUpperInvariant(nombreMes[0])}{nombreMes[1..]} {anio}";
        var nombres = NombresDeHojas(hojas.Select(h => h.Cliente));
        var partes = new List<(string Ruta, string Xml)>();

        // El resumen: cada cliente con su CUIT, cuántos van (contados de su hoja, así siguen bien si el estudio borra a
        // alguien) y lo que cambió en el mes.
        var filas = new List<string>
        {
            Renglon(1, 36, Celda("A1", "ART y seguro · InfoControl", Titulo)),
            Renglon(2, 18, Celda("A2", $"{mesTitulo} · {hojas.Count} {(hojas.Count == 1 ? "cliente" : "clientes")} · con la nómina de ARCA de cada uno", Subtitulo)),
            Renglon(3, 10),
            Renglon(4, 24, Celda("A4", "CLIENTE", Encabezado), Celda("B4", "CUIT", EncabezadoCentro), Celda("C4", "EMPLEADOS", EncabezadoCentro), Celda("D4", "NOVEDADES", Encabezado)),
        };
        var vinculos = new List<(string, string, string)>();
        for (var i = 0; i < hojas.Count; i++)
        {
            var h = hojas[i];
            var f = 5 + i;
            var altas = h.Filas.Count(x => x.Novedad?.StartsWith("alta") == true);
            var bajas = h.Filas.Count(x => !x.Va);
            var novedades = string.Join(" · ", new[]
            {
                altas == 0 ? "" : altas == 1 ? "1 alta" : $"{altas} altas",
                bajas == 0 ? "" : bajas == 1 ? "1 baja para decidir" : $"{bajas} bajas para decidir",
            }.Where(s => s.Length > 0));
            filas.Add(Renglon(f, 20, Celda($"A{f}", h.Cliente, Vinculo), Celda($"B{f}", h.Cuit ?? "", Centro),
                Cuenta($"C{f}", h.Filas.Count(x => x.Va), Centro, $"COUNTIF({Ref(nombres[i], "$D$5:$D$1000")},\"SI\")"), Celda($"D{f}", novedades, Texto)));
            vinculos.Add(($"A{f}", Ref(nombres[i], "A1"), h.Cliente));
        }
        var fin = 4 + hojas.Count;
        filas.Add(Renglon(fin + 1, 22, Celda($"A{fin + 1}", "Total", Total), Celda($"B{fin + 1}", null, Total),
            Cuenta($"C{fin + 1}", hojas.Sum(h => h.Filas.Count(x => x.Va)), TotalCentro, hojas.Count == 0 ? null : $"SUM(C5:C{fin})"), Celda($"D{fin + 1}", null, Total)));
        filas.Add(Renglon(fin + 3, 16, Celda($"A{fin + 3}", $"Armada por Organizador de Recibos el {hoy:dd/MM/yyyy} con las nóminas de ARCA de {nombreMes} de {anio}.", Nota)));
        partes.Add(("xl/worksheets/sheet1.xml", XmlDeHoja(true, Petroleo, [38, 17, 13, 34], filas, ["A1:D1", "A2:D2"], vinculos)));

        // Cada cliente: la nómina del mes, por orden alfabético, con «SI» en los que van y lo que cambió en el mes.
        for (var i = 0; i < hojas.Count; i++)
        {
            var h = hojas[i];
            filas =
            [
                Renglon(1, 32, Celda("A1", h.Cliente, TituloCliente), Celda("E1", "← Resumen", Volver)),
                Renglon(2, 18, Celda("A2", $"{(h.Cuit is null ? "" : $"CUIT {h.Cuit} · ")}nómina de ARCA de {nombreMes} de {anio}", Subtitulo)),
                Renglon(3, 10),
                Renglon(4, 24, Celda("A4", "N°", EncabezadoCentro), Celda("B4", "EMPLEADO", Encabezado), Celda("C4", "CUIL", EncabezadoCentro),
                    Celda("D4", columna, EncabezadoCentro), Celda("E4", "NOVEDAD", EncabezadoCentro)),
            ];
            for (var k = 0; k < h.Filas.Count; k++)
            {
                var x = h.Filas[k];
                var f = 5 + k;
                filas.Add(Renglon(f, 20, Cuenta($"A{f}", k + 1, Numero), Celda($"B{f}", x.Nombre, Texto), Celda($"C{f}", x.Cuil, Centro),
                    Celda($"D{f}", x.Va ? "SI" : null, x.Va ? Si : Centro),
                    Celda($"E{f}", x.Novedad, x.Novedad is null ? Centro : x.Va ? Alta : Baja)));
            }
            var ultima = 4 + h.Filas.Count;
            filas.Add(Renglon(ultima + 1, 22, Celda($"A{ultima + 1}", null, Total), Celda($"B{ultima + 1}", "Van al certificado", Total), Celda($"C{ultima + 1}", null, Total),
                Cuenta($"D{ultima + 1}", h.Filas.Count(x => x.Va), TotalCentro, h.Filas.Count == 0 ? null : $"COUNTIF(D5:D{ultima},\"SI\")"), Celda($"E{ultima + 1}", null, Total)));
            if (h.Filas.Any(x => !x.Va))
                filas.Add(Renglon(ultima + 3, 16, Celda($"B{ultima + 3}", "Sin «SI»: se fue en el mes.", Nota)));
            partes.Add(($"xl/worksheets/sheet{i + 2}.xml", XmlDeHoja(false, h.Filas.Any(x => !x.Va) ? PestanaAmbar : null, [6, 38, 17, 10, 16], filas,
                ["A1:D1", "A2:E2"], [("E1", Ref("Resumen", "A1"), "Resumen")])));
        }

        var hojasXml = string.Concat(new[] { "Resumen" }.Concat(nombres).Select((n, i) => $"<sheet name=\"{Esc(n)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>"));
        var cuantas = hojas.Count + 1;
        partes.Add(("[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
            "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
            "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
            string.Concat(Enumerable.Range(1, cuantas).Select(i => $"<Override PartName=\"/xl/worksheets/sheet{i}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>")) +
            "</Types>"));
        partes.Add(("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>"));
        partes.Add(("xl/workbook.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
            $"<bookViews><workbookView activeTab=\"0\"/></bookViews><sheets>{hojasXml}</sheets><calcPr calcId=\"191029\" fullCalcOnLoad=\"1\"/></workbook>"));
        partes.Add(("xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            string.Concat(Enumerable.Range(1, cuantas).Select(i => $"<Relationship Id=\"rId{i}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i}.xml\"/>")) +
            $"<Relationship Id=\"rId{cuantas + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>"));
        partes.Add(("xl/styles.xml", Estilos()));

        using var memoria = new MemoryStream();
        using (var zip = new ZipArchive(memoria, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (ruta, xml) in partes)
            {
                using var s = zip.CreateEntry(ruta, CompressionLevel.Optimal).Open();
                s.Write(new UTF8Encoding(false).GetBytes(xml));
            }
        return memoria.ToArray();
    }
}
