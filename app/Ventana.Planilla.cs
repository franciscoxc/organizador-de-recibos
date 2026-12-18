using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using UglyToad.PdfPig;

// La planilla de la ART para InfoControl (ver Planilla): el botón de al lado de «Guardar…» abre a la derecha quiénes van al
// certificado de cada cliente y quiénes no, y se guarda como un Excel nuevo donde se elija. No escribe nada más.
public partial class Ventana
{
    const string Tabla = "";
    List<Planilla.Hoja> hojasPlanilla = [];
    (int Mes, int Anio) mesPlanilla;
    string? carpetaPlanilla;
    int generacionPlanilla;

    async Task AbrirPlanilla()
    {
        if (guardando) return;
        var g = ++generacionPlanilla;
        var (mes, anio) = mesPlanilla = (mesElegido, anioElegido);
        var nombreMes = Clientes.NombreMes(mes).ToLowerInvariant();
        hojasPlanilla = [];
        panelDeDescargas = false;
        MarcarElegida(null);
        pieGuardar.Visibility = pieCliente.Visibility = Visibility.Collapsed;
        Llenar($"Planilla de la ART de {nombreMes}", "Buscando los clientes de InfoControl…", Tabla, _ => { });
        AbrirPanel(Muestra.Planilla);
        bool Sigue() => g == generacionPlanilla && muestra == Muestra.Planilla;

        if (raizActual is not { } raiz || memoria is not { } mem || memoriaDe != (mes, anio))
        {
            panelSubtitulo.Text = "Esperá a que aparezcan los clientes del mes y probá de nuevo.";
            return;
        }
        var ic = await Task.Run(() => Planilla.CarpetaInfoControl(raiz));
        if (!Sigue()) return;
        if (ic is null)
        {
            panelSubtitulo.Text = "No encontré la carpeta de InfoControl: la busco al lado de la de los clientes, con «INFO CONTROL» en el nombre.";
            return;
        }
        carpetaPlanilla = ic;
        var clientes = porCliente.Keys.ToList();
        var cruce = await Task.Run(() => Planilla.Cruzar(Planilla.DeInfoControl(ic), clientes));
        if (!Sigue()) return;
        var suyos = cruce.Values.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase).ToList();
        var sinCarpeta = cruce.Where(c => c.Value is null).Select(c => Path.GetFileName(c.Key)).Order(StringComparer.CurrentCultureIgnoreCase).ToList();

        // Lo que ya revisó la pestaña sirve tal cual; los ocultos no se leen allá, y acá se leen rápido, sin las fotos.
        var hojas = new List<Planilla.Hoja>();
        var sinNomina = new List<string>();
        for (var i = 0; i < suyos.Count; i++)
        {
            var ruta = suyos[i];
            panelSubtitulo.Text = $"Leyendo las nóminas: {i + 1} de {suyos.Count} · {Path.GetFileName(ruta)}";
            var r = porCliente.TryGetValue(ruta, out var f) && f.Revision is { } hecha && hecha.Mes == mes && hecha.Anio == anio ? hecha : null;
            if (r is null)
                try { r = await Task.Run(() => Clientes.Revisar(ruta, mes, anio, ocr, null, mem, _ => { }, CancellationToken.None, Huella)); }
                catch (Exception ex) when (ex is not OperationCanceledException) { } // la unidad que se cortó: queda sin nómina
            if (!Sigue()) return;
            if (r?.Nomina is null) sinNomina.Add(Path.GetFileName(ruta));
            else hojas.Add(Planilla.Armar(r));
        }
        hojasPlanilla = hojas;

        var van = hojas.Sum(h => h.Filas.Count(x => x.Va));
        var noVan = hojas.Sum(h => h.Afuera.Count);
        Llenar($"Planilla de la ART de {nombreMes}",
            $"{hojas.Count} {(hojas.Count == 1 ? "cliente" : "clientes")} · {van} {(van == 1 ? "empleado" : "empleados")}{(noVan > 0 ? $" · {noVan} de la nómina no van" : "")}",
            Tabla, lista =>
            {
                TextBlock Cliente(string nombre)
                {
                    var t = new TextBlock { Text = nombre, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new(0, 8, 0, 2), TextWrapping = TextWrapping.Wrap };
                    t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
                    return t;
                }
                // Primero lo que necesita una decisión, después lo que la app dejó afuera y por qué, y al final la lista.
                if (hojas.Any(h => h.Filas.Any(x => !x.Va)))
                {
                    lista.Add(Seccion("Se fueron en el mes: ¿van?"));
                    lista.Add(Nota("Quedan en la planilla sin «SI». Si alguno va, escribilo en el Excel."));
                    foreach (var h in hojas.Where(h => h.Filas.Any(x => !x.Va)))
                    {
                        lista.Add(Cliente(h.Cliente));
                        foreach (var x in h.Filas.Where(x => !x.Va)) lista.Add(Nota($"{x.Nombre} · {x.Novedad}"));
                    }
                }
                if (noVan > 0)
                {
                    lista.Add(Seccion("No van en el certificado"));
                    lista.Add(Nota("Están en la nómina solo por la liquidación final, o por un mes regularizado con el PER: ya no trabajan ahí. No figuran en la planilla."));
                    foreach (var h in hojas.Where(h => h.Afuera.Count > 0))
                    {
                        lista.Add(Cliente(h.Cliente));
                        foreach (var a in h.Afuera) lista.Add(Nota($"{a.Nombre} · {a.PorQue}"));
                    }
                }
                lista.Add(Seccion("En la planilla"));
                foreach (var h in hojas)
                {
                    var cuantos = h.Filas.Count(x => x.Va);
                    var altas = h.Filas.Count(x => x.Va && x.Novedad is not null);
                    lista.Add(Nota($"{h.Cliente} · {cuantos} {(cuantos == 1 ? "empleado" : "empleados")}{(altas > 0 ? $", {altas} {(altas == 1 ? "alta" : "altas")} del mes" : "")}"));
                }
                if (sinNomina.Count + sinCarpeta.Count > 0) lista.Add(Seccion("Quedan afuera"));
                if (sinNomina.Count > 0) lista.Add(Nota($"Sin la nómina de {nombreMes}: {string.Join(", ", sinNomina)}."));
                if (sinCarpeta.Count > 0)
                    lista.Add(Nota($"En InfoControl, sin una carpeta de sueldos con el mismo nombre: {string.Join(", ", sinCarpeta)}. Si es un cliente, igualá los nombres de las dos carpetas."));
            });
        pieGuardar.Visibility = Visibility.Visible;
        pieGuardarTexto.Text = "Se guarda como un Excel nuevo, donde elijas, y se abre. No cambia nada en las carpetas de los clientes.";
        guardarSi.IsEnabled = hojas.Count > 0;
        guardarNo.IsEnabled = true;
        guardarNo.Content = "Cancelar";
    }

    // Donde elija quien la guarda (Windows pregunta antes de reemplazar un archivo), y se abre: así se ve que llegó.
    async Task GuardarPlanilla()
    {
        if (hojasPlanilla.Count == 0) return;
        var (mes, anio) = mesPlanilla;
        var d = new SaveFileDialog
        {
            Title = "Guardar la planilla de la ART", FileName = Planilla.Archivo(mes, anio), DefaultExt = ".xlsx",
            Filter = "Libro de Excel (*.xlsx)|*.xlsx", OverwritePrompt = true, InitialDirectory = carpetaPlanilla ?? "",
        };
        if (d.ShowDialog(this) != true) return;
        var libro = Planilla.Libro(mes, anio, hojasPlanilla, DateTime.Now);
        try { await File.WriteAllBytesAsync(d.FileName, libro); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            panelSubtitulo.Text = ex is IOException ? "No pude guardarla: si ese archivo está abierto en Excel, cerralo y probá de nuevo."
                : "No pude guardarla ahí: no hay permiso para escribir en esa carpeta.";
            return;
        }
        panelSubtitulo.Text = $"Guardada: {Path.GetFileName(d.FileName)}";
        Icono(Tilde, Verde);
        try { Process.Start(new ProcessStartInfo(d.FileName) { UseShellExecute = true }); }
        catch { } // sin Excel en esta PC: queda guardada igual
        Luego(2400, () => { if (muestra == Muestra.Planilla) CerrarPanel(); });
    }

    // El certificado de cobertura del mes contra la nómina, en los clientes de InfoControl (ver Planilla.Certificado): lo
    // que armó con la planilla quien hace los certificados. Corre fuera de la ventana; nada si el cliente no está en InfoControl.
    static List<AvisoArt> Cobertura(string cliente, Revision r, string? raiz, List<string> clientes)
    {
        if (raiz is null || r.Nomina is null || Planilla.CarpetaInfoControl(raiz) is not { } ic) return [];
        var suya = Planilla.Cruzar(Planilla.DeInfoControl(ic), clientes).FirstOrDefault(c => string.Equals(c.Value, cliente, StringComparison.OrdinalIgnoreCase)).Key;
        if (suya is null) return [];
        var mes = Clientes.NombreMes(r.Mes).ToLowerInvariant();
        if (Planilla.Certificado(suya, r.Mes, r.Anio) is not { } pdf)
            return [new($"Todavía no está el certificado de cobertura de {mes} en InfoControl.", $"sin el certificado de {mes}", Gravedad.Ninguna)];
        string texto;
        try
        {
            using var d = PdfDocument.Open(pdf);
            texto = string.Join(" ", d.GetPages().SelectMany(p => p.GetWords()).Select(w => w.Text));
        }
        catch { return [new($"No pude abrir el certificado de cobertura de {mes}: {Path.GetFileName(pdf)}.", "", Gravedad.Atencion)]; }
        var cubiertos = Planilla.Cubiertos(texto, r.Nomina.Cuit);
        // Escaneado: sin texto no hay CUIL que comparar, y decir que faltan todos sería mentira.
        if (cubiertos.Count == 0) return [new($"El certificado de cobertura de {mes} es una imagen: no lo puedo comparar con la nómina.", "", Gravedad.Ninguna)];
        var (faltan, deMas) = Planilla.Comparar(Planilla.Armar(r), cubiertos);
        List<AvisoArt> avisos = [faltan.Count == 0
            ? new($"Certificado de cobertura de {mes}: están todos los de la nómina.", "", Gravedad.Ninguna)
            : new($"Faltan en el certificado de cobertura de {mes}: {string.Join(", ", faltan.Select(x => x.Nombre))}.",
                faltan.Count == 1 ? "falta 1 en el certificado" : $"faltan {faltan.Count} en el certificado", Gravedad.Grave)];
        if (deMas > 0) avisos.Add(new(deMas == 1 ? "El certificado cubre además a 1 persona que no está en la nómina."
            : $"El certificado cubre además a {deMas} personas que no están en la nómina.", "", Gravedad.Ninguna));
        return avisos;
    }
}
