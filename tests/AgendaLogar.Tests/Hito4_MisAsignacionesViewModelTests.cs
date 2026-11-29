using AgendaLogar.Core.Dominio;
using AgendaLogar.Core.Servicios;
using AgendaLogar.Presentacion.ViewModels;

namespace AgendaLogar.Tests;

public class Hito4_MisAsignacionesViewModelTests
{
    private static async Task<MisAsignacionesViewModel> Abrir(EscenarioEmpleado e, bool anual = false, int? periodoId = null)
    {
        MisAsignacionesViewModel vm = anual
            ? new MisAsignacionesAnualViewModel(e.Nuria)
            : new MisAsignacionesTrimestralViewModel(e.Nuria);
        await vm.AlEntrarAsync();
        var id = periodoId ?? (anual ? e.Anual : e.T4);
        if (vm.PeriodoSeleccionado?.Id != id)
        {
            vm.PeriodoSeleccionado = vm.Periodos.Single(p => p.Id == id);
            await vm.CargarAsignacionesAsync();
        }
        return vm;
    }

    [Fact]
    public async Task CU03_pestanas_con_recuento_y_lista_de_personas_fisicas()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var vm = await Abrir(e);

        Assert.Equal("Mis asignaciones · Trimestral", vm.Titulo);
        Assert.Equal("Personas físicas (2)", vm.TextoFisicas);
        Assert.Equal("Sociedades (1)", vm.TextoSociedades);
        Assert.Equal(new[] { "Ana López", "Berta Ruiz" }, vm.Filas.Select(f => f.Cliente));

        vm.VerPestanaCommand.Execute("Sociedad");
        Assert.Equal("Construcciones SL", vm.Filas.Single().Cliente);
    }

    [Fact]
    public async Task CU04_vista_anual_con_modelos_anuales()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var vm = await Abrir(e, anual: true);

        Assert.Equal("Mis asignaciones · Anual", vm.Titulo);
        Assert.Equal("Anual 2026", vm.PeriodoSeleccionado?.Nombre);
        Assert.Equal("390 · 100", vm.Filas.Single(f => f.Cliente == "Ana López").ModelosTexto);
        Assert.Equal("Sociedades (0)", vm.TextoSociedades);
    }

    [Fact]
    public async Task RF11_si_solo_hay_sociedades_se_abre_esa_pestana()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var filas = await e.P.Filas(e.T4);
        // Javi pasa a tener solo la sociedad
        await e.P.Servicio.AsignarAsync(e.T4, filas.Where(f => f.Cliente == "Construcciones SL").Select(f => f.Id).ToList(), e.P.Javi.Id);
        await e.P.Servicio.AsignarAsync(e.T4, filas.Where(f => f.Cliente == "De Javi").Select(f => f.Id).ToList(), e.P.Nuria.Id);
        var vm = new MisAsignacionesTrimestralViewModel(e.Javi);

        await vm.AlEntrarAsync();
        if (vm.PeriodoSeleccionado?.Id != e.T4)
        {
            vm.PeriodoSeleccionado = vm.Periodos.Single(p => p.Id == e.T4);
            await vm.CargarAsignacionesAsync();
        }

        Assert.Equal(TipoCliente.Sociedad, vm.Pestana);
        Assert.Equal("Construcciones SL", vm.Filas.Single().Cliente);
    }

    [Fact]
    public async Task RF17_RF18_progreso_y_filtros_con_recuento_combinados_con_la_busqueda()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var mias = await e.Nuria.AsignacionesAsync(e.T4);
        await e.Nuria.ActualizarAsync(mias.Single(a => a.Cliente == "Ana López").Id, new CambiosFicha(EstadoAsignacion.ListoParaMandar, 10, null));
        var vm = await Abrir(e);

        Assert.Equal("1 de 2 listos para mandar", vm.TextoProgreso);
        Assert.Equal(50, vm.Porcentaje);
        Assert.Equal("Todos (2)", vm.TextoTodos);
        Assert.Equal("Pendientes de hacer (1)", vm.TextoPendientes);
        Assert.Equal("Hechos, sin mandar (0)", vm.TextoHechos);
        Assert.Equal("Listos para mandar (1)", vm.TextoListos);

        vm.FiltrarCommand.Execute("Pendientes");
        Assert.Equal("Berta Ruiz", vm.Filas.Single().Cliente);

        vm.TextoBusqueda = "lopez";
        Assert.True(vm.SinResultados);
        Assert.Equal("Pendientes de hacer (0)", vm.TextoPendientes);
        Assert.Equal("Listos para mandar (1)", vm.TextoListos);
    }

    [Fact]
    public async Task CU05_listo_implica_hecho_y_quitar_hecho_quita_listo()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var vm = await Abrir(e);
        vm.Seleccionada = vm.Filas.First();

        vm.FichaListo = true;
        Assert.True(vm.FichaHecho);
        Assert.Equal(EstadoAsignacion.ListoParaMandar, vm.EstadoFicha);

        vm.FichaHecho = false;
        Assert.False(vm.FichaListo);
        Assert.Equal(EstadoAsignacion.Pendiente, vm.EstadoFicha);
    }

    [Fact]
    public async Task CU05_guarda_la_ficha_y_actualiza_la_lista()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var vm = await Abrir(e);
        vm.Seleccionada = vm.Filas.Single(f => f.Cliente == "Berta Ruiz");

        vm.FichaHecho = true;
        vm.FichaImporte = "1.234,56";
        vm.FichaObservaciones = "falta factura de octubre";
        await vm.GuardarFichaCommand.ExecuteAsync(null);

        Assert.Null(vm.ErrorFicha);
        Assert.False(vm.FichaVisible);
        var berta = vm.Filas.Single(f => f.Cliente == "Berta Ruiz");
        Assert.Equal(EstadoAsignacion.Hecho, berta.Estado);
        Assert.Equal(1234.56m, berta.Importe);
        Assert.True(berta.TieneObservaciones);
        Assert.Equal("Hechos, sin mandar (1)", vm.TextoHechos);
        Assert.Contains("Berta Ruiz: hecho", vm.Aviso);
    }

    [Fact]
    public async Task CU05_importe_no_valido_no_guarda_nada()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var vm = await Abrir(e);
        vm.Seleccionada = vm.Filas.First();

        vm.FichaHecho = true;
        vm.FichaImporte = "doce euros";
        await vm.GuardarFichaCommand.ExecuteAsync(null);

        Assert.StartsWith("El importe no es válido", vm.ErrorFicha);
        Assert.True(vm.FichaVisible);
        Assert.All(await e.Nuria.AsignacionesAsync(e.T4), a => Assert.Equal(EstadoAsignacion.Pendiente, a.Estado));
    }

    [Fact]
    public async Task CU06_al_abrir_la_ficha_se_cargan_los_datos_guardados()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var ana = (await e.Nuria.AsignacionesAsync(e.T4)).First();
        await e.Nuria.ActualizarAsync(ana.Id, new CambiosFicha(EstadoAsignacion.ListoParaMandar, -120.5m, "nota"));
        var vm = await Abrir(e);

        vm.Seleccionada = vm.Filas.First();

        Assert.True(vm.FichaHecho);
        Assert.True(vm.FichaListo);
        Assert.Equal("-120,50", vm.FichaImporte);
        Assert.Equal("nota", vm.FichaObservaciones);
    }

    [Fact]
    public async Task Con_el_periodo_cerrado_la_ficha_es_de_solo_lectura()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        await e.P.Servicio.CerrarAsync(e.T4);
        var vm = await Abrir(e);

        Assert.True(vm.SoloLectura);
        Assert.False(vm.PuedeEditar);
        Assert.Equal("4T 2026 (cerrado)", vm.PeriodoSeleccionado?.Texto);
    }

    [Fact]
    public async Task Sin_periodos_avisa()
    {
        using var p = new EscenarioPeriodos();
        var vm = new MisAsignacionesTrimestralViewModel(
            new ServicioMisAsignaciones(p.Clientes.Bd, new AgendaLogar.Core.Seguridad.ControlAcceso(Datos.SesionDe(p.Nuria))));

        await vm.AlEntrarAsync();

        Assert.True(vm.NoHayPeriodos);
        Assert.False(vm.HayPeriodo);
    }

    [Fact]
    public async Task Avisa_si_no_tiene_clientes_en_el_periodo()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var vm = new MisAsignacionesTrimestralViewModel(e.Admin);
        await vm.AlEntrarAsync();
        vm.PeriodoSeleccionado = vm.Periodos.Single(p => p.Id == e.T4);
        await vm.CargarAsignacionesAsync();

        Assert.True(vm.SinAsignaciones);
        Assert.Equal("Sin clientes", vm.TextoProgreso);
    }
}
