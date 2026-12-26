using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;

// La carpeta de descargas: una carpeta de esta PC donde se bajan, como vengan, los recibos firmados de cualquier cliente
// (fotos de WhatsApp, PDF). La app los lee, encuentra de qué cliente, mes y empleado es cada uno por su CUIL en las nóminas
// de todos los clientes, y los guarda derechos y con su nombre en los firmados de su cliente y su mes. También los papeles de
// ARCA que se bajan ahí (la nómina, el F931, el VEP…), tal cual, adonde el cliente guarda los de su tipo (ver Documentos). Los
// originales pasan a «Acomodados», adentro de la misma carpeta: nada se borra. Lo que no se pudo ubicar queda donde está.

/// <summary>Un recibo de la carpeta de descargas con adónde va: el cliente (su carpeta) y el PDF que se arma en su mes.</summary>
public record Acomodo(string Cliente, ASuMes Recibo);

/// <summary>Una hoja que no se pudo ubicar, y por qué.</summary>
public record SinUbicar(Hallazgo Hoja, string PorQue);

/// <summary>Lo que se encontró en la carpeta de descargas. Completos: los archivos con todas sus hojas ubicadas, y los
/// recibos (su ruta en Z) adonde van: cuando están todos guardados, el original pasa a «Acomodados». PorLeer: las fotos y
/// hojas escaneadas que esperan el OCR (en la pasada sin OCR).</summary>
public record Bandeja(string Carpeta, List<Acomodo> Acomodos, List<SinUbicar> SinUbicar, Dictionary<string, List<string>> Completos, int PorLeer,
    List<string> Avisos)
{
    /// <summary>Los papeles de ARCA de la carpeta con adónde va cada uno (ver Documentos).</summary>
    public List<Papel> Papeles { get; init; } = [];
    /// <summary>Lo que no se pudo escribir en este guardado: el original de eso no se mueve.</summary>
    public HashSet<string> NoGuardados { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public static class Descargas
{
    public const string Acomodados = "Acomodados";

    // Las nóminas de todos los clientes, por mes, mientras la app está abierta: la pantalla revisa la carpeta cada pocos
    // segundos mientras lee las fotos, y recorrer cada vez las carpetas de 50 clientes en la red pesaría.
    static readonly ConcurrentDictionary<(string Raiz, int Mes, int Anio), List<(string Cliente, string CarpetaMes, Nomina Nomina)>> Indices = new();

    /// <summary>Olvida las nóminas leídas: «Buscar de nuevo» vuelve a recorrer las carpetas de los clientes (puede haber
    /// una carpeta o una nómina nueva).</summary>
    public static void Olvidar() => Indices.Clear();

    // Las nóminas de ese mes de todos los clientes de esa carpeta. Un cliente sin carpeta del mes o sin nómina no está.
    static async Task<List<(string Cliente, string CarpetaMes, Nomina Nomina)>> Indice(string raiz, int mes, int anio, Ocr? ocr, Action<string> avisar,
        CancellationToken corte)
    {
        if (Indices.TryGetValue((raiz, mes, anio), out var ya)) return ya;
        avisar($"Buscando las nóminas de {Clientes.NombreMes(mes).ToLowerInvariant()} de todos los clientes…");
        var lista = new List<(string, string, Nomina)>();
        foreach (var cliente in Clientes.ConSueldos(raiz, anio))
        {
            corte.ThrowIfCancellationRequested();
            if (Clientes.CarpetaDelMes(cliente, mes, anio) is not { } carpetaMes) continue;
            try
            {
                if ((await Clientes.NominaDelMes(carpetaMes, mes, anio, ocr, _ => { }, corte)).Nomina is { } nomina) lista.Add((cliente, carpetaMes, nomina));
            }
            catch (Exception e) when (e is not OperationCanceledException) { } // su nómina no se pudo leer: ese cliente no cuenta
        }
        return Indices[(raiz, mes, anio)] = lista;
    }

    // Solo los de la carpeta misma: adentro está «Acomodados», y lo que haya en otras subcarpetas es de quien las armó.
    static List<FileInfo> Archivos(string carpeta)
    {
        try
        {
            return new DirectoryInfo(carpeta).EnumerateFiles()
                .Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0 && (Clientes.EsPdf(f) || Clientes.EsImagen(f)))
                .OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch (IOException) { return []; } // la carpeta ya no está: como si estuviera vacía
    }

    /// <summary>El año de un recibo que se baja hoy: el más reciente de ese mes que no esté en el futuro (un recibo de
    /// diciembre bajado en noviembre es del año pasado).</summary>
    // El año que lee el OCR no se usa: en las fotos borrosas salió mal en 5 de 440 hojas, con el mes bien leído.
    public static int AnioDe(int mes, DateTime hoy) => mes <= hoy.Month ? hoy.Year : hoy.Year - 1;

    // Desde cuándo se cuenta el año de un recibo: hoy, o la fecha del archivo si es más vieja, porque un recibo no es
    // posterior a su archivo. Contando desde hoy, en una carpeta con cosas de otros años (la Descargas de Windows) un
    // recibo de septiembre de 2025 de alguien que sigue trabajando se guardaba en septiembre de 2026.
    static DateTime Desde(DateTime delArchivo, DateTime hoy) => delArchivo < hoy ? delArchivo : hoy;

    // La suma de los bytes de cada archivo, por ruta, tamaño y fecha: comparar es leerlos, y la carpeta se revisa cada pocos
    // segundos mientras se leen las fotos.
    static readonly ConcurrentDictionary<(string, long, DateTime), string> Sumas = new();
    // De a pedazos: entero en memoria, un PDF de 333 MB (hay uno así en un cliente) pesaba en una PC de 4 GB.
    internal static string Suma(FileInfo f) => Sumas.GetOrAdd((f.FullName.ToUpperInvariant(), f.Length, f.LastWriteTimeUtc), _ =>
    {
        using var datos = File.OpenRead(f.FullName);
        return Convert.ToHexString(SHA256.HashData(datos));
    });

    /// <summary>Si dos archivos tienen los mismos bytes. Uno que otra PC está escribiendo no se puede leer: por ahora, no.</summary>
    internal static bool Mismo(FileInfo a, FileInfo b)
    {
        try { return a.Length == b.Length && Suma(a) == Suma(b); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    // Si ese mismo archivo (los mismos bytes, con cualquier nombre) ya está en la carpeta del mes del cliente: la foto bajada
    // de nuevo que ya se había guardado a mano, con su nombre de WhatsApp. Solo se leen los del mismo tamaño.
    static bool YaEstaEnElMes(string bajado, List<FileInfo> delMes)
    {
        var f = new FileInfo(bajado);
        return delMes.Any(m => Mismo(m, f));
    }

    // La marca de una hoja bajada, que el recibo guardado lleva en sus palabras clave: dice qué hojas trae. Sale de los bytes
    // del archivo y del número de hoja, así vale aunque el archivo cambie de nombre. En letras de la «g» a la «v»: sin números,
    // que se leerían pegados a un CUIL, y sin las letras de «iniciales» o «combinado», que Clientes busca en las palabras clave.
    internal static string Marca(Hallazgo h) => string.Concat(SHA256.HashData(Encoding.UTF8.GetBytes($"{Suma(new FileInfo(h.Ruta))}:{h.Hoja}"))
        .Take(8).SelectMany(b => new[] { (char)('g' + (b >> 4)), (char)('g' + (b & 15)) }));

    // Las palabras clave de un recibo ya guardado, por ruta, tamaño y fecha: está en la red, y la carpeta se revisa seguido.
    static readonly ConcurrentDictionary<(string, long, DateTime), string> ClavesLeidas = new();
    static string Claves(string ruta)
    {
        var f = new FileInfo(ruta);
        return ClavesLeidas.GetOrAdd((f.FullName.ToUpperInvariant(), f.Length, f.LastWriteTimeUtc), _ =>
        {
            try
            {
                using var d = PdfDocument.Open(f.FullName);
                return d.Information.Keywords ?? "";
            }
            catch { return ""; } // no se pudo abrir: no dice qué hojas trae, y la hoja bajada va a REVISAR
        });
    }

    // La página «Ver Nómina» y la consulta de nómina de AFIP, como en Recibos.EsNomina: ningún formato de recibo dice ninguna
    // de las dos palabras.
    internal static bool EsNomina(string texto) => Clientes.Normal(texto) is var n && (n.Contains("NOMINA") || Regex.IsMatch(n, @"\bCONTRIBUYENTE\b"));

    // Un PDF que armó la app trae el CUIL en las palabras clave: sus hojas no pasan por el OCR.
    static bool TraeCuil(string texto) => Regex.IsMatch(texto, @"\b\d{2}-?\d{8}-?\d\b");

    // Si con lo que leyó la pasada liviana del OCR alcanza (ver Lector.Crear): la hoja parece el recibo de alguien, con
    // su CUIL y su mes. Acá todavía no se sabe de qué cliente es: si después su CUIL no aparece en ninguna nómina, va a
    // la lectura a fondo, que la lee con los modelos de siempre. Con las 214 hojas con OCR de octubre de 2026, la
    // liviana alcanzó en 140: en las 138 donde las dos leían el mes era el mismo, y nunca trajo a alguien distinto.
    internal static bool AlcanzaLaLiviana(string texto) =>
        TraeCuil(texto) && Clientes.MesDelRecibo(texto) is not null && !Clientes.EsConstancia(texto) && !EsNomina(texto);

    // El recibo nombra al cliente: todas las palabras de su carpeta («PEREZ JUAN») están en el texto. Desempata cuando
    // el CUIL está en la nómina de dos clientes (alguien que trabaja para los dos).
    static bool NombraAlCliente(string texto, string cliente)
    {
        var palabras = Regex.Split(Clientes.Normal(texto), "[^A-Z]+").ToHashSet();
        var suyas = Regex.Split(Clientes.Normal(Path.GetFileName(cliente)), "[^A-Z]+").Where(p => p.Length >= 3).ToList();
        return suyas.Count > 0 && suyas.All(palabras.Contains);
    }

    /// <summary>Lee la carpeta y ubica cada hoja. «raizDelAnio»: la carpeta de los clientes de ese año (null si no está).
    /// Sin «leer» es la pasada rápida: solo lo que ya está en la memoria y los PDF con texto.</summary>
    public static async Task<Bandeja> Revisar(string carpeta, Func<int, string?> raizDelAnio, DateTime hoy, Ocr? ocr, LeerImagen? leer,
        Memoria memoria, Action<string> avisar, CancellationToken corte, SacarHuella? huella = null)
    {
        var archivos = Archivos(carpeta);
        // Una vez por año: preguntar por la carpeta de los clientes es mirar en la red si está, y se hacía por cada hoja.
        var raices = new Dictionary<int, string?>();
        string? RaizDe(int anio) => raices.TryGetValue(anio, out var ya) ? ya : raices[anio] = raizDelAnio(anio);
        var porLeer = 0;
        var unaVez = huella is null ? null : Clientes.UnaVez(huella, memoria, carpeta, corte);
        var leidos = new Memoria.Entrada?[archivos.Count];
        var avisos = new ConcurrentQueue<string>();
        await Parallel.ForEachAsync(Enumerable.Range(0, archivos.Count), new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount, CancellationToken = corte },
            async (i, _) =>
            {
                try { leidos[i] = await Clientes.Leer(archivos[i], true, leer, memoria, TraeCuil, m => avisar($"Leyendo {m}"), corte, unaVez, () => Interlocked.Increment(ref porLeer), AlcanzaLaLiviana); }
                catch (Exception ex) when (ex is not OperationCanceledException) { avisos.Enqueue($"{archivos[i].Name}: {Recibos.Motivo(ex)}"); }
            });

        // Constancia: la de un alta, una baja o una modificación firmada (su tipo y su fecha); null en un recibo.
        var asignadas = new List<(Hallazgo Hoja, string Cliente, string CarpetaMes, Nomina Nomina, Empleado Empleado, int Mes, int Anio,
            (string Tipo, string? Fecha)? Constancia)>();
        var sinUbicar = new List<SinUbicar>();
        var hojas = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var bajados = new List<(FileInfo Archivo, Documento Doc, List<Hallazgo> Hojas)>();
        foreach (var (f, e) in archivos.Zip(leidos))
        {
            if (e is null) continue; // una foto que todavía no se leyó, o un archivo que no se pudo abrir
            hojas[f.FullName] = e.Hojas.Count;
            // Un papel de ARCA o de la ART va entero, tal cual: se ubica después, con los de todos (ver Ubicar).
            if (Clientes.EsPdf(f) && e.Hojas.Count > 0 && Documentos.Reconocer(e.Hojas[0].Texto) is { } doc)
            {
                bajados.Add((f, doc, e.Hojas.Select((l, i) => new Hallazgo(f.FullName, i + 1, l)).ToList()));
                continue;
            }
            var desde = Desde(f.LastWriteTime, hoy);
            for (var i = 0; i < e.Hojas.Count; i++)
            {
                var h = new Hallazgo(f.FullName, Clientes.EsPdf(f) ? i + 1 : 0, e.Hojas[i]);
                var texto = h.Lectura.Texto;
                // Una hoja escaneada sin leer todavía, en la pasada sin OCR: ya se contó entre las que faltan leer.
                if (texto.Length == 0 && leer is null) continue;
                // Un alta, una baja o una modificación firmada (en foto o escaneada) va a la carpeta de las altas y bajas del mes
                // de su fecha. La de ARCA tal cual, con su texto, es la sin firmar que bajó el estudio: queda donde está.
                var constancia = Clientes.LeerConstancia(texto);
                if (constancia is { } sinFirma && !Clientes.SeCorrige(h))
                {
                    sinUbicar.Add(new(h, $"es {Clientes.UnaConstancia(sinFirma.Tipo)} de ARCA sin firmar"));
                    continue;
                }
                // Archivada como un recibo cualquiera perdía la marca, y en Clientes pasaba por firmada.
                if (e.Claves.Contains("iniciales") || e.Claves.Contains("sin firmar"))
                {
                    sinUbicar.Add(new(h, e.Claves.Contains("iniciales") ? "es la copia con las iniciales del estudio, no el firmado" : "es el recibo sin firmar que separó la app"));
                    continue;
                }
                // Una nómina trae el período y el CUIL de todos: sin esto, la que quedó en la carpeta de descargas (la Descargas
                // de Windows, adonde baja de AFIP) se ofrecía como el recibo firmado de cada empleado.
                if (constancia is null && EsNomina(texto))
                {
                    sinUbicar.Add(new(h, "es una nómina, no un recibo"));
                    continue;
                }
                if ((constancia is { Fecha: { } fecha } ? int.Parse(fecha[3..5]) : constancia is null ? Clientes.MesDelRecibo(texto) : null) is not { } mes)
                {
                    sinUbicar.Add(new(h, constancia is { } c ? $"es {Clientes.UnaConstancia(c.Tipo)} firmada, y no se lee su fecha"
                        : texto.Trim().Length == 0 ? "no se pudo leer" : "no dice de qué mes es"));
                    continue;
                }
                // Un alta puede ser del mes que viene (se da antes de que empiece a trabajar): el año más cercano, como en Clientes.
                var anio = constancia is null ? AnioDe(mes, desde) : Clientes.AnioDe(mes, desde.Month, desde.Year);
                var indice = RaizDe(anio) is { } raiz ? await Indice(raiz, mes, anio, ocr, avisar, corte) : [];
                // Solo por el CUIL: entre todos los clientes, un nombre puede estar en más de una nómina.
                var deQuien = indice.SelectMany(c => Clientes.DeLaNomina(e.Claves + " " + texto, c.Nomina.Empleados.Select(x => x.Cuil))
                    .Select(cuil => (Cliente: c, Empleado: c.Nomina.Empleados.First(x => x.Cuil == cuil)))).ToList();
                if (deQuien.Select(d => d.Cliente.Cliente).Distinct().Count() > 1
                    && deQuien.Select(d => d.Cliente.Cliente).Distinct().Where(c => NombraAlCliente(texto, c)).ToList() is [var elQueNombra])
                    deQuien = deQuien.Where(d => d.Cliente.Cliente == elQueNombra).ToList();
                var mesNombre = Clientes.NombreMes(mes).ToLowerInvariant();
                if (indice.Count == 0) sinUbicar.Add(new(h, $"no encontré las carpetas de {mesNombre} {anio} de los clientes"));
                else if (deQuien.Count == 0) sinUbicar.Add(new(h, $"no encontré su CUIL en las nóminas de {mesNombre}"));
                else if (deQuien.Select(d => d.Cliente.Cliente).Distinct().Count() > 1) sinUbicar.Add(new(h, "su CUIL está en la nómina de más de un cliente"));
                // Un escaneo trae a lo sumo dos recibos por hoja. Con más es un resumen o un listado, que también nombra a todos.
                else if (deQuien.Count >= 3) sinUbicar.Add(new(h, "nombra a tres empleados o más: no es un recibo"));
                else foreach (var d in deQuien) asignadas.Add((h, d.Cliente.Cliente, d.Cliente.CarpetaMes, d.Cliente.Nomina, d.Empleado, mes, anio, constancia));
            }
        }

        if (huella is not null) await Clientes.CompletarHuellas(archivos, leidos, memoria, huella, corte);
        // Un PDF por empleado, cliente y mes, con el nombre que le pone la revisión de ese mes (el de sus recibos sin firmar). Y
        // uno por cada alta, baja o modificación, aparte.
        var acomodos = new List<Acomodo>();
        var adonde = new Dictionary<(string, int, string, (string, string?)?), string>(); // (archivo, hoja, CUIL, constancia) → la ruta en Z
        var acomodados = Archivos(Path.Combine(carpeta, Acomodados));
        foreach (var g in asignadas.GroupBy(a => (a.Cliente, a.Mes, a.Anio)))
        {
            var (cliente, mes, anio) = g.Key;
            var (carpetaMes, nomina) = (g.First().CarpetaMes, g.First().Nomina);
            var firmados = Clientes.FirmadosDelMes(carpetaMes, mes);
            var sinFirmar = Clientes.RecibosSinFirmar(carpetaMes, nomina.Empleados);
            var delMes = Clientes.Archivos(carpetaMes);
            // El sueldo y el aguinaldo del mismo mes son dos recibos, cada uno con su PDF: con un solo nombre para los dos, el que
            // llegaba después iba a REVISAR.
            foreach (var deUno in g.GroupBy(a => (a.Empleado.Cuil, a.Constancia,
                Sac: a.Constancia is null && Clientes.DelSac(a.Hoja, sinFirmar.GetValueOrDefault(a.Empleado.Cuil) ?? []))))
            {
                var x = deUno.First().Empleado;
                string Nombre(Empleado e) => Recibos.SinComa(sinFirmar.GetValueOrDefault(e.Cuil)?[0].Lectura.Nombre ?? e.Nombre);
                var nombre = Clientes.ConSuCuil(Nombre(x), x.Cuil, nomina.Empleados.Select(Nombre), deUno.Key.Sac);
                var constancia = deUno.Key.Constancia;
                var (suCarpeta, archivo) = constancia is { } c ? (Clientes.AltasYBajasDelMes(carpetaMes, c.Tipo), Clientes.NombreConstancia(c.Tipo, nombre, c.Fecha, anio))
                    : (firmados, Recibos.NombreArchivo(nombre, mes, anio.ToString()));
                var destino = Path.Combine(suCarpeta, archivo);
                var todas = deUno.Select(a => a.Hoja).ToList();
                foreach (var h in todas) adonde[(h.Ruta, h.Hoja, x.Cuil, constancia)] = destino;
                // Ya está en su carpeta si cada archivo bajado ya está ahí tal cual, o si está el PDF con su nombre y trae estas hojas.
                var yaEsta = todas.Select(h => h.Ruta).Distinct(StringComparer.OrdinalIgnoreCase).All(r => YaEstaEnElMes(r, delMes));
                if (!yaEsta && File.Exists(destino))
                {
                    // El PDF con su nombre no se pisa. Una hoja bajada está en él si lo dicen sus palabras clave (ver Marca), o si
                    // el mismo archivo ya pasó a «Acomodados» (los que guardó la 1.2.1 no llevan la marca). La que no figura va a
                    // REVISAR: alcanzaba con el nombre, y la segunda hoja de una liquidación, bajada otro día, se daba por
                    // guardada y pasaba a «Acomodados» con el recibo de Z incompleto.
                    // shortcut: la misma imagen repetida en otro archivo con otros bytes se guardó una sola vez y no lleva marca: si
                    // su original no llegó a «Acomodados», va a REVISAR. Si molesta, anotar también las marcas de las repetidas.
                    var claves = Claves(destino);
                    var faltan = todas.Where(h => !claves.Contains(Marca(h)) && !YaEstaEnElMes(h.Ruta, acomodados)).ToList();
                    sinUbicar.AddRange(faltan.Select(h => new SinUbicar(h, $"ya hay un «{Path.GetFileNameWithoutExtension(archivo)}» guardado, y esta hoja no figura en él")));
                    todas = todas.Except(faltan).ToList();
                    if (todas.Count == 0) continue;
                    yaEsta = true;
                }
                // La misma imagen repetida va una sola vez (ver Clientes.Planear, que tiene el mismo límite).
                var suyas = todas.DistinctBy(h => h.Lectura.Huella ?? $"{h.Ruta}|{h.Hoja}").ToList();
                acomodos.Add(new(cliente, new ASuMes(x, mes, anio, archivo, suCarpeta, suyas, false, yaEsta, constancia?.Tipo)));
            }
        }
        // Los archivos con todas sus hojas ubicadas, y adónde van. Se cuenta antes de sacar las imágenes repetidas: un PDF que
        // repite una foto suelta también queda completo.
        var completos = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (archivo, cuantas) in hojas)
        {
            var suyas = asignadas.Where(a => a.Hoja.Ruta.Equals(archivo, StringComparison.OrdinalIgnoreCase)).ToList();
            if (suyas.Select(a => a.Hoja.Hoja).Distinct().Count() == cuantas && !sinUbicar.Any(u => u.Hoja.Ruta.Equals(archivo, StringComparison.OrdinalIgnoreCase)))
                completos[archivo] = suyas.Select(a => adonde[(a.Hoja.Ruta, a.Hoja.Hoja, a.Empleado.Cuil, a.Constancia)]).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        // Los papeles: de qué cliente es cada uno, por el CUIT de su nómina, y adónde va.
        var papeles = new List<Papel>();
        foreach (var (f, doc, suyas) in bajados)
        {
            corte.ThrowIfCancellationRequested();
            if (await Ubicar(f, doc, suyas) is not { } p) continue;
            // Dos papeles distintos bajados juntos con el mismo nombre (el F931 y su rectificativa): el segundo, con « (2)». Si no,
            // se guardaba uno solo y el otro original pasaba igual a «Acomodados». El mismo papel bajado dos veces va una vez.
            if (!p.EnSuCarpeta && papeles.FirstOrDefault(x => !x.EnSuCarpeta && x.Destino.Equals(p.Destino, StringComparison.OrdinalIgnoreCase)) is { } otro
                && !Documentos.Igual(otro.Doc, p.Doc))
            {
                var (dir, nombre, ext) = (Path.GetDirectoryName(p.Destino)!, Path.GetFileNameWithoutExtension(p.Destino), Path.GetExtension(p.Destino));
                var n = 2;
                string libre;
                do libre = Path.Combine(dir, $"{nombre} ({n++}){ext}");
                while (File.Exists(libre) || papeles.Any(x => x.Destino.Equals(libre, StringComparison.OrdinalIgnoreCase)));
                p = p with { Destino = libre };
            }
            papeles.Add(p);
            completos[f.FullName] = [p.Destino];
        }
        return new(carpeta, acomodos.OrderBy(a => Path.GetFileName(a.Cliente), StringComparer.CurrentCultureIgnoreCase).ThenByDescending(a => (a.Recibo.Anio, a.Recibo.Mes))
            .ThenBy(a => a.Recibo.Archivo).ToList(), sinUbicar, completos, porLeer, avisos.ToList())
        {
            Papeles = papeles.OrderBy(p => Path.GetFileName(p.Cliente), StringComparer.CurrentCultureIgnoreCase).ThenByDescending(p => (p.Doc.Anio, p.Doc.Mes))
                .ThenBy(p => Path.GetFileName(p.Destino), StringComparer.CurrentCultureIgnoreCase).ToList(),
        };

        // Un papel va a la carpeta del mes de su período, adonde el cliente tiene el último de su tipo de los tres meses
        // anteriores, con el nombre de ese llevado a este período (ver Documentos.Destino). Sin ninguno, no se sabe dónde lo
        // guarda el estudio: queda en la carpeta. Si ya está en su mes (el mismo papel con cualquier nombre, o el mismo
        // archivo), no se guarda otra vez y el original pasa a «Acomodados».
        async Task<Papel?> Ubicar(FileInfo f, Documento doc, List<Hallazgo> suyas)
        {
            // Con la primera hoja alcanza: con todas, el panel decía «ningún recibo identificado en 3 hojas» en vez del porqué.
            Papel? No(string porQue)
            {
                sinUbicar.Add(new(suyas[0], porQue));
                return null;
            }
            var que = $"es {Documentos.Uno(doc.Tipo)}";
            if (doc.Cuit is null) return No($"{que}, y no se lee su CUIT");
            if (doc.Mes == 0) return No($"{que}, y no se lee su período");
            var mesNombre = Clientes.NombreMes(doc.Mes).ToLowerInvariant();
            // De quién es: el CUIT de su nómina, la de su mes o una de las dos anteriores (la de su mes puede ser la que se bajó).
            var clientes = new List<string>();
            var nominas = new List<(string Cliente, string CarpetaMes, Nomina Nomina)>();
            foreach (var (m, a) in Documentos.Meses(doc.Mes, doc.Anio, 3))
            {
                if (RaizDe(a) is not { } raiz) continue;
                var indice = await Indice(raiz, m, a, ocr, avisar, corte);
                nominas.AddRange(indice);
                clientes = indice.Where(c => c.Nomina.Cuit == doc.Cuit)
                    .Select(c => Clientes.RaizDelAnio(c.Cliente, doc.Anio)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (clientes.Count > 0) break;
            }
            if (clientes.Count == 0)
            {
                // La constancia de la ART pedida con el CUIL de una persona: en noviembre de 2026, la de un cliente se pidió con el
                // de quien entró a la SRT, y decía «sin ART».
                if (doc.Tipo == Documentos.Alicuota && nominas.FirstOrDefault(c => c.Nomina.Empleados.Any(e => e.Cuil == doc.Cuit)) is { Nomina: { } nomina } deQuien)
                    return No($"{que} pedida con el CUIL de {Recibos.SinComa(nomina.Empleados.First(e => e.Cuil == doc.Cuit).Nombre)}, empleado de " +
                        $"{Path.GetFileName(deQuien.Cliente)}: hay que pedirla de nuevo con el CUIT de {Path.GetFileName(deQuien.Cliente)}");
                return No(doc.Tipo == Documentos.Alicuota
                    ? $"{que} del CUIT {doc.Cuit}, que no es el de ningún cliente: si es de uno, se pidió con otro CUIT y hay que pedirla de nuevo"
                    : $"{que} del CUIT {doc.Cuit}, que no está en las nóminas de los clientes");
            }
            if (clientes.Count > 1) return No($"{que}, y su CUIT está en la nómina de más de un cliente");
            var cliente = clientes[0];
            if (Clientes.CarpetaDelMes(cliente, doc.Mes, doc.Anio) is not { } carpetaMes)
                return No($"{que} de {mesNombre}, y {Path.GetFileName(cliente)} no tiene carpeta de {mesNombre}");
            var delMes = Documentos.DeLaCarpeta(carpetaMes);
            var antes = Documentos.Meses(doc.Mes, doc.Anio, 4).Skip(1)
                .Select(x => (Carpeta: Clientes.CarpetaDelMes(Clientes.RaizDelAnio(cliente, x.Anio), x.Mes, x.Anio), x))
                .Where(x => x.Carpeta is not null)
                .SelectMany(x => Documentos.DeLaCarpeta(x.Carpeta!).Where(d => d.Doc.Cuit == doc.Cuit).Select(d => (d.Doc, d.Ruta, CarpetaMes: x.Carpeta!))).ToList();
            // La constancia, contra la anterior: lo que cambia por mes, sobre la remuneración del F931 de su mes (el de Z o uno
            // bajado con ella) o, si todavía no está, del último.
            var (avisos, paraElCliente) = doc.Tipo != Documentos.Alicuota ? ([], null)
                : Documentos.Comparar(doc, antes.Where(x => x.Doc.Tipo == Documentos.Alicuota).Select(x => x.Doc).MaxBy(d => (d.Anio, d.Mes, d.Art?.Pedida ?? DateTime.MinValue)),
                    delMes.Select(d => d.Doc).Concat(bajados.Select(x => x.Doc)).Concat(antes.Select(x => x.Doc))
                        .Where(d => d.Tipo == Documentos.F931 && d.Cuit == doc.Cuit && d.Art?.ConArt > 0 && d.Anio * 12 + d.Mes <= doc.Anio * 12 + doc.Mes)
                        .MaxBy(d => (d.Anio, d.Mes, d.Secuencia))?.Art?.ConArt);
            // Ya está si en su mes hay uno que dice lo mismo (la constancia pedida otro día, también), o el mismo archivo.
            var ya = delMes.FirstOrDefault(d => Documentos.Igual(d.Doc, doc)).Ruta
                ?? Clientes.Archivos(carpetaMes).FirstOrDefault(m => Mismo(m, f))?.FullName;
            if (ya is not null) return new(cliente, doc, f.FullName, ya, true, suyas) { Avisos = avisos, ParaElCliente = paraElCliente };
            // Con ese nombre puede haber otro papel (la rectificativa, o la constancia de un cambio de ART): no se pisa.
            return Documentos.Destino(doc, carpetaMes, antes) is { } destino
                ? new(cliente, doc, f.FullName, Libre(destino), false, suyas) { Avisos = avisos, ParaElCliente = paraElCliente }
                : No($"{que} de {mesNombre} de {Path.GetFileName(cliente)}, y no sé dónde los guarda: no hay ninguno en sus meses anteriores");
        }
    }

    /// <summary>Lo que no se ubicó de un archivo («suyas»: sus hojas sin ubicar), en pocas palabras: de una sola hoja, por
    /// qué; de varias, si ninguna se ubicó, solo cuántas; si otras sí se ubicaron, cuáles no y por qué.</summary>
    // Con la carpeta de descargas de Windows, llena de cualquier cosa, el panel listaba una por una las 170 hojas de cada extracto.
    public static string PorQueNo(Bandeja b, IReadOnlyList<SinUbicar> suyas)
    {
        var archivo = suyas[0].Hoja.Ruta;
        var porQue = string.Join("; ", suyas.Select(u => u.PorQue).Distinct());
        if (b.Acomodos.Any(a => a.Recibo.Hojas.Any(h => h.Ruta.Equals(archivo, StringComparison.OrdinalIgnoreCase))))
            return $"{QueHojas(suyas.Select(u => u.Hoja.Hoja))} · {porQue}";
        return suyas.Count == 1 ? porQue : $"ningún recibo identificado en {suyas.Count} hojas";
    }

    // «hoja 3», «hojas 3 y 5», «hojas 1 a 4 y 7»: tres seguidas o más van como tramo.
    static string QueHojas(IEnumerable<int> numeros)
    {
        var n = numeros.Distinct().Order().ToList();
        var partes = new List<string>();
        for (var i = 0; i < n.Count; i++)
        {
            var j = i;
            while (j + 1 < n.Count && n[j + 1] == n[j] + 1) j++;
            if (j - i >= 2)
            {
                partes.Add($"{n[i]} a {n[j]}");
                i = j;
            }
            else partes.Add($"{n[i]}");
        }
        var lista = partes.Count == 1 ? partes[0] : $"{string.Join(", ", partes.SkipLast(1))} y {partes[^1]}";
        return n.Count == 1 ? $"hoja {lista}" : $"hojas {lista}";
    }

    // Las palabras que trae un recibo de sueldo y casi ningún otro papel. «RECIBO» no: está en «recibida», y en las fotos el
    // título grande se lee poco (en 35 de 234 recibos). Tampoco «PERIODO», «NETO» o «DESCUENTO», que trae una factura.
    static readonly string[] DeRecibo = ["EMPLEAD", "OBRA SOC", "SUELDO", "REMUNER", "JUBIL", "APORTE", "SINDIC", "ANTIGUE", "LEGAJO", "CUIL"];

    /// <summary>Una hoja que claramente no es un recibo: se leyó bien (60 palabras o más) y no trae ninguna palabra de recibo.
    /// No vale la pena leerla a fondo.</summary>
    // Con la carpeta de descargas de Windows, llena de escaneos de cualquier cosa, la lectura a fondo pasaba horas en ellos (18 a
    // 34 s por hoja en la VM). Medido el 22/11/2026 con la lectura rápida de las 586 hojas de las muestras: no saltea ninguno de
    // los 234 recibos firmados leídos con OCR (el que menos palabras de recibo tiene trae tres; el más corto, 113 palabras), y sí
    // una carta, una factura y un extracto pasados a foto. Con menos de 60 palabras (una foto que casi no se leyó) va a fondo igual.
    internal static bool NoEsRecibo(string texto)
    {
        var n = Regex.Replace(Clientes.Normal(texto), @"\s+", " ");
        return Regex.Matches(n, "[A-Z]{3,}").Count >= 60 && !DeRecibo.Any(n.Contains);
    }

    /// <summary>La segunda pasada: lee a fondo las hojas que no se pudieron ubicar (las fotos y los escaneos), buscando los
    /// CUIL de las nóminas de su mes. Después hay que revisar de nuevo, que sale de la memoria. Devuelve cuántas leyó.</summary>
    public static async Task<int> Profundizar(Bandeja b, Func<int, string?> raizDelAnio, DateTime hoy, Ocr? ocr, LeerImagen aFondo, Memoria memoria,
        Action<string> avisar, CancellationToken corte, SacarHuella? huella = null)
    {
        // Las que una lectura mejor puede ubicar: sin el CUIL o sin el mes a la vista. Una constancia, o un CUIL que está en
        // dos nóminas, no se arreglan leyendo mejor; lo que claramente no es un recibo, tampoco.
        var hojas = b.SinUbicar.Where(s => (s.PorQue.StartsWith("no encontré su CUIL") || s.PorQue is "no dice de qué mes es" or "no se pudo leer")
            && !s.Hoja.Lectura.AFondo && (s.Hoja.Lectura.Ocr || s.Hoja.Lectura.Texto.Trim().Length == 0 || Clientes.SeCorrige(s.Hoja))
            && !NoEsRecibo(s.Hoja.Lectura.Texto)).Select(s => s.Hoja).ToList();
        if (hojas.Count == 0) return 0;
        // A quién se busca: los de la nómina de su mes, en todos los clientes; si no se leyó el mes, los del mes de su
        // archivo (ver Desde) y el anterior. Las nóminas se leen antes: adentro de la lectura a fondo las hojas van de a
        // varias a la vez.
        async Task<List<string>> DeLosClientes(int mes, DateTime desde) => raizDelAnio(AnioDe(mes, desde)) is { } raiz
            ? (await Indice(raiz, mes, AnioDe(mes, desde), ocr, avisar, corte)).SelectMany(c => c.Nomina.Empleados.Select(e => e.Cuil)).ToList() : [];
        var buscados = new Dictionary<(string, int), List<string>>();
        foreach (var h in hojas)
        {
            var desde = Desde(File.GetLastWriteTime(h.Ruta), hoy);
            buscados[(h.Ruta, h.Hoja)] = Clientes.MesDelRecibo(h.Lectura.Texto) is { } mes ? await DeLosClientes(mes, desde)
                : [.. await DeLosClientes(desde.Month, desde), .. await DeLosClientes(desde.AddMonths(-1).Month, desde)];
        }
        await Clientes.ProfundizarHojas(hojas, h => buscados[(h.Ruta, h.Hoja)], b.Carpeta, aFondo, memoria, avisar, corte, huella);
        return hojas.Count;
    }

    /// <summary>Lo que se guarda: los recibos que todavía no están en Z (y la carpeta de los firmados de su mes, si no
    /// está), y los originales que ya tienen todos sus recibos guardados, a «Acomodados». «cliente»: solo los de ese
    /// cliente (su carpeta); null, todos.</summary>
    public static List<Escritura> Planear(Bandeja b, string? cliente = null)
    {
        var plan = new List<Escritura>();
        var suyos = b.Acomodos.Where(a => cliente is null || a.Cliente.Equals(cliente, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var a in suyos.Where(a => !a.Recibo.EnSuCarpeta))
        {
            var l = a.Recibo;
            if (File.Exists(l.Ruta) || plan.Any(p => p.Ruta.Equals(l.Ruta, StringComparison.OrdinalIgnoreCase))) continue;
            if (!Directory.Exists(l.Carpeta) && !plan.Any(p => p.Accion == Accion.Carpeta && p.Ruta.Equals(l.Carpeta, StringComparison.OrdinalIgnoreCase)))
                plan.Add(new(Accion.Carpeta, l.Carpeta!, null, []));
            plan.Add(new(l.Constancia is null ? Accion.ASuMes : Accion.AltaOBaja, l.Ruta!, l.Empleado, l.Hojas));
        }
        // Los papeles, tal cual. Si su carpeta no está en el mes (la «SUSS Y SIND» de un mes recién armado), se crea antes.
        var papeles = b.Papeles.Where(p => cliente is null || p.Cliente.Equals(cliente, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var p in papeles.Where(p => !p.EnSuCarpeta))
        {
            if (File.Exists(p.Destino) || plan.Any(x => x.Ruta.Equals(p.Destino, StringComparison.OrdinalIgnoreCase))) continue;
            var suCarpeta = Path.GetDirectoryName(p.Destino)!;
            if (!Directory.Exists(suCarpeta) && !plan.Any(x => x.Accion == Accion.Carpeta && x.Ruta.Equals(suCarpeta, StringComparison.OrdinalIgnoreCase)))
                plan.Add(new(Accion.Carpeta, suCarpeta, null, []));
            plan.Add(new(Accion.Documento, p.Destino, null, p.Hojas));
        }
        // Un original pasa a «Acomodados» si todas sus hojas tienen adónde ir y cada recibo con hojas suyas ya está en Z o se
        // guarda en este mismo plan. Uno con alguna hoja sin ubicar queda en la carpeta, a la vista.
        var vanAhora = plan.Where(p => p.Accion is Accion.ASuMes or Accion.AltaOBaja or Accion.Documento).Select(p => p.Ruta).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var deEste = suyos.Select(a => a.Recibo.Ruta!).Concat(papeles.Select(p => p.Destino)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (archivo, destinos) in b.Completos)
            if (destinos.Any(deEste.Contains) && destinos.All(d => vanAhora.Contains(d) || EnZ(b, d)))
                plan.Add(new(Accion.Acomodar, archivo, null, []));
        return plan;
    }

    // Ese recibo ya está en Z: el PDF con su nombre, o el mismo archivo bajado tal cual (ver YaEstaEnElMes).
    static bool EnZ(Bandeja b, string destino) => !b.NoGuardados.Contains(destino) &&
        (File.Exists(destino) || b.Acomodos.Any(a => a.Recibo.EnSuCarpeta && string.Equals(a.Recibo.Ruta, destino, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Escribe una cosa del plan. Nunca pisa ni borra: el recibo va con CreateNew, y el original se mueve a
    /// «Acomodados» con otro nombre si ya hay uno igual, y solo si todos sus recibos ya están en Z.</summary>
    public static async Task Escribir(Escritura e, Bandeja b, Corregir corregir)
    {
        try { await EscribirUna(e, b, corregir); }
        // Si falló porque ya había un archivo con ese nombre, ese archivo no es este: el original se queda.
        catch
        {
            b.NoGuardados.Add(e.Ruta);
            throw;
        }
    }

    static async Task EscribirUna(Escritura e, Bandeja b, Corregir corregir)
    {
        switch (e.Accion)
        {
            case Accion.Carpeta:
                if (!Directory.Exists(Path.GetDirectoryName(e.Ruta))) throw new IOException($"ya no está la carpeta {Path.GetFileName(Path.GetDirectoryName(e.Ruta))}");
                Directory.CreateDirectory(e.Ruta);
                return;
            case Accion.ASuMes or Accion.AltaOBaja:
                var l = b.Acomodos.First(a => string.Equals(a.Recibo.Ruta, e.Ruta, StringComparison.OrdinalIgnoreCase)).Recibo;
                if (!Directory.Exists(l.Carpeta)) throw new IOException($"no está la carpeta {Path.GetFileName(l.Carpeta)}");
                // Con la marca de cada hoja: así se sabe después si una hoja bajada ya está en este recibo. Un alta o una baja, sin
                // el CUIL (ver Clientes.Escribir).
                await Clientes.EscribirCorregido(e.Ruta, (l.Constancia is { } tipo ? $"constancia {tipo}" : $"{l.Empleado.Cuil} {l.Mes:00}/{l.Anio}")
                    + string.Concat(e.Hojas.Select(h => " " + Marca(h))), e.Hojas, corregir);
                return;
            case Accion.Documento:
                // Tal cual y sin pisar nada: si ya hay un archivo con ese nombre, falla, y el original queda en la carpeta.
                var papel = b.Papeles.First(p => string.Equals(p.Destino, e.Ruta, StringComparison.OrdinalIgnoreCase));
                if (!Directory.Exists(Path.GetDirectoryName(e.Ruta))) throw new IOException($"no está la carpeta {Path.GetFileName(Path.GetDirectoryName(e.Ruta))}");
                File.Copy(papel.Original, e.Ruta, overwrite: false);
                // Con la nómina recién guardada ya se puede ubicar a su gente: sin esto hacía falta «Buscar de nuevo».
                if (papel.Doc.Tipo == Documentos.Nomina) Olvidar();
                return;
            case Accion.Acomodar:
                // Se mira de nuevo: si un recibo suyo no se pudo guardar, el original no se mueve.
                if (b.Completos.GetValueOrDefault(e.Ruta)?.FirstOrDefault(d => !EnZ(b, d)) is { } falta)
                    throw new IOException($"no se guardó {Path.GetFileNameWithoutExtension(falta)}");
                if (!b.Completos.ContainsKey(e.Ruta)) throw new IOException("tiene hojas sin ubicar");
                var adonde = Directory.CreateDirectory(Path.Combine(b.Carpeta, Acomodados)).FullName;
                File.Move(e.Ruta, Libre(Path.Combine(adonde, Path.GetFileName(e.Ruta))));
                return;
            default:
                throw new InvalidOperationException($"{e.Accion} no es de la carpeta de descargas");
        }
    }

    // Si ya hay un archivo con ese nombre, el mismo con « (2)», « (3)»… como hace el Explorador.
    internal static string Libre(string ruta)
    {
        if (!File.Exists(ruta)) return ruta;
        var (carpeta, nombre, extension) = (Path.GetDirectoryName(ruta)!, Path.GetFileNameWithoutExtension(ruta), Path.GetExtension(ruta));
        for (var n = 2; ; n++)
            if (Path.Combine(carpeta, $"{nombre} ({n}){extension}") is var otra && !File.Exists(otra)) return otra;
    }
}
