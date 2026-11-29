using AgendaLogar.Core.Dominio;
using AgendaLogar.Core.Servicios;
using AgendaLogar.Presentacion.Navegacion;
using AgendaLogar.Presentacion.ViewModels;

namespace AgendaLogar.Tests;

public class Hito5_ViewModelsTests
{
    private static async Task<SeguimientoViewModel> AbrirSeguimiento(EscenarioEmpleado e, NavegacionFalsa nav, ContextoSeguimiento ctx)
    {
        var vm = new SeguimientoViewModel(Seguimiento.De(e, e.P.Clientes.Admin), nav, ctx);
        await vm.AlEntrarAsync();
        if (vm.PeriodoSeleccionado?.Id != e.T4)
        {
            vm.PeriodoSeleccionado = vm.Periodos.Single(p => p.Id == e.T4);
            await vm.CargarAsync();
        }
        return vm;
    }

    [Fact]
    public async Task CU18_muestra_el_resumen_y_abre_los_pendientes_de_un_empleado()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var vm = await AbrirSeguimiento(e, new NavegacionFalsa(), new ContextoSeguimiento());

        Assert.Equal("0 de 4 listos para mandar", vm.TextoTotal);
        Assert.Equal(4, vm.Pendientes);
        Assert.Equal(3, vm.Empleados.Single(x => x.Nombre == "Nuria").Pendientes);

        await vm.VerPendientesDeCommand.ExecuteAsync(vm.Empleados.Single(x => x.Nombre == "Javi"));

        Assert.True(vm.VerPendientes);
        Assert.Equal("Javi", vm.FiltroEmpleado.Texto);
        Assert.Equal("De Javi", vm.ListaPendientes.Single().Cliente);

        await vm.VerPendientesDeCommand.ExecuteAsync(null);
        Assert.Equal("4 pendientes", vm.RecuentoPendientes);

        vm.VerResumenCommand.Execute(null);
        Assert.False(vm.VerPendientes);
    }

    [Fact]
    public async Task RF51b_filtra_los_pendientes_por_tipo()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var vm = await AbrirSeguimiento(e, new NavegacionFalsa(), new ContextoSeguimiento());
        await vm.VerPendientesDeCommand.ExecuteAsync(null);

        vm.FiltroTipo = ClientesViewModel.FiltrosTipo.Single(o => o.Valor == TipoCliente.Sociedad);
        await vm.CargarPendientesAsync();

        Assert.Equal("Construcciones SL", vm.ListaPendientes.Single().Cliente);
    }

    [Fact]
    public async Task RF51_ver_detalle_abre_la_vista_del_empleado_con_sus_clientes()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var nav = new NavegacionFalsa();
        var ctx = new ContextoSeguimiento();
        var vm = await AbrirSeguimiento(e, nav, ctx);

        vm.VerDetalleCommand.Execute(vm.Empleados.Single(x => x.Nombre == "Nuria"));

        Assert.Equal(typeof(DetalleEmpleadoViewModel), nav.Destino);
        Assert.Equal((e.P.Nuria.Id, "Nuria", e.T4, false), (ctx.EmpleadoId, ctx.EmpleadoNombre, ctx.PeriodoId, ctx.EsAnual));

        var detalle = new DetalleEmpleadoViewModel(e.Admin, ctx, nav);
        await detalle.AlEntrarAsync();

        Assert.True(detalle.EsDetalle);
        Assert.Equal("Nuria · Trimestral", detalle.Titulo);
        Assert.Equal("4T 2026", detalle.PeriodoSeleccionado?.Nombre);
        Assert.Equal("Personas físicas (2)", detalle.TextoFisicas);
        Assert.Equal("Pendientes de hacer (2)", detalle.TextoPendientes);

        detalle.VolverCommand.Execute(null);
        Assert.Equal(typeof(SeguimientoViewModel), nav.Destino);
    }

    [Fact]
    public async Task Al_volver_del_detalle_se_mantiene_el_periodo()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var ctx = new ContextoSeguimiento { PeriodoId = e.Anual };
        var vm = new SeguimientoViewModel(Seguimiento.De(e, e.P.Clientes.Admin), new NavegacionFalsa(), ctx);

        await vm.AlEntrarAsync();

        Assert.Equal("Anual 2026", vm.PeriodoSeleccionado?.Nombre);
    }

    [Fact]
    public async Task CU19_el_historico_se_abre_desde_clientes()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var vm = new ClientesViewModel(e.P.ServicioClientes, new DialogosFalsos(true), e.P.Servicio);
        await vm.AlEntrarAsync();
        vm.Seleccionado = vm.Clientes.Single(c => c.Nombre == "Ana López");

        await vm.VerHistoricoCommand.ExecuteAsync(null);

        Assert.True(vm.EsHistorico);
        Assert.False(vm.MostrarGuardar);
        Assert.Equal("Cerrar", vm.TextoCancelar);
        Assert.Equal(new[] { "Anual 2026", "4T 2026" }, vm.Historico.Select(h => h.Periodo));
        Assert.All(vm.Historico, h => Assert.Equal("Nuria", h.Empleado));
    }

    [Fact]
    public async Task RNF05_la_ficha_carga_el_historial_de_cambios()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var ana = (await e.Nuria.AsignacionesAsync(e.T4)).Single(a => a.Cliente == "Ana López");
        await e.Nuria.ActualizarAsync(ana.Id, new CambiosFicha(EstadoAsignacion.Hecho, 10, null));
        var vm = new MisAsignacionesTrimestralViewModel(e.Nuria);
        await vm.AlEntrarAsync();
        if (vm.PeriodoSeleccionado?.Id != e.T4)
        {
            vm.PeriodoSeleccionado = vm.Periodos.Single(p => p.Id == e.T4);
            await vm.CargarAsignacionesAsync();
        }

        vm.Seleccionada = vm.Filas.Single(f => f.Cliente == "Ana López");
        for (var i = 0; i < 50 && !vm.HayHistorial; i++) await Task.Delay(20);

        Assert.True(vm.HayHistorial);
        Assert.Contains(vm.HistorialFicha, c => c.Texto == "Estado: Pendiente → Hecho");
        Assert.Contains(vm.HistorialFicha, c => c.Campo == "Empleado");
    }
}
