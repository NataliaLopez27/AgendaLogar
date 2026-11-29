-- =====================================================================================
-- AgendaLogar · Usuario de la aplicación en Azure SQL Database (RNF-03b)
--
-- Se ejecuta UNA VEZ, conectado a la base de datos "AgendaLogar" (no a "master")
-- con el administrador del servidor, DESPUÉS de aplicar esquema.sql.
--
-- Crea un usuario "contenido" en la base de datos (no es un inicio de sesión del servidor)
-- con solo los permisos que necesita la aplicación: leer y escribir datos.
-- No puede crear ni borrar tablas, ni administrar el servidor.
--
-- ANTES DE EJECUTARLO: cambia la contraseña por una larga y segura, y guárdala en un sitio seguro.
-- =====================================================================================

IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'agendalogar_app')
    CREATE USER [agendalogar_app] WITH PASSWORD = N'CAMBIA-ESTA-CONTRASEÑA-por-una-larga-y-segura-2026!';
GO

ALTER ROLE db_datareader ADD MEMBER [agendalogar_app];
ALTER ROLE db_datawriter ADD MEMBER [agendalogar_app];
GO

-- Comprobación: debe devolver db_datareader y db_datawriter.
SELECT r.name AS rol
FROM sys.database_role_members m
JOIN sys.database_principals r ON r.principal_id = m.role_principal_id
JOIN sys.database_principals u ON u.principal_id = m.member_principal_id
WHERE u.name = N'agendalogar_app';
GO
