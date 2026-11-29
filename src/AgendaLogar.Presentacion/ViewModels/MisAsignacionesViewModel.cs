using System.Collections.ObjectModel;
using AgendaLogar.Core.Dominio;
using AgendaLogar.Core.Servicios;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AgendaLogar.Presentacion.ViewModels;

/// <summary>Filtro por estado de la vista del empleado (RF-18).</summary>
public enum FiltroEstadoAsignacion
{
    Todos,
    Pendientes,
    HechosSinMandar,
    Listos
}

/// <summary>
/// Vista del empleado (Hito 4): sus clientes del periodo en pestañas de personas físicas y sociedades (CU-03, CU-04),
/// con progreso, búsqueda y filtro por estado (RF-17, RF-18) y la ficha del cliente (CU-05, CU-06, CU-07).
/// </summary>
public abstract partial class MisAsignacionesViewModel : ViewModelBase
{
    private readonly ServicioMisAsignaciones _servicio;
    private readonly bool _anual;
    private readonly int? _usuarioId;
    private readonly int? _periodoInicialId;
    private readonly string? _nombreEmpleado;
    private List<MiAsignacion> _todas = new();
    private bool _cargando;

    /// <param name="usuarioId">Empleado cuyas asignaciones se ven; null = el usuario conectado.</param>
    /// <param name="periodoInicialId">Periodo que se abre; null = el periodo en curso.</param>
    protected MisAsignacionesViewModel(ServicioMisAsignaciones servicio, bool anual,
        int? usuarioId = null, int? periodoInicialId = null, string? nombreEmpleado = null)
    {
        _servicio = servicio;
        _anual = anual;
        _usuarioId = usuarioId;
        _periodoInicialId = periodoInicialId;
        _nombreEmpleado = nombreEmpleado;
    }

    /// <summary>true cuando el administrador ve el detalle de otro empleado (RF-51).</summary>
    public bool EsDetalle => _usuarioId is not null;

    public string Titulo => EsDetalle
        ? $"{_nombreEmpleado} · {(_anual ? "Anual" : "Trimestral")}"
        : _anual ? "Mis asignaciones · Anual" : "Mis asignaciones · Trimestral";
    public string Subtitulo => EsDetalle
        ? $"Los clientes de {_nombreEmpleado}, tal y como los ve. Puedes abrir sus fichas."
        : _anual
            ? "Tus clientes de la campaña anual: 390, 190, 180, 347 y Renta."
            : "Tus clientes del trimestre. Pulsa sobre uno para abrir su ficha.";
    public string Icono => _anual ? "" : "";

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private string? _aviso;

    // ---------------- Periodo (RF-12) ----------------

    public ObservableCollection<PeriodoOpcion> Periodos { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HayPeriodo), nameof(SoloLectura), nameof(PuedeEditar))]
    private PeriodoOpcion? _periodoSeleccionado;

    public bool HayPeriodo => PeriodoSeleccionado is not null;
    public bool NoHayPeriodos => !_cargando && Periodos.Count == 0;

    /// <summary>Con el periodo cerrado, la ficha es de solo lectura (RF-45).</summary>
    public bool SoloLectura => PeriodoSeleccionado is { Abierto: false };
    public bool PuedeEditar => !SoloLectura;

    partial void OnPeriodoSeleccionadoChanged(PeriodoOpcion? value)
    {
        if (!_cargando) _ = CargarAsignacionesAsync();
    }

    public override async Task AlEntrarAsync()
    {
        _cargando = true;
        await Ejecutar(async () =>
        {
            var periodos = await _servicio.PeriodosAsync(_anual);
            Periodos.Clear();
            foreach (var p in periodos) Periodos.Add(p);
            PeriodoSeleccionado = periodos.FirstOrDefault(p => p.Id == _periodoInicialId)
                ?? ServicioMisAsignaciones.PeriodoPorDefecto(periodos, DateOnly.FromDateTime(DateTime.Today));
        });
        _cargando = false;
        OnPropertyChanged(nameof(NoHayPeriodos));
        await CargarAsignacionesAsync();
    }

    [RelayCommand]
    public async Task CargarAsignacionesAsync()
    {
        if (PeriodoSeleccionado is not { } p)
        {
            _todas = new();
            Refrescar();
            return;
        }

        var idSeleccionada = Seleccionada?.Id;
        await Ejecutar(async () =>
        {
            _todas = (await _servicio.AsignacionesAsync(p.Id, _usuarioId)).ToList();

            // RF-11: si no hay clientes de un tipo pero sí del otro, se abre la pestaña que tiene clientes.
            var fisicas = _todas.Count(a => a.Tipo == TipoCliente.Fisica);
            var sociedades = _todas.Count - fisicas;
            if (Pestana == TipoCliente.Fisica && fisicas == 0 && sociedades > 0) _pestana = TipoCliente.Sociedad;
            else if (Pestana == TipoCliente.Sociedad && sociedades == 0 && fisicas > 0) _pestana = TipoCliente.Fisica;
        });
        Refrescar();
        if (idSeleccionada is int id && Filas.FirstOrDefault(f => f.Id == id) is { } fila)
            Seleccionada = fila;
    }

    // ---------------- Pestañas (RF-11) ----------------

    [ObservableProperty]
    private TipoCliente _pestana = TipoCliente.Fisica;

    partial void OnPestanaChanged(TipoCliente value) => Refrescar();

    public string TextoFisicas => $"Personas físicas ({_todas.Count(a => a.Tipo == TipoCliente.Fisica)})";
    public string TextoSociedades => $"Sociedades ({_todas.Count(a => a.Tipo == TipoCliente.Sociedad)})";

    [RelayCommand]
    private void VerPestana(string tipo) =>
        Pestana = tipo == nameof(TipoCliente.Sociedad) ? TipoCliente.Sociedad : TipoCliente.Fisica;

    // ---------------- Búsqueda y filtros (RF-17, RF-18) ----------------

    [ObservableProperty]
    private string _textoBusqueda = string.Empty;

    partial void OnTextoBusquedaChanged(string value) => Refrescar();

    [ObservableProperty]
    private FiltroEstadoAsignacion _filtro = FiltroEstadoAsignacion.Todos;

    partial void OnFiltroChanged(FiltroEstadoAsignacion value) => Refrescar();

    [RelayCommand]
    private void Filtrar(string filtro) =>
        Filtro = Enum.TryParse<FiltroEstadoAsignacion>(filtro, out var f) ? f : FiltroEstadoAsignacion.Todos;

    /// <summary>Clientes de la pestaña que coinciden con la búsqueda (base de los recuentos de RF-18).</summary>
    private List<MiAsignacion> DeLaPestana()
    {
        var texto = Core.Dominio.TextoBusqueda.Normalizar(TextoBusqueda);
        var nif = ValidadorNif.Normalizar(TextoBusqueda);
        return _todas
            .Where(a => a.Tipo == Pestana)
            .Where(a => texto.Length == 0 || Core.Dominio.TextoBusqueda.Normalizar(a.Cliente).Contains(texto) || (nif.Length > 0 && a.Nif.Contains(nif)))
            .ToList();
    }

    private static bool Cumple(MiAsignacion a, FiltroEstadoAsignacion f) => f switch
    {
        FiltroEstadoAsignacion.Pendientes => a.Estado == EstadoAsignacion.Pendiente,
        FiltroEstadoAsignacion.HechosSinMandar => a.Estado == EstadoAsignacion.Hecho,
        FiltroEstadoAsignacion.Listos => a.Estado == EstadoAsignacion.ListoParaMandar,
        _ => true
    };

    private int Contar(FiltroEstadoAsignacion f) => DeLaPestana().Count(a => Cumple(a, f));

    public string TextoTodos => $"Todos ({Contar(FiltroEstadoAsignacion.Todos)})";
    public string TextoPendientes => $"Pendientes de hacer ({Contar(FiltroEstadoAsignacion.Pendientes)})";
    public string TextoHechos => $"Hechos, sin mandar ({Contar(FiltroEstadoAsignacion.HechosSinMandar)})";
    public string TextoListos => $"Listos para mandar ({Contar(FiltroEstadoAsignacion.Listos)})";

    public ObservableCollection<MiAsignacion> Filas { get; } = new();

    // ---------------- Progreso (RF-17) ----------------

    public int TotalPestana => _todas.Count(a => a.Tipo == Pestana);
    public int ListosPestana => _todas.Count(a => a.Tipo == Pestana && a.Estado == EstadoAsignacion.ListoParaMandar);
    public string TextoProgreso => TotalPestana == 0 ? "Sin clientes" : $"{ListosPestana} de {TotalPestana} listos para mandar";
    public double Porcentaje => TotalPestana == 0 ? 0 : 100.0 * ListosPestana / TotalPestana;

    public bool SinAsignaciones => HayPeriodo && _todas.Count == 0;
    public bool PestanaVacia => _todas.Count > 0 && TotalPestana == 0;
    public bool SinResultados => TotalPestana > 0 && Filas.Count == 0;

    private void Refrescar()
    {
        var filas = DeLaPestana().Where(a => Cumple(a, Filtro)).ToList();
        Filas.Clear();
        foreach (var f in filas) Filas.Add(f);

        foreach (var nombre in new[]
                 {
                     nameof(TextoFisicas), nameof(TextoSociedades), nameof(TextoTodos), nameof(TextoPendientes),
                     nameof(TextoHechos), nameof(TextoListos), nameof(TotalPestana), nameof(ListosPestana),
                     nameof(TextoProgreso), nameof(Porcentaje), nameof(SinAsignaciones), nameof(PestanaVacia),
                     nameof(SinResultados), nameof(Pestana)
                 })
            OnPropertyChanged(nombre);

        if (Seleccionada is { } s && filas.All(f => f.Id != s.Id))
            Seleccionada = null;
    }

    // ---------------- Ficha del cliente (CU-05, CU-06, CU-07) ----------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FichaVisible))]
    private MiAsignacion? _seleccionada;

    public bool FichaVisible => Seleccionada is not null;

    [ObservableProperty]
    private bool _fichaHecho;

    [ObservableProperty]
    private bool _fichaListo;

    [ObservableProperty]
    private string _fichaImporte = string.Empty;

    [ObservableProperty]
    private string _fichaObservaciones = string.Empty;

    [ObservableProperty]
    private string? _errorFicha;

    /// <summary>RNF-05: cambios registrados del cliente seleccionado.</summary>
    public ObservableCollection<CambioRegistrado> HistorialFicha { get; } = new();

    public bool HayHistorial => HistorialFicha.Count > 0;

    private async Task CargarHistorialAsync(int asignacionId)
    {
        try
        {
            var cambios = await _servicio.HistorialAsync(asignacionId);
            if (Seleccionada?.Id != asignacionId) return;
            HistorialFicha.Clear();
            foreach (var c in cambios) HistorialFicha.Add(c);
        }
        catch (Exception)
        {
            // El historial es informativo: si falla, la ficha se puede usar igual.
        }
        OnPropertyChanged(nameof(HayHistorial));
    }

    partial void OnSeleccionadaChanged(MiAsignacion? value)
    {
        ErrorFicha = null;
        HistorialFicha.Clear();
        OnPropertyChanged(nameof(HayHistorial));
        if (value is null) return;
        _ = CargarHistorialAsync(value.Id);
        _fichaListo = value.Estado == EstadoAsignacion.ListoParaMandar;
        _fichaHecho = value.Estado != EstadoAsignacion.Pendiente;
        OnPropertyChanged(nameof(FichaListo));
        OnPropertyChanged(nameof(FichaHecho));
        FichaImporte = value.Importe is decimal i ? i.ToString("N2", new System.Globalization.CultureInfo("es-ES")) : string.Empty;
        FichaObservaciones = value.Observaciones ?? string.Empty;
    }

    // "Listo para mandar" implica "Hecho" (CU-05).
    partial void OnFichaListoChanged(bool value)
    {
        if (value && !FichaHecho) FichaHecho = true;
    }

    partial void OnFichaHechoChanged(bool value)
    {
        if (!value && FichaListo) FichaListo = false;
    }

    public EstadoAsignacion EstadoFicha => FichaListo ? EstadoAsignacion.ListoParaMandar
        : FichaHecho ? EstadoAsignacion.Hecho
        : EstadoAsignacion.Pendiente;

    [RelayCommand]
    private void CerrarFicha() => Seleccionada = null;

    [RelayCommand]
    private async Task GuardarFichaAsync()
    {
        if (Seleccionada is not { } a) return;
        ErrorFicha = null;

        if (!ServicioMisAsignaciones.TryParsearImporte(FichaImporte, out var importe))
        {
            ErrorFicha = "El importe no es válido. Escribe un número, por ejemplo 1.234,56 o -120.";
            return;
        }

        Ocupado = true;
        try
        {
            var guardada = await _servicio.ActualizarAsync(a.Id, new CambiosFicha(EstadoFicha, importe, FichaObservaciones));
            var i = _todas.FindIndex(x => x.Id == guardada.Id);
            if (i >= 0) _todas[i] = guardada;
            Aviso = $"{guardada.Cliente}: {guardada.EstadoTexto.ToLowerInvariant()}" +
                    (guardada.Importe is null ? "." : $", {guardada.ImporteTexto}.");
            Seleccionada = null;
            Refrescar();
        }
        catch (Exception ex) when (ex is ReglaNegocioException or AccesoDenegadoException)
        {
            ErrorFicha = ex.Message;
        }
        catch (Exception ex)
        {
            ErrorFicha = $"No se ha podido guardar: {ex.GetBaseException().Message}";
        }
        finally
        {
            Ocupado = false;
        }
    }

    private async Task Ejecutar(Func<Task> accion)
    {
        Error = null;
        Ocupado = true;
        try
        {
            await accion();
        }
        catch (Exception ex) when (ex is ReglaNegocioException or AccesoDenegadoException)
        {
            Error = ex.Message;
        }
        catch (Exception ex)
        {
            Error = $"Ha ocurrido un error: {ex.GetBaseException().Message}";
        }
        finally
        {
            Ocupado = false;
        }
    }
}

/// <summary>RF-51: el administrador ve las asignaciones de un empleado con su misma vista.</summary>
[Navegacion.SoloAdministrador]
public sealed partial class DetalleEmpleadoViewModel : MisAsignacionesViewModel
{
    private readonly Navegacion.INavegacionService _navegacion;

    public DetalleEmpleadoViewModel(ServicioMisAsignaciones servicio, Navegacion.ContextoSeguimiento contexto,
        Navegacion.INavegacionService navegacion)
        : base(servicio, contexto.EsAnual, contexto.EmpleadoId, contexto.PeriodoId, contexto.EmpleadoNombre)
    {
        _navegacion = navegacion;
    }

    [RelayCommand]
    private void Volver() => _navegacion.NavegarA<SeguimientoViewModel>();
}

/// <summary>CU-03: mis asignaciones del trimestre.</summary>
public sealed class MisAsignacionesTrimestralViewModel : MisAsignacionesViewModel
{
    public MisAsignacionesTrimestralViewModel(ServicioMisAsignaciones servicio) : base(servicio, anual: false) { }
}

/// <summary>CU-04: mis asignaciones anuales.</summary>
public sealed class MisAsignacionesAnualViewModel : MisAsignacionesViewModel
{
    public MisAsignacionesAnualViewModel(ServicioMisAsignaciones servicio) : base(servicio, anual: true) { }
}
