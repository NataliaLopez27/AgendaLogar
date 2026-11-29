using AgendaLogar.Core.Datos;
using AgendaLogar.Core.Dominio;
using AgendaLogar.Core.Importacion;
using ClosedXML.Excel;
using static AgendaLogar.Tests.EscenarioClientes;

namespace AgendaLogar.Tests;

/// <summary>Issue #44: recapitulación de todos los clientes de los cuadrantes y asignación inicial.</summary>
public class Hito6_RecapitulacionTests
{
    private static readonly IReadOnlyCollection<Modelo> Catalogo = CatalogoModelos.Inicial;

    private static CuadranteLeido Leer(string archivo, TipoCliente tipo, params string[][] filas)
    {
        var cabecera = tipo == TipoCliente.Fisica
            ? new[] { "NOMBRE", "NIF", "130", "303", "111" }
            : new[] { "NOMBRE", "NIF", "303", "111", "202" };
        return Cuadrante.Interpretar(new[] { cabecera }.Concat(filas).ToArray(), archivo, tipo, Catalogo, F("2000-01-01"));
    }

    [Theory]
    [InlineData("CUADRANTE NURIA.xlsx", "Nuria")]
    [InlineData("CUADRANTE NURIA 3T 2026 SOCIEDADES.xlsx", "Nuria")]
    [InlineData("Cuadrante_Guillermo_4T_2026_personas_fisicas.xlsx", "Guillermo")]
    [InlineData("CUADRANTE MARISA PF.xlsx", "Marisa")]
    [InlineData("CUADRANTE.xlsx", null)]
    public void Deduce_el_empleado_del_nombre_del_archivo(string archivo, string? esperado) =>
        Assert.Equal(esperado, Cuadrante.EmpleadoDeArchivo(archivo));

    [Fact]
    public void Junta_todos_los_cuadrantes_en_clientes_unicos()
    {
        var nuriaFis = Leer("CUADRANTE NURIA.xlsx", TipoCliente.Fisica,
            new[] { "Ana López", "12345678Z", "X", "X", "" },
            new[] { "Berta Ruiz ( A 1-7-2026)", "X1234567L", "", "X", "" });
        var nuriaSoc = Leer("CUADRANTE NURIA SOCIEDADES.xlsx", TipoCliente.Sociedad,
            new[] { "Construcciones SL", "B12345674", "X", "", "X" });
        var javi = Leer("CUADRANTE JAVI.xlsx", TipoCliente.Fisica,
            new[] { "Carlos Pérez", "", "X", "", "" },
            new[] { "ANA LOPEZ", "12345678-z", "", "", "X" });   // repetida en otro cuadrante

        var todos = ImportadorClientes.Consolidar(nuriaFis.Clientes.Concat(nuriaSoc.Clientes).Concat(javi.Clientes));

        Assert.Equal(4, todos.Count);
        var ana = todos.Single(c => c.Nif == "12345678Z");
        Assert.Equal("130, 111, 303".Split(", ").OrderBy(x => x), ana.Modelos.Select(m => m.Codigo).OrderBy(x => x));
        Assert.Equal(new[] { "Javi", "Nuria" }, ana.Empleados);
        Assert.Contains(ana.Avisos, a => a.Contains("varios empleados"));
        Assert.Equal(F("2026-07-01"), todos.Single(c => c.Nombre == "Berta Ruiz").FechaAlta);
        Assert.Equal(new[] { "Nuria" }, todos.Single(c => c.Nombre == "Construcciones SL").Empleados);
    }

    [Fact]
    public void Si_en_algun_cuadrante_esta_de_baja_queda_de_baja()
    {
        var t3 = Leer("CUADRANTE NURIA 3T.xlsx", TipoCliente.Fisica, new[] { "Ana", "12345678Z", "X", "X", "" });
        var t4 = Leer("CUADRANTE NURIA 4T.xlsx", TipoCliente.Fisica, new[] { "Ana BAJA 30-10-2026", "12345678Z", "X", "X", "" });

        var ana = ImportadorClientes.Consolidar(t3.Clientes.Concat(t4.Clientes)).Single();

        Assert.Equal(F("2026-10-30"), ana.FechaBaja);
        Assert.Equal(new[] { "Nuria" }, ana.Empleados);
    }

    [Fact]
    public void La_recapitulacion_en_Excel_lleva_todos_los_clientes_y_un_resumen()
    {
        var nuria = Leer("CUADRANTE NURIA.xlsx", TipoCliente.Fisica,
            new[] { "Ana López", "12345678Z", "X", "X", "" },
            new[] { "Sin Nif", "", "X", "", "" });
        var todos = ImportadorClientes.Consolidar(nuria.Clientes);

        var ms = new MemoryStream();
        Recapitulacion.Guardar(todos, ms);
        ms.Position = 0;
        using var libro = new XLWorkbook(ms);

        var ws = libro.Worksheet("Clientes");
        Assert.Equal("NOMBRE", ws.Cell(1, 2).GetString());
        Assert.Equal("Ana López", ws.Cell(2, 2).GetString());
        Assert.Equal("Sí", ws.Cell(2, 4).GetString());
        Assert.Equal("Nuria", ws.Cell(2, 9).GetString());
        Assert.Equal("No", ws.Cell(3, 4).GetString());
        var resumen = libro.Worksheet("Resumen");
        Assert.Equal("Total de clientes", resumen.Cell(3, 1).GetString());
        Assert.Equal(2, resumen.Cell(3, 2).GetValue<int>());
    }

    [Theory]
    [InlineData("4T 2026", 2026, (byte)4)]
    [InlineData("4t2026", 2026, (byte)4)]
    [InlineData("Anual 2026", 2026, null)]
    public void Entiende_el_periodo_de_la_asignacion(string texto, int anio, byte? trimestre) =>
        Assert.Equal((anio, trimestre), ImportadorClientes.ParsearPeriodo(texto));

    [Fact]
    public void Rechaza_periodos_que_no_entiende() => Assert.Null(ImportadorClientes.ParsearPeriodo("5T 2026"));

    [Fact]
    public void Busca_el_usuario_por_nombre_o_por_usuario()
    {
        var usuarios = new[]
        {
            new Usuario { Id = 1, Nombre = "Nuria García", NombreUsuario = "nuria" },
            new Usuario { Id = 2, Nombre = "Javier Ruiz", NombreUsuario = "javi" },
            new Usuario { Id = 3, Nombre = "Marisa", NombreUsuario = "marisa" }
        };

        Assert.Equal(1, ImportadorClientes.BuscarUsuario(usuarios, "NURIA")?.Id);
        Assert.Equal(2, ImportadorClientes.BuscarUsuario(usuarios, "Javi")?.Id);
        Assert.Equal(3, ImportadorClientes.BuscarUsuario(usuarios, "marisa")?.Id);
        Assert.Null(ImportadorClientes.BuscarUsuario(usuarios, "Guillermo"));
    }

    [Fact]
    public async Task Importa_y_asigna_cada_cliente_al_empleado_de_su_cuadrante()
    {
        using var e = new EscenarioPeriodos();   // usuarios: Jefe (admin), Nuria y Javi
        var nuria = Leer("CUADRANTE NURIA.xlsx", TipoCliente.Fisica,
            new[] { "Ana López", "12345678Z", "X", "X", "" },
            new[] { "Berta Ruiz", "X1234567L", "", "X", "" });
        var javi = Leer("CUADRANTE JAVI SOCIEDADES.xlsx", TipoCliente.Sociedad,
            new[] { "Construcciones SL", "B12345674", "X", "", "X" });
        var guillermo = Leer("CUADRANTE GUILLERMO.xlsx", TipoCliente.Fisica,
            new[] { "Carlos Pérez", "Y7654321G", "X", "", "" });
        var importador = new ImportadorClientes(e.Clientes.Bd);

        var r = await importador.ImportarAsync(nuria.Clientes.Concat(javi.Clientes).Concat(guillermo.Clientes), aplicar: true);
        var asignacion = await importador.AsignarEnPeriodoAsync(2026, 4, r.Todos);

        Assert.True(asignacion.PeriodoCreado);
        Assert.Equal("4T 2026", asignacion.Periodo);
        Assert.Equal(2, asignacion.AsignadosPorEmpleado["Nuria"]);
        Assert.Equal(1, asignacion.AsignadosPorEmpleado["Javi"]);
        Assert.Contains(asignacion.Avisos, a => a.Contains("«Guillermo»"));

        var periodo = (await e.Servicio.ListarAsync()).Single();
        var filas = await e.Filas(periodo.Id);
        Assert.Equal(4, filas.Count);
        Assert.Equal("Nuria", filas.Single(f => f.Cliente == "Ana López").Empleado);
        Assert.Equal("Javi", filas.Single(f => f.Cliente == "Construcciones SL").Empleado);
        Assert.True(filas.Single(f => f.Cliente == "Carlos Pérez").SinAsignar);
    }

    [Fact]
    public async Task Si_el_periodo_ya_existe_lo_usa()
    {
        using var e = new EscenarioPeriodos();
        var nuria = Leer("CUADRANTE NURIA.xlsx", TipoCliente.Fisica, new[] { "Ana López", "12345678Z", "X", "X", "" });
        var importador = new ImportadorClientes(e.Clientes.Bd);
        var r = await importador.ImportarAsync(nuria.Clientes, aplicar: true);
        await e.Servicio.CrearAsync(2026, 4, true);

        var asignacion = await importador.AsignarEnPeriodoAsync(2026, 4, r.Todos);

        Assert.False(asignacion.PeriodoCreado);
        Assert.Equal(1, asignacion.Asignados);
    }
}
