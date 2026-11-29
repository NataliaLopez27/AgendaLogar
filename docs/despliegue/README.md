# Despliegue de AgendaLogar

Guía para poner AgendaLogar en marcha en la oficina: base de datos en **Azure SQL Database**,
carga de los clientes desde los cuadrantes e **instalador ClickOnce** en cada PC.

| Archivo | Para qué sirve |
|---|---|
| `esquema.sql` | Crea todas las tablas y el catálogo de modelos. Es idempotente: se puede ejecutar más de una vez. |
| `usuario-aplicacion.sql` | Crea el usuario `agendalogar_app` con permisos solo de lectura y escritura de datos. |
| `../../src/AgendaLogar.App/appsettings.Local.ejemplo.json` | Plantilla de la configuración con la cadena de conexión real. |
| `../../src/AgendaLogar.App/Properties/PublishProfiles/ClickOnce.pubxml` | Perfil de publicación del instalador. |

---

## 1. Base de datos en Azure SQL (RNF-02, RNF-03, RNF-03b, RNF-03c)

### 1.1 Crear el servidor y la base de datos
1. En el [portal de Azure](https://portal.azure.com): **Crear un recurso → Azure SQL → Base de datos SQL**.
2. **Grupo de recursos:** nuevo, por ejemplo `agendalogar`.
3. **Nombre de la base de datos:** `AgendaLogar`.
4. **Servidor:** nuevo. Elige un nombre (por ejemplo `logar-agenda`), la región **(Europe) West Europe** o **Spain Central**
   y autenticación **SQL**. Apunta el usuario y la contraseña del administrador del servidor: solo los usarás tú, nunca la aplicación.
5. **Proceso y almacenamiento:** *Uso general · Sin servidor (serverless)* con pausa automática, o la oferta gratuita de
   Azure SQL si está disponible. Para ~400 clientes y 5 usuarios sobra con lo mínimo.
6. **Redes:** acceso público con **Agregar dirección IP del cliente actual** = Sí.

### 1.2 Cortafuegos (RNF-03b)
En el servidor SQL → **Redes → Reglas de firewall**, deja solo:
- La **IP pública de la oficina** (búscala desde un PC de la oficina en «cuál es mi IP»).
- La **IP del desarrollador**.

No actives «Permitir que los servicios de Azure accedan a este servidor».

### 1.3 Crear las tablas
1. En la base de datos → **Editor de consultas**, entra con el administrador del servidor
   (o con SQL Server Management Studio / Azure Data Studio).
2. Abre `docs/despliegue/esquema.sql`, pega su contenido y ejecútalo.

> Si más adelante hay migraciones nuevas, se vuelve a generar el script y se ejecuta igual:
> `dotnet ef migrations script --idempotent --project src/AgendaLogar.Core --output docs/despliegue/esquema.sql`

### 1.4 Usuario de la aplicación
1. Abre `docs/despliegue/usuario-aplicacion.sql` y **cambia la contraseña**.
2. Ejecútalo conectado a la base de datos **AgendaLogar** (no a `master`).

La aplicación usará este usuario: solo puede leer y escribir datos (no es administrador del servidor).

### 1.5 Configurar la aplicación
1. Copia `src/AgendaLogar.App/appsettings.Local.ejemplo.json` como **`appsettings.Local.json`** en la misma carpeta.
2. Pon el nombre del servidor y la contraseña de `agendalogar_app`.

Ese archivo **no se sube a GitHub** (está en `.gitignore`) y manda sobre `appsettings.json`.
Con `AplicarMigracionesAlIniciar: false` la aplicación no intenta cambiar las tablas (no tiene permiso para ello).
La conexión va siempre cifrada (`Encrypt=True`).

La primera conexión del día puede tardar unos segundos si la base de datos estaba en pausa:
la aplicación muestra «Conectando…» y reintenta sola (RNF-03c).

### 1.6 Primer acceso
Al abrir la aplicación por primera vez se crea el usuario **admin / admin**, que pide cambiar la contraseña.
Después, en **Empleados**, da de alta a cada empleado (Guillermo, Javi, Marisa, Nuria…).
**Usa como nombre el mismo que aparece en sus cuadrantes**: así el importador podrá asignarles sus clientes.

### 1.7 Copias de seguridad (RNF-04)
Azure SQL hace copias **automáticas** (completas semanales, diferenciales y de registro): se puede restaurar
a cualquier momento de los últimos 7 días. Para revisarlo o ampliarlo:
servidor SQL → **Copias de seguridad → Directivas de retención**. Recomendado: retención a corto plazo de 7–14 días y,
si se quiere guardar años anteriores, una retención a largo plazo mensual.

---

## 2. Cargar TODOS los clientes desde los cuadrantes (RF-60)

Los cuadrantes Excel contienen todos los clientes de la gestoría. Junta en una carpeta todos los cuadrantes de
**personas físicas** y en otra los de **sociedades** (de todos los empleados y, si quieres, de varios trimestres:
el importador quita los duplicados).

Desde la carpeta del repositorio, con `AGENDALOGAR_CONNECTION` apuntando a Azure (o con `--conexion`)
y usando el **administrador del servidor** (la importación crea tablas si faltan):

**Paso 1 · Revisar.** Simulación + recapitulación (no guarda nada):

```
dotnet run --project tools/AgendaLogar.Importador -- "C:\Cuadrantes\Fisicas" --tipo fisica --recapitulacion recap-fisicas.xlsx
dotnet run --project tools/AgendaLogar.Importador -- "C:\Cuadrantes\Sociedades" --tipo sociedad --recapitulacion recap-sociedades.xlsx
```

Abre los Excel de recapitulación: están **todos los clientes únicos**, con sus modelos, su empleado y los avisos
(en rojo, los que hay que revisar: NIF que falta o no es válido, textos que no se entienden…). Corrige los cuadrantes
si hace falta y repite.

**Paso 2 · Cargar y repartir.** Cuando esté bien, con `--aplicar` y el primer periodo:

```
dotnet run --project tools/AgendaLogar.Importador -- "C:\Cuadrantes\Fisicas" --tipo fisica --aplicar --asignar-en "4T 2026"
dotnet run --project tools/AgendaLogar.Importador -- "C:\Cuadrantes\Sociedades" --tipo sociedad --aplicar --asignar-en "4T 2026"
```

Se dan de alta todos los clientes y, en el 4T 2026, cada uno queda asignado al empleado de su cuadrante.
A partir de ahí, cada trimestre nuevo se crea desde **Periodos** copiando las asignaciones del anterior.

---

## 3. Instalador ClickOnce (RNF-08)

### 3.1 Preparar la carpeta compartida
Crea en un equipo o NAS de la oficina una carpeta compartida, por ejemplo `\\SERVIDOR\AgendaLogar\`,
con permiso de **lectura** para todos y de **escritura** para quien publica.
Cambia `InstallUrl` en `ClickOnce.pubxml` por esa ruta.

### 3.2 Publicar
1. Comprueba que existe `src/AgendaLogar.App/appsettings.Local.json` con la conexión a Azure: se incluye en el instalador.
2. En Visual Studio: clic derecho en **AgendaLogar.App → Publicar → ClickOnce → Publicar**.
3. Copia el contenido de `src/AgendaLogar.App/bin/publish/` a `\\SERVIDOR\AgendaLogar\`.

### 3.3 Instalar en cada PC
En cada PC, abre `\\SERVIDOR\AgendaLogar\setup.exe`. Se instala, crea un acceso directo en el escritorio y en el
menú Inicio. No hace falta instalar .NET ni SQL Server: la aplicación es autocontenida y la base de datos está en Azure.

### 3.4 Publicar una versión nueva
Repite 3.2. La versión sube sola y cada PC la instala **automáticamente la próxima vez que se abre** la aplicación.

> Windows puede mostrar un aviso de «editor desconocido» la primera vez, porque el instalador no está firmado
> con un certificado de empresa. Se puede firmar más adelante desde la pestaña de firma del perfil.
