namespace AgendaLogar.Presentacion.Navegacion;

/// <summary>
/// Datos que pasa la pantalla de Seguimiento al detalle de un empleado (RF-51):
/// a quién y qué periodo se quiere ver.
/// </summary>
public class ContextoSeguimiento
{
    public int? EmpleadoId { get; set; }
    public string? EmpleadoNombre { get; set; }
    public int? PeriodoId { get; set; }
    public bool EsAnual { get; set; }
}
