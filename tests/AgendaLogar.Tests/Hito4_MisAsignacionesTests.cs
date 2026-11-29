using AgendaLogar.Core.Dominio;
using AgendaLogar.Core.Seguridad;
using AgendaLogar.Core.Servicios;
using static AgendaLogar.Tests.EscenarioClientes;

namespace AgendaLogar.Tests;

/// <summary>Escenario del Hito 4: un 4T 2026 con clientes repartidos entre Nuria y Javi, y un Anual 2026.</summary>
public sealed class EscenarioEmpleado : IDisposable
{
    public EscenarioPeriodos P { get; } = new();
    public int T4 { get; private set; }
    public int Anual { get; private set; }

    public static async Task<EscenarioEmpleado> CrearAsync()
    {
        var e = new EscenarioEmpleado();
        var c = e.P.Clientes;
        await c.CrearFisica("Ana López", "12345678Z", "2020-01-01", "303", "130", "390", "100");
        await c.CrearFisica("Berta Ruiz", "X1234567L", "2020-01-01", "303", "100");
        await c.Servicio.CrearAsync(new DatosCliente("Construcciones SL", "B12345674", TipoCliente.Sociedad, null),
            F("2020-01-01"), new[] { new ModeloAlta("303", F("2020-01-01")), new ModeloAlta("202", F("2020-01-01")) });
        await c.CrearFisica("De Javi", "Y7654321G", "2020-01-01", "303");

        e.T4 = (await e.P.Servicio.CrearAsync(2026, 4, true)).PeriodoId;
        e.Anual = (await e.P.Servicio.CrearAsync(2026, null, true)).PeriodoId;

        foreach (var periodo in new[] { e.T4, e.Anual })
        {
            var filas = await e.P.Filas(periodo);
            await e.P.Servicio.AsignarAsync(periodo, filas.Where(f => f.Cliente != "De Javi").Select(f => f.Id).ToList(), e.P.Nuria.Id);
            var javi = filas.Where(f => f.Cliente == "De Javi").Select(f => f.Id).ToList();
            if (javi.Count > 0) await e.P.Servicio.AsignarAsync(periodo, javi, e.P.Javi.Id);
        }
        return e;
    }

    public ServicioMisAsignaciones De(Usuario u) =>
        new(P.Clientes.Bd, new ControlAcceso(Datos.SesionDe(u)));

    public ServicioMisAsignaciones Nuria => De(P.Nuria);
    public ServicioMisAsignaciones Javi => De(P.Javi);
    public ServicioMisAsignaciones Admin => De(P.Clientes.Admin);

    public void Dispose() => P.Dispose();
}

public class CU03_CU04_VerMisAsignacionesTests
{
    [Fact]
    public async Task El_empleado_solo_ve_sus_clientes_con_los_modelos_del_trimestre()
    {
        using var e = await EscenarioEmpleado.CrearAsync();

        var mias = await e.Nuria.AsignacionesAsync(e.T4);

        Assert.Equal(new[] { "Ana López", "Berta Ruiz", "Construcciones SL" }, mias.Select(a => a.Cliente));
        Assert.Equal(new[] { "130", "303" }, mias[0].Modelos);
        Assert.Equal(new[] { "303", "202" }, mias[2].Modelos);
        Assert.All(mias, a => Assert.Equal(EstadoAsignacion.Pendiente, a.Estado));
        Assert.Equal("De Javi", (await e.Javi.AsignacionesAsync(e.T4)).Single().Cliente);
    }

    [Fact]
    public async Task En_el_anual_se_ven_los_modelos_anuales()
    {
        using var e = await EscenarioEmpleado.CrearAsync();

        var mias = await e.Nuria.AsignacionesAsync(e.Anual);

        Assert.Equal(new[] { "390", "100" }, mias.Single(a => a.Cliente == "Ana López").Modelos);
        Assert.DoesNotContain(mias, a => a.Cliente == "Construcciones SL"); // sin modelos anuales
    }

    [Fact]
    public async Task RNF04b_un_empleado_no_puede_ver_ni_tocar_lo_de_otro()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var deJavi = (await e.Javi.AsignacionesAsync(e.T4)).Single();

        await Assert.ThrowsAsync<AccesoDenegadoException>(() => e.Nuria.AsignacionesAsync(e.T4, e.P.Javi.Id));
        await Assert.ThrowsAsync<AccesoDenegadoException>(() =>
            e.Nuria.ActualizarAsync(deJavi.Id, new CambiosFicha(EstadoAsignacion.Hecho, 10, null)));
    }

    [Fact]
    public async Task El_administrador_puede_ver_las_de_otro_empleado()
    {
        using var e = await EscenarioEmpleado.CrearAsync();

        var deJavi = await e.Admin.AsignacionesAsync(e.T4, e.P.Javi.Id);

        Assert.Equal("De Javi", deJavi.Single().Cliente);
        Assert.Empty(await e.Admin.AsignacionesAsync(e.T4)); // el admin no tiene clientes propios aquí
    }

    [Fact]
    public async Task Lista_los_periodos_de_cada_tipo()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        await e.P.Servicio.CrearAsync(2026, 3, true);

        Assert.Equal(new[] { "4T 2026", "3T 2026" }, (await e.Nuria.PeriodosAsync(anuales: false)).Select(p => p.Nombre));
        Assert.Equal(new[] { "Anual 2026" }, (await e.Nuria.PeriodosAsync(anuales: true)).Select(p => p.Nombre));
    }

    [Fact]
    public void RF12_por_defecto_el_periodo_en_curso_o_el_ultimo_empezado()
    {
        var periodos = new[]
        {
            new PeriodoOpcion(3, 2027, 1, EstadoPeriodo.Abierto),
            new PeriodoOpcion(2, 2026, 4, EstadoPeriodo.Abierto),
            new PeriodoOpcion(1, 2026, 3, EstadoPeriodo.Cerrado)
        };

        Assert.Equal(2, ServicioMisAsignaciones.PeriodoPorDefecto(periodos, F("2026-11-29"))?.Id);
        Assert.Equal(3, ServicioMisAsignaciones.PeriodoPorDefecto(periodos, F("2027-01-02"))?.Id);
        Assert.Equal(1, ServicioMisAsignaciones.PeriodoPorDefecto(periodos, F("2026-01-01"))?.Id); // ninguno empezado: el más antiguo
        Assert.Null(ServicioMisAsignaciones.PeriodoPorDefecto(Array.Empty<PeriodoOpcion>(), F("2026-11-29")));
    }
}

public class CU05_CU06_CU07_FichaTests
{
    [Fact]
    public async Task Guarda_estado_importe_y_observacion_con_fecha_y_usuario()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var ana = (await e.Nuria.AsignacionesAsync(e.T4)).First();

        var r = await e.Nuria.ActualizarAsync(ana.Id, new CambiosFicha(EstadoAsignacion.ListoParaMandar, -120.456m, " falta factura de octubre "));

        Assert.Equal(EstadoAsignacion.ListoParaMandar, r.Estado);
        Assert.Equal(-120.46m, r.Importe);
        Assert.Equal("falta factura de octubre", r.Observaciones);
        Assert.NotNull(r.FechaHecho);
        Assert.NotNull(r.FechaListo);
        Assert.Equal("Nuria", r.ModificadoPor);
        Assert.StartsWith("Última modificación:", r.UltimaModificacion);
        Assert.True(r.TieneObservaciones);
    }

    [Fact]
    public async Task El_importe_puede_ser_cero()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var ana = (await e.Nuria.AsignacionesAsync(e.T4)).First();

        var r = await e.Nuria.ActualizarAsync(ana.Id, new CambiosFicha(EstadoAsignacion.Hecho, 0, null));

        Assert.Equal(0m, r.Importe);
        Assert.Equal("0,00 €", r.ImporteTexto);
    }

    [Fact]
    public async Task CU06_se_puede_volver_a_un_estado_anterior()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var ana = (await e.Nuria.AsignacionesAsync(e.T4)).First();
        await e.Nuria.ActualizarAsync(ana.Id, new CambiosFicha(EstadoAsignacion.ListoParaMandar, 50, null));

        var hecho = await e.Nuria.ActualizarAsync(ana.Id, new CambiosFicha(EstadoAsignacion.Hecho, 50, null));
        Assert.Null(hecho.FechaListo);
        Assert.NotNull(hecho.FechaHecho);

        var pendiente = await e.Nuria.ActualizarAsync(ana.Id, new CambiosFicha(EstadoAsignacion.Pendiente, null, null));
        Assert.Null(pendiente.FechaHecho);
        Assert.Null(pendiente.Importe);
    }

    [Fact]
    public async Task RNF05_cada_cambio_queda_en_el_historial()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var ana = (await e.Nuria.AsignacionesAsync(e.T4)).First();
        using (var db = e.P.Clientes.Bd.CreateDbContext())
        {
            db.HistorialAsignaciones.RemoveRange(db.HistorialAsignaciones);
            db.SaveChanges();
        }

        await e.Nuria.ActualizarAsync(ana.Id, new CambiosFicha(EstadoAsignacion.Hecho, 10, "nota"));
        await e.Nuria.ActualizarAsync(ana.Id, new CambiosFicha(EstadoAsignacion.Hecho, 10, "nota")); // sin cambios

        using var db2 = e.P.Clientes.Bd.CreateDbContext();
        var campos = db2.HistorialAsignaciones.Select(h => h.Campo).OrderBy(c => c).ToList();
        Assert.Equal(new[] { "Estado", "Importe", "Observaciones" }, campos);
        Assert.All(db2.HistorialAsignaciones, h => Assert.Equal(e.P.Nuria.Id, h.UsuarioId));
    }

    [Fact]
    public async Task Con_el_periodo_cerrado_no_se_puede_cambiar()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var ana = (await e.Nuria.AsignacionesAsync(e.T4)).First();
        await e.P.Servicio.CerrarAsync(e.T4);

        var ex = await Assert.ThrowsAsync<ReglaNegocioException>(() =>
            e.Nuria.ActualizarAsync(ana.Id, new CambiosFicha(EstadoAsignacion.Hecho, null, null)));

        Assert.Equal("El 4T 2026 está cerrado: no se pueden hacer cambios.", ex.Message);
    }

    [Fact]
    public async Task Valida_importe_y_observaciones()
    {
        using var e = await EscenarioEmpleado.CrearAsync();
        var ana = (await e.Nuria.AsignacionesAsync(e.T4)).First();

        await Assert.ThrowsAsync<ReglaNegocioException>(() =>
            e.Nuria.ActualizarAsync(ana.Id, new CambiosFicha(EstadoAsignacion.Hecho, 1_000_000_000m, null)));
        await Assert.ThrowsAsync<ReglaNegocioException>(() =>
            e.Nuria.ActualizarAsync(ana.Id, new CambiosFicha(EstadoAsignacion.Hecho, null, new string('x', 2001))));
    }

    [Theory]
    [InlineData("", true, null)]
    [InlineData("0", true, "0")]
    [InlineData("-120", true, "-120")]
    [InlineData("1.234,56", true, "1234.56")]
    [InlineData("12,5 €", true, "12.5")]
    [InlineData("12.50", true, "12.50")]
    [InlineData("1.234", true, "1234")]
    [InlineData("doce", false, null)]
    public void Entiende_los_importes_escritos_a_mano(string texto, bool valido, string? esperado)
    {
        Assert.Equal(valido, ServicioMisAsignaciones.TryParsearImporte(texto, out var importe));
        Assert.Equal(esperado is null ? null : decimal.Parse(esperado, System.Globalization.CultureInfo.InvariantCulture), importe);
    }
}
