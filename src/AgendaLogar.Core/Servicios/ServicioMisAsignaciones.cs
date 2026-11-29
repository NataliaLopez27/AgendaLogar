using System.Globalization;
using AgendaLogar.Core.Datos;
using AgendaLogar.Core.Dominio;
using AgendaLogar.Core.Seguridad;
using Microsoft.EntityFrameworkCore;

namespace AgendaLogar.Core.Servicios;

/// <summary>Periodo que se puede elegir en la vista del empleado.</summary>
public sealed record PeriodoOpcion(int Id, int Anio, byte? Trimestre, EstadoPeriodo Estado)
{
    public string Nombre => Trimestre is byte t ? $"{t}T {Anio}" : $"Anual {Anio}";
    public bool Abierto => Estado == EstadoPeriodo.Abierto;
    public string Texto => Abierto ? Nombre : $"{Nombre} (cerrado)";
    public override string ToString() => Texto;
}

/// <summary>Un cliente asignado al empleado en un periodo (CU-03, CU-04).</summary>
public sealed record MiAsignacion(
    int Id, int ClienteId, string Cliente, string Nif, TipoCliente Tipo, IReadOnlyList<string> Modelos,
    EstadoAsignacion Estado, decimal? Importe, string? Observaciones, DateOnly? BajaEnPeriodo,
    DateTime? FechaHecho, DateTime? FechaListo, DateTime? ModificadoEn, string? ModificadoPor)
{
    private static readonly CultureInfo Es = new("es-ES");

    public string ModelosTexto => string.Join(" · ", Modelos);
    public string EtiquetaBaja => BajaEnPeriodo is DateOnly b ? $"Baja {b:dd/MM/yyyy}" : string.Empty;
    public bool TieneObservaciones => !string.IsNullOrWhiteSpace(Observaciones);
    public string ImporteTexto => Importe is decimal i ? i.ToString("N2", Es) + " €" : "—";

    public string EstadoTexto => Estado switch
    {
        EstadoAsignacion.Hecho => "Hecho",
        EstadoAsignacion.ListoParaMandar => "Listo para mandar",
        _ => "Pendiente"
    };

    public string UltimaModificacion => ModificadoEn is DateTime f
        ? $"Última modificación: {f:dd/MM/yyyy HH:mm}" + (ModificadoPor is null ? "" : $" por {ModificadoPor}")
        : "Sin cambios todavía";
}

/// <summary>Un cambio del historial de una asignación, con los valores en texto legible (RNF-05).</summary>
public sealed record CambioRegistrado(DateTime Fecha, string Usuario, string Campo, string Antes, string Despues)
{
    public string Texto => $"{Campo}: {Antes} → {Despues}";
    public string Cabecera => $"{Fecha:dd/MM/yyyy HH:mm} · {Usuario}";
}

/// <summary>Cambios de la ficha del cliente (CU-05, CU-06, CU-07).</summary>
public sealed record CambiosFicha(EstadoAsignacion Estado, decimal? Importe, string? Observaciones);

/// <summary>
/// Vista del empleado: sus asignaciones y la ficha de cada cliente (Hito 4).
/// Un empleado solo ve y modifica lo suyo; la comprobación se hace aquí (RNF-04b).
/// </summary>
public class ServicioMisAsignaciones
{
    public const decimal ImporteMaximo = 999_999_999.99m;

    private readonly IDbContextFactory<AgendaLogarDbContext> _fabrica;
    private readonly ControlAcceso _acceso;

    public ServicioMisAsignaciones(IDbContextFactory<AgendaLogarDbContext> fabrica, ControlAcceso acceso)
    {
        _fabrica = fabrica;
        _acceso = acceso;
    }

    /// <summary>Periodos trimestrales o anuales, del más reciente al más antiguo.</summary>
    public async Task<IReadOnlyList<PeriodoOpcion>> PeriodosAsync(bool anuales, CancellationToken ct = default)
    {
        _acceso.RequerirSesion();
        await using var db = await _fabrica.CreateDbContextAsync(ct);
        var periodos = await db.Periodos.AsNoTracking()
            .Where(p => anuales ? p.Trimestre == null : p.Trimestre != null)
            .Select(p => new PeriodoOpcion(p.Id, p.Anio, p.Trimestre, p.Estado))
            .ToListAsync(ct);
        return periodos.OrderByDescending(p => p.Anio).ThenByDescending(p => p.Trimestre).ToList();
    }

    /// <summary>
    /// RF-12: periodo que se muestra por defecto. Trimestral: el que contiene la fecha, o el último ya empezado.
    /// Anual: el último cuyo año no sea posterior al de la fecha.
    /// </summary>
    public static PeriodoOpcion? PeriodoPorDefecto(IReadOnlyList<PeriodoOpcion> periodos, DateOnly hoy)
    {
        if (periodos.Count == 0) return null;
        var empezados = periodos
            .Where(p => new Periodo { Anio = p.Anio, Trimestre = p.Trimestre }.FechaInicio <= hoy || (p.Trimestre is null && p.Anio <= hoy.Year))
            .OrderByDescending(p => p.Anio).ThenByDescending(p => p.Trimestre)
            .ToList();
        return empezados.FirstOrDefault() ?? periodos.OrderBy(p => p.Anio).ThenBy(p => p.Trimestre).First();
    }

    /// <summary>
    /// CU-03 / CU-04: asignaciones del usuario en el periodo, con los modelos vigentes (RN-02).
    /// Por defecto, las del usuario conectado; el administrador puede pedir las de otro (RF-51).
    /// </summary>
    public async Task<IReadOnlyList<MiAsignacion>> AsignacionesAsync(int periodoId, int? usuarioId = null, CancellationToken ct = default)
    {
        var sesion = _acceso.RequerirSesion();
        var usuario = usuarioId ?? sesion.Id;
        _acceso.RequerirPropietarioOAdmin(usuario);

        await using var db = await _fabrica.CreateDbContextAsync(ct);
        var periodo = await db.Periodos.AsNoTracking().SingleOrDefaultAsync(p => p.Id == periodoId, ct)
            ?? throw new ReglaNegocioException("El periodo no existe.");
        var catalogo = await db.Modelos.AsNoTracking().ToDictionaryAsync(m => m.Codigo, ct);

        var asignaciones = await db.Asignaciones.AsNoTracking()
            .Where(a => a.PeriodoId == periodoId && a.UsuarioId == usuario)
            .Include(a => a.Cliente).ThenInclude(c => c.Altas)
            .Include(a => a.Cliente).ThenInclude(c => c.Modelos)
            .Include(a => a.ModificadoPor)
            .AsSplitQuery()
            .ToListAsync(ct);

        return asignaciones
            .Select(a => new MiAsignacion(a.Id, a.ClienteId, a.Cliente.Nombre, a.Cliente.Nif, a.Cliente.Tipo,
                ReglasPeriodo.ModelosVigentes(a.Cliente, periodo, catalogo), a.Estado, a.Importe, a.Observaciones,
                ReglasPeriodo.BajaDentroDelPeriodo(a.Cliente, periodo), a.FechaHecho, a.FechaListo,
                a.ModificadoEn, a.ModificadoPor?.Nombre))
            .OrderBy(a => TextoBusqueda.Normalizar(a.Cliente), StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// CU-05 / CU-06 / CU-07: guarda el estado, el importe y las observaciones de la ficha.
    /// Solo el empleado asignado o el administrador, y solo con el periodo abierto.
    /// Registra la fecha y el usuario y deja cada cambio en el historial (RNF-05).
    /// </summary>
    public async Task<MiAsignacion> ActualizarAsync(int asignacionId, CambiosFicha cambios, CancellationToken ct = default)
    {
        var sesion = _acceso.RequerirSesion();
        await using var db = await _fabrica.CreateDbContextAsync(ct);

        var a = await db.Asignaciones.Include(x => x.Periodo).SingleOrDefaultAsync(x => x.Id == asignacionId, ct)
            ?? throw new ReglaNegocioException("La asignación no existe.");
        _acceso.RequerirPropietarioOAdmin(a.UsuarioId);
        if (sesion.EsAdmin)
            await _acceso.RequerirAdminAsync(db, ct);
        if (a.Periodo.Estado != EstadoPeriodo.Abierto)
            throw new ReglaNegocioException($"El {a.Periodo.Nombre} está cerrado: no se pueden hacer cambios.");

        if (!Enum.IsDefined(cambios.Estado))
            throw new ReglaNegocioException("El estado no es válido.");
        if (cambios.Importe is decimal imp && Math.Abs(imp) > ImporteMaximo)
            throw new ReglaNegocioException("El importe es demasiado grande.");
        var obs = string.IsNullOrWhiteSpace(cambios.Observaciones) ? null : cambios.Observaciones.Trim();
        if (obs is { Length: > 2000 })
            throw new ReglaNegocioException("Las observaciones no pueden tener más de 2000 caracteres.");
        var importe = cambios.Importe is decimal i ? Math.Round(i, 2) : (decimal?)null;

        var ahora = DateTime.Now;
        var hayCambios = false;
        void Registrar(string campo, string? antes, string? despues)
        {
            if (antes == despues) return;
            hayCambios = true;
            db.HistorialAsignaciones.Add(new HistorialAsignacion
            {
                AsignacionId = a.Id, Campo = campo, ValorAnterior = antes, ValorNuevo = despues,
                UsuarioId = sesion.Id, Fecha = ahora
            });
        }

        Registrar("Estado", a.Estado.ToString(), cambios.Estado.ToString());
        // Se comparan los números (10.00 y 10 son el mismo importe) y se guardan siempre con dos decimales.
        if (a.Importe != importe)
            Registrar("Importe", a.Importe?.ToString("0.00", CultureInfo.InvariantCulture), importe?.ToString("0.00", CultureInfo.InvariantCulture));
        Registrar("Observaciones", a.Observaciones, obs);

        if (cambios.Estado != a.Estado)
        {
            a.FechaHecho = cambios.Estado == EstadoAsignacion.Pendiente ? null : a.FechaHecho ?? ahora;
            a.FechaListo = cambios.Estado == EstadoAsignacion.ListoParaMandar ? a.FechaListo ?? ahora : null;
        }
        a.Estado = cambios.Estado;
        a.Importe = importe;
        a.Observaciones = obs;
        if (hayCambios)
        {
            a.ModificadoPorId = sesion.Id;
            a.ModificadoEn = ahora;
        }
        await db.SaveChangesAsync(ct);

        return (await AsignacionesAsync(a.PeriodoId, a.UsuarioId, ct)).Single(x => x.Id == a.Id);
    }

    /// <summary>
    /// RNF-05: historial de cambios de una asignación, del más reciente al más antiguo.
    /// Lo pueden ver el empleado asignado y el administrador.
    /// </summary>
    public async Task<IReadOnlyList<CambioRegistrado>> HistorialAsync(int asignacionId, CancellationToken ct = default)
    {
        _acceso.RequerirSesion();
        await using var db = await _fabrica.CreateDbContextAsync(ct);
        var a = await db.Asignaciones.AsNoTracking().SingleOrDefaultAsync(x => x.Id == asignacionId, ct)
            ?? throw new ReglaNegocioException("La asignación no existe.");
        _acceso.RequerirPropietarioOAdmin(a.UsuarioId);

        var registros = await db.HistorialAsignaciones.AsNoTracking()
            .Where(h => h.AsignacionId == asignacionId)
            .Select(h => new { h.Id, h.Fecha, Usuario = h.Usuario.Nombre, h.Campo, h.ValorAnterior, h.ValorNuevo })
            .ToListAsync(ct);
        var nombres = await db.Usuarios.AsNoTracking().ToDictionaryAsync(u => u.Id.ToString(), u => u.Nombre, ct);

        string Legible(string campo, string? valor)
        {
            if (string.IsNullOrEmpty(valor))
                return campo == "Empleado" ? ClienteResumen.SinAsignar : "(vacío)";
            return campo switch
            {
                "Estado" => Enum.TryParse<EstadoAsignacion>(valor, out var e) ? e switch
                {
                    EstadoAsignacion.Hecho => "Hecho",
                    EstadoAsignacion.ListoParaMandar => "Listo para mandar",
                    _ => "Pendiente"
                } : valor,
                "Importe" => decimal.TryParse(valor, NumberStyles.Number, CultureInfo.InvariantCulture, out var i)
                    ? i.ToString("N2", new CultureInfo("es-ES")) + " €" : valor,
                "Empleado" => nombres.TryGetValue(valor, out var n) ? n : valor,
                _ => valor
            };
        }

        return registros
            .OrderByDescending(r => r.Fecha).ThenByDescending(r => r.Id)
            .Select(r => new CambioRegistrado(r.Fecha, r.Usuario, r.Campo, Legible(r.Campo, r.ValorAnterior), Legible(r.Campo, r.ValorNuevo)))
            .ToList();
    }

    /// <summary>
    /// Convierte el importe escrito por el usuario: "1.234,56", "-120", "0", "12,5 €", "12.50".
    /// Vacío = sin importe. Devuelve false si no es un número.
    /// </summary>
    public static bool TryParsearImporte(string? texto, out decimal? importe)
    {
        importe = null;
        var t = (texto ?? string.Empty).Replace("€", "").Replace(" ", "").Trim();
        if (t.Length == 0) return true;

        CultureInfo cultura;
        if (t.Contains(','))
            cultura = new CultureInfo("es-ES");                  // coma decimal y punto de miles
        else if (t.Contains('.') && t[(t.LastIndexOf('.') + 1)..].Length == 3 && t.Count(c => c == '.') >= 1 && !t.EndsWith('.'))
            cultura = new CultureInfo("es-ES");                  // "1.234" = mil doscientos treinta y cuatro
        else
            cultura = CultureInfo.InvariantCulture;               // "12.50" = doce con cincuenta

        if (!decimal.TryParse(t, NumberStyles.Number, cultura, out var valor)) return false;
        importe = valor;
        return true;
    }
}
