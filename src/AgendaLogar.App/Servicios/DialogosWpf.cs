using System.Diagnostics;
using System.Windows;
using AgendaLogar.Presentacion.Navegacion;
using Microsoft.Win32;

namespace AgendaLogar.App.Servicios;

/// <summary>Diálogos con ventanas de Windows.</summary>
public class DialogosWpf : IDialogos
{
    public bool Confirmar(string titulo, string mensaje) =>
        MessageBox.Show(Application.Current.MainWindow!, mensaje, titulo,
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

    public string? ElegirArchivoParaGuardar(string nombreSugerido, string filtro)
    {
        var dialogo = new SaveFileDialog
        {
            FileName = nombreSugerido,
            Filter = filtro,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            OverwritePrompt = true
        };
        return dialogo.ShowDialog(Application.Current.MainWindow) == true ? dialogo.FileName : null;
    }

    public void Abrir(string ruta)
    {
        try
        {
            Process.Start(new ProcessStartInfo(ruta) { UseShellExecute = true });
        }
        catch (Exception)
        {
            // Si no hay programa para abrirlo, el archivo queda guardado igualmente.
        }
    }
}
