using System.Globalization;
using AgendaLogar.Core.Datos;
using AgendaLogar.Core.Dominio;
using AgendaLogar.Core.Importacion;
using Microsoft.EntityFrameworkCore;

// RF-60 · Importación de clientes desde los cuadrantes Excel.
//
// Uso:
//   dotnet run --project tools/AgendaLogar.Importador -- <archivo.xlsx | carpeta>... --tipo fisica|sociedad [opciones]
//
// Opciones:
//   --tipo fisica|sociedad   Tipo de los clientes del cuadrante. Si no se indica, se deduce del nombre del archivo
//                            ("SOCIEDADES" → sociedad; "FISICAS"/"PERSONAS" → física).
//   --hoja <nombre>          Hoja del libro (por defecto, la primera).
//   --fecha-alta <d-m-aaaa>  Fecha de alta cuando el cuadrante no la indica (por defecto 1-1-2000).
//   --conexion "<cadena>"    Base de datos (por defecto AGENDALOGAR_CONNECTION o LocalDB).
//   --recapitulacion <x.xlsx> Guarda un Excel con TODOS los clientes únicos de todos los cuadrantes, para revisarlos.
//   --asignar-en "4T 2026"   Con --aplicar: crea ese periodo (si no existe) y asigna a cada cliente el empleado de su cuadrante.
//   --aplicar                Guarda los cambios. Sin esta opción solo se simula y se muestra el informe.

var argumentos = new Argumentos(args);
if (argumentos.Rutas.Count == 0 || argumentos.Ayuda)
{
    Console.WriteLine("""
        Importación de clientes desde los cuadrantes Excel (RF-60)

        Uso:
          dotnet run --project tools/AgendaLogar.Importador -- <archivo.xlsx | carpeta>... [opciones]

        Opciones:
          --tipo fisica|sociedad   Tipo de los clientes (si no, se deduce del nombre del archivo).
          --hoja <nombre>          Hoja del libro (por defecto, la primera).
          --fecha-alta <d-m-aaaa>  Fecha de alta cuando el cuadrante no la indica (por defecto 1-1-2000).
          --conexion "<cadena>"    Base de datos (por defecto AGENDALOGAR_CONNECTION o LocalDB).
          --recapitulacion <x.xlsx> Excel con todos los clientes únicos de todos los cuadrantes.
          --asignar-en "4T 2026"   Con --aplicar: asigna a cada cliente el empleado de su cuadrante en ese periodo.
          --aplicar                Guarda los cambios. Sin esta opción solo se simula.

        El empleado de cada cuadrante se deduce del nombre del archivo ("CUADRANTE NURIA.xlsx" → Nuria).
        """);
    return argumentos.Ayuda ? 0 : 1;
}

var fechaAlta = argumentos.FechaAlta is null ? new DateOnly(2000, 1, 1) : Anotaciones.ParsearFecha(argumentos.FechaAlta);
if (fechaAlta is null)
{
    Console.Error.WriteLine($"Fecha no válida: {argumentos.FechaAlta}");
    return 1;
}

var periodoAsignar = argumentos.AsignarEn is null ? null : ImportadorClientes.ParsearPeriodo(argumentos.AsignarEn);
if (argumentos.AsignarEn is not null && periodoAsignar is null)
{
    Console.Error.WriteLine($"Periodo no válido: {argumentos.AsignarEn} (ejemplos: \"4T 2026\", \"Anual 2026\").");
    return 1;
}

var cadena = argumentos.Conexion
    ?? Environment.GetEnvironmentVariable("AGENDALOGAR_CONNECTION")
    ?? DesignTimeDbContextFactory.CadenaLocalDb;
var opciones = new DbContextOptionsBuilder<AgendaLogarDbContext>()
    .UseSqlServer(cadena, sql => sql.EnableRetryOnFailure())
    .Options;
var fabrica = new FabricaContexto(opciones);

await using (var db = fabrica.CreateDbContext())
{
    Console.WriteLine("Conectando con la base de datos…");
    await db.Database.MigrateAsync();
}

List<Modelo> catalogo;
await using (var db = fabrica.CreateDbContext())
    catalogo = await db.Modelos.AsNoTracking().ToListAsync();

// Archivos a leer
var archivos = argumentos.Rutas
    .SelectMany(r => Directory.Exists(r)
        ? Directory.GetFiles(r, "*.xlsx").Where(f => !Path.GetFileName(f).StartsWith("~$"))
        : new[] { r })
    .ToList();

var leidos = new List<ClienteImportado>();
var huboErrores = false;
foreach (var archivo in archivos)
{
    var nombre = Path.GetFileName(archivo);
    var tipo = argumentos.Tipo ?? DeducirTipo(nombre);
    if (tipo is null)
    {
        Console.Error.WriteLine($"✗ {nombre}: indica --tipo fisica|sociedad (no se puede deducir del nombre).");
        huboErrores = true;
        continue;
    }

    try
    {
        await using var stream = File.OpenRead(archivo);
        var tabla = Cuadrante.LeerTabla(stream, argumentos.Hoja);
        var cuadrante = Cuadrante.Interpretar(tabla, nombre, tipo.Value, catalogo, fechaAlta.Value);
        foreach (var aviso in cuadrante.Avisos) Console.Error.WriteLine($"✗ {aviso}");
        var empleado = cuadrante.Clientes.FirstOrDefault()?.Empleado ?? "sin empleado";
        Console.WriteLine($"• {nombre}: {cuadrante.Clientes.Count} clientes ({(tipo == TipoCliente.Fisica ? "personas físicas" : "sociedades")}, {empleado}).");
        leidos.AddRange(cuadrante.Clientes);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"✗ {nombre}: no se ha podido leer ({ex.GetBaseException().Message}).");
        huboErrores = true;
    }
}

var importador = new ImportadorClientes(fabrica);
var resultado = await importador.ImportarAsync(leidos, argumentos.Aplicar);

// Informe
Console.WriteLine();
Console.WriteLine(argumentos.Aplicar ? "=== IMPORTACIÓN REALIZADA ===" : "=== SIMULACIÓN (no se ha guardado nada; usa --aplicar) ===");
Console.WriteLine($"Filas leídas:            {resultado.FilasLeidas}");
Console.WriteLine($"Clientes únicos:         {resultado.Todos.Count}  " +
                  $"({resultado.Todos.Count(c => c.Tipo == TipoCliente.Fisica)} personas físicas, " +
                  $"{resultado.Todos.Count(c => c.Tipo == TipoCliente.Sociedad)} sociedades)");
Console.WriteLine($"Nuevos en la base:       {resultado.Creados.Count}");
Console.WriteLine($"Ya estaban (se omiten):  {resultado.Omitidos.Count}");
Console.WriteLine();
Console.WriteLine("Por empleado:");
foreach (var g in resultado.Todos
             .GroupBy(c => c.Empleados.Count == 0 ? "(sin empleado)" : c.Empleados.Count > 1 ? "(varios empleados)" : c.Empleados.Single())
             .OrderBy(g => g.Key))
    Console.WriteLine($"  {g.Key,-22} {g.Count(),4}");

if (argumentos.Recapitulacion is { } rutaRecap)
{
    await using (var f = File.Create(rutaRecap))
        Recapitulacion.Guardar(resultado.Todos, f);
    Console.WriteLine();
    Console.WriteLine($"Recapitulación de todos los clientes guardada en: {Path.GetFullPath(rutaRecap)}");
}

var conAvisos = resultado.Creados.Where(c => c.Avisos.Count > 0).ToList();
if (conAvisos.Count > 0)
{
    Console.WriteLine();
    Console.WriteLine($"--- Para revisar a mano ({conAvisos.Count}) ---");
    foreach (var c in conAvisos)
    {
        Console.WriteLine($"{c.Nombre}  [{string.Join("; ", c.Origenes)}]");
        foreach (var a in c.Avisos) Console.WriteLine($"    - {a}");
    }
}

if (resultado.Omitidos.Count > 0)
{
    Console.WriteLine();
    Console.WriteLine("--- Omitidos ---");
    foreach (var (c, motivo) in resultado.Omitidos)
        Console.WriteLine($"{c.Nombre}: {motivo}");
}

if (periodoAsignar is var (anioAsignar, trimestreAsignar))
{
    Console.WriteLine();
    if (!argumentos.Aplicar)
        Console.WriteLine($"(Simulación: con --aplicar se asignaría cada cliente al empleado de su cuadrante en el {argumentos.AsignarEn}.)");
    else
    {
        var asignacion = await importador.AsignarEnPeriodoAsync(anioAsignar, trimestreAsignar, resultado.Todos);
        Console.WriteLine($"=== ASIGNACIÓN EN EL {asignacion.Periodo.ToUpperInvariant()} {(asignacion.PeriodoCreado ? "(periodo creado)" : "")}===");
        foreach (var (emp, n) in asignacion.AsignadosPorEmpleado.OrderBy(x => x.Key))
            Console.WriteLine($"  {emp,-22} {n,4} clientes");
        foreach (var a in asignacion.Avisos) Console.WriteLine($"  ! {a}");
    }
}

return huboErrores ? 2 : 0;

static TipoCliente? DeducirTipo(string nombreArchivo)
{
    var n = TextoBusqueda.Normalizar(nombreArchivo);
    if (n.Contains("sociedad")) return TipoCliente.Sociedad;
    if (n.Contains("fisica") || n.Contains("persona")) return TipoCliente.Fisica;
    return null;
}

/// <summary>Fábrica de contextos para la importación.</summary>
sealed class FabricaContexto(DbContextOptions<AgendaLogarDbContext> opciones) : IDbContextFactory<AgendaLogarDbContext>
{
    public AgendaLogarDbContext CreateDbContext() => new(opciones);
}

/// <summary>Lectura sencilla de los argumentos de la línea de comandos.</summary>
sealed class Argumentos
{
    public List<string> Rutas { get; } = new();
    public TipoCliente? Tipo { get; }
    public string? Hoja { get; }
    public string? FechaAlta { get; }
    public string? Conexion { get; }
    public string? Recapitulacion { get; }
    public string? AsignarEn { get; }
    public bool Aplicar { get; }
    public bool Ayuda { get; }

    public Argumentos(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            string Siguiente() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"Falta el valor de {args[i]}");
            switch (args[i].ToLower(CultureInfo.InvariantCulture))
            {
                case "--tipo":
                    var t = TextoBusqueda.Normalizar(Siguiente());
                    Tipo = t.StartsWith("soc") ? TipoCliente.Sociedad : t.StartsWith("fis") ? TipoCliente.Fisica
                        : throw new ArgumentException("--tipo debe ser fisica o sociedad");
                    break;
                case "--hoja": Hoja = Siguiente(); break;
                case "--fecha-alta": FechaAlta = Siguiente(); break;
                case "--conexion": Conexion = Siguiente(); break;
                case "--recapitulacion": Recapitulacion = Siguiente(); break;
                case "--asignar-en": AsignarEn = Siguiente(); break;
                case "--aplicar": Aplicar = true; break;
                case "-h" or "--help" or "--ayuda": Ayuda = true; break;
                default: Rutas.Add(args[i]); break;
            }
        }
    }
}
