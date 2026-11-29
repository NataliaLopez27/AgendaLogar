using AgendaLogar.Core.Dominio;
using AgendaLogar.Core.Seguridad;
using AgendaLogar.Core.Servicios;
using static AgendaLogar.Tests.EscenarioClientes;

namespace AgendaLogar.Tests;

public static class Seguimiento
{
    public static ServicioSeguimiento De(EscenarioEmpleado e, Usuario u) =>
        new(e.P.Clientes.Bd, new ControlAcceso(Datos.SesionDe(u)));
}

public class CU18_PanelSeguimientoTests
{
    [Fact]
    public async Task Muestra_el_progreso_de_cada_empleado_y_del_periodo()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var mias = await e.Nuria.AsignacionesAsync(e.T4);
        await e.Nuria.ActualizarAsync(mias[0].Id, new CambiosFicha(EstadoAsignacion.ListoParaMandar, 10, null));
        await e.Nuria.ActualizarAsync(mias[1].Id, new CambiosFicha(EstadoAsignacion.Hecho, null, null));
        var s = Seguimiento.De(e, e.P.Clientes.Admin);

        var panel = await s.PanelAsync(e.T4);

        var nuria = panel.Empleados.Single(x => x.Nombre == "Nuria");
        Assert.Equal((3, 1, 1, 1), (nuria.Total, nuria.Pendientes, nuria.Hechos, nuria.Listos));
        Assert.Equal("33%", nuria.PorcentajeTexto);
        var javi = panel.Empleados.Single(x => x.Nombre == "Javi");
        Assert.Equal((1, 1), (javi.Total, javi.Pendientes));
        Assert.Equal(4, panel.Total);
        Assert.Equal(0, panel.SinAsignar);
        Assert.Equal(2, panel.Pendientes);
        Assert.Equal(25, panel.Porcentaje);
        // Los usuarios activos sin clientes aparecen al final, con 0
        Assert.Equal("Jefe", panel.Empleados.Last().Nombre);
        Assert.Equal(0, panel.Empleados.Last().Total);
    }

    [Fact]
    public async Task RF51b_pendientes_de_todos_con_su_empleado_y_filtros()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var mias = await e.Nuria.AsignacionesAsync(e.T4);
        await e.Nuria.ActualizarAsync(mias.Single(a => a.Cliente == "Ana López").Id, new CambiosFicha(EstadoAsignacion.Hecho, null, null));
        var s = Seguimiento.De(e, e.P.Clientes.Admin);

        var todos = await s.PendientesAsync(e.T4);
        Assert.Equal(new[] { ("De Javi", "Javi"), ("Berta Ruiz", "Nuria"), ("Construcciones SL", "Nuria") },
            todos.Select(p => (p.Cliente, p.Empleado)));

        Assert.Equal("De Javi", (await s.PendientesAsync(e.T4, empleadoId: e.P.Javi.Id)).Single().Cliente);
        Assert.Equal("Construcciones SL", (await s.PendientesAsync(e.T4, tipo: TipoCliente.Sociedad)).Single().Cliente);
        Assert.Empty(await s.PendientesAsync(e.T4, soloSinAsignar: true));
    }

    [Fact]
    public async Task Los_sin_asignar_aparecen_en_los_pendientes()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var filas = await e.P.Filas(e.T4);
        await e.P.Servicio.AsignarAsync(e.T4, new[] { filas.Single(f => f.Cliente == "De Javi").Id }, null);
        var s = Seguimiento.De(e, e.P.Clientes.Admin);

        var panel = await s.PanelAsync(e.T4);
        var sinAsignar = await s.PendientesAsync(e.T4, soloSinAsignar: true);

        Assert.Equal(1, panel.SinAsignar);
        Assert.Equal(("De Javi", ClienteResumen.SinAsignar), (sinAsignar.Single().Cliente, sinAsignar.Single().Empleado));
    }

    [Fact]
    public async Task Solo_el_administrador()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var s = Seguimiento.De(e, e.P.Nuria);

        await Assert.ThrowsAsync<AccesoDenegadoException>(() => s.PanelAsync(e.T4));
        await Assert.ThrowsAsync<AccesoDenegadoException>(() => s.PendientesAsync(e.T4));
        await Assert.ThrowsAsync<AccesoDenegadoException>(() => s.PeriodosAsync());
    }

    [Fact]
    public async Task Lista_todos_los_periodos()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var s = Seguimiento.De(e, e.P.Clientes.Admin);

        Assert.Equal(new[] { "Anual 2026", "4T 2026" }, (await s.PeriodosAsync()).Select(p => p.Nombre));
    }
}

public class CU19_HistoricoClienteTests
{
    [Fact]
    public async Task Muestra_todos_los_periodos_del_cliente_con_empleado_estado_e_importe()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var mias = await e.Nuria.AsignacionesAsync(e.T4);
        var ana = mias.Single(a => a.Cliente == "Ana López");
        await e.Nuria.ActualizarAsync(ana.Id, new CambiosFicha(EstadoAsignacion.ListoParaMandar, 250, "ok"));
        await e.P.Servicio.CerrarAsync(e.T4);
        var t1 = await e.P.Servicio.CrearAsync(2027, 1, true);

        var historico = await e.P.ServicioClientes.HistoricoAsync(ana.ClienteId);

        Assert.Equal(new[] { "1T 2027", "Anual 2026", "4T 2026" }, historico.Select(h => h.Periodo));
        var t4 = historico.Single(h => h.Periodo == "4T 2026");
        Assert.Equal(("Nuria", "Listo para mandar", "250,00 €", "ok", "Cerrado"),
            (t4.Empleado, t4.EstadoTexto, t4.ImporteTexto, t4.Observaciones, t4.PeriodoCerradoTexto));
        Assert.NotNull(t4.FechaListo);
        Assert.Equal(("Nuria", "Pendiente"), (historico[0].Empleado, historico[0].EstadoTexto));
    }

    [Fact]
    public async Task Un_cliente_sin_periodos_no_tiene_historico()
    {
        using var e = new EscenarioClientes();
        var c = await e.CrearFisica();

        Assert.Empty(await e.Servicio.HistoricoAsync(c.Id));
    }
}

public class RNF05_HistorialCambiosTests
{
    [Fact]
    public async Task Muestra_los_cambios_legibles_del_mas_reciente_al_mas_antiguo()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var ana = (await e.Nuria.AsignacionesAsync(e.T4)).Single(a => a.Cliente == "Ana López");
        await e.Nuria.ActualizarAsync(ana.Id, new CambiosFicha(EstadoAsignacion.Hecho, 1234.5m, null));
        await e.Nuria.ActualizarAsync(ana.Id, new CambiosFicha(EstadoAsignacion.ListoParaMandar, 1234.5m, null));

        var historial = await e.Nuria.HistorialAsync(ana.Id);

        Assert.Equal("Estado: Hecho → Listo para mandar", historial[0].Texto);
        Assert.Contains(historial, c => c.Texto == "Importe: (vacío) → 1.234,50 €");
        Assert.Contains(historial, c => c.Texto == "Estado: Pendiente → Hecho");
        // La asignación del Hito 3 también queda, con el nombre del empleado
        Assert.Equal($"Empleado: {ClienteResumen.SinAsignar} → Nuria", historial[^1].Texto);
        Assert.Equal("Jefe", historial[^1].Usuario);
        Assert.All(historial.Take(3), c => Assert.Equal("Nuria", c.Usuario));
    }

    [Fact]
    public async Task Un_empleado_no_puede_ver_el_historial_de_otro()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var deJavi = (await e.Javi.AsignacionesAsync(e.T4)).Single();

        await Assert.ThrowsAsync<AccesoDenegadoException>(() => e.Nuria.HistorialAsync(deJavi.Id));
        Assert.NotEmpty(await e.Admin.HistorialAsync(deJavi.Id));
    }
}
