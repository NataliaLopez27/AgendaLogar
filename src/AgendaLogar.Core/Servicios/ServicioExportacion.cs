using AgendaLogar.Core.Datos;
using AgendaLogar.Core.Dominio;
using AgendaLogar.Core.Seguridad;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;

namespace AgendaLogar.Core.Servicios;

/// <summary>
/// CU-20: exporta un periodo a Excel con el formato de los cuadrantes:
/// una hoja por empleado y tipo de cliente, una fila por cliente y una "X" en cada modelo que le corresponde,
/// más el estado, el importe y las observaciones.
/// </summary>
public class ServicioExportacion
{
    private static readonly XLColor Turquesa = XLColor.FromHtml("#1BA3BC");
    private static readonly XLColor TurquesaClaro = XLColor.FromHtml("#E3F4F7");

    private readonly IDbContextFactory<AgendaLogarDbContext> _fabrica;
    private readonly ControlAcceso _acceso;

    public ServicioExportacion(IDbContextFactory<AgendaLogarDbContext> fabrica, ControlAcceso acceso)
    {
        _fabrica = fabrica;
        _acceso = acceso;
    }

    /// <summary>Nombre de archivo sugerido, por ejemplo "Cuadrante 4T 2026 - Nuria.xlsx".</summary>
    public static string NombreArchivo(string periodo, string? empleado) =>
        $"Cuadrante {periodo}{(empleado is null ? "" : " - " + empleado)}.xlsx";

    /// <param name="usuarioId">Empleado a exportar; null = el periodo completo (incluidos los sin asignar).</param>
    public async Task ExportarPeriodoAsync(int periodoId, int? usuarioId, Stream destino, CancellationToken ct = default)
    {
        await using var db = await _fabrica.CreateDbContextAsync(ct);
        await _acceso.RequerirAdminAsync(db, ct);

        var periodo = await db.Periodos.AsNoTracking().SingleOrDefaultAsync(p => p.Id == periodoId, ct)
            ?? throw new ReglaNegocioException("El periodo no existe.");
        var catalogo = await db.Modelos.AsNoTracking().ToDictionaryAsync(m => m.Codigo, ct);
        var periodicidad = periodo.EsAnual ? Periodicidad.Anual : Periodicidad.Trimestral;

        var consulta = db.Asignaciones.AsNoTracking().Where(a => a.PeriodoId == periodoId);
        if (usuarioId is int u) consulta = consulta.Where(a => a.UsuarioId == u);
        var asignaciones = await consulta
            .Include(a => a.Cliente).ThenInclude(c => c.Altas)
            .Include(a => a.Cliente).ThenInclude(c => c.Modelos)
            .Include(a => a.Usuario)
            .AsSplitQuery()
            .ToListAsync(ct);

        using var libro = new XLWorkbook();
        var grupos = asignaciones
            .GroupBy(a => (Empleado: a.Usuario?.Nombre ?? ClienteResumen.SinAsignar, a.Cliente.Tipo))
            .OrderBy(g => g.Key.Empleado == ClienteResumen.SinAsignar)
            .ThenBy(g => TextoBusqueda.Normalizar(g.Key.Empleado), StringComparer.Ordinal)
            .ThenBy(g => g.Key.Tipo);

        foreach (var g in grupos)
        {
            var tipo = g.Key.Tipo;
            var modelos = catalogo.Values
                .Where(m => m.Periodicidad == periodicidad && (tipo == TipoCliente.Fisica ? m.AplicaFisica : m.AplicaSociedad))
                .OrderBy(m => m.Orden).ToList();
            var nombreHoja = NombreHoja(libro, $"{g.Key.Empleado} - {(tipo == TipoCliente.Fisica ? "Físicas" : "Sociedades")}");
            var ws = libro.AddWorksheet(nombreHoja);

            // Título
            ws.Cell(1, 1).Value = $"CUADRANTE {g.Key.Empleado.ToUpperInvariant()} - {periodo.Nombre} - " +
                                  (tipo == TipoCliente.Fisica ? "PERSONAS FÍSICAS" : "SOCIEDADES");
            ws.Cell(1, 1).Style.Font.Bold = true;
            ws.Cell(1, 1).Style.Font.FontSize = 14;

            // Cabecera
            var cabecera = new List<string> { "NOMBRE", "NIF" };
            cabecera.AddRange(modelos.Select(m => m.Codigo));
            cabecera.AddRange(new[] { "ESTADO", "IMPORTE", "OBSERVACIONES" });
            for (var c = 0; c < cabecera.Count; c++)
            {
                var celda = ws.Cell(3, c + 1);
                celda.Value = cabecera[c];
                celda.Style.Font.Bold = true;
                celda.Style.Font.FontColor = XLColor.White;
                celda.Style.Fill.BackgroundColor = Turquesa;
                celda.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            }

            // Filas
            var fila = 4;
            foreach (var a in g.OrderBy(x => TextoBusqueda.Normalizar(x.Cliente.Nombre), StringComparer.Ordinal))
            {
                var vigentes = ReglasPeriodo.ModelosVigentes(a.Cliente, periodo, catalogo);
                var baja = ReglasPeriodo.BajaDentroDelPeriodo(a.Cliente, periodo);
                ws.Cell(fila, 1).Value = a.Cliente.Nombre + (baja is DateOnly b ? $" BAJA {b:d-M-yyyy}" : "");
                ws.Cell(fila, 2).Value = a.Cliente.Nif;
                for (var m = 0; m < modelos.Count; m++)
                {
                    if (!vigentes.Contains(modelos[m].Codigo)) continue;
                    var celda = ws.Cell(fila, 3 + m);
                    celda.Value = "X";
                    celda.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                }
                var col = 3 + modelos.Count;
                ws.Cell(fila, col).Value = a.Estado switch
                {
                    EstadoAsignacion.Hecho => "Hecho",
                    EstadoAsignacion.ListoParaMandar => "Listo para mandar",
                    _ => "Pendiente"
                };
                if (a.Importe is decimal imp)
                {
                    ws.Cell(fila, col + 1).Value = imp;
                    ws.Cell(fila, col + 1).Style.NumberFormat.Format = "#,##0.00 €";
                }
                ws.Cell(fila, col + 2).Value = a.Observaciones ?? string.Empty;
                if (fila % 2 == 1) ws.Range(fila, 1, fila, cabecera.Count).Style.Fill.BackgroundColor = TurquesaClaro;
                fila++;
            }

            ws.SheetView.FreezeRows(3);
            ws.Columns().AdjustToContents(3, fila);
            ws.Column(cabecera.Count).Width = Math.Max(ws.Column(cabecera.Count).Width, 40);
        }

        if (!libro.Worksheets.Any())
            libro.AddWorksheet("Sin clientes").Cell(1, 1).Value = $"No hay clientes en el {periodo.Nombre}.";

        libro.SaveAs(destino);
    }

    /// <summary>Excel limita los nombres de hoja a 31 caracteres sin algunos símbolos, y no admite repetidos.</summary>
    private static string NombreHoja(XLWorkbook libro, string nombre)
    {
        var limpio = new string(nombre.Where(c => !"[]:*?/\\".Contains(c)).ToArray());
        if (limpio.Length > 31) limpio = limpio[..31];
        var final = limpio;
        for (var i = 2; libro.Worksheets.Any(w => w.Name.Equals(final, StringComparison.OrdinalIgnoreCase)); i++)
            final = (limpio.Length > 28 ? limpio[..28] : limpio) + $" {i}";
        return final;
    }
}
