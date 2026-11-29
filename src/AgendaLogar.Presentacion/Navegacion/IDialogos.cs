namespace AgendaLogar.Presentacion.Navegacion;

/// <summary>Diálogos de confirmación y de archivos. En la aplicación se muestran ventanas; en los tests se simulan.</summary>
public interface IDialogos
{
    bool Confirmar(string titulo, string mensaje);

    /// <summary>Pide dónde guardar un archivo. Devuelve la ruta elegida o null si se cancela.</summary>
    string? ElegirArchivoParaGuardar(string nombreSugerido, string filtro) => null;

    /// <summary>Abre un archivo con el programa predeterminado (por ejemplo, Excel).</summary>
    void Abrir(string ruta) { }
}
