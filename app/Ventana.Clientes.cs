using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Formas = System.Windows.Shapes;

// La revisión de todos los clientes de un mes: un renglón por cliente que se resuelve a medida que se lee, y lo
// que haya que guardar en la carpeta de los clientes, siempre con un segundo clic.
public partial class Ventana
{
    static readonly string RaizFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName, "raiz.txt");
    static readonly string SinInicialesFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppName, "sin iniciales");
    // Una memoria por mes: con una sola para todo, el archivo crecía sin fin (cada mes sumaba el texto de todos sus PDF)
    // y se reescribía entero después de cada cliente. El número cambia cuando lo guardado antes ya no sirve: 3 fue
    // PP-OCRv6, y desde el 4 cada recibo guarda también cómo nombra al empleador.
    static string MemoriaFile(int mes, int anio) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName, $"lecturas-4-{anio}-{mes:00}.json");
    // La de la versión 1.1.0, una sola para todos los meses: de ahí salen, la primera vez, las lecturas de cada mes.
    static readonly string MemoriaAnterior = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName, "lecturas-3.json");
    // Rojo: falta el recibo. Amarillo (el de la carpeta del ícono, con la marca oscura para que se lea): está el recibo
    // y falta la firma. Azul: todavía se está leyendo. Violeta: lo firmó el estudio con las iniciales.
    // Naranja: los recibos de otro mes que llegaron entre los firmados (el naranja de Fluent, con su fondo apenas teñido).
    static readonly SolidColorBrush Amarillo = new(Color.FromRgb(0xEB, 0xB4, 0x1C)), TintaOscura = new(Color.FromRgb(0x3D, 0x2C, 0x00)),
        Azul = new(Color.FromRgb(0x2B, 0x6C, 0xB0)), Violeta = new(Color.FromRgb(0x87, 0x64, 0xB8)),
        Naranja = new(Color.FromRgb(0xCA, 0x50, 0x10)), FondoNaranja = new(Color.FromArgb(0x1F, 0xCA, 0x50, 0x10));
    const string Reloj = "\uE823", Pregunta = "\uE897", Raya = "\uE738", Lapiz = "\uE70F", Disquete = "\uE74E", Portapapeles = "\uE77F";
    const double AltoRenglon = 38;

    // Las tres pestañas. Clientes y Descargas comparten la vista ancha (la lista y el panel de la derecha).
    enum Vista { Separar, Clientes, Descargas }
    Vista vista;
    bool enClientes => vista != Vista.Separar; // la vista ancha, con cualquiera de sus dos páginas
    bool clientesVistos, guardando, planeando;
    FilaCliente? leyendo; // el que se está leyendo por primera vez
    TextBlock? progresoCliente; // en su panel, por dónde va
    string tecleado = ""; // lo que se escribió para saltar a un cliente
    DateTime ultimaTecla;
    // Lo que muestra el panel de la derecha, y el cliente elegido cuando muestra uno.
    enum Muestra { Nada, Cliente, Guardar, Planilla }
    Muestra muestra;
    FilaCliente? elegida;
    int mesElegido, anioElegido, generacionClientes, esperaMes, faltanClientes;
    CancellationTokenSource? corteClientes;
    TextBlock? mesActual;
    Memoria? memoria;
    (int Mes, int Anio) memoriaDe; // el mes de esa memoria
    LeerImagen? lector, lectorAFondo; // la lectura rápida, para todo, y a fondo, para las hojas difíciles
    // Con el OCR va la huella de cada imagen: la misma foto en dos archivos se lee una sola vez.
    SacarHuella? Huella => lector is null ? null : WindowsOcr.Huella;
    string? raizElegida, raizActual;
    readonly Dictionary<string, FilaCliente> porCliente = new(StringComparer.OrdinalIgnoreCase);
    // «carpeta del cliente|CUIL» de los que el usuario eligió para estamparles las iniciales. Nada viene marcado.
    readonly HashSet<string> elegidos = [];
    // Los archivos de los firmados con recibos de otro mes que el usuario eligió llevar a su mes o quitar. Tampoco viene marcado.
    readonly HashSet<string> malUbicados = new(StringComparer.OrdinalIgnoreCase);
    // El renglón de cada archivo mal ubicado, por su ruta: ahí acusa recibo al pasar aparte.
    readonly Dictionary<string, (TextBlock Marca, TextBlock Texto)> lineasOtroMes = new(StringComparer.OrdinalIgnoreCase);
    // Los clientes ocultos del mes, por el nombre de su carpeta: no se leen ni cuentan. Van en un archivo por mes, al lado
    // de la memoria de lecturas pero aparte: esa se borra para releer todo con el OCR, y la lista no se tiene que ir con ella.
    readonly HashSet<string> ocultos = new(StringComparer.OrdinalIgnoreCase);
    // Los que no tienen carpeta del mes se ocultan solos, por su ruta y sin guardarlo: casi todos son clientes cuyos sueldos
    // no lleva el estudio, con la estructura copiada de otro. Si la carpeta aparece, la próxima revisión ya los muestra.
    readonly HashSet<string> sinCarpeta = new(StringComparer.OrdinalIgnoreCase);
    // Los que no tienen firmados ni en el mes ni en el anterior también se ocultan solos, por su ruta: el estudio les liquida
    // los sueldos pero no les junta las firmas. Apenas mandan uno, se ven. Su ojo los muestra igual en el mes (mostrados,
    // por el nombre: van al archivo de los ocultos con un «+» adelante), para el último recurso de las iniciales.
    readonly HashSet<string> sinFirmas = new(StringComparer.OrdinalIgnoreCase), mostrados = new(StringComparer.OrdinalIgnoreCase);
    bool viendoOjos, resumenListo; // el ojo de la barra está abierto; la primera pasada terminó y hay resumen del mes
    // Los que la primera pasada todavía no leyó: si se vuelve a mostrar uno de esos, lo lee ella cuando le toque.
    readonly HashSet<string> porRevisar = new(StringComparer.OrdinalIgnoreCase);
    // Un cliente a la vez: el que lee la revisión y el oculto que se vuelve a mostrar no se leen juntos.
    readonly SemaphoreSlim turnoLectura = new(1);
    const string GlifoOjo = "\uE890";
    static string OcultosFile(int mes, int anio) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName, $"ocultos-{anio}-{mes:00}.txt");
    bool EsOculto(FilaCliente f) => ocultos.Contains(f.Nombre) || sinCarpeta.Contains(f.Ruta) || sinFirmas.Contains(f.Ruta) && !mostrados.Contains(f.Nombre);
    bool SeVe(FilaCliente f) => viendoOjos || !EsOculto(f); // con el ojo de la barra abierto se ven todos
    // Lo que se guarda: el de todos los clientes (el botón de abajo) y el del cliente elegido (su panel).
    List<(FilaCliente Fila, Escritura E, TextBlock Marca, TextBlock Texto)> plan = [], planCliente = [];
    StackPanel? paraGuardar; // la sección «Para guardar» del cliente que muestra el panel
    int turnoPlanCliente;
    // El renglón de cada recibo del panel, por su clave (ver Renglon): ahí van los íconos de lo que se le va a guardar.
    readonly Dictionary<string, Ranura> ranuras = new();
    // El ícono «se guarda derecho» de cada uno: al recalcular el plan (por tildar iniciales) se reusa y no vuelve a entrar.
    readonly Dictionary<string, (FrameworkElement Caja, TextBlock Glifo)> iconosPlan = new();

    sealed record Ranura(StackPanel Acciones, TextBlock Debajo, Border Despliegue, string Nombre, TextBlock? Lupa, CheckBox? Casilla);
    // ponytail-keep: la columna de la derecha de los renglones de empleados mide lo mismo en todos (SharedSizeGroup,
    // con panelLista como alcance). Si cada renglón midiera la suya, el ícono de «se guarda derecho» quedaba contra el
    // borde y las casillas de «Firmar iniciales», más adentro: no se alineaban. Así arrancan todos en la misma línea.
    const string Derecha = "Derecha";

    sealed class FilaCliente
    {
        public required string Ruta;
        public string Nombre => Path.GetFileName(Ruta);
        public required Grid El;
        public required Border OjoCaja; // a la izquierda del círculo: ancho 0 hasta que se abre el ojo de la barra
        public required Button Ojo;
        public required Formas.Line OjoRaya; // la raya del ojo cerrado
        public required ScaleTransform OjoEscala;
        public required Border Tarjeta;
        public required Button Boton;
        public required Formas.Ellipse Disco;
        public required TextBlock Marca, Detalle, Chevron;
        public required ScaleTransform MarcaEscala;
        public required FrameworkElement Ruedita;
        public required RotateTransform RueditaGiro;
        public int Dificiles; // hojas difíciles que todavía no se leyeron a fondo
        public int PorLeer; // fotos y hojas escaneadas que esperan su turno con el OCR: hasta entonces no hay revisión
        public required TranslateTransform Corrida, ChevronCorrida;
        public required int Orden;
        public Revision? Revision;
        public int Grupo = 9; // todavía sin leer: al final
    }

    // Desde el constructor, después de InitializeComponent.
    void IniciarClientes()
    {
        // Lo habitual es revisar el mes que se acaba de liquidar.
        var antes = DateTime.Today.AddMonths(-1);
        (mesElegido, anioElegido) = (antes.Month, antes.Year);
        mesActual = NuevoMes(TextoMes());
        mesMarco.Children.Add(mesActual);

        verSeparar.Click += (_, _) => CambiarVista(Vista.Separar);
        verClientes.Click += (_, _) => CambiarVista(Vista.Clientes);
        verDescargas.Click += (_, _) => CambiarVista(Vista.Descargas);
        mesAntes.Click += (_, _) => CambiarMes(-1);
        mesDespues.Click += (_, _) => CambiarMes(1);
        // Un solo botón para traer lo nuevo: relee las carpetas y después busca si hay una versión nueva del programa.
        // Después y no a la vez, para que la descarga no le saque red a la lectura de Z:.
        reRevisar.ToolTip = $"Revisar de nuevo · versión {Actualizador.Actual}";
        reRevisar.Click += async (_, _) =>
        {
            if (guardando) return; // la lista que se está guardando es la de esta revisión
            // La flecha da una vuelta: dice «de nuevo».
            Resorte.Animar((reRevisarGiro, "giro"), Math.Round(reRevisarGiro.Angle / 360) * 360 + 360, v => reRevisarGiro.Angle = v, rigidez: 140, rebote: 0.1);
            var antes = generacionClientes;
            await RevisarClientes(0);
            // Si mientras tanto empezó otra revisión (cambió el mes), la búsqueda queda para la próxima vuelta.
            if (generacionClientes == antes + 1 && DateTime.Now - ultimaBusqueda > TimeSpan.FromHours(1)) await BuscarActualizacion();
        };
        elegirRaiz.Click += (_, _) => ElegirRaiz();
        cambiarRaiz.Click += (_, _) => ElegirRaiz();
        // La carpetita hace el gesto de la carpeta grande de la tarjeta cuando le llegan archivos: se inclina y se asoma.
        cambiarRaiz.MouseEnter += (_, _) => AsomarCarpeta(true);
        cambiarRaiz.MouseLeave += (_, _) => AsomarCarpeta(false);
        guardar.Click += async (_, _) =>
        {
            if (muestra == Muestra.Guardar) CerrarPanel();
            else await AbrirGuardar();
        };
        planilla.Click += async (_, _) =>
        {
            if (muestra == Muestra.Planilla) CerrarPanel();
            else await AbrirPlanilla();
        };
        Hundir(planilla, 0.96);
        guardarNo.Click += (_, _) => CerrarPanel();
        guardarSi.Click += async (_, _) =>
        {
            if (muestra == Muestra.Planilla) await GuardarPlanilla();
            else if (panelDeDescargas) await GuardarDescargas(planDescargas, deUnCliente: false);
            else await Guardar(plan, deUnCliente: false);
        };
        guardarCliente.Click += async (_, _) =>
        {
            if (panelDeDescargas) await GuardarDescargas(planDescargas, deUnCliente: true);
            else await Guardar(planCliente, deUnCliente: true);
        };
        panelCerrar.Click += (_, _) => CerrarPanel();
        // La cruz gira al pasar por encima: dice «cerrar» antes del clic.
        panelCerrar.MouseEnter += (_, _) => Resorte.Animar((panelCerrarGiro, "giro"), 90, v => panelCerrarGiro.Angle = v, rigidez: 300, rebote: 0.2);
        panelCerrar.MouseLeave += (_, _) => Resorte.Animar((panelCerrarGiro, "giro"), 0, v => panelCerrarGiro.Angle = v, rigidez: 300, rebote: 0.2);
        abrirCarpeta.Click += (_, _) =>
        {
            if (CarpetaDelPanel() is { } carpeta) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{carpeta}\"") { UseShellExecute = true });
        };
        // La dirección de la misma carpeta, para pegarla en otro programa (en Infocontrol, al subir los recibos).
        copiarCarpeta.Click += async (_, _) =>
        {
            if (CarpetaDelPanel() is not { } carpeta) return;
            // Si lo tiene tomado otro programa, se dice, en vez de hacer como que se copió.
            if (await AlPortapapeles(carpeta)) Copiado($"Copiada: {carpeta}", Tilde);
            else Copiado("No pude copiar: otro programa está usando el portapapeles. Probá de nuevo.", Cruz);
        };
        Hundir(copiarCarpeta, 0.92);
        // Arrastrar un borde lo hace Windows entre WM_ENTERSIZEMOVE y WM_EXITSIZEMOVE: así se distingue del tamaño que
        // pone la app al cambiar de vista o abrir el panel.
        SourceInitialized += (_, _) => System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle)?.AddHook(
            (IntPtr ventana, int msg, IntPtr w, IntPtr l, ref bool manejado) =>
            {
                if (msg == 0x0231) estirando = true;  // WM_ENTERSIZEMOVE
                if (msg == 0x0232) estirando = false; // WM_EXITSIZEMOVE
                return IntPtr.Zero;
            });
        // Los 400 del XAML cuentan el borde: se le suma, para que adentro queden los del diseño (ver Marco).
        SourceInitialized += (_, _) => Width = AnchoSeparar + Marco();
        SizeChanged += (_, e) => Estirado(e);
        // Como en el Explorador: con la ventana en foco, escribir el comienzo de un nombre salta a ese cliente, y la misma
        // letra otra vez, al siguiente que empieza igual. Enter lo abre.
        TextInput += (_, e) => Saltar(e.Text);
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            Responder(false); // la pregunta de guardar de Separar, si está abierta
            if (muestra != Muestra.Nada && !guardando) CerrarPanel();
        };
        // Al apretar, cada control cede un poco. Las flechas del mes, además, empiezan a llevar el nombre hacia el
        // lado por donde se va a ir.
        Hundir(mesAntes, 0.94, si => Insinuar(si ? 8 : 0));
        Hundir(mesDespues, 0.94, si => Insinuar(si ? -8 : 0));
        Hundir(reRevisar, 0.94);
        Hundir(cambiarRaiz, 0.94);
        ojo.Click += (_, _) => VerOjos(!viendoOjos);
        Hundir(ojo, 0.94);
        Hundir(guardar, 0.98, objetivo: guardarCaja);
        clientesDesplazar.ScrollChanged += (_, _) => Bordes();
        // Mientras no hay revisión terminada, el botón se apaga: encendido parecería que se puede tocar.
        guardar.IsEnabledChanged += (_, _) => Opacidad(guardarCaja, guardar.IsEnabled ? 1 : 0.4);
        guardarCaja.Opacity = 0.4;

        estampar.IsChecked = !File.Exists(SinInicialesFile);
        estampar.Click += (_, _) =>
        {
            try
            {
                if (estampar.IsChecked == true) File.Delete(SinInicialesFile);
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(SinInicialesFile)!);
                    File.WriteAllText(SinInicialesFile, "");
                }
            }
            catch { } // si no se puede recordar, vale para esta vez
        };

        // Los resortes arrancan donde está cada cosa: así el primer cambio ya sale desde ahí.
        Loaded += (_, _) =>
        {
            Resorte.Animar((pastilla, "x"), 0, v => pastillaCorrida.X = v, desde: 0);
            Resorte.Animar((pastilla, "ancho"), verSeparar.ActualWidth, v => pastilla.Width = Math.Max(0, v), desde: verSeparar.ActualWidth);
            Resorte.Animar((vistaSeparar, "x"), 0, v => separarCorrida.X = v, desde: 0);
            Resorte.Animar((panel, "ancho"), 0, v => panel.Width = Math.Max(0, v), desde: 0);
            Resorte.Animar((panelCaja, "x"), 0, v => panelCorrida.X = v, desde: 0);
            Resorte.Animar((cambiarRaiz, "giro"), 0, v => cambiarRaizGiro.Angle = v, desde: 0);
            Resorte.Animar((cambiarRaiz, "altura"), 0, v => cambiarRaizAltura.Y = v, desde: 0);
        };
    }

    // Lo que se aprieta se hunde y vuelve al soltar, o al irse sin soltar. «insinuar» es el gesto de lo que va a pasar.
    void Hundir(Button boton, double cuanto, Action<bool>? insinuar = null, FrameworkElement? objetivo = null)
    {
        var el = objetivo ?? boton;
        var escala = new ScaleTransform();
        el.RenderTransformOrigin = new(0.5, 0.5);
        el.RenderTransform = escala;
        void Ir(double v, bool apretado)
        {
            Resorte.Animar((escala, "hundir"), v, x => escala.ScaleX = escala.ScaleY = x, rigidez: 520, rebote: 0.25);
            insinuar?.Invoke(apretado);
        }
        boton.PreviewMouseLeftButtonDown += (_, _) => Ir(cuanto, true);
        boton.PreviewMouseLeftButtonUp += (_, _) => Ir(1, false);
        boton.MouseLeave += (_, _) => Ir(1, false);
    }

    // Al apretar una flecha, el mes ya empieza a irse hacia ese lado; si se suelta afuera, vuelve.
    void Insinuar(double x)
    {
        if (mesActual is not { } m || guardando) return;
        var t = (TranslateTransform)m.RenderTransform;
        Resorte.Animar((m, "x"), x, v => t.X = v, rigidez: 420, rebote: 0.2);
    }

    // Una barra fija toma sombra recién cuando la lista pasa por debajo de ella.
    void Bordes()
    {
        Opacidad(sombraArriba, clientesDesplazar.VerticalOffset > 1 ? 1 : 0);
        Opacidad(sombraAbajo, clientesDesplazar.VerticalOffset < clientesDesplazar.ScrollableHeight - 1 ? 1 : 0);
    }

    bool iconoLucido;
    int esperaIcono;

    // Con la lista vacía mientras busca, la carpeta del ícono. La primera vez se forma y hojea, y queda quieta;
    // las siguientes solo aparece. Si la búsqueda es rápida (todo en la memoria) no llega a asomar: sería un destello.
    void MostrarIcono(int espera = 400)
    {
        var turno = ++esperaIcono;
        Luego(espera, () =>
        {
            if (turno != esperaIcono || porCliente.Count > 0) return;
            Opacidad(clientesIcono, 1);
            if (iconoLucido)
            {
                Resorte.Animar((clientesIcono, "escala"), 1, v => clientesIconoEscala.ScaleX = clientesIconoEscala.ScaleY = v, rigidez: 300, rebote: 0.2);
                return;
            }
            iconoLucido = true;
            Resorte.Animar((clientesIcono, "escala"), 1, v => clientesIconoEscala.ScaleX = clientesIconoEscala.ScaleY = v, desde: 0.6, rigidez: 300, rebote: 0.35);
            // Hojea: se inclina como quien busca entre las carpetas, y vuelve.
            Luego(280, () => Resorte.Animar((clientesIcono, "giro"), 0, v => clientesIconoGiro.Angle = v, desde: 0, velocidad: -110, rigidez: 240, rebote: 0.3));
        });
    }

    // Cuando llegan los clientes, la carpeta se achica y les deja el lugar.
    void EsconderIcono()
    {
        esperaIcono++;
        // Siempre, aunque todavía no se vea: si acababa de empezar a aparecer (con la opacidad en 0 todavía), salir sin más
        // lo dejaba terminar de aparecer, y la carpeta quedaba encima de la lista mientras se leía.
        Opacidad(clientesIcono, 0);
        Resorte.Animar((clientesIcono, "escala"), 0.85, v => clientesIconoEscala.ScaleX = clientesIconoEscala.ScaleY = v, rigidez: 300);
    }

    // ---- Las dos vistas ----

    void CambiarVista(Vista nueva)
    {
        // Mientras se guarda, el panel muestra lo que se está guardando: no se cambia de pestaña.
        if (nueva == vista || guardando) return;
        var antes = vista;
        vista = nueva;
        Pastilla();
        // Entre Clientes y Descargas cambia solo la página: la ventana, el alto y el panel son los mismos.
        if (antes != Vista.Separar && nueva != Vista.Separar)
        {
            CambiarPagina(nueva == Vista.Descargas);
            Primera(nueva);
            return;
        }
        var clientes = nueva != Vista.Separar;
        // La página de la vista ancha entra con ella, sin viaje propio.
        if (clientes) MostrarPagina(nueva == Vista.Descargas);
        Estirable(clientes);
        FrameworkElement entra = clientes ? vistaClientes : vistaSeparar, sale = clientes ? vistaSeparar : vistaClientes;
        var corridaEntra = clientes ? clientesCorrida : separarCorrida;
        var corridaSale = clientes ? separarCorrida : clientesCorrida;
        // Hacia adelante (de Separar a Clientes) la nueva entra por la derecha; hacia atrás, por la izquierda.
        var lado = clientes ? 1 : -1;
        // El panel de la derecha es de la vista de clientes: al irse, se cierra de una y la ventana vuelve a su ancho.
        if (!clientes && muestra != Muestra.Nada) CerrarPanel(deUna: true);
        var area = SystemParameters.WorkArea;
        var anchoVentana = AnchoSeparar;
        var ancho = vistas.ActualWidth + 40;
        if (clientes) vistaClientes.Height = AltoClientes();
        var estaba = entra.Visibility == Visibility.Visible;
        entra.Visibility = Visibility.Visible;
        entra.Measure(new Size(anchoVentana - 40, double.PositiveInfinity));
        var hasta = entra.DesiredSize.Height;
        var desde = vistas.ActualHeight;

        // ponytail-keep: como en Crecer, la ventana no sigue al alto cuadro a cuadro, porque dejaba ver una
        // franja blanca abajo: si crece, toma el alto final de una vez y el contenido se acomoda adentro; si se
        // achica, se ajusta al final.
        var resto = ActualHeight - desde;
        SizeToContent = SizeToContent.Manual;
        if (hasta > desde) Height = resto + hasta;
        vistas.ClipToBounds = true;
        Resorte.Animar((vistas, "alto"), hasta, v => vistas.Height = Math.Max(0, v), desde: double.IsNaN(vistas.Height) ? desde : null,
            rigidez: 240, rebote: 0.1, alLlegar: () =>
            {
                vistas.Height = double.NaN;
                vistas.ClipToBounds = false;
                SizeToContent = SizeToContent.Height;
            });
        Resorte.Animar((entra, "x"), 0, v => corridaEntra.X = v, desde: estaba ? null : lado * ancho, rigidez: 240, rebote: 0.1);
        Resorte.Animar((sale, "x"), -lado * ancho, v => corridaSale.X = v, rigidez: 240, rebote: 0.1,
            alLlegar: () => { if (enClientes == clientes) sale.Visibility = Visibility.Collapsed; });
        var arriba = Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - resto - hasta));
        if (Math.Abs(arriba - Top) > 0.5) Resorte.Animar((this, "arriba"), arriba, v => Top = v, desde: Top, rigidez: 170, rebote: 0.08);
        Primera(nueva);
    }

    // La primera vez que se muestra cada página, se revisa.
    void Primera(Vista v)
    {
        // También si desde Descargas se guardaron recibos nuevos: lo leído sale de la memoria, y lo nuevo trae el CUIL adentro.
        if (v == Vista.Clientes && (!clientesVistos || clientesViejos))
        {
            clientesVistos = true;
            clientesViejos = false;
            _ = RevisarClientes(0);
        }
        if (v == Vista.Descargas && !descargasVistas)
        {
            descargasVistas = true;
            _ = RevisarDescargas();
        }
    }

    // La página de la vista ancha que se ve, quieta en su lugar.
    void MostrarPagina(bool descargas)
    {
        paginaClientes.Visibility = descargas ? Visibility.Collapsed : Visibility.Visible;
        paginaDescargas.Visibility = descargas ? Visibility.Visible : Visibility.Collapsed;
        Resorte.Animar((paginaClientes, "x"), 0, v => paginaClientesCorrida.X = v, desde: 0);
        Resorte.Animar((paginaDescargas, "x"), 0, v => paginaDescargasCorrida.X = v, desde: 0);
    }

    // De Clientes a Descargas la nueva entra por la derecha y empuja a la otra; de vuelta, por la izquierda. El panel de la
    // derecha es de la que se va: se cierra antes.
    void CambiarPagina(bool aDescargas)
    {
        if (muestra != Muestra.Nada) CerrarPanel(deUna: true);
        FrameworkElement entra = aDescargas ? paginaDescargas : paginaClientes, sale = aDescargas ? paginaClientes : paginaDescargas;
        var corridaEntra = aDescargas ? paginaDescargasCorrida : paginaClientesCorrida;
        var corridaSale = aDescargas ? paginaClientesCorrida : paginaDescargasCorrida;
        var lado = aDescargas ? 1 : -1;
        var estaba = entra.Visibility == Visibility.Visible;
        entra.Visibility = Visibility.Visible;
        Resorte.Animar((entra, "x"), 0, v => corridaEntra.X = v, desde: estaba ? null : lado * AnchoSeparar, rigidez: 240, rebote: 0.1);
        Resorte.Animar((sale, "x"), -lado * AnchoSeparar, v => corridaSale.X = v, rigidez: 240, rebote: 0.1,
            alLlegar: () => { if ((vista == Vista.Descargas) == aDescargas) sale.Visibility = Visibility.Collapsed; });
    }

    // El ancho de siempre (la tarjeta de separar y la lista de clientes, 360 más los márgenes) y lo que suma el panel
    // de la derecha cuando está abierto.
    const double AnchoSeparar = 400, AnchoPanel = 440;

    // En la vista de clientes la ventana se estira: hacia abajo crece la lista y, con el panel abierto, hacia los
    // costados crece el panel. Lo elegido se recuerda mientras la app está abierta.
    double? altoElegido, anchoPanelElegido;
    bool estirando; // mientras el usuario arrastra un borde: los cambios de tamaño de la app no cuentan
    double AnchoDelPanel => anchoPanelElegido ?? AnchoPanel;

    void Estirable(bool clientes)
    {
        ResizeMode = clientes ? ResizeMode.CanResize : ResizeMode.CanMinimize;
        var abierto = clientes && muestra != Muestra.Nada;
        var borde = Marco(); // ya con el borde nuevo: el de estirar es más ancho
        MinWidth = (abierto ? AnchoSeparar + 360 : AnchoSeparar) + borde;
        MaxWidth = abierto ? double.PositiveInfinity : AnchoSeparar + borde;
    }

    // ponytail-keep: el ancho de la ventana se mide, no se escribe. Width cuenta el borde que Windows pone alrededor
    // del contenido (unos 7 de cada lado, uno más si la ventana se puede estirar), y el diseño necesita sus 400
    // adentro: con Width = 400 quedaban 385, y la tarjeta de separar, la barra del mes y el panel se cortaban a la
    // derecha (19/11/2026). Depende del tipo de borde y de la pantalla. Minimizada, lo de adentro mide cero: vale la
    // última medida.
    double marco;
    double Marco()
    {
        var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (WindowState != WindowState.Minimized && GetWindowRect(h, out var v) && GetClientRect(h, out var c) && c.Derecha > 0)
            marco = (v.Derecha - v.Izquierda - c.Derecha) / VisualTreeHelper.GetDpi(this).DpiScaleX;
        return marco;
    }

    [StructLayout(LayoutKind.Sequential)] struct Rectangulo { public int Izquierda, Arriba, Derecha, Abajo; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr ventana, out Rectangulo r);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr ventana, out Rectangulo r);

    // Lo que movió el usuario arrastrando un borde: el alto va a la lista y el ancho al panel.
    void Estirado(SizeChangedEventArgs e)
    {
        if (!estirando || !enClientes) return;
        var alto = vistaClientes.Height + e.NewSize.Height - e.PreviousSize.Height;
        vistaClientes.Height = (altoElegido = Math.Max(380, alto)).Value;
        if (muestra == Muestra.Nada || e.WidthChanged == false) return;
        var ancho = Math.Max(360, panel.Width + e.NewSize.Width - e.PreviousSize.Width);
        anchoPanelElegido = ancho;
        panelCaja.Width = ancho;
        Resorte.Animar((panel, "ancho"), ancho, v => panel.Width = Math.Max(0, v), desde: ancho);
    }

    // La lista tiene alto fijo: lo que entre en la pantalla, sin pasar de 600.
    double AltoClientes() => altoElegido ?? Math.Max(380, Math.Min(600, SystemParameters.WorkArea.Height - 160));

    // La pastilla viaja hasta la tarea elegida y toma su ancho.
    void Pastilla()
    {
        var boton = vista switch { Vista.Clientes => verClientes, Vista.Descargas => verDescargas, _ => verSeparar };
        var x = boton.TranslatePoint(new Point(0, 0), selector).X;
        Resorte.Animar((pastilla, "x"), x, v => pastillaCorrida.X = v, rigidez: 380, rebote: 0.2);
        Resorte.Animar((pastilla, "ancho"), boton.ActualWidth, v => pastilla.Width = Math.Max(0, v), rigidez: 380, rebote: 0.2);
        foreach (var (texto, de) in new[] { (verSepararTexto, Vista.Separar), (verClientesTexto, Vista.Clientes), (verDescargasTexto, Vista.Descargas) })
            texto.SetResourceReference(TextBlock.ForegroundProperty, vista == de ? "TextFillColorPrimaryBrush" : "TextFillColorSecondaryBrush");
    }

    // ---- El mes ----

    string TextoMes()
    {
        var mes = Clientes.NombreMes(mesElegido);
        return $"{mes[..1]}{mes[1..].ToLowerInvariant()} {anioElegido}";
    }

    TextBlock NuevoMes(string texto)
    {
        var t = new TextBlock
        {
            Text = texto, FontFamily = (FontFamily)FindResource("Titulos"), FontSize = 17, FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransform = new TranslateTransform()
        };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        AutomationProperties.SetLiveSetting(t, AutomationLiveSetting.Polite);
        return t;
    }

    void CambiarMes(int paso)
    {
        if (guardando) return; // la lista que se está guardando es la de este mes
        var nuevo = new DateTime(anioElegido, mesElegido, 1).AddMonths(paso);
        (mesElegido, anioElegido) = (nuevo.Month, nuevo.Year);
        // El nombre viejo sale hacia el lado contrario y el nuevo entra desde el lado de la flecha tocada.
        if (mesActual is { } viejo)
        {
            var tv = (TranslateTransform)viejo.RenderTransform;
            Resorte.Animar((viejo, "x"), -paso * 80, v => tv.X = v, rigidez: 320, rebote: 0.1);
            Opacidad(viejo, 0, alTerminar: () =>
            {
                mesMarco.Children.Remove(viejo);
                Resorte.Olvidar((viejo, "x"));
                Resorte.Olvidar((viejo, "opacidad"));
            });
        }
        var actual = mesActual = NuevoMes(TextoMes());
        mesMarco.Children.Add(actual);
        var ta = (TranslateTransform)actual.RenderTransform;
        Resorte.Animar((actual, "x"), 0, v => ta.X = v, desde: paso * 80, rigidez: 320, rebote: 0.1);
        Opacidad(actual, 1, desde: 0);

        // Los renglones del mes anterior se van ya, hacia el mismo lado que su nombre.
        corteClientes?.Cancel();
        generacionClientes++;
        CerrarPanel();
        SacarFilas(paso);
        Opacidad(clientesCartel, 0);
        guardar.IsEnabled = false;
        EstadoClientes("");
        // Se revisa cuando deja de tocar las flechas: pasar por tres meses no lanza tres revisiones.
        var espera = ++esperaMes;
        Luego(650, () =>
        {
            if (espera == esperaMes) _ = RevisarClientes(0);
        });
    }

    // ---- La revisión ----

    // El OCR se prepara una vez, lo pida Clientes o Descargas: las dos lo esperan. Si los modelos no se pudieron preparar
    // (no hay dónde copiarlos), se revisan igual los PDF con texto; las fotos y los escaneos quedan sin leer, y se avisa.
    Task? lectorListo;
    Task PrepararLector() => lectorListo ??= Task.Run(() =>
    {
        try { if (Lector.Crear() is { } lectores) (lector, lectorAFondo) = lectores; }
        catch { }
    });

    void EstadoClientes(string texto) => clientesEstado.Text = texto;

    async Task RevisarClientes(int lado)
    {
        corteClientes?.Cancel();
        var corte = (corteClientes = new CancellationTokenSource()).Token;
        var g = ++generacionClientes;
        var (mes, anio) = (mesElegido, anioElegido);
        CerrarPanel();
        SacarFilas(lado);
        leyendo = null;
        // Cada mes tiene sus ocultos, y el ojo de la barra empieza cerrado.
        viendoOjos = resumenListo = false;
        porRevisar.Clear();
        ocultos.Clear();
        sinCarpeta.Clear();
        sinFirmas.Clear();
        mostrados.Clear();
        try
        {
            foreach (var l in File.ReadAllLines(OcultosFile(mes, anio)).Select(l => l.Trim()).Where(l => l.Length > 0))
                if (l.StartsWith('+')) mostrados.Add(l[1..]);
                else ocultos.Add(l);
        }
        catch { } // ese mes no tiene ocultos
        PintarOjoBarra(animar: false);
        MostrarIcono();
        elegidos.Clear();
        malUbicados.Clear();
        Opacidad(clientesCartel, 0);
        guardar.IsEnabled = false;
        sinRaiz.Visibility = Visibility.Collapsed;
        EstadoClientes($"Buscando los clientes de {TextoMes()}…");

        var (raiz, esperada) = await Task.Run(() => RaizClientes(anio));
        if (g != generacionClientes) return;
        raizActual = raiz;
        guardarTexto.Text = TextoGuardar;
        // Cuál se está usando, para no tener que adivinarlo: lo dice la carpetita al pasar por encima.
        cambiarRaiz.ToolTip = raiz is not null ? $"Carpeta de los clientes: {raiz}\nTocala para elegir otra."
            : esperada is not null ? $"No encuentro {esperada}\nTocala para elegir otra carpeta."
            : "Elegir la carpeta de los clientes";
        AutomationProperties.SetHelpText(cambiarRaiz, (string)cambiarRaiz.ToolTip);
        if (raiz is null)
        {
            sinRaizTexto.Text = esperada is null
                ? "Elegí la carpeta donde están las carpetas de los clientes. Se elige una sola vez: queda guardada en esta PC."
                : $"No encuentro la carpeta de los clientes de {anio}:\n{esperada}";
            sinRaiz.Visibility = Visibility.Visible;
            MostrarIcono(0);
            Opacidad(sinRaiz, 1, desde: 0);
            EstadoClientes("");
            return;
        }
        if (memoria is not { } mem || memoriaDe != (mes, anio))
        {
            // De la memoria anterior, lo que está adentro de una carpeta de este mes («… SUELDOS OCTUBRE 2026»).
            mem = await Task.Run(() => new Memoria(MemoriaFile(mes, anio), MemoriaAnterior,
                ruta => (Path.GetDirectoryName(ruta) ?? "").Split('\\', '/').Any(carpeta => Clientes.EsDelMes(carpeta, mes, anio))));
            if (g != generacionClientes) return;
            (memoria, memoriaDe) = (mem, (mes, anio));
        }
        await PrepararLector();
        // Uno que ahora no se puede leer (la red, un archivo que otra PC está guardando) no deja sin revisar a los que siguen: queda
        // en amarillo, con el motivo.
        void NoSeLeyo(FilaCliente fila, Exception ex)
        {
            leyendo = null;
            Rueda(fila, false);
            ResolverCliente(fila, new Revision(fila.Nombre, mes, anio, fila.Ruta, null, fila.Ruta, [], [], []) { ParaMirar = [$"no lo pude leer: {Recibos.Motivo(ex)}"] });
        }
        try
        {
            // Los que no tienen carpeta del mes ni firmados, antes de armar la lista: así no aparecen para irse enseguida.
            var (clientes, sinMes, sinFirmados) = await Task.Run(() =>
            {
                var todos = Clientes.ConSueldos(raiz, anio);
                var delMes = todos.ToDictionary(c => c, c => Clientes.CarpetaDelMes(c, mes, anio));
                // El que no se pudo leer no se oculta: va en amarillo, con el motivo.
                bool Leido(string c) => Clientes.NoLeido(c).Count == 0;
                return (todos, todos.Where(c => delMes[c] is null && Leido(c)).ToList(),
                    todos.Where(c => delMes[c] is { } m && !Clientes.JuntaFirmas(c, m, mes, anio) && Leido(c)).ToList());
            }, corte);
            if (g != generacionClientes) return;
            sinCarpeta.UnionWith(sinMes);
            sinFirmas.UnionWith(sinFirmados);
            EsconderIcono();
            foreach (var (ruta, i) in clientes.Select((c, i) => (c, i))) AgregarFila(ruta, i);
            // Ya están revisados: sin carpeta no hay nada que leer, y con el ojo abierto se ven con su raya.
            foreach (var ruta in sinMes) ResolverCliente(porCliente[ruta], new Revision(Path.GetFileName(ruta), mes, anio, null, null, null, [], [], []));
            porRevisar.UnionWith(clientes.Except(sinMes));
            PintarOjoBarra(animar: false);
            Acomodar();
            // El carril rápido: primero todos sin OCR, que es un instante por cliente. Lo que ya está leído, o no hay que
            // leer, aparece enseguida; los que tienen fotos o escaneos nuevos dicen cuántas hojas y esperan su turno.
            // ponytail-keep: antes cada cliente esperaba al OCR de todos los de arriba. Medido con las muestras, uno sin
            // nada para leer, que se revisa en 0,05 s, aparecía a los 169 s por estar detrás de dos con fotos.
            // Sin el turno de lectura: no usa el OCR, y así no espera a la hoja que quedó leyéndose de la revisión anterior
            // (al cambiar de mes esa lectura no se corta: termina sola).
            var conFotos = new List<FilaCliente>();
            var vistos = 0;
            foreach (var ruta in clientes)
            {
                corte.ThrowIfCancellationRequested();
                var fila = porCliente[ruta];
                porRevisar.Remove(ruta);
                if (EsOculto(fila)) continue; // oculto: no se lee
                EstadoClientes($"{++vistos} de {porCliente.Values.Count(f => !EsOculto(f))} · {fila.Nombre}");
                leyendo = fila;
                // Con la huella también acá: a lo leído antes de que existiera se le saca, y las copias se reconocen.
                Revision rapida;
                try { rapida = await Task.Run(() => Clientes.Revisar(ruta, mes, anio, ocr, null, mem, _ => { }, corte, Huella), corte); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    if (g != generacionClientes) return;
                    NoSeLeyo(fila, ex);
                    continue;
                }
                if (g != generacionClientes) return;
                leyendo = null;
                // Sin OCR en esta PC no hay segunda pasada: lo que se pudo revisar es esto.
                if (lector is null || rapida.PorLeer == 0) ResolverCliente(fila, rapida);
                else
                {
                    EnEspera(fila, rapida.PorLeer);
                    conFotos.Add(fila);
                }
            }
            if (vistos > 0) _ = Task.Run(mem.Guardar);

            // Las fotos y los escaneos: de a un cliente, en orden, con el OCR.
            foreach (var (fila, i) in conFotos.Select((f, i) => (f, i)))
            {
                corte.ThrowIfCancellationRequested();
                if (fila.Revision is not null) continue;
                if (EsOculto(fila))
                {
                    // Se ocultó mientras esperaba: deja de esperar este turno. Si lo vuelven a mostrar, lo lee
                    // LeerLosQueVolvieron, que saltea a los que todavía tienen turno acá.
                    fila.PorLeer = 0;
                    continue;
                }
                var ruta = fila.Ruta;
                EstadoClientes($"Fotos y escaneos: {i + 1} de {conFotos.Count} clientes · {fila.Nombre}");
                await turnoLectura.WaitAsync(corte);
                try
                {
                    Rueda(fila, true);
                    leyendo = fila;
                    if (elegida == fila && progresoCliente is { } p) p.Text = "Leyendo…";
                    var r = await Task.Run(() => Clientes.Revisar(ruta, mes, anio, ocr, lector, mem,
                        msg => Dispatcher.InvokeAsync(() =>
                        {
                            if (g != generacionClientes) return;
                            EstadoClientes(msg);
                            // En su panel, si está abierto, sin el nombre del cliente adelante: ya es el título.
                            if (elegida == fila && fila.Revision is null && progresoCliente is { } t) t.Text = $"Leyendo {msg[(msg.IndexOf(": ") + 2)..]}";
                        }), corte, Huella), corte);
                    if (g != generacionClientes) return;
                    leyendo = null;
                    Rueda(fila, false);
                    ResolverCliente(fila, r);
                    _ = Task.Run(mem.Guardar);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    if (g != generacionClientes) return;
                    NoSeLeyo(fila, ex);
                }
                finally { turnoLectura.Release(); }
            }
            resumenListo = true;
            CartelClientes();
            // Lo leído ya se puede guardar: la lectura a fondo de las hojas difíciles puede tardar, y lo que encuentre se
            // guarda después (el consolidado se completa). Para estampar iniciales, el panel de cada uno pide esperarla.
            guardar.IsEnabled = true;

            // La segunda pasada: primero se leyó todo lo fácil, para poder empezar a trabajar; ahora, de a un cliente,
            // las hojas donde no apareció nadie de la nómina, a fondo. Cada cliente se actualiza al terminar el suyo.
            var conDificiles = porCliente.Values.Where(f => f.Dificiles > 0 && !EsOculto(f)).OrderBy(f => f.Grupo).ThenBy(f => f.Orden).ToList();
            foreach (var (fila, i) in conDificiles.Select((f, i) => (f, i)))
            {
                corte.ThrowIfCancellationRequested();
                // Se ocultó mientras tanto, o ya lo leyó a fondo el turno de los que se vuelven a mostrar.
                if (EsOculto(fila) || fila.Dificiles == 0) continue;
                var antes = fila.Revision!;
                EstadoClientes($"Hojas difíciles: {i + 1} de {conDificiles.Count} clientes · {antes.Cliente}");
                await turnoLectura.WaitAsync(corte);
                try
                {
                    Rueda(fila, true);
                    await Task.Run(() => Clientes.Profundizar(antes, lectorAFondo!, mem,
                        msg => Dispatcher.InvokeAsync(() => { if (g == generacionClientes) EstadoClientes($"Hojas difíciles · {antes.Cliente}: {msg}"); }), corte, Huella), corte);
                    var r = await Task.Run(() => Clientes.Revisar(fila.Ruta, mes, anio, ocr, lector, mem, _ => { }, corte, Huella), corte);
                    if (g != generacionClientes) return;
                    Rueda(fila, false);
                    ResolverCliente(fila, r);
                    _ = Task.Run(mem.Guardar);
                }
                finally { turnoLectura.Release(); }
            }
            if (conDificiles.Count > 0) CartelClientes();
            var cuantos = porCliente.Values.Count(f => !EsOculto(f));
            EstadoClientes(lector is null ? "⚠ No pude preparar el OCR: las fotos quedaron sin leer"
                : cuantos == 1 ? $"1 cliente · {TextoMes()}" : $"{cuantos} clientes · {TextoMes()}");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (g == generacionClientes) EstadoClientes($"⚠ {Recibos.Motivo(ex)}");
        }
    }

    // Donde guarda el estudio las carpetas de los clientes: la de la primera vez, si está. En otra PC hay que elegirla.
    const string RaizDelEstudio = @"Z:\ASESORES TRIBUTARIOS CARPETAS\0 - ASESORES TRIBUTARIOS 2026";

    // La carpeta de los clientes la elige cada PC una vez y queda guardada en ella; hasta entonces, la del estudio. Si la
    // ruta nombra un año, para otro año se busca la misma con ese año. Esperada es la que se buscó (null si no se eligió
    // ninguna y no está la del estudio).
    (string? Raiz, string? Esperada) RaizClientes(int anio)
    {
        var elegida = raizElegida;
        if (elegida is null)
            try { elegida = File.ReadAllText(RaizFile).Trim(); }
            catch { } // nunca se eligió
        // Se pregunta por la de arriba, que no cambia con el año: en enero, sin la del año nuevo, tiene que decir cuál falta.
        if (string.IsNullOrWhiteSpace(elegida) && Directory.Exists(Path.GetDirectoryName(RaizDelEstudio))) elegida = RaizDelEstudio;
        if (string.IsNullOrWhiteSpace(elegida)) return (null, null);
        var delAnio = Clientes.RaizDelAnio(elegida, anio);
        return (Directory.Exists(delAnio) ? delAnio : null, delAnio);
    }

    // Lo que dicen los botones de guardar: la unidad de la carpeta elegida («Z:»), o la carpeta si es de red.
    string Donde => Unidad(raizActual, "la carpeta de los clientes");

    string TextoGuardar => $"Guardar en {Donde}…";

    void ElegirRaiz()
    {
        // Lo que se está guardando, o la lista que se está armando para guardar, es de la carpeta de ahora.
        if (guardando || planeando) return;
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "Elegí la carpeta donde están las carpetas de los clientes" };
        // Abre en la que se usa ahora: «Seleccionar carpeta» sin moverse la deja como estaba. Abriendo en la de arriba,
        // ese mismo clic elegiría la de arriba.
        if (raizActual is not null) d.InitialDirectory = raizActual;
        if (d.ShowDialog(this) != true) return;
        raizElegida = d.FolderName;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(RaizFile)!);
            File.WriteAllText(RaizFile, d.FolderName);
        }
        catch { } // sin recordarla, vale hasta cerrar la app
        // La carpetita acusa recibo, y la lista se vacía y se vuelve a llenar con los clientes de la carpeta nueva.
        Resorte.Animar((cambiarRaiz, "latido"), 1, v => cambiarRaizEscala.ScaleX = cambiarRaizEscala.ScaleY = v, velocidad: 2.5, rigidez: 500, rebote: 0.5);
        _ = RevisarClientes(0);
    }

    void AsomarCarpeta(bool si)
    {
        Resorte.Animar((cambiarRaiz, "giro"), si ? -10 : 0, v => cambiarRaizGiro.Angle = v, rigidez: 300, rebote: 0.3);
        Resorte.Animar((cambiarRaiz, "altura"), si ? -2 : 0, v => cambiarRaizAltura.Y = v, rigidez: 300, rebote: 0.3);
    }

    // ---- Los renglones ----

    // La lista que se ve, la de Clientes o la de Descargas (la otra está oculta y mide cero), menos el lugar para la barra de
    // desplazamiento. Con la de Clientes sola, los renglones de Descargas salían de 200.
    double AnchoCliente => Math.Max(200, Math.Max(clientesDesplazar.ActualWidth, descargasDesplazar.ActualWidth) - 14);

    void AgregarFila(string ruta, int orden) => AgregarFila(ruta, orden, deClientes: true);

    // El renglón de un cliente. «deClientes»: el de la pestaña Clientes, con su ojo; si no, el de Descargas, que es igual sin el ojo.
    FilaCliente AgregarFila(string ruta, int orden, bool deClientes)
    {
        var iconos = (FontFamily)FindResource("Iconos");
        var disco = new Formas.Ellipse { Width = 22, Height = 22 };
        disco.Fill = Azul; // todavía sin leer
        var marca = new TextBlock { FontFamily = iconos, FontSize = 10, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var marcaEscala = new ScaleTransform(0.45, 0.45);
        var punto = new Grid { Width = 22, Height = 22, Margin = new(8, 0, 10, 0), RenderTransformOrigin = new(0.5, 0.5), RenderTransform = marcaEscala, Children = { disco, marca } };
        // ponytail-keep: el nombre en una columna Auto con tope y el detalle en la que se estira, con «…». Al revés (el
        // nombre estirable), un detalle largo («faltan 10 firmas · 4 sin identificar · 3 ilegibles…») se comía el
        // nombre entero y el renglón quedaba sin cliente.
        var nombre = new TextBlock
        {
            Text = Path.GetFileName(ruta), FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = AnchoCliente / 2,
        };
        nombre.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var detalle = new TextBlock
        {
            FontSize = 12, Margin = new(8, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        detalle.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        // La flecha de «abrir» aparece cuando hay algo para ver, y apunta hacia el panel, que se abre a la derecha.
        var chevronCorrida = new TranslateTransform();
        var chevron = new TextBlock
        {
            Text = "\uE76C", FontFamily = iconos, FontSize = 9, Margin = new(0, 0, 10, 0), Opacity = 0, VerticalAlignment = VerticalAlignment.Center,
            RenderTransform = chevronCorrida
        };
        chevron.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
        // Elegido, el renglón queda levantado: una tarjeta con sombra detrás, mientras el panel muestra ese cliente.
        var tarjeta = new Border { CornerRadius = new(8), BorderThickness = new(1), Opacity = 0 };
        tarjeta.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        tarjeta.SetResourceReference(Border.BorderBrushProperty, "CardStrokeColorDefaultBrush");
        var fondo = new Border { CornerRadius = new(8), Opacity = 0 };
        fondo.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
        Grid.SetColumnSpan(fondo, 4);
        Grid.SetColumn(nombre, 1);
        Grid.SetColumn(detalle, 2);
        Grid.SetColumn(chevron, 3);
        // Mientras se lee, en el lugar de la flecha gira un arco: lo único que gira sin parar, con velocidad pareja.
        var rueditaGiro = new RotateTransform();
        var ruedita = new Formas.Ellipse
        {
            Width = 14, Height = 14, StrokeThickness = 2, Margin = new(0, 0, 8, 0), Opacity = 0, VerticalAlignment = VerticalAlignment.Center,
            StrokeDashArray = new DoubleCollection([12, 7]), RenderTransformOrigin = new(0.5, 0.5), RenderTransform = rueditaGiro
        };
        ruedita.SetResourceReference(Formas.Shape.StrokeProperty, "AccentFillColorDefaultBrush");
        Grid.SetColumn(ruedita, 3);
        var cabecera = new Grid
        {
            Height = AltoRenglon, Background = Brushes.Transparent,
            ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } },
            Children = { fondo, punto, nombre, detalle, chevron, ruedita }
        };
        var boton = new Button { Style = (Style)FindResource("Llano"), Content = cabecera };
        AutomationProperties.SetName(boton, Path.GetFileName(ruta));
        // El ojo, a la izquierda del círculo: con el de la barra abierto crece desde ancho 0 y corre el renglón, y oculta
        // o vuelve a mostrar a este cliente. Afuera del botón del renglón: adentro, tocarlo también abría el panel.
        var ojoEscala = new ScaleTransform();
        var ojoGlifo = new TextBlock { Text = GlifoOjo, FontFamily = iconos, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var ojoRaya = new Formas.Line { X1 = 2, Y1 = 2, StrokeThickness = 1.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        ojoRaya.SetBinding(Formas.Shape.StrokeProperty, new System.Windows.Data.Binding(nameof(TextBlock.Foreground)) { Source = ojoGlifo });
        var ojoIcono = new Grid { Width = 16, Height = 16, RenderTransformOrigin = new(0.5, 0.5), RenderTransform = ojoEscala, Children = { ojoGlifo, ojoRaya } };
        var ojoBoton = new Button { Style = (Style)FindResource("Icono"), Width = 32, Height = AltoRenglon, HorizontalAlignment = HorizontalAlignment.Left, Content = ojoIcono, IsTabStop = false };
        var ojoCaja = new Border { Width = deClientes && viendoOjos ? 32 : 0, ClipToBounds = true, Child = ojoBoton };
        var renglon = new Grid { Children = { tarjeta, boton } };
        Grid.SetColumn(renglon, 1);
        var corrida = new TranslateTransform();
        var el = new Grid
        {
            Width = AnchoCliente, RenderTransform = corrida,
            ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() },
            Children = { ojoCaja, renglon }
        };
        var f = new FilaCliente
        {
            Ruta = ruta, El = el, OjoCaja = ojoCaja, Ojo = ojoBoton, OjoRaya = ojoRaya, OjoEscala = ojoEscala, Tarjeta = tarjeta, Boton = boton, Disco = disco,
            Marca = marca, Detalle = detalle, Chevron = chevron, MarcaEscala = marcaEscala,
            Corrida = corrida, ChevronCorrida = chevronCorrida, Orden = orden, Ruedita = ruedita, RueditaGiro = rueditaGiro
        };
        boton.Click += (_, _) =>
        {
            if (deClientes) Elegir(f);
            else ElegirDescarga(f);
        };
        Resorte.Animar((ojoCaja, "ancho"), ojoCaja.Width, v => ojoCaja.Width = Math.Max(0, v), desde: ojoCaja.Width);
        if (deClientes)
        {
            ojoBoton.Click += (_, _) => CambiarOculto(f);
            PintarOjo(f, animar: false);
        }
        // Al apretar se hunde apenas, y la flecha ya empieza a ir hacia el panel.
        Hundir(boton, 0.985, si =>
        {
            if (f.Revision is not null || !deClientes) Resorte.Animar((f, "flecha"), si ? 4 : 0, v => chevronCorrida.X = v, rigidez: 420, rebote: 0.3);
        }, objetivo: cabecera);
        // Al pasar por encima se ilumina el fondo, como una fila de Windows 11. Elegido con el teclado (una letra, o Tab),
        // también: el foco de siempre es un rectángulo punteado, que no es de Windows 11.
        var conTeclado = false;
        boton.FocusVisualStyle = null;
        boton.MouseEnter += (_, _) => Opacidad(fondo, 1);
        boton.MouseLeave += (_, _) => { if (!conTeclado) Opacidad(fondo, 0); };
        boton.GotKeyboardFocus += (_, _) =>
        {
            conTeclado = InputManager.Current.MostRecentInputDevice is KeyboardDevice;
            if (conTeclado) Opacidad(fondo, 1);
        };
        boton.LostKeyboardFocus += (_, _) =>
        {
            conTeclado = false;
            if (!boton.IsMouseOver) Opacidad(fondo, 0);
        };
        // La lista se corre lo justo para mostrarlo, con un resorte: la de WPF salta de golpe.
        if (deClientes)
            boton.RequestBringIntoView += (_, e) =>
            {
                e.Handled = true;
                Mostrar(f);
            };
        (deClientes ? clientesFilas : descargasFilas).Children.Add(el);
        (deClientes ? porCliente : porDescarga)[ruta] = f;
        // El oculto no está en la lista hasta que se abre el ojo de la barra.
        if (deClientes && !SeVe(f))
        {
            el.Opacity = 0;
            el.Visibility = Visibility.Collapsed;
            return f;
        }
        // Si son muchos, entran escalonados los primeros catorce, que son los que se ven.
        Aparecer(el, corrida, desdeY: 10, espera: Math.Min(orden, 14) * 30);
        return f;
    }

    // Los de la revisión anterior se van: se apagan y, al cambiar de mes, se corren hacia el mismo lado que su nombre.
    void SacarFilas(int lado)
    {
        foreach (var f in porCliente.Values)
        {
            var el = f.El;
            var corrida = f.Corrida;
            if (lado != 0) Resorte.Animar((el, "x"), -lado * 60, v => corrida.X = v, rigidez: 260, rebote: 0.1);
            Opacidad(el, 0, alTerminar: () => clientesFilas.Children.Remove(el));
        }
        porCliente.Clear();
    }

    // Cada renglón a su lugar, siempre por orden alfabético. Antes, al terminar la primera pasada, los que tenían faltantes
    // subían arriba: la lista se reordenaba mientras seguía la lectura a fondo y no se podía ir mirando lo ya revisado.
    // Cuáles tienen faltantes ya lo dice el color de cada renglón.
    void Acomodar()
    {
        double y = 0;
        foreach (var f in porCliente.Values.Where(SeVe).OrderBy(f => f.Orden))
        {
            var el = f.El;
            var top = y;
            // El que entra (un oculto que vuelve con el ojo abierto, todavía transparente) aparece en su lugar; los demás
            // corren al suyo.
            Resorte.Animar((el, "top"), top, v => Canvas.SetTop(el, v), desde: double.IsNaN(Canvas.GetTop(el)) || el.Opacity < 0.05 ? top : null,
                rigidez: 220, rebote: 0.12);
            y += AltoRenglon;
        }
        clientesFilas.Height = y;
    }

    // Tocar un cliente lo elige: su renglón queda levantado y el panel de la derecha muestra sus empleados. Tocar
    // el elegido, o la cruz, lo cierra.
    void Elegir(FilaCliente f)
    {
        if (elegida == f && muestra == Muestra.Cliente)
        {
            CerrarPanel();
            return;
        }
        MarcarElegida(f);
        if (f.Revision is null) MostrarLeyendo(f);
        else MostrarCliente(f);
    }

    // Uno que todavía no se terminó de leer: el panel se abre igual y dice por dónde va. Cuando termina, ResolverCliente
    // pone en su lugar el de siempre.
    void MostrarLeyendo(FilaCliente f)
    {
        panelDeDescargas = false;
        // Lo último que se está leyendo de él ya está en la línea de arriba de la lista: se empieza por eso.
        var nombre = Path.GetFileName(f.Ruta);
        var ahora = clientesEstado.Text.StartsWith(nombre + ": ") ? $"Leyendo {clientesEstado.Text[(nombre.Length + 2)..]}" : "Leyendo…";
        var t = progresoCliente = Nota(f == leyendo ? ahora
            : f.PorLeer > 0 ? $"{(f.PorLeer == 1 ? "Le queda 1 hoja" : $"Le quedan {f.PorLeer} hojas")} por leer, entre fotos y escaneos: se leen de a un cliente, en orden."
            : "Todavía no lo leí: van en orden, y le toca después de los de arriba.");
        Llenar(nombre, TextoMes(), null, lista => lista.Add(t));
        pieGuardar.Visibility = Visibility.Collapsed;
        pieCliente.Visibility = Visibility.Collapsed;
        AbrirPanel(Muestra.Cliente);
    }

    // Saltar a un cliente escribiendo el comienzo de su nombre (ver TextInput en IniciarClientes).
    void Saltar(string texto)
    {
        if (vista != Vista.Clientes || texto.Length != 1 || !char.IsLetterOrDigit(texto[0]) || porCliente.Count == 0) return;
        var ahora = DateTime.Now;
        tecleado = ahora - ultimaTecla < TimeSpan.FromSeconds(1) ? tecleado + texto : texto;
        ultimaTecla = ahora;
        var buscado = Clientes.Normal(tecleado);
        // La misma letra repetida recorre los que empiezan con ella; letras distintas buscan el nombre que empieza así,
        // desde el que ya está elegido.
        var repetida = buscado.All(c => c == buscado[0]);
        if (repetida) buscado = buscado[..1];
        var filas = porCliente.Values.Where(SeVe).OrderBy(x => x.Orden).ToList();
        var actual = filas.FindIndex(x => x.Boton.IsKeyboardFocused);
        var desde = repetida ? actual + 1 : Math.Max(actual, 0);
        filas.Skip(desde).Concat(filas.Take(desde))
            .FirstOrDefault(x => Clientes.Normal(Path.GetFileName(x.Ruta)).StartsWith(buscado, StringComparison.Ordinal))?.Boton.Focus();
    }

    // La lista se corre lo justo para que se vea el renglón entero.
    void Mostrar(FilaCliente f)
    {
        var v = clientesDesplazar;
        var arriba = porCliente.Values.Count(x => SeVe(x) && x.Orden < f.Orden) * AltoRenglon;
        var destino = arriba < v.VerticalOffset ? arriba
            : arriba + AltoRenglon > v.VerticalOffset + v.ViewportHeight ? arriba + AltoRenglon - v.ViewportHeight
            : v.VerticalOffset;
        if (Math.Abs(destino - v.VerticalOffset) < 0.5) return;
        Resorte.Animar((v, "desplazar"), Math.Clamp(destino, 0, v.ScrollableHeight), x => v.ScrollToVerticalOffset(x),
            desde: v.VerticalOffset, rigidez: 260, rebote: 0.1);
    }

    // true si quedó copiado; false si otro programa tiene tomado el portapapeles.
    static async Task<bool> AlPortapapeles(string texto)
    {
        for (var intento = 0; intento < 3; intento++)
        {
            try
            {
                Clipboard.SetText(texto);
                return true;
            }
            catch (ExternalException) { }
            // ponytail-keep: mirar si quedó igual. Con el portapapeles compartido de la VM (y el del Escritorio remoto),
            // otro programa abre el portapapeles apenas cambia y SetText tira la excepción aunque ya copió: el botón
            // decía «no pude copiar» con la dirección ya en el portapapeles.
            try
            {
                if (Clipboard.GetText() == texto) return true;
            }
            catch (ExternalException) { }
            await Task.Delay(80);
        }
        return false;
    }

    // El portapapeles no se ve: el botón mismo acusa recibo. El ícono se vuelve un tilde (o una cruz), con un rebote, y al
    // rato vuelve a ser el portapapeles.
    int copias;
    void Copiado(string texto, string glifo)
    {
        var n = ++copias;
        copiarCarpeta.ToolTip = texto;
        AutomationProperties.SetHelpText(copiarCarpeta, texto);
        copiarGlifo.Text = glifo;
        Resorte.Animar((copiarGlifo, "escala"), 1, v => copiarEscala.ScaleX = copiarEscala.ScaleY = v, desde: 0.4, rigidez: 420, rebote: 0.45);
        Luego(1800, () =>
        {
            if (n != copias) return;
            copiarGlifo.Text = Portapapeles;
            Resorte.Animar((copiarGlifo, "escala"), 1, v => copiarEscala.ScaleX = copiarEscala.ScaleY = v, desde: 0.7, rigidez: 420, rebote: 0.3);
        });
    }

    // La marca de elegido viaja: la tarjeta del anterior se apaga y la del nuevo se levanta, con su sombra.
    void MarcarElegida(FilaCliente? f)
    {
        if (elegida is { } vieja && vieja != f)
        {
            var t = vieja.Tarjeta;
            Opacidad(t, 0, alTerminar: () => { if (elegida != vieja) t.Effect = null; });
        }
        elegida = f;
        if (f is null) return;
        // La sombra se pone al elegir y se saca al soltar: con cincuenta renglones, cincuenta sombras quietas pesan.
        f.Tarjeta.Effect ??= new DropShadowEffect { BlurRadius = 12, ShadowDepth = 1.5, Opacity = 0.16 };
        Opacidad(f.Tarjeta, 1);
    }

    // El que tiene fotos o escaneos sin leer lo dice y espera su turno, con el disco azul de «todavía sin leer»: lo que
    // se sabe de él sin esas hojas no se muestra, porque lo que falta puede estar justo ahí.
    void EnEspera(FilaCliente f, int hojas)
    {
        f.PorLeer = hojas;
        f.Detalle.Text = hojas == 1 ? "1 hoja por leer" : $"{hojas} hojas por leer";
        f.Detalle.ToolTip = null;
        f.Detalle.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        AutomationProperties.SetName(f.Boton, $"{f.Nombre}: {f.Detalle.Text}");
        if (elegida == f && muestra == Muestra.Cliente) MostrarLeyendo(f);
    }

    void ResolverCliente(FilaCliente f, Revision r)
    {
        f.Revision = r;
        f.PorLeer = 0;
        f.Dificiles = lectorAFondo is null ? 0 : Clientes.Dificiles(r).Count;
        var (glifo, color, texto, grupo) = Resumen(r);
        f.Grupo = grupo;
        if (color is null) f.Disco.SetResourceReference(Formas.Shape.FillProperty, "ControlStrongStrokeColorDefaultBrush");
        else f.Disco.Fill = color;
        f.Marca.Text = glifo;
        f.Marca.Foreground = color == Amarillo ? TintaOscura : Brushes.White;
        f.Detalle.Text = f.Dificiles > 0 ? $"{texto} · {f.Dificiles} por leer" : texto;
        f.Detalle.ToolTip = f.Detalle.Text.Length > 0 ? f.Detalle.Text : null; // entero, por si el renglón lo corta
        f.Detalle.SetResourceReference(TextBlock.ForegroundProperty, grupo switch
        {
            0 => "SystemFillColorCriticalBrush",
            1 => "SystemFillColorCautionBrush",
            _ => "TextFillColorSecondaryBrush",
        });
        AutomationProperties.SetName(f.Boton, $"{r.Cliente}: {texto}");
        Opacidad(f.Chevron, 1);
        // La marca pasa del punto gris a su forma con un rebote chico.
        Resorte.Animar((f, "marca"), 1, v => f.MarcaEscala.ScaleX = f.MarcaEscala.ScaleY = v, desde: 0.45, velocidad: 3, rigidez: 420, rebote: 0.4);
        if (elegida == f && muestra == Muestra.Cliente && !guardando) MostrarCliente(f);
    }

    // El renglón que se está leyendo: la flecha se va y gira la ruedita; al terminar, vuelve la flecha.
    void Rueda(FilaCliente f, bool girando)
    {
        if (girando && !Resorte.Quieto)
            f.RueditaGiro.BeginAnimation(RotateTransform.AngleProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9))
            {
                RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever
            });
        else f.RueditaGiro.BeginAnimation(RotateTransform.AngleProperty, null);
        Opacidad(f.Ruedita, girando ? 1 : 0);
        Opacidad(f.Chevron, girando || f.Revision is null ? 0 : 1);
    }

    // El renglón toma el color de lo peor que tiene, y lo dice en palabras. Grupo: 0 falta algún recibo (rojo), 1 están
    // los recibos y faltan firmas (amarillo), 2 están todos, 3 sin datos para revisar.
    static (string Glifo, Brush? Color, string Texto, int Grupo) Resumen(Revision r)
    {
        var cosas = r.ParaMirar.Count == 1 ? "1 cosa para mirar" : $"{r.ParaMirar.Count} cosas para mirar";
        // Lo que no se pudo leer no se sabe si está. El motivo va en el panel: en el renglón no entra.
        if (r.Nomina is null && r.ParaMirar.Count > 0) return (Alerta, Amarillo, cosas, 1);
        if (r.CarpetaMes is null) return (Raya, null, $"sin carpeta de {Clientes.NombreMes(r.Mes).ToLowerInvariant()}", 3);
        if (r.Nomina is null) return (Pregunta, null, "sin nómina", 3);
        var recibos = r.Renglones.Count(FaltaElRecibo);
        var firmas = r.Faltan - recibos;
        var sinLeer = r.Ilegibles.Select(h => h.Ruta).Distinct().Count();
        // Los encontrados por el nombre o por un CUIL casi igual: están, pero que se vea desde la lista que hay que mirarlos.
        var mirar = r.Renglones.Count(x => x.Firma == Firma.PorNombre);
        var partes = new List<string>();
        if (recibos > 0) partes.Add(recibos == 1 ? "falta 1 recibo" : $"faltan {recibos} recibos");
        if (r.Firmados is null) partes.Add("sin firmados todavía");
        else if (firmas > 0) partes.Add(partes.Count > 0 ? (firmas == 1 ? "1 firma" : $"{firmas} firmas") : firmas == 1 ? "falta 1 firma" : $"faltan {firmas} firmas");
        // Los recibos de otro mes que están entre los firmados: no cuentan, y se dice de qué mes son. Antes que lo demás:
        // al final, en un renglón con varias cosas («faltan 8 firmas · 1 sin identificar · 2 ilegibles…») quedaba cortado.
        // También los que su mes ya tiene: siguen en la carpeta equivocada, y sin decirlo parecía que no se los leía.
        if (DeQueMeses(r.OtrosMeses) is { } ajenos) partes.Add(r.OtrosMeses.Count == 1 ? $"1 recibo de {ajenos} mal ubicado" : $"{r.OtrosMeses.Count} recibos de {ajenos} mal ubicados");
        if (sinLeer > 0) partes.Add($"{sinLeer} sin identificar");
        if (mirar > 0) partes.Add(mirar == 1 ? "1 ilegible, revisar" : $"{mirar} ilegibles, revisar");
        if (r.ParaMirar.Count > 0) partes.Add(cosas);
        var texto = string.Join(" · ", partes);
        if (recibos > 0) return (Cruz, Rojo, texto, 0);
        if (r.Firmados is null) return (Reloj, Amarillo, texto, 1);
        if (firmas > 0) return (Lapiz, Amarillo, texto, 1);
        var todos = $"{r.Renglones.Count} de {r.Renglones.Count}";
        // Están todos, pero hay recibos de otro mes en la carpeta: no es un «todo bien», hay algo para acomodar.
        if (r.DeOtroMesPendientes.Any() || r.ParaMirar.Count > 0) return (Alerta, Amarillo, $"{todos} · {texto}", 1);
        return (Tilde, Verde, partes.Count > 0 ? $"{todos} · {texto}" : todos, 2);
    }

    // «septiembre», «septiembre y agosto» u «otros meses»: de cuáles son los recibos que no son del mes. null si no hay.
    static string? DeQueMeses(IEnumerable<DeOtroMes> otros, string? cuil = null)
    {
        var meses = otros.Where(o => cuil is null || o.Cuils.Contains(cuil)).Select(o => o.Mes).Distinct().Order()
            .Select(m => Clientes.NombreMes(m).ToLowerInvariant()).ToList();
        return meses.Count switch { 0 => null, 1 => meses[0], 2 => $"{meses[0]} y {meses[1]}", _ => "otros meses" };
    }

    // Falta el recibo del todo: ni el firmado ni el sin firmar. Si está el sin firmar, lo que falta es la firma.
    static bool FaltaElRecibo(Renglon x) => x.Firma == Firma.Falta && x.SinFirmar.Count == 0;

    // El panel de un cliente: un renglón por empleado (los que faltan primero), lo que no tiene a nadie de la nómina
    // y, abajo, la carpeta.
    void MostrarCliente(FilaCliente f)
    {
        panelDeDescargas = false;
        var r = f.Revision!;
        var mes = Clientes.NombreMes(r.Mes);
        var seccion = paraGuardar = new StackPanel();
        var art = new StackPanel { ClipToBounds = true }; // lo llena ArtDelCliente, abajo de todo
        var alertaArt = new StackPanel { ClipToBounds = true }; // y esta, arriba, si hay algo grave
        ranuras.Clear();
        iconosPlan.Clear();
        lineasOtroMes.Clear();
        Llenar($"{r.Cliente}", $"{TextoMes()} · {Resumen(r).Texto}", null, lista =>
        {
            // Mientras quedan hojas difíciles por leer, el firmado de alguno puede estar en ellas: no se firman iniciales.
            if (f.Dificiles > 0)
                lista.Add(Nota(f.Dificiles == 1
                    ? "Queda 1 hoja difícil por leer de este cliente. Para firmar iniciales, esperá a que termine: el firmado puede estar ahí."
                    : $"Quedan {f.Dificiles} hojas difíciles por leer de este cliente. Para firmar iniciales, esperá a que terminen: el firmado puede estar ahí."));
            // Lo de otro mes va arriba de todo: es un aviso, y explica por qué a alguno le falta el suyo.
            if (r.OtrosMeses.Count > 0) lista.Add(RecuadroMalUbicados(f, r));
            if (Clientes.NoMandoNada(r)) lista.Add(UltimoRecurso(f));
            lista.Add(alertaArt);
            if (r.Nomina is not null) lista.Add(Seccion("Empleados"));
            if (r.Nomina is null && r.ParaMirar.Count > 0) lista.Add(Nota("No pude leer todo lo de este cliente. Para probar otra vez, tocá «Revisar de nuevo»."));
            else if (r.CarpetaMes is null) lista.Add(Nota($"No encontré la carpeta de {mes.ToLowerInvariant()} adentro de la de sueldos."));
            else if (r.Nomina is null) lista.Add(Nota("No encontré la nómina de AFIP del mes: un PDF con «NOMINA» en el nombre."));
            else
            {
                if (r.Firmados is null) lista.Add(Nota($"Todavía no hay carpeta «RECIBOS FIRMADOS {mes}»."));
                // De cada firmado se muestra primero el archivo propio del empleado (el que la app guardó, o una foto
                // suelta) y después el escaneo de varios juntos.
                var porArchivo = r.Renglones.SelectMany(x => x.Firmado.Select(h => (h.Ruta, x.Empleado.Cuil))).Distinct()
                    .GroupBy(t => t.Ruta, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
                foreach (var x in r.Renglones.OrderBy(x => x.Firma != Firma.Falta))
                    lista.Add(LineaEmpleado(f, x with { Firmado = x.Firmado.OrderBy(h => porArchivo[h.Ruta]).ToList() }));
                foreach (var g in r.Ilegibles.GroupBy(h => h.Ruta, StringComparer.OrdinalIgnoreCase))
                    lista.Add(ConPrevia(TextoEnlace($"No encontré a nadie de la nómina en {Path.GetFileName(g.Key)}"), Hojas(g.ToList())));
            }
            foreach (var a in r.ParaMirar.Concat(r.Avisos.Where(a => !r.ParaMirar.Contains($"nómina: {a}")).Take(4))) lista.Add(Nota($"⚠ {a}"));
            // Lo que se guarda de cada empleado va como un ícono en su renglón; acá, solo lo que no es de nadie.
            if (r.Nomina is not null) lista.Add(seccion);
            lista.Add(art);
        });
        pieGuardar.Visibility = Visibility.Collapsed;
        pieCliente.Visibility = Visibility.Visible;
        var carpeta = r.Firmados ?? r.CarpetaMes;
        carpetaCliente.Visibility = carpeta is null ? Visibility.Collapsed : Visibility.Visible;
        copiarCarpeta.ToolTip = $"Copiar la dirección de la carpeta:\n{carpeta}";
        AutomationProperties.SetHelpText(copiarCarpeta, carpeta ?? "");
        guardarCliente.Visibility = Visibility.Collapsed;
        AbrirPanel(Muestra.Cliente);
        _ = PlanDelCliente(f, seccion);
        _ = ArtDelCliente(f, art, alertaArt);
    }

    bool artAbierto; // el acordeón de la ART queda como se lo dejó, de un cliente al otro

    // La ART del mes en un acordeón abajo de todo (pedido el 18/12/2026): la constancia contra la del mes
    // anterior y contra el F931 (ver Documentos.DelMes) y, en los clientes de InfoControl, el certificado de cobertura contra
    // la nómina (ver Cobertura). Cerrado dice lo más importante en su color; lo que hay que mirar se avisa también arriba,
    // donde antes iba la sección entera: abajo de una nómina larga no se ve. Se lee aparte, de la carpeta del mes y de las dos
    // anteriores; cuando está, entra creciendo. Sin nada de la ART, no aparece.
    async Task ArtDelCliente(FilaCliente f, StackPanel caja, StackPanel alerta)
    {
        var r = f.Revision!;
        if (r.CarpetaMes is not { } carpetaMes) return;
        var (raiz, clientes) = (raizActual, porCliente.Keys.ToList());
        (List<AvisoArt> Avisos, string? ParaElCliente) art;
        try
        {
            art = await Task.Run(() =>
            {
                var a = Documentos.DelCliente(f.Ruta, carpetaMes, r.Mes, r.Anio, r.Nomina?.Cuit);
                a.Avisos.AddRange(Cobertura(f.Ruta, r, raiz, clientes));
                return a;
            });
        }
        catch { return; } // la unidad del estudio que se cortó: el panel queda sin lo de la ART
        if (art.Avisos.Count == 0 || elegida != f || f.Revision != r || muestra != Muestra.Cliente || panelDeDescargas) return;
        var peor = art.Avisos.MaxBy(a => a.Gravedad)!;
        var resumen = peor.Corto is { Length: > 0 } corto ? corto : Regex.Replace(art.Avisos[0].Texto, @"^ART de \p{L}+: ", "").TrimEnd('.');

        var detalle = AvisosArt(art.Avisos, art.ParaElCliente, sangria: 0);
        var cuerpo = new StackPanel { ClipToBounds = true, Height = artAbierto ? double.NaN : 0, Children = { detalle } };
        var giro = new RotateTransform(artAbierto ? 180 : 0);
        var titulo = Seccion("ART");
        titulo.Margin = new(0);
        var dice = new TextBlock { Text = resumen, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(12, 0, 8, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        dice.SetResourceReference(TextBlock.ForegroundProperty, ColorArt(peor.Gravedad));
        var flecha = new TextBlock { Text = "\uE70D", FontFamily = (FontFamily)FindResource("Iconos"), FontSize = 10, RenderTransform = giro, RenderTransformOrigin = new(0.5, 0.5), VerticalAlignment = VerticalAlignment.Center };
        flecha.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
        Grid.SetColumn(dice, 1);
        Grid.SetColumn(flecha, 2);
        var fondo = new Border
        {
            CornerRadius = new(6), Padding = new(8, 7, 8, 7), Background = Brushes.Transparent,
            Child = new Grid { ColumnDefinitions = { new() { Width = GridLength.Auto }, new(), new() { Width = GridLength.Auto } }, Children = { titulo, dice, flecha } },
        };
        var cabeza = new Button { Style = (Style)FindResource("Llano"), Content = fondo, HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new(-8, 8, -8, 0) };
        // Al pasar por encima se ilumina, como los botones sutiles de Windows 11.
        cabeza.MouseEnter += (_, _) => fondo.SetResourceReference(Border.BackgroundProperty, "SubtleFillColorSecondaryBrush");
        cabeza.MouseLeave += (_, _) => fondo.Background = Brushes.Transparent;
        AutomationProperties.SetName(cabeza, $"ART: {resumen}");
        Hundir(cabeza, 0.98);
        // Con «desde» el resorte arranca quieto: solo si no está en viaje, para que un segundo clic a mitad de camino dé la
        // vuelta con la velocidad que traía.
        var enViaje = false;
        void Abrir(bool abrir)
        {
            artAbierto = abrir;
            Resorte.Animar((giro, "giro"), abrir ? 180 : 0, v => giro.Angle = v, desde: enViaje ? null : giro.Angle, rigidez: 420);
            Resorte.Animar((cuerpo, "alto"), abrir ? detalle.DesiredSize.Height : 0, v => cuerpo.Height = Math.Max(0, v),
                desde: enViaje ? null : double.IsNaN(cuerpo.Height) ? cuerpo.ActualHeight : cuerpo.Height, rigidez: 260,
                alLlegar: () => { enViaje = false; if (abrir) cuerpo.Height = double.NaN; });
            enViaje = true;
        }
        cabeza.Click += (_, _) => Abrir(!artAbierto);
        if (peor.Gravedad >= Gravedad.Atencion)
        {
            var aviso = new TextBlock { Text = $"⚠ ART: {resumen}. El detalle, abajo de todo.", FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new(0, 4, 0, 4) };
            aviso.SetResourceReference(TextBlock.ForegroundProperty, ColorArt(peor.Gravedad));
            var ir = new Button { Style = (Style)FindResource("Llano"), Content = aviso, HorizontalContentAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(ir, $"ART: {resumen}. Ver el detalle");
            Hundir(ir, 0.98);
            // Lleva hasta el acordeón y lo abre: el panel baja hasta su final mientras crece.
            ir.Click += (_, _) =>
            {
                if (!artAbierto) Abrir(true);
                var v = panelDesplazar;
                var final = caja.TranslatePoint(new Point(0, 0), panelLista).Y + cabeza.ActualHeight + cabeza.Margin.Top + detalle.DesiredSize.Height + 8;
                var destino = Math.Max(v.VerticalOffset, final - v.ViewportHeight);
                Resorte.Animar((v, "desplazar"), destino, x => v.ScrollToVerticalOffset(x), desde: v.VerticalOffset, rigidez: 200,
                    alLlegar: () => v.ScrollToVerticalOffset(destino));
            };
            _ = Crecer(alerta, ir);
        }
        await Crecer(caja, new StackPanel { Children = { cabeza, cuerpo } });
    }

    // Entra cerrada y transparente: el alto de lo de adentro se sabe después de una pasada de diseño, y sin esto se veía
    // un cuadro entero antes de empezar a crecer. Lo de abajo corre a hacerle lugar.
    async Task Crecer(StackPanel caja, FrameworkElement contenido)
    {
        caja.Height = 0;
        caja.Opacity = 0;
        caja.Children.Add(contenido);
        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
        Opacidad(caja, 1, desde: 0);
        Resorte.Animar((caja, "alto"), contenido.DesiredSize.Height, v => caja.Height = Math.Max(0, v), desde: 0, rigidez: 260, alLlegar: () => caja.Height = double.NaN);
    }

    static string ColorArt(Gravedad g) => g switch
    {
        Gravedad.Grave => "SystemFillColorCriticalBrush",
        Gravedad.Atencion => "SystemFillColorCautionBrush",
        _ => "TextFillColorSecondaryBrush",
    };

    // Lo de la ART de un mes, un renglón por aviso en su color (rojo lo grave, ámbar lo que hay que mirar) y, si subió, el
    // botón que copia el mensaje para el cliente: por qué el VEP vino más alto. «sangria»: para alinearlo con un nombre.
    FrameworkElement AvisosArt(IReadOnlyList<AvisoArt> avisos, string? paraElCliente, double sangria)
    {
        var caja = new StackPanel { Margin = new(sangria, 0, 0, 4) };
        foreach (var a in avisos)
        {
            var t = new TextBlock { Text = a.Texto, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new(0, 1, 0, 1) };
            t.SetResourceReference(TextBlock.ForegroundProperty, ColorArt(a.Gravedad));
            caja.Children.Add(t);
        }
        if (paraElCliente is null) return caja;
        const string Copiar = "Copiar el mensaje para el cliente";
        var boton = new Button { Content = Copiar, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 6, 0, 2), ToolTip = paraElCliente };
        Hundir(boton, 0.96);
        var escala = (ScaleTransform)boton.RenderTransform;
        var veces = 0;
        boton.Click += async (_, _) =>
        {
            var esta = ++veces;
            // El portapapeles no se ve: el botón dice qué pasó, con un latido, y al rato vuelve a ofrecer copiar.
            boton.Content = await AlPortapapeles(paraElCliente) ? "Copiado: pegalo en el mensaje al cliente" : "No pude copiar: otro programa usa el portapapeles";
            Resorte.Animar((escala, "hundir"), 1, v => escala.ScaleX = escala.ScaleY = v, velocidad: 2, rigidez: 500, rebote: 0.5);
            Luego(2600, () => { if (esta == veces) boton.Content = Copiar; });
        };
        caja.Children.Add(boton);
        return caja;
    }

    // Los recibos de otro mes que llegaron entre los firmados, en un recuadro naranja arriba de todo: de qué mes son, y cada
    // archivo con su casilla. «Llevar» guarda lo suyo en los firmados de su mes, derecho y con contraste; «Quitar», cuando su
    // mes ya lo tiene. Con los dos, el original pasa a «MAL UBICADOS», en la carpeta del mes: no se borra nada. Nada viene
    // marcado, y nada se mueve hasta «Guardar». Antes eran una sección plegada en rojo, solo con los que faltaban en su mes:
    // el 17/12/2026 un cliente mandó otra vez los de octubre como si fueran los de noviembre, octubre ya los tenía, y la app
    // no decía nada; parecía que no los reconocía.
    FrameworkElement RecuadroMalUbicados(FilaCliente f, Revision r)
    {
        var mes = Clientes.NombreMes(r.Mes).ToLowerInvariant();
        var suyos = DeQueMeses(r.OtrosMeses)!;
        var uno = r.OtrosMeses.Count == 1;
        var titulo = new TextBlock { Text = uno ? "Recibo mal ubicado en la carpeta" : "Recibos mal ubicados en la carpeta", FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        titulo.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var dice = uno ? $"Corresponde a {suyos}: no cuenta para {mes}." : $"Corresponden a {suyos}: no cuentan para {mes}.";
        if (r.OtrosMeses.All(o => o.EnSuCarpeta))
            dice += r.OtrosMeses.Select(o => o.Mes).Distinct().Count() > 1 ? (uno ? " Su mes ya lo tiene guardado." : " Sus meses ya los tienen guardados.")
                : $" {char.ToUpper(suyos[0])}{suyos[1..]} ya {(uno ? "lo tiene guardado" : "los tiene guardados")}.";
        var textos = new StackPanel { Children = { titulo, Nota(dice) } };

        // Cómo se llama cada uno: como en el PDF que le arma la app en su mes, o como en la nómina.
        string Quien(string cuil) => r.ALlevar.FirstOrDefault(l => l.Empleado.Cuil == cuil) is { } l
            ? Regex.Replace(Path.GetFileNameWithoutExtension(l.Archivo), @"\s\d{2}\s\d{4}$", "")
            : r.Renglones.FirstOrDefault(x => x.Empleado.Cuil == cuil)?.Nombre ?? cuil;
        var casillas = new List<CheckBox>();
        bool hayLlevar = false, hayQuitar = false;
        foreach (var g in r.OtrosMeses.GroupBy(o => o.Hoja.Ruta, StringComparer.OrdinalIgnoreCase))
        {
            var ruta = g.Key;
            var hojas = g.ToList();
            var que = Clientes.QueHacer(r, ruta);
            var suMes = DeQueMeses(hojas)!;
            var llevados = Clientes.LoQueTraen(r, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ruta }).ToList();
            var entero = hojas.All(o => o.Entero && !o.PorConfirmar && o.Cuils.Count > 0);
            var estado = que switch
            {
                ConMalUbicado.Llevar => $"no está en {suMes}" + (entero ? "" : ": el archivo trae algo más y queda donde está"),
                ConMalUbicado.Quitar => $"ya está en {suMes}",
                _ when hojas.Any(o => o.PorConfirmar) => "lo estoy releyendo para confirmar el mes",
                _ when hojas.Any(o => o.Cuils.Count == 0) => "no sé de quién es: queda donde está",
                _ when llevados.Any(l => l.Carpeta is null) => $"no encontré la carpeta de {suMes}",
                _ => $"ya está en {suMes}, pero el archivo trae algo más: queda donde está",
            };
            var cuales = hojas[0].Hoja.Hoja == 0 ? "" : hojas[0].Entero ? (hojas.Count > 1 ? $" ({hojas.Count} hojas)" : "") : $", hoja {string.Join(", ", hojas.Select(o => o.Hoja.Hoja))}";
            var quienes = string.Join(", ", hojas.SelectMany(o => o.Cuils).Distinct().Select(Quien));
            var texto = $"{Path.GetFileNameWithoutExtension(ruta)}{cuales}{(quienes.Length > 0 ? $" · {quienes}" : "")} · {estado}"
                + (llevados.Any(l => l.PorNombre) ? " · encontrado por el nombre, revisar" : "");
            var (linea, marca, t) = LineaPlan(texto, ruta);
            marca.Margin = new(0);
            // Acusa recibo en su renglón cuando el original pasa aparte.
            lineasOtroMes[ruta] = (marca, t);
            CheckBox? casilla = null;
            if (que != ConMalUbicado.Nada)
            {
                hayLlevar |= que == ConMalUbicado.Llevar;
                hayQuitar |= que == ConMalUbicado.Quitar;
                var esta = new CheckBox
                {
                    Content = que == ConMalUbicado.Llevar ? $"Llevar a {suMes}" : "Quitar", FontSize = 12, Margin = new(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Top, IsChecked = malUbicados.Contains(ruta),
                    ToolTip = que == ConMalUbicado.Quitar ? $"Al guardar, pasa a «{Clientes.MalUbicados}», en la carpeta de {mes}. No se borra nada."
                        : $"Al guardar, se guarda derecho y con más contraste en los firmados de {suMes}" + (entero ? $", y el original pasa a «{Clientes.MalUbicados}»." : "."),
                };
                casilla = esta;
                AutomationProperties.SetName(esta, $"{esta.Content}: {Path.GetFileName(ruta)}");
                // Checked y Unchecked, no Click: tildada con UI Automation, Click no se dispara (ver la casilla de las iniciales).
                void Cambio(object _, RoutedEventArgs __)
                {
                    if (esta.IsChecked == true) malUbicados.Add(ruta);
                    else malUbicados.Remove(ruta);
                    if (elegida == f && muestra == Muestra.Cliente && paraGuardar is { } destino) _ = PlanDelCliente(f, destino);
                }
                esta.Checked += Cambio;
                esta.Unchecked += Cambio;
                casillas.Add(esta);
            }
            textos.Children.Add(ConPrevia(linea, Hojas(hojas.Select(o => o.Hoja).ToList()), casilla, aire: 1));
        }
        if (casillas.Count > 0)
        {
            var aparte = $"a «{Clientes.MalUbicados}», en la carpeta de {mes}. No se borra nada.";
            var nota = Nota(hayLlevar && hayQuitar ? $"«Llevar» los guarda derechos y con más contraste en los firmados de su mes. Con los dos, el original pasa {aparte}"
                : hayLlevar ? $"«Llevar» los guarda derechos y con más contraste en los firmados de su mes, y el original pasa {aparte}"
                : $"«Quitar» pasa el original {aparte}");
            nota.Margin = new(0, 8, 0, 0);
            textos.Children.Add(nota);
        }
        // Como «Firmar todos con iniciales»: tilda las casillas una tras otra, de arriba abajo. Arriba, bajo lo que dice el
        // recuadro: al final de la lista, con las seis fotos de un cliente, quedaba fuera de la vista y había que bajar a buscarlo.
        if (casillas.Count > 1)
        {
            var todos = !hayLlevar ? $"Quitar los {casillas.Count}" : !hayQuitar ? $"Llevar los {casillas.Count}" : $"Marcar los {casillas.Count}";
            var boton = new Button { Content = todos, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 8, 0, 4) };
            boton.Click += (_, _) =>
            {
                var tildar = casillas.Any(c => c.IsChecked != true);
                for (var i = 0; i < casillas.Count; i++)
                {
                    var c = casillas[i];
                    Luego(i * 70, () => c.IsChecked = tildar);
                }
                boton.Content = tildar ? "Desmarcar todos" : todos;
            };
            textos.Children.Insert(2, boton);
        }
        var icono = new TextBlock { Text = Alerta, FontFamily = (FontFamily)FindResource("Iconos"), FontSize = 14, Margin = new(0, 1, 10, 0), Foreground = Naranja, VerticalAlignment = VerticalAlignment.Top };
        Grid.SetColumn(textos, 1);
        var recuadro = new Border
        {
            CornerRadius = new(8), BorderThickness = new(1), BorderBrush = Naranja, Background = FondoNaranja, Padding = new(12, 10, 12, 12), Margin = new(0, 4, 0, 6),
            Child = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() }, Children = { icono, textos } },
        };
        return recuadro;
    }

    // Un cliente que no mandó ningún firmado: se ofrece armarlos todos con las iniciales del estudio, dicho como lo que es,
    // un último recurso para cuando ya no hay tiempo de volver a pedirlos. El botón solo tilda las casillas: cada uno se
    // puede mirar con su lupa y nada se escribe hasta «Guardar».
    FrameworkElement UltimoRecurso(FilaCliente f)
    {
        var titulo = new TextBlock { Text = "No mandó ningún recibo firmado", FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        titulo.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var texto = Nota("Si ya no hay tiempo de volver a pedirlos, se pueden armar con las iniciales de cada empleado sobre su recibo original. " +
                         "Es un último recurso: van al consolidado como los demás, pero en la lista quedan como «con iniciales», no como firmados por el empleado.");
        const string Todos = "Firmar todos con iniciales";
        var boton = new Button { Content = Todos, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 6, 0, 0), IsEnabled = f.Dificiles == 0 };
        if (f.Dificiles > 0) boton.ToolTip = "Todavía se están leyendo hojas difíciles de este cliente";
        boton.Click += (_, _) =>
        {
            var casillas = ranuras.Values.Select(x => x.Casilla).OfType<CheckBox>().ToList();
            var tildar = casillas.Any(c => c.IsChecked != true);
            // Una tras otra, de arriba abajo: se ve qué se tildó y en qué orden.
            for (var i = 0; i < casillas.Count; i++)
            {
                var c = casillas[i];
                Luego(i * 70, () => c.IsChecked = tildar);
            }
            boton.Content = tildar ? "Desmarcar todos" : Todos;
        };
        var icono = new TextBlock { Text = Alerta, FontFamily = (FontFamily)FindResource("Iconos"), FontSize = 14, Margin = new(0, 1, 10, 0), Foreground = Amarillo, VerticalAlignment = VerticalAlignment.Top };
        var textos = new StackPanel { Children = { titulo, texto, boton } };
        Grid.SetColumn(textos, 1);
        var tarjeta = new Border
        {
            CornerRadius = new(8), BorderThickness = new(1), BorderBrush = Amarillo, Padding = new(12, 10, 12, 12), Margin = new(0, 4, 0, 6),
            Child = new Grid { ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() }, Children = { icono, textos } },
        };
        tarjeta.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorDefaultBrush");
        return tarjeta;
    }

    // Lo que se guardaría de un cliente, en su panel. Se calcula aparte (mira en la carpeta qué existe ya) y se vuelve
    // a calcular al marcar o desmarcar iniciales.
    async Task PlanDelCliente(FilaCliente f, StackPanel destino)
    {
        var turno = ++turnoPlanCliente;
        var r = f.Revision!;
        var suyos = ElegidosDe(f);
        guardarCliente.Visibility = Visibility.Collapsed;
        List<Escritura> suyo;
        var llevar = malUbicados.ToHashSet(StringComparer.OrdinalIgnoreCase);
        try { suyo = await Task.Run(() => Clientes.Planear(r, suyos, llevar)); }
        catch (Exception ex) { suyo = []; destino.Children.Clear(); destino.Children.Add(Nota($"⚠ {Recibos.Motivo(ex)}")); }
        if (turno != turnoPlanCliente || elegida != f || muestra != Muestra.Cliente) return;
        destino.Children.Clear();

        // Lo de cada empleado va en su renglón: un ícono que al tocarlo muestra cómo va a quedar y que al guardarse se
        // vuelve tilde. Así cada nombre aparece una sola vez. Abajo, solo lo que no es de nadie: la carpeta nueva y la
        // lista de los que faltan.
        var marcas = new Dictionary<Escritura, (TextBlock Marca, TextBlock Texto)>();
        var conIcono = new HashSet<string>();
        foreach (var e in suyo)
            if (e.Clave is { } clave && ranuras.TryGetValue(clave, out var ranura) && EnRenglon(r, e, ranura, conIcono) is { } marca)
                marcas[e] = (marca, ranura.Debajo);
        // El original mal ubicado que pasa aparte acusa recibo en su renglón del recuadro naranja.
        foreach (var e in suyo.Where(e => e.Accion == Accion.Acomodar))
            if (lineasOtroMes.TryGetValue(e.Ruta, out var linea)) marcas[e] = linea;
        // Si al recalcular ya no va el de alguno, sus íconos se desvanecen.
        foreach (var clave in iconosPlan.Keys.Except(conIcono).ToList())
        {
            var (caja, _) = iconosPlan[clave];
            iconosPlan.Remove(clave);
            Opacidad(caja, 0, alTerminar: () => (caja.Parent as Panel)?.Children.Remove(caja));
        }
        var resto = suyo.Where(e => !marcas.ContainsKey(e)).ToList();
        if (resto.Count > 0)
        {
            destino.Children.Add(Seccion("También se guardará"));
            ArmarPlan(r, resto, el => destino.Children.Add(el), (e, marca, texto) => marcas[e] = (marca, texto));
        }
        // En el orden del plan, no en el de la pantalla: la carpeta nueva antes que lo que va adentro, la lista al final.
        planCliente = suyo.Select(e => (f, e, marcas[e].Marca, marcas[e].Texto)).ToList();
        if (suyo.Count == 0)
        {
            destino.Children.Add(Nota("Nada para guardar de este cliente."));
            return;
        }
        guardarCliente.Content = suyo.Count == 1 ? "Guardar 1 cosa" : $"Guardar {suyo.Count} cosas";
        guardarCliente.IsEnabled = true;
        guardarCliente.Visibility = Visibility.Visible;
        // Entra con la lista que lo trae, subiendo apenas.
        var corrida = new TranslateTransform();
        guardarCliente.RenderTransform = corrida;
        Aparecer(guardarCliente, corrida, desdeY: 6);
    }

    // Lo que se le guarda a un empleado, en su renglón. Devuelve lo que acusa recibo al guardarse (se vuelve tilde).
    TextBlock? EnRenglon(Revision r, Escritura e, Ranura ranura, HashSet<string> conIcono)
    {
        // Las iniciales ya tienen en el renglón su casilla y su lupa: la lupa es la que acusa recibo.
        if (e.Accion == Accion.Iniciales) return ranura.Lupa;
        if (e.Accion != Accion.Corregido) return null;
        var clave = e.Clave!;
        conIcono.Add(clave);
        if (iconosPlan.TryGetValue(clave, out var ya)) return ya.Glifo;
        var carpeta = Path.GetFileName(Path.GetDirectoryName(e.Ruta));
        var explica = e.Hojas.Count == 1
            ? $"Se guardará derecho y con más contraste, en «{carpeta}». Tocalo para ver cómo va a quedar."
            : $"Sus {e.Hojas.Count} hojas se guardarán juntas, derechas y con más contraste, en «{carpeta}». Tocalo para ver cómo van a quedar.";
        // El de contraste y no una flecha que gira: esa ya es «Revisar de nuevo», al lado del mes.
        var glifo = new TextBlock { Text = "\uE793", FontFamily = (FontFamily)FindResource("Iconos"), FontSize = 13 };
        var boton = new Button
        {
            Style = (Style)FindResource("Icono"), Width = 32, Height = 32, Margin = new(2, -4, 0, 0), VerticalAlignment = VerticalAlignment.Top,
            ToolTip = explica, Content = glifo, RenderTransformOrigin = new(0.5, 0.5),
        };
        AutomationProperties.SetName(boton, $"Ver cómo se guardará el recibo de {ranura.Nombre}");
        AutomationProperties.SetHelpText(boton, explica);
        // Entra creciendo al lado del nombre cuando el plan termina de calcularse, como la lupa de las iniciales.
        var escala = new ScaleTransform(0.5, 0.5);
        boton.RenderTransform = escala;
        Opacidad(boton, 1, desde: 0);
        Resorte.Animar((boton, "escala"), 1, v => escala.ScaleX = escala.ScaleY = v, desde: 0.5, rigidez: 420, rebote: 0.35);
        var cargar = ComoQueda(r, e)!;
        var viendo = false;
        var nuevo = Path.GetFileName(e.Ruta);
        boton.Click += async (_, _) => await Desplegar(ranura.Despliegue, viendo = !viendo,
            async () => [Nota(e.Hojas.Count == 1 ? $"Así se guardará, como «{nuevo}»: derecho y con más contraste." : $"Así se guardarán, juntas en «{nuevo}»: derechas y con más contraste."), .. await cargar()]);
        // Después del sol, que así sigue alineado con las casillas de las iniciales: un lápiz si cambia el nombre.
        var caja = new StackPanel { Orientation = Orientation.Horizontal, Children = { boton } };
        if (Clientes.NombreCorregido(e) is { } corregido) caja.Children.Add(Lapicito(corregido));
        ranura.Acciones.Children.Add(caja);
        iconosPlan[clave] = (caja, glifo);
        return glifo;
    }

    // El lápiz del nombre corregido no se toca, se lee: al pasar por encima se aclara y dice qué nombre cambia, sin el
    // fondo de los botones. Entra creciendo apenas después del sol, como la segunda opción de un menú.
    FrameworkElement Lapicito(string corregido)
    {
        var glifo = new TextBlock
        {
            Text = Lapiz, FontFamily = (FontFamily)FindResource("Iconos"), FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        glifo.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        var escala = new ScaleTransform(0.5, 0.5);
        var lapiz = new Border
        {
            Width = 32, Height = 32, Margin = new(2, -4, 0, 0), VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent,
            ToolTip = corregido, Child = glifo, Opacity = 0, RenderTransformOrigin = new(0.5, 0.5), RenderTransform = escala,
        };
        AutomationProperties.SetName(lapiz, corregido);
        lapiz.MouseEnter += (_, _) => glifo.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        lapiz.MouseLeave += (_, _) => glifo.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        Luego(70, () =>
        {
            Opacidad(lapiz, 1, desde: 0);
            Resorte.Animar((lapiz, "escala"), 1, v => escala.ScaleX = escala.ScaleY = v, desde: 0.5, rigidez: 420, rebote: 0.35);
        });
        return lapiz;
    }

    // Abajo del renglón, lo que arma cargar, creciendo con resorte; con ver en false se vuelve a cerrar.
    async Task Desplegar(Border caja, bool ver, Func<Task<List<UIElement>>> cargar)
    {
        if (!ver)
        {
            Resorte.Animar((caja, "alto"), 0, v => caja.Height = Math.Max(0, v), rigidez: 260, rebote: 0.1);
            return;
        }
        var adentro = new StackPanel();
        try { foreach (var c in await cargar()) adentro.Children.Add(c); }
        catch (Exception ex) { adentro.Children.Add(Nota($"No pude armar la vista previa: {Recibos.Motivo(ex)}")); }
        caja.Child = adentro;
        adentro.Measure(new Size(Math.Max(200, panelLista.ActualWidth - 24), double.PositiveInfinity));
        Resorte.Animar((caja, "alto"), adentro.DesiredSize.Height, v => caja.Height = Math.Max(0, v), rigidez: 260, rebote: 0.1);
    }

    // Los renglones de este cliente que el usuario eligió para estamparles las iniciales, por su clave.
    IReadOnlySet<string> ElegidosDe(FilaCliente f) => elegidos
        .Where(e => e.StartsWith(f.Ruta + "|", StringComparison.OrdinalIgnoreCase)).Select(e => e[(f.Ruta.Length + 1)..]).ToHashSet();

    // «Qué se guardará», agrupado por archivo o carpeta: qué se hace con él, y debajo solo los nombres. Más corto se
    // lee mejor que «NOMBRE 10 2026.pdf: enderezado de «…»» repetido en cada renglón. La carpeta nueva va primero:
    // en ese orden se guarda, y lo de adentro la necesita.
    // «r»: la revisión del cliente; null en lo de la carpeta de descargas, que no tiene consolidado ni lista.
    void ArmarPlan(Revision? r, IReadOnlyList<Escritura> items, Action<UIElement> agregar, Action<Escritura, TextBlock, TextBlock> registrar)
    {
        const string Hoja = "\uE8A5";
        void Grupo(string glifo, string titulo, string queHace, IEnumerable<Escritura> cuales, Func<Escritura, string> texto)
        {
            agregar(Encabezado(glifo, titulo, queHace));
            foreach (var e in cuales)
            {
                var (linea, marca, t) = LineaPlan(texto(e), e.Ruta);
                // Tocar el nombre muestra cómo va a quedar lo que se guarda.
                agregar(ConPrevia(linea, ComoQueda(r, e), tooltip: "Ver cómo va a quedar", aire: 0));
                registrar(e, marca, t);
            }
        }
        static string Quien(Escritura e) => Regex.Replace(Path.GetFileNameWithoutExtension(e.Ruta), @"\s\d{2}\s\d{4}$", "");
        static string DondeVa(Escritura e) => Path.GetFileName(Path.GetDirectoryName(e.Ruta)) ?? "";
        foreach (var e in items.Where(e => e.Accion == Accion.Carpeta))
            Grupo(Carpeta, Path.GetFileName(e.Ruta), "", [e], _ => $"Carpeta nueva, en «{Path.GetFileName(Path.GetDirectoryName(e.Ruta))}»");
        foreach (var g in items.Where(e => e.Accion == Accion.Corregido).GroupBy(DondeVa))
            Grupo(Carpeta, g.Key, "Se enderezarán estos firmados y se les subirá el contraste:", g, e => e.Hojas.Count == 1 ? Quien(e) : $"{Quien(e)} ({e.Hojas.Count} hojas)");
        // Lo que va a otro mes, con la carpeta de ese mes en el título: «09 SEPTIEMBRE 2026 › RECIBOS FIRMADOS SEPTIEMBRE».
        foreach (var g in items.Where(e => e.Accion == Accion.ASuMes).GroupBy(e => Path.GetDirectoryName(e.Ruta)!, StringComparer.OrdinalIgnoreCase))
            Grupo(Carpeta, $"{Path.GetFileName(Path.GetDirectoryName(g.Key))} › {Path.GetFileName(g.Key)}", "Se guardarán acá estos recibos, derechos y con más contraste:", g,
                e => e.Hojas.Count == 1 ? Quien(e) : $"{Quien(e)} ({e.Hojas.Count} hojas)");
        // Las altas y bajas firmadas, con su nombre entero: Quien les cortaría la fecha («BAJA PEREZ 23 10 2026»).
        bool PorNombre(Escritura e) => r?.Constancias.Any(c => c.PorNombre && string.Equals(c.Ruta, e.Ruta, StringComparison.OrdinalIgnoreCase)) == true;
        foreach (var g in items.Where(e => e.Accion == Accion.AltaOBaja).GroupBy(e => Path.GetDirectoryName(e.Ruta)!, StringComparer.OrdinalIgnoreCase))
            Grupo(Carpeta, $"{Path.GetFileName(Path.GetDirectoryName(g.Key))} › {Path.GetFileName(g.Key)}", "Se guardarán acá, derechas y con más contraste:", g,
                e => Path.GetFileNameWithoutExtension(e.Ruta) + (e.Hojas.Count > 1 ? $" ({e.Hojas.Count} hojas)" : "") + (PorNombre(e) ? " · encontrada por el nombre, revisar" : ""));
        // Los papeles de ARCA y de la ART, tal cual vinieron, con su nombre entero.
        foreach (var g in items.Where(e => e.Accion == Accion.Documento).GroupBy(e => Path.GetDirectoryName(e.Ruta)!, StringComparer.OrdinalIgnoreCase))
            Grupo(Carpeta, $"{Path.GetFileName(Path.GetDirectoryName(g.Key))} › {Path.GetFileName(g.Key)}", "Se guardarán acá, tal cual vinieron:", g,
                e => Path.GetFileNameWithoutExtension(e.Ruta));
        foreach (var g in items.Where(e => e.Accion == Accion.Iniciales).GroupBy(DondeVa))
            Grupo(Carpeta, g.Key, "Se firmarán con las iniciales del estudio:", g, Quien);
        foreach (var e in items.Where(e => e.Accion == Accion.Consolidado))
        {
            // Quiénes están en las hojas que se agregan; si el consolidado ya tiene a alguien, se dice a quiénes se suma.
            var suman = r!.Renglones.Where(x => x.Firmado.Any(h => e.Hojas.Any(o => o.Hoja == h.Hoja && o.Ruta == h.Ruta))).ToList();
            var completa = r.Renglones.Any(x => x.Firmado.Any(h => h.Ruta.Equals(e.Ruta, StringComparison.OrdinalIgnoreCase)));
            var hojas = e.Hojas.Count == 1 ? "1 hoja" : $"{e.Hojas.Count} hojas";
            Grupo(Hoja, Path.GetFileNameWithoutExtension(e.Ruta), completa ? "Se le sumarán al final los que le faltaban:" : "Se juntarán todos los firmados en un PDF:", [e],
                _ => completa ? $"{string.Join(", ", suman.Select(x => x.Titulo))} ({hojas})" : $"{(suman.Count == 1 ? "1 recibo" : $"{suman.Count} recibos")} en {hojas}");
        }
        foreach (var e in items.Where(e => e.Accion == Accion.Lista))
            Grupo(Hoja, Path.GetFileNameWithoutExtension(e.Ruta), "", [e], _ => "La lista de los que faltan");
        // Los originales de la carpeta de descargas que ya tienen todos sus recibos en Z. De un cliente, los mal ubicados
        // de sus firmados, que pasan aparte en la carpeta del mes.
        var acomodar = items.Where(e => e.Accion == Accion.Acomodar).ToList();
        if (acomodar.Count > 0 && r is null) Grupo(Carpeta, Descargas.Acomodados, "Pasarán acá los originales, adentro de la carpeta de descargas:", acomodar, e => Path.GetFileName(e.Ruta));
        else if (acomodar.Count > 0)
            Grupo(Carpeta, $"{Path.GetFileName(r!.CarpetaMes)} › {Clientes.MalUbicados}", "Pasarán acá los originales mal ubicados, aparte de los firmados:", acomodar,
                e => Path.GetFileName(e.Ruta));
    }

    // Cómo va a quedar cada cosa: el firmado ya derecho y con contraste, la zona de la firma con las iniciales, o el
    // texto de la lista. Lo arma el mismo código que después lo guarda.
    static Func<Task<List<UIElement>>>? ComoQueda(Revision? r, Escritura e) => e.Accion switch
    {
        Accion.Corregido or Accion.Consolidado or Accion.ASuMes or Accion.AltaOBaja => async () =>
        {
            // Las hojas sin firmar que van al consolidado se estampan al guardarlo: se muestran ya con las iniciales.
            var estampar = r?.Renglones.Where(x => x.Firma == Firma.Falta).SelectMany(x => x.SinFirmar).ToHashSet() ?? [];
            var lista = new List<UIElement>();
            foreach (var h in e.Hojas.Take(3))
                lista.Add(Imagen(estampar.Contains(h) ? await Task.Run(() => HojaConIniciales(h)) : DesdeJpeg(await Task.Run(() => ComoSeGuarda(h)))));
            return lista;
        },
        Accion.Iniciales => async () => [Imagen(await Task.Run(() => RecorteDeLaFirma(e.Hojas[0])), () => AbrirConIniciales(e.Hojas[0]), maxAlto: 220)],
        // El mal ubicado, tal cual está: no se le cambia nada, solo de carpeta. Un papel de ARCA, igual.
        Accion.Acomodar when r is not null => Hojas(e.Hojas),
        Accion.Documento => Hojas(e.Hojas),
        Accion.Lista => () =>
        {
            var texto = new TextBlock { Text = Clientes.Lista(r!), FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new(0, 4, 0, 4) };
            texto.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            return Task.FromResult(new List<UIElement> { texto });
        },
        _ => null,
    };

    // Una foto o un escaneo, derecho y con contraste; un PDF hecho en la computadora, tal cual.
    static async Task<byte[]> ComoSeGuarda(Hallazgo h)
    {
        if (Clientes.SeCorrige(h)) return (await WindowsOcr.Corregir(h)).Jpeg;
        var (px, ancho, alto) = await WindowsOcr.Cargar(h.Ruta, h.Hoja, 2400);
        return await WindowsOcr.Jpeg(px, ancho, alto);
    }

    static BitmapSource DesdeJpeg(byte[] jpeg)
    {
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.StreamSource = new MemoryStream(jpeg);
        b.EndInit();
        b.Freeze();
        return b;
    }

    FrameworkElement Encabezado(string glifo, string titulo, string queHace)
    {
        var icono = new TextBlock { Text = glifo, FontFamily = (FontFamily)FindResource("Iconos"), FontSize = 13, Margin = new(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Top };
        icono.SetResourceReference(TextBlock.ForegroundProperty, glifo == Carpeta ? "Carpeta" : "Pdf");
        var nombre = new TextBlock { Text = titulo, FontSize = 12, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        nombre.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var textos = new StackPanel { Children = { nombre } };
        if (queHace.Length > 0)
        {
            var que = new TextBlock { Text = queHace, FontSize = 12, TextWrapping = TextWrapping.Wrap };
            que.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            textos.Children.Add(que);
        }
        Grid.SetColumn(textos, 1);
        return new Grid
        {
            Margin = new(0, 10, 0, 2),
            ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() },
            Children = { icono, textos }
        };
    }

    // Un nombre de lo que se va a guardar, con un punto que se vuelve tilde cuando se guarda.
    static (Grid Linea, TextBlock Marca, TextBlock Texto) LineaPlan(string texto, string ruta)
    {
        var marca = new TextBlock { Text = "•", FontSize = 12, Width = 18, Margin = new(21, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, RenderTransformOrigin = new(0.5, 0.5) };
        marca.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
        var t = new TextBlock { Text = texto, FontSize = 12, TextWrapping = TextWrapping.Wrap, ToolTip = ruta };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        Grid.SetColumn(t, 1);
        var linea = new Grid
        {
            Margin = new(0, 1, 0, 1),
            ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() },
            Children = { marca, t }
        };
        return (linea, marca, t);
    }

    static TextBlock Seccion(string titulo)
    {
        var t = new TextBlock { Text = titulo.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new(0, 12, 0, 4) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
        return t;
    }

    static TextBlock Nota(string texto)
    {
        var t = new TextBlock { Text = texto, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new(0, 4, 0, 4) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return t;
    }

    FrameworkElement LineaEmpleado(FilaCliente f, Renglon x)
    {
        // El disco dice cómo está; al pasar por encima, lo explica en palabras. Si se fue en el mes, su recibo es la
        // liquidación final, y se dice así.
        var baja = x.Baja is { } cese ? (cese.Length > 0 ? $"baja el {cese}" : "baja") : null;
        string ConBaja(string texto) => baja is null ? texto : texto.Length > 0 ? $"{baja} · {texto}" : baja;
        var (glifo, color, nota, explica) = x.Firma switch
        {
            Firma.Firmado => (Tilde, Verde, ConBaja(""), baja is null ? "Firmado: su recibo firmado está con los firmados" : "Se fue en el mes: su liquidación final volvió firmada"),
            Firma.PorNombre => (Tilde, Verde, ConBaja("encontrado por el nombre: ilegible, revisar"), "El CUIL no se leía bien y lo encontré por el nombre: revisalo. Su recibo se guardará igual, y seguirá para revisar hasta que se lea su CUIL"),
            Firma.ConIniciales => (Lapiz, Violeta, ConBaja("con las iniciales del estudio"), "No volvió firmado: tiene las iniciales del estudio"),
            Firma.EnBajas => (Tilde, Verde, ConBaja("liquidación final firmada, con las bajas"), "Se fue en el mes: su liquidación final firmada está en la carpeta de las bajas firmadas"),
            _ when FaltaElRecibo(x) => (Cruz, Rojo, ConBaja($"{(baja is null ? "falta el recibo" : "falta la liquidación final")} · CUIL {x.Empleado.Cuil}"),
                baja is null ? "Falta el recibo: no está ni firmado ni sin firmar" : "Se fue en el mes: su recibo es la liquidación final, y no está ni firmada ni sin firmar"),
            _ => (Lapiz, Amarillo, ConBaja($"{(baja is null ? "falta la firma" : "falta la liquidación final firmada")} · CUIL {x.Empleado.Cuil}"),
                baja is null ? "Falta la firma: está su recibo sin firmar, pero no volvió firmado" : "Se fue en el mes: está su liquidación final sin firmar, pero no volvió firmada"),
        };
        if (!x.Sac && f.Revision is { } revision && DeQueMeses(revision.OtrosMeses, x.Empleado.Cuil) is { } ajeno)
        {
            var llego = x.Firma == Firma.Falta ? $"llegó el de {ajeno}" : $"además hay uno de {ajeno}";
            nota = nota.Length > 0 ? $"{nota} · {llego}" : llego;
            explica += $". Entre los firmados hay un recibo suyo de {ajeno}: no cuenta para este mes";
        }
        var disco = new Grid
        {
            Width = 16, Height = 16, Margin = new(0, 2, 8, 0), VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent, ToolTip = explica,
            Children =
            {
                new Formas.Ellipse { Fill = color },
                new TextBlock { Text = glifo, FontFamily = (FontFamily)FindResource("Iconos"), FontSize = 8, Foreground = color == Amarillo ? TintaOscura : Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            }
        };
        var nombre = new TextBlock { Text = x.Nombre.Length > 0 ? x.Titulo : x.Empleado.Cuil, FontSize = 13, TextWrapping = TextWrapping.Wrap };
        nombre.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var textos = new StackPanel { Children = { nombre } };
        // La nota de abajo está siempre, aunque vacía: si falla lo que se le guarda, ahí se dice por qué.
        var debajo = Nota(nota);
        debajo.Margin = new(0);
        if (nota.Length == 0) debajo.Visibility = Visibility.Collapsed;
        textos.Children.Add(debajo);
        Grid.SetColumn(textos, 1);
        var izquierda = new Grid
        {
            Background = Brushes.Transparent,
            ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() },
            Children = { disco, textos }
        };

        // Lo que se despliega al tocarlo: su firmado, para ver si de verdad está firmado; si falta, su recibo sin
        // firmar, que es donde irían las iniciales.
        var sinFirmar = x.SinFirmar.GroupBy(h => h.Ruta, StringComparer.OrdinalIgnoreCase).FirstOrDefault()?.ToList();
        var origen = sinFirmar is null ? "" : Path.GetFileNameWithoutExtension(sinFirmar[0].Ruta);
        IReadOnlyList<Hallazgo>? hojas = x.Firmado.Count > 0 ? x.Firmado : sinFirmar;
        var leyenda = x.Firmado.Count > 0 ? null : $"Sin firmar, de «{origen}»";

        // A la derecha, los íconos de lo que se le va a guardar (los pone PlanDelCliente, que mira la carpeta aparte);
        // abajo, donde se despliega cómo va a quedar.
        var acciones = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        var despliegue = new Border { Height = 0, ClipToBounds = true, Margin = new(24, 0, 0, 0) };
        Resorte.Animar((despliegue, "alto"), 0, v => despliegue.Height = Math.Max(0, v), desde: 0);

        // Las iniciales son un parche: solo para quien no tiene el firmado y sí su recibo sin firmar, y nada viene
        // marcado. La app no sabe mirar una firma; lo decide quien revisa.
        CheckBox? casilla = null;
        if (x.Firma == Firma.Falta && sinFirmar is not null)
        {
            var clave = $"{f.Ruta}|{x.Clave}";
            casilla = new CheckBox
            {
                Content = "Firmar iniciales", FontSize = 12, Margin = new(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top, IsChecked = elegidos.Contains(clave),
                IsEnabled = f.Dificiles == 0,
                ToolTip = f.Dificiles > 0 ? "Todavía se están leyendo hojas difíciles de este cliente"
                    : $"Le estampa sus iniciales a su recibo sin firmar, el de «{origen}», y lo guarda con los firmados"
            };
            AutomationProperties.SetName(casilla, $"Firmar con las iniciales de {nombre.Text}");
            var esta = casilla;
            // ponytail-keep: Checked y Unchecked, no Click. Tildada con UI Automation (un lector de pantalla, o la
            // prueba en la VM), Click no se dispara: la casilla quedaba tildada sin sumar nada a lo que se guarda.
            void Cambio(object _, RoutedEventArgs __)
            {
                if (esta.IsChecked == true) elegidos.Add(clave);
                else elegidos.Remove(clave);
                if (elegida == f && muestra == Muestra.Cliente && paraGuardar is { } destino) _ = PlanDelCliente(f, destino);
            }
            casilla.Checked += Cambio;
            casilla.Unchecked += Cambio;
        }
        if (casilla is null)
        {
            ranuras[x.Clave] = new(acciones, debajo, despliegue, nombre.Text, null, null);
            return new StackPanel { Children = { ConPrevia(izquierda, Hojas(hojas, leyenda), acciones, x.Firmado.Count > 0 ? "Ver el recibo" : "Ver el recibo sin firmar", grupo: Derecha), despliegue } };
        }

        // Tildada la casilla, aparece a su lado una lupita: muestra cómo quedarían las iniciales. Destildarla guarda las dos.
        var lupaGlifo = new TextBlock { Text = "\uE71E", FontFamily = (FontFamily)FindResource("Iconos"), FontSize = 13 };
        var lupa = new Button
        {
            Style = (Style)FindResource("Icono"), Width = 32, Height = 32, Margin = new(2, -4, 0, 0), VerticalAlignment = VerticalAlignment.Top,
            ToolTip = "Ver cómo quedarían las iniciales", RenderTransformOrigin = new(0.5, 0.5), Content = lupaGlifo
        };
        AutomationProperties.SetName(lupa, $"Ver cómo quedarían las iniciales de {nombre.Text}");
        var lupaEscala = new ScaleTransform();
        lupa.RenderTransform = lupaEscala;
        var cajaIniciales = despliegue;
        var hojaSinFirmar = sinFirmar![0];
        var viendo = false;
        void Lupa(bool mostrar)
        {
            // Aparece creciendo junto a la casilla; al destildar se achica y se va.
            lupa.IsEnabled = mostrar;
            Opacidad(lupa, mostrar ? 1 : 0);
            Resorte.Animar((lupa, "escala"), mostrar ? 1 : 0.5, v => lupaEscala.ScaleX = lupaEscala.ScaleY = v, desde: mostrar ? 0.5 : null, rigidez: 420, rebote: 0.35);
        }
        lupa.Opacity = 0;
        lupa.IsEnabled = false;
        if (casilla.IsChecked == true) Lupa(true);
        lupa.Click += async (_, _) => await VerIniciales(cajaIniciales, hojaSinFirmar, viendo = !viendo);
        casilla.Checked += (_, _) => Lupa(true);
        casilla.Unchecked += async (_, _) =>
        {
            Lupa(false);
            if (viendo) await VerIniciales(cajaIniciales, hojaSinFirmar, viendo = false);
        };
        var derecha = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Children = { casilla, lupa, acciones } };
        ranuras[x.Clave] = new(acciones, debajo, despliegue, nombre.Text, lupaGlifo, casilla);
        return new StackPanel { Children = { ConPrevia(izquierda, Hojas(hojas, leyenda), derecha, "Ver el recibo sin firmar", grupo: Derecha), despliegue } };
    }

    // Al tildar «Firmar iniciales», cómo quedarían: un recorte ampliado de la zona de la firma, armado con lo mismo que
    // después se guarda. Hasta ver que la app acierta en todos los formatos de recibo, se firma de a uno y mirando.
    Task VerIniciales(Border caja, Hallazgo h, bool ver) => Desplegar(caja, ver, async () =>
        [Nota("Así quedarían: fijate que las iniciales caigan sobre la línea de la firma."),
         Imagen(await Task.Run(() => RecorteDeLaFirma(h)), () => AbrirConIniciales(h), maxAlto: 220)]);

    // El recibo entero con las iniciales, como se va a guardar: un PDF temporal de esta PC con esa sola hoja.
    static async Task AbrirConIniciales(Hallazgo h)
    {
        var (pdf, _, _, _) = await Task.Run(() => Clientes.ConIniciales(h));
        var carpeta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), AppName)).FullName;
        // Con la hora en el nombre: si el anterior sigue abierto en el visor, no se puede reemplazar.
        var archivo = Path.Combine(carpeta, $"{Path.GetFileNameWithoutExtension(h.Ruta)} - hoja {h.Hoja} con iniciales {DateTime.Now:HHmmss}.pdf");
        await File.WriteAllBytesAsync(archivo, pdf);
        Process.Start(new ProcessStartInfo(archivo) { UseShellExecute = true });
    }

    static BitmapSource HojaConIniciales(Hallazgo h)
    {
        var p = Pdfium.Dibujar(Clientes.ConIniciales(h).Pdf, 0, 220, 2400);
        var b = BitmapSource.Create(p.Ancho, p.Alto, 96, 96, PixelFormats.Bgra32, null, p.Pixeles, p.Ancho * 4);
        b.Freeze();
        return b;
    }

    // La zona de la firma de la hoja ya con las iniciales: el rótulo y lo de encima, con aire a los costados.
    static BitmapSource RecorteDeLaFirma(Hallazgo h)
    {
        var (pdf, firma, anchoPt, altoPt) = Clientes.ConIniciales(h);
        var p = Pdfium.Dibujar(pdf, 0, 220, 4000);
        var escala = p.Ancho / anchoPt;
        int X(double pt) => Math.Clamp((int)(pt * escala), 0, p.Ancho);
        int Y(double pt) => Math.Clamp((int)((altoPt - pt) * escala), 0, p.Alto);
        int x0 = X(firma.Izq - 110), x1 = X(firma.Der + 110), y0 = Y(firma.Arriba + 55), y1 = Y(firma.Abajo - 12);
        int w = x1 - x0, alto = y1 - y0;
        var px = new byte[w * alto * 4];
        for (var y = 0; y < alto; y++) System.Buffer.BlockCopy(p.Pixeles, ((y0 + y) * p.Ancho + x0) * 4, px, y * w * 4, w * 4);
        var b = BitmapSource.Create(w, alto, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        b.Freeze();
        return b;
    }

    static TextBlock TextoEnlace(string texto)
    {
        var t = new TextBlock { Text = texto, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new(0, 4, 0, 4) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "AccentTextFillColorPrimaryBrush");
        return t;
    }

    // Lo que se toca se agranda en el lugar: debajo aparece lo que trae «cargar» (el recibo, cómo va a quedar), a lo
    // ancho del panel. Otro toque lo guarda. «derecha» va al costado y fuera del botón (la casilla de iniciales).
    FrameworkElement ConPrevia(FrameworkElement contenido, Func<Task<List<UIElement>>>? cargar, FrameworkElement? derecha = null,
        string tooltip = "Ver el recibo", double aire = 3, string? grupo = null)
    {
        var grilla = new Grid
        {
            Margin = new(0, aire, 0, aire),
            ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = grupo } },
            RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto } },
        };
        if (derecha is not null)
        {
            Grid.SetColumn(derecha, 1);
            grilla.Children.Add(derecha);
        }
        if (cargar is null)
        {
            grilla.Children.Add(contenido);
            return grilla;
        }
        var adentro = new StackPanel();
        var caja = new Border { Height = 0, ClipToBounds = true, Child = adentro, Margin = new(24, 0, 0, 0) };
        Grid.SetRow(caja, 1);
        Grid.SetColumnSpan(caja, 2);
        var boton = new Button { Style = (Style)FindResource("Llano"), Content = contenido, HorizontalContentAlignment = HorizontalAlignment.Stretch, ToolTip = tooltip };
        AutomationProperties.SetHelpText(boton, tooltip);
        grilla.Children.Add(boton);
        grilla.Children.Add(caja);
        Resorte.Animar((caja, "alto"), 0, v => caja.Height = Math.Max(0, v), desde: 0);
        bool abierta = false, cargada = false;
        boton.Click += async (_, _) =>
        {
            abierta = !abierta;
            if (abierta && !cargada)
            {
                cargada = true;
                adentro.Children.Add(Nota("Cargando…"));
                Medir();
                List<UIElement> cargado;
                try { cargado = await cargar(); }
                catch (Exception ex) { cargado = [Nota($"No pude mostrarlo: {Recibos.Motivo(ex)}")]; }
                adentro.Children.Clear();
                foreach (var c in cargado) adentro.Children.Add(c);
            }
            Medir();
        };
        void Medir()
        {
            adentro.Measure(new Size(Math.Max(200, panelLista.ActualWidth - 24), double.PositiveInfinity));
            Resorte.Animar((caja, "alto"), abierta ? adentro.DesiredSize.Height : 0, v => caja.Height = Math.Max(0, v), rigidez: 260, rebote: 0.1);
        }
        return grilla;
    }

    // Las hojas de un archivo, derechas como las leyó el OCR (a lo sumo tres). Tocar una la abre en tamaño completo. Separar
    // también las usa, con un alto tope: su lista es angosta y una hoja entera no entraba.
    static Func<Task<List<UIElement>>>? Hojas(IReadOnlyList<Hallazgo>? hojas, string? leyenda = null, double maxAlto = double.PositiveInfinity)
    {
        if (hojas is not { Count: > 0 }) return null;
        return async () =>
        {
            var lista = new List<UIElement>();
            if (leyenda is not null) lista.Add(Nota(leyenda));
            foreach (var h in hojas.Take(3))
            {
                var hoja = h;
                lista.Add(Imagen(await Task.Run(() => Previa(hoja)), () => AbrirHoja(hoja), maxAlto));
            }
            if (hojas.Count > 3) lista.Add(Nota($"Y {hojas.Count - 3} hojas más: tocá una para abrir el archivo."));
            return lista;
        };
    }

    static Image Imagen(BitmapSource bmp, Func<Task>? alTocar = null, double maxAlto = double.PositiveInfinity)
    {
        var img = new Image { Source = bmp, Stretch = Stretch.Uniform, Margin = new(0, 4, 0, 4), MaxHeight = maxAlto, HorizontalAlignment = HorizontalAlignment.Left };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
        if (alTocar is null) return img;
        img.Cursor = Cursors.Hand;
        img.ToolTip = "Abrir en tamaño completo";
        img.MouseLeftButtonUp += async (_, _) => await alTocar();
        return img;
    }

    // En tamaño completo, solo esa hoja y derecha. Un escaneo con los firmados de todos juntos, abierto entero, mostraba
    // los recibos de los demás. La hoja se dibuja en una imagen temporal de esta PC, nunca en la carpeta del cliente.
    static async Task AbrirHoja(Hallazgo h)
    {
        var archivo = h.Ruta;
        if (h.Hoja > 0 || h.Lectura.Giro != 0)
        {
            try
            {
                var (px, ancho, alto) = await Task.Run(() => WindowsOcr.Cargar(h.Ruta, h.Hoja, 3200));
                (px, ancho, alto) = Retoque.Girar(px, ancho, alto, h.Lectura.Giro);
                var jpeg = await WindowsOcr.Jpeg(px, ancho, alto);
                // shortcut: las imágenes temporales no se borran; quedan en la carpeta temporal de Windows, que se limpia sola.
                var carpeta = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), AppName)).FullName;
                archivo = Path.Combine(carpeta, $"{Path.GetFileNameWithoutExtension(h.Ruta)}{(h.Hoja > 0 ? $" - hoja {h.Hoja}" : "")}.jpg");
                await File.WriteAllBytesAsync(archivo, jpeg);
            }
            catch { archivo = h.Ruta; } // si no se pudo dibujar, el archivo entero es mejor que nada
        }
        Process.Start(new ProcessStartInfo(archivo) { UseShellExecute = true });
    }

    // La foto o la hoja escaneada, derecha como se leyó y de un tamaño que entra bien en el panel. Congelada: se arma
    // afuera del hilo de la ventana.
    static async Task<BitmapSource> Previa(Hallazgo h)
    {
        var (px, ancho, alto) = await WindowsOcr.Cargar(h.Ruta, h.Hoja, 1400);
        (px, ancho, alto) = Retoque.Girar(px, ancho, alto, h.Lectura.Giro);
        var b = BitmapSource.Create(ancho, alto, 96, 96, PixelFormats.Bgra32, null, px, ancho * 4);
        b.Freeze();
        return b;
    }

    // ---- El letrero ----

    void CartelClientes()
    {
        // Si a alguno le falta algo, se cuentan esos. Los que tienen todo y algo para mirar, solo cuando no le falta a nadie: sumados,
        // «Faltan firmas de 3 clientes» con una sola falta mandaba a buscar las otras dos.
        var conAlgo = porCliente.Values.Where(f => !EsOculto(f) && f.Grupo is 0 or 1).ToList();
        faltanClientes = conAlgo.Count(f => !SoloParaMirar(f)) is > 0 and var faltan ? faltan : conAlgo.Count;
        // Arranca en 1 y rueda hasta los que faltan: empezar en 0 mostraría un «Todos OK» de mentira.
        Resorte.Animar((clientesCartel, "n"), faltanClientes, PintarCartelClientes, desde: Math.Min(1, faltanClientes), rigidez: 90);
        if (clientesCartel.Opacity < 0.99) Aparecer(clientesCartel, clientesCartelAltura, desdeY: 8);
    }

    // En amarillo sin que se sepa de ninguna falta: están todos, o no se pudo leer.
    static bool SoloParaMirar(FilaCliente f) => f.Revision is { Faltan: 0, Firmados: not null } or { Nomina: null };

    void PintarCartelClientes(double valor)
    {
        var k = Math.Max(1, (int)Math.Round(valor));
        // Rojo si a algún cliente le falta un recibo; amarillo si solo faltan firmas; verde si están todos; gris si no
        // hubo nada que revisar.
        // Los ocultos no cuentan.
        var activos = porCliente.Values.Where(f => !EsOculto(f)).ToList();
        var rojo = activos.Any(f => f.Grupo == 0);
        // En amarillo sin que falte ninguna firma: lo único que tienen son recibos de otro mes entre los firmados.
        var soloDeOtroMes = activos.Where(f => f.Grupo == 1).All(SoloParaMirar);
        var paraMirar = soloDeOtroMes && activos.Any(f => f.Grupo == 1 && f.Revision is { ParaMirar.Count: > 0 });
        var (texto, icono, color) = porCliente.Count == 0 ? ("No hay clientes con sueldos", Alerta, 0)
            // Si los ocultó todos la falta de carpeta, el mes todavía no empezó: eso es lo que dice el renglón de abajo.
            : activos.Count == 0 && porCliente.Values.Any(f => ocultos.Contains(f.Nombre)) ? ("Todos los clientes están ocultos", Raya, 3)
            // Un mes sin carpetas (todavía no empezó, o se eligió otro sin querer) no es «Todos OK»: no se revisó nada.
            : activos.All(f => f.Grupo == 3) ? ($"Nada para revisar en {Clientes.NombreMes(mesElegido).ToLowerInvariant()}", Raya, 3)
            : faltanClientes == 0 && valor < 0.5 ? ("Todos OK", Tilde, 2)
            : rojo ? (k == 1 ? "Faltan recibos de 1 cliente" : $"Faltan recibos de {k} clientes", Alerta, 0)
            : paraMirar ? (k == 1 ? "Hay algo para mirar en 1 cliente" : $"Hay algo para mirar en {k} clientes", Alerta, 1)
            : soloDeOtroMes ? (k == 1 ? "Hay recibos de otro mes en 1 cliente" : $"Hay recibos de otro mes en {k} clientes", Alerta, 1)
            : (k == 1 ? "Faltan firmas de 1 cliente" : $"Faltan firmas de {k} clientes", Lapiz, 1);
        clientesCartelTexto.Text = texto;
        if (clientesCartelIcono.Text != icono)
        {
            clientesCartelIcono.Text = icono;
            Resorte.Animar((clientesCartelIcono, "escala"), 1, v => clientesCartelIconoEscala.ScaleX = clientesCartelIconoEscala.ScaleY = v, desde: 0.4, rigidez: 420, rebote: 0.4);
        }
        Opacidad(clientesCartelAmarillo, color == 1 ? 1 : 0);
        Opacidad(clientesCartelVerde, color == 2 ? 1 : 0);
        Opacidad(clientesCartelGris, color == 3 ? 1 : 0);
        // El texto va con la letra de siempre: el color está en el círculo. Sobre el amarillo, la marca oscura para que se lea.
        clientesCartelIcono.Foreground = color == 1 ? TintaOscura : Brushes.White;
    }

    // ---- Los ocultos ----

    // El ojo de la barra. Abierto, cada cliente muestra el suyo a la izquierda del círculo, uno tras otro, y los ocultos
    // vuelven apagados y con el ojo cerrado. Al cerrarlo, los de ojo cerrado se van y los vecinos corren a ocupar el lugar.
    void VerOjos(bool ver)
    {
        if (viendoOjos == ver) return;
        viendoOjos = ver;
        PintarOjoBarra(animar: true);
        var i = 0;
        foreach (var f in porCliente.Values.OrderBy(f => f.Orden))
        {
            var fila = f;
            var oculto = EsOculto(f);
            // Escalonados los que se ven: a partir del renglón catorce entran todos juntos.
            if (!oculto || ver) i++;
            Luego(Math.Min(i, 14) * 25, () => Resorte.Animar((fila.OjoCaja, "ancho"), viendoOjos ? 32 : 0, v => fila.OjoCaja.Width = Math.Max(0, v),
                rigidez: 320, rebote: 0.2));
            fila.Ojo.IsTabStop = ver;
            if (!oculto) continue;
            if (ver)
            {
                fila.El.Visibility = Visibility.Visible;
                Opacidad(fila.El, 1, desde: 0);
            }
            else Opacidad(fila.El, 0, alTerminar: () => { if (!viendoOjos && EsOculto(fila)) fila.El.Visibility = Visibility.Collapsed; });
        }
        // Si el que muestra el panel se ocultó, el panel se cierra con él.
        if (!ver && elegida is { } e && EsOculto(e)) CerrarPanel();
        Acomodar();
    }

    // El ojo de un cliente: abierto si se ve, cerrado si está oculto. El oculto queda apagado mientras se ven todos.
    void PintarOjo(FilaCliente f, bool animar)
    {
        var oculto = EsOculto(f);
        Tachar(f.OjoRaya, oculto, animar);
        // El que se oculta solo no se puede volver a mostrar: sin carpeta del mes no hay nada que revisar.
        var solo = sinCarpeta.Contains(f.Ruta);
        f.Ojo.IsEnabled = !solo;
        ToolTipService.SetShowOnDisabled(f.Ojo, true);
        var antes = Clientes.NombreMes(mesElegido == 1 ? 12 : mesElegido - 1).ToLowerInvariant();
        var sinFirmar = oculto && sinFirmas.Contains(f.Ruta) && !ocultos.Contains(f.Nombre);
        f.Ojo.ToolTip = solo ? $"Sin carpeta de {Clientes.NombreMes(mesElegido).ToLowerInvariant()}: se oculta solo"
            : sinFirmar ? $"Sin firmados en {antes} ni en {Clientes.NombreMes(mesElegido).ToLowerInvariant()}: se oculta solo. Tocalo para mostrarlo en este mes"
            : oculto ? "Oculto en este mes: tocalo para volver a mostrarlo" : "Ocultarlo en este mes: no se lee ni se cuenta";
        // Y su renglón dice por qué, como el que no tiene carpeta del mes: como no se revisa, quedaba con el punto azul y nada
        // más, sin que se supiera por qué no estaba.
        var desde = $"sin firmados desde {antes}";
        if (f.Revision is null && f.PorLeer == 0)
        {
            if (sinFirmar) f.Detalle.Text = desde;
            else if (f.Detalle.Text == desde) f.Detalle.Text = "";
            f.Detalle.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        }
        AutomationProperties.SetName(f.Ojo, $"{(oculto ? "Mostrar" : "Ocultar")} {f.Nombre}");
        if (!animar)
        {
            f.Boton.Opacity = oculto ? 0.45 : 1;
            return;
        }
        Opacidad(f.Boton, oculto ? 0.45 : 1);
        Resorte.Animar((f.OjoEscala, "escala"), 1, v => f.OjoEscala.ScaleX = f.OjoEscala.ScaleY = v, desde: 0.5, rigidez: 420, rebote: 0.4);
    }

    // El ojo de la barra: cerrado o abierto, y al lado cuántos hay ocultos, para que ninguno quede olvidado.
    void PintarOjoBarra(bool animar)
    {
        Tachar(ojoRaya, !viendoOjos, animar);
        if (animar) Resorte.Animar((ojoEscala, "escala"), 1, v => ojoEscala.ScaleX = ojoEscala.ScaleY = v, desde: 0.5, rigidez: 420, rebote: 0.4);
        var cuantos = porCliente.Values.Count(EsOculto);
        ojoCuantos.Text = cuantos == 1 ? "1 oculto" : $"{cuantos} ocultos";
        ojoCuantos.Visibility = cuantos > 0 ? Visibility.Visible : Visibility.Collapsed;
        ojo.ToolTip = viendoOjos ? "Listo: los de ojo cerrado se ocultan"
            : cuantos > 0 ? "Ver los ocultos y elegir cuáles ocultar en este mes" : "Elegir clientes para ocultar en este mes";
        AutomationProperties.SetName(ojo, viendoOjos ? "Terminar de elegir los ocultos" : "Elegir los clientes ocultos");
    }

    // La raya del ojo cerrado, encima del ojo abierto: al cerrarlo se dibuja de punta a punta, y al abrirlo se recoge. Va
    // aparte del glifo porque el del ojo tachado («Hide», ED1A) no está en la Segoe MDL2 de Windows 10: en la PC de la
    // oficina el ojo cerrado era un rectángulo vacío (21/11/2026). El abierto (E890) sí está en las dos.
    static void Tachar(Formas.Line raya, bool cerrado, bool animar)
    {
        void Poner(double p)
        {
            raya.X2 = raya.X1 + 12 * p;
            raya.Y2 = raya.Y1 + 12 * p;
            raya.Opacity = Math.Clamp(p * 4, 0, 1); // sin largo, la punta redonda dejaría un punto
        }
        var destino = cerrado ? 1 : 0;
        if (animar) Resorte.Animar((raya, "raya"), destino, Poner, rigidez: 380, rebote: 0.1);
        else
        {
            Poner(destino);
            Resorte.Animar((raya, "raya"), destino, Poner, desde: destino);
        }
    }

    // Tocar el ojo de un cliente lo oculta o lo vuelve a mostrar, y queda guardado en el mes. El que vuelve se lee si
    // todavía no se leyó.
    void CambiarOculto(FilaCliente f)
    {
        if (EsOculto(f))
        {
            ocultos.Remove(f.Nombre);
            if (sinFirmas.Contains(f.Ruta)) mostrados.Add(f.Nombre);
        }
        // El que se mostró sin tener firmados vuelve a ocultarse solo.
        else if (!mostrados.Remove(f.Nombre) || !sinFirmas.Contains(f.Ruta)) ocultos.Add(f.Nombre);
        try
        {
            var archivo = OcultosFile(mesElegido, anioElegido);
            Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
            File.WriteAllLines(archivo, ocultos.Order(StringComparer.OrdinalIgnoreCase).Concat(mostrados.Order(StringComparer.OrdinalIgnoreCase).Select(n => $"+{n}")));
        }
        catch { } // si no se puede guardar, vale para esta vez
        PintarOjo(f, animar: true);
        PintarOjoBarra(animar: false);
        if (resumenListo) CartelClientes();
        if (!EsOculto(f)) _ = LeerLosQueVolvieron();
    }

    // Los que se volvieron a mostrar y la primera pasada ya dejó atrás (los que todavía no alcanzó los lee ella): de a uno,
    // con su turno, y con la lectura a fondo de sus hojas difíciles.
    async Task LeerLosQueVolvieron()
    {
        if (memoria is not { } mem) return;
        var g = generacionClientes;
        var corte = corteClientes?.Token ?? CancellationToken.None;
        var (mes, anio) = (mesElegido, anioElegido);
        // Los que esperan su turno con el OCR (PorLeer) los lee la revisión, en orden.
        foreach (var f in porCliente.Values.Where(f => f.Revision is null && f.PorLeer == 0 && !EsOculto(f) && !porRevisar.Contains(f.Ruta) && f != leyendo).OrderBy(f => f.Orden).ToList())
        {
            try { await turnoLectura.WaitAsync(corte); }
            catch (OperationCanceledException) { return; }
            try
            {
                if (g != generacionClientes || EsOculto(f) || f.Revision is not null) continue;
                Rueda(f, true);
                leyendo = f;
                var r = await Task.Run(() => Clientes.Revisar(f.Ruta, mes, anio, ocr, lector, mem, _ => { }, corte, Huella), corte);
                if (g != generacionClientes) return;
                ResolverCliente(f, r);
                if (f.Dificiles > 0 && lectorAFondo is { } aFondo)
                {
                    await Task.Run(() => Clientes.Profundizar(r, aFondo, mem, _ => { }, corte, Huella), corte);
                    r = await Task.Run(() => Clientes.Revisar(f.Ruta, mes, anio, ocr, lector, mem, _ => { }, corte, Huella), corte);
                    if (g != generacionClientes) return;
                    ResolverCliente(f, r);
                }
                _ = Task.Run(mem.Guardar);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { if (g == generacionClientes) EstadoClientes($"⚠ {f.Nombre}: {Recibos.Motivo(ex)}"); }
            finally
            {
                if (leyendo == f) leyendo = null;
                Rueda(f, false);
                turnoLectura.Release();
            }
            if (resumenListo) CartelClientes();
        }
    }

    // ---- El panel de la derecha ----

    // Cambia lo que muestra el panel. Si ya estaba abierto, lo nuevo entra subiendo apenas sobre lo viejo; si estaba
    // cerrado, entra con el panel.
    void Llenar(string titulo, string subtitulo, string? icono, Action<UIElementCollection> armar)
    {
        panelTitulo.Text = titulo;
        panelSubtitulo.Text = subtitulo;
        Icono(icono, null);
        panelLista.Children.Clear();
        armar(panelLista.Children);
        panelDesplazar.ScrollToTop();
        if (muestra == Muestra.Nada) return;
        Opacidad(panelLista, 1, desde: 0);
        Resorte.Animar((panelLista, "y"), 0, v => panelListaCorrida.Y = v, desde: 12, rigidez: 300, rebote: 0.15);
    }

    void Icono(string? glifo, Brush? color)
    {
        panelIcono.Visibility = glifo is null ? Visibility.Collapsed : Visibility.Visible;
        if (glifo is null) return;
        panelIcono.Text = glifo;
        if (color is null) panelIcono.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        else panelIcono.Foreground = color;
        Resorte.Animar((panelIcono, "escala"), 1, v => panelIconoEscala.ScaleX = panelIconoEscala.ScaleY = v, desde: 0.4, rigidez: 420, rebote: 0.4);
    }

    // El panel crece desde el borde de la lista y la ventana se agranda hacia la derecha para hacerle lugar (si no hay
    // lugar, se corre lo justo). La ventana toma su ancho de una vez, como el alto en CambiarVista.
    void AbrirPanel(Muestra que)
    {
        var estaba = muestra != Muestra.Nada;
        muestra = que;
        if (estaba) return;
        var area = SystemParameters.WorkArea;
        panelCaja.Width = AnchoDelPanel;
        Estirable(true);
        var anchoVentana = AnchoSeparar + AnchoDelPanel + Marco();
        Width = anchoVentana;
        var izquierda = Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - anchoVentana));
        if (Math.Abs(izquierda - Left) > 0.5) Resorte.Animar((this, "izquierda"), izquierda, v => Left = v, desde: Left, rigidez: 170, rebote: 0.08);
        Resorte.Animar((panel, "ancho"), AnchoDelPanel, v => panel.Width = Math.Max(0, v), rigidez: 260, rebote: 0.12);
        Resorte.Animar((panelCaja, "x"), 0, v => panelCorrida.X = v, desde: -AnchoDelPanel * 0.3, rigidez: 260, rebote: 0.12);
        Opacidad(panelCaja, 1, desde: 0);
    }

    // Se guarda por donde salió, hacia la lista, y la ventana vuelve a su ancho al terminar. «deUna», sin viaje: al
    // cambiar de vista, que ya se lleva todo.
    void CerrarPanel(bool deUna = false)
    {
        if (muestra == Muestra.Nada || guardando) return;
        muestra = Muestra.Nada;
        MarcarElegida(null);
        if (deUna)
        {
            Resorte.Animar((panel, "ancho"), 0, v => panel.Width = Math.Max(0, v), desde: 0);
            Estirable(enClientes);
            Width = AnchoSeparar + Marco();
            return;
        }
        Resorte.Animar((panelCaja, "x"), -AnchoDelPanel * 0.3, v => panelCorrida.X = v, rigidez: 260, rebote: 0.05);
        Opacidad(panelCaja, 0);
        Resorte.Animar((panel, "ancho"), 0, v => panel.Width = Math.Max(0, v), rigidez: 260, rebote: 0.05, alLlegar: () =>
        {
            if (muestra != Muestra.Nada) return;
            Estirable(enClientes);
            Width = AnchoSeparar + Marco();
        });
    }

    // La carpeta que abre y copia el pie del panel: la del cliente elegido, o la de descargas.
    string? CarpetaDelPanel() => panelDeDescargas ? carpetaDescargas : elegida?.Revision is { } r ? r.Firmados ?? r.CarpetaMes : null;

    // ---- Guardar ----

    async Task AbrirGuardar()
    {
        if (guardando || planeando) return;
        planeando = true;
        var filas = porCliente.Values.Where(f => f.Revision is not null && !EsOculto(f)).ToList();
        var porFila = filas.ToDictionary(f => f, ElegidosDe);
        var llevar = malUbicados.ToHashSet(StringComparer.OrdinalIgnoreCase);
        guardarTexto.Text = "Armando la lista…";
        List<(FilaCliente Fila, Escritura E)> nuevo;
        try
        {
            // Planear mira en la carpeta de los clientes qué existe ya: afuera del hilo de la ventana.
            nuevo = await Task.Run(() => filas.SelectMany(f => Clientes.Planear(f.Revision!, porFila[f], llevar).Select(e => (f, e))).ToList());
        }
        catch (Exception ex)
        {
            guardarTexto.Text = Recibos.Motivo(ex);
            Luego(2600, () => { if (!guardando) guardarTexto.Text = TextoGuardar; });
            return;
        }
        finally
        {
            planeando = false;
        }
        guardarTexto.Text = TextoGuardar;
        if (nuevo.Count == 0)
        {
            guardarTexto.Text = "No hay nada para guardar";
            Luego(2200, () => { if (!guardando) guardarTexto.Text = TextoGuardar; });
            return;
        }

        // Arriba, el resumen: con doscientas cosas, lo que importa se lee de un vistazo.
        string Cuantos(Accion a, string uno, string varios) => nuevo.Count(p => p.E.Accion == a) is var n and > 0 ? (n == 1 ? uno : $"{n} {varios}") : "";
        var partes = new[]
        {
            Cuantos(Accion.Corregido, "1 firmado corregido", "firmados corregidos"),
            Cuantos(Accion.Iniciales, "1 con iniciales", "con iniciales"),
            Cuantos(Accion.ASuMes, "1 llevado a su mes", "llevados a su mes"),
            Cuantos(Accion.Acomodar, "1 mal ubicado apartado", "mal ubicados apartados"),
            Cuantos(Accion.AltaOBaja, "1 alta o baja firmada", "altas y bajas firmadas"),
            Cuantos(Accion.Consolidado, "1 consolidado", "consolidados"),
            Cuantos(Accion.Lista, "1 lista de faltantes", "listas de faltantes"),
            Cuantos(Accion.Carpeta, "1 carpeta nueva", "carpetas nuevas"),
        }.Where(s => s.Length > 0);
        var clientes = nuevo.Select(p => p.Fila).Distinct().Count();
        plan = [];
        panelDeDescargas = false;
        MarcarElegida(null);
        Llenar(nuevo.Count == 1 ? $"Se guardará 1 cosa en {Donde}" : $"Se guardarán {nuevo.Count} cosas en {Donde}",
            $"{(clientes == 1 ? "En 1 cliente" : $"En {clientes} clientes")}: {string.Join(" · ", partes)}.", Disquete, lista =>
            {
                foreach (var g in nuevo.GroupBy(p => p.Fila))
                {
                    var titulo = new TextBlock { Text = g.Key.Revision!.Cliente, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new(0, 10, 0, 3) };
                    titulo.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
                    lista.Add(titulo);
                    var cliente = g.Key;
                    ArmarPlan(cliente.Revision!, g.Select(p => p.E).ToList(), el => lista.Add(el), (e, marca, texto) => plan.Add((cliente, e, marca, texto)));
                }
            });
        pieGuardar.Visibility = Visibility.Visible;
        pieGuardarTexto.Text = "No se borra ningún archivo. Lo que ya existe queda como está; al consolidado que le falta alguien solo se le sumarán hojas al final.";
        pieCliente.Visibility = Visibility.Collapsed;
        guardarSi.IsEnabled = guardarNo.IsEnabled = true;
        guardarNo.Content = "Cancelar";
        AbrirPanel(Muestra.Guardar);
    }

    // Guarda lo de todos los clientes (el botón de abajo) o lo de uno (su panel). La lista que se escribe es la que
    // se está viendo, renglón por renglón.
    async Task Guardar(List<(FilaCliente Fila, Escritura E, TextBlock Marca, TextBlock Texto)> cuales, bool deUnCliente)
    {
        if (guardando || cuales.Count == 0) return;
        guardando = true;
        guardarSi.IsEnabled = guardarNo.IsEnabled = panelCerrar.IsEnabled = guardarCliente.IsEnabled = false;
        int hechos = 0, fallas = 0;
        var g0 = generacionClientes;
        foreach (var g in cuales.GroupBy(p => p.Fila).ToList())
        {
            var fila = g.Key;
            var r = fila.Revision!;
            // Primero la carpeta y los recibos; la lista al final, con el cliente revisado de nuevo: así ya cuenta
            // lo que se acaba de guardar. Revisarlo es rápido: lo leído está en la memoria, y lo nuevo trae el
            // CUIL en las palabras clave.
            foreach (var p in g.Where(p => p.E.Accion != Accion.Lista)) await Uno(p, r);
            Revision nueva;
            try { nueva = await Task.Run(() => Clientes.Revisar(fila.Ruta, r.Mes, r.Anio, ocr, lector, memoria!, _ => { }, CancellationToken.None, Huella)); }
            // Lo guardado, guardado está. Sin esto, un corte de la red justo acá podía cerrar la app con el guardado a medias.
            catch (Exception ex)
            {
                fallas++;
                EstadoClientes($"⚠ {fila.Nombre}: {Recibos.Motivo(ex)}");
                continue;
            }
            foreach (var p in g.Where(p => p.E.Accion == Accion.Lista)) await Uno(p, nueva);
            if (g0 == generacionClientes) ResolverCliente(fila, nueva);
        }

        async Task Uno((FilaCliente Fila, Escritura E, TextBlock Marca, TextBlock Texto) p, Revision r)
        {
            panelSubtitulo.Text = $"Guardando {hechos + fallas + 1} de {cuales.Count}…";
            try
            {
                await Task.Run(() => Clientes.Escribir(p.E, r, WindowsOcr.Corregir));
                hechos++;
                Marcar(p.Marca, ok: true);
            }
            catch (Exception ex)
            {
                fallas++;
                Marcar(p.Marca, ok: false);
                // En el renglón de un empleado, la nota de abajo puede estar vacía y escondida.
                p.Texto.Text = p.Texto.Text.Length > 0 ? $"{p.Texto.Text} · no se pudo: {Recibos.Motivo(ex)}" : $"no se pudo: {Recibos.Motivo(ex)}";
                p.Texto.Visibility = Visibility.Visible;
                p.Texto.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
            }
        }

        _ = Task.Run(memoria!.Guardar);
        // El destino no se ve: el panel mismo se vuelve la confirmación.
        panelTitulo.Text = fallas == 0
            ? hechos == 1 ? $"Guardé 1 cosa en {Donde}" : $"Guardé {hechos} cosas en {Donde}"
            : $"Guardé {hechos}; {fallas} no se pudieron";
        panelSubtitulo.Text = fallas == 0 ? "Cada archivo quedó en su carpeta." : "Las que no se pudieron están marcadas en la lista.";
        Icono(fallas == 0 ? Tilde : Alerta, fallas == 0 ? Verde : Rojo);
        if (g0 == generacionClientes)
        {
            Acomodar();
            CartelClientes();
        }
        guardando = false;
        panelCerrar.IsEnabled = true;
        if (deUnCliente)
        {
            // El panel del cliente vuelve a mostrar su estado, ya con lo guardado.
            var f = cuales[0].Fila;
            Luego(fallas == 0 ? 2400 : 6000, () => { if (elegida == f && muestra == Muestra.Cliente && !guardando) MostrarCliente(f); });
            return;
        }
        // Si salió todo, el panel se cierra solo; con fallas queda abierto para leerlas.
        if (fallas == 0) Luego(2400, () => { if (muestra == Muestra.Guardar) CerrarPanel(); });
        else
        {
            guardarNo.Content = "Cerrar";
            guardarNo.IsEnabled = true;
        }
    }

    // Cada renglón de la lista acusa recibo al guardarse: el punto se vuelve tilde, o alerta si falló.
    void Marcar(TextBlock marca, bool ok)
    {
        var escala = new ScaleTransform();
        marca.RenderTransform = escala;
        marca.FontFamily = (FontFamily)FindResource("Iconos");
        marca.FontSize = 10;
        marca.Text = ok ? Tilde : Alerta;
        marca.Foreground = ok ? Verde : Rojo;
        Resorte.Animar((marca, "escala"), 1, v => escala.ScaleX = escala.ScaleY = v, desde: 0.3, rigidez: 420, rebote: 0.4);
    }
}
