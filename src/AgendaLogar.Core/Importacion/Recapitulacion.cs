using AgendaLogar.Core.Dominio;
using ClosedXML.Excel;

namespace AgendaLogar.Core.Importacion;

/// <summary>
/// Excel con todos los clientes únicos de todos los cuadrantes, para revisarlos antes de cargarlos.
/// Hoja "Clientes" (uno por fila) y hoja "Resumen" (totales por tipo y por empleado).
/// </summary>
public static class Recapitulacion
{
    public static void Guardar(IReadOnlyList<ClienteConsolidado> clientes, Stream destino)
    {
        using var libro = new XLWorkbook();
        var turquesa = XLColor.FromHtml("#1BA3BC");

        // ---- Clientes ----
        var ws = libro.AddWorksheet("Clientes");
        string[] cabecera = { "Nº", "NOMBRE", "NIF", "NIF VÁLIDO", "TIPO", "ALTA", "BAJA", "MODELOS", "EMPLEADO", "CUADRANTES", "AVISOS" };
        for (var c = 0; c < cabecera.Length; c++)
        {
            var celda = ws.Cell(1, c + 1);
            celda.Value = cabecera[c];
            celda.Style.Font.Bold = true;
            celda.Style.Font.FontColor = XLColor.White;
            celda.Style.Fill.BackgroundColor = turquesa;
        }

        var ordenados = clientes
            .OrderBy(c => c.Tipo)
            .ThenBy(c => TextoBusqueda.Normalizar(c.Nombre), StringComparer.Ordinal)
            .ToList();
        for (var i = 0; i < ordenados.Count; i++)
        {
            var c = ordenados[i];
            var f = i + 2;
            ws.Cell(f, 1).Value = i + 1;
            ws.Cell(f, 2).Value = c.Nombre;
            ws.Cell(f, 3).Value = c.Nif;
            ws.Cell(f, 4).Value = c.NifValido ? "Sí" : "No";
            ws.Cell(f, 5).Value = c.TipoTexto;
            ws.Cell(f, 6).Value = c.FechaAlta.ToDateTime(TimeOnly.MinValue);
            ws.Cell(f, 6).Style.DateFormat.Format = "dd/mm/yyyy";
            if (c.FechaBaja is DateOnly b)
            {
                ws.Cell(f, 7).Value = b.ToDateTime(TimeOnly.MinValue);
                ws.Cell(f, 7).Style.DateFormat.Format = "dd/mm/yyyy";
            }
            ws.Cell(f, 8).Value = c.ModelosTexto;
            ws.Cell(f, 9).Value = c.EmpleadosTexto;
            ws.Cell(f, 10).Value = string.Join("; ", c.Origenes);
            ws.Cell(f, 11).Value = string.Join(" ", c.Avisos);
            if (c.Avisos.Count > 0 || !c.NifValido)
                ws.Range(f, 1, f, cabecera.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#FCEDEB");
        }
        ws.SheetView.FreezeRows(1);
        ws.Range(1, 1, Math.Max(1, ordenados.Count + 1), cabecera.Length).SetAutoFilter();
        ws.Columns().AdjustToContents();
        ws.Column(10).Width = Math.Min(ws.Column(10).Width, 60);
        ws.Column(11).Width = Math.Min(Math.Max(ws.Column(11).Width, 30), 100);

        // ---- Resumen ----
        var r = libro.AddWorksheet("Resumen");
        r.Cell(1, 1).Value = "RECAPITULACIÓN DE CLIENTES DE LOS CUADRANTES";
        r.Cell(1, 1).Style.Font.Bold = true;
        r.Cell(1, 1).Style.Font.FontSize = 14;

        var filas = new List<(string, int)>
        {
            ("Total de clientes", clientes.Count),
            ("Personas físicas", clientes.Count(c => c.Tipo == TipoCliente.Fisica)),
            ("Sociedades", clientes.Count(c => c.Tipo == TipoCliente.Sociedad)),
            ("De baja", clientes.Count(c => c.FechaBaja is not null)),
            ("Sin NIF o con NIF no válido", clientes.Count(c => !c.NifValido)),
            ("Con avisos para revisar", clientes.Count(c => c.Avisos.Count > 0)),
        };
        var fila = 3;
        foreach (var (texto, n) in filas)
        {
            r.Cell(fila, 1).Value = texto;
            r.Cell(fila, 2).Value = n;
            fila++;
        }

        fila++;
        r.Cell(fila, 1).Value = "Por empleado";
        r.Cell(fila, 1).Style.Font.Bold = true;
        fila++;
        foreach (var g in clientes
                     .GroupBy(c => c.Empleados.Count == 0 ? "(sin empleado)" : c.Empleados.Count > 1 ? "(varios empleados)" : c.Empleados.Single())
                     .OrderBy(g => g.Key))
        {
            r.Cell(fila, 1).Value = g.Key;
            r.Cell(fila, 2).Value = g.Count();
            r.Cell(fila, 3).Value = $"{g.Count(c => c.Tipo == TipoCliente.Fisica)} físicas, {g.Count(c => c.Tipo == TipoCliente.Sociedad)} sociedades";
            fila++;
        }
        r.Columns().AdjustToContents();

        libro.SaveAs(destino);
    }
}
