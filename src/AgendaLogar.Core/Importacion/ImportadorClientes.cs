using AgendaLogar.Core.Datos;
using AgendaLogar.Core.Dominio;
using AgendaLogar.Core.Seguridad;
using AgendaLogar.Core.Servicios;
using Microsoft.EntityFrameworkCore;

namespace AgendaLogar.Core.Importacion;

/// <summary>
/// Un cliente único después de juntar todos los cuadrantes en los que aparece
/// (el mismo cliente puede venir en el cuadrante de varios trimestres o empleados).
/// </summary>
public sealed class ClienteConsolidado
{
    public required string Nombre { get; init; }
    public required string Nif { get; init; }
    public required TipoCliente Tipo { get; init; }
    public DateOnly FechaAlta { get; set; }
    public DateOnly? FechaBaja { get; set; }
    public List<ModeloImportado> Modelos { get; } = new();

    /// <summary>Empleados de los cuadrantes en los que aparece (normalmente uno).</summary>
    public SortedSet<string> Empleados { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Archivo y fila de cada aparición.</summary>
    public List<string> Origenes { get; } = new();

    public List<string> Avisos { get; } = new();

    public bool NifValido => Nif.Length > 0 && ValidadorNif.EsValido(Nif);
    public string ModelosTexto => string.Join(", ", Modelos.Select(m => m.Codigo).OrderBy(c => c));
    public string EmpleadosTexto => string.Join(", ", Empleados);
    public string TipoTexto => Tipo == TipoCliente.Fisica ? "Persona física" : "Sociedad";
}

/// <summary>Resumen de una importación.</summary>
public sealed class ResultadoImportacion
{
    /// <summary>Clientes únicos leídos de todos los cuadrantes.</summary>
    public List<ClienteConsolidado> Todos { get; } = new();

    /// <summary>Clientes que se dan (o se darían, en simulación) de alta.</summary>
    public List<ClienteConsolidado> Creados { get; } = new();

    /// <summary>Clientes que ya estaban en la base de datos y no se tocan.</summary>
    public List<(ClienteConsolidado Cliente, string Motivo)> Omitidos { get; } = new();

    public int FilasLeidas { get; init; }
    public bool Aplicado { get; init; }
}

/// <summary>Resultado de asignar los clientes a los empleados de sus cuadrantes en un periodo.</summary>
public sealed class ResultadoAsignacionInicial
{
    public required string Periodo { get; init; }
    public bool PeriodoCreado { get; init; }
    public Dictionary<string, int> AsignadosPorEmpleado { get; } = new();
    public List<string> Avisos { get; } = new();
    public int Asignados => AsignadosPorEmpleado.Values.Sum();
}

/// <summary>
/// Guarda en la base de datos los clientes leídos de los cuadrantes (RF-60).
/// Es un proceso de un solo uso que ejecuta quien administra la base de datos, por eso no pasa por la sesión de la aplicación.
/// Se puede repetir: los clientes que ya existen no se duplican.
/// </summary>
public class ImportadorClientes
{
    private readonly IDbContextFactory<AgendaLogarDbContext> _fabrica;

    public ImportadorClientes(IDbContextFactory<AgendaLogarDbContext> fabrica)
    {
        _fabrica = fabrica;
    }

    /// <summary>Clave para reconocer al mismo cliente: el NIF o, si no tiene, el nombre (sin acentos) y el tipo.</summary>
    public static string Clave(string nif, string nombre, TipoCliente tipo) =>
        nif.Length > 0 ? $"NIF:{nif}" : $"{tipo}:{TextoBusqueda.Normalizar(nombre)}";

    /// <summary>
    /// Junta todas las filas de todos los cuadrantes en clientes únicos: suma sus modelos, toma la fecha de alta
    /// más antigua y, si en algún cuadrante aparece de baja, la baja más reciente.
    /// </summary>
    public static List<ClienteConsolidado> Consolidar(IEnumerable<ClienteImportado> filas)
    {
        var porClave = new Dictionary<string, ClienteConsolidado>();
        var orden = new List<ClienteConsolidado>();

        foreach (var f in filas)
        {
            var clave = Clave(f.Nif, f.Nombre, f.Tipo);
            if (!porClave.TryGetValue(clave, out var c))
            {
                c = new ClienteConsolidado
                {
                    Nombre = f.Nombre.Length > 200 ? f.Nombre[..200] : f.Nombre,
                    Nif = f.Nif,
                    Tipo = f.Tipo,
                    FechaAlta = f.FechaAlta,
                    FechaBaja = f.FechaBaja
                };
                porClave[clave] = c;
                orden.Add(c);
            }
            else
            {
                if (f.FechaAlta < c.FechaAlta) c.FechaAlta = f.FechaAlta;
                if (f.FechaBaja is DateOnly b && (c.FechaBaja is null || b > c.FechaBaja)) c.FechaBaja = b;
            }

            c.Origenes.Add(f.Ubicacion);
            if (f.Empleado is { Length: > 0 } emp) c.Empleados.Add(emp);
            foreach (var a in f.Avisos.Where(a => !c.Avisos.Contains(a))) c.Avisos.Add(a);
            foreach (var m in f.Modelos)
            {
                var previo = c.Modelos.FindIndex(x => x.Codigo == m.Codigo);
                if (previo < 0) c.Modelos.Add(m);
                else if (m.FechaAlta < c.Modelos[previo].FechaAlta) c.Modelos[previo] = m with { Notas = m.Notas ?? c.Modelos[previo].Notas };
            }
        }

        foreach (var c in orden)
        {
            if (c.FechaBaja < c.FechaAlta) c.FechaBaja = null;
            if (c.Empleados.Count > 1)
                c.Avisos.Add($"Aparece en los cuadrantes de varios empleados ({c.EmpleadosTexto}); no se le asigna empleado.");
        }
        return orden;
    }

    /// <param name="aplicar">false = simulación: calcula el resultado sin guardar nada.</param>
    public async Task<ResultadoImportacion> ImportarAsync(IEnumerable<ClienteImportado> filas, bool aplicar, CancellationToken ct = default)
    {
        var lista = filas.ToList();
        var resultado = new ResultadoImportacion { Aplicado = aplicar, FilasLeidas = lista.Count };
        resultado.Todos.AddRange(Consolidar(lista));

        await using var db = await _fabrica.CreateDbContextAsync(ct);
        var existentes = await db.Clientes.AsNoTracking().Select(c => new { c.Nif, c.Nombre, c.Tipo }).ToListAsync(ct);
        var claves = existentes.Select(c => Clave(c.Nif, c.Nombre, c.Tipo)).ToHashSet();

        var nuevos = new List<Cliente>();
        foreach (var c in resultado.Todos)
        {
            if (claves.Contains(Clave(c.Nif, c.Nombre, c.Tipo)))
            {
                resultado.Omitidos.Add((c, "ya existía en la base de datos"));
                continue;
            }

            var entidad = new Cliente
            {
                Nombre = c.Nombre,
                Nif = c.Nif,
                Tipo = c.Tipo,
                Notas = c.Avisos.Count > 0 ? "Importado del cuadrante. Revisar: " + string.Join(" ", c.Avisos) : null,
                Altas = { new AltaCliente { FechaAlta = c.FechaAlta, FechaBaja = c.FechaBaja } }
            };
            if (entidad.Notas is { Length: > 2000 }) entidad.Notas = entidad.Notas[..2000];
            foreach (var m in c.Modelos)
                entidad.Modelos.Add(new ClienteModelo
                {
                    ModeloCodigo = m.Codigo,
                    FechaAlta = m.FechaAlta,
                    FechaBaja = m.FechaBaja,
                    Notas = m.Notas is { Length: > 500 } ? m.Notas[..500] : m.Notas
                });
            nuevos.Add(entidad);
            resultado.Creados.Add(c);
        }

        if (aplicar && nuevos.Count > 0)
        {
            db.Clientes.AddRange(nuevos);
            await db.SaveChangesAsync(ct);
        }
        return resultado;
    }

    /// <summary>
    /// Asigna a cada cliente el empleado de su cuadrante en el periodo indicado (lo crea si no existe).
    /// El empleado del cuadrante ("NURIA") se busca entre los usuarios por su nombre o su usuario.
    /// Los clientes de varios empleados o de empleados que no existen se quedan sin asignar, con un aviso.
    /// </summary>
    public async Task<ResultadoAsignacionInicial> AsignarEnPeriodoAsync(int anio, byte? trimestre,
        IEnumerable<ClienteConsolidado> clientes, CancellationToken ct = default)
    {
        // Se actúa como el primer administrador activo (si no hay ninguno, se crea el inicial).
        int adminId;
        await using (var db = await _fabrica.CreateDbContextAsync(ct))
        {
            await new InicializadorBaseDatos(_fabrica, new HashPasswordBCrypt()).CrearAdministradorInicialAsync(db, ct);
            adminId = await db.Usuarios.Where(u => u.Activo && u.Rol == Rol.Admin).OrderBy(u => u.Id).Select(u => u.Id).FirstAsync(ct);
        }
        var sesion = new Sesion();
        await using (var db = await _fabrica.CreateDbContextAsync(ct))
        {
            var admin = await db.Usuarios.AsNoTracking().SingleAsync(u => u.Id == adminId, ct);
            sesion.Iniciar(new UsuarioSesion(admin.Id, admin.Nombre, admin.NombreUsuario, admin.Rol, false));
        }
        var periodos = new ServicioPeriodos(_fabrica, new ControlAcceso(sesion));

        var nombrePeriodo = new Periodo { Anio = anio, Trimestre = trimestre }.Nombre;
        var existente = (await periodos.ListarAsync(ct)).FirstOrDefault(p => p.Anio == anio && p.Trimestre == trimestre);
        var creado = existente is null;
        var periodoId = existente?.Id ?? (await periodos.CrearAsync(anio, trimestre, copiarAnterior: false, ct)).PeriodoId;
        var resultado = new ResultadoAsignacionInicial { Periodo = nombrePeriodo, PeriodoCreado = creado };

        await using var ctx = await _fabrica.CreateDbContextAsync(ct);
        var usuarios = await ctx.Usuarios.AsNoTracking().Where(u => u.Activo).ToListAsync(ct);
        var idsClientes = (await ctx.Clientes.AsNoTracking().Select(c => new { c.Id, c.Nif, c.Nombre, c.Tipo }).ToListAsync(ct))
            .GroupBy(c => Clave(c.Nif, c.Nombre, c.Tipo)).ToDictionary(g => g.Key, g => g.First().Id);
        var asignacionPorCliente = (await periodos.AsignacionesAsync(periodoId, null, ct)).ToDictionary(a => a.ClienteId, a => a.Id);

        var porUsuario = new Dictionary<int, (string Nombre, List<int> Asignaciones)>();
        var noEncontrados = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in clientes.Where(c => c.Empleados.Count == 1))
        {
            var empleado = c.Empleados.Single();
            var usuario = BuscarUsuario(usuarios, empleado);
            if (usuario is null)
            {
                noEncontrados.Add(empleado);
                continue;
            }
            if (!idsClientes.TryGetValue(Clave(c.Nif, c.Nombre, c.Tipo), out var clienteId)
                || !asignacionPorCliente.TryGetValue(clienteId, out var asignacionId))
                continue; // no está vigente en ese periodo

            if (!porUsuario.TryGetValue(usuario.Id, out var grupo))
                porUsuario[usuario.Id] = grupo = (usuario.Nombre, new List<int>());
            grupo.Asignaciones.Add(asignacionId);
        }

        foreach (var (usuarioId, (nombre, asignaciones)) in porUsuario)
        {
            await periodos.AsignarAsync(periodoId, asignaciones, usuarioId, ct);
            resultado.AsignadosPorEmpleado[nombre] = asignaciones.Count;
        }
        foreach (var n in noEncontrados)
            resultado.Avisos.Add($"No hay ningún usuario activo que se llame «{n}»: créalo en Empleados y repite la asignación.");
        var varios = clientes.Count(c => c.Empleados.Count > 1);
        if (varios > 0)
            resultado.Avisos.Add($"{varios} cliente(s) aparecen en cuadrantes de varios empleados y quedan sin asignar.");
        return resultado;
    }

    /// <summary>Busca el usuario de un cuadrante: mismo nombre, nombre que empieza por él, o mismo usuario.</summary>
    public static Usuario? BuscarUsuario(IReadOnlyCollection<Usuario> usuarios, string empleado)
    {
        var e = TextoBusqueda.Normalizar(empleado);
        var candidatos = usuarios.Where(u =>
            TextoBusqueda.Normalizar(u.Nombre) == e
            || TextoBusqueda.Normalizar(u.Nombre).StartsWith(e + " ", StringComparison.Ordinal)
            || TextoBusqueda.Normalizar(u.NombreUsuario) == e).ToList();
        return candidatos.Count == 1 ? candidatos[0] : null;
    }

    /// <summary>Convierte "4T 2026", "4t2026" o "Anual 2026" en año y trimestre.</summary>
    public static (int Anio, byte? Trimestre)? ParsearPeriodo(string? texto)
    {
        var t = TextoBusqueda.Normalizar(texto).Replace(" ", "");
        var m = System.Text.RegularExpressions.Regex.Match(t, @"^([1-4])t(\d{4})$");
        if (m.Success) return (int.Parse(m.Groups[2].Value), byte.Parse(m.Groups[1].Value));
        m = System.Text.RegularExpressions.Regex.Match(t, @"^anual(\d{4})$");
        if (m.Success) return (int.Parse(m.Groups[1].Value), null);
        return null;
    }
}
