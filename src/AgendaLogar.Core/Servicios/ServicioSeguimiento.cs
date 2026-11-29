using AgendaLogar.Core.Datos;
using AgendaLogar.Core.Dominio;
using AgendaLogar.Core.Seguridad;
using Microsoft.EntityFrameworkCore;

namespace AgendaLogar.Core.Servicios;

/// <summary>Progreso de un empleado en un periodo (RF-50).</summary>
public sealed record ProgresoEmpleado(int UsuarioId, string Nombre, bool Activo, int Total, int Pendientes, int Hechos, int Listos)
{
    public double Porcentaje => Total == 0 ? 0 : 100.0 * Listos / Total;
    public string PorcentajeTexto => $"{Porcentaje:0}%";
}

/// <summary>Panel de seguimiento de un periodo (CU-18).</summary>
public sealed record PanelSeguimiento(PeriodoOpcion Periodo, IReadOnlyList<ProgresoEmpleado> Empleados,
    int Total, int SinAsignar, int Pendientes, int Hechos, int Listos)
{
    public double Porcentaje => Total == 0 ? 0 : 100.0 * Listos / Total;
}

/// <summary>Un cliente pendiente de hacer en el listado global (RF-51b).</summary>
public sealed record PendienteGlobal(int AsignacionId, string Cliente, string Nif, TipoCliente Tipo, string Modelos,
    int? UsuarioId, string Empleado, DateOnly? BajaEnPeriodo)
{
    public string TipoTexto => Tipo == TipoCliente.Fisica ? "Persona física" : "Sociedad";
    public string EtiquetaBaja => BajaEnPeriodo is DateOnly b ? $"Baja {b:dd/MM/yyyy}" : string.Empty;
}

/// <summary>Seguimiento del trabajo (Hito 5). Solo para el administrador.</summary>
public class ServicioSeguimiento
{
    private readonly IDbContextFactory<AgendaLogarDbContext> _fabrica;
    private readonly ControlAcceso _acceso;

    public ServicioSeguimiento(IDbContextFactory<AgendaLogarDbContext> fabrica, ControlAcceso acceso)
    {
        _fabrica = fabrica;
        _acceso = acceso;
    }

    /// <summary>Todos los periodos (trimestrales y anuales), del más reciente al más antiguo.</summary>
    public async Task<IReadOnlyList<PeriodoOpcion>> PeriodosAsync(CancellationToken ct = default)
    {
        await using var db = await _fabrica.CreateDbContextAsync(ct);
        await _acceso.RequerirAdminAsync(db, ct);
        var lista = await db.Periodos.AsNoTracking()
            .Select(p => new PeriodoOpcion(p.Id, p.Anio, p.Trimestre, p.Estado)).ToListAsync(ct);
        return lista.OrderByDescending(p => p.Anio).ThenByDescending(p => p.Trimestre ?? 5).ToList();
    }

    /// <summary>
    /// CU-18 / RF-50: por cada empleado con clientes en el periodo, sus pendientes, hechos, listos y porcentaje.
    /// También aparecen los usuarios activos sin clientes (con 0), para ver a quién se puede repartir.
    /// </summary>
    public async Task<PanelSeguimiento> PanelAsync(int periodoId, CancellationToken ct = default)
    {
        await using var db = await _fabrica.CreateDbContextAsync(ct);
        await _acceso.RequerirAdminAsync(db, ct);

        var periodo = await db.Periodos.AsNoTracking().SingleOrDefaultAsync(p => p.Id == periodoId, ct)
            ?? throw new ReglaNegocioException("El periodo no existe.");
        var asignaciones = await db.Asignaciones.AsNoTracking()
            .Where(a => a.PeriodoId == periodoId)
            .Select(a => new { a.UsuarioId, a.Estado })
            .ToListAsync(ct);
        var usuarios = await db.Usuarios.AsNoTracking().Select(u => new { u.Id, u.Nombre, u.Activo }).ToListAsync(ct);

        var porUsuario = asignaciones.Where(a => a.UsuarioId is not null).ToLookup(a => a.UsuarioId!.Value);
        var empleados = usuarios
            .Where(u => u.Activo || porUsuario.Contains(u.Id))
            .Select(u =>
            {
                var suyas = porUsuario[u.Id].ToList();
                return new ProgresoEmpleado(u.Id, u.Nombre, u.Activo, suyas.Count,
                    suyas.Count(a => a.Estado == EstadoAsignacion.Pendiente),
                    suyas.Count(a => a.Estado == EstadoAsignacion.Hecho),
                    suyas.Count(a => a.Estado == EstadoAsignacion.ListoParaMandar));
            })
            .OrderByDescending(e => e.Total > 0).ThenBy(e => e.Nombre)
            .ToList();

        return new PanelSeguimiento(
            new PeriodoOpcion(periodo.Id, periodo.Anio, periodo.Trimestre, periodo.Estado),
            empleados,
            asignaciones.Count,
            asignaciones.Count(a => a.UsuarioId is null),
            asignaciones.Count(a => a.Estado == EstadoAsignacion.Pendiente),
            asignaciones.Count(a => a.Estado == EstadoAsignacion.Hecho),
            asignaciones.Count(a => a.Estado == EstadoAsignacion.ListoParaMandar));
    }

    /// <summary>
    /// RF-51b: clientes pendientes de hacer del periodo, de todos los empleados (y los sin asignar),
    /// con el empleado de cada uno. Filtrable por empleado y por tipo de cliente.
    /// </summary>
    public async Task<IReadOnlyList<PendienteGlobal>> PendientesAsync(int periodoId, int? empleadoId = null,
        bool soloSinAsignar = false, TipoCliente? tipo = null, CancellationToken ct = default)
    {
        await using var db = await _fabrica.CreateDbContextAsync(ct);
        await _acceso.RequerirAdminAsync(db, ct);

        var periodo = await db.Periodos.AsNoTracking().SingleOrDefaultAsync(p => p.Id == periodoId, ct)
            ?? throw new ReglaNegocioException("El periodo no existe.");
        var catalogo = await db.Modelos.AsNoTracking().ToDictionaryAsync(m => m.Codigo, ct);

        var consulta = db.Asignaciones.AsNoTracking()
            .Where(a => a.PeriodoId == periodoId && a.Estado == EstadoAsignacion.Pendiente);
        if (soloSinAsignar) consulta = consulta.Where(a => a.UsuarioId == null);
        else if (empleadoId is int e) consulta = consulta.Where(a => a.UsuarioId == e);
        if (tipo is TipoCliente t) consulta = consulta.Where(a => a.Cliente.Tipo == t);

        var lista = await consulta
            .Include(a => a.Cliente).ThenInclude(c => c.Altas)
            .Include(a => a.Cliente).ThenInclude(c => c.Modelos)
            .Include(a => a.Usuario)
            .AsSplitQuery()
            .ToListAsync(ct);

        return lista
            .Select(a => new PendienteGlobal(a.Id, a.Cliente.Nombre, a.Cliente.Nif, a.Cliente.Tipo,
                string.Join(", ", ReglasPeriodo.ModelosVigentes(a.Cliente, periodo, catalogo)),
                a.UsuarioId, a.Usuario?.Nombre ?? ClienteResumen.SinAsignar,
                ReglasPeriodo.BajaDentroDelPeriodo(a.Cliente, periodo)))
            .OrderBy(p => p.UsuarioId is null).ThenBy(p => TextoBusqueda.Normalizar(p.Empleado), StringComparer.Ordinal)
            .ThenBy(p => TextoBusqueda.Normalizar(p.Cliente), StringComparer.Ordinal)
            .ToList();
    }
}
