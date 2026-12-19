using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using RapidOcrNet;
using SkiaSharp;

// El OCR de los firmados: RapidOcrNet con los modelos PP-OCRv6 small de PaddleOCR, sobre ONNX Runtime. Con las fotos y
// los escaneos reales de octubre y las dos pasadas, encuentra a la persona por el CUIL en 187 de 201 hojas; el v5 mobile
// que usaba antes, en 182, y el OCR de Windows, en 88. El medium se descartó: pesa 132 MB y tarda unas cinco veces más
// por pasada. Dos lecturas: la rápida, una pasada para todas las hojas, y a fondo, al final, solo para las que no
// trajeron a nadie de la nómina. La rápida empieza por una pasada liviana, con los modelos tiny de la misma familia.
static class Lector
{
    // El clasificador viene en el paquete (es el de v5: v6 no trae uno propio); los demás, en app/modelos.
    const string Det = "PP-OCRv6_det_small.onnx", Cls = "ch_PP-LCNet_x0_25_textline_ori_cls_mobile.onnx",
        Rec = "PP-OCRv6_rec_small.onnx", Dic = "ppocrv6_dict.txt",
        DetLiviano = "PP-OCRv6_det_tiny.onnx", RecLiviano = "PP-OCRv6_rec_tiny.onnx", DicLiviano = "ppocrv6_tiny_dict.txt";

    // Las opciones de v6 y no las Default del paquete, que achican la hoja a 1024 puntos y le agregan un borde: están
    // hechas para v5. Con estas, la hoja llega al detector de hasta 2000 puntos de lado largo; la ampliada, de 3200.
    static readonly RapidOcrOptions Normal = RapidOcrOptions.PPOCRv6;
    static readonly RapidOcrOptions Ampliado = RapidOcrOptions.PPOCRv6 with { MaxSideLen = 3200 };

    /// <summary>La lectura rápida y la lectura a fondo. null si los modelos no se pudieron preparar.</summary>
    public static (LeerImagen Rapido, LeerImagen AFondo)? Crear()
    {
        if (Modelos() is not { } carpeta) return null;
        string En(string nombre) => Path.Combine(carpeta, nombre);
        // El conjunto de v6 y no las rutas sueltas: trae la normalización del detector de v6, que no es la de v5.
        var motores = (Libres: new ConcurrentBag<RapidOcr>(), Modelos: RapidOcrModelSet.PPOCRv6Small with
            { DetModelPath = En(Det), ClsModelPath = En(Cls), RecModelPath = En(Rec), KeysPath = En(Dic) });
        var livianos = (Libres: new ConcurrentBag<RapidOcr>(), Modelos: RapidOcrModelSet.PPOCRv6Tiny with
            { DetModelPath = En(DetLiviano), ClsModelPath = En(Cls), RecModelPath = En(RecLiviano), KeysPath = En(DicLiviano) });
        static T Con<T>((ConcurrentBag<RapidOcr> Libres, RapidOcrModelSet Modelos) de, Func<RapidOcr, T> usar)
        {
            if (!de.Libres.TryTake(out var motor))
            {
                motor = new RapidOcr();
                // Un hilo por motor: la revisión ya lee un archivo por núcleo.
                var opciones = RapidOcr.GetDefaultSessionOptions(1);
                // ponytail-keep: sin la reserva de memoria de ONNX. Con ella, cada motor se quedaba con su pico para
                // siempre: con la app quieta, Windows seguía guardando 2,2 GB comprimidos suyos en la VM de 4 GB, y
                // las pruebas que corrían al lado fallaban. Sin ella, cada lectura devuelve lo suyo al terminar.
                opciones.EnableCpuMemArena = false;
                motor.InitModels(de.Modelos, opciones);
            }
            try { return usar(motor); }
            finally { de.Libres.Add(motor); }
        }
        return (async (ruta, hoja, alcanza) =>
        {
            var (px, ancho, alto) = await WindowsOcr.Cargar(ruta, hoja, 3000);
            // Primero la pasada liviana: los modelos tiny leen la hoja en un tercio del tiempo (en la PC del estudio, el
            // 18/12/2026, 8 s contra 26) y en las hojas fáciles traen lo mismo. Quien pide la lectura dice si con ese
            // texto alcanza; si no, la hoja se lee como siempre.
            // ponytail-keep: nunca en una hoja de costado. Con la regla de Clientes sola, de las 218 hojas con OCR de
            // noviembre del estudio alcanzó en 171, y en una traía a una persona de menos: una foto de costado con dos
            // recibos, donde la liviana leyó el CUIL de uno y del otro ni el nombre, así que no iba a la lectura a
            // fondo, que es la que la gira y encuentra al segundo. De costado se lee peor, y más con los tiny.
            // shortcut: las de costado (32 de las 214 de octubre) no aprovechan la liviana; girarlas y leerlas de
            // nuevo con los tiny las recuperaría, pero no está medido.
            if (alcanza != Clientes.SinLiviana && Con(livianos, m => Leer(m, px, ancho, alto, Normal, liviano: true)) is var l
                && !DeCostado(l) && alcanza(l.StrRes))
                return new Lectura(l.StrRes, Ocr: true, Angulo: Inclinacion(l));
            // Una pasada, derecha: el clasificador del motor ya da vuelta los renglones que vienen cabeza abajo.
            var r = Con(motores, m => Leer(m, px, ancho, alto, Normal));
            return new Lectura(r.StrRes, Ocr: true, Angulo: Inclinacion(r));
        }, async (ruta, hoja, buscado) =>
        {
            var (px, ancho, alto) = await WindowsOcr.Cargar(ruta, hoja, 3000);
            return Con(motores, m => AFondo(m, px, ancho, alto, buscado));
        });
    }

    // Lo que la pasada rápida no leyó. Primero, si el texto está de costado; después más ampliación, contraste y la
    // franja de arriba (ahí tiene el CUIL el recibo) ampliada. La primera que trae a alguien de la nómina gana; si
    // ninguna, queda la que más leyó, marcada para no volver a intentar.
    static Lectura AFondo(RapidOcr motor, byte[] px, int ancho, int alto, Func<string, bool> buscado)
    {
        var derecha = Leer(motor, px, ancho, alto, Normal);
        var mejor = new Lectura(derecha.StrRes, Ocr: true, Angulo: Inclinacion(derecha), AFondo: true);
        if (buscado(mejor.Texto)) return mejor;
        foreach (var giro in DeCostado(derecha) ? new[] { 90, 270 } : [0])
        {
            var (g, w, h) = Retoque.Girar(px, ancho, alto, giro);
            var (arriba, aw, ah) = Retoque.Ajustar(Franja(g, w, h, 0.45), w, (int)(h * 0.45), 3000, agrandar: true);
            var intentos = new List<Func<OcrResult>>();
            if (giro != 0) intentos.Add(() => Leer(motor, g, w, h, Normal));
            intentos.Add(() => Leer(motor, g, w, h, Ampliado));
            intentos.Add(() => Leer(motor, Retoque.Contraste(g), w, h, Ampliado));
            intentos.Add(() => Leer(motor, Retoque.Contraste(arriba), aw, ah, Ampliado));
            foreach (var intento in intentos)
            {
                var r = intento();
                var l = new Lectura(r.StrRes, Ocr: true, Giro: giro, Angulo: Inclinacion(r), AFondo: true);
                if (buscado(l.Texto)) return l with { Angulo = giro == 0 ? mejor.Angulo : l.Angulo };
                if (l.Texto.Length > mejor.Texto.Length) mejor = l;
            }
        }
        return mejor;
    }

    // Lo que ya se leyó con la app abierta, de los mismos puntos, con los mismos modelos y con el mismo tamaño para el
    // detector, no se lee otra vez: da lo mismo, sea cual sea el motivo de la segunda lectura. En la PC del estudio
    // (18/12/2026) una foto de WhatsApp tardaba 34 s por pasada, y la lectura a fondo repetía dos iguales a la rápida:
    // la «derecha» y la «ampliada», que a una foto de 1200x1600 no la amplía.
    // shortcut: no se vacía; son unos KB por hoja leída. Si una sesión de miles de hojas lo hace notar, ponerle tope.
    static readonly ConcurrentDictionary<(string Puntos, int Ancho, int Lado, bool Liviano), OcrResult> Leidas = new();

    // «liviano»: si el motor es el de los modelos tiny. Va en la clave: la lectura a fondo empieza por la misma pasada
    // que la rápida, y sin esto le devolvería la liviana a una hoja que justamente necesita la otra.
    static OcrResult Leer(RapidOcr motor, byte[] px, int ancho, int alto, RapidOcrOptions opciones, bool liviano = false)
    {
        var clave = (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(px)), ancho, LadoQueLlega(ancho, alto, opciones), liviano);
        if (Leidas.TryGetValue(clave, out var leida)) return leida;
        using var bmp = new SKBitmap(new SKImageInfo(ancho, alto, SKColorType.Bgra8888, SKAlphaType.Opaque));
        Marshal.Copy(px, 0, bmp.GetPixels(), px.Length);
        return Leidas[clave] = motor.Detect(bmp, opciones, CancellationToken.None);
    }

    // El lado largo con que la hoja llega al detector, que es lo único que cambia entre la lectura normal y la ampliada.
    // El motor primero agranda la hoja si su lado corto no llega a LimitSideLen, y después la achica si el largo pasa de
    // MaxSideLen: la que no pasa del límite normal llega igual con cualquiera de los dos.
    internal static int LadoQueLlega(int ancho, int alto, RapidOcrOptions opciones)
    {
        var largo = Math.Max(ancho, alto) * Math.Max(1.0, (double)opciones.LimitSideLen / Math.Min(ancho, alto));
        return largo <= Normal.MaxSideLen ? Normal.MaxSideLen : opciones.MaxSideLen;
    }

    // Una hoja de costado da renglones más altos que anchos (el detector los encuentra igual, parados).
    static bool DeCostado(OcrResult r)
    {
        int parados = 0, acostados = 0;
        foreach (var b in r.TextBlocks.Where(b => b.BoxPoints.Length == 4))
        {
            double ancho = Distancia(b.BoxPoints[0], b.BoxPoints[1]), alto = Distancia(b.BoxPoints[1], b.BoxPoints[2]);
            if (alto > ancho * 1.5) parados++;
            else if (ancho > alto * 1.5) acostados++;
        }
        return parados > acostados;
    }

    // La inclinación de la hoja: la mediana de la de los renglones largos, en sentido horario (como la daba el OCR de
    // Windows: Corregir la endereza al revés).
    static double Inclinacion(OcrResult r)
    {
        var angulos = r.TextBlocks.Where(b => b.BoxPoints.Length == 4 && Distancia(b.BoxPoints[0], b.BoxPoints[1]) > 3 * Distancia(b.BoxPoints[1], b.BoxPoints[2]))
            .Select(b => Math.Atan2(b.BoxPoints[1].Y - b.BoxPoints[0].Y, b.BoxPoints[1].X - b.BoxPoints[0].X) * 180 / Math.PI)
            .Where(a => Math.Abs(a) < 10).Order().ToList();
        return angulos.Count == 0 ? 0 : angulos[angulos.Count / 2];
    }

    static double Distancia(SKPointI a, SKPointI b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    static byte[] Franja(byte[] px, int ancho, int alto, double hasta)
    {
        var filas = (int)(alto * hasta);
        var salida = new byte[ancho * filas * 4];
        Buffer.BlockCopy(px, 0, salida, 0, salida.Length);
        return salida;
    }

    // Los modelos viajan adentro del .exe y se sacan una vez a la carpeta de la app: el motor los abre por ruta.
    static string? Modelos()
    {
        try
        {
            var carpeta = Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Organizador de Recibos", "modelos", "v6")).FullName;
            foreach (var nombre in new[] { Det, Cls, Rec, Dic, DetLiviano, RecLiviano, DicLiviano })
            {
                using var recurso = typeof(Lector).Assembly.GetManifestResourceStream("modelos/" + nombre) ?? throw new FileNotFoundException(nombre);
                var destino = Path.Combine(carpeta, nombre);
                if (File.Exists(destino) && new FileInfo(destino).Length == recurso.Length) continue;
                using var archivo = File.Create(destino);
                recurso.CopyTo(archivo);
            }
            return carpeta;
        }
        catch
        {
            return null; // sin los modelos, las fotos y los escaneos quedan sin leer, y se avisa (ver RevisarClientes)
        }
    }
}
