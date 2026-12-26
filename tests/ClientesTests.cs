using System.Diagnostics;
using System.Text.Json;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;
using Xunit.Abstractions;

// Nombres y CUIL inventados (con dígito verificador válido): el repo es público y los recibos reales tienen
// datos personales.
public class ClientesTests(ITestOutputHelper salida)
{
    const string Empleador = "30-71234567-1";
    static readonly Empleado Gomez = new("27-23456789-1", "GOMEZ LUCIA"), Rojas = new("20-45678901-4", "ROJAS PABLO"),
        Lopez = new("27-34567890-0", "LOPEZ ANA"), Ruiz = new("20-11222333-9", "RUIZ LUIS");

    [Theory]
    [InlineData("PEREZ SUELDOS OCTUBRE 2026", 10, true)]
    [InlineData("SUELDOS OCTUBRE 2026", 10, true)]
    [InlineData("10 OCTUBRE 2026", 10, true)]
    [InlineData("10 2026", 10, true)]
    [InlineData("PEREZ SUELDOS OCTUBRE 20266", 10, true)] // así está escrita una carpeta real
    [InlineData("SUELDOS SETIEMBRE 2026", 9, true)]
    [InlineData("SUELDOS NOVIEMBRE 2026", 10, false)]
    [InlineData("MAYO SUELDOS OCTUBRE 2026", 5, false)] // Mayo es el apellido del cliente
    [InlineData("12 2026", 2, false)]
    [InlineData("SUELDOS OCTUBRE 2025", 10, false)]
    public void Reconoce_la_carpeta_del_mes(string carpeta, int mes, bool es) => Assert.Equal(es, Clientes.EsDelMes(carpeta, mes, 2026));

    // Las carpetas del mes que no dicen el año: lo dice LIQUIDACIONES, o una carpeta del año adentro de ella.
    [Fact]
    public void Encuentra_la_carpeta_del_mes_sin_el_anio()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string Crear(string ruta) => Directory.CreateDirectory(Path.Combine(raiz, ruta)).FullName;
            const string Liq = @"4. SUELDOS Y CARGAS SOCIALES\1  LIQUIDACIONES DE SUELDOS 2026";
            var octubre = Crear($@"PEREZ\{Liq}\10 OCTUBRE");
            var noviembre = Crear($@"PEREZ\{Liq}\PEREZ SUELDOS NOVIEMBRE");
            Crear($@"PEREZ\{Liq}\12 DICIEMBRE");
            var diciembre = Crear($@"PEREZ\{Liq}\SUELDOS DICIEMBRE 2026");
            Crear($@"PEREZ\{Liq}\09 SEPTIEMBRE 2026\ALTA MAYO"); // adentro de un mes no se busca otro
            string perez = Path.Combine(raiz, "PEREZ");
            Assert.Equal(octubre, Clientes.CarpetaDelMes(perez, 10, 2026));
            Assert.Equal(noviembre, Clientes.CarpetaDelMes(perez, 11, 2026));
            Assert.Equal(diciembre, Clientes.CarpetaDelMes(perez, 12, 2026)); // la que dice el año, primero
            Assert.Null(Clientes.CarpetaDelMes(perez, 10, 2025));
            Assert.Null(Clientes.CarpetaDelMes(perez, 5, 2026));

            // Por año: la de 2025 está primero y no es la de 2026.
            Crear(@"GOMEZ SA\1. SUELDOS Y CARGAS SOCIALES\1  LIQUIDACIONES DE SUELDOS 2026\2025\11 NOVIEMBRE");
            var porAnio = Crear(@"GOMEZ SA\1. SUELDOS Y CARGAS SOCIALES\1  LIQUIDACIONES DE SUELDOS 2026\2026\11 NOVIEMBRE");
            Assert.Equal(porAnio, Clientes.CarpetaDelMes(Path.Combine(raiz, "GOMEZ SA"), 11, 2026));

            // En «MAYO SUELDOS NOVIEMBRE», Mayo es el cliente: el mes es el último que nombra.
            var deMayo = Crear($@"MAYO\{Liq}\MAYO SUELDOS NOVIEMBRE");
            Assert.Equal(deMayo, Clientes.CarpetaDelMes(Path.Combine(raiz, "MAYO"), 11, 2026));
            Assert.Null(Clientes.CarpetaDelMes(Path.Combine(raiz, "MAYO"), 5, 2026));
        }
        finally { Directory.Delete(raiz, true); }
    }

    // Con la carpeta de más arriba elegida, los clientes de las que los agrupan por año: personas físicas y jurídicas juntas.
    [Fact]
    public void Junta_los_clientes_de_las_carpetas_del_anio()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string Cliente(string ruta) => Directory.CreateDirectory(Path.Combine(raiz, ruta, @"4. SUELDOS Y CARGAS SOCIALES\1  LIQUIDACIONES DE SUELDOS")).Parent!.Parent!.FullName;
            var perez = Cliente(@"0 - ESTUDIO 2026\A FISICAS 2026\PEREZ JUAN");
            var gomez = Cliente(@"0 - ESTUDIO 2026\B JURIDICAS 2026\GOMEZ SA");
            Cliente(@"0 - ESTUDIO 2026\C BAJAS DE CLIENTES\ROJAS PABLO"); // no nombra el año: las bajas no están
            var antes = Cliente(@"0 - ESTUDIO 2025\A FISICAS 2025\PEREZ JUAN");
            Cliente(@"2 - SUELDOS VIEJOS\1. PEREZ JUAN (USAR LA OTRA)");
            // Una carpeta con SUELDOS pero sin LIQUIDACIONES no es un cliente: no tiene dónde buscar el mes.
            Directory.CreateDirectory(Path.Combine(raiz, @"1 ARCHIVO 2026\01- SISTEMA\SUELDOS"));
            Assert.Equal([gomez, perez], Clientes.ConSueldos(raiz, 2026));
            Assert.Equal([antes], Clientes.ConSueldos(raiz, 2025));
            // Elegida la de un grupo, como hasta ahora: sus clientes.
            Assert.Equal([perez], Clientes.ConSueldos(Path.Combine(raiz, @"0 - ESTUDIO 2026\A FISICAS 2026"), 2026));
        }
        finally { Directory.Delete(raiz, true); }
    }

    // La ruta del estudio no está en el código: es la que se eligió en cada PC, llevada al año del mes elegido.
    [Fact]
    public void La_carpeta_de_otro_anio()
    {
        Assert.Equal(@"D:\ESTUDIO 2027\CLIENTES 2027", Clientes.RaizDelAnio(@"D:\ESTUDIO 2026\CLIENTES 2026", 2027));
        Assert.Equal(@"D:\CLIENTES", Clientes.RaizDelAnio(@"D:\CLIENTES", 2027));
        // Un número más largo que termina en un año no es un año.
        Assert.Equal(@"D:\0 - ESTUDIO 2027\LEGAJO 12026", Clientes.RaizDelAnio(@"D:\0 - ESTUDIO 2026\LEGAJO 12026", 2027));
        // Otro año más arriba en la ruta es parte de un nombre: se cambia solo el de la carpeta de los clientes.
        Assert.Equal(@"D:\ESTUDIO 2019\CLIENTES 2027", Clientes.RaizDelAnio(@"D:\ESTUDIO 2019\CLIENTES 2026", 2027));
    }

    [Fact]
    public void Por_el_nombre_solo_si_es_uno()
    {
        Empleado[] nomina = [Gomez, Rojas, new("20-12345678-6", "GOMEZ PABLO")];
        Assert.Equal(Rojas, Clientes.PorNombre("Apellido y nombre: Rojas, Pablo. Legajo 3", nomina));
        // «GOMEZ» solo no alcanza: hay dos. Y «PABLO» suelto tampoco.
        Assert.Null(Clientes.PorNombre("GOMEZ legajo 3", nomina));
        Assert.Null(Clientes.PorNombre("PABLO", nomina));
        Assert.Equal(Gomez, Clientes.PorNombre("GÓMEZ LUCÍA", nomina));
    }

    // Las palabras que ya tienen dueño en la hoja (el empleador del encabezado, y quien está por su CUIL) no alcanzan
    // para decir que también está otro.
    [Fact]
    public void Las_palabras_que_ya_tienen_dueno_no_nombran_a_otro()
    {
        Empleado maria = new("27-23456789-1", "GOMEZ MARIA"), jose = new("27-34567890-0", "GOMEZ MARIA JOSE");
        // El recibo de María, leído con su CUIL: María José no está ahí, aunque sus dos primeras palabras sí.
        Assert.Empty(Clientes.Nombrados("GOMEZ, MARIA CUIL 27-23456789-1", [maria, jose], [maria.Cuil]));
        // Las dos en la misma hoja, escaneadas de a dos: «JOSE» no es de María, así que María José también está.
        Assert.Equal([jose], Clientes.Nombrados("GOMEZ, MARIA CUIL 27-23456789-1 GOMEZ, MARIA JOSE CUIL 27-3?5?7890-", [maria, jose], [maria.Cuil]));

        // El hijo del empleador, con su apellido y uno de sus nombres: en el recibo de López está López, no él...
        Empleado hijo = new("20-45678901-4", "PEREZ JUAN PABLO");
        Assert.Equal([Lopez], Clientes.Nombrados("PEREZ JUAN CARLOS CUIT 30-71234567-1 LOPEZ, ANA", [hijo, Lopez], [], "PEREZ JUAN CARLOS"));
        // ...pero sí en el suyo, que trae además «PABLO».
        Assert.Equal([hijo], Clientes.Nombrados("PEREZ JUAN CARLOS CUIT 30-71234567-1 PEREZ, JUAN PABLO", [hijo, Lopez], [], "PEREZ JUAN CARLOS"));
    }

    [Fact]
    public void Con_un_cuil_casi_igual_si_tambien_esta_el_nombre()
    {
        Empleado[] nomina = [Gomez, Rojas, Lopez];
        // Un 6 leído como 8, y el verificador tapado por la cajita.
        Assert.Equal(Rojas, Clientes.PorCuilParecido("ROJAS PABLO C.U.I.L. 20-45878901-", nomina));
        // Dos dígitos cambiados, todavía; tres, ya no.
        Assert.Equal(Rojas, Clientes.PorCuilParecido("ROJAS 20-46878901-4", nomina));
        Assert.Null(Clientes.PorCuilParecido("ROJAS 20-46878991-4", nomina));
        // Sin el nombre no alcanza.
        Assert.Null(Clientes.PorCuilParecido("C.U.I.L. 20-45878901-", nomina));
        // Dos hermanos con el DNI casi igual y el mismo apellido: no decide.
        Empleado[] hermanos = [new("20-30111222-3", "PEREZ JUAN"), new("20-30111223-1", "PEREZ ANA")];
        Assert.Null(Clientes.PorCuilParecido("PEREZ 20-30111228-5", hermanos));
    }

    [Fact]
    public void Encuentra_el_cuil_de_la_nomina_como_lo_lea_el_ocr()
    {
        string[] nomina = [Gomez.Cuil, Rojas.Cuil, Lopez.Cuil];
        // Sin guiones, con puntos, con espacios y con letras en vez de números: así lo devuelve el OCR de Windows.
        Assert.Equal([Gomez.Cuil], Clientes.DeLaNomina("CUIL. 27234567891 0 Años", nomina));
        Assert.Equal([Rojas.Cuil], Clientes.DeLaNomina("PEREZ, JUAN 20.45678901-4 VIAMONTE", nomina));
        Assert.Equal([Lopez.Cuil], Clientes.DeLaNomina("CUIL 27 - 3456789O - 0", nomina));
        Assert.Equal([Rojas.Cuil], Clientes.DeLaNomina("cuil 2O-4S678901-4", nomina));
        // Sin el dígito verificador, como queda en la cajita del recibo, que lo tapa con el borde.
        Assert.Equal([Rojas.Cuil], Clientes.DeLaNomina("C.U.I.L. 20-45678901- BANCO", nomina));
        // Un CUIL que no es de la nómina, o uno al que le falta un dígito del DNI, no cuenta.
        Assert.Empty(Clientes.DeLaNomina("20-12345678-6 y 27-2345678-1", nomina));
    }

    // Una imagen de 2×1: A a la izquierda y B a la derecha.
    [Fact]
    public void Gira_en_sentido_horario()
    {
        byte[] ab = [1, 1, 1, 255, 2, 2, 2, 255], ba = [2, 2, 2, 255, 1, 1, 1, 255];
        var (g, w, h) = Retoque.Girar(ab, 2, 1, 90);
        Assert.Equal((1, 2), (w, h));
        Assert.Equal(ab, g); // A arriba, B abajo
        Assert.Equal(ba, Retoque.Girar(ab, 2, 1, 270).Px); // B arriba
        Assert.Equal(ba, Retoque.Girar(ab, 2, 1, 180).Px);
    }

    [Fact]
    public void Endereza_en_sentido_horario()
    {
        const int w = 200, h = 100;
        var px = Enumerable.Repeat((byte)255, w * h * 4).ToArray();
        for (var x = 20; x < 180; x++)
            for (var c = 0; c < 3; c++) px[(50 * w + x) * 4 + c] = 0;
        var r = Retoque.Enderezar(px, w, h, 5);
        int Fila(int x) => Enumerable.Range(0, h).MinBy(y => r[(y * w + x) * 4]);
        // Girada 5° a la derecha, la raya baja por el lado derecho (tan 5° × 70 ≈ 6) y sube por el izquierdo.
        Assert.InRange(Fila(170), 54, 58);
        Assert.InRange(Fila(30), 42, 46);
    }

    [Fact]
    public void Estira_el_contraste_de_una_foto_lavada()
    {
        // La mitad gris oscuro (la letra) y la mitad gris claro (el papel): una foto lavada.
        var px = new byte[100 * 4];
        for (var i = 0; i < 100; i++)
        {
            px[i * 4] = px[i * 4 + 1] = px[i * 4 + 2] = (byte)(i < 50 ? 120 : 190);
            px[i * 4 + 3] = 255;
        }
        var r = Retoque.Contraste(px);
        Assert.Equal(255, r[99 * 4]); // el papel queda blanco
        Assert.InRange(r[0], 30, 60); // la letra, mucho más oscura, sin pasar del triple de contraste
    }

    [Fact]
    public void Achica_promediando_y_agranda_interpolando()
    {
        var px = new byte[4 * 4 * 4];
        for (var i = 0; i < 16; i++) px[i * 4] = px[i * 4 + 1] = px[i * 4 + 2] = (byte)(i % 2 == 0 ? 0 : 200);
        var (chica, w, h) = Retoque.Ajustar(px, 4, 4, 2, agrandar: false);
        Assert.Equal((2, 2), (w, h));
        Assert.Equal(100, chica[0]); // el promedio de negro y gris, no uno de los dos
        Assert.Equal((8, 8), (Retoque.Ajustar(px, 4, 4, 100, agrandar: true).Ancho, Retoque.Ajustar(px, 4, 4, 100, agrandar: true).Alto)); // hasta el doble
        Assert.Equal((4, 4), (Retoque.Ajustar(px, 4, 4, 100, agrandar: false).Ancho, Retoque.Ajustar(px, 4, 4, 100, agrandar: false).Alto));
    }

    // ---- Un cliente armado como los del estudio ----

    static void Pdf(string ruta, params (string Texto, double X, double Y)[][] hojas)
    {
        var b = new PdfDocumentBuilder();
        var fuente = b.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var hoja in hojas)
        {
            var p = b.AddPage(PageSize.A4);
            foreach (var (texto, x, y) in hoja) p.AddText(texto, 8, new PdfPoint(x, y), fuente);
        }
        File.WriteAllBytes(ruta, b.Build());
    }

    // Como la nómina de AFIP: una columna por empleado, con el CUIL y el nombre en dos renglones.
    static (string, double, double)[] Nomina(params Empleado[] empleados) =>
    [
        ("CUIT:", 40, 800), (Empleador, 100, 800), ("Periodo:", 300, 800), ("10/2026", 350, 800),
        ("Contribuyente:", 40, 788),
        ("CUIL", 40, 760), ("Suma Totales", 500, 760), ("Apellido y Nombre", 10, 748), ("Obra Social", 10, 725),
        .. empleados.SelectMany((e, i) => new (string, double, double)[]
        {
            (e.Cuil, 100 + i * 100, 760), (e.Nombre.Split(' ')[0], 100 + i * 100, 748), (e.Nombre.Split(' ')[1], 100 + i * 100, 738),
        }),
    ];

    // Como el recibo del sistema de sueldos, con el espacio para la firma.
    static (string, double, double)[] Recibo(Empleado e) =>
    [
        ("PEREZ JUAN", 40, 800), ($"CUIT {Empleador}", 300, 800),
        ("APELLIDO Y NOMBRE", 40, 760), ("CUIL", 250, 760), ("PERIODO", 400, 760),
        (e.Nombre.Replace(" ", ", "), 40, 748), (e.Cuil, 250, 748), ("10/2026", 400, 748),
        ("SUELDO NETO", 40, 400), ("FIRMA DEL EMPLEADOR", 60, 200), ("FIRMA DEL EMPLEADO", 350, 200),
    ];

    static string Cliente(string raiz, string nombre, bool conFirmados)
    {
        var mes = Path.Combine(raiz, nombre, "4. SUELDOS Y CARGAS SOCIALES", "1  LIQUIDACIONES DE SUELDOS 2026", $"{nombre} SUELDOS OCTUBRE 2026");
        Directory.CreateDirectory(Path.Combine(mes, "SUSS Y SIND"));
        Pdf(Path.Combine(mes, "SUSS Y SIND", $"{nombre} SUSS NOMINA 10 2026.pdf"), Nomina(Gomez, Rojas, Lopez, Ruiz));
        Pdf(Path.Combine(mes, $"{nombre} RECIBOS 10 2026.PDF"), Recibo(Gomez), Recibo(Rojas), Recibo(Lopez));
        // El resumen trae los CUIL pero no es un recibo.
        (string, double, double)[] resumen = [("APELLIDO Y NOMBRE", 40, 760), .. new[] { Gomez, Rojas, Lopez, Ruiz }.Select((e, i) => (e.Cuil, 40.0, 740.0 - i * 12))];
        Pdf(Path.Combine(mes, $"{nombre} RESUMEN 10 2026.pdf"), resumen);
        if (conFirmados)
        {
            var firmados = Directory.CreateDirectory(Path.Combine(mes, "RECIBOS FIRMADOS OCTUBRE")).FullName;
            foreach (var foto in new[] { "WhatsApp Image 1.jpeg", "WhatsApp Image 2.jpeg", "WhatsApp Image 3.jpeg" })
                File.WriteAllBytes(Path.Combine(firmados, foto), [0xFF, 0xD8]); // el OCR de la prueba no los abre
        }
        Directory.CreateDirectory(Path.Combine(raiz, "SIN EMPLEADOS", "1. IMPUESTOS"));
        return Path.Combine(raiz, nombre);
    }

    // El OCR de la prueba: la primera foto trae el CUIL, la segunda solo el nombre y la tercera, nada legible.
    static readonly Dictionary<string, string> Fotos = new()
    {
        ["WhatsApp Image 1.jpeg"] = $"APELLIDO Y NOMBRE GOMEZ, LUCIA CUIL {Gomez.Cuil} FIRMA DEL EMPLEADO",
        ["WhatsApp Image 2.jpeg"] = "APELLIDO Y NOMBRE ROJAS, PABLO CUIL 2?-4??78901-4 PERIODO 10/2026",
        ["WhatsApp Image 3.jpeg"] = "a o 1 / . ;",
        // Ilegibles, pero con el nombre del empleado en el archivo; la baja no es un recibo aunque lo nombre.
        ["RUIZ LUIS RECIBO OCT 2026.jpeg"] = "x 1 / ;",
        ["BAJA LOPEZ ANA.jpeg"] = "CONSTANCIA DEL TRABAJADOR Baja",
    };

    static readonly LeerImagen Leer = (ruta, hoja, buscado) => Task.FromResult(new Lectura(Fotos[Path.GetFileName(ruta)], true, 180, 1.5));

    [Fact]
    public async Task Lee_las_hojas_escaneadas_a_la_vez_con_un_tope()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            var mes = Path.Combine(cliente, "4. SUELDOS Y CARGAS SOCIALES", "1  LIQUIDACIONES DE SUELDOS 2026", "PEREZ JUAN SUELDOS OCTUBRE 2026");
            var firmados = Directory.CreateDirectory(Path.Combine(mes, "RECIBOS FIRMADOS OCTUBRE")).FullName;
            // Un PDF escaneado de ocho hojas sin texto, dos de cada empleado.
            Pdf(Path.Combine(firmados, "ESCANEO.pdf"), Enumerable.Range(0, 8).Select(_ => Array.Empty<(string, double, double)>()).ToArray());
            Empleado[] orden = [Gomez, Rojas, Lopez, Ruiz];
            int ahora = 0, maximo = 0;
            // Sincrónico, como el de verdad: dibujar la hoja y leerla no tienen ningún await. Con un Task.Delay acá la
            // prueba pasaba aunque la app leyera de a una hoja (medido con un cliente real: un núcleo de cuatro).
            LeerImagen lento = (ruta, hoja, buscado) =>
            {
                var n = Interlocked.Increment(ref ahora);
                lock (orden) maximo = Math.Max(maximo, n);
                Thread.Sleep(50);
                Interlocked.Decrement(ref ahora);
                return Task.FromResult(new Lectura($"CUIL {orden[(hoja - 1) % 4].Cuil}", Ocr: true));
            };
            var r = await Clientes.Revisar(cliente, 10, 2026, null, lento, new Memoria(Path.Combine(raiz, "memoria.json")), _ => { }, CancellationToken.None);
            // Cada hoja con su lectura, en orden: a Gómez le tocan la 1 y la 5.
            Assert.Equal(["1,5", "2,6", "3,7", "4,8"], r.Renglones.Select(x => string.Join(",", x.Firmado.Select(h => h.Hoja).Order())));
            // Varias a la vez, pero nunca más que el tope (núcleos, y lo que entra en la memoria).
            Assert.InRange(maximo, Math.Min(2, Clientes.ALaVez), Clientes.ALaVez);
        }
        finally { Directory.Delete(raiz, recursive: true); }
    }

    // La carpeta del mes, y la de firmados (vacía), de un cliente armado como los del estudio.
    static string Mes(string cliente) => Path.Combine(cliente, "4. SUELDOS Y CARGAS SOCIALES", "1  LIQUIDACIONES DE SUELDOS 2026",
        $"{Path.GetFileName(cliente)} SUELDOS OCTUBRE 2026");
    static string Firmados(string cliente) => Directory.CreateDirectory(Path.Combine(Mes(cliente), "RECIBOS FIRMADOS OCTUBRE")).FullName;

    [Fact]
    public void Dice_cuando_lo_que_se_guarda_cambia_de_nombre()
    {
        var juan = new Empleado("20-12345678-6", "PEREZ JUAN");
        Hallazgo Foto(string ruta, int hoja = 1) => new(ruta, hoja, new Lectura("", Ocr: true));
        Escritura Corregido(params Hallazgo[] hojas) => new(Accion.Corregido, Path.Combine("firmados", "PEREZ JUAN 10 2026.pdf"), juan, [.. hojas]);

        Assert.Equal("Nombre corregido de «IMG_2034.jpg»: se guarda como «PEREZ JUAN 10 2026.pdf», y el original queda como está.",
            Clientes.NombreCorregido(Corregido(Foto(Path.Combine("fotos", "IMG_2034.jpg")))));
        // Dos hojas del mismo escaneo son un solo original; dos fotos, dos.
        Assert.Contains("de «escaneo.pdf»:", Clientes.NombreCorregido(Corregido(Foto("escaneo.pdf", 1), Foto("escaneo.pdf", 2))));
        Assert.Contains("de «a.jpg» y «b.jpg»: se guarda como «PEREZ JUAN 10 2026.pdf», y los originales quedan como están.",
            Clientes.NombreCorregido(Corregido(Foto("a.jpg"), Foto("b.jpg"))));
        // Si la foto ya se llamaba así, el nombre no cambia: no hay lápiz.
        Assert.Null(Clientes.NombreCorregido(Corregido(Foto("PEREZ JUAN 10 2026.jpeg"))));
    }

    [Fact]
    public async Task Reconoce_las_bajas_y_su_liquidacion_final()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            var bajas = Directory.CreateDirectory(Path.Combine(Mes(cliente), "BAJAS")).FullName;
            // López, con la constancia de baja de ARCA, que dice cuándo se fue.
            Pdf(Path.Combine(bajas, "BAJA LOPEZ 15 10 2026.pdf"),
                [("CONSTANCIA DEL TRABAJADOR", 40, 800), ("Baja", 40, 785), ("CUIL:", 40, 700), (Lopez.Cuil, 80, 700),
                 ("Fecha Inicio: 01/01/2026", 40, 680), ("Fecha Cese: 15/10/2026", 250, 680)]);
            // Ruiz, solo con su liquidación final sin firmar: se reconoce por el nombre del archivo.
            Pdf(Path.Combine(bajas, "LIQ FINAL RUIZ 20 10 2026.PDF"), Recibo(Ruiz));
            // La liquidación final firmada de López, escaneada, con las bajas firmadas: cuenta por el nombre del archivo, con
            // cualquier palabra de su nombre (la nómina no siempre pone el apellido primero). La baja firmada de Ruiz no es su
            // liquidación final.
            var firmadas = Directory.CreateDirectory(Path.Combine(Mes(cliente), "BAJAS FIRMADAS")).FullName;
            Pdf(Path.Combine(firmadas, "LIQ FINAL 15 10 2026 ANA.pdf"), [("escaneada", 40, 800)]);
            Pdf(Path.Combine(firmadas, "BAJA RUIZ 20 10 2026.pdf"), [("escaneada", 40, 800)]);
            var r = await Clientes.Revisar(cliente, 10, 2026, null, null, new Memoria(Path.Combine(raiz, "memoria.json")), _ => { }, CancellationToken.None);
            Assert.Equal([null, null, "15/10/2026", "20/10/2026"], r.Renglones.Select(x => x.Baja));
            Assert.Equal(Firma.EnBajas, r.Renglones[2].Firma);
            Assert.DoesNotContain(Lopez.Cuil, Clientes.Lista(r));
            // La constancia no es el recibo de nadie, y la lista dice qué falta de los que se fueron.
            Assert.Equal(Firma.Falta, r.Renglones[3].Firma);
            Assert.Contains($"CUIL {Ruiz.Cuil} · baja el 20/10/2026: falta la liquidación final firmada", Clientes.Lista(r));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task Una_constancia_entre_los_firmados_no_es_un_recibo()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            File.WriteAllBytes(Path.Combine(Firmados(cliente), "ALTA FIRMADA.jpeg"), [0xFF, 0xD8]);
            // El alta firmada de Gómez trae su CUIL, pero no es su recibo.
            LeerImagen alta = (_, _, _) => Task.FromResult(new Lectura(
                $"Simplificación Registral CONSTANCIA DEL TRABAJADOR Alta CUIL: {Gomez.Cuil} Fecha Inicio: 21/10/2026 Fecha Cese:", Ocr: true));
            var r = await Clientes.Revisar(cliente, 10, 2026, null, alta, new Memoria(Path.Combine(raiz, "memoria.json")), _ => { }, CancellationToken.None);
            Assert.Equal(Firma.Falta, r.Renglones[0].Firma);
            Assert.Null(r.Renglones[0].Baja);
            Assert.Empty(r.Ilegibles);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Theory]
    [InlineData("Simplificación Registral CONSTANCIA DEL TRABAJADOR Alta Original para el empleador Fecha Inicio: 21/10/2026 Fecha Cese:", "ALTA", "21 10 2026")]
    [InlineData("CONSTANCIA DEL TRABAJADOR\nBaja\nFecha Inicio: 01/03/2025 Fecha Cese: 23/10/2026 Situación de baja", "BAJA", "23 10 2026")]
    [InlineData("CONSTANCIA DEL TRABAJADOR Modificación de Alta Fecha Inicio: 01/03/2025 Fecha de Impresión: 05/10/2026", "MODIFICACION", "05 10 2026")]
    // Como lo leyó el OCR en una foto: «Inicio» con las dos i leídas como l.
    [InlineData("CONSTANCIA DEL TRABAJADOR Alta Fecha Inlclo: 02/11/2026", "ALTA", "02 11 2026")]
    // Sin el tipo debajo del título: la fecha de cese dice que es una baja.
    [InlineData("CONSTANCIA DEL TRABAJADOR x ; Fecha Cese: 15/10/2026", "BAJA", "15 10 2026")]
    // Una fecha que no existe no es la de ninguna carpeta.
    [InlineData("CONSTANCIA DEL TRABAJADOR Baja Fecha Cese: 15/13/2026", "BAJA", null)]
    public void Lee_el_tipo_y_la_fecha_de_una_constancia(string texto, string tipo, string? fecha)
    {
        Assert.Equal((tipo, fecha), Clientes.LeerConstancia(texto)!.Value);
        Assert.Null(Clientes.LeerConstancia("RECIBO DE HABERES PERIODO 10/2026"));
    }

    [Fact]
    public async Task Guarda_aparte_las_altas_y_bajas_firmadas_que_llegan_con_los_recibos()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            var firmados = Firmados(cliente);
            // El estudio ya tiene la carpeta de las bajas de octubre, y está la carpeta de noviembre.
            var bajas = Directory.CreateDirectory(Path.Combine(Mes(cliente), "BAJAS FIRMADAS OCTUBRE")).FullName;
            var noviembre = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(Mes(cliente))!, "PEREZ JUAN SUELDOS NOVIEMBRE 2026")).FullName;
            var textos = new Dictionary<string, string>
            {
                // El alta de Gómez, con «Inicio» como lo leyó el OCR en una foto real.
                ["alta gomez.jpeg"] = $"Simplificación Registral CONSTANCIA DEL TRABAJADOR Alta CUIL: {Gomez.Cuil} Fecha Inlclo: 21/10/2026 Fecha Cese:",
                // La de Ruiz, que empieza a trabajar en noviembre.
                ["alta ruiz.jpeg"] = $"CONSTANCIA DEL TRABAJADOR Alta CUIL: {Ruiz.Cuil} Fecha Inicio: 02/11/2026",
                // La baja de López, en dos fotos y sin el CUIL legible: se la encuentra por el nombre.
                ["IMG_0412.jpeg"] = "CONSTANCIA DEL TRABAJADOR\nBaja Apellido y nombre: LOPEZ ANA CUIL: 2?-3??6789 Fecha Cese: 15/10/2026",
                ["IMG_0413.jpeg"] = "CONSTANCIA DEL TRABAJADOR\nBaja Apellido y nombre: LOPEZ ANA CUIL: 2?-3??6789 Fecha Cese: 15/10/2026",
                // La de Rojas, que el estudio ya guardó a mano en la carpeta de las bajas, en otra foto.
                ["baja rojas.jpeg"] = $"CONSTANCIA DEL TRABAJADOR Baja CUIL: {Rojas.Cuil} Fecha Cese: 10/10/2026",
                // Y una que no se sabe de quién es.
                ["constancia.jpeg"] = "CONSTANCIA DEL TRABAJADOR Baja Fecha Cese: 15/10/2026",
            };
            // Cada foto con otros bytes: así se ve cuál copió el estudio.
            foreach (var foto in textos.Keys) File.WriteAllBytes(Path.Combine(firmados, foto), [0xFF, 0xD8, .. System.Text.Encoding.UTF8.GetBytes(foto)]);
            // Una de las fotos de la baja de López ya la copió el estudio a su carpeta, tal cual, y la de Rojas la guardó
            // escaneada, en un PDF sin texto que hay que leer: esas dos ya están.
            File.Copy(Path.Combine(firmados, "IMG_0413.jpeg"), Path.Combine(bajas, "BAJA LOPEZ.jpeg"));
            Pdf(Path.Combine(bajas, "ESCANEO.pdf"), Array.Empty<(string, double, double)>()); // una hoja, sin texto
            var aMano = new Dictionary<string, string>
            {
                ["BAJA LOPEZ.jpeg"] = textos["IMG_0413.jpeg"],
                ["ESCANEO.pdf"] = "CONSTANCIA DEL TRABAJADOR Baja Apellido y nombre: ROJAS PABLO Fecha Cese: 10/10/2026",
            };
            // La de ARCA tal cual, con su texto, es la sin firmar: no se guarda.
            Pdf(Path.Combine(firmados, "BAJA ROJAS.pdf"),
                [("CONSTANCIA DEL TRABAJADOR", 40, 800), ("Baja", 40, 785), ("CUIL:", 40, 700), (Rojas.Cuil, 80, 700), ("Fecha Cese: 10/10/2026", 250, 680)]);
            LeerImagen leer = (ruta, _, _) => Task.FromResult(new Lectura(textos.GetValueOrDefault(Path.GetFileName(ruta)) ?? aMano[Path.GetFileName(ruta)], Ocr: true));
            var memoria = new Memoria(Path.Combine(raiz, "memoria.json"));
            var r = await Clientes.Revisar(cliente, 10, 2026, null, leer, memoria, _ => { }, CancellationToken.None);

            // Cada una con el nombre que le pone el estudio, en la carpeta de las altas y bajas del mes de su fecha: la baja, en
            // la que ya había; el alta, no en la de las bajas; y la de noviembre, en noviembre. La baja ya estaba.
            var gomez = Path.Combine(Mes(cliente), "ALTAS Y BAJAS FIRMADAS", "ALTA GOMEZ LUCIA 21 10 2026.pdf");
            Assert.Equal(
                [(gomez, false, false),
                 (Path.Combine(noviembre, "ALTAS Y BAJAS FIRMADAS", "ALTA RUIZ LUIS 02 11 2026.pdf"), false, false),
                 (Path.Combine(bajas, "BAJA LOPEZ ANA 15 10 2026.pdf"), true, true),
                 (Path.Combine(bajas, "BAJA ROJAS PABLO 10 10 2026.pdf"), false, true)],
                r.Constancias.OrderBy(c => c.Archivo).Select(c => (c.Ruta, c.PorNombre, c.EnSuCarpeta)));
            Assert.Equal(2, r.Constancias.Single(c => c.PorNombre).Hojas.Count);
            Assert.Contains("constancia.jpeg: es una baja firmada, pero no encontré de quién", r.Avisos);
            // Ninguna es el recibo de nadie.
            Assert.All(r.Renglones, x => Assert.Equal(Firma.Falta, x.Firma));
            Assert.Empty(r.Ilegibles);

            // Se guardan siempre, con las carpetas nuevas antes, y sin el CUIL en las palabras clave: así ninguna revisión
            // la cuenta como el recibo de esa persona.
            var plan = Clientes.Planear(r, new HashSet<string>()).Where(e => e.Accion is Accion.AltaOBaja or Accion.Carpeta).ToList();
            Assert.Equal(2, plan.Count(e => e.Accion == Accion.Carpeta));
            Assert.Equal(r.Constancias.Where(c => !c.EnSuCarpeta).Select(c => c.Ruta), plan.Where(e => e.Accion == Accion.AltaOBaja).Select(e => e.Ruta));
            Corregir corregir = _ => Task.FromResult((Convert.FromBase64String(Jpeg), 2, 2));
            foreach (var e in plan) await Clientes.Escribir(e, r, corregir);
            using (var doc = PdfDocument.Open(gomez)) Assert.Equal("constancia ALTA", doc.Information.Keywords);
            Assert.Equal(["BAJA LOPEZ.jpeg", "ESCANEO.pdf"], Directory.GetFiles(bajas).Select(Path.GetFileName).Order());

            // Revisado de nuevo, ya están: no se guarda nada más. Los originales siguen donde estaban.
            r = await Clientes.Revisar(cliente, 10, 2026, null, leer, memoria, _ => { }, CancellationToken.None);
            Assert.Equal(4, r.Constancias.Count(c => c.EnSuCarpeta));
            Assert.DoesNotContain(Clientes.Planear(r, new HashSet<string>()), e => e.Accion == Accion.AltaOBaja);
            Assert.All(textos.Keys, foto => Assert.True(File.Exists(Path.Combine(firmados, foto))));

            // Sin el OCR, con una foto nueva en la carpeta de las bajas que todavía no se leyó, no se sabe si la de Rojas ya
            // está: no se ofrece, y esa foto queda por leer.
            File.WriteAllBytes(Path.Combine(bajas, "otra.jpeg"), [0xFF, 0xD8, 0x02]);
            r = await Clientes.Revisar(cliente, 10, 2026, null, null, memoria, _ => { }, CancellationToken.None);
            Assert.DoesNotContain(r.Constancias, c => c.Empleado == Rojas);
            Assert.Equal(1, r.PorLeer);
            Assert.DoesNotContain(Clientes.Planear(r, new HashSet<string>()), e => e.Accion == Accion.AltaOBaja);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task Una_hoja_con_dos_recibos_cuenta_para_los_dos()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            File.WriteAllBytes(Path.Combine(Firmados(cliente), "ESCANEO.jpeg"), [0xFF, 0xD8]);
            // Escaneados de a dos: el CUIL de Gómez salió entero; el de Rojas no, pero está su nombre.
            LeerImagen deADos = (_, _, _) => Task.FromResult(new Lectura(
                $"APELLIDO Y NOMBRE GOMEZ, LUCIA CUIL {Gomez.Cuil} APELLIDO Y NOMBRE ROJAS, PABLO CUIL 2?-4??78901-4", Ocr: true));
            var r = await Clientes.Revisar(cliente, 10, 2026, null, deADos, new Memoria(Path.Combine(raiz, "memoria.json")), _ => { }, CancellationToken.None);
            // Los dos están; la marca de revisar es solo de Rojas, no de Gómez, aunque compartan la hoja.
            Assert.Equal([Firma.Firmado, Firma.PorNombre, Firma.Falta, Firma.Falta], r.Renglones.Select(x => x.Firma));
            Assert.Empty(r.Ilegibles);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task Un_escaneo_con_texto_propio_pasa_por_la_lectura_a_fondo()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var memoria = new Memoria(Path.Combine(raiz, "memoria.json"));
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            // Un PDF con el texto que le puso el escáner: el CUIL de Gómez salió bien; de Rojas, solo el nombre.
            Pdf(Path.Combine(Firmados(cliente), "ESCANEO.pdf"),
                [("GOMEZ LUCIA", 40, 800), (Gomez.Cuil, 250, 800), ("ROJAS PABLO", 40, 400), ("2?-4??78901-4", 250, 400)]);
            var r = await Clientes.Revisar(cliente, 10, 2026, null, null, memoria, _ => { }, CancellationToken.None);
            Assert.Equal([Firma.Firmado, Firma.PorNombre], r.Renglones.Take(2).Select(x => x.Firma));
            // Tiene texto, pero queda alguien por revisar: va a la lectura a fondo, que busca el CUIL de Rojas y no cualquiera.
            Assert.Single(Clientes.Dificiles(r));
            Func<string, bool>? buscado = null;
            LeerImagen aFondo = (_, _, b) =>
            {
                buscado = b;
                return Task.FromResult(new Lectura($"ROJAS PABLO CUIL {Rojas.Cuil} GOMEZ LUC1A 27-2345", Ocr: true)); // al de Gómez lo lee peor
            };
            Assert.Equal(1, await Clientes.Profundizar(r, aFondo, memoria, _ => { }, CancellationToken.None));
            Assert.False(buscado!($"CUIL {Gomez.Cuil}"));
            Assert.True(buscado!($"CUIL {Rojas.Cuil}"));
            // Con los dos textos, los dos quedan firmados, y la hoja no se vuelve a leer.
            var otra = await Clientes.Revisar(cliente, 10, 2026, null, null, memoria, _ => { }, CancellationToken.None);
            Assert.Equal([Firma.Firmado, Firma.Firmado], otra.Renglones.Take(2).Select(x => x.Firma));
            Assert.Empty(Clientes.Dificiles(otra));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task Sabe_si_el_cliente_no_mando_nada()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var memoria = new Memoria(Path.Combine(raiz, "memoria.json"));
            // Sin carpeta de firmados: no mandó nada, y hay originales para armarlos con iniciales.
            var nada = await Clientes.Revisar(Cliente(raiz, "PEREZ JUAN", conFirmados: false), 10, 2026, null, Leer, memoria, _ => { }, CancellationToken.None);
            Assert.True(Clientes.NoMandoNada(nada));
            // Con la foto firmada de Gómez ya mandó algo, aunque falten otros.
            var algo = await Clientes.Revisar(Cliente(raiz, "PEREZ ANA", conFirmados: true), 10, 2026, null, Leer, memoria, _ => { }, CancellationToken.None);
            Assert.False(Clientes.NoMandoNada(algo));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task Revisa_y_guarda_sin_pisar_nada()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        var memoria = new Memoria(Path.Combine(raiz, "memoria.json"));
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: true);
            Assert.Equal([cliente], Clientes.ConSueldos(raiz, 2026));

            var r = await Clientes.Revisar(cliente, 10, 2026, null, Leer, memoria, _ => { }, CancellationToken.None);
            Assert.Empty(r.Avisos);
            Assert.Equal([Gomez, Rojas, Lopez, Ruiz], r.Nomina!.Empleados);
            Assert.Equal([Firma.Firmado, Firma.PorNombre, Firma.Falta, Firma.Falta], r.Renglones.Select(x => x.Firma));
            Assert.Equal("WhatsApp Image 3.jpeg", Path.GetFileName(Assert.Single(r.Ilegibles).Ruta));
            // El recibo sin firmar de cada uno sale del PDF de todos juntos; el resumen no cuenta, y Ruiz no tiene.
            Assert.Equal([1, 2, 3], r.Renglones.Take(3).Select(x => Assert.Single(x.SinFirmar).Hoja));
            Assert.Empty(r.Renglones[3].SinFirmar);
            // De esos recibos sale también cómo se llama el empleador, que está en el encabezado de todos.
            Assert.All(r.Renglones.Take(3), x => Assert.Equal("PEREZ JUAN", x.SinFirmar[0].Lectura.Empleador));

            // La segunda revisión sale de la memoria: un OCR que falla no se llega a usar.
            LeerImagen roto = (_, _, _) => throw new InvalidOperationException("no debería leer de nuevo");
            var otra = await Clientes.Revisar(cliente, 10, 2026, null, roto, memoria, _ => { }, CancellationToken.None);
            Assert.Equal(r.Renglones.Select(x => x.Firma), otra.Renglones.Select(x => x.Firma));

            // Un archivo que ya existe con el nombre de destino no se pisa: ni se propone.
            var firmados = r.Firmados!;
            var ocupado = Path.Combine(firmados, "GOMEZ LUCIA 10 2026.pdf");
            File.WriteAllText(ocupado, "de otro");
            Assert.DoesNotContain(Clientes.Planear(r, new HashSet<string>()), e => e.Ruta == ocupado);
            File.Delete(ocupado);
            var plan = Clientes.Planear(r, new HashSet<string> { Lopez.Cuil, Ruiz.Cuil });
            Assert.All(plan, e => Assert.False(File.Exists(e.Ruta)));
            Assert.Equal(
            [
                (Accion.Corregido, "GOMEZ LUCIA 10 2026.pdf"),
                (Accion.Corregido, "ROJAS PABLO 10 2026.pdf"), // encontrado solo por el nombre: se guarda igual
                (Accion.Iniciales, "LOPEZ ANA 10 2026.pdf"), // Ruiz no tiene recibo sin firmar: no hay sobre qué estampar
                (Accion.Consolidado, "PEREZ JUAN RECIBOS FIRMADOS 10 2026.pdf"), // los dos firmados y la de las iniciales
                (Accion.Lista, "FALTAN RECIBOS FIRMADOS 10 2026.txt"),
            ], plan.Select(e => (e.Accion, Path.GetFileName(e.Ruta))));
            // Todo va a los firmados: el PDF sin firmar de todos juntos es el que el estudio le manda al cliente, y no se
            // separa ni se toca.
            Assert.All(plan, e => Assert.Equal(firmados, Path.GetDirectoryName(e.Ruta)));

            // Una foto «corregida» de mentira: lo que importa acá es que el PDF se arme con ella.
            var jpeg = await WindowsOcr.Jpeg(Enumerable.Repeat((byte)200, 8 * 6 * 4).ToArray(), 8, 6);
            Corregir corregir = h => Task.FromResult((jpeg, 8, 6));
            foreach (var e in plan.Where(e => e.Accion != Accion.Lista)) await Clientes.Escribir(e, r, corregir);

            var iniciales = plan.Single(e => e.Accion == Accion.Iniciales);
            using (var d = PdfDocument.Open(iniciales.Ruta))
            {
                Assert.Contains("iniciales", d.Information.Keywords);
                Assert.Contains("L.A.", string.Join(" ", d.GetPage(1).GetWords().Select(w => w.Text)));
            }
            using (var d = PdfDocument.Open(plan[0].Ruta)) Assert.Equal(1, d.NumberOfPages);
            using (var d = PdfDocument.Open(plan.Single(e => e.Accion == Accion.Consolidado).Ruta))
            {
                Assert.Equal(3, d.NumberOfPages);
                Assert.Contains($"CUIL {Gomez.Cuil}", Palabras(d.GetPage(1)));
                Assert.Contains($"POR NOMBRE {Rojas.Cuil}", Palabras(d.GetPage(2)));
                // La de López, estampada en el mismo guardado y marcada: la revisión de abajo no la cuenta como firmada.
                Assert.Contains($"INICIALES {Lopez.Cuil}", Palabras(d.GetPage(3)));
                Assert.Contains("L.A.", Palabras(d.GetPage(3)));
            }

            // Si mientras tanto apareció el archivo, falla en vez de pisarlo.
            await Assert.ThrowsAsync<IOException>(() => Clientes.Escribir(iniciales, r, corregir));

            // La lista se escribe con el cliente revisado de nuevo: López ya tiene las iniciales del estudio, y Rojas
            // sigue para revisar, también en la lista. Su PDF guardado lleva su CUIL en las palabras clave, pero lo puso
            // la app: no lo vuelve firmado.
            var nueva = await Clientes.Revisar(cliente, 10, 2026, null, Leer, memoria, _ => { }, CancellationToken.None);
            Assert.Equal([Firma.Firmado, Firma.PorNombre, Firma.ConIniciales, Firma.Falta], nueva.Renglones.Select(x => x.Firma));
            await Clientes.Escribir(plan[^1], nueva, corregir);
            var lista = File.ReadAllText(plan[^1].Ruta);
            salida.WriteLine(lista);
            Assert.Contains("Falta 1:", lista);
            Assert.Contains(Ruiz.Cuil, lista);
            Assert.Contains($"ROJAS PABLO · CUIL {Rojas.Cuil}", lista[lista.IndexOf("Encontrados por el nombre")..]);
            Assert.Contains("WhatsApp Image 3.jpeg", lista);

            // Con todo guardado, una revisión nueva no propone nada más que lo que sigue faltando: ni un archivo repetido.
            var despues = Clientes.Planear(nueva, new HashSet<string> { Lopez.Cuil, Ruiz.Cuil });
            Assert.Empty(despues);
        }
        finally
        {
            Directory.Delete(raiz, true);
        }
    }

    [Fact]
    public async Task Sin_nada_legible_usa_el_nombre_del_archivo()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: true);
            var firmados = Path.Combine(cliente, "4. SUELDOS Y CARGAS SOCIALES", "1  LIQUIDACIONES DE SUELDOS 2026", "PEREZ JUAN SUELDOS OCTUBRE 2026", "RECIBOS FIRMADOS OCTUBRE");
            File.WriteAllBytes(Path.Combine(firmados, "RUIZ LUIS RECIBO OCT 2026.jpeg"), [0xFF, 0xD8]);
            File.WriteAllBytes(Path.Combine(firmados, "BAJA LOPEZ ANA.jpeg"), [0xFF, 0xD8]);
            var r = await Clientes.Revisar(cliente, 10, 2026, null, Leer, new Memoria(Path.Combine(raiz, "m.json")), _ => { }, CancellationToken.None);
            Assert.Equal(Firma.PorNombre, r.Renglones.Single(x => x.Empleado == Ruiz).Firma);
            Assert.Equal(Firma.Falta, r.Renglones.Single(x => x.Empleado == Lopez).Firma);
            // La constancia de una baja se reconoce como tal: no es el recibo de nadie, ni queda «sin identificar».
            Assert.DoesNotContain(r.Ilegibles, h => Path.GetFileName(h.Ruta) == "BAJA LOPEZ ANA.jpeg");
            Assert.Contains(r.Ilegibles, h => Path.GetFileName(h.Ruta) == "WhatsApp Image 3.jpeg");
        }
        finally
        {
            Directory.Delete(raiz, true);
        }
    }

    // La lectura rápida no encuentra a nadie en la tercera foto; la lectura a fondo sí. Después no se vuelve a intentar.
    [Fact]
    public async Task Las_dificiles_se_leen_a_fondo_una_sola_vez()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        var memoria = new Memoria(Path.Combine(raiz, "memoria.json"));
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: true);
            var r = await Clientes.Revisar(cliente, 10, 2026, null, Leer, memoria, _ => { }, CancellationToken.None);
            var dificiles = Clientes.Dificiles(r);
            // La tercera foto (sin nadie) y la segunda (solo por el nombre).
            Assert.Equal(["WhatsApp Image 2.jpeg", "WhatsApp Image 3.jpeg"], dificiles.Select(h => Path.GetFileName(h.Ruta)).Order());

            var leidas = new List<string>();
            LeerImagen aFondo = (ruta, hoja, buscado) =>
            {
                lock (leidas) leidas.Add(Path.GetFileName(ruta));
                var texto = Path.GetFileName(ruta) == "WhatsApp Image 3.jpeg" ? $"CUIL {Ruiz.Cuil}" : $"CUIL {Rojas.Cuil}";
                Assert.True(buscado(texto)); // el lector a fondo sabe cuándo parar
                return Task.FromResult(new Lectura(texto, true, 90, 0));
            };
            Assert.Equal(2, await Clientes.Profundizar(r, aFondo, memoria, _ => { }, CancellationToken.None));
            var nueva = await Clientes.Revisar(cliente, 10, 2026, null, Leer, memoria, _ => { }, CancellationToken.None);
            Assert.Equal([Firma.Firmado, Firma.Firmado, Firma.Falta, Firma.Firmado], nueva.Renglones.Select(x => x.Firma));
            Assert.Empty(nueva.Ilegibles);
            Assert.Empty(Clientes.Dificiles(nueva));
            Assert.Equal(90, nueva.Renglones[3].Firmado.Single().Lectura.Giro); // el giro con que se leyó, para enderezarla

            // Una segunda vuelta no lee nada: ya están leídas a fondo.
            Assert.Equal(0, await Clientes.Profundizar(nueva, (_, _, _) => throw new InvalidOperationException("no debería leer"), memoria, _ => { }, CancellationToken.None));
        }
        finally
        {
            Directory.Delete(raiz, true);
        }
    }

    // La versión 1.1.0 guardaba todo en una sola memoria. La de un mes arranca con lo que esa tenía leído con OCR de ese
    // mes: las fotos no se leen de nuevo. Lo demás se relee.
    [Fact]
    public void La_memoria_de_un_mes_hereda_las_lecturas_con_ocr_de_la_anterior()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string octubre = Directory.CreateDirectory(Path.Combine(raiz, "PEREZ SUELDOS OCTUBRE 2026")).FullName,
                noviembre = Directory.CreateDirectory(Path.Combine(raiz, "PEREZ SUELDOS NOVIEMBRE 2026")).FullName;
            FileInfo Archivo(string carpeta, string nombre)
            {
                File.WriteAllText(Path.Combine(carpeta, nombre), "x");
                return new FileInfo(Path.Combine(carpeta, nombre));
            }
            FileInfo foto = Archivo(octubre, "foto.jpeg"), recibos = Archivo(octubre, "RECIBOS.pdf"), otra = Archivo(noviembre, "foto.jpeg");
            var anterior = new Memoria(Path.Combine(raiz, "lecturas-3.json"));
            anterior.Anotar(foto, "", [new Lectura("CUIL 20-12345678-6", Ocr: true, Giro: 90)]);
            anterior.Anotar(recibos, "", [new Lectura("FIRMA DEL EMPLEADO", Nombre: "PEREZ JUAN")]);
            anterior.Anotar(otra, "", [new Lectura("CUIL 20-45678901-4", Ocr: true)]);
            anterior.Guardar();

            var delMes = new Memoria(Path.Combine(raiz, "lecturas-4-2026-10.json"), Path.Combine(raiz, "lecturas-3.json"),
                ruta => Path.GetDirectoryName(ruta)!.Split('\\', '/').Any(c => Clientes.EsDelMes(c, 10, 2026)));
            // La foto de octubre viene con su giro; el PDF con texto se relee (así trae el empleador), y noviembre no es de acá.
            Assert.Equal(90, delMes.Buscar(foto)!.Hojas[0].Giro);
            Assert.Null(delMes.Buscar(recibos));
            Assert.Null(delMes.Buscar(otra));

            // Una vez guardada la del mes, manda ella: lo que se anote después en la anterior ya no entra.
            delMes.Guardar();
            anterior.Anotar(recibos, "", [new Lectura("otra cosa", Ocr: true)]);
            anterior.Guardar();
            Assert.Null(new Memoria(Path.Combine(raiz, "lecturas-4-2026-10.json"), Path.Combine(raiz, "lecturas-3.json"), _ => true).Buscar(recibos));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task Separa_tambien_las_hojas_escaneadas_que_traen_texto_propio()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            var mes = Path.Combine(cliente, "4. SUELDOS Y CARGAS SOCIALES", "1  LIQUIDACIONES DE SUELDOS 2026", "PEREZ JUAN SUELDOS OCTUBRE 2026");
            var firmados = Directory.CreateDirectory(Path.Combine(mes, "RECIBOS FIRMADOS OCTUBRE")).FullName;
            // Dos recibos por hoja.
            Escaneo(Path.Combine(firmados, "CLIENTE RECIBOS 10 2026.pdf"), $"FIRMA DEL EMPLEADO {Gomez.Cuil} {Rojas.Cuil}");
            // Y uno hecho en la computadora: ese ya está bien como está.
            Pdf(Path.Combine(firmados, "LOPEZ DIGITAL.pdf"), Recibo(Lopez));

            var r = await Clientes.Revisar(cliente, 10, 2026, null, null, new Memoria(Path.Combine(raiz, "memoria.json")), _ => { }, CancellationToken.None);
            Assert.Equal([Firma.Firmado, Firma.Firmado, Firma.Firmado], r.Renglones.Where(x => x.Empleado != Ruiz).Select(x => x.Firma));
            var corregidos = Clientes.Planear(r, new HashSet<string>()).Where(e => e.Accion == Accion.Corregido).Select(e => e.Empleado).ToList();
            Assert.Equal([Gomez, Rojas], corregidos);
        }
        finally { Directory.Delete(raiz, true); }
    }

    // Como Adobe Scan: en cada hoja, la foto de la hoja entera con el texto que leyó por encima.
    static void Escaneo(string ruta, params string[] hojas)
    {
        var b = new PdfDocumentBuilder();
        var fuente = b.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var texto in hojas)
        {
            var p = b.AddPage(PageSize.A4);
            p.AddJpeg(Convert.FromBase64String(Jpeg), new PdfRectangle(0, 0, p.PageSize.Width, p.PageSize.Height));
            p.AddText(texto, 8, new PdfPoint(40, 400), fuente);
        }
        File.WriteAllBytes(ruta, b.Build());
    }

    [Fact]
    public async Task El_consolidado_se_completa_sin_tocar_lo_que_tenia()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            var mes = Path.Combine(cliente, "4. SUELDOS Y CARGAS SOCIALES", "1  LIQUIDACIONES DE SUELDOS 2026", "PEREZ JUAN SUELDOS OCTUBRE 2026");
            var firmados = Directory.CreateDirectory(Path.Combine(mes, "RECIBOS FIRMADOS OCTUBRE")).FullName;
            // El consolidado que armó el estudio, con el nombre de siempre, trae a dos. López llega después en un PDF hecho
            // en la computadora, y Ruiz en una foto donde se lo encuentra solo por el nombre.
            var consolidado = Path.Combine(firmados, "PEREZ JUAN RECIBOS FIRMADOS 10 2026.pdf");
            Escaneo(consolidado, $"FIRMA DEL EMPLEADO {Gomez.Cuil} {Rojas.Cuil}");
            Pdf(Path.Combine(firmados, "LOPEZ DIGITAL.pdf"), Recibo(Lopez));
            File.WriteAllBytes(Path.Combine(firmados, "foto.jpeg"), [0xFF, 0xD8]);
            LeerImagen foto = (ruta, _, _) => Path.GetFileName(ruta) == "foto.jpeg"
                ? Task.FromResult(new Lectura("APELLIDO Y NOMBRE RUIZ, LUIS", Ocr: true))
                : throw new InvalidOperationException($"no debería leer {Path.GetFileName(ruta)} con OCR");
            var memoria = new Memoria(Path.Combine(raiz, "memoria.json"));
            var r = await Clientes.Revisar(cliente, 10, 2026, null, foto, memoria, _ => { }, CancellationToken.None);
            Assert.Equal([Firma.Firmado, Firma.Firmado, Firma.Firmado, Firma.PorNombre], r.Renglones.Select(x => x.Firma));

            // Se completa con los dos que le faltan, en el orden de los recibos sin firmar.
            var e = Clientes.Planear(r, new HashSet<string>()).Single(e => e.Accion == Accion.Consolidado);
            Assert.Equal(consolidado, e.Ruta);
            Assert.Equal(["LOPEZ DIGITAL.pdf", "foto.jpeg"], e.Hojas.Select(h => Path.GetFileName(h.Ruta)));
            // Un intento anterior se cortó a mitad de escribir y dejó su temporal: no frena a este.
            File.WriteAllText(consolidado + ".nuevo", "cortado");
            await Clientes.Escribir(e, r, _ => Task.FromResult((Convert.FromBase64String(Jpeg), 2, 2)));
            Assert.False(File.Exists(consolidado + ".nuevo"));
            using (var d = PdfDocument.Open(consolidado))
            {
                Assert.Equal(3, d.NumberOfPages);
                // La hoja que tenía sigue con su imagen y su texto; la de López, tal cual; la foto, derecha y con quién es.
                Assert.Single(d.GetPage(1).GetImages());
                Assert.Contains("FIRMA DEL EMPLEADO", Palabras(d.GetPage(1)));
                Assert.Contains("SUELDO NETO", Palabras(d.GetPage(2)));
                Assert.Contains($"POR NOMBRE {Ruiz.Cuil} RUIZ LUIS", Palabras(d.GetPage(3)));
            }

            // La revisión siguiente lo lee sin OCR, Ruiz sigue para revisar y ya no hay nada que sumarle.
            var despues = await Clientes.Revisar(cliente, 10, 2026, null, foto, memoria, _ => { }, CancellationToken.None);
            Assert.Empty(despues.Avisos);
            Assert.Equal(r.Renglones.Select(x => x.Firma), despues.Renglones.Select(x => x.Firma));
            Assert.All(despues.Renglones.Where(x => x.Firma != Firma.Falta), x => Assert.Contains(x.Firmado, h => h.Ruta == consolidado));
            Assert.DoesNotContain(Clientes.Planear(despues, new HashSet<string>()), e => e.Accion == Accion.Consolidado);
        }
        finally { Directory.Delete(raiz, true); }
    }

    static string Palabras(Page p) => string.Join(" ", p.GetWords().Select(w => w.Text));

    // Un JPEG blanco de 2 por 2: alcanza para que el PDF tenga una imagen.
    const string Jpeg = "/9j/4AAQSkZJRgABAQAASABIAAD/4QBMRXhpZgAATU0AKgAAAAgAAYdpAAQAAAABAAAAGgAAAAAAA6ABAAMAAAABAAEAAKACAAQAAAABAAAAAqADAAQAAAABAAAAAgAAAAD/7QA4UGhvdG9zaG9wIDMuMAA4QklNBAQAAAAAAAA4QklNBCUAAAAAABDUHYzZjwCyBOmACZjs+EJ+/8AAEQgAAgACAwEiAAIRAQMRAf/EAB8AAAEFAQEBAQEBAAAAAAAAAAABAgMEBQYHCAkKC//EALUQAAIBAwMCBAMFBQQEAAABfQECAwAEEQUSITFBBhNRYQcicRQygZGhCCNCscEVUtHwJDNicoIJChYXGBkaJSYnKCkqNDU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6g4SFhoeIiYqSk5SVlpeYmZqio6Slpqeoqaqys7S1tre4ubrCw8TFxsfIycrS09TV1tfY2drh4uPk5ebn6Onq8fLz9PX29/j5+v/EAB8BAAMBAQEBAQEBAQEAAAAAAAABAgMEBQYHCAkKC//EALURAAIBAgQEAwQHBQQEAAECdwABAgMRBAUhMQYSQVEHYXETIjKBCBRCkaGxwQkjM1LwFWJy0QoWJDThJfEXGBkaJicoKSo1Njc4OTpDREVGR0hJSlNUVVZXWFlaY2RlZmdoaWpzdHV2d3h5eoKDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uLj5OXm5+jp6vLz9PX29/j5+v/bAEMAAgICAgICAwICAwUDAwMFBgUFBQUGCAYGBgYGCAoICAgICAgKCgoKCgoKCgwMDAwMDA4ODg4ODw8PDw8PDw8PD//bAEMBAgICBAQEBwQEBxALCQsQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEP/dAAQAAf/aAAwDAQACEQMRAD8A/fyiiigD/9k=";

    [Fact]
    public async Task Crea_la_carpeta_de_firmados_solo_si_hay_que_guardar_algo()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        var memoria = new Memoria(Path.Combine(raiz, "memoria.json"));
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            var r = await Clientes.Revisar(cliente, 10, 2026, null, Leer, memoria, _ => { }, CancellationToken.None);
            Assert.Null(r.Firmados);
            Assert.All(r.Renglones, x => Assert.Equal(Firma.Falta, x.Firma));

            // Sin iniciales elegidas no hay nada para la carpeta de firmados: no se crea.
            Assert.DoesNotContain(Clientes.Planear(r, new HashSet<string>()), e => e.Accion is Accion.Carpeta or Accion.Lista);

            var plan = Clientes.Planear(r, new HashSet<string> { Gomez.Cuil });
            Assert.Equal(Accion.Carpeta, plan[0].Accion);
            Assert.Equal("RECIBOS FIRMADOS OCTUBRE", Path.GetFileName(plan[0].Ruta));
            Assert.Equal(plan[0].Ruta, Path.GetDirectoryName(plan.Single(e => e.Accion == Accion.Iniciales).Ruta));
            Assert.Equal(Accion.Lista, plan[^1].Accion);
            foreach (var e in plan.Where(e => e.Accion != Accion.Lista)) await Clientes.Escribir(e, r, _ => throw new InvalidOperationException());
            var nueva = await Clientes.Revisar(cliente, 10, 2026, null, Leer, memoria, _ => { }, CancellationToken.None);
            Assert.Equal(plan[0].Ruta, nueva.Firmados);
            Assert.Equal(Firma.ConIniciales, nueva.Renglones[0].Firma);

            // Si después llega una foto donde se la encuentra solo por el nombre, queda para revisar: las iniciales del
            // estudio no la vuelven firmada.
            File.WriteAllBytes(Path.Combine(nueva.Firmados!, "foto.jpeg"), [0xFF, 0xD8]);
            LeerImagen sinCuil = (_, _, _) => Task.FromResult(new Lectura("APELLIDO Y NOMBRE GOMEZ, LUCIA", Ocr: true));
            var conFoto = await Clientes.Revisar(cliente, 10, 2026, null, sinCuil, memoria, _ => { }, CancellationToken.None);
            Assert.Equal(Firma.PorNombre, conFoto.Renglones[0].Firma);
            // Su nombre de archivo ya lo tiene la copia con iniciales, y eso no se pisa.
            Assert.DoesNotContain(Clientes.Planear(conFoto, new HashSet<string>()), e => e.Accion == Accion.Corregido);
        }
        finally
        {
            Directory.Delete(raiz, true);
        }
    }

    // Los PDF sin firmar copiados tal cual a los firmados no son el firmado de nadie: así estaba un cliente el 17/12/2026, y
    // la app daba a todos por firmados.
    [Fact]
    public async Task Una_copia_del_sin_firmar_entre_los_firmados_no_cuenta()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            File.Copy(Path.Combine(Mes(cliente), "PEREZ JUAN RECIBOS 10 2026.PDF"), Path.Combine(Firmados(cliente), "PEREZ JUAN RECIBOS 10 2026.PDF"));
            var r = await Clientes.Revisar(cliente, 10, 2026, null, Leer, new Memoria(Path.Combine(raiz, "memoria.json")), _ => { }, CancellationToken.None);
            Assert.All(r.Renglones, x => Assert.Equal(Firma.Falta, x.Firma));
            Assert.Contains("PEREZ JUAN RECIBOS 10 2026.PDF: es una copia del recibo sin firmar, no cuenta como firmado", r.Avisos);
            // Y sin firmados, se puede usar el último recurso.
            Assert.True(Clientes.NoMandoNada(r));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task El_apellido_del_empleador_y_el_nombre_de_un_companero_no_son_otro_empleado()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            // En la nómina hay además un Pérez Luis: el apellido del empleador (Pérez Juan) y el nombre de Ruiz.
            var perez = new Empleado("20-12345678-6", "PEREZ LUIS");
            Pdf(Path.Combine(Mes(cliente), "SUSS Y SIND", "PEREZ JUAN SUSS NOMINA 10 2026.pdf"), Nomina(Gomez, Rojas, Ruiz, perez));
            File.WriteAllBytes(Path.Combine(Firmados(cliente), "RUIZ.jpeg"), [0xFF, 0xD8]);
            // El recibo firmado de Ruiz, con el empleador en el encabezado, como todos.
            LeerImagen foto = (_, _, _) => Task.FromResult(new Lectura($"PEREZ JUAN CUIT {Empleador} APELLIDO Y NOMBRE RUIZ, LUIS CUIL {Ruiz.Cuil}", Ocr: true));
            var r = await Clientes.Revisar(cliente, 10, 2026, null, foto, new Memoria(Path.Combine(raiz, "memoria.json")), _ => { }, CancellationToken.None);
            Assert.Equal(Firma.Firmado, r.Renglones.Single(x => x.Empleado == Ruiz).Firma);
            // A Pérez Luis le falta su recibo: en el de Ruiz, «PEREZ» es del empleador y «LUIS» es de Ruiz.
            Assert.Equal(Firma.Falta, r.Renglones.Single(x => x.Empleado == perez).Firma);
        }
        finally { Directory.Delete(raiz, true); }
    }

    // ---- Separar ----

    [Fact]
    public async Task Separar_no_junta_a_dos_que_se_llaman_igual()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            // Dos Gómez Lucía con distinto CUIL, y López, que no tiene tocayo.
            var otra = Rojas with { Nombre = Gomez.Nombre };
            var pdf = Path.Combine(raiz, "RECIBOS 10 2026.pdf");
            Pdf(pdf, Recibo(Gomez), Recibo(otra), Recibo(Lopez));
            var r = await Recibos.Procesar([pdf], null, _ => { }, iniciales: false);
            // Cada una en su archivo, con el CUIL en el nombre para distinguirlas; López, como siempre.
            Assert.Equal(new[] { $"GOMEZ LUCIA {Gomez.Cuil} 10 2026.pdf", $"GOMEZ LUCIA {otra.Cuil} 10 2026.pdf", "LOPEZ ANA 10 2026.pdf" }.Order(),
                r.Creados.Select(Path.GetFileName).Order());
            foreach (var creado in r.Creados)
            {
                using var d = PdfDocument.Open(creado);
                Assert.Equal(1, d.NumberOfPages);
            }
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task Separar_pregunta_antes_de_escribir_y_no_pisa_lo_que_ya_estaba()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var pdf = Path.Combine(raiz, "RECIBOS 10 2026.pdf");
            Pdf(pdf, Recibo(Gomez), Recibo(Lopez));
            var carpeta = Path.Combine(raiz, "PEREZ JUAN");
            IReadOnlyList<string> pedidos = [], combinados = [];
            Func<IReadOnlyList<string>, IReadOnlyList<string>, Task<bool>> Responde(bool si) => (rutas, juntos) =>
            {
                pedidos = rutas;
                combinados = juntos;
                return Task.FromResult(si);
            };

            // Si dicen que no, no se escribe nada: ni la carpeta del empleador. El combinado se pregunta aparte.
            var nada = await Recibos.Procesar([pdf], null, _ => { }, iniciales: false, permiso: Responde(false));
            Assert.Equal(["GOMEZ LUCIA 10 2026.pdf", "LOPEZ ANA 10 2026.pdf"], pedidos.Select(Path.GetFileName));
            Assert.Equal(["PEREZ JUAN RECIBOS 10 2026.pdf"], combinados.Select(Path.GetFileName));
            Assert.Empty(nada.Creados);
            Assert.Empty(nada.Combinados);
            Assert.False(Directory.Exists(carpeta));

            // El de Gómez ya estaba, puesto por otro: queda como está, y el permiso se pide solo por el de López.
            Directory.CreateDirectory(carpeta);
            var deOtro = Path.Combine(carpeta, "GOMEZ LUCIA 10 2026.pdf");
            File.WriteAllText(deOtro, "de otro");
            var r = await Recibos.Procesar([pdf], null, _ => { }, iniciales: false, permiso: Responde(true));
            Assert.Equal(["LOPEZ ANA 10 2026.pdf"], pedidos.Select(Path.GetFileName));
            Assert.Equal([deOtro], r.YaEstaban);
            Assert.Equal("de otro", File.ReadAllText(deOtro));
            var deLopez = Assert.Single(r.Creados);
            Assert.Equal(Path.Combine(carpeta, "LOPEZ ANA 10 2026.pdf"), deLopez);

            // El combinado lleva a los dos, también a la de Gómez que ya estaba.
            using (var d = PdfDocument.Open(Assert.Single(r.Combinados))) Assert.Equal(2, d.NumberOfPages);

            // Otra vez: los dos recibos y el combinado ya están, así que no hay nada que escribir ni que preguntar.
            var antes = File.ReadAllBytes(deLopez);
            var otra = await Recibos.Procesar([pdf], null, _ => { }, iniciales: false,
                permiso: (_, _) => throw new InvalidOperationException("no hay nada que preguntar"));
            Assert.Empty(otra.Creados);
            Assert.Empty(otra.Combinados);
            Assert.Equal(2, otra.YaEstaban.Count);
            Assert.Equal(antes, File.ReadAllBytes(deLopez));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task Separar_arma_el_combinado_y_lo_completa_sin_tocar_lo_que_tenia()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var pdf = Path.Combine(raiz, "RECIBOS 10 2026.pdf");
            Pdf(pdf, Recibo(Gomez), Recibo(Lopez));
            var r = await Recibos.Procesar([pdf], null, _ => { });
            var combinado = Path.Combine(raiz, "PEREZ JUAN", "PEREZ JUAN RECIBOS FIRMADOS 10 2026.pdf");
            Assert.Equal([combinado], r.Combinados);
            Assert.Equal(2, r.Creados.Count); // el combinado no cuenta como recibo
            string antes;
            using (var d = PdfDocument.Open(combinado))
            {
                Assert.Equal(2, d.NumberOfPages);
                // Las iniciales se ven, y quién está en la hoja también va escrito, sin verse.
                var letras = d.GetPage(1).Letters;
                Assert.Contains("G.L.", string.Concat(letras.Where(l => l.RenderingMode == TextRenderingMode.Fill).Select(l => l.Value)));
                Assert.Contains($"CUIL{Gomez.Cuil}", string.Concat(letras.Where(l => l.RenderingMode == TextRenderingMode.Neither).Select(l => l.Value)).Replace(" ", ""));
                antes = Palabras(d.GetPage(1)) + Palabras(d.GetPage(2));
            }

            // Con todos adentro, otra vez no se toca.
            var bytes = File.ReadAllBytes(combinado);
            Assert.Empty((await Recibos.Procesar([pdf], null, _ => { })).Combinados);
            Assert.Equal(bytes, File.ReadAllBytes(combinado));

            // Llega el recibo de Ruiz en otro PDF: se le suma al final, y lo que tenía queda igual.
            var otro = Path.Combine(raiz, "RECIBO RUIZ 10 2026.pdf");
            Pdf(otro, Recibo(Ruiz));
            Assert.Equal([combinado], (await Recibos.Procesar([otro], null, _ => { })).Combinados);
            Assert.False(File.Exists(combinado + ".nuevo"));
            using (var d = PdfDocument.Open(combinado))
            {
                Assert.Equal(3, d.NumberOfPages);
                Assert.Equal(antes, Palabras(d.GetPage(1)) + Palabras(d.GetPage(2)));
                Assert.Contains(Ruiz.Cuil, Palabras(d.GetPage(3)));
            }
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task Separar_busca_la_nomina_en_la_carpeta_del_mes_como_Clientes()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            // Los recibos en la carpeta del mes y la nómina adentro, en «SUSS Y SIND», como los deja el estudio.
            var mes = Mes(Cliente(raiz, "PEREZ JUAN", conFirmados: false));
            var recibos = Path.Combine(mes, "PEREZ JUAN RECIBOS 10 2026.PDF");
            var n = Assert.Single((await Recibos.Procesar([recibos], null, _ => { }, iniciales: false)).Nominas);
            Assert.EndsWith("PEREZ JUAN SUSS NOMINA 10 2026.pdf", n.Ruta);
            Assert.Equal([Gomez, Rojas, Lopez, Ruiz], n.Empleados);
            var revision = Recibos.Revisar(n, [Path.Combine(mes, "PEREZ JUAN")]);
            Assert.Equal([Ruiz], revision.Where(x => x.Recibo is null).Select(x => x.Empleado));
            Assert.DoesNotContain(revision, x => x.PorNombre);

            // Con esa misma ya cargada, no se vuelve a leer. La de otro cliente del mismo mes no la reemplaza: no trae a nadie
            // de estos recibos.
            Assert.Empty((await Recibos.Procesar([recibos], null, _ => { }, iniciales: false, conocida: n)).Nominas);
            var ajena = new Nomina("ajena.pdf", 10, "2026", [new("20-22333444-0", "QUIROGA ZOE")]);
            Assert.Single((await Recibos.Procesar([recibos], null, _ => { }, iniciales: false, conocida: ajena)).Nominas);

            // Una foto sin rótulo, sin período y sin CUIL, entre los firmados que nombran el mes («RECIBOS FIRMADOS 10 2026», como
            // los de un cliente real): el mes y la nómina salen de la carpeta del mes, y el empleador, de los recibos sin firmar.
            var firmados = Directory.CreateDirectory(Path.Combine(mes, "RECIBOS FIRMADOS 10 2026")).FullName;
            var foto = Path.Combine(firmados, "FOTO.pdf");
            Pdf(foto, [("RUIZ LUIS", 40, 760), ("FIRMA DEL EMPLEADO", 350, 200)]);
            Assert.Equal(Path.Combine(firmados, "PEREZ JUAN", "RUIZ LUIS 10 2026.pdf"),
                Assert.Single((await Recibos.Procesar([foto], null, _ => { }, iniciales: false)).Creados));

            // Fuera de una carpeta del mes no se busca, como en Clientes: Descargas puede tener las de otros clientes.
            var descargas = Directory.CreateDirectory(Path.Combine(raiz, "Descargas")).FullName;
            File.Copy(recibos, Path.Combine(descargas, "RECIBOS.pdf"));
            Pdf(Path.Combine(descargas, "NOMINA 10 2026.pdf"), Nomina(Gomez, Rojas, Lopez, Ruiz));
            Assert.Empty((await Recibos.Procesar([Path.Combine(descargas, "RECIBOS.pdf")], null, _ => { }, iniciales: false)).Nominas);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task Separar_guarda_lo_que_encuentra_por_el_nombre()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var mes = Mes(Cliente(raiz, "PEREZ JUAN", conFirmados: false));
            // La nómina pone a López con el nombre primero; su recibo sin firmar, como siempre.
            Pdf(Path.Combine(mes, "SUSS Y SIND", "PEREZ JUAN SUSS NOMINA 10 2026.pdf"), Nomina(Gomez, Rojas, Lopez with { Nombre = "ANA LOPEZ" }, Ruiz));
            // Un escaneo con lo que dejó el OCR: Gómez se lee entera; de Rojas, el recibo pero no el CUIL; la tercera hoja trae
            // dos recibos sin el rótulo del nombre, el de Ruiz con su CUIL y el de López solo con su nombre (que va primero en
            // la carpeta: así, si la revisión mirara el texto de la hoja, le daría a Ruiz el archivo de López); la cuarta no se
            // lee.
            var escaneo = Path.Combine(mes, "ESCANEO 10 2026.pdf");
            Pdf(escaneo, Recibo(Gomez),
                Recibo(Rojas).Select(t => t.Item1 == Rojas.Cuil ? ("2?-4??78901-4", t.Item2, t.Item3) : t).ToArray(),
                [("CUIL 20-11222333-9 RUIZ LUIS", 40, 760), ("LOPEZ ANA", 300, 760), ("FIRMA DEL EMPLEADO", 350, 200)],
                [("a o 1 / . ;", 40, 400)]);
            var avisos = new List<string>();
            var r = await Recibos.Procesar([escaneo], null, avisos.Add, iniciales: false);

            // López, encontrado con la nómina, se llama como en su recibo sin firmar; Ruiz no tiene, y queda como en la nómina.
            var carpeta = Path.Combine(mes, "PEREZ JUAN");
            Assert.Equal(new[] { "GOMEZ LUCIA", "ROJAS PABLO", "LOPEZ ANA", "RUIZ LUIS" }.Select(x => $"{x} 10 2026.pdf").Order(),
                r.Creados.Select(Path.GetFileName).Order());
            // Los encontrados por el nombre llevan la marca, como los que guarda Clientes; Ruiz, por su CUIL, no.
            foreach (var (archivo, marca) in new[] { ("GOMEZ LUCIA", false), ("ROJAS PABLO", true), ("LOPEZ ANA", true), ("RUIZ LUIS", false) })
            {
                using var d = PdfDocument.Open(Path.Combine(carpeta, $"{archivo} 10 2026.pdf"));
                Assert.Equal(marca, d.Information.Keywords!.Contains("por nombre"));
            }
            // Cada uno con su archivo, aunque la hoja de López traiga el CUIL de Ruiz.
            var revision = Recibos.Revisar(Assert.Single(r.Nominas), [carpeta]);
            Assert.All(revision, x => Assert.StartsWith(Path.Combine(carpeta, x.Empleado.Cuil == Lopez.Cuil ? "LOPEZ ANA" : x.Empleado.Nombre), x.Recibo));
            Assert.Equal([Rojas.Cuil, Lopez.Cuil], revision.Where(x => x.PorNombre).Select(x => x.Empleado.Cuil));

            // En el combinado, la hoja de los dos recibos va una sola vez, con los dos; López, «POR NOMBRE».
            using (var d = PdfDocument.Open(Assert.Single(r.Combinados)))
            {
                Assert.Equal(3, d.NumberOfPages);
                var quienes = string.Concat(d.GetPage(3).Letters.Where(l => l.RenderingMode == TextRenderingMode.Neither).Select(l => l.Value)).Replace(" ", "");
                Assert.Contains($"CUIL{Ruiz.Cuil}", quienes);
                Assert.Contains($"PORNOMBRE{Lopez.Cuil}", quienes);
            }
            // La que no tiene a nadie sigue avisando, como antes.
            Assert.Contains("hoja 4", Assert.Single(avisos, a => a.StartsWith('⚠')));
        }
        finally { Directory.Delete(raiz, true); }
    }

    // ---- La misma imagen una sola vez, la pasada sin OCR y los recibos de otro mes ----

    static (string, double, double)[][] HojasSinTexto(int cuantas) => Enumerable.Range(0, cuantas).Select(_ => Array.Empty<(string, double, double)>()).ToArray();

    [Fact]
    public async Task La_misma_imagen_repetida_se_lee_una_sola_vez()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            var firmados = Firmados(cliente);
            // La foto de Gómez bajada dos veces, y un PDF escaneado que la trae dos veces más, con la de Rojas al final.
            foreach (var foto in new[] { "gomez.jpeg", "gomez (1).jpeg" }) File.WriteAllBytes(Path.Combine(firmados, foto), [0xFF, 0xD8]);
            Pdf(Path.Combine(firmados, "TODOS.pdf"), HojasSinTexto(3));
            static bool DeRojas(string ruta, int hoja) => Path.GetFileName(ruta) == "TODOS.pdf" && hoja == 3;
            // La huella de la prueba: la de cada imagen, esté en el archivo que esté.
            SacarHuella huella = (ruta, hoja) => Task.FromResult<string?>(DeRojas(ruta, hoja) ? "rojas" : "gomez");
            var lecturas = 0;
            LeerImagen leer = (ruta, hoja, _) =>
            {
                Interlocked.Increment(ref lecturas);
                return Task.FromResult(new Lectura($"CUIL {(DeRojas(ruta, hoja) ? Rojas : Gomez).Cuil} PERIODO DE PAGO 10/2026", Ocr: true));
            };
            var memoria = new Memoria(Path.Combine(raiz, "memoria.json"));
            var r = await Clientes.Revisar(cliente, 10, 2026, null, leer, memoria, _ => { }, CancellationToken.None, huella);
            // Cinco hojas y dos imágenes distintas: dos lecturas. Las cinco cuentan igual.
            Assert.Equal(2, lecturas);
            Assert.Equal([4, 1, 0, 0], r.Renglones.Select(x => x.Firmado.Count));
            // Otra copia que llega después se reconoce por la huella, sin leerla.
            File.WriteAllBytes(Path.Combine(firmados, "gomez (2).jpeg"), [0xFF, 0xD8]);
            r = await Clientes.Revisar(cliente, 10, 2026, null, leer, memoria, _ => { }, CancellationToken.None, huella);
            Assert.Equal(2, lecturas);
            Assert.Equal(5, r.Renglones[0].Firmado.Count);
            // Y en el PDF que se guarda de Gómez, la hoja va una sola vez.
            Assert.Single(Assert.Single(Clientes.Planear(r, new HashSet<string>()), e => e.Accion == Accion.Corregido && e.Empleado == Gomez).Hojas);
            // Sin la huella (un OCR que no la da) se lee todo, como antes.
            lecturas = 0;
            await Clientes.Revisar(cliente, 10, 2026, null, leer, new Memoria(Path.Combine(raiz, "otra.json")), _ => { }, CancellationToken.None);
            Assert.Equal(6, lecturas);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task Lo_leido_antes_de_la_huella_la_recibe_y_sus_copias_se_reconocen()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            var firmados = Firmados(cliente);
            foreach (var foto in new[] { "gomez.jpeg", "gomez (1).jpeg" }) File.WriteAllBytes(Path.Combine(firmados, foto), [0xFF, 0xD8]);
            // Las dos leídas con una versión de antes, sin la huella.
            var memoria = new Memoria(Path.Combine(raiz, "memoria.json"));
            foreach (var foto in Directory.GetFiles(firmados)) memoria.Anotar(new FileInfo(foto), "", [new Lectura($"CUIL {Gomez.Cuil}", Ocr: true)]);
            SacarHuella huella = (_, _) => Task.FromResult<string?>("la misma");
            LeerImagen nadie = (_, _, _) => throw new InvalidOperationException("ya está leída");
            // Sin la huella, la misma foto va dos veces en su PDF; con ella, una, y queda guardada en la memoria.
            var r = await Clientes.Revisar(cliente, 10, 2026, null, null, memoria, _ => { }, CancellationToken.None);
            Assert.Equal(2, Clientes.Planear(r, new HashSet<string>()).Single(e => e.Accion == Accion.Corregido).Hojas.Count);
            r = await Clientes.Revisar(cliente, 10, 2026, null, null, memoria, _ => { }, CancellationToken.None, huella);
            Assert.Single(Clientes.Planear(r, new HashSet<string>()).Single(e => e.Accion == Accion.Corregido).Hojas);
            Assert.All(Directory.GetFiles(firmados), foto => Assert.Equal("la misma", memoria.Buscar(new FileInfo(foto))!.Hojas[0].Huella));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task La_lectura_a_fondo_lee_una_vez_cada_imagen()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            // La misma foto ilegible, tres veces.
            foreach (var foto in new[] { "a.jpeg", "b.jpeg", "c.jpeg" }) File.WriteAllBytes(Path.Combine(Firmados(cliente), foto), [0xFF, 0xD8]);
            SacarHuella huella = (_, _) => Task.FromResult<string?>("la misma");
            LeerImagen rapida = (_, _, _) => Task.FromResult(new Lectura("x 1 / ;", Ocr: true));
            var aFondo = 0;
            LeerImagen fondo = (_, _, _) =>
            {
                Interlocked.Increment(ref aFondo);
                return Task.FromResult(new Lectura($"CUIL {Gomez.Cuil}", Ocr: true, Giro: 90));
            };
            var memoria = new Memoria(Path.Combine(raiz, "memoria.json"));
            var r = await Clientes.Revisar(cliente, 10, 2026, null, rapida, memoria, _ => { }, CancellationToken.None, huella);
            Assert.Equal(3, r.Ilegibles.Count);
            Assert.Equal(3, await Clientes.Profundizar(r, fondo, memoria, _ => { }, CancellationToken.None));
            Assert.Equal(1, aFondo);
            // Las tres copias quedan con lo que se leyó de una.
            r = await Clientes.Revisar(cliente, 10, 2026, null, rapida, memoria, _ => { }, CancellationToken.None, huella);
            Assert.Empty(r.Ilegibles);
            Assert.Equal(3, r.Renglones[0].Firmado.Count);
            Assert.All(r.Renglones[0].Firmado, h => Assert.Equal(90, h.Lectura.Giro));
            Assert.Empty(Clientes.Dificiles(r));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task La_copia_de_un_PDF_ya_leido_a_fondo_no_se_lee_de_nuevo()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            // Un escaneo con el texto del escáner, que no deja ver a nadie: va a la lectura a fondo, y ahí tampoco aparece.
            Escaneo(Path.Combine(Firmados(cliente), "ESCANEO.pdf"), "FIRMA DEL EMPLEADO x 1 / ;");
            SacarHuella huella = (_, _) => Task.FromResult<string?>("la del escaneo");
            LeerImagen nadie = (_, _, _) => throw new InvalidOperationException("tiene texto: la lectura rápida no la toca");
            var aFondo = 0;
            LeerImagen fondo = (_, _, _) =>
            {
                Interlocked.Increment(ref aFondo);
                return Task.FromResult(new Lectura("y 2 / ;", Ocr: true));
            };
            var memoria = new Memoria(Path.Combine(raiz, "memoria.json"));
            var r = await Clientes.Revisar(cliente, 10, 2026, null, nadie, memoria, _ => { }, CancellationToken.None, huella);
            Assert.Equal(1, await Clientes.Profundizar(r, fondo, memoria, _ => { }, CancellationToken.None, huella));
            Assert.Equal(1, aFondo);
            // Lo bajan otra vez, con otro nombre: es la misma imagen, y lo que se sacó de ella es lo mejor que se pudo.
            File.Copy(Path.Combine(Firmados(cliente), "ESCANEO.pdf"), Path.Combine(Firmados(cliente), "ESCANEO (1).pdf"));
            r = await Clientes.Revisar(cliente, 10, 2026, null, nadie, memoria, _ => { }, CancellationToken.None, huella);
            Assert.Single(Clientes.Dificiles(r));
            await Clientes.Profundizar(r, fondo, memoria, _ => { }, CancellationToken.None, huella);
            Assert.Equal(1, aFondo);
            r = await Clientes.Revisar(cliente, 10, 2026, null, nadie, memoria, _ => { }, CancellationToken.None, huella);
            Assert.Empty(Clientes.Dificiles(r));
            Assert.Equal(2, r.Ilegibles.Count);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task Sin_OCR_dice_cuantas_hojas_quedan_por_leer()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            // Tres fotos y un escaneo de dos hojas entre los firmados.
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: true);
            Pdf(Path.Combine(Firmados(cliente), "ESCANEO.pdf"), HojasSinTexto(2));
            var memoria = new Memoria(Path.Combine(raiz, "memoria.json"));
            // La pasada rápida no lee ninguna: dice cuántas esperan, y no las da por leídas.
            var r = await Clientes.Revisar(cliente, 10, 2026, null, null, memoria, _ => { }, CancellationToken.None);
            Assert.Equal(5, r.PorLeer);
            LeerImagen leer = (ruta, _, _) => Task.FromResult(new Lectura(Fotos.GetValueOrDefault(Path.GetFileName(ruta), "x 1 / ;"), Ocr: true));
            r = await Clientes.Revisar(cliente, 10, 2026, null, leer, memoria, _ => { }, CancellationToken.None);
            Assert.Equal(0, r.PorLeer);
            // Ya leídas, la pasada rápida siguiente tiene todo: no queda nada esperando.
            r = await Clientes.Revisar(cliente, 10, 2026, null, null, memoria, _ => { }, CancellationToken.None);
            Assert.Equal(0, r.PorLeer);
            Assert.Equal(Firma.Firmado, r.Renglones[0].Firma);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Theory]
    [InlineData("PERIODO DE PAGO 09/2026", 9)]
    [InlineData("PERIODO DE PAGO | SUELDO BRUTO | 09/2026 | 721.677,15", 9)] // el OCR no siempre lo deja al lado del rótulo
    [InlineData("PERIODO DE PAGO 9 / 2026", 9)]
    [InlineData("PERIODO DE PAGO 10/2026", null)]
    [InlineData("PERIODO 10/2020", null)] // el año mal leído en una foto borrosa: el mes es el que se revisa
    [InlineData("FECHA INGRESO 01/09/2026", null)] // una fecha entera no es un período
    [InlineData("recibo de 09/2026 y recibo de 10/2026 en la misma hoja", null)]
    [InlineData("sin ningún período", null)]
    public void Reconoce_el_recibo_de_otro_mes(string texto, int? mes) => Assert.Equal(mes, Clientes.OtroMes(texto, 10));

    [Fact]
    public async Task Un_recibo_de_otro_mes_no_cuenta_y_se_avisa()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            var textos = new Dictionary<string, string>
            {
                // El de Gómez es el de septiembre; el de Rojas, de octubre con el año mal leído; el de López no deja ver el período.
                ["gomez.jpeg"] = $"CUIL {Gomez.Cuil} FECHA INGRESO 01/09/2024 PERIODO DE PAGO 09/2026",
                ["rojas.jpeg"] = $"CUIL {Rojas.Cuil} PERIODO DE PAGO 10/2020",
                ["lopez.jpeg"] = $"CUIL {Lopez.Cuil} FECHA INGRESO 01/09/2024",
                // De alguien que no está en la nómina, también de septiembre.
                ["otro.jpeg"] = "CUIL 20-12345678-6 PERIODO DE PAGO 09/2026",
                // Y el de septiembre de Ruiz, donde el CUIL no se lee: se sabe que es suyo por el nombre.
                ["foto.jpeg"] = "APELLIDO Y NOMBRE RUIZ, LUIS CUIL 2?-1??22333-9 PERIODO DE PAGO 09/2026",
            };
            foreach (var foto in textos.Keys) File.WriteAllBytes(Path.Combine(Firmados(cliente), foto), [0xFF, 0xD8]);
            LeerImagen leer = (ruta, _, _) => Task.FromResult(new Lectura(textos[Path.GetFileName(ruta)], Ocr: true));
            var r = await Clientes.Revisar(cliente, 10, 2026, null, leer, new Memoria(Path.Combine(raiz, "memoria.json")), _ => { }, CancellationToken.None);
            // A Gómez le sigue faltando el de octubre: el de septiembre no es su firmado.
            Assert.Equal([Firma.Falta, Firma.Firmado, Firma.Firmado, Firma.Falta], r.Renglones.Select(x => x.Firma));
            Assert.Equal(["foto.jpeg", "gomez.jpeg", "otro.jpeg"], r.OtrosMeses.Select(o => Path.GetFileName(o.Hoja.Ruta)).Order());
            Assert.All(r.OtrosMeses, o => Assert.Equal(9, o.Mes));
            // De quién es cada uno: por el CUIL, por el nombre, o de nadie de la nómina.
            Assert.Equal([Gomez.Cuil], r.OtrosMeses.Single(o => o.Hoja.Ruta.EndsWith("gomez.jpeg")).Cuils);
            Assert.Equal([Ruiz.Cuil], r.OtrosMeses.Single(o => o.Hoja.Ruta.EndsWith("foto.jpeg")).Cuils);
            Assert.Empty(r.OtrosMeses.Single(o => o.Hoja.Ruta.EndsWith("otro.jpeg")).Cuils);
            // El de alguien que no está en la nómina no es una hoja «sin identificar»: se sabe qué es.
            Assert.Empty(r.Ilegibles);
            Assert.Empty(Clientes.Dificiles(r));
            // No se guarda como el firmado de Gómez, y la lista que queda en la carpeta lo dice.
            var plan = Clientes.Planear(r, new HashSet<string>());
            Assert.DoesNotContain(plan, e => e.Accion == Accion.Corregido && e.Empleado == Gomez);
            Assert.Contains(plan, e => e.Accion == Accion.Lista);
            Assert.Contains("gomez.jpeg · de septiembre", Clientes.Lista(r));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Theory]
    [InlineData(9, 10, 2026, 2026)]
    [InlineData(12, 1, 2027, 2026)] // diciembre, revisando enero: el del año anterior
    [InlineData(8, 7, 2026, 2026)] // el mes siguiente
    [InlineData(1, 12, 2026, 2027)]
    [InlineData(4, 10, 2026, 2026)] // a seis meses de los dos lados: el pasado
    public void El_recibo_de_otro_mes_es_del_anio_mas_cercano(int suMes, int mes, int anio, int esperado) =>
        Assert.Equal(esperado, Clientes.AnioDe(suMes, mes, anio));

    // Todos los archivos de los firmados con recibos de otro mes, como si el usuario los marcara a todos en el recuadro.
    static HashSet<string> MalUbicados(Revision r) => r.OtrosMeses.Select(o => o.Hoja.Ruta).ToHashSet(StringComparer.OrdinalIgnoreCase);

    // Como Nomina y Recibo, pero de otro período.
    static (string, double, double)[] DelPeriodo(string periodo, (string, double, double)[] hoja) =>
        hoja.Select(t => t.Item1 == "10/2026" ? (periodo, t.Item2, t.Item3) : t).ToArray();

    [Fact]
    public async Task Lleva_los_recibos_de_otro_mes_a_su_carpeta_sin_pisar_nada()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            // Septiembre, con su nómina y sus recibos sin firmar: Vega se fue en septiembre, y no está en la de octubre.
            var vega = new Empleado("20-12345678-6", "VEGA IRENE");
            var septiembre = Path.Combine(Path.GetDirectoryName(Mes(cliente))!, "PEREZ JUAN SUELDOS SEPTIEMBRE 2026");
            Directory.CreateDirectory(Path.Combine(septiembre, "SUSS Y SIND"));
            Pdf(Path.Combine(septiembre, "SUSS Y SIND", "PEREZ JUAN SUSS NOMINA 09 2026.pdf"), DelPeriodo("09/2026", Nomina(Gomez, Rojas, vega)));
            Pdf(Path.Combine(septiembre, "PEREZ JUAN RECIBOS 09 2026.PDF"), DelPeriodo("09/2026", Recibo(Gomez)), DelPeriodo("09/2026", Recibo(vega)));
            // Con los firmados de octubre llegaron tres de septiembre: el de Gómez, el de Vega (se lee su nombre, no su CUIL) y
            // uno de nadie que se pueda reconocer.
            var textos = new Dictionary<string, string>
            {
                ["gomez sept.jpeg"] = $"CUIL {Gomez.Cuil} PERIODO DE PAGO 09/2026",
                ["vega.jpeg"] = "APELLIDO Y NOMBRE VEGA, IRENE CUIL 2?-1??45678-6 PERIODO DE PAGO 09/2026",
                ["borrosa.jpeg"] = "x / ; PERIODO DE PAGO 09/2026",
            };
            var firmados = Firmados(cliente);
            foreach (var foto in textos.Keys) File.WriteAllBytes(Path.Combine(firmados, foto), [0xFF, 0xD8]);
            LeerImagen leer = (ruta, _, _) => Task.FromResult(new Lectura(textos[Path.GetFileName(ruta)], Ocr: true));
            var memoria = new Memoria(Path.Combine(raiz, "memoria.json"));
            var r = await Clientes.Revisar(cliente, 10, 2026, null, leer, memoria, _ => { }, CancellationToken.None);

            // De quién es cada uno sale de la nómina de septiembre, y el nombre, de sus recibos sin firmar.
            Assert.Equal([vega.Cuil], r.OtrosMeses.Single(o => o.Hoja.Ruta.EndsWith("vega.jpeg")).Cuils);
            Assert.Empty(r.OtrosMeses.Single(o => o.Hoja.Ruta.EndsWith("borrosa.jpeg")).Cuils);
            var adonde = Path.Combine(septiembre, "RECIBOS FIRMADOS SEPTIEMBRE");
            Assert.Equal([Path.Combine(adonde, "GOMEZ LUCIA 09 2026.pdf"), Path.Combine(adonde, "VEGA IRENE 09 2026.pdf")], r.ALlevar.Select(l => l.Ruta));
            Assert.Equal([false, true], r.ALlevar.Select(l => l.PorNombre));
            Assert.Equal(3, r.DeOtroMesPendientes.Count());

            // Sin pedirlo no se lleva nada. Pidiéndolo: la carpeta de los firmados de septiembre, que no estaba, y después
            // los dos. El que no se sabe de quién es queda donde está.
            Assert.DoesNotContain(Clientes.Planear(r, new HashSet<string>()), e => e.Accion == Accion.ASuMes || e.Ruta.StartsWith(septiembre));
            var plan = Clientes.Planear(r, new HashSet<string>(), MalUbicados(r)).Where(e => e.Ruta.StartsWith(septiembre)).ToList();
            Assert.Equal([Accion.Carpeta, Accion.ASuMes, Accion.ASuMes], plan.Select(e => e.Accion));
            Corregir corregir = _ => Task.FromResult((Convert.FromBase64String(Jpeg), 2, 2));
            foreach (var e in plan) await Clientes.Escribir(e, r, corregir);

            // Llegaron con el período y el CUIL en las palabras clave: la revisión de septiembre los cuenta sin OCR, y el de
            // Vega sigue para revisar, porque se la encontró por el nombre.
            using (var doc = PdfDocument.Open(Path.Combine(adonde, "GOMEZ LUCIA 09 2026.pdf"))) Assert.Equal($"{Gomez.Cuil} 09/2026", doc.Information.Keywords);
            LeerImagen nadie = (_, _, _) => throw new InvalidOperationException("no debería leer nada");
            var deSeptiembre = await Clientes.Revisar(cliente, 9, 2026, null, nadie, new Memoria(Path.Combine(raiz, "septiembre.json")), _ => { }, CancellationToken.None);
            Assert.Equal([Firma.Firmado, Firma.Falta, Firma.PorNombre], deSeptiembre.Renglones.Select(x => x.Firma));

            // En octubre ya no hay nada para llevar: solo queda el que no se sabe de quién es. Los originales siguen ahí.
            r = await Clientes.Revisar(cliente, 10, 2026, null, leer, memoria, _ => { }, CancellationToken.None);
            Assert.Equal(["borrosa.jpeg"], r.DeOtroMesPendientes.Select(o => Path.GetFileName(o.Hoja.Ruta)));
            Assert.DoesNotContain(Clientes.Planear(r, new HashSet<string>(), MalUbicados(r)), e => e.Accion == Accion.ASuMes);
            Assert.All(textos.Keys, foto => Assert.True(File.Exists(Path.Combine(firmados, foto))));
            Assert.DoesNotContain("gomez sept.jpeg", Clientes.Lista(r));
            Assert.Contains("borrosa.jpeg · de septiembre", Clientes.Lista(r));
            // Y lo que ya está no se pisa: escribirlo otra vez falla, y el archivo queda como estaba.
            var antes = File.ReadAllBytes(plan[1].Ruta);
            await Assert.ThrowsAsync<IOException>(() => Clientes.Escribir(plan[1], r, corregir));
            Assert.Equal(antes, File.ReadAllBytes(plan[1].Ruta));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task Aparta_los_de_otro_mes_que_su_mes_ya_tiene_sin_borrar_nada()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            // Septiembre ya tiene guardado el de Gómez. Con los de octubre llegaron otra vez el suyo, el de Rojas, que
            // septiembre no tiene, y un PDF con el de López de octubre y otra copia del de Gómez de septiembre. El
            // 17/12/2026 un cliente mandó los seis de octubre como los de noviembre, y la app no decía nada.
            var septiembre = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(Mes(cliente))!, "PEREZ JUAN SUELDOS SEPTIEMBRE 2026", "RECIBOS FIRMADOS SEPTIEMBRE")).FullName;
            File.WriteAllBytes(Path.Combine(septiembre, "GOMEZ LUCIA 09 2026.pdf"), [1, 2, 3]);
            var firmados = Firmados(cliente);
            // El de Rojas llegó dos veces, la misma foto en dos archivos: lo que se lleva lo trae una sola vez.
            var textos = new Dictionary<string, string>
            {
                ["gomez sept.jpeg"] = $"CUIL {Gomez.Cuil} PERIODO DE PAGO 09/2026",
                ["rojas sept.jpeg"] = $"CUIL {Rojas.Cuil} PERIODO DE PAGO 09/2026",
                ["rojas copia.jpeg"] = $"CUIL {Rojas.Cuil} PERIODO DE PAGO 09/2026",
            };
            SacarHuella huella = (ruta, hoja) => Task.FromResult<string?>(Path.GetFileName(ruta).StartsWith("rojas") ? "rojas" : $"{ruta}|{hoja}");
            foreach (var foto in textos.Keys) File.WriteAllBytes(Path.Combine(firmados, foto), [0xFF, 0xD8]);
            var mezclado = Path.Combine(firmados, "escaneo.pdf");
            Pdf(mezclado, Recibo(Lopez), DelPeriodo("09/2026", Recibo(Gomez)));
            // Lo que ya había apartado con el mismo nombre no se pisa.
            var aparte = Directory.CreateDirectory(Path.Combine(Mes(cliente), Clientes.MalUbicados)).FullName;
            File.WriteAllBytes(Path.Combine(aparte, "gomez sept.jpeg"), [9]);
            LeerImagen leer = (ruta, _, _) => Task.FromResult(new Lectura(textos[Path.GetFileName(ruta)], Ocr: true));
            var memoria = new Memoria(Path.Combine(raiz, "memoria.json"));
            var r = await Clientes.Revisar(cliente, 10, 2026, null, leer, memoria, _ => { }, CancellationToken.None, huella);

            // Se ven todos, también el que su mes ya tiene. Quitar el que ya está, llevar el que no (también desde la copia),
            // y el mezclado no se mueve: trae una hoja de octubre.
            var gomez = Path.Combine(firmados, "gomez sept.jpeg");
            var rojas = Path.Combine(firmados, "rojas sept.jpeg");
            var copia = Path.Combine(firmados, "rojas copia.jpeg");
            Assert.Equal(4, r.OtrosMeses.Count);
            Assert.Equal([ConMalUbicado.Quitar, ConMalUbicado.Llevar, ConMalUbicado.Llevar, ConMalUbicado.Nada],
                new[] { gomez, rojas, copia, mezclado }.Select(x => Clientes.QueHacer(r, x)));

            // Sin elegirlos, nada se mueve. Elegidos todos: Rojas a septiembre, y después los originales aparte.
            Assert.DoesNotContain(Clientes.Planear(r, new HashSet<string>()), e => e.Accion is Accion.Acomodar or Accion.ASuMes);
            Assert.Contains(Clientes.Planear(r, new HashSet<string>(), new HashSet<string> { copia }), e => e.Accion == Accion.ASuMes);
            var plan = Clientes.Planear(r, new HashSet<string>(), MalUbicados(r));
            Assert.Equal([Accion.ASuMes, Accion.Acomodar, Accion.Acomodar, Accion.Acomodar], plan.Where(e => e.Accion is Accion.ASuMes or Accion.Acomodar).Select(e => e.Accion));
            Assert.Equal([gomez, copia, rojas], plan.Where(e => e.Accion == Accion.Acomodar).Select(e => e.Ruta).Order());
            Assert.DoesNotContain(plan, e => e.Accion == Accion.Carpeta && e.Ruta == aparte); // ya estaba

            // Si lo suyo no llegó a su mes, el original queda donde está.
            Corregir corregir = _ => Task.FromResult((Convert.FromBase64String(Jpeg), 2, 2));
            await Assert.ThrowsAsync<IOException>(() => Clientes.Escribir(plan.Single(e => e.Ruta == rojas), r, corregir));
            Assert.True(File.Exists(rojas));

            foreach (var e in plan.Where(e => e.Accion is Accion.ASuMes or Accion.Acomodar)) await Clientes.Escribir(e, r, corregir);
            using (var doc = PdfDocument.Open(Path.Combine(septiembre, "ROJAS PABLO 09 2026.pdf"))) Assert.Equal(1, doc.NumberOfPages);
            Assert.False(File.Exists(gomez) || File.Exists(rojas) || File.Exists(copia));
            Assert.Equal(new byte[] { 0xFF, 0xD8 }, File.ReadAllBytes(Path.Combine(aparte, "gomez sept (2).jpeg")));
            Assert.Equal(new byte[] { 9 }, File.ReadAllBytes(Path.Combine(aparte, "gomez sept.jpeg")));
            Assert.Equal(new byte[] { 0xFF, 0xD8 }, File.ReadAllBytes(Path.Combine(aparte, "rojas sept.jpeg")));
            Assert.True(File.Exists(Path.Combine(aparte, "rojas copia.jpeg")));
            Assert.True(File.Exists(mezclado));

            // Lo apartado ya no se revisa: queda solo el mezclado.
            r = await Clientes.Revisar(cliente, 10, 2026, null, leer, memoria, _ => { }, CancellationToken.None, huella);
            Assert.Equal([mezclado], r.OtrosMeses.Select(o => o.Hoja.Ruta));
            Assert.Empty(r.Ilegibles);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task Sin_la_carpeta_de_su_mes_no_se_lleva()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            File.WriteAllBytes(Path.Combine(Firmados(cliente), "gomez.jpeg"), [0xFF, 0xD8]);
            LeerImagen leer = (_, _, _) => Task.FromResult(new Lectura($"CUIL {Gomez.Cuil} PERIODO DE PAGO 09/2026", Ocr: true));
            var r = await Clientes.Revisar(cliente, 10, 2026, null, leer, new Memoria(Path.Combine(raiz, "memoria.json")), _ => { }, CancellationToken.None);
            // Se sabe de quién es (por la nómina de octubre) y cómo se llamaría, pero no hay adónde llevarlo.
            var l = Assert.Single(r.ALlevar);
            Assert.Equal(("GOMEZ LUCIA 09 2026.pdf", (string?)null), (l.Archivo, l.Ruta));
            Assert.DoesNotContain(Clientes.Planear(r, new HashSet<string>(), MalUbicados(r)), e => e.Accion is Accion.ASuMes or Accion.Carpeta);
            Assert.Single(r.DeOtroMesPendientes);
        }
        finally { Directory.Delete(raiz, true); }
    }

    // ---- La carpeta de descargas ----

    // Otro cliente, con su carpeta de octubre, su nómina y sus recibos sin firmar.
    static string OtroCliente(string raiz, string nombre, params Empleado[] empleados)
    {
        var mes = Path.Combine(raiz, nombre, "4. SUELDOS Y CARGAS SOCIALES", "1  LIQUIDACIONES DE SUELDOS 2026", $"{nombre} SUELDOS OCTUBRE 2026");
        Directory.CreateDirectory(Path.Combine(mes, "SUSS Y SIND"));
        Pdf(Path.Combine(mes, "SUSS Y SIND", $"{nombre} SUSS NOMINA 10 2026.pdf"), Nomina(empleados));
        Pdf(Path.Combine(mes, $"{nombre} RECIBOS 10 2026.PDF"), empleados.Select(Recibo).ToArray());
        return Path.Combine(raiz, nombre);
    }

    [Theory]
    [InlineData(10, 2026)]
    [InlineData(11, 2026)] // el del mes que corre
    [InlineData(12, 2025)] // diciembre, bajado en noviembre: el del año pasado
    public void El_recibo_bajado_es_del_ultimo_mes_que_paso(int mes, int anio) => Assert.Equal(anio, Descargas.AnioDe(mes, new DateTime(2026, 11, 15)));

    [Fact]
    public async Task Un_recibo_viejo_cuenta_su_anio_desde_la_fecha_de_su_archivo()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            // Hay carpetas de octubre de 2026, y dos recibos de octubre de Rojas: uno bajado ahora y otro del año pasado,
            // con el archivo de noviembre de 2025. El viejo no va a octubre de 2026 aunque Rojas esté todavía en la nómina.
            var clientes = Directory.CreateDirectory(Path.Combine(raiz, "CLIENTES 2026")).FullName;
            Cliente(clientes, "PEREZ JUAN", conFirmados: false);
            var descargas = Directory.CreateDirectory(Path.Combine(raiz, "Descargas")).FullName;
            var (nuevo, viejo) = (Path.Combine(descargas, "nuevo.pdf"), Path.Combine(descargas, "viejo.pdf"));
            Pdf(nuevo, HojasSinTexto(1));
            Pdf(viejo, HojasSinTexto(1));
            File.SetLastWriteTime(viejo, new DateTime(2025, 11, 3));
            LeerImagen leer = (ruta, _, _) => Task.FromResult(new Lectura($"CUIL {Rojas.Cuil} PERIODO DE PAGO 10/{(ruta == viejo ? 2025 : 2026)}", Ocr: true));
            var b = await Descargas.Revisar(descargas, anio => anio == 2026 ? clientes : null, new DateTime(2026, 11, 15), null, leer,
                new Memoria(Path.Combine(raiz, "m.json")), _ => { }, CancellationToken.None);
            var a = Assert.Single(b.Acomodos);
            Assert.Equal(("ROJAS PABLO 10 2026.pdf", nuevo), (a.Recibo.Archivo, Assert.Single(a.Recibo.Hojas).Ruta));
            var u = Assert.Single(b.SinUbicar);
            Assert.Equal((viejo, "no encontré las carpetas de octubre 2025 de los clientes"), (u.Hoja.Ruta, u.PorQue));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task La_nomina_leida_queda_guardada_y_se_lee_de_nuevo_solo_si_cambia()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var mes = Mes(Cliente(raiz, "PEREZ JUAN", conFirmados: false));
            Clientes.ArchivoNominas = Path.Combine(raiz, "nominas.json");
            Assert.Equal([Gomez, Rojas, Lopez, Ruiz], (await Clientes.NominaDelMes(mes, 10, 2026, null, _ => { }, CancellationToken.None)).Nomina!.Empleados);
            Clientes.GuardarNominas();

            // Como si se abriera la app de nuevo, con el PDF ilegible pero del mismo tamaño y la misma fecha: sale lo guardado.
            var pdf = Path.Combine(mes, "SUSS Y SIND", "PEREZ JUAN SUSS NOMINA 10 2026.pdf");
            var fecha = File.GetLastWriteTimeUtc(pdf);
            File.WriteAllBytes(pdf, new byte[new FileInfo(pdf).Length]);
            File.SetLastWriteTimeUtc(pdf, fecha);
            Clientes.CargarNominas();
            Assert.Equal([Gomez, Rojas, Lopez, Ruiz], (await Clientes.NominaDelMes(mes, 10, 2026, null, _ => { }, CancellationToken.None)).Nomina!.Empleados);

            // Con otra fecha (el estudio la reemplazó), se lee de nuevo: ya no es una nómina.
            File.SetLastWriteTimeUtc(pdf, fecha.AddMinutes(1));
            Assert.Null((await Clientes.NominaDelMes(mes, 10, 2026, null, _ => { }, CancellationToken.None)).Nomina);
        }
        finally
        {
            Clientes.ArchivoNominas = null;
            Directory.Delete(raiz, true);
        }
    }

    [Fact]
    public async Task Lo_que_claramente_no_es_un_recibo_no_se_lee_a_fondo()
    {
        // Una carta escaneada que se leyó bien y no trae ninguna palabra de recibo; una foto que casi no se leyó, que sí puede serlo.
        var carta = string.Join(" ", Enumerable.Repeat("Estimados vecinos les informamos que la administracion realizara trabajos de mantenimiento en los ascensores", 6));
        var ilegible = "RCB HBRS 3l2 xx";
        Assert.True(Descargas.NoEsRecibo(carta));
        Assert.False(Descargas.NoEsRecibo(carta + " EMPLEADO OBRA SOCIAL"));
        Assert.False(Descargas.NoEsRecibo(ilegible));

        var leidas = new List<string>();
        LeerImagen aFondo = (ruta, _, _) => { lock (leidas) leidas.Add(ruta); return Task.FromResult(new Lectura("", Ocr: true)); };
        static SinUbicar Sin(string ruta, string texto) => new(new Hallazgo(ruta, 0, new Lectura(texto, Ocr: true)), "no dice de qué mes es");
        var b = new Bandeja("descargas", [], [Sin("carta.jpg", carta), Sin("ilegible.jpg", ilegible)], new(), 0, []);
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.Equal(1, await Descargas.Profundizar(b, _ => null, new DateTime(2026, 11, 15), null, aFondo, new Memoria(Path.Combine(raiz, "m.json")), _ => { }, CancellationToken.None));
            Assert.Equal(["ilegible.jpg"], leidas);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public void Lo_que_no_se_ubico_de_un_archivo_se_dice_en_pocas_palabras()
    {
        static SinUbicar Sin(string archivo, int hoja, string porQue) => new(new Hallazgo(archivo, hoja, new Lectura("texto")), porQue);
        var extracto = Enumerable.Range(1, 170).Select(i => Sin("extracto.pdf", i, "no dice de qué mes es")).ToList();
        var recibos = new[] { 3, 5, 6, 7, 9 }.Select(i => Sin("recibos.pdf", i, "no encontré su CUIL en las nóminas de octubre")).ToList();
        var dos = Sin("dos.pdf", 2, "no dice de qué mes es");
        var foto = Sin("foto.jpg", 0, "no se pudo leer");
        // La primera hoja de «recibos.pdf» y la de «dos.pdf» sí se ubicaron.
        var ubicadas = new ASuMes(Gomez, 10, 2026, "GOMEZ.pdf", "firmados", [new("recibos.pdf", 1, new Lectura("texto")), new("dos.pdf", 1, new Lectura("texto"))], false, false);
        var b = new Bandeja("descargas", [new("PEREZ JUAN", ubicadas)], [.. extracto, .. recibos, dos, foto], new(), 0, []);
        Assert.Equal("ningún recibo identificado en 170 hojas", Descargas.PorQueNo(b, extracto));
        Assert.Equal("hojas 3, 5 a 7 y 9 · no encontré su CUIL en las nóminas de octubre", Descargas.PorQueNo(b, recibos));
        Assert.Equal("hoja 2 · no dice de qué mes es", Descargas.PorQueNo(b, [dos]));
        Assert.Equal("no se pudo leer", Descargas.PorQueNo(b, [foto]));
    }

    [Fact]
    public async Task Acomoda_las_descargas_en_su_cliente_y_su_mes_sin_pisar_ni_borrar_nada()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var clientes = Directory.CreateDirectory(Path.Combine(raiz, "CLIENTES 2026")).FullName;
            var perez = Cliente(clientes, "PEREZ JUAN", conFirmados: false);
            var vega = new Empleado("20-12345678-6", "VEGA IRENE");
            var sosa = OtroCliente(clientes, "SOSA ELENA", vega);
            // La carpeta de descargas, con lo que se bajó como vino: la foto de Gómez dos veces, la de Vega (de otro cliente),
            // una que no es de nadie, una sin el mes a la vista y una constancia.
            var descargas = Directory.CreateDirectory(Path.Combine(raiz, "Descargas")).FullName;
            var textos = new Dictionary<string, string>
            {
                ["foto gomez.jpeg"] = $"CUIL {Gomez.Cuil} PERIODO DE PAGO 10/2026",
                ["foto gomez (1).jpeg"] = $"CUIL {Gomez.Cuil} PERIODO DE PAGO 10/2026",
                ["vega.jpeg"] = $"CUIL {vega.Cuil} PERIODO DE PAGO 10/2026",
                ["nadie.jpeg"] = "x / ; PERIODO DE PAGO 10/2026",
                ["sin mes.jpeg"] = $"CUIL {Rojas.Cuil}",
                ["constancia.jpeg"] = $"CONSTANCIA DEL TRABAJADOR Alta CUIL: {Lopez.Cuil}",
            };
            foreach (var foto in textos.Keys) File.WriteAllBytes(Path.Combine(descargas, foto), [0xFF, 0xD8]);
            File.WriteAllText(Path.Combine(descargas, "notas.txt"), "no es un recibo");
            var lecturas = 0;
            LeerImagen leer = (ruta, _, _) =>
            {
                Interlocked.Increment(ref lecturas);
                return Task.FromResult(new Lectura(textos[Path.GetFileName(ruta)], Ocr: true));
            };
            // La foto bajada dos veces es la misma imagen.
            SacarHuella huella = (ruta, _) => Task.FromResult<string?>(Path.GetFileName(ruta).StartsWith("foto gomez") ? "gomez" : Path.GetFileName(ruta));
            var hoy = new DateTime(2026, 11, 15);
            string? RaizDelAnio(int anio) => anio == 2026 ? clientes : null;
            var memoria = new Memoria(Path.Combine(raiz, "memoria.json"));
            var b = await Descargas.Revisar(descargas, RaizDelAnio, hoy, null, leer, memoria, _ => { }, CancellationToken.None, huella);

            // Seis fotos y cinco imágenes distintas: cinco lecturas. Cada recibo, a su cliente; lo demás, sin ubicar y por qué.
            Assert.Equal(5, lecturas);
            Assert.Equal([("PEREZ JUAN", "GOMEZ LUCIA 10 2026.pdf"), ("SOSA ELENA", "VEGA IRENE 10 2026.pdf")],
                b.Acomodos.Select(a => (Path.GetFileName(a.Cliente), a.Recibo.Archivo)));
            Assert.Single(b.Acomodos[0].Recibo.Hojas); // la foto repetida, una vez
            Assert.Equal(["constancia.jpeg: es un alta firmada, y no se lee su fecha", "nadie.jpeg: no encontré su CUIL en las nóminas de octubre",
                "sin mes.jpeg: no dice de qué mes es"], b.SinUbicar.Select(u => $"{Path.GetFileName(u.Hoja.Ruta)}: {u.PorQue}"));

            // Lo de un solo cliente: su carpeta de firmados, su recibo y sus dos originales.
            var dePerez = Descargas.Planear(b, perez);
            Assert.Equal([Accion.Carpeta, Accion.ASuMes, Accion.Acomodar, Accion.Acomodar], dePerez.Select(e => e.Accion));
            // Todo: los dos clientes, y los tres originales que ya tienen adónde ir. Los que no, quedan en la carpeta.
            var plan = Descargas.Planear(b);
            Assert.Equal(["foto gomez (1).jpeg", "foto gomez.jpeg", "vega.jpeg"], plan.Where(e => e.Accion == Accion.Acomodar).Select(e => Path.GetFileName(e.Ruta)));
            Corregir corregir = _ => Task.FromResult((Convert.FromBase64String(Jpeg), 2, 2));
            foreach (var e in plan) await Descargas.Escribir(e, b, corregir);

            // Cada recibo quedó en los firmados de su cliente y su mes, con el CUIL y el período para la revisión de Clientes.
            var gomezEnZ = Path.Combine(Mes(perez), "RECIBOS FIRMADOS OCTUBRE", "GOMEZ LUCIA 10 2026.pdf");
            // Y la marca de la hoja que trae, sin números: no se confunde con un CUIL.
            using (var doc = PdfDocument.Open(gomezEnZ)) Assert.Matches($"^{Gomez.Cuil} 10/2026 [g-v]{{16}}$", doc.Information.Keywords);
            Assert.True(File.Exists(Path.Combine(Mes(sosa), "RECIBOS FIRMADOS OCTUBRE", "VEGA IRENE 10 2026.pdf")));
            LeerImagen nadieLee = (_, _, _) => throw new InvalidOperationException("no debería leer nada");
            var octubre = await Clientes.Revisar(perez, 10, 2026, null, nadieLee, new Memoria(Path.Combine(raiz, "octubre.json")), _ => { }, CancellationToken.None);
            Assert.Equal(Firma.Firmado, octubre.Renglones[0].Firma);
            // Los originales están en «Acomodados»; lo que no se pudo ubicar sigue en la carpeta, como estaba.
            var acomodados = Path.Combine(descargas, Descargas.Acomodados);
            Assert.Equal(["foto gomez (1).jpeg", "foto gomez.jpeg", "vega.jpeg"], Directory.GetFiles(acomodados).Select(Path.GetFileName).Order());
            Assert.Equal(["constancia.jpeg", "nadie.jpeg", "notas.txt", "sin mes.jpeg"], Directory.GetFiles(descargas).Select(Path.GetFileName).Order());

            // Revisada de nuevo, ya no queda nada para guardar, y lo leído sale de la memoria.
            b = await Descargas.Revisar(descargas, RaizDelAnio, hoy, null, leer, memoria, _ => { }, CancellationToken.None, huella);
            Assert.Empty(b.Acomodos);
            Assert.Equal(3, b.SinUbicar.Count);
            Assert.Empty(Descargas.Planear(b));
            Assert.Equal(5, lecturas);

            // La misma foto, bajada otra vez con el mismo nombre: su recibo ya está en Z, así que no se escribe nada, y el
            // original va a «Acomodados» con otro nombre, sin pisar el que ya estaba.
            File.WriteAllBytes(Path.Combine(descargas, "foto gomez.jpeg"), [0xFF, 0xD8]);
            b = await Descargas.Revisar(descargas, RaizDelAnio, hoy, null, leer, memoria, _ => { }, CancellationToken.None, huella);
            Assert.True(Assert.Single(b.Acomodos).Recibo.EnSuCarpeta);
            plan = Descargas.Planear(b);
            Assert.Equal([Accion.Acomodar], plan.Select(e => e.Accion));
            var antes = File.ReadAllBytes(gomezEnZ);
            foreach (var e in plan) await Descargas.Escribir(e, b, corregir);
            Assert.Equal(antes, File.ReadAllBytes(gomezEnZ));
            Assert.Contains("foto gomez (2).jpeg", Directory.GetFiles(acomodados).Select(Path.GetFileName));
            Assert.Equal(5, lecturas);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task Lleva_las_altas_y_bajas_firmadas_bajadas_a_la_carpeta_de_su_mes()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var clientes = Directory.CreateDirectory(Path.Combine(raiz, "CLIENTES 2026")).FullName;
            var perez = Cliente(clientes, "PEREZ JUAN", conFirmados: false);
            // La foto de la baja firmada de López, el recibo de Gómez y la constancia de ARCA sin firmar, con su texto.
            var descargas = Directory.CreateDirectory(Path.Combine(raiz, "Descargas")).FullName;
            var textos = new Dictionary<string, string>
            {
                ["baja.jpeg"] = $"CONSTANCIA DEL TRABAJADOR Baja CUIL: {Lopez.Cuil} Fecha Cese: 15/10/2026",
                ["gomez.jpeg"] = $"CUIL {Gomez.Cuil} PERIODO DE PAGO 10/2026",
            };
            foreach (var foto in textos.Keys) File.WriteAllBytes(Path.Combine(descargas, foto), [0xFF, 0xD8]);
            Pdf(Path.Combine(descargas, "constancia.pdf"),
                [("CONSTANCIA DEL TRABAJADOR", 40, 800), ("Baja", 40, 785), ("CUIL:", 40, 700), (Lopez.Cuil, 80, 700), ("Fecha Cese: 15/10/2026", 250, 680)]);
            LeerImagen leer = (ruta, _, _) => Task.FromResult(new Lectura(textos[Path.GetFileName(ruta)], Ocr: true));
            string? RaizDelAnio(int anio) => anio == 2026 ? clientes : null;
            var b = await Descargas.Revisar(descargas, RaizDelAnio, new DateTime(2026, 11, 15), null, leer, new Memoria(Path.Combine(raiz, "memoria.json")),
                _ => { }, CancellationToken.None);

            // La baja va aparte, con su nombre, a la carpeta de las altas y bajas de octubre; el recibo, a los firmados.
            var altas = Path.Combine(Mes(perez), "ALTAS Y BAJAS FIRMADAS");
            Assert.Equal([Path.Combine(altas, "BAJA LOPEZ ANA 15 10 2026.pdf"), Path.Combine(Mes(perez), "RECIBOS FIRMADOS OCTUBRE", "GOMEZ LUCIA 10 2026.pdf")],
                b.Acomodos.Select(a => a.Recibo.Ruta));
            Assert.Equal(["constancia.pdf: es una baja de ARCA sin firmar"], b.SinUbicar.Select(u => $"{Path.GetFileName(u.Hoja.Ruta)}: {u.PorQue}"));
            var plan = Descargas.Planear(b);
            Assert.Single(plan, e => e.Accion == Accion.AltaOBaja);
            Corregir corregir = _ => Task.FromResult((Convert.FromBase64String(Jpeg), 2, 2));
            foreach (var e in plan) await Descargas.Escribir(e, b, corregir);

            // Sin el CUIL en las palabras clave y con la marca de su hoja. Los dos originales pasaron a «Acomodados», y la sin
            // firmar quedó donde estaba.
            using (var doc = PdfDocument.Open(Path.Combine(altas, "BAJA LOPEZ ANA 15 10 2026.pdf"))) Assert.Matches("^constancia BAJA [g-v]{16}$", doc.Information.Keywords);
            Assert.Equal(["baja.jpeg", "gomez.jpeg"], Directory.GetFiles(Path.Combine(descargas, Descargas.Acomodados)).Select(Path.GetFileName).Order());
            Assert.Equal(["constancia.pdf"], Directory.GetFiles(descargas).Select(Path.GetFileName));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task La_misma_foto_ya_guardada_en_el_cliente_no_se_guarda_otra_vez()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var clientes = Directory.CreateDirectory(Path.Combine(raiz, "CLIENTES 2026")).FullName;
            var perez = Cliente(clientes, "PEREZ JUAN", conFirmados: false);
            // La foto de Rojas ya está en los firmados con su nombre de WhatsApp, y se volvió a bajar con un nombre cualquiera.
            byte[] foto = [0xFF, 0xD8, 0x01, 0x02];
            File.WriteAllBytes(Path.Combine(Firmados(perez), "WhatsApp Image 2026-11-18 at 10.00.00.jpeg"), foto);
            var descargas = Directory.CreateDirectory(Path.Combine(raiz, "Descargas")).FullName;
            File.WriteAllBytes(Path.Combine(descargas, "WhatsAppDownload.jpeg"), foto);
            // Y otra foto de Gómez, distinta, que no está en ningún lado.
            File.WriteAllBytes(Path.Combine(descargas, "gomez.jpeg"), [0xFF, 0xD8, 0x03]);
            LeerImagen leer = (ruta, _, _) => Task.FromResult(new Lectura(
                $"CUIL {(ruta.EndsWith("gomez.jpeg") ? Gomez : Rojas).Cuil} PERIODO DE PAGO 10/2026", Ocr: true));
            var b = await Descargas.Revisar(descargas, _ => clientes, new DateTime(2026, 11, 15), null, leer, new Memoria(Path.Combine(raiz, "m.json")), _ => { }, CancellationToken.None);
            // La de Rojas ya estaba: no se escribe nada, y el original pasa a «Acomodados». La de Gómez se guarda.
            Assert.Equal([("GOMEZ LUCIA 10 2026.pdf", false), ("ROJAS PABLO 10 2026.pdf", true)], b.Acomodos.Select(a => (a.Recibo.Archivo, a.Recibo.EnSuCarpeta)));
            Assert.Equal([(Accion.ASuMes, "GOMEZ LUCIA 10 2026.pdf"), (Accion.Acomodar, "WhatsAppDownload.jpeg"), (Accion.Acomodar, "gomez.jpeg")],
                Descargas.Planear(b).Select(e => (e.Accion, Path.GetFileName(e.Ruta))).OrderBy(t => t.Item1).ThenBy(t => t.Item2, StringComparer.Ordinal));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task Un_original_con_una_hoja_sin_ubicar_queda_en_la_carpeta()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var clientes = Directory.CreateDirectory(Path.Combine(raiz, "CLIENTES 2026")).FullName;
            var perez = Cliente(clientes, "PEREZ JUAN", conFirmados: false);
            // Gómez está también en la nómina de otro cliente, que trabaja para los dos.
            var sosa = OtroCliente(clientes, "SOSA ELENA", Gomez);
            var descargas = Directory.CreateDirectory(Path.Combine(raiz, "Descargas")).FullName;
            // Un escaneo de tres hojas: la de Rojas, la de Gómez con el nombre de SOSA ELENA en el encabezado (decide el
            // cliente), y otra de Gómez sin nombre de cliente (no se sabe de cuál de los dos es).
            Pdf(Path.Combine(descargas, "escaneo.pdf"), HojasSinTexto(3));
            var textos = new[] { $"CUIL {Rojas.Cuil} PERIODO DE PAGO 10/2026", $"SOSA ELENA CUIL {Gomez.Cuil} PERIODO DE PAGO 10/2026", $"CUIL {Gomez.Cuil} PERIODO DE PAGO 10/2026" };
            LeerImagen leer = (_, hoja, _) => Task.FromResult(new Lectura(textos[hoja - 1], Ocr: true));
            var b = await Descargas.Revisar(descargas, anio => clientes, new DateTime(2026, 11, 15), null, leer, new Memoria(Path.Combine(raiz, "m.json")), _ => { }, CancellationToken.None);
            Assert.Equal([("PEREZ JUAN", "ROJAS PABLO 10 2026.pdf"), ("SOSA ELENA", "GOMEZ LUCIA 10 2026.pdf")], b.Acomodos.Select(a => (Path.GetFileName(a.Cliente), a.Recibo.Archivo)));
            Assert.Equal("su CUIL está en la nómina de más de un cliente", Assert.Single(b.SinUbicar).PorQue);
            // Los dos recibos se guardan; el escaneo no pasa a «Acomodados», porque una hoja suya no tiene adónde ir.
            var plan = Descargas.Planear(b);
            Assert.Equal(2, plan.Count(e => e.Accion == Accion.ASuMes));
            Assert.DoesNotContain(plan, e => e.Accion == Accion.Acomodar);
            Assert.Empty(b.Completos);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task La_hoja_que_llega_despues_de_guardado_el_recibo_va_a_revisar()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var clientes = Directory.CreateDirectory(Path.Combine(raiz, "CLIENTES 2026")).FullName;
            Cliente(clientes, "PEREZ JUAN", conFirmados: false);
            var descargas = Directory.CreateDirectory(Path.Combine(raiz, "Descargas")).FullName;
            // La liquidación de Gómez tiene dos hojas. Un día llega la primera, y se guarda.
            File.WriteAllBytes(Path.Combine(descargas, "hoja 1.jpeg"), [0xFF, 0xD8, 0x01]);
            LeerImagen leer = (_, _, _) => Task.FromResult(new Lectura($"CUIL {Gomez.Cuil} PERIODO DE PAGO 10/2026", Ocr: true));
            var memoria = new Memoria(Path.Combine(raiz, "m.json"));
            Task<Bandeja> Revisar() => Descargas.Revisar(descargas, _ => clientes, new DateTime(2026, 11, 15), null, leer, memoria, _ => { }, CancellationToken.None);
            var b = await Revisar();
            foreach (var e in Descargas.Planear(b)) await Descargas.Escribir(e, b, _ => Task.FromResult((Convert.FromBase64String(Jpeg), 2, 2)));
            var enZ = b.Acomodos[0].Recibo.Ruta!;
            var antes = File.ReadAllBytes(enZ);

            // Otro día llega la segunda, y la primera bajada de nuevo con otro nombre.
            File.WriteAllBytes(Path.Combine(descargas, "hoja 2.jpeg"), [0xFF, 0xD8, 0x02]);
            File.WriteAllBytes(Path.Combine(descargas, "otra vez.jpeg"), [0xFF, 0xD8, 0x01]);
            b = await Revisar();
            // La repetida ya está en el recibo: pasa a «Acomodados». La segunda no figura en él: queda en la carpeta, a la
            // vista, en vez de darse por guardada. El recibo de Z no se toca.
            var ya = Assert.Single(b.Acomodos).Recibo;
            Assert.True(ya.EnSuCarpeta);
            Assert.Equal(["otra vez.jpeg"], ya.Hojas.Select(h => Path.GetFileName(h.Ruta)));
            Assert.Equal(["hoja 2.jpeg: ya hay un «GOMEZ LUCIA 10 2026» guardado, y esta hoja no figura en él"],
                b.SinUbicar.Select(u => $"{Path.GetFileName(u.Hoja.Ruta)}: {u.PorQue}"));
            var plan = Descargas.Planear(b);
            Assert.Equal([(Accion.Acomodar, "otra vez.jpeg")], plan.Select(e => (e.Accion, Path.GetFileName(e.Ruta))));
            foreach (var e in plan) await Descargas.Escribir(e, b, _ => throw new InvalidOperationException("no debería escribir ningún recibo"));
            Assert.Equal(antes, File.ReadAllBytes(enZ));
            Assert.True(File.Exists(Path.Combine(descargas, "hoja 2.jpeg")));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task Una_nomina_en_las_descargas_no_es_el_recibo_de_nadie()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var clientes = Directory.CreateDirectory(Path.Combine(raiz, "CLIENTES 2026")).FullName;
            Cliente(clientes, "PEREZ JUAN", conFirmados: false);
            var descargas = Directory.CreateDirectory(Path.Combine(raiz, "Descargas")).FullName;
            // La nómina bajada de AFIP y un listado: los dos traen el período y el CUIL de todos.
            Pdf(Path.Combine(descargas, "consulta.pdf"), Nomina(Gomez, Rojas, Lopez, Ruiz));
            Pdf(Path.Combine(descargas, "listado.pdf"), [("PERIODO 10/2026", 40, 800), .. new[] { Gomez, Rojas, Lopez }.Select((e, i) => (e.Cuil, 40.0, 780.0 - i * 12))]);
            LeerImagen nadieLee = (_, _, _) => throw new InvalidOperationException("no debería leer nada con OCR");
            var b = await Descargas.Revisar(descargas, _ => clientes, new DateTime(2026, 11, 15), null, nadieLee, new Memoria(Path.Combine(raiz, "m.json")), _ => { }, CancellationToken.None);
            Assert.Empty(b.Acomodos);
            Assert.Equal(["consulta.pdf: es una nómina, no un recibo", "listado.pdf: nombra a tres empleados o más: no es un recibo"],
                b.SinUbicar.Select(u => $"{Path.GetFileName(u.Hoja.Ruta)}: {u.PorQue}"));
            Assert.Empty(Descargas.Planear(b));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task El_periodo_que_leyo_el_escaner_lo_confirma_la_lectura_a_fondo()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            // Un escaneo con el texto del escáner, que leyó mal el período: dice septiembre y es el de octubre.
            Escaneo(Path.Combine(Firmados(cliente), "ESCANEO.pdf"), $"FIRMA DEL EMPLEADO CUIL {Gomez.Cuil} PERIODO DE PAGO 09/2026");
            var memoria = new Memoria(Path.Combine(raiz, "memoria.json"));
            LeerImagen nadie = (_, _, _) => throw new InvalidOperationException("tiene texto: la lectura rápida no la toca");
            var r = await Clientes.Revisar(cliente, 10, 2026, null, nadie, memoria, _ => { }, CancellationToken.None);
            // Por ahora figura de otro mes, pero queda por confirmar: va a la lectura a fondo.
            Assert.True(Assert.Single(r.OtrosMeses).PorConfirmar);
            Assert.Single(Clientes.Dificiles(r));
            LeerImagen fondo = (_, _, _) => Task.FromResult(new Lectura($"CUIL {Gomez.Cuil} PERIODO DE PAGO 10/2026", Ocr: true));
            await Clientes.Profundizar(r, fondo, memoria, _ => { }, CancellationToken.None);
            // La app leyó octubre: es su firmado.
            r = await Clientes.Revisar(cliente, 10, 2026, null, nadie, memoria, _ => { }, CancellationToken.None);
            Assert.Empty(r.OtrosMeses);
            Assert.Equal(Firma.Firmado, r.Renglones[0].Firma);
            Assert.Empty(Clientes.Dificiles(r));
        }
        finally { Directory.Delete(raiz, true); }
    }

    // La lectura a fondo no repite la pasada «ampliada» de una hoja que ya entra en el límite normal: al detector le
    // llega igual. A la que no entra, o a la angosta que el motor agranda hasta pasarlo, sí hay que leerla ampliada.
    [Fact]
    public void Una_hoja_chica_le_llega_igual_al_detector_normal_que_ampliada()
    {
        var normal = RapidOcrNet.RapidOcrOptions.PPOCRv6;
        var ampliado = normal with { MaxSideLen = 3200 };
        // Una foto de WhatsApp.
        Assert.Equal(Lector.LadoQueLlega(1200, 1600, normal), Lector.LadoQueLlega(1200, 1600, ampliado));
        Assert.Equal(Lector.LadoQueLlega(1600, 1200, normal), Lector.LadoQueLlega(1600, 1200, ampliado));
        // Un escaneo dibujado a 3000 puntos.
        Assert.NotEqual(Lector.LadoQueLlega(2103, 3000, normal), Lector.LadoQueLlega(2103, 3000, ampliado));
        // Angosta: con el lado corto en 736 su lado largo pasa de 2000.
        Assert.NotEqual(Lector.LadoQueLlega(500, 1800, normal), Lector.LadoQueLlega(500, 1800, ampliado));
    }

    // La pasada liviana del OCR (los modelos tiny) vale solo para la hoja que es, sin dudas, el recibo del mes de alguien
    // de la nómina. Todo lo demás lo leen los modelos de siempre.
    [Fact]
    public void La_pasada_liviana_alcanza_solo_con_el_recibo_del_mes_de_alguien_de_la_nomina()
    {
        string[] cuils = [Gomez.Cuil, Rojas.Cuil];
        bool Alcanza(string texto, string? cuit = Empleador) => Clientes.AlcanzaLaLiviana(texto, cuils, cuit, 10);
        Assert.True(Alcanza($"CUIL {Gomez.Cuil} PERIODO DE PAGO 10/2026"));
        Assert.False(Alcanza("APELLIDO Y NOMBRE GOMEZ, LUCIA PERIODO DE PAGO 10/2026")); // sin el CUIL de nadie
        Assert.False(Alcanza($"CUIL {Gomez.Cuil} FIRMA DEL EMPLEADO")); // sin el mes a la vista
        Assert.False(Alcanza($"CUIL {Gomez.Cuil} PERIODO DE PAGO 09/2026")); // de otro mes
        Assert.False(Alcanza($"CONSTANCIA DEL TRABAJADOR CUIL {Gomez.Cuil} PERIODO 10/2026"));
        // El CUIL de alguien que no es de la nómina puede ser el de un segundo recibo en la hoja, mal leído.
        Assert.False(Alcanza($"CUIL {Gomez.Cuil} PERIODO DE PAGO 10/2026 CUIL 20-12345678-6"));
        // El del empleador, cuando es una persona, no: está en todos sus recibos.
        Assert.True(Alcanza($"CUIT 20-11222333-9 CUIL {Gomez.Cuil} PERIODO DE PAGO 10/2026", "20-11222333-9"));
        Assert.False(Alcanza($"CUIT 20-11222333-9 CUIL {Gomez.Cuil} PERIODO DE PAGO 10/2026", null));
    }

    // En Descargas no se sabe todavía de qué cliente ni de qué mes es la hoja: alcanza con que parezca un recibo.
    [Fact]
    public void En_descargas_la_pasada_liviana_alcanza_con_un_cuil_y_un_mes()
    {
        Assert.True(Descargas.AlcanzaLaLiviana($"CUIL {Gomez.Cuil} PERIODO DE PAGO 10/2026"));
        Assert.False(Descargas.AlcanzaLaLiviana("APELLIDO Y NOMBRE GOMEZ, LUCIA PERIODO DE PAGO 10/2026")); // sin CUIL
        Assert.False(Descargas.AlcanzaLaLiviana($"CUIL {Gomez.Cuil} FIRMA DEL EMPLEADO")); // no dice de qué mes es
        Assert.False(Descargas.AlcanzaLaLiviana($"CONSTANCIA DEL TRABAJADOR CUIL {Gomez.Cuil} PERIODO 10/2026"));
        Assert.False(Descargas.AlcanzaLaLiviana($"NOMINA DE EMPLEADOS 10/2026 {Gomez.Cuil} {Rojas.Cuil}"));
    }

    // La regla llega a la lectura rápida con cada hoja de los firmados: sin eso, la pasada liviana no se haría nunca y
    // nada lo avisaría (la revisión da lo mismo, más lento).
    [Fact]
    public async Task La_revision_le_dice_a_la_lectura_rapida_cuando_alcanza_la_liviana()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            File.WriteAllBytes(Path.Combine(Firmados(cliente), "gomez.jpeg"), [0xFF, 0xD8]);
            var delMes = $"CUIL {Gomez.Cuil} PERIODO DE PAGO 10/2026";
            LeerImagen leer = (_, _, alcanza) => Task.FromResult(new Lectura(alcanza(delMes) && !alcanza($"CUIL {Gomez.Cuil}") ? delMes : "", Ocr: true));
            var r = await Clientes.Revisar(cliente, 10, 2026, null, leer, new Memoria(Path.Combine(raiz, "memoria.json")), _ => { }, CancellationToken.None);
            Assert.Equal(Firma.Firmado, r.Renglones.Single(x => x.Empleado.Cuil == Gomez.Cuil).Firma);
        }
        finally { Directory.Delete(raiz, true); }
    }

    // Los modelos tiny viajan en el .exe con su propio diccionario: con el de los otros, la pasada liviana leería
    // cualquier cosa, no alcanzaría nunca y la app andaría bien pero lenta, sin que nada lo muestre.
    [Fact]
    public async Task La_pasada_liviana_lee_con_sus_modelos()
    {
        var lectores = Lector.Crear();
        Assert.NotNull(lectores);
        var ruta = Path.Combine(Path.GetTempPath(), $"liviana-{Guid.NewGuid():N}.png");
        try
        {
            using (var hoja = new SkiaSharp.SKBitmap(1400, 500))
            using (var lienzo = new SkiaSharp.SKCanvas(hoja))
            using (var letra = new SkiaSharp.SKFont(SkiaSharp.SKTypeface.Default, 44))
            using (var tinta = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.Black, IsAntialias = true })
            {
                lienzo.Clear(SkiaSharp.SKColors.White);
                lienzo.DrawText($"C.U.I.L. {Gomez.Cuil}", 60, 150, letra, tinta);
                lienzo.DrawText("PERIODO DE PAGO 10/2026", 60, 300, letra, tinta);
                using var archivo = File.Create(ruta);
                hoja.Encode(archivo, SkiaSharp.SKEncodedImageFormat.Png, 100);
            }
            string? liviana = null;
            var l = await lectores.Value.Rapido(ruta, 0, t => { liviana = t; return true; });
            Assert.NotNull(liviana);
            Assert.Equal(liviana, l.Texto);
            Assert.True(Clientes.AlcanzaLaLiviana(liviana, [Gomez.Cuil], Empleador, 10), liviana);
            // Y quien no la quiere recibe la lectura de siempre.
            var deSiempre = await lectores.Value.Rapido(ruta, 0, Clientes.SinLiviana);
            Assert.Single(Clientes.DeLaNomina(deSiempre.Texto, [Gomez.Cuil]));
        }
        finally { File.Delete(ruta); }
    }

    // Con el OCR de la app sobre clientes reales: si junto al proyecto hay una carpeta «prueba-clientes» (copia de
    // algunos clientes, que no va al git), se revisa entera y se cuenta qué se encontró. Sin ella, pasa vacía.
    [Fact]
    public async Task Revisa_clientes_reales()
    {
        var raiz = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../prueba-clientes"));
        if (!Directory.Exists(raiz)) return;
        var ocr = WindowsOcr.Crear();
        var lectores = Lector.Crear();
        Assert.NotNull(lectores);
        var (rapido, aFondo) = lectores.Value;
        var memoria = new Memoria(Path.Combine(Path.GetTempPath(), "prueba-clientes-memoria-v6.json"));
        var reloj = System.Diagnostics.Stopwatch.StartNew();
        var revisiones = new List<Revision>();
        foreach (var cliente in Clientes.ConSueldos(raiz, 2026))
            revisiones.Add(await Clientes.Revisar(cliente, 10, 2026, ocr, rapido, memoria, _ => { }, CancellationToken.None, WindowsOcr.Huella));
        salida.WriteLine($"primera pasada: {reloj.Elapsed.TotalSeconds:0} s");
        reloj.Restart();
        var dificiles = 0;
        foreach (var r in revisiones) dificiles += await Clientes.Profundizar(r, aFondo, memoria, _ => { }, CancellationToken.None, WindowsOcr.Huella);
        salida.WriteLine($"segunda pasada: {dificiles} hojas difíciles en {reloj.Elapsed.TotalSeconds:0} s");
        memoria.Guardar();
        foreach (var cliente in Clientes.ConSueldos(raiz, 2026))
        {
            var r = await Clientes.Revisar(cliente, 10, 2026, ocr, rapido, memoria, _ => { }, CancellationToken.None, WindowsOcr.Huella);
            var fotos = r.Renglones.SelectMany(x => x.Firmado).Count(h => h.Lectura.Ocr);
            var plan = Clientes.Planear(r, new HashSet<string>());
            salida.WriteLine($"{r.Cliente}: nómina {r.Nomina?.Empleados.Count}, firmados {(r.Firmados is null ? "-" : Path.GetFileName(r.Firmados))}, " +
                $"faltan {r.Faltan}, por nombre {r.Renglones.Count(x => x.Firma == Firma.PorNombre)}, de otro mes {r.OtrosMeses.Count}, hojas leídas con OCR {fotos}, " +
                $"giros {string.Join(",", r.Renglones.SelectMany(x => x.Firmado).Where(h => h.Lectura.Ocr).Select(h => h.Lectura.Giro))}, " +
                $"sin leer {r.Ilegibles.Count} ({string.Join(", ", r.Ilegibles.GroupBy(h => Path.GetExtension(h.Ruta).ToLowerInvariant() + (h.Hoja > 0 ? " escaneado" : " foto")).Select(g => $"{g.Count()} {g.Key}"))}), " +
                $"guardaría {plan.Count(e => e.Accion == Accion.Corregido)} corregidos y {plan.FirstOrDefault(e => e.Accion == Accion.Consolidado)?.Hojas.Count ?? 0} hojas " +
                $"del consolidado, avisos {string.Join(" | ", r.Avisos)}");
        }

    }

    // ---- Los papeles de ARCA y de la ART ----

    // Como la constancia de la SRT: el día que se pidió, el CUIT del empleador y su ART; o, sin ART, «no tiene afiliación».
    // Sin acentos: la fuente de la prueba no los tiene, y el texto se lee sin ellos igual.
    static (string, double, double)[] Constancia(string cuit, string pedida, string? art = null, string alicuota = "") =>
    [
        ("SUPERINTENDENCIA DE RIESGOS DEL TRABAJO", 40, 800), ("CONSTANCIA DE ALICUOTAS", 40, 780),
        ("Datos del Solicitante PEREZ JUAN - 20111111112", 40, 770), ($"Fecha y Hora de solicitud: {pedida} 12:51:50", 40, 760),
        .. art is null
            ? new (string, double, double)[] { ($"El CUIT consultado: {cuit.Replace("-", "")}, no tiene afiliacion vigente.", 40, 740) }
            : [($"DATOS DEL EMPLEADOR CUIT: {cuit.Replace("-", "")} Denominacion: PEREZ JUAN", 40, 740),
               ($"DATOS DE LA AFILICION VIGENTE ART: {art} Alicuota: Variable: {alicuota}% / Suma fija: $0.00", 40, 720)],
    ];

    // Como el F931: el período en «Mes - Año», la rectificativa, y la remuneración con ART pegada a lo variable de la ART.
    static (string, double, double)[] F931(string periodo, string remuneracion, string variable, int rect = 0) =>
    [
        ("931", 40, 810), ("Declaracion Jurada", 80, 810), ("S.U.S.S.", 40, 800), ($"C.U.I.T. {Empleador}", 40, 790),
        ($"Mes - Ano Orig. (0) - Rect. (1/9): {rect} {periodo}", 40, 780), ("Empleados en nomina: 4", 40, 770),
        ($"Remun. con ART {remuneracion}{variable}", 40, 600),
    ];

    static Documento Leido((string Texto, double, double)[] hoja) => Documentos.Reconocer(string.Join(" ", hoja.Select(t => t.Texto)))!;

    [Fact]
    public void Lee_la_ART_de_la_constancia_y_del_F931()
    {
        var c = Leido(Constancia(Empleador, "09/12/2026", "FED. PATRONAL", "2.881"));
        Assert.Equal((Documentos.Alicuota, Empleador, 11, 2026), (c.Tipo, c.Cuit, c.Mes, c.Anio)); // se pide en diciembre para noviembre
        Assert.Equal(new Art("FED. PATRONAL", 2.881m, Pedida: new DateTime(2026, 12, 9)), c.Art);
        // Con coma, como viene algunos días.
        Assert.Equal(3.645m, Leido(Constancia(Empleador, "09/12/2026", "ASOCIART", "3,645")).Art!.Alicuota);
        // Sin ART: el CUIT es el consultado.
        var sin = Leido(Constancia("30-70000000-8", "11/12/2026"));
        Assert.Equal(("30-70000000-8", true, (decimal?)null), (sin.Cuit, sin.Art!.Sin, sin.Art.Alicuota));
        // El F931: la alícuota que usó sale de los dos importes pegados.
        var f = Leido(F931("11/2026", "7.780.356,92", "224.152,08"));
        Assert.Equal((Documentos.F931, Empleador, 11, 2026, 0), (f.Tipo, f.Cuit, f.Mes, f.Anio, f.Secuencia));
        Assert.Equal(((decimal?)2.881m, (decimal?)7780356.92m), (f.Art!.Alicuota, f.Art.ConArt));
        Assert.Equal(1, Leido(F931("11/2026", "7.780.356,92", "224.152,08", rect: 1)).Secuencia);
        // La misma constancia pedida otro día es el mismo papel; con otra alícuota, no.
        Assert.True(Documentos.Igual(c, Leido(Constancia(Empleador, "20/12/2026", "FED. PATRONAL", "2.881"))));
        Assert.False(Documentos.Igual(c, Leido(Constancia(Empleador, "20/12/2026", "FED. PATRONAL", "4.292"))));
    }

    static Documento Constancia(int mes, string? art, decimal? alicuota) => new(Documentos.Alicuota, Empleador, mes, 2026) { Art = new(art, alicuota, Sin: art is null) };

    [Fact]
    public void Compara_la_constancia_con_la_del_mes_anterior()
    {
        // Subió: cuánto más por mes sobre la remuneración del F931, y el mensaje para el cliente.
        var (avisos, texto) = Documentos.Comparar(Constancia(11, "FED. PATRONAL", 4.573m), Constancia(10, "FED. PATRONAL", 3.069m), 2_000_000m);
        var subio = Assert.Single(avisos);
        Assert.Equal(("Subió la alícuota de la ART: de 3,069 % en octubre a 4,573 % en noviembre: unos $ 30.080 más por mes con los sueldos de ahora.", "subió la ART", Gravedad.Atencion),
            (subio.Texto, subio.Corto, subio.Gravedad));
        Assert.Equal("Te aviso que la ART (FED. PATRONAL) subió la alícuota: pasó de 3,069 % a 4,573 % de los sueldos. Por eso el VEP de las cargas sociales de noviembre " +
            "viene más alto que el de octubre: unos $ 30.080 más por mes con los sueldos de ahora. No es un cambio en la liquidación: la alícuota la fija la ART.", texto);
        // La misma: solo para saberlo, sin mensaje.
        (avisos, texto) = Documentos.Comparar(Constancia(11, "FED. PATRONAL", 2.881m), Constancia(10, "FED. PATRONAL", 2.881m), 2_000_000m);
        Assert.Equal(("ART de noviembre: FED. PATRONAL, 2,881 %, igual que en octubre.", Gravedad.Ninguna, (string?)null), (Assert.Single(avisos).Texto, avisos[0].Gravedad, texto));
        // Cambió de ART y bajó: se avisa el cambio; la baja, sin color ni mensaje.
        (avisos, texto) = Documentos.Comparar(Constancia(10, "LA HOLANDO", 3.6m), Constancia(9, "FED. PATRONAL", 4.225m), null);
        Assert.Equal([("cambió de ART", Gravedad.Atencion), ("bajó la ART", Gravedad.Ninguna)], avisos.Select(a => (a.Corto, a.Gravedad)));
        Assert.Null(texto);
        // Sin ART: grave, diga lo que diga el mes anterior.
        (avisos, _) = Documentos.Comparar(Constancia(11, null, null), Constancia(10, "FED. PATRONAL", 2.881m), 2_000_000m);
        Assert.Equal(("sin ART vigente", Gravedad.Grave), (Assert.Single(avisos).Corto, avisos[0].Gravedad));
        Assert.Contains("En octubre tenía FED. PATRONAL.", avisos[0].Texto);
        // La primera que se ve: lo que dice, nada más.
        Assert.Equal("ART de noviembre: FED. PATRONAL, 2,881 %.", Assert.Single(Documentos.Comparar(Constancia(11, "FED. PATRONAL", 2.881m), null, null).Avisos).Texto);
    }

    [Fact]
    public void Cruza_la_constancia_del_mes_con_el_F931()
    {
        var octubre = new[] { Constancia(10, "FED. PATRONAL", 3.069m) };
        Documento F931(decimal usada, int rect = 0) => new(Documentos.F931, Empleador, 11, 2026) { Art = new(null, usada, ConArt: 2_000_000m), Secuencia = rect };
        var nueva = Constancia(11, "FED. PATRONAL", 4.573m);
        // El F931 usó la de antes: se declaró de menos, en rojo.
        var (avisos, _) = Documentos.DelMes(11, 2026, Empleador, [nueva, F931(3.069m)], octubre);
        Assert.Equal([Gravedad.Atencion, Gravedad.Grave], avisos.Select(a => a.Gravedad));
        Assert.Equal("El F931 de noviembre usó 3,069 % y la constancia dice 4,573 %: se declaró de menos, unos $ 30.080 por mes, y la ART puede reclamar la diferencia.", avisos[1].Texto);
        // Con la rectificativa que la corrige, vale la rectificativa.
        (avisos, _) = Documentos.DelMes(11, 2026, Empleador, [nueva, F931(3.069m), F931(4.573m, rect: 1)], octubre);
        Assert.Equal("El F931 de noviembre usó esa alícuota.", avisos[^1].Texto);
        // La constancia de otro CUIT: hay que pedirla de nuevo, y no se compara nada.
        (avisos, _) = Documentos.DelMes(11, 2026, Empleador, [nueva with { Cuit = "30-70000000-8" }, F931(4.573m)], octubre);
        Assert.Equal("constancia de otro CUIT", Assert.Single(avisos).Corto);
        // Sin constancia, con el F931 hecho y constancias los meses anteriores: falta.
        Assert.Equal("falta la constancia de la ART", Assert.Single(Documentos.DelMes(11, 2026, Empleador, [F931(4.573m)], octubre).Avisos).Corto);
        // Un cliente al que no se le guardan: nada.
        Assert.Empty(Documentos.DelMes(11, 2026, Empleador, [F931(4.573m)], []).Avisos);
    }

    [Fact]
    public async Task Descargas_guarda_la_constancia_y_el_F931_como_los_del_mes_anterior()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var clientes = Directory.CreateDirectory(Path.Combine(raiz, "CLIENTES 2026")).FullName;
            var perez = Cliente(clientes, "PEREZ JUAN", conFirmados: false);
            // En octubre, el estudio los guardó en «SUSS Y SIND» con su nombre; noviembre todavía no tiene esa carpeta.
            var liquidaciones = Path.Combine(perez, "4. SUELDOS Y CARGAS SOCIALES", "1  LIQUIDACIONES DE SUELDOS 2026");
            var suss = Path.Combine(liquidaciones, "PEREZ JUAN SUELDOS OCTUBRE 2026", "SUSS Y SIND");
            Pdf(Path.Combine(suss, "PEREZ JUAN ART 10 2026.pdf"), Constancia(Empleador, "09/11/2026", "FED. PATRONAL", "3.069"));
            Pdf(Path.Combine(suss, "PEREZ JUAN SUSS F931 10 2026.pdf"), F931("10/2026", "2.000.000,00", "61.380,00"));
            var noviembre = Directory.CreateDirectory(Path.Combine(liquidaciones, "PEREZ JUAN SUELDOS NOVIEMBRE 2026")).FullName;
            // Bajados: la constancia nueva, que subió, y el F931 de noviembre con su rectificativa, que se llaman igual.
            var descargas = Directory.CreateDirectory(Path.Combine(raiz, "Descargas")).FullName;
            Pdf(Path.Combine(descargas, "ConstanciaAlicuota_30712345671.pdf"), Constancia(Empleador, "09/12/2026", "FED. PATRONAL", "4.573"));
            Pdf(Path.Combine(descargas, "F931 original.pdf"), F931("11/2026", "2.000.000,00", "61.380,00"));
            Pdf(Path.Combine(descargas, "F931 rectificativa.pdf"), F931("11/2026", "2.000.000,00", "91.460,00", rect: 1));
            LeerImagen nada = (_, _, _) => Task.FromResult(new Lectura("", Ocr: true));
            Task<Bandeja> Revisar() => Descargas.Revisar(descargas, _ => clientes, new DateTime(2026, 12, 15), null, nada, new Memoria(Path.Combine(raiz, "m.json")), _ => { }, CancellationToken.None);
            var b = await Revisar();
            Assert.Empty(b.SinUbicar);
            Assert.Equal(["PEREZ JUAN ART 11 2026.pdf", "PEREZ JUAN SUSS F931 11 2026 (2).pdf", "PEREZ JUAN SUSS F931 11 2026.pdf"],
                b.Papeles.Select(p => Path.GetFileName(p.Destino)).Order(StringComparer.Ordinal));
            Assert.All(b.Papeles, p => Assert.Equal(Path.Combine(noviembre, "SUSS Y SIND"), Path.GetDirectoryName(p.Destino)));
            // La constancia avisa la suba, sobre la remuneración de la rectificativa.
            var art = b.Papeles.Single(p => p.Doc.Tipo == Documentos.Alicuota);
            Assert.Equal("Subió la alícuota de la ART: de 3,069 % en octubre a 4,573 % en noviembre: unos $ 30.080 más por mes con los sueldos de ahora.", Assert.Single(art.Avisos).Texto);
            Assert.NotNull(art.ParaElCliente);
            // Se crea «SUSS Y SIND», se copian los tres tal cual y los originales pasan a «Acomodados».
            var plan = Descargas.Planear(b);
            Assert.Equal([Accion.Carpeta, Accion.Documento, Accion.Documento, Accion.Documento, Accion.Acomodar, Accion.Acomodar, Accion.Acomodar], plan.Select(e => e.Accion));
            foreach (var e in plan) await Descargas.Escribir(e, b, (_) => throw new InvalidOperationException("un papel no se corrige"));
            Assert.Equal(File.ReadAllBytes(Path.Combine(descargas, Descargas.Acomodados, "ConstanciaAlicuota_30712345671.pdf")),
                File.ReadAllBytes(Path.Combine(noviembre, "SUSS Y SIND", "PEREZ JUAN ART 11 2026.pdf")));
            Assert.Empty(Descargas.Planear(await Revisar()));
            // En el panel del cliente: la suba, y el F931 que vale (la rectificativa) usó la alícuota nueva.
            var (avisos, _) = Documentos.DelCliente(perez, noviembre, 11, 2026, Empleador);
            Assert.Equal(["subió la ART", ""], avisos.Select(a => a.Corto));
            Assert.Equal("El F931 de noviembre usó esa alícuota.", avisos[1].Texto);
        }
        finally { Directory.Delete(raiz, true); }
    }

    // Cada papel por su texto. El acuse, en el orden de PDFKit y en el de PdfPig, que lee el mismo PDF con «Formulario:» corrido.
    [Theory]
    [InlineData("Acuse de recibo de DJ Organismo Recaudador: ARCA Formulario: 931 v4700 - EMPLEADOR DJ MENSUAL-SUSS CUIT: 30-71234567-1 Período: 2026-11", "acuse del F931", 11)]
    [InlineData("Acuse de recibo de DJ Organismo Recaudador: ARCA 931 v4700 - EMPLEADOR DJ Formulario: MENSUAL-SUSS CUIT: 30-71234567-1 Período: 2026-11", "acuse del F931", 11)]
    [InlineData("VEP Volante Electrónico de Pago Tipo de Pago: Empleadores SICOSS - Saldo DJ CUIT: 30-71234567-1 Período: 2026-10", "VEP de cargas sociales", 10)]
    [InlineData("VEP Comprobante de Pago Tipo de Pago: Empleadores SICOSS - Saldo DJ CUIT: 30-71234567-1 Período: 2026-10", "VEP pagado de cargas sociales", 10)]
    [InlineData("CONSULTA DE NÓMINA PERIODO DE LA DDJJ SECUENCIA 30-71234567-1 11/2026 000", "nómina", 11)]
    [InlineData("C.U.I.T.: 30712345671 Período: 2026 /10 Contribucion a Ingresar a la Obra Social OSECAC", "DDJJ de OSECAC", 10)]
    [InlineData("COMPROBANTE VALIDO PARA PAGAR POR PAGO FACIL O RAPIPAGO CUIT: 30-71234567-1 Período: 2026 /10", "boleta de la obra social", 10)]
    public void Reconoce_cada_papel_por_su_texto(string texto, string tipo, int mes)
    {
        var d = Documentos.Reconocer(texto)!;
        Assert.Equal((tipo, Empleador, mes, 2026), (d.Tipo, d.Cuit, d.Mes, d.Anio));
    }

    // El nombre del papel del mes anterior, llevado al período nuevo, como sea que el estudio escriba el período. El CUIT no se toca.
    [Theory]
    [InlineData("PEREZ SUSS VEP 10 2026.pdf", 10, 2026, 11, 2026, "PEREZ SUSS VEP 11 2026.pdf")]
    [InlineData("PEREZ SUSS ACUSE 10-2026.pdf", 10, 2026, 11, 2026, "PEREZ SUSS ACUSE 11-2026.pdf")]
    [InlineData("PEREZ OSECAC DDJJ 2026-09.pdf", 9, 2026, 10, 2026, "PEREZ OSECAC DDJJ 2026-10.pdf")]
    [InlineData("PEREZ F931 12-26.pdf", 12, 2026, 1, 2027, "PEREZ F931 01-27.pdf")]
    [InlineData("PEREZ SUSS DICIEMBRE 2026.pdf", 12, 2026, 1, 2027, "PEREZ SUSS ENERO 2027.pdf")]
    [InlineData("ConstanciaAlicuota_30712345671.pdf", 10, 2026, 11, 2026, "ConstanciaAlicuota_30712345671.pdf")]
    public void Lleva_el_nombre_de_un_papel_al_periodo_nuevo(string nombre, int mes, int anio, int nuevoMes, int nuevoAnio, string esperado)
        => Assert.Equal(esperado, Documentos.Renombrar(nombre, mes, anio, nuevoMes, nuevoAnio));

    // Octubre quedó en «SUSS Y SIND» y el estudio ya armó noviembre como «SIND Y SUSS»: va a esa, no a una nueva al lado.
    [Fact]
    public void Un_papel_va_a_la_carpeta_del_mes_que_ya_esta_aunque_cambie_el_orden_de_las_palabras()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var octubre = Path.Combine(raiz, "PEREZ JUAN SUELDOS OCTUBRE 2026");
            var noviembre = Directory.CreateDirectory(Path.Combine(raiz, "PEREZ JUAN SUELDOS NOVIEMBRE 2026", "SIND Y SUSS")).Parent!.FullName;
            var antes = new[] { (new Documento(Documentos.F931, Empleador, 10, 2026), Path.Combine(octubre, "SUSS Y SIND", "PEREZ JUAN SUSS F931 10 2026.pdf"), octubre) };
            var f931 = new Documento(Documentos.F931, Empleador, 11, 2026);
            Assert.Equal(Path.Combine(noviembre, "SIND Y SUSS", "PEREZ JUAN SUSS F931 11 2026.pdf"), Documentos.Destino(f931, noviembre, antes));
            // Sin ninguna parecida, la de octubre, que se va a crear.
            Directory.Delete(Path.Combine(noviembre, "SIND Y SUSS"));
            Assert.Equal(Path.Combine(noviembre, "SUSS Y SIND", "PEREZ JUAN SUSS F931 11 2026.pdf"), Documentos.Destino(f931, noviembre, antes));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact]
    public async Task La_constancia_pedida_con_el_CUIL_de_un_empleado_queda_en_la_carpeta()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var clientes = Directory.CreateDirectory(Path.Combine(raiz, "CLIENTES 2026")).FullName;
            Cliente(clientes, "PEREZ JUAN", conFirmados: false);
            var descargas = Directory.CreateDirectory(Path.Combine(raiz, "Descargas")).FullName;
            // Pedida con el CUIL de Rojas, que como persona no tiene ART; y otra de un CUIT que no es de nadie.
            Pdf(Path.Combine(descargas, "ConstanciaAlicuota_rojas.pdf"), Constancia(Rojas.Cuil, "11/11/2026"));
            Pdf(Path.Combine(descargas, "ConstanciaAlicuota_otro.pdf"), Constancia("30-70000000-8", "11/11/2026", "FED. PATRONAL", "2.881"));
            LeerImagen nada = (_, _, _) => Task.FromResult(new Lectura("", Ocr: true));
            var b = await Descargas.Revisar(descargas, _ => clientes, new DateTime(2026, 11, 15), null, nada, new Memoria(Path.Combine(raiz, "m.json")), _ => { }, CancellationToken.None);
            Assert.Empty(b.Papeles);
            Assert.Equal(["es una constancia de la ART del CUIT 30-70000000-8, que no es el de ningún cliente: si es de uno, se pidió con otro CUIT y hay que pedirla de nuevo",
                    "es una constancia de la ART pedida con el CUIL de ROJAS PABLO, empleado de PEREZ JUAN: hay que pedirla de nuevo con el CUIT de PEREZ JUAN"],
                b.SinUbicar.Select(u => u.PorQue).Order(StringComparer.Ordinal));
            Assert.Empty(Descargas.Planear(b));
        }
        finally { Directory.Delete(raiz, true); }
    }

    // Los papeles reales de ARCA y de la SRT de las muestras («muestras-recibos\papeles»), leídos con PdfPig como los lee la app,
    // contra lo que dice papeles.json, armado con otro lector (PDFKit, en la Mac). El orden de las palabras cambia de un lector a
    // otro, y los textos de las pruebas de arriba son inventados. Sin la carpeta, como en GitHub, pasa vacía.
    [Fact]
    public void Reconoce_los_papeles_reales_de_las_muestras()
    {
        var carpeta = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../muestras-recibos/papeles"));
        if (!File.Exists(Path.Combine(carpeta, "papeles.json"))) return;
        var esperados = JsonSerializer.Deserialize<List<PapelReal>>(File.ReadAllText(Path.Combine(carpeta, "papeles.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        Assert.NotEmpty(esperados);
        var mal = new List<string>();
        foreach (var e in esperados)
        {
            using var pdf = UglyToad.PdfPig.PdfDocument.Open(Path.Combine(carpeta, e.Archivo));
            var texto = string.Join(" ", pdf.GetPage(1).GetWords().Select(w => w.Text));
            var d = Documentos.Reconocer(texto);
            var leido = (d?.Tipo, d?.Cuit, d?.Mes ?? 0, d?.Anio ?? 0, d?.Art?.Alicuota, d?.Art?.Sin ?? false);
            salida.WriteLine($"{e.Archivo}: {leido}");
            if (leido == (e.Tipo, e.Cuit, e.Mes, e.Anio, e.Alicuota, e.Sin)) continue;
            mal.Add($"{e.Archivo}: leí {leido}");
            salida.WriteLine($"  con PdfPig dice: «{texto[..Math.Min(600, texto.Length)]}»");
        }
        Assert.Empty(mal);
    }

    record PapelReal(string Archivo, string? Tipo, string? Cuit, int Mes, int Anio, decimal? Alicuota = null, bool Sin = false);

    // Las muestras de problemas reales: si al lado del proyecto está la carpeta «muestras-recibos» (copias de los recibos que
    // trajeron un problema; no van al git porque son personas reales), cada caso de su casos.json se revisa como lo haría la
    // app y se compara con lo que tiene que dar. Sin la carpeta, como en GitHub, pasa vacía. Lo leído con OCR queda en su
    // memoria.json; para releer todo con el OCR, se borra.
    [Fact]
    public async Task Revisa_las_muestras_de_problemas_reales()
    {
        var raiz = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../muestras-recibos"));
        if (!File.Exists(Path.Combine(raiz, "casos.json"))) return;
        var casos = JsonSerializer.Deserialize<List<Muestra>>(File.ReadAllText(Path.Combine(raiz, "casos.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var ocr = WindowsOcr.Crear();
        var lectores = Lector.Crear();
        Assert.NotNull(lectores);
        var (rapido, aFondo) = lectores.Value;
        var memoria = new Memoria(Path.Combine(raiz, "memoria.json"));
        var fallas = new List<string>();
        void Comparar(string caso, string que, int? espera, int hay)
        {
            salida.WriteLine($"{caso}: {que} {hay}{(espera is { } n && n != hay ? $", TENDRÍA QUE SER {n}" : "")}");
            if (espera is { } e && e != hay) fallas.Add($"{caso}: {que} {hay}, tendría que ser {e}");
        }
        foreach (var c in casos)
        {
            if (c.Clientes is { } esperado)
            {
                var cliente = Path.Combine(raiz, c.Cliente);
                var r = await Clientes.Revisar(cliente, c.Mes, c.Anio, ocr, rapido, memoria, _ => { }, CancellationToken.None, WindowsOcr.Huella);
                if (await Clientes.Profundizar(r, aFondo, memoria, _ => { }, CancellationToken.None, WindowsOcr.Huella) > 0)
                    r = await Clientes.Revisar(cliente, c.Mes, c.Anio, ocr, rapido, memoria, _ => { }, CancellationToken.None, WindowsOcr.Huella);
                var plan = Clientes.Planear(r, new HashSet<string>());
                // Cuántos de la nómina: cero si no encontró la carpeta del mes o la nómina.
                Comparar(c.Caso, "empleados", esperado.Empleados, r.Renglones.Count);
                Comparar(c.Caso, "faltan", esperado.Faltan, r.Faltan);
                Comparar(c.Caso, "por nombre", esperado.PorNombre, r.Renglones.Count(x => x.Firma == Firma.PorNombre));
                Comparar(c.Caso, "corregidos", esperado.Corregidos, plan.Count(p => p.Accion == Accion.Corregido));
                Comparar(c.Caso, "hojas del consolidado", esperado.HojasDelConsolidado,
                    plan.FirstOrDefault(p => p.Accion == Accion.Consolidado)?.Hojas.Count ?? 0);
                // El último recurso, con las iniciales del estudio para todos los que no tienen el firmado: van también al
                // consolidado.
                var conTodas = Clientes.Planear(r, r.Renglones.Select(x => x.Empleado.Cuil).ToHashSet());
                // Y que cada hoja se pueda estampar, en memoria: sin el espacio de la firma, fallaría recién al guardar.
                foreach (var h in conTodas.Where(p => p.Accion == Accion.Iniciales).SelectMany(p => p.Hojas)) Clientes.ConIniciales(h);
                Comparar(c.Caso, "con iniciales", esperado.Iniciales, conTodas.Count(p => p.Accion == Accion.Iniciales));
                Comparar(c.Caso, "hojas del consolidado con iniciales", esperado.ConsolidadoConIniciales,
                    conTodas.FirstOrDefault(p => p.Accion == Accion.Consolidado)?.Hojas.Count ?? 0);
                Comparar(c.Caso, "archivos de otro mes", esperado.DeOtroMes, r.OtrosMeses.Select(o => o.Hoja.Ruta).Distinct(StringComparer.OrdinalIgnoreCase).Count());
                var llevando = Clientes.Planear(r, new HashSet<string>(), MalUbicados(r));
                Comparar(c.Caso, "para llevar a su mes", esperado.ASuMes, llevando.Count(p => p.Accion == Accion.ASuMes));
                Comparar(c.Caso, "mal ubicados que se apartan", esperado.Apartados, llevando.Count(p => p.Accion == Accion.Acomodar));
                foreach (var g in r.OtrosMeses.GroupBy(o => o.Hoja.Ruta, StringComparer.OrdinalIgnoreCase))
                    salida.WriteLine($"  {Path.GetFileName(g.Key)}: {Clientes.QueHacer(r, g.Key)}{(g.All(o => o.Entero) ? "" : ", trae hojas de este mes")}"
                        + $"{(g.Any(o => o.Cuils.Count == 0) ? ", sin dueño" : "")}{(g.Any(o => o.PorConfirmar) ? ", por confirmar" : "")}{(g.All(o => o.EnSuCarpeta) ? ", ya en su mes" : "")}");
                Comparar(c.Caso, "altas y bajas firmadas", esperado.AltasYBajas, plan.Count(p => p.Accion == Accion.AltaOBaja));
                foreach (var l in r.Constancias) salida.WriteLine($"  {Path.GetFileName(l.Carpeta)}\\{l.Archivo}{(l.EnSuCarpeta ? " (ya estaba)" : "")}");
            }
            if (c.Separar is { } separar)
            {
                // Lo separado va a una carpeta temporal: en las muestras no se escribe nada.
                var tmp = Directory.CreateTempSubdirectory().FullName;
                try
                {
                    var r = await Recibos.Procesar([Path.Combine(raiz, separar.Pdf)], ocr, _ => { }, tmp, iniciales: false);
                    Comparar(c.Caso, "separados", separar.Recibos, r.Creados.Count);
                    var revision = r.Nominas.Count == 1 ? Recibos.Revisar(r.Nominas[0], Directory.GetDirectories(tmp)) : [];
                    Comparar(c.Caso, "separados por el nombre", separar.PorNombre, revision.Count(x => x.PorNombre));
                    Comparar(c.Caso, "faltan al separar", separar.Faltan, r.Nominas.Count == 1 ? revision.Count(x => x.Recibo is null) : -1);
                }
                finally { Directory.Delete(tmp, true); }
            }
        }
        memoria.Guardar();
        Assert.True(fallas.Count == 0, string.Join("\n", fallas));
    }

    [Fact]
    public void Junta_firmas_si_tiene_firmados_en_el_mes_o_en_el_anterior()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", conFirmados: false);
            var octubre = Mes(cliente);
            // Sin firmados, con la carpeta vacía o con lo que deja el Finder de una Mac al abrirla: no junta firmas.
            Assert.False(Clientes.JuntaFirmas(cliente, octubre, 10, 2026));
            File.WriteAllBytes(Path.Combine(Firmados(cliente), ".DS_Store"), [0]);
            Assert.False(Clientes.JuntaFirmas(cliente, octubre, 10, 2026));
            // Un firmado en septiembre alcanza: el de octubre puede no haber llegado todavía.
            var septiembre = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(octubre)!, "PEREZ JUAN SUELDOS SEPTIEMBRE 2026", "RECIBOS FIRMADOS SEPTIEMBRE")).FullName;
            File.WriteAllBytes(Path.Combine(septiembre, "foto.jpeg"), [0xFF, 0xD8]);
            Assert.True(Clientes.JuntaFirmas(cliente, octubre, 10, 2026));
            // Y uno en el mes, aunque el anterior no tenga.
            File.Delete(Path.Combine(septiembre, "foto.jpeg"));
            File.WriteAllBytes(Path.Combine(Firmados(cliente), "foto.jpeg"), [0xFF, 0xD8]);
            Assert.True(Clientes.JuntaFirmas(cliente, octubre, 10, 2026));
        }
        finally { Directory.Delete(raiz, true); }
    }

    // El árbol de carpetas del estudio desde la de más arriba, sin archivos (la carpeta «esqueleto-datos» al lado del
    // proyecto, que no va al git porque son los nombres de los clientes): los que no tienen carpeta de noviembre de 2026, y
    // que se ocultan solos, tienen que ser los de su lista, escrita a mano. Sin la carpeta, pasa vacía.
    [Fact]
    public void Reconoce_las_carpetas_del_mes_del_estudio()
    {
        var raiz = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../esqueleto-datos"));
        var lista = Path.Combine(raiz, "sin-carpeta-11-2026.txt");
        if (!File.Exists(lista)) return;
        var sinCarpeta = Clientes.ConSueldos(raiz, 2026)
            .Where(c => Clientes.CarpetaDelMes(c, 11, 2026) is null).Select(c => Path.GetFileName(c)!).Order(StringComparer.Ordinal);
        Assert.Equal(File.ReadAllLines(lista).Where(l => l.Length > 0).Order(StringComparer.Ordinal), sinCarpeta);
    }

    record Muestra(string Caso, string Cliente, int Mes, int Anio, EnClientes? Clientes, EnSeparar? Separar);
    record EnClientes(int? Empleados, int? Faltan, int? PorNombre, int? Corregidos, int? HojasDelConsolidado, int? Iniciales, int? ConsolidadoConIniciales, int? DeOtroMes, int? ASuMes, int? AltasYBajas,
        int? Apartados = null);
    record EnSeparar(string Pdf, int? Recibos, int? PorNombre, int? Faltan);

    // ---- Los arreglos de la auditoría de la 1.2.11: el número del nombre es el del hallazgo. Datos inventados. ----
    static readonly Corregir Blanca = _ => Task.FromResult((Convert.FromBase64String(Jpeg), 2, 2));
    static readonly SacarHuella PorArchivo = (ruta, hoja) => Task.FromResult<string?>($"{Path.GetFileName(ruta)}#{hoja}");
    static LeerImagen Lee(Dictionary<string, string> textos) => (ruta, _, _) => Task.FromResult(new Lectura(textos.GetValueOrDefault(Path.GetFileName(ruta), ""), Ocr: true));
    static Task<Revision> Rev(string cliente, int mes, LeerImagen leer, Memoria m) => Clientes.Revisar(cliente, mes, 2026, null, leer, m, _ => { }, CancellationToken.None, PorArchivo);
    static Task<Bandeja> RevisarBajados(string d, string clientes, LeerImagen leer, Memoria m, int mes = 11) =>
        Descargas.Revisar(d, _ => clientes, new DateTime(2026, mes, 15), null, leer, m, _ => { }, CancellationToken.None, PorArchivo);
    static async Task Guardar(Revision r, IEnumerable<Escritura> plan) { foreach (var e in plan) await Clientes.Escribir(e, r, Blanca); }
    static string Clientes26(string raiz) => Directory.CreateDirectory(Path.Combine(raiz, "CLIENTES 2026")).FullName;
    // Cada una con otro contenido: iguales serían la misma foto mandada dos veces.
    static void PonerFotos(string carpeta, params string[] nombres) { foreach (var n in nombres) File.WriteAllBytes(Path.Combine(carpeta, n), [0xFF, 0xD8, .. System.Text.Encoding.ASCII.GetBytes(n)]); }
    static string TextoDe(string ruta) { using var d = PdfDocument.Open(ruta); return string.Join(" / ", d.GetPages().Select(Palabras)); }
    // El sueldo, su segunda hoja y el aguinaldo: los tres con el mismo nombre y el mismo mes, y cada uno con sus importes.
    static (string, double, double)[] Con(string importes, (string, double, double)[] hoja) => [.. hoja, (importes, 40, 500)];
    static (string, double, double)[] Sueldo(Empleado e) => Con("900.000,00 150.000,00", Recibo(e));
    static (string, double, double)[] Segunda(Empleado e) => Con("12.345,67 900.000,00", [.. Recibo(e), ("HOJA 2 DE 2", 40, 90)]);
    static (string, double, double)[] Aguinaldo(Empleado e) => Con("450.000,00 49.500,00", [.. Recibo(e), ("0820 SAC SEGUNDO SEMESTRE", 40, 600)]);

    [Theory] [InlineData(true)] [InlineData(false)]
    public async Task Arr_02_el_consolidado_lleva_las_dos_hojas(bool enFotos)
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", false);
            Pdf(Path.Combine(Mes(cliente), "PEREZ JUAN RECIBOS 10 2026.PDF"), Sueldo(Gomez), Segunda(Gomez), Sueldo(Rojas));
            var t = new Dictionary<string, string>();
            if (enFotos)
            {
                PonerFotos(Firmados(cliente), "g1.jpeg", "g2.jpeg", "r1.jpeg", "r1 de nuevo.jpeg");
                t = new() { ["g1.jpeg"] = $"CUIL {Gomez.Cuil} 10/2026", ["g2.jpeg"] = $"HOJA 2 CUIL {Gomez.Cuil} 10/2026", ["r1.jpeg"] = $"CUIL {Rojas.Cuil} 10/2026", ["r1 de nuevo.jpeg"] = $"CUIL {Rojas.Cuil} 10/2026" };
            }
            else Escaneo(Path.Combine(Firmados(cliente), "todos.pdf"), $"CUIL {Gomez.Cuil} 10/2026", $"HOJA 2 CUIL {Gomez.Cuil} 10/2026", $"CUIL {Rojas.Cuil} 10/2026");
            var m = new Memoria(Path.Combine(raiz, "m.json"));
            var r = await Rev(cliente, 10, Lee(t), m);
            Assert.Empty(r.ParaMirar);
            var c = Clientes.Planear(r, new HashSet<string>()).Single(e => e.Accion == Accion.Consolidado);
            Assert.Equal(3, c.Hojas.Count); // las dos de Gómez y una de Rojas, aunque su foto llegó dos veces
            await Guardar(r, Clientes.Planear(r, new HashSet<string>()));
            r = await Rev(cliente, 10, Lee(t), m);
            Assert.DoesNotContain(Clientes.Planear(r, new HashSet<string>()), e => e.Accion == Accion.Consolidado);
            Assert.Empty(r.ParaMirar);
            // Borrado, se rehace entero con lo que hay en la carpeta.
            File.Delete(c.Ruta);
            r = await Rev(cliente, 10, Lee(t), m);
            Assert.Equal(3, Clientes.Planear(r, new HashSet<string>()).Single(e => e.Accion == Accion.Consolidado).Hojas.Count);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact] public async Task Arr_02b_avisa_la_hoja_que_llega_despues()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", false);
            Pdf(Path.Combine(Mes(cliente), "PEREZ JUAN RECIBOS 10 2026.PDF"), Sueldo(Gomez), Segunda(Gomez));
            var leer = Lee(new() { ["h1.jpeg"] = $"CUIL {Gomez.Cuil} 10/2026", ["h2.jpeg"] = $"HOJA 2 CUIL {Gomez.Cuil} 10/2026" });
            var m = new Memoria(Path.Combine(raiz, "m.json"));
            PonerFotos(Firmados(cliente), "h1.jpeg");
            var r = await Rev(cliente, 10, leer, m);
            Assert.Equal("GOMEZ LUCIA: tiene 2 hojas para firmar y llegó 1 firmada", Assert.Single(r.ParaMirar));
            await Guardar(r, Clientes.Planear(r, new HashSet<string>()));
            PonerFotos(Firmados(cliente), "h2.jpeg");
            r = await Rev(cliente, 10, leer, m);
            Assert.StartsWith("GOMEZ LUCIA: llegó otra hoja después de guardar su recibo", Assert.Single(r.ParaMirar));
        }
        finally { Directory.Delete(raiz, true); }
    }

    // Un cliente con el sueldo y el aguinaldo del mes en dos PDF, como los arma el estudio, y los tres primeros en los dos.
    static (string Cliente, string Sueldos, string Sac) ConAguinaldo(string raiz, string nombre = "PEREZ JUAN")
    {
        var cliente = Cliente(raiz, nombre, false);
        var (sueldos, sac) = (Path.Combine(Mes(cliente), $"{nombre} RECIBOS 10 2026.PDF"), Path.Combine(Mes(cliente), $"{nombre} RECIBOS SAC 10 2026.PDF"));
        Pdf(sueldos, Sueldo(Gomez), Sueldo(Rojas), Sueldo(Lopez)); Pdf(sac, Aguinaldo(Lopez), Aguinaldo(Gomez), Aguinaldo(Rojas));
        return (cliente, sueldos, sac);
    }
    // Cómo lee el OCR una foto del sueldo y una del aguinaldo.
    static string FotoSueldo(Empleado e) => $"CUIL {e.Cuil} PERIODO DE PAGO 10/2026 1502 PRESENTISMO 900.000,00";
    static string FotoAguinaldo(Empleado e) => $"CUIL {e.Cuil} PERIODO DE PAGO 10/2026 0820 SAC SEGUNDO SEMESTRE 450.000,00";
    static string Estado(Revision r) => string.Join(", ", r.Renglones.Where(x => x.Firma != Firma.Falta || x.SinFirmar.Count > 0).Select(x => $"{x.Titulo} {x.Firma}"));

    [Fact] public async Task Arr_03a_el_aguinaldo_es_otro_recibo()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var (cliente, sueldos, sac) = ConAguinaldo(raiz);
            // Gómez mandó los dos; López, solo el aguinaldo; Rojas, ninguno.
            PonerFotos(Firmados(cliente), "g1.jpeg", "g2.jpeg", "l1.jpeg");
            var leer = Lee(new() { ["g1.jpeg"] = FotoSueldo(Gomez), ["g2.jpeg"] = FotoAguinaldo(Gomez), ["l1.jpeg"] = FotoAguinaldo(Lopez) });
            var m = new Memoria(Path.Combine(raiz, "m.json"));
            var r = await Rev(cliente, 10, leer, m);
            Assert.Equal("GOMEZ LUCIA Firmado, GOMEZ LUCIA · aguinaldo Firmado, ROJAS PABLO Falta, ROJAS PABLO · aguinaldo Falta, LOPEZ ANA Falta, LOPEZ ANA · aguinaldo Firmado", Estado(r));
            Assert.Empty(r.ParaMirar);
            // La nómina tiene cuatro: el que no tiene ningún recibo del mes falta una sola vez.
            Assert.Equal(4, r.Faltan);
            Assert.Contains("(4 empleados)", Clientes.Lista(r));
            Assert.Contains($"ROJAS PABLO · aguinaldo · CUIL {Rojas.Cuil}", Clientes.Lista(r));
            Assert.Equal(new[] { Gomez, Rojas, Lopez, Ruiz }.Select(x => x.Cuil).Order(), Planilla.Armar(r).Filas.Select(x => x.Cuil).Order());
            // Cada uno se elige por separado para las iniciales, y se guarda con su nombre.
            var plan = Clientes.Planear(r, new HashSet<string> { Rojas.Cuil, $"{Rojas.Cuil} SAC" });
            Assert.Equal(["GOMEZ LUCIA 10 2026.pdf", "GOMEZ LUCIA SAC 10 2026.pdf", "LOPEZ ANA SAC 10 2026.pdf"],
                plan.Where(e => e.Accion == Accion.Corregido).Select(e => Path.GetFileName(e.Ruta)).Order());
            Assert.Equal([("ROJAS PABLO 10 2026.pdf", sueldos), ("ROJAS PABLO SAC 10 2026.pdf", sac)],
                plan.Where(e => e.Accion == Accion.Iniciales).Select(e => (Path.GetFileName(e.Ruta), Assert.Single(e.Hojas).Ruta)).Order());
            // Un solo consolidado con todos: primero los sueldos y después los aguinaldos, cada uno en el orden de su PDF.
            var c = plan.Single(e => e.Accion == Accion.Consolidado);
            Assert.Equal(["g1.jpeg", Path.GetFileName(sueldos), "l1.jpeg", "g2.jpeg", Path.GetFileName(sac)], c.Hojas.Select(h => Path.GetFileName(h.Ruta)));
            await Guardar(r, plan);
            // Lo guardado se reconoce sin leer nada, y después se le suma lo que faltaba.
            r = await Rev(cliente, 10, leer, m);
            Assert.Equal("GOMEZ LUCIA Firmado, GOMEZ LUCIA · aguinaldo Firmado, ROJAS PABLO ConIniciales, ROJAS PABLO · aguinaldo ConIniciales, LOPEZ ANA Falta, LOPEZ ANA · aguinaldo Firmado", Estado(r));
            Assert.Empty(r.ParaMirar);
            Assert.DoesNotContain(Clientes.Planear(r, new HashSet<string>()), e => e.Accion != Accion.Lista);
            PonerFotos(Firmados(cliente), "l2.jpeg");
            r = await Rev(cliente, 10, Lee(new() { ["l2.jpeg"] = FotoSueldo(Lopez) }), m);
            plan = Clientes.Planear(r, new HashSet<string>());
            Assert.Equal(["LOPEZ ANA 10 2026.pdf"], plan.Where(e => e.Accion == Accion.Corregido).Select(e => Path.GetFileName(e.Ruta)));
            Assert.Equal(["l2.jpeg"], plan.Single(e => e.Accion == Accion.Consolidado).Hojas.Select(h => Path.GetFileName(h.Ruta)));
        }
        finally { Directory.Delete(raiz, true); }
    }

    // Lo que ya está guardado en la carpeta de los firmados alcanza para saber cuál es cuál, aunque se borren las fotos.
    [Fact] public async Task Arr_03d_lo_guardado_dice_si_es_el_aguinaldo()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var (cliente, sueldos, _) = ConAguinaldo(raiz);
            PonerFotos(Firmados(cliente), "g.jpeg", "l.jpeg");
            var leer = Lee(new() { ["g.jpeg"] = FotoSueldo(Gomez), ["l.jpeg"] = FotoAguinaldo(Lopez) });
            var r = await Rev(cliente, 10, leer, new Memoria(Path.Combine(raiz, "m.json")));
            await Guardar(r, Clientes.Planear(r, new HashSet<string>()));
            File.Delete(Path.Combine(Firmados(cliente), "g.jpeg")); File.Delete(Path.Combine(Firmados(cliente), "l.jpeg"));
            const string Quedan = "GOMEZ LUCIA Firmado, GOMEZ LUCIA · aguinaldo Falta, ROJAS PABLO Falta, ROJAS PABLO · aguinaldo Falta, LOPEZ ANA Falta, LOPEZ ANA · aguinaldo Firmado";
            Assert.Equal(Quedan, Estado(await Rev(cliente, 10, Lee([]), new Memoria(Path.Combine(raiz, "m2.json")))));
            // Y solo con el consolidado.
            foreach (var f in Directory.GetFiles(Firmados(cliente), "*2026.pdf").Where(f => !f.Contains("RECIBOS FIRMADOS 10"))) File.Delete(f);
            Assert.Equal(Quedan, Estado(await Rev(cliente, 10, Lee([]), new Memoria(Path.Combine(raiz, "m3.json")))));
            // Sin los sueldos sin firmar, el firmado de Gómez sigue siendo el del sueldo.
            File.Delete(sueldos);
            Assert.StartsWith("GOMEZ LUCIA Firmado, GOMEZ LUCIA · aguinaldo Falta", Estado(await Rev(cliente, 10, Lee([]), new Memoria(Path.Combine(raiz, "m4.json")))));
        }
        finally { Directory.Delete(raiz, true); }
    }

    // Los clientes mandan el sueldo y el aguinaldo cuando quieren: en dos escaneos, o uno hoy y otro la semana que viene.
    [Fact] public async Task Arr_03e_el_consolidado_junta_los_dos_escaneos()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var (cliente, _, _) = ConAguinaldo(raiz);
            Escaneo(Path.Combine(Firmados(cliente), "a.pdf"), FotoAguinaldo(Gomez), FotoAguinaldo(Rojas), FotoAguinaldo(Lopez));
            var m = new Memoria(Path.Combine(raiz, "m.json"));
            var r = await Rev(cliente, 10, Lee([]), m);
            await Guardar(r, Clientes.Planear(r, new HashSet<string>()));
            Escaneo(Path.Combine(Firmados(cliente), "s.pdf"), FotoSueldo(Gomez), FotoSueldo(Rojas), FotoSueldo(Lopez));
            r = await Rev(cliente, 10, Lee([]), m);
            Assert.Equal(1, r.Faltan); // Ruiz, que no tiene ningún recibo del mes
            var plan = Clientes.Planear(r, new HashSet<string>());
            Assert.Equal([("s.pdf", 1), ("s.pdf", 2), ("s.pdf", 3)], plan.Single(e => e.Accion == Accion.Consolidado).Hojas.Select(h => (Path.GetFileName(h.Ruta), h.Hoja)));
            await Guardar(r, plan);
            using (var d = PdfDocument.Open(plan.Single(e => e.Accion == Accion.Consolidado).Ruta)) Assert.Equal(6, d.NumberOfPages);
            Assert.DoesNotContain(Clientes.Planear(await Rev(cliente, 10, Lee([]), m), new HashSet<string>()), e => e.Accion != Accion.Lista);
        }
        finally { Directory.Delete(raiz, true); }
    }

    // Bajados en días distintos, o mezclados con los del mes siguiente: cada uno a su PDF. Con un solo nombre para los dos, el
    // segundo iba a REVISAR.
    [Fact] public async Task Arr_03g_en_Descargas_y_desde_otro_mes_cada_uno_a_su_PDF()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var clientes = Clientes26(raiz);
            var (cliente, _, _) = ConAguinaldo(clientes);
            var d = Directory.CreateDirectory(Path.Combine(raiz, "Descargas")).FullName;
            var leer = Lee(new() { ["g sac.jpeg"] = FotoAguinaldo(Gomez), ["g.jpeg"] = FotoSueldo(Gomez), ["r sac.jpeg"] = FotoAguinaldo(Rojas), ["r.jpeg"] = FotoSueldo(Rojas) });
            var m = new Memoria(Path.Combine(raiz, "m.json"));
            foreach (var foto in new[] { "g sac.jpeg", "g.jpeg" })
            {
                PonerFotos(d, foto);
                var b = await RevisarBajados(d, clientes, leer, m);
                Assert.Empty(b.SinUbicar);
                foreach (var e in Descargas.Planear(b)) await Descargas.Escribir(e, b, Blanca);
            }
            string[] deGomez = ["GOMEZ LUCIA 10 2026.pdf", "GOMEZ LUCIA SAC 10 2026.pdf"], deRojas = ["ROJAS PABLO 10 2026.pdf", "ROJAS PABLO SAC 10 2026.pdf"];
            Assert.Equal(deGomez, Directory.GetFiles(Firmados(cliente)).Select(Path.GetFileName).Order(StringComparer.Ordinal));
            Assert.Equal(["g sac.jpeg", "g.jpeg"], Directory.GetFiles(Path.Combine(d, Descargas.Acomodados)).Select(Path.GetFileName).Order(StringComparer.Ordinal));

            var nov = Path.Combine(Path.GetDirectoryName(Mes(cliente))!, "PEREZ JUAN SUELDOS NOVIEMBRE 2026");
            var firmados = Directory.CreateDirectory(Path.Combine(nov, "RECIBOS FIRMADOS NOVIEMBRE")).FullName;
            Pdf(Path.Combine(nov, "PEREZ JUAN SUSS NOMINA 11 2026.pdf"), DelPeriodo("11/2026", Nomina(Gomez, Rojas)));
            PonerFotos(firmados, "g sac.jpeg", "r sac.jpeg", "r.jpeg");
            var r = await Rev(cliente, 11, leer, new Memoria(Path.Combine(raiz, "m11.json")));
            Assert.Equal([(deGomez[1], true), (deRojas[0], false), (deRojas[1], false)],
                r.ALlevar.Select(l => (l.Archivo, l.EnSuCarpeta)).OrderBy(x => x.Archivo, StringComparer.Ordinal));
            await Guardar(r, Clientes.Planear(r, new HashSet<string>(), MalUbicados(r)));
            Assert.Equal([.. deGomez, .. deRojas], Directory.GetFiles(Firmados(cliente)).Select(Path.GetFileName).Order(StringComparer.Ordinal));
            Assert.Empty(Directory.GetFiles(firmados, "*.jpeg")); // los tres, aparte en «MAL UBICADOS»
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Theory]
    [InlineData("REMUNERATIVO 0820 SAC SEGUNDO SEMESTRE $ 450.000,00", true)]
    [InlineData("0821 SAC NO REMUNERATIVO", true)]
    [InlineData("Aguinaldo", true)]
    [InlineData("0820 SAC PROPORCIONAL 0900 VACACIONES NO GOZADAS", false)] // la liquidación final
    [InlineData("1502 Presentismo", false)]
    [InlineData("ISAAC SACHI, ENVASACADO", null)]
    public void Reconoce_el_aguinaldo(string texto, bool? es) => Assert.Equal(es, Recibos.EsAguinaldo(texto));

    // Una foto donde no se leen las palabras: por los importes, y si tampoco se leen, el sueldo.
    [Theory]
    [InlineData("450,000.00 49 500,00", true)]
    [InlineData("900.000,00 49.500,00 150.000,00", false)]
    [InlineData("borrosa", false)]
    public void El_aguinaldo_tambien_se_reconoce_por_los_importes(string leido, bool es)
    {
        Hallazgo Hoja(string ruta, string texto) => new(ruta, 1, new(texto));
        Hallazgo[] sinFirmar = [Hoja("RECIBOS SAC 12 2026.PDF", "450.000,00 49.500,00"), Hoja("RECIBOS 12 2026.PDF", "900.000,00 150.000,00")];
        Assert.Equal(es, Clientes.DelSac(Hoja("foto.jpeg", leido), sinFirmar));
        Assert.False(Clientes.DelSac(Hoja("foto.jpeg", "0820 SAC SEGUNDO SEMESTRE"), [sinFirmar[1]])); // sin aguinaldo sin firmar, no hay renglón adonde vaya
    }

    // Uno corregido repite casi todos los importes del anterior: ni pide dos firmas ni Separar lo guarda al lado.
    [Fact] public async Task Arr_03f_el_recibo_corregido_es_el_mismo()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", false);
            var todos = Path.Combine(Mes(cliente), "PEREZ JUAN RECIBOS 10 2026.PDF");
            var corregido = Path.Combine(Mes(cliente), "GOMEZ LUCIA CORREGIDO 10 2026.PDF");
            Pdf(todos, Con("900.000,00 150.000,00 99.000,00", Recibo(Gomez)), Sueldo(Rojas), Sueldo(Lopez));
            Pdf(corregido, Con("900.000,00 150.000,00 88.000,00", Recibo(Gomez)));
            PonerFotos(Firmados(cliente), "g.jpeg");
            var r = await Rev(cliente, 10, Lee(new() { ["g.jpeg"] = FotoSueldo(Gomez) }), new Memoria(Path.Combine(raiz, "m.json")));
            Assert.Empty(r.ParaMirar);
            var sep = Directory.CreateDirectory(Path.Combine(raiz, "sep")).FullName;
            Task<Resultado> Separar(string pdf) => Recibos.Procesar([pdf], null, _ => { }, sep, iniciales: false);
            Assert.Equal(3, (await Separar(todos)).Creados.Count);
            var otra = await Separar(corregido);
            Assert.Equal((0, 1, 0), (otra.Creados.Count, otra.YaEstaban.Count, otra.Combinados.Count));
        }
        finally { Directory.Delete(raiz, true); }
    }

    // Lo que Separar deja en la carpeta del mes (sueltos y combinado, con iniciales y sin) es el mismo recibo: no pide más firmas.
    [Theory] [InlineData(true)] [InlineData(false)]
    public async Task Arr_03b_las_copias_del_recibo_no_piden_mas_firmas(bool iniciales)
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", false);
            var todos = Path.Combine(Mes(cliente), "PEREZ JUAN RECIBOS 10 2026.PDF");
            Pdf(todos, Sueldo(Gomez), Sueldo(Rojas), Sueldo(Lopez));
            var r0 = await Recibos.Procesar([todos], null, _ => { }, iniciales: iniciales);
            Assert.Equal((3, 1), (r0.Creados.Count, r0.Combinados.Count));
            var leer = Lee(new() { ["g.jpeg"] = $"CUIL {Gomez.Cuil} 10/2026", ["g de nuevo.jpeg"] = $"CUIL {Gomez.Cuil} 10/2026" });
            var m = new Memoria(Path.Combine(raiz, "m.json"));
            PonerFotos(Firmados(cliente), "g.jpeg");
            var r = await Rev(cliente, 10, leer, m);
            Assert.True(r.Renglones[0].SinFirmar.Count >= 3);
            Assert.Empty(r.ParaMirar);
            await Guardar(r, Clientes.Planear(r, new HashSet<string>()));
            // Ni avisa por la misma hoja mandada otra vez.
            PonerFotos(Firmados(cliente), "g de nuevo.jpeg");
            Assert.Empty((await Rev(cliente, 10, leer, m)).ParaMirar);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Theory] [InlineData(true)] [InlineData(false)]
    public async Task Arr_03c_Separar_guarda_el_aguinaldo_al_lado_del_sueldo(bool iniciales)
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var (sueldos, sac) = (Path.Combine(raiz, "sueldos.pdf"), Path.Combine(raiz, "aguinaldo.pdf"));
            Pdf(sueldos, Sueldo(Gomez), Sueldo(Rojas)); Pdf(sac, Aguinaldo(Gomez), Aguinaldo(Rojas));
            Task<Resultado> Separar(string pdf) => Recibos.Procesar([pdf], null, _ => { }, iniciales: iniciales);
            Assert.Equal(2, (await Separar(sueldos)).Creados.Count);
            var r = await Separar(sac);
            Assert.Equal(["GOMEZ LUCIA 10 2026 (2).pdf", "ROJAS PABLO 10 2026 (2).pdf"], r.Creados.Select(Path.GetFileName).Order());
            Assert.Empty(r.YaEstaban);
            Assert.All(r.Creados, f => Assert.Contains("SAC SEGUNDO SEMESTRE", TextoDe(f)));
            using (var d = PdfDocument.Open(Assert.Single(r.Combinados))) Assert.Equal(4, d.NumberOfPages);
            // Otra vez los mismos dos: ya están, y el combinado no se toca.
            foreach (var pdf in new[] { sueldos, sac })
            {
                r = await Separar(pdf);
                Assert.Equal((0, 2, 0), (r.Creados.Count, r.YaEstaban.Count, r.Combinados.Count));
            }
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact] public async Task Arr_04_lo_que_no_es_un_recibo_no_cuenta()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", false);
            Pdf(Path.Combine(Firmados(cliente), "certificado ART.pdf"), [("CERTIFICADO DE COBERTURA", 40, 800), .. new[] { Gomez, Rojas, Lopez, Ruiz }.Select((e, i) => (e.Cuil, 40.0, 740.0 - i * 12))]);
            Pdf(Path.Combine(Firmados(cliente), "otra bajada.pdf"), Nomina(Gomez));
            PonerFotos(Firmados(cliente), "dni.jpeg", "reposo.jpeg", "firmado.jpeg");
            var r = await Rev(cliente, 10, Lee(new() { ["dni.jpeg"] = $"DOCUMENTO NACIONAL DE IDENTIDAD {Gomez.Cuil}", ["reposo.jpeg"] = $"CERTIFICADO MEDICO {Lopez.Cuil}", ["firmado.jpeg"] = $"CUIL {Rojas.Cuil} 10/2026" }), new Memoria(Path.Combine(raiz, "m.json")));
            Assert.Equal([Firma.Falta, Firma.Firmado, Firma.Falta, Firma.Falta], r.Renglones.Select(x => x.Firma));
            Assert.Equal(4, r.ParaMirar.Count);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact] public async Task Arr_05_lo_que_separa_la_app_sin_iniciales_no_esta_firmado()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var clientes = Clientes26(raiz);
            var perez = Cliente(clientes, "PEREZ JUAN", false);
            var sep = Directory.CreateDirectory(Path.Combine(raiz, "sep")).FullName;
            var r0 = await Recibos.Procesar([Path.Combine(Mes(perez), "PEREZ JUAN RECIBOS 10 2026.PDF")], null, _ => { }, sep, iniciales: false);
            foreach (var f in r0.Creados.Concat(r0.Combinados)) File.Copy(f, Path.Combine(Firmados(perez), "copia " + Path.GetFileName(f)));
            var r = await Rev(perez, 10, Lee([]), new Memoria(Path.Combine(raiz, "m.json")));
            Assert.All(r.Renglones, x => Assert.Equal(Firma.Falta, x.Firma));
            // Un escaneo firmado que se separó con la app sí es el firmado.
            foreach (var f in Directory.GetFiles(Firmados(perez))) File.Delete(f);
            var b = new PdfDocumentBuilder(); var fuente = b.AddStandard14Font(Standard14Font.Helvetica);
            var p = b.AddPage(PageSize.A4); p.AddJpeg(Convert.FromBase64String(Jpeg), new PdfRectangle(0, 0, 595, 842));
            foreach (var (t, x, y) in Recibo(Gomez)) p.AddText(t, 8, new PdfPoint(x, y), fuente);
            var escaneado = Path.Combine(raiz, "escaneado.pdf"); File.WriteAllBytes(escaneado, b.Build());
            r0 = await Recibos.Procesar([escaneado], null, _ => { }, Directory.CreateDirectory(Path.Combine(raiz, "sep2")).FullName, iniciales: false);
            File.Copy(r0.Creados.Single(), Path.Combine(Firmados(perez), "g.pdf"));
            r = await Rev(perez, 10, Lee([]), new Memoria(Path.Combine(raiz, "m2.json")));
            Assert.Equal(Firma.Firmado, r.Renglones[0].Firma);
            // Y la copia con iniciales, por Descargas, no se archiva como firmada.
            var d = Directory.CreateDirectory(Path.Combine(raiz, "Descargas")).FullName;
            b = new PdfDocumentBuilder(); b.DocumentInformation.Keywords = $"{Rojas.Cuil} 10/2026 iniciales";
            fuente = b.AddStandard14Font(Standard14Font.Helvetica); p = b.AddPage(PageSize.A4);
            foreach (var (t, x, y) in Recibo(Rojas)) p.AddText(t, 8, new PdfPoint(x, y), fuente);
            File.WriteAllBytes(Path.Combine(d, "x.pdf"), b.Build());
            var ba = await RevisarBajados(d, clientes, Lee([]), new Memoria(Path.Combine(raiz, "m3.json")));
            Assert.Equal("es la copia con las iniciales del estudio, no el firmado", Assert.Single(ba.SinUbicar).PorQue);
            Assert.Empty(ba.Acomodos);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact] public async Task Arr_06_el_firmado_que_llega_tarde_va_al_lado_de_la_copia_con_iniciales()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", false);
            var sep = Path.Combine(Path.GetDirectoryName(Mes(cliente))!, "PEREZ JUAN SUELDOS SEPTIEMBRE 2026");
            Directory.CreateDirectory(Path.Combine(sep, "SUSS Y SIND"));
            Pdf(Path.Combine(sep, "SUSS Y SIND", "PEREZ JUAN SUSS NOMINA 09 2026.pdf"), DelPeriodo("09/2026", Nomina(Gomez, Rojas)));
            Pdf(Path.Combine(sep, "PEREZ JUAN RECIBOS 09 2026.PDF"), DelPeriodo("09/2026", Recibo(Gomez)), DelPeriodo("09/2026", Recibo(Rojas)));
            var (m9, m10) = (new Memoria(Path.Combine(raiz, "m9.json")), new Memoria(Path.Combine(raiz, "m10.json")));
            var leer = Lee(new() { ["tarde.jpeg"] = $"CUIL {Gomez.Cuil} PERIODO DE PAGO 09/2026" });
            var rs = await Rev(cliente, 9, leer, m9);
            await Guardar(rs, Clientes.Planear(rs, new HashSet<string> { Gomez.Cuil }));
            PonerFotos(Firmados(cliente), "tarde.jpeg");
            var r = await Rev(cliente, 10, leer, m10);
            Assert.Equal(ConMalUbicado.Llevar, Clientes.QueHacer(r, r.OtrosMeses.Single().Hoja.Ruta));
            await Guardar(r, Clientes.Planear(r, new HashSet<string>(), MalUbicados(r)));
            rs = await Rev(cliente, 9, leer, m9);
            Assert.Equal(Firma.Firmado, rs.Renglones[0].Firma);
            // Con el firmado ya en su mes, la misma foto otra vez no se vuelve a llevar.
            PonerFotos(Firmados(cliente), "tarde.jpeg");
            r = await Rev(cliente, 10, leer, new Memoria(Path.Combine(raiz, "m10b.json")));
            Assert.Equal(ConMalUbicado.Quitar, Clientes.QueHacer(r, r.OtrosMeses.Single().Hoja.Ruta));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact] public async Task Arr_07_dos_papeles_distintos_se_guardan_los_dos()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var clientes = Clientes26(raiz);
            var perez = Cliente(clientes, "PEREZ JUAN", false);
            var suss = Path.Combine(Mes(perez), "SUSS Y SIND");
            static (string, double, double)[] Vep(string periodo, string importe, string impreso = "01/12/2026 10:15") => [("VEP Volante Electronico de Pago", 40, 800), ("Tipo de Pago: Empleadores SICOSS - Saldo DJ", 40, 788),
                ($"CUIT: {Empleador}", 40, 776), ($"Periodo: {periodo}", 40, 764), ($"Importe total a pagar: $ {importe}", 40, 740), ($"Impreso {impreso}", 40, 700)];
            static (string, double, double)[] Consulta(string periodo, params Empleado[] es) => [("CONSULTA DE NOMINA", 40, 820), .. DelPeriodo(periodo, Nomina(es))];
            Pdf(Path.Combine(suss, "PEREZ JUAN SUSS VEP 10 2026.pdf"), Vep("2026-10", "3.400.000,00"));
            Pdf(Path.Combine(suss, "PEREZ JUAN SUSS NOMINA 10 2026.pdf"), Consulta("10/2026", Gomez, Rojas, Lopez, Ruiz));
            var nov = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(Mes(perez))!, "PEREZ JUAN SUELDOS NOVIEMBRE 2026")).FullName;
            var d = Directory.CreateDirectory(Path.Combine(raiz, "Descargas")).FullName;
            Pdf(Path.Combine(d, "vep 1.pdf"), Vep("2026-11", "3.500.000,00")); Pdf(Path.Combine(d, "vep 2.pdf"), Vep("2026-11", "180.000,00"));
            Pdf(Path.Combine(d, "vep 1 otra vez.pdf"), Vep("2026-11", "3.500.000,00", "02/12/2026 18:40"));
            Pdf(Path.Combine(d, "nomina 1.pdf"), Consulta("11/2026", Gomez, Rojas)); Pdf(Path.Combine(d, "nomina 2.pdf"), Consulta("11/2026", Lopez, Ruiz));
            var m = new Memoria(Path.Combine(raiz, "m.json"));
            var b = await RevisarBajados(d, clientes, Lee([]), m, 12);
            foreach (var e in Descargas.Planear(b)) await Descargas.Escribir(e, b, Blanca);
            Assert.Equal(["PEREZ JUAN SUSS NOMINA 11 2026 (2).pdf", "PEREZ JUAN SUSS NOMINA 11 2026.pdf", "PEREZ JUAN SUSS VEP 11 2026 (2).pdf", "PEREZ JUAN SUSS VEP 11 2026.pdf"],
                Directory.GetFiles(nov, "*.pdf", SearchOption.AllDirectories).Select(Path.GetFileName).Order(StringComparer.Ordinal));
            var rn = await Rev(perez, 11, Lee([]), new Memoria(Path.Combine(raiz, "m11.json")));
            Assert.Equal(4, rn.Renglones.Count);
            // Otro día se bajan de nuevo un VEP y una nómina (con otra hora de impresión), y un VEP más: solo ese es nuevo.
            foreach (var f in Directory.GetFiles(d)) File.Delete(f);
            Pdf(Path.Combine(d, "vep de nuevo.pdf"), Vep("2026-11", "180.000,00", "09/12/2026 08:05"));
            Pdf(Path.Combine(d, "nomina de nuevo.pdf"), [.. Consulta("11/2026", Lopez, Ruiz), ("09/12/2026 08:06:41", 40, 60)]);
            Pdf(Path.Combine(d, "vep 3.pdf"), Vep("2026-11", "77.000,00"));
            b = await RevisarBajados(d, clientes, Lee([]), m, 12);
            Assert.Equal(["nomina de nuevo.pdf", "vep de nuevo.pdf"], b.Papeles.Where(p => p.EnSuCarpeta).Select(p => Path.GetFileName(p.Original)).Order(StringComparer.Ordinal));
            Assert.Equal("PEREZ JUAN SUSS VEP 11 2026 (3).pdf", Path.GetFileName(b.Papeles.Single(p => !p.EnSuCarpeta).Destino));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact] public async Task Arr_08_dos_que_se_llaman_igual()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var clientes = Clientes26(raiz);
            var perez = Cliente(clientes, "PEREZ JUAN", false);
            var hijo = Rojas with { Nombre = Gomez.Nombre };
            Pdf(Path.Combine(Mes(perez), "SUSS Y SIND", "PEREZ JUAN SUSS NOMINA 10 2026.pdf"), Nomina(Gomez, hijo, Lopez));
            Pdf(Path.Combine(Mes(perez), "PEREZ JUAN RECIBOS 10 2026.PDF"), Recibo(Gomez), Recibo(hijo), Recibo(Lopez));
            var leer = Lee(new() { ["una.jpeg"] = $"CUIL {Gomez.Cuil} 10/2026", ["otra.jpeg"] = $"CUIL {hijo.Cuil} 10/2026", ["l.jpeg"] = $"CUIL {Lopez.Cuil} 10/2026" });
            string[] esperados = [$"GOMEZ LUCIA {Gomez.Cuil} 10 2026.pdf", $"GOMEZ LUCIA {hijo.Cuil} 10 2026.pdf", "LOPEZ ANA 10 2026.pdf"];
            var d = Directory.CreateDirectory(Path.Combine(raiz, "Descargas")).FullName;
            PonerFotos(d, "una.jpeg", "otra.jpeg", "l.jpeg");
            var b = await RevisarBajados(d, clientes, leer, new Memoria(Path.Combine(raiz, "m.json")));
            foreach (var e in Descargas.Planear(b)) await Descargas.Escribir(e, b, Blanca);
            Assert.Equal(esperados.Order(StringComparer.Ordinal), Directory.GetFiles(Firmados(perez)).Select(Path.GetFileName).Order(StringComparer.Ordinal));
            foreach (var f in Directory.GetFiles(Firmados(perez))) File.Delete(f);
            PonerFotos(Firmados(perez), "una.jpeg", "otra.jpeg", "l.jpeg");
            var r = await Rev(perez, 10, leer, new Memoria(Path.Combine(raiz, "m2.json")));
            Assert.Equal(esperados.Order(StringComparer.Ordinal), Clientes.Planear(r, new HashSet<string>()).Where(e => e.Accion == Accion.Corregido).Select(e => Path.GetFileName(e.Ruta)).Order(StringComparer.Ordinal));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact] public async Task Arr_09_si_no_se_pudo_guardar_el_original_se_queda()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var clientes = Clientes26(raiz);
            Cliente(clientes, "PEREZ JUAN", false);
            var d = Directory.CreateDirectory(Path.Combine(raiz, "Descargas")).FullName;
            PonerFotos(d, "gomez.jpeg");
            var b = await RevisarBajados(d, clientes, Lee(new() { ["gomez.jpeg"] = $"CUIL {Gomez.Cuil} 10/2026" }), new Memoria(Path.Combine(raiz, "m.json")));
            var plan = Descargas.Planear(b);
            var destino = plan.Single(p => p.Accion == Accion.ASuMes).Ruta;
            // Otra PC guarda uno con ese nombre entre la revisión y el guardado.
            Directory.CreateDirectory(Path.GetDirectoryName(destino)!); File.WriteAllText(destino, "de otra PC");
            var fallas = 0;
            foreach (var e in plan) try { await Descargas.Escribir(e, b, Blanca); } catch (IOException) { fallas++; }
            Assert.Equal(2, fallas);
            Assert.True(File.Exists(Path.Combine(d, "gomez.jpeg")));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact] public async Task Arr_10_la_nomina_a_medias_no_es_un_mes_bueno()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = Cliente(raiz, "PEREZ JUAN", false);
            Pdf(Path.Combine(Mes(cliente), "SUSS Y SIND", "PEREZ JUAN SUSS NOMINA 10 2026.pdf"), Nomina(Gomez, Rojas with { Cuil = "20-45678901-7" }, Lopez));
            PonerFotos(Firmados(cliente), "g.jpeg", "l.jpeg");
            var r = await Rev(cliente, 10, Lee(new() { ["g.jpeg"] = $"CUIL {Gomez.Cuil} 10/2026", ["l.jpeg"] = $"CUIL {Lopez.Cuil} 10/2026" }), new Memoria(Path.Combine(raiz, "m.json")));
            Assert.Equal(0, r.Faltan);
            Assert.Contains("no pude leer bien el CUIL", Assert.Single(r.ParaMirar));
        }
        finally { Directory.Delete(raiz, true); }
    }

    // No poder abrirla no es lo mismo que no tenerla: el cliente quedaba «sin nómina» y el cartel decía «Todos OK». La de otro mes sí es no tenerla.
    [Fact] public async Task Arr_10b_la_nomina_que_no_se_puede_abrir()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cliente = OtroCliente(raiz, "PEREZ JUAN", Gomez);
            var ruta = Path.Combine(Mes(cliente), "SUSS Y SIND", "PEREZ JUAN SUSS NOMINA 10 2026.pdf");
            Task<Revision> Ahora() => Rev(cliente, 10, Lee([]), new Memoria(Path.Combine(raiz, "m.json")));
            using (new FileStream(ruta, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.Equal("nómina: PEREZ JUAN SUSS NOMINA 10 2026.pdf: está abierto en otro programa o en otra PC", Assert.Single((await Ahora()).ParaMirar));
            // El motivo se lee en castellano: lo tiene que entender quien va a bajarla de nuevo.
            File.WriteAllText(ruta, "%PDF-1.4 cortado");
            Assert.Equal("nómina: PEREZ JUAN SUSS NOMINA 10 2026.pdf: el PDF está dañado o a medio copiar", Assert.Single((await Ahora()).ParaMirar));
            Pdf(ruta, DelPeriodo("09/2026", Nomina(Gomez)));
            var r = await Ahora();
            Assert.Null(r.Nomina);
            Assert.Empty(r.ParaMirar);
            Assert.Contains("es la nómina de 09/2026", Assert.Single(r.Avisos));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact] public async Task Arr_11_la_revision_de_Separar()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var (rec, n1, n2) = (Path.Combine(raiz, "recibos.pdf"), Path.Combine(raiz, "nomina 1.pdf"), Path.Combine(raiz, "nomina 2.pdf"));
            Pdf(rec, Recibo(Lopez), Recibo(Ruiz)); Pdf(n1, Nomina(Gomez, Rojas)); Pdf(n2, Nomina(Lopez, Ruiz));
            var res = await Recibos.Procesar([rec, n1, n2], null, _ => { }, iniciales: false);
            var carpetas = new[] { raiz }.Concat(Directory.GetDirectories(raiz)).ToList();
            Assert.Equal(2, Recibos.Revisar(Recibos.Ultima(res.Nominas), carpetas).Count(x => x.Recibo is null));
            var otra = Path.Combine(Directory.CreateDirectory(Path.Combine(raiz, "otro")).FullName, "nomina.pdf");
            Pdf(otra, Nomina(Lopez).Select(x => x.Item1 == Empleador ? ("30-70000000-8", x.Item2, x.Item3) : x).ToArray());
            Assert.Null(Recibos.Revisar((await Recibos.LeerNominaPdf(otra, null, _ => { }))!, carpetas)[0].Recibo);
            var sola = Path.Combine(Directory.CreateDirectory(Path.Combine(raiz, "sola")).FullName, "nomina.pdf");
            Pdf(sola, Nomina(Gomez));
            Assert.Null(Recibos.Revisar((await Recibos.LeerNominaPdf(sola, null, _ => { }))!, [Path.GetDirectoryName(sola)!])[0].Recibo);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact] public async Task Arr_12_un_archivo_tomado_no_frena_a_los_demas()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var clientes = Clientes26(raiz);
            var perez = Cliente(clientes, "PEREZ JUAN", false);
            var o = Path.Combine(Mes(perez), "PEREZ JUAN RECIBOS 10 2026.PDF"); File.Copy(o, Path.Combine(Firmados(perez), "x.pdf"));
            using (new FileStream(o, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) await Rev(perez, 10, Lee([]), new Memoria(Path.Combine(raiz, "m.json")));
            var d = Directory.CreateDirectory(Path.Combine(raiz, "Descargas")).FullName;
            Escaneo(Path.Combine(d, "gomez.pdf"), $"CUIL {Gomez.Cuil} PERIODO DE PAGO 10/2026");
            var tomado = Path.Combine(Firmados(perez), "otro nombre.pdf"); File.Copy(Path.Combine(d, "gomez.pdf"), tomado); PonerFotos(d, "rojas.jpeg");
            using (new FileStream(tomado, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.Equal(2, (await RevisarBajados(d, clientes, Lee(new() { ["rojas.jpeg"] = $"CUIL {Rojas.Cuil} 10/2026" }), new Memoria(Path.Combine(raiz, "m2.json")))).Acomodos.Count);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Theory] [InlineData("39/11/2026")] [InlineData("10/00/2026")] [InlineData("09/19/2026")]
    public async Task Arr_13_una_fecha_que_no_existe_no_frena_la_carpeta(string fecha)
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var clientes = Clientes26(raiz);
            Cliente(clientes, "PEREZ JUAN", false);
            var d = Directory.CreateDirectory(Path.Combine(raiz, "Descargas")).FullName;
            Pdf(Path.Combine(d, "art.pdf"), Constancia(Empleador, fecha, "FED. PATRONAL", "3.069")); PonerFotos(d, "gomez.jpeg");
            var b = await RevisarBajados(d, clientes, Lee(new() { ["gomez.jpeg"] = $"CUIL {Gomez.Cuil} 10/2026" }), new Memoria(Path.Combine(raiz, "m.json")), 12);
            Assert.Single(b.Acomodos);
            Assert.Equal("es una constancia de la ART, y no se lee su período", Assert.Single(b.SinUbicar).PorQue);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact] public async Task Arr_14_un_PDF_danado_o_un_nombre_con_coma_no_frenan_la_tanda()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var (a, z) = (Path.Combine(raiz, "A.pdf"), Path.Combine(raiz, "Z.pdf"));
            var sinComa = Recibo(Gomez).Select(x => x.Item1 == "GOMEZ, LUCIA" ? ("GOMEZ LUCIA", x.Item2, x.Item3) : x).ToArray();
            Pdf(a, Recibo(Gomez), sinComa, Recibo(Lopez)); File.WriteAllText(z, "no soy un pdf");
            var avisos = new List<string>();
            var r = await Recibos.Procesar([z, a], null, avisos.Add, iniciales: false);
            Assert.Equal(["GOMEZ LUCIA 10 2026.pdf", "LOPEZ ANA 10 2026.pdf"], r.Creados.Select(Path.GetFileName).Order());
            Assert.StartsWith("⚠ Z.pdf: no lo pude abrir", Assert.Single(avisos, x => x.StartsWith('⚠')));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact] public void Arr_15_la_hoja_se_dibuja_del_disco()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var carpeta = Directory.CreateDirectory(Path.Combine(raiz, "MUÑOZ ÁNGEL · LIQUIDACIÓN")).FullName;
            var (recibo, pesado) = (Path.Combine(carpeta, "señal.pdf"), Path.Combine(carpeta, "pesado.pdf"));
            Pdf(recibo, Recibo(Gomez));
            var enMemoria = Pdfium.Dibujar(File.ReadAllBytes(recibo), 0, 100, 1000).Pixeles;
            Assert.Equal(enMemoria, Pdfium.Dibujar(recibo, 0, 100, 1000).Pixeles);
            // Con una foto de 40 MB: si PDFium no abriera esa ruta (tiene acentos), se leería entera y se vería en la memoria pedida.
            var b = new PdfDocumentBuilder();
            b.AddPage(PageSize.A4).AddJpeg([.. Convert.FromBase64String(Jpeg), .. new byte[40 << 20]], new PdfRectangle(0, 0, 595, 842));
            File.WriteAllBytes(pesado, b.Build());
            Assert.True(new FileInfo(pesado).Length > 40 << 20);
            var antes = GC.GetAllocatedBytesForCurrentThread();
            Pdfium.Dibujar(pesado, 0, 100, 1000);
            Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - antes, 0, 20 << 20);
            // Una ruta más larga que las que abre PDFium se lee en la memoria, como antes.
            var larga = Path.Combine(Directory.CreateDirectory(Path.Combine(carpeta, new string('x', 120), new string('y', 120))).FullName, "largo.pdf");
            File.Copy(recibo, larga);
            Assert.Equal(enMemoria, Pdfium.Dibujar(larga, 0, 100, 1000).Pixeles);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact] public async Task Arr_16_una_falla_del_momento_se_prueba_de_nuevo()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var cl = Cliente(raiz, "PEREZ JUAN", false); PonerFotos(Firmados(cl), "borrosa.jpeg");
            var m = new Memoria(Path.Combine(raiz, "m.json")); var leer = Lee(new() { ["borrosa.jpeg"] = "NO SE LEE" });
            var r = await Rev(cl, 10, leer, m);
            await Clientes.Profundizar(r, (_, _, _) => throw new OutOfMemoryException(), m, _ => { }, CancellationToken.None);
            Assert.Single(Clientes.Dificiles(await Rev(cl, 10, leer, m)));
            await Clientes.Profundizar(r, (_, _, _) => throw new InvalidDataException(), m, _ => { }, CancellationToken.None);
            Assert.Empty(Clientes.Dificiles(await Rev(cl, 10, leer, m)));
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Fact] public async Task Arr_17_con_la_nomina_recien_guardada_ubica_a_su_gente()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var clientes = Clientes26(raiz);
            var perez = Cliente(clientes, "PEREZ JUAN", false);
            var nov = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(Mes(perez))!, "PEREZ JUAN SUELDOS NOVIEMBRE 2026")).FullName;
            var d = Directory.CreateDirectory(Path.Combine(raiz, "Descargas")).FullName;
            Pdf(Path.Combine(Mes(perez), "SUSS Y SIND", "PEREZ JUAN SUSS NOMINA 10 2026.pdf"), [("CONSULTA DE NOMINA", 40, 820), .. Nomina(Gomez)]);
            Pdf(Path.Combine(d, "nomina.pdf"), [("CONSULTA DE NOMINA", 40, 820), .. DelPeriodo("11/2026", Nomina(Gomez))]);
            PonerFotos(d, "gomez.jpeg");
            var (m, leer) = (new Memoria(Path.Combine(raiz, "m.json")), Lee(new() { ["gomez.jpeg"] = $"CUIL {Gomez.Cuil} 11/2026" }));
            var b = await RevisarBajados(d, clientes, leer, m, 12);
            Assert.Empty(b.Acomodos);
            foreach (var e in Descargas.Planear(b)) await Descargas.Escribir(e, b, Blanca);
            Assert.Single((await RevisarBajados(d, clientes, leer, m, 12)).Acomodos);
        }
        finally { Directory.Delete(raiz, true); }
    }

    [Theory] [InlineData("PEREZ, JUAN CARLOS", "P.J.C.")] [InlineData("D'ANGELO, MARIA", "D.M.")] [InlineData("VEGA-LOPEZ, ANA", "V.A.")] [InlineData("PEREZ, JUAN (H)", "P.J.")]
    public void Arr_18_iniciales(string nombre, string iniciales) => Assert.Equal(iniciales, Recibos.Iniciales(nombre));

    [Fact] public void Arr_19_el_programa_nunca_queda_sin_su_exe()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var (exe, nuevo) = (Path.Combine(raiz, "app.exe"), Path.Combine(raiz, "app.exe.nuevo"));
            File.WriteAllText(exe, "uno"); File.WriteAllText(nuevo, "dos");
            Actualizador.Cambiar(exe, nuevo);
            Assert.Equal(("dos", "uno", false), (File.ReadAllText(exe), File.ReadAllText(exe + ".old"), File.Exists(nuevo)));
            Assert.ThrowsAny<IOException>(() => Actualizador.Cambiar(exe, nuevo)); // el nuevo ya no está
            Assert.Equal("dos", File.ReadAllText(exe));
        }
        finally { Directory.Delete(raiz, true); }
    }

    // Aparte y sin meter en la prueba: si no, el compilador deja viva la vista previa hasta el final.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static WeakReference Animado()
    {
        var vistaPrevia = new byte[5_500_000];
        Resorte.Animar((new object(), "alto"), 1, _ => GC.KeepAlive(vistaPrevia), desde: 0);
        for (var i = 0; i < 3000; i++) Resorte.Paso(1 / 60.0);
        return new WeakReference(vistaPrevia);
    }

    [Fact] public void Arr_20_lo_que_se_descarta_se_suelta()
    {
        var queda = Animado();
        for (var i = 0; i < 3; i++) { GC.Collect(2, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); }
        Assert.False(queda.IsAlive);
        // Y lo que sigue en pantalla sigue desde donde estaba.
        var (boton, x) = (new object(), -1.0);
        Resorte.Animar((boton, "x"), 10, v => x = v, desde: 0);
        for (var i = 0; i < 300; i++) Resorte.Paso(1 / 60.0);
        GC.Collect();
        Resorte.Animar((boton, "x"), 20, v => x = v);
        Resorte.Paso(1 / 60.0);
        Assert.InRange(x, 10, 12);
        GC.KeepAlive(boton);
    }

    // Vacía y sin leer se veían iguales: la ventana escondía al cliente y el cartel decía «Todos OK».
    [Fact] public async Task Arr_21_la_carpeta_que_no_se_puede_leer_no_esta_vacia()
    {
        var raiz = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Task<Revision> Ahora(string cliente) => Rev(cliente, 10, Lee([]), new Memoria(Path.Combine(raiz, "m.json")));
            var perez = OtroCliente(raiz, "PEREZ JUAN", Gomez);
            var mes = Mes(perez);
            Directory.Delete(mes, true);
            // ponytail-keep: una carpeta que lleva a sí misma no la puede recorrer nadie. Negarle el permiso no sirve: por SSH, con una cuenta
            // de administrador, Windows la deja leer igual y la prueba fallaba con el arreglo puesto.
            Process.Start(new ProcessStartInfo("cmd", $"/c mklink /J \"{mes}\" \"{mes}\"") { CreateNoWindow = true })!.WaitForExit();
            Assert.StartsWith("no lo pude leer: ", Assert.Single((await Ahora(perez)).ParaMirar));
            Directory.Delete(mes);
            OtroCliente(raiz, "PEREZ JUAN", Gomez);
            var r = await Ahora(perez);
            Assert.NotNull(r.Nomina);
            Assert.Empty(r.ParaMirar); // cuando vuelve, se olvida
            // Y la carpeta misma del cliente: acá, un archivo en su lugar.
            var otro = Path.Combine(raiz, "OTRO");
            File.WriteAllText(otro, "");
            Assert.StartsWith("no lo pude leer: ", Assert.Single((await Ahora(otro)).ParaMirar));
        }
        finally { Directory.Delete(raiz, true); }
    }
}
