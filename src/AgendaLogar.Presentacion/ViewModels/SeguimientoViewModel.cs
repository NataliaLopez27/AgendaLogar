using System.Collections.ObjectModel;
using AgendaLogar.Core.Dominio;
using AgendaLogar.Core.Servicios;
using AgendaLogar.Presentacion.Navegacion;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AgendaLogar.Presentacion.ViewModels;

/// <summary>
/// CU-18: panel de seguimiento del administrador. Progreso por empleado (RF-50), detalle de cada uno (RF-51)
/// y listado global de pendientes de hacer (RF-51b).
/// </summary>
[SoloAdministrador]
public partial class SeguimientoViewModel : ViewModelBase
{
    private readonly ServicioSeguimiento _seguimiento;
    private readonly INavegacionService _navegacion;
    private readonly ContextoSeguimiento _contexto;
    private readonly ServicioExportacion? _exportacion;
    private readonly IDialogos? _dialogos;
    private bool _cargando;

    public SeguimientoViewModel(ServicioSeguimiento seguimiento, INavegacionService navegacion, ContextoSeguimiento contexto,
        ServicioExportacion? exportacion = null, IDialogos? dialogos = null)
    {
        _seguimiento = seguimiento;
        _navegacion = navegacion;
        _contexto = contexto;
        _exportacion = exportacion;
        _dialogos = dialogos;
    }

    [ObservableProperty]
    private string? _error;

    [ObservableProperty]
    private string? _aviso;

    // ---------------- Exportar a Excel (CU-20) ----------------

    /// <summary>Exporta el periodo completo.</summary>
    [RelayCommand]
    private Task ExportarPeriodoAsync() => ExportarAsync(null);

    /// <summary>Exporta solo los clientes de un empleado.</summary>
    [RelayCommand]
    private Task ExportarEmpleadoAsync(ProgresoEmpleado? empleado) => empleado is null ? Task.CompletedTask : ExportarAsync(empleado);

    private async Task ExportarAsync(ProgresoEmpleado? empleado)
    {
        if (_exportacion is null || _dialogos is null || PeriodoSeleccionado is not { } p) return;
        var ruta = _dialogos.ElegirArchivoParaGuardar(
            ServicioExportacion.NombreArchivo(p.Nombre, empleado?.Nombre), "Libro de Excel (*.xlsx)|*.xlsx");
        if (ruta is null) return;

        Aviso = null;
        var hecho = false;
        await Ejecutar(async () =>
        {
            await using (var archivo = File.Create(ruta))
                await _exportacion.ExportarPeriodoAsync(p.Id, empleado?.UsuarioId, archivo);
            Aviso = $"Exportado a {Path.GetFileName(ruta)}.";
            hecho = true;
        });
        if (hecho) _dialogos.Abrir(ruta);
    }

    public ObservableCollection<PeriodoOpcion> Periodos { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HayPeriodo))]
    private PeriodoOpcion? _periodoSeleccionado;

    public bool HayPeriodo => PeriodoSeleccionado is not null;
    public bool NoHayPeriodos => !_cargando && Periodos.Count == 0;

    partial void OnPeriodoSeleccionadoChanged(PeriodoOpcion? value)
    {
        if (!_cargando) _ = CargarAsync();
    }

    public override async Task AlEntrarAsync()
    {
        _cargando = true;
        await Ejecutar(async () =>
        {
            var periodos = await _seguimiento.PeriodosAsync();
            Periodos.Clear();
            foreach (var p in periodos) Periodos.Add(p);

            // Se vuelve al periodo que se estaba viendo; si no, al trimestre en curso.
            var trimestrales = periodos.Where(p => p.Trimestre is not null).ToList();
            PeriodoSeleccionado = periodos.FirstOrDefault(p => p.Id == _contexto.PeriodoId)
                ?? ServicioMisAsignaciones.PeriodoPorDefecto(trimestrales, DateOnly.FromDateTime(DateTime.Today))
                ?? periodos.FirstOrDefault();
        });
        _cargando = false;
        OnPropertyChanged(nameof(NoHayPeriodos));
        await CargarAsync();
    }

    // ---------------- Resumen por empleado (RF-50) ----------------

    [ObservableProperty]
    private PanelSeguimiento? _panel;

    public ObservableCollection<ProgresoEmpleado> Empleados { get; } = new();

    public string TextoTotal => Panel is null ? string.Empty : $"{Panel.Listos} de {Panel.Total} listos para mandar";
    public double Porcentaje => Panel?.Porcentaje ?? 0;
    public int Pendientes => Panel?.Pendientes ?? 0;
    public int Hechos => Panel?.Hechos ?? 0;
    public int Listos => Panel?.Listos ?? 0;
    public int SinAsignar => Panel?.SinAsignar ?? 0;

    [RelayCommand]
    public async Task CargarAsync()
    {
        if (PeriodoSeleccionado is not { } p)
        {
            Panel = null;
            Empleados.Clear();
            ListaPendientes.Clear();
            Notificar();
            return;
        }

        await Ejecutar(async () =>
        {
            Panel = await _seguimiento.PanelAsync(p.Id);
            Empleados.Clear();
            foreach (var e in Panel.Empleados) Empleados.Add(e);

            var seleccionado = FiltroEmpleado;
            FiltrosEmpleado.Clear();
            FiltrosEmpleado.Add(OpcionEmpleado.Todos);
            FiltrosEmpleado.Add(OpcionEmpleado.NingunoAsignado);
            foreach (var e in Panel.Empleados.Where(e => e.Total > 0))
                FiltrosEmpleado.Add(new OpcionEmpleado(e.UsuarioId, false, e.Nombre));
            _filtroEmpleado = FiltrosEmpleado.FirstOrDefault(o => o.Id == seleccionado?.Id && o.SinAsignar == seleccionado?.SinAsignar)
                ?? OpcionEmpleado.Todos;
            OnPropertyChanged(nameof(FiltroEmpleado));
        });
        Notificar();
        await CargarPendientesAsync();
    }

    private void Notificar()
    {
        foreach (var n in new[] { nameof(TextoTotal), nameof(Porcentaje), nameof(Pendientes), nameof(Hechos), nameof(Listos), nameof(SinAsignar) })
            OnPropertyChanged(n);
    }

    /// <summary>RF-51: abre la vista del empleado, con sus filtros.</summary>
    [RelayCommand]
    private void VerDetalle(ProgresoEmpleado? empleado)
    {
        if (empleado is null || PeriodoSeleccionado is not { } p) return;
        _contexto.EmpleadoId = empleado.UsuarioId;
        _contexto.EmpleadoNombre = empleado.Nombre;
        _contexto.PeriodoId = p.Id;
        _contexto.EsAnual = p.Trimestre is null;
        _navegacion.NavegarA<DetalleEmpleadoViewModel>();
    }

    // ---------------- Pendientes de todos (RF-51b) ----------------

    [ObservableProperty]
    private bool _verPendientes;

    [RelayCommand]
    private void VerResumen() => VerPendientes = false;

    /// <summary>Pulsar en el número de pendientes de un empleado (o en el total) abre la lista filtrada.</summary>
    [RelayCommand]
    private async Task VerPendientesDeAsync(ProgresoEmpleado? empleado)
    {
        _filtroEmpleado = empleado is null
            ? OpcionEmpleado.Todos
            : FiltrosEmpleado.FirstOrDefault(o => o.Id == empleado.UsuarioId) ?? OpcionEmpleado.Todos;
        OnPropertyChanged(nameof(FiltroEmpleado));
        VerPendientes = true;
        await CargarPendientesAsync();
    }

    [RelayCommand]
    private async Task VerSinAsignarAsync()
    {
        _filtroEmpleado = OpcionEmpleado.NingunoAsignado;
        OnPropertyChanged(nameof(FiltroEmpleado));
        VerPendientes = true;
        await CargarPendientesAsync();
    }

    public ObservableCollection<OpcionEmpleado> FiltrosEmpleado { get; } = new() { OpcionEmpleado.Todos, OpcionEmpleado.NingunoAsignado };

    [ObservableProperty]
    private OpcionEmpleado _filtroEmpleado = OpcionEmpleado.Todos;

    [ObservableProperty]
    private OpcionTipo _filtroTipo = ClientesViewModel.FiltrosTipo[0];

    partial void OnFiltroEmpleadoChanged(OpcionEmpleado value)
    {
        if (value is not null) _ = CargarPendientesAsync();
    }

    partial void OnFiltroTipoChanged(OpcionTipo value) => _ = CargarPendientesAsync();

    public ObservableCollection<PendienteGlobal> ListaPendientes { get; } = new();

    public string RecuentoPendientes => ListaPendientes.Count == 1 ? "1 pendiente" : $"{ListaPendientes.Count} pendientes";
    public bool SinPendientes => ListaPendientes.Count == 0;

    [RelayCommand]
    public async Task CargarPendientesAsync()
    {
        if (PeriodoSeleccionado is not { } p) return;
        await Ejecutar(async () =>
        {
            var lista = await _seguimiento.PendientesAsync(p.Id, FiltroEmpleado?.Id, FiltroEmpleado?.SinAsignar == true, FiltroTipo?.Valor);
            ListaPendientes.Clear();
            foreach (var x in lista) ListaPendientes.Add(x);
        });
        OnPropertyChanged(nameof(RecuentoPendientes));
        OnPropertyChanged(nameof(SinPendientes));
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
