using AgendaLogar.Core.Dominio;
using AgendaLogar.Core.Seguridad;
using AgendaLogar.Core.Servicios;
using AgendaLogar.Presentacion.Navegacion;
using AgendaLogar.Presentacion.ViewModels;
using ClosedXML.Excel;

namespace AgendaLogar.Tests;

public class CU20_ExportarExcelTests
{
    private static ServicioExportacion Exportacion(EscenarioEmpleado e, Usuario u) =>
        new(e.P.Clientes.Bd, new ControlAcceso(Datos.SesionDe(u)));

    private static async Task<XLWorkbook> Exportar(EscenarioEmpleado e, int periodoId, int? usuarioId)
    {
        var ms = new MemoryStream();
        await Exportacion(e, e.P.Clientes.Admin).ExportarPeriodoAsync(periodoId, usuarioId, ms);
        ms.Position = 0;
        return new XLWorkbook(ms);
    }

    [Fact]
    public async Task Completo_una_hoja_por_empleado_y_tipo_con_el_formato_de_cuadrante()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var ana = (await e.Nuria.AsignacionesAsync(e.T4)).Single(a => a.Cliente == "Ana López");
        await e.Nuria.ActualizarAsync(ana.Id, new CambiosFicha(EstadoAsignacion.ListoParaMandar, 1234.5m, "ok"));

        using var libro = await Exportar(e, e.T4, null);

        Assert.Equal(new[] { "Javi - Físicas", "Nuria - Físicas", "Nuria - Sociedades" }, libro.Worksheets.Select(w => w.Name));
        var ws = libro.Worksheet("Nuria - Físicas");
        Assert.Equal("CUADRANTE NURIA - 4T 2026 - PERSONAS FÍSICAS", ws.Cell(1, 1).GetString());
        var cabecera = ws.Row(3).CellsUsed().Select(c => c.GetString()).ToArray();
        Assert.Equal(new[] { "NOMBRE", "NIF", "130", "131", "111", "115", "303", "349", "ESTADO", "IMPORTE", "OBSERVACIONES" }, cabecera);

        // Ana lleva 130 y 303
        Assert.Equal("Ana López", ws.Cell(4, 1).GetString());
        Assert.Equal("X", ws.Cell(4, 3).GetString());   // 130
        Assert.Equal("", ws.Cell(4, 4).GetString());    // 131
        Assert.Equal("X", ws.Cell(4, 7).GetString());   // 303
        Assert.Equal("Listo para mandar", ws.Cell(4, 9).GetString());
        Assert.Equal(1234.5, ws.Cell(4, 10).GetDouble());
        Assert.Equal("ok", ws.Cell(4, 11).GetString());
        Assert.Equal("Berta Ruiz", ws.Cell(5, 1).GetString());

        var soc = libro.Worksheet("Nuria - Sociedades");
        Assert.Contains("202", soc.Row(3).CellsUsed().Select(c => c.GetString()));
        Assert.DoesNotContain("130", soc.Row(3).CellsUsed().Select(c => c.GetString()));
    }

    [Fact]
    public async Task De_un_empleado_solo_sus_clientes()
    {
        using var e = await EscenarioEmpleado.CrearAsync();

        using var libro = await Exportar(e, e.T4, e.P.Javi.Id);

        var ws = libro.Worksheets.Single();
        Assert.Equal("Javi - Físicas", ws.Name);
        Assert.Equal("De Javi", ws.Cell(4, 1).GetString());
    }

    [Fact]
    public async Task Los_sin_asignar_tienen_su_hoja_y_las_bajas_su_anotacion()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var filas = await e.P.Filas(e.T4);
        var deJavi = filas.Single(f => f.Cliente == "De Javi");
        await e.P.Servicio.AsignarAsync(e.T4, new[] { deJavi.Id }, null);
        await e.P.ServicioClientes.DarDeBajaAsync(deJavi.ClienteId, EscenarioClientes.F("2026-10-30"));

        using var libro = await Exportar(e, e.T4, null);

        var ws = libro.Worksheet("Sin asignar - Físicas");
        Assert.Equal("De Javi BAJA 30-10-2026", ws.Cell(4, 1).GetString());
    }

    [Fact]
    public async Task El_anual_lleva_los_modelos_anuales()
    {
        using var e = await EscenarioEmpleado.CrearAsync();

        using var libro = await Exportar(e, e.Anual, e.P.Nuria.Id);

        var cabecera = libro.Worksheet("Nuria - Físicas").Row(3).CellsUsed().Select(c => c.GetString()).ToArray();
        Assert.Equal(new[] { "NOMBRE", "NIF", "390", "190", "180", "347", "100", "ESTADO", "IMPORTE", "OBSERVACIONES" }, cabecera);
    }

    [Fact]
    public async Task Solo_el_administrador_puede_exportar()
    {
        using var e = await EscenarioEmpleado.CrearAsync();

        await Assert.ThrowsAsync<AccesoDenegadoException>(() =>
            Exportacion(e, e.P.Nuria).ExportarPeriodoAsync(e.T4, null, new MemoryStream()));
    }

    [Fact]
    public void Nombre_de_archivo_sugerido()
    {
        Assert.Equal("Cuadrante 4T 2026.xlsx", ServicioExportacion.NombreArchivo("4T 2026", null));
        Assert.Equal("Cuadrante 4T 2026 - Nuria.xlsx", ServicioExportacion.NombreArchivo("4T 2026", "Nuria"));
    }

    private sealed class DialogosArchivo(string? ruta) : IDialogos
    {
        public string? Abierto { get; private set; }
        public bool Confirmar(string titulo, string mensaje) => true;
        public string? ElegirArchivoParaGuardar(string nombreSugerido, string filtro) => ruta;
        public void Abrir(string r) => Abierto = r;
    }

    [Fact]
    public async Task Desde_seguimiento_guarda_el_archivo_y_lo_abre()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var ruta = Path.Combine(Path.GetTempPath(), $"agendalogar-{Guid.NewGuid():N}.xlsx");
        var dialogos = new DialogosArchivo(ruta);
        var vm = new SeguimientoViewModel(Seguimiento.De(e, e.P.Clientes.Admin), new NavegacionFalsa(), new ContextoSeguimiento(),
            Exportacion(e, e.P.Clientes.Admin), dialogos);
        await vm.AlEntrarAsync();
        vm.PeriodoSeleccionado = vm.Periodos.Single(p => p.Id == e.T4);
        await vm.CargarAsync();

        try
        {
            await vm.ExportarEmpleadoCommand.ExecuteAsync(vm.Empleados.Single(x => x.Nombre == "Nuria"));

            Assert.Null(vm.Error);
            Assert.Equal(ruta, dialogos.Abierto);
            using var libro = new XLWorkbook(ruta);
            Assert.Equal(new[] { "Nuria - Físicas", "Nuria - Sociedades" }, libro.Worksheets.Select(w => w.Name));
        }
        finally
        {
            File.Delete(ruta);
        }
    }

    [Fact]
    public async Task Si_se_cancela_el_dialogo_no_se_exporta()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var dialogos = new DialogosArchivo(null);
        var vm = new SeguimientoViewModel(Seguimiento.De(e, e.P.Clientes.Admin), new NavegacionFalsa(), new ContextoSeguimiento(),
            Exportacion(e, e.P.Clientes.Admin), dialogos);
        await vm.AlEntrarAsync();

        await vm.ExportarPeriodoCommand.ExecuteAsync(null);

        Assert.Null(dialogos.Abierto);
        Assert.Null(vm.Aviso);
    }
}
