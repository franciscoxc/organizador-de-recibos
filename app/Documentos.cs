using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;

// Los papeles que no son recibos y que el estudio guarda todos los meses con los sueldos de cada cliente: la nómina, el F931 y
// su acuse, el VEP, la declaración y la boleta de la obra social, la constancia de alícuotas de la ART. Bajan de ARCA o de la
// SRT como PDF con texto, que dice qué son, de qué CUIT y de qué período. Descargas los lleva adonde el cliente tiene el último
// del mismo tipo, con el nombre que le puso el estudio a ese llevado al período nuevo: cada cliente se ordena a su manera
// («SUSS Y SIND», la carpeta del mes…), y el nombre no sirve para saber qué es un papel (en noviembre de 2026, el mismo
// cliente tenía el F931 de octubre como «SUSS 10 2026» y el de noviembre como «SUSS F931 11-2026»).

/// <summary>Un papel reconocido por su texto. Tipo: qué es, como lo dice la app («F931», «VEP de cargas sociales»). Cuit: el del
/// empleador, «30-71234567-1», o null si no se lee. Mes y Anio: el período que declara o paga; 0 si no se lee.</summary>
public record Documento(string Tipo, string? Cuit, int Mes, int Anio)
{
    /// <summary>Lo que dice de la ART: la constancia y el F931 (ver Art).</summary>
    public Art? Art { get; init; }
    /// <summary>La rectificativa del F931 (0, la original): otro papel del mismo período, que también se guarda.</summary>
    public int Secuencia { get; init; }
    /// <summary>Lo que dice, sin espacios, fechas ni horas (la de impresión cambia cada vez que se baja): dos VEP del mismo mes por
    /// otro importe son dos papeles. En la constancia de la ART no va: pedida otro día es la misma.</summary>
    public string? Texto { get; init; }
}

/// <summary>De la constancia de alícuotas: la ART, su alícuota (variable, en %), si la SRT dice que no tiene ninguna («Sin»), y
/// cuándo se pidió. Del F931: la alícuota que usó y la remuneración sobre la que la calculó (ConArt).</summary>
public record Art(string? Aseguradora, decimal? Alicuota, bool Sin = false, DateTime? Pedida = null, decimal? ConArt = null);

public enum Gravedad { Ninguna, Atencion, Grave }

/// <summary>Un renglón sobre la ART de un cliente: el texto entero, uno corto para la lista («subió la ART») y qué tan grave es.</summary>
public record AvisoArt(string Texto, string Corto, Gravedad Gravedad);

/// <summary>Un papel de la carpeta de descargas con adónde va: el cliente (su carpeta) y su ruta en Z, con su nombre.
/// EnSuCarpeta: ya estaba guardado, y Destino es ese. Hojas: las del original, para mirarlo.</summary>
public record Papel(string Cliente, Documento Doc, string Original, string Destino, bool EnSuCarpeta, List<Hallazgo> Hojas)
{
    /// <summary>De una constancia de la ART: cómo viene comparada con la anterior (ver Documentos.Avisos), y el texto para
    /// mandarle al cliente si subió.</summary>
    public List<AvisoArt> Avisos { get; init; } = [];
    public string? ParaElCliente { get; init; }
}

public static class Documentos
{
    public const string Nomina = "nómina", F931 = "F931", Acuse = "acuse del F931", Alicuota = "constancia de la ART";

    /// <summary>Qué papel es, por su texto (alcanza la primera hoja), o null si no es ninguno de los que se conocen.</summary>
    public static Documento? Reconocer(string texto)
    {
        var n = Regex.Replace(Clientes.Normal(texto), @"\s+", " ");
        var tipo = n.Contains("CONSTANCIA DE ALICUOTAS") ? Alicuota
            : n.Contains("CONSULTA DE NOMINA") ? Nomina
            // ponytail-keep: el formulario por su versión («931 v4700»), no por su rótulo. PdfPig lee «931 v4700 - EMPLEADOR DJ
            // Formulario: MENSUAL-SUSS», y con «Formulario: 931» los acuses reales iban a «REVISAR» («no dice de qué mes es»).
            : n.Contains("ACUSE DE RECIBO DE DJ") && Regex.IsMatch(n, @"\b931 V\d+\b") ? Acuse
            // Sin depender del orden de las palabras, que cambia según quién lee el PDF.
            : n.Contains("DECLARACION JURADA") && Regex.IsMatch(n, @"\b931\b") && (n.Contains("S.U.S.S") || n.Contains("SUSS")) ? F931
            : n.Contains("VOLANTE ELECTRONICO DE PAGO") || n.Contains("VEP COMPROBANTE DE PAGO") ? Vep(n)
            : Regex.Match(n, @"CONTRIBUCION A INGRESAR A LA OBRA SOCIAL ([A-Z][A-Z.]*)") is { Success: true } os ? $"DDJJ de {os.Groups[1].Value}"
            : n.Contains("COMPROBANTE VALIDO PARA PAGAR POR PAGO FACIL") ? "boleta de la obra social"
            : null;
        if (tipo is null) return null;
        var (mes, anio) = Periodo(n, tipo);
        return new(tipo, Cuit(n), mes, anio)
        {
            Art = tipo == Alicuota ? DeLaConstancia(n) : tipo == F931 ? DelF931(n) : null,
            Texto = tipo == Alicuota ? null : Regex.Replace(n, @"\d{1,2}/\d{1,2}/\d{4}|\d{1,2}:\d{2}(:\d{2})?|\s", ""),
            Secuencia = tipo == F931 && Regex.Match(n, @"RECT\. \(1/9\):? ?(\d)") is { Success: true } r ? int.Parse(r.Groups[1].Value) : 0,
        };
    }

    // «ART: FED. PATRONAL Alícuota: Variable: 2.881% / Suma fija: $0.00», o «El CUIT consultado: … no tiene afiliación vigente».
    // La alícuota viene con punto o con coma según el día (en 2026, 9 de 334 con coma).
    static Art DeLaConstancia(string n) => new(
        Regex.Match(n, @"\bART: ?(.+?) ALICUOTA") is { Success: true } a ? a.Groups[1].Value.Trim() : null,
        Regex.Match(n, @"VARIABLE: ?(\d+(?:[.,]\d+)?) ?%") is { Success: true } v ? decimal.Parse(v.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture) : null,
        n.Contains("NO TIENE AFILIACION VIGENTE"),
        Pedida(n));

    // Solo una fecha que existe: un 19 leído donde iba el mes no puede frenar toda la carpeta.
    static DateTime? Pedida(string n) => Regex.Match(n, @"FECHA Y HORA DE SOLICITUD:? ?(\d{1,2}/\d{1,2}/20\d{2})") is { Success: true } f
        && DateTime.TryParseExact(f.Groups[1].Value, "d/M/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    // «Remun. con ART 7.780.356,92224.152,08»: la remuneración y lo variable de la ART, pegados. La alícuota que usó es su cociente
    // (en noviembre de 2026, en los 168 F931 con constancia, igual a la de la constancia con tres decimales).
    static Art? DelF931(string n)
    {
        if (Regex.Match(n, @"REMUN\. CON ART:? ?(\d{1,3}(?:\.\d{3})*,\d\d) ?(\d{1,3}(?:\.\d{3})*,\d\d)") is not { Success: true } m) return null;
        var (conArt, variable) = (Pesos(m.Groups[1].Value), Pesos(m.Groups[2].Value));
        return new(null, conArt > 0 ? Math.Round(100 * variable / conArt, 3) : null, ConArt: conArt);
    }

    static decimal Pesos(string s) => decimal.Parse(s.Replace(".", "").Replace(',', '.'), CultureInfo.InvariantCulture);

    /// <summary>Si son el mismo papel: la constancia pedida otro día que dice lo mismo, también.</summary>
    public static bool Igual(Documento a, Documento b) =>
        a with { Art = a.Art is { } x ? x with { Pedida = null } : null } == b with { Art = b.Art is { } y ? y with { Pedida = null } : null };

    static readonly CultureInfo Ar = CultureInfo.GetCultureInfo("es-AR");
    static string Pct(decimal d) => $"{d.ToString("0.###", Ar)} %";
    static string Plata(decimal d) => $"$ {Math.Abs(d).ToString("N0", Ar)}";
    static string MesDe(Documento d) => Clientes.NombreMes(d.Mes).ToLowerInvariant();

    /// <summary>La constancia de la ART de un mes («doc») contra la anterior del cliente («antes», null si no hay): si no tiene
    /// ART, si cambió de ART, si subió o bajó. «conArt»: la remuneración de su último F931, para decir cuánto cambia por mes.
    /// Si subió, también el texto para mandarle al cliente.</summary>
    // Una suba de la ART no la ve nadie hasta que el cliente pregunta por qué el VEP vino más alto: en noviembre de 2026,
    // Federación Patronal subió a diez clientes casi un 50 % de una vez.
    public static (List<AvisoArt> Avisos, string? ParaElCliente) Comparar(Documento doc, Documento? antes, decimal? conArt)
    {
        var avisos = new List<AvisoArt>();
        if (doc.Art is not { } art) return (avisos, null);
        var mes = MesDe(doc);
        if (art.Sin)
        {
            var tenia = antes?.Art is { Sin: false, Aseguradora: { } a } ? $" En {MesDe(antes)} tenía {a}." : "";
            avisos.Add(new($"Sin ART vigente: la constancia de {mes} dice que no tiene afiliación.{tenia} Si un empleado tiene un accidente, responde el empleador.",
                "sin ART vigente", Gravedad.Grave));
            return (avisos, null);
        }
        if (art.Alicuota is not { } nueva) return (avisos, null);
        var cual = art.Aseguradora is { } esta ? $"{esta}, " : "";
        if (antes?.Art is not { } previa)
        {
            avisos.Add(new($"ART de {mes}: {cual}{Pct(nueva)}.", "", Gravedad.Ninguna));
            return (avisos, null);
        }
        var mesAntes = MesDe(antes);
        if (previa.Sin)
        {
            avisos.Add(new($"ART de {mes}: {cual}{Pct(nueva)}. En {mesAntes} no tenía.", "", Gravedad.Ninguna));
            return (avisos, null);
        }
        var cambio = previa.Aseguradora is { } vieja && art.Aseguradora is { } nuevaArt && !string.Equals(vieja, nuevaArt, StringComparison.OrdinalIgnoreCase);
        if (cambio) avisos.Add(new($"Cambió de ART: de {previa.Aseguradora} en {mesAntes} a {art.Aseguradora} en {mes}.", "cambió de ART", Gravedad.Atencion));
        if (previa.Alicuota is not { } antesPct || antesPct == nueva)
        {
            // «La misma de octubre» se leía como que la constancia era la de octubre, y que faltaba la del mes (18/12/2026).
            if (!cambio) avisos.Add(new($"ART de {mes}: {cual}{Pct(nueva)}, igual que en {mesAntes}.", "", Gravedad.Ninguna));
            return (avisos, null);
        }
        var diferencia = conArt is > 0 ? Math.Round((nueva - antesPct) / 100 * conArt.Value) : (decimal?)null;
        var porMes = diferencia is { } d ? $": unos {Plata(d)} {(d > 0 ? "más" : "menos")} por mes con los sueldos de ahora" : "";
        var sube = nueva > antesPct;
        avisos.Add(new($"{(sube ? "Subió" : "Bajó")} la alícuota de la ART: de {Pct(antesPct)} en {mesAntes} a {Pct(nueva)} en {mes}{porMes}.",
            sube ? "subió la ART" : "bajó la ART", sube ? Gravedad.Atencion : Gravedad.Ninguna));
        if (!sube) return (avisos, null);
        var queCambio = cambio ? $"la ART nueva, {art.Aseguradora}, cobra {Pct(nueva)} de los sueldos, y la anterior cobraba {Pct(antesPct)}"
            : $"la ART{(art.Aseguradora is { } nombre ? $" ({nombre})" : "")} subió la alícuota: pasó de {Pct(antesPct)} a {Pct(nueva)} de los sueldos";
        return (avisos, $"Te aviso que {queCambio}. Por eso el VEP de las cargas sociales de {mes} viene más alto que el de {mesAntes}{porMes}. " +
            "No es un cambio en la liquidación: la alícuota la fija la ART.");
    }

    /// <summary>La ART de un cliente en un mes, para su panel: la constancia que está en la carpeta del mes («delMes»: sus
    /// papeles, de DeLaCarpeta) cruzada con el F931 del mes y comparada con la última de «antes» (los papeles de sus meses
    /// anteriores). «cuit»: el del cliente, el de su nómina; null si no se sabe. Vacía si no hay nada de la ART.</summary>
    public static (List<AvisoArt> Avisos, string? ParaElCliente) DelMes(int mes, int anio, string? cuit, IReadOnlyList<Documento> delMes, IReadOnlyList<Documento> antes)
    {
        var nombreMes = Clientes.NombreMes(mes).ToLowerInvariant();
        // La rectificativa, si hay: es la que vale.
        var f931 = delMes.Where(d => d.Tipo == F931 && d.Mes == mes && d.Anio == anio).MaxBy(d => d.Secuencia);
        cuit ??= f931?.Cuit;
        // La que está en la carpeta del mes, aunque se haya pedido otro día: el lugar lo eligió el estudio. Si hay dos, la última.
        var constancia = delMes.Where(d => d.Tipo == Alicuota).MaxBy(d => d.Art?.Pedida ?? DateTime.MinValue);
        if (constancia is null)
            return f931 is not null && antes.Any(d => d.Tipo == Alicuota)
                ? ([new($"Falta la constancia de la ART de {nombreMes}: el F931 ya está, y los meses anteriores la tenían.", "falta la constancia de la ART", Gravedad.Atencion)], null)
                : ([], null);
        // En noviembre de 2026, la de un cliente se pidió con el CUIT de la persona que entró a la SRT, y decía «sin ART».
        if (cuit is not null && constancia.Cuit is { } otro && otro != cuit)
            return ([new($"La constancia de la ART de {nombreMes} es del CUIT {otro}, no del de este cliente ({cuit}): hay que pedirla de nuevo con el suyo.",
                "constancia de otro CUIT", Gravedad.Grave)], null);
        var anterior = antes.Where(d => d.Tipo == Alicuota && d.Mes > 0 && d.Cuit == constancia.Cuit).MaxBy(d => (d.Anio, d.Mes, d.Art?.Pedida ?? DateTime.MinValue));
        var conArt = f931?.Art?.ConArt ?? antes.Where(d => d.Tipo == F931 && d.Art?.ConArt > 0).MaxBy(d => (d.Anio, d.Mes))?.Art?.ConArt;
        var (avisos, texto) = Comparar(constancia with { Mes = mes, Anio = anio }, anterior, conArt);
        if (f931?.Art?.Alicuota is not { } usada || constancia.Art is not { } art) return (avisos, texto);
        if (art.Sin)
        {
            if (usada > 0) avisos.Add(new($"El F931 de {nombreMes} igual declara {Pct(usada)} de ART.", "", Gravedad.Grave));
        }
        else if (art.Alicuota is { } debida)
        {
            // La del F931 sale de dividir dos importes redondeados al centavo: la de la constancia tiene tres decimales.
            if (Math.Abs(usada - debida) < 0.0015m) avisos.Add(new($"El F931 de {nombreMes} usó esa alícuota.", "", Gravedad.Ninguna));
            else
            {
                var plata = f931.Art.ConArt is > 0 ? $", unos {Plata((debida - usada) / 100 * f931.Art.ConArt.Value)} por mes" : "";
                avisos.Add(new($"El F931 de {nombreMes} usó {Pct(usada)} y la constancia dice {Pct(debida)}: " +
                    (usada < debida ? $"se declaró de menos{plata}, y la ART puede reclamar la diferencia." : $"se declaró de más{plata}."),
                    "el F931 no usó la alícuota de la ART", Gravedad.Grave));
            }
        }
        return (avisos, texto);
    }

    /// <summary>DelMes con los papeles de la carpeta del mes de un cliente y los de sus dos meses anteriores. «cliente»: su
    /// carpeta, la del año de «mes».</summary>
    public static (List<AvisoArt> Avisos, string? ParaElCliente) DelCliente(string cliente, string carpetaMes, int mes, int anio, string? cuit)
    {
        var delMes = DeLaCarpeta(carpetaMes).Select(d => d.Doc).ToList();
        // Sin nada de la ART en el mes no se miran los anteriores: son decenas de PDF por mes, en la unidad del estudio.
        if (!delMes.Any(d => d.Tipo is Alicuota or F931)) return ([], null);
        var antes = Meses(mes, anio, 3).Skip(1)
            .Select(x => Clientes.CarpetaDelMes(Clientes.RaizDelAnio(cliente, x.Anio), x.Mes, x.Anio))
            .Where(c => c is not null).SelectMany(c => DeLaCarpeta(c!).Select(d => d.Doc)).ToList();
        return DelMes(mes, anio, cuit, delMes, antes);
    }

    /// <summary>«un F931», «una nómina», «una constancia de la ART».</summary>
    public static string Uno(string tipo) => (Regex.IsMatch(tipo, "^(nómina|DDJJ|boleta|constancia)") ? "una " : "un ") + tipo;

    // El VEP dice qué paga en «Tipo de Pago»: el de las cargas sociales, «Empleadores SICOSS - Saldo DJ». El comprobante de uno
    // ya pagado es otro papel, que el estudio guarda aparte.
    static string Vep(string n)
    {
        var pagado = n.Contains("VEP COMPROBANTE DE PAGO") ? " pagado" : "";
        var que = Regex.Match(n, @"TIPO DE PAGO:? ?(.+?) (DESCRIPCION|CUIT|CONCEPTO)\b") is { Success: true } m ? m.Groups[1].Value : "";
        return que.Contains("SICOSS") || que.Contains("EMPLEADOR") ? $"VEP{pagado} de cargas sociales"
            : que.Length > 0 ? $"VEP{pagado} de {que.ToLowerInvariant()}" : $"VEP{pagado}";
    }

    static (int Mes, int Anio) Periodo(string n, string tipo)
    {
        // La constancia de la ART no trae período: se pide para presentar el F931 del mes anterior. En noviembre de 2026, la
        // pedida el 9 de diciembre estaba en la carpeta de noviembre, y la del 9 de noviembre en la de octubre.
        if (tipo == Alicuota)
            return Pedida(n) is { } s ? Anterior(s.Month, s.Year) : (0, 0);
        // «Período: 2026-10» (el acuse y el VEP) o «Período: 2026 /10» (la obra social).
        if (Regex.Match(n, @"PERIODO:? ?(20\d{2}) ?[-/] ?(0?[1-9]|1[0-2])\b") is { Success: true } p)
            return (int.Parse(p.Groups[2].Value), int.Parse(p.Groups[1].Value));
        // «Mes - Año … 10/2026» (el F931) o el período de la DDJJ (la nómina): el primero que viene después.
        // Si no, el primer «10/2026» suelto: el de una fecha («09/11/2026») no, por la barra de adelante.
        if (Regex.Match(n, @"(MES - ANO|PERIODO DE LA DDJJ).*?(?<![\d/])(0[1-9]|1[0-2])/(20\d{2})\b") is { Success: true } m)
            return (int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
        if ((tipo == F931 || tipo == Nomina) && Regex.Match(n, @"(?<![\d/])(0[1-9]|1[0-2])/(20\d{2})(?![\d/])") is { Success: true } suelto)
            return (int.Parse(suelto.Groups[1].Value), int.Parse(suelto.Groups[2].Value));
        return (0, 0);
    }

    static (int Mes, int Anio) Anterior(int mes, int anio) => mes == 1 ? (12, anio - 1) : (mes - 1, anio);

    // El que va con su rótulo («CUIT: 27-…», «C.U.I.T.: 27…»): en la constancia de la ART, el número suelto de arriba es el de
    // quien la pidió, que puede ser el estudio. Sin rótulo pegado (la nómina), el primero que aparezca.
    // La constancia sin ART lo dice distinto: «El CUIT consultado: 27…, no tiene afiliación vigente».
    static string? Cuit(string n)
    {
        foreach (Match m in Regex.Matches(n, @"C\.?U\.?I\.?T\.?(?: CONSULTADO)?:? ?(\d{2}) ?-? ?(\d{8}) ?-? ?(\d)(?!\d)"))
            if ($"{m.Groups[1].Value}-{m.Groups[2].Value}-{m.Groups[3].Value}" is var c && Recibos.CuilValido(c)) return c;
        return Recibos.Cuils(n).FirstOrDefault();
    }

    // Lo reconocido de cada PDF de Z, por ruta, tamaño y fecha: la carpeta de descargas se revisa cada pocos segundos.
    static readonly ConcurrentDictionary<(string, long, DateTime), Documento?> Leidos = new();

    /// <summary>Los papeles que hay en una carpeta del mes de un cliente, con su ruta. Solo los PDF chicos y fuera de los
    /// firmados: un papel de ARCA pesa menos de 1 MB, y los firmados tienen decenas de PDF que son recibos.</summary>
    public static List<(Documento Doc, string Ruta)> DeLaCarpeta(string carpetaMes)
    {
        var lista = new List<(Documento, string)>();
        foreach (var f in Clientes.Archivos(carpetaMes).Where(f => Clientes.EsPdf(f) && f.Length < 2_000_000
            && !Path.GetRelativePath(carpetaMes, f.DirectoryName!).Split(Path.DirectorySeparatorChar).Any(Clientes.EsDeFirmados)))
            if (Leer(f) is { } d) lista.Add((d, f.FullName));
        return lista;
    }

    static Documento? Leer(FileInfo f) => Leidos.GetOrAdd((f.FullName.ToUpperInvariant(), f.Length, f.LastWriteTimeUtc), _ =>
    {
        try
        {
            using var d = PdfDocument.Open(f.FullName);
            return d.NumberOfPages == 0 ? null : Reconocer(string.Join(" ", d.GetPage(1).GetWords().Select(w => w.Text)));
        }
        catch { return null; } // dañado o con clave: no se reconoce
    });

    /// <summary>Adónde va un papel en la carpeta del mes de su período («carpetaMes»): al mismo lugar que el último del mismo
    /// tipo de «antes» (lo de los meses anteriores del cliente), con el nombre de ese llevado al período nuevo. null si no hay
    /// ninguno: no se sabe dónde lo guarda el estudio.</summary>
    public static string? Destino(Documento doc, string carpetaMes, IEnumerable<(Documento Doc, string Ruta, string CarpetaMes)> antes)
    {
        var ultimo = antes.Where(a => a.Doc.Tipo == doc.Tipo && a.Doc.Mes > 0).OrderByDescending(a => (a.Doc.Anio, a.Doc.Mes)).FirstOrDefault();
        if (ultimo.Ruta is null) return null;
        var donde = Path.GetDirectoryName(Path.GetRelativePath(ultimo.CarpetaMes, ultimo.Ruta)) ?? "";
        // «SUSS Y SIND» en octubre y «SIND Y SUSS» en noviembre, en la carpeta real de un cliente: si el mes nuevo ya tiene una
        // con las mismas palabras en otro orden, va ahí, y no a una carpeta nueva al lado de la que el estudio ya armó.
        static string Palabras(string s) => string.Join(" ", Clientes.Normal(s).Split(' ', StringSplitOptions.RemoveEmptyEntries).Order());
        if (donde.Length > 0 && !Directory.Exists(Path.Combine(carpetaMes, donde)) && Directory.Exists(carpetaMes)
            && Directory.GetDirectories(carpetaMes).Select(Path.GetFileName).FirstOrDefault(n => Palabras(n!) == Palabras(donde)) is { } parecida)
            donde = parecida;
        return Path.Combine(carpetaMes, donde, Renombrar(Path.GetFileName(ultimo.Ruta), ultimo.Doc.Mes, ultimo.Doc.Anio, doc.Mes, doc.Anio));
    }

    /// <summary>El nombre de un papel de un período, llevado a otro: «PEREZ SUSS VEP 10 2026.pdf» de octubre, para
    /// noviembre, «PEREZ SUSS VEP 11 2026.pdf». Cambia el mes y el año juntos («10 2026», «10-2026», «102026», «2026-10»,
    /// «10-26») y el nombre del mes. Sin el período en el nombre, queda igual.</summary>
    public static string Renombrar(string nombre, int mes, int anio, int nuevoMes, int nuevoAnio)
    {
        if (mes == 0 || (mes, anio) == (nuevoMes, nuevoAnio)) return nombre;
        // Con el cero adelante si lo tenía: «09» pasa a «10», y «9» a «10».
        string Mes(Group g) => g.Value.Length == 2 ? $"{nuevoMes:00}" : $"{nuevoMes}";
        // Sin un número más pegado a cada lado: así no se toca un CUIT («ConstanciaAlicuota_30712345671»).
        nombre = Regex.Replace(nombre, $@"(?<!\d)(0?{mes})([ ._-]?){anio}(?!\d)", m => $"{Mes(m.Groups[1])}{m.Groups[2].Value}{nuevoAnio}");
        nombre = Regex.Replace(nombre, $@"(?<!\d){anio}([ ._-]?)(0?{mes})(?!\d)", m => $"{nuevoAnio}{m.Groups[1].Value}{Mes(m.Groups[2])}");
        nombre = Regex.Replace(nombre, $@"(?<!\d)(0?{mes})([._-]){anio % 100:00}(?!\d)", m => $"{Mes(m.Groups[1])}{m.Groups[2].Value}{nuevoAnio % 100:00}");
        // El nombre del mes, como esté escrito («OCTUBRE», «Octubre»), y el año si va pegado.
        var de = mes == 9 ? "SEP?TIEMBRE" : Clientes.NombreMes(mes);
        var a = Clientes.NombreMes(nuevoMes);
        return Regex.Replace(nombre, $@"(?<![A-Za-z])({de})(?![A-Za-z])([ ._-]?{anio}(?!\d))?", m =>
        {
            var v = m.Groups[1].Value;
            var mesNuevo = v == v.ToUpperInvariant() ? a : v == v.ToLowerInvariant() ? a.ToLowerInvariant() : a[0] + a[1..].ToLowerInvariant();
            return m.Groups[2].Success ? $"{mesNuevo}{m.Groups[2].Value[..^4]}{nuevoAnio}" : mesNuevo;
        }, RegexOptions.IgnoreCase);
    }

    /// <summary>El mes y los «cuantos» − 1 anteriores, del más nuevo al más viejo.</summary>
    public static IEnumerable<(int Mes, int Anio)> Meses(int mes, int anio, int cuantos)
    {
        for (var i = 0; i < cuantos; i++)
        {
            yield return (mes, anio);
            (mes, anio) = Anterior(mes, anio);
        }
    }
}
