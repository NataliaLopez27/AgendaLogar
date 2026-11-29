IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE TABLE [Cliente] (
        [Id] int NOT NULL IDENTITY,
        [Nombre] nvarchar(200) NOT NULL,
        [Nif] nvarchar(20) NOT NULL,
        [Tipo] nvarchar(20) NOT NULL,
        [Notas] nvarchar(2000) NULL,
        CONSTRAINT [PK_Cliente] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE TABLE [Modelo] (
        [Codigo] nvarchar(10) NOT NULL,
        [Descripcion] nvarchar(200) NOT NULL,
        [Periodicidad] nvarchar(20) NOT NULL,
        [AplicaFisica] bit NOT NULL,
        [AplicaSociedad] bit NOT NULL,
        [Orden] int NOT NULL,
        [ResumeA] nvarchar(10) NULL,
        CONSTRAINT [PK_Modelo] PRIMARY KEY ([Codigo])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE TABLE [Periodo] (
        [Id] int NOT NULL IDENTITY,
        [Anio] int NOT NULL,
        [Trimestre] tinyint NULL,
        [Estado] nvarchar(20) NOT NULL,
        CONSTRAINT [PK_Periodo] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_Periodo_Trimestre] CHECK ([Trimestre] IS NULL OR [Trimestre] BETWEEN 1 AND 4)
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE TABLE [Usuario] (
        [Id] int NOT NULL IDENTITY,
        [Nombre] nvarchar(100) NOT NULL,
        [NombreUsuario] nvarchar(50) NOT NULL,
        [HashPassword] nvarchar(100) NOT NULL,
        [Rol] nvarchar(20) NOT NULL,
        [Activo] bit NOT NULL,
        CONSTRAINT [PK_Usuario] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE TABLE [AltaCliente] (
        [Id] int NOT NULL IDENTITY,
        [ClienteId] int NOT NULL,
        [FechaAlta] date NOT NULL,
        [FechaBaja] date NULL,
        CONSTRAINT [PK_AltaCliente] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AltaCliente_Cliente_ClienteId] FOREIGN KEY ([ClienteId]) REFERENCES [Cliente] ([Id]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE TABLE [ClienteModelo] (
        [Id] int NOT NULL IDENTITY,
        [ClienteId] int NOT NULL,
        [ModeloCodigo] nvarchar(10) NOT NULL,
        [FechaAlta] date NOT NULL,
        [FechaBaja] date NULL,
        [Notas] nvarchar(500) NULL,
        CONSTRAINT [PK_ClienteModelo] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ClienteModelo_Cliente_ClienteId] FOREIGN KEY ([ClienteId]) REFERENCES [Cliente] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_ClienteModelo_Modelo_ModeloCodigo] FOREIGN KEY ([ModeloCodigo]) REFERENCES [Modelo] ([Codigo]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE TABLE [Asignacion] (
        [Id] int NOT NULL IDENTITY,
        [PeriodoId] int NOT NULL,
        [ClienteId] int NOT NULL,
        [UsuarioId] int NULL,
        [Estado] nvarchar(20) NOT NULL,
        [Importe] decimal(14,2) NULL,
        [Observaciones] nvarchar(2000) NULL,
        [FechaHecho] datetime2 NULL,
        [FechaListo] datetime2 NULL,
        [ModificadoPorId] int NULL,
        [ModificadoEn] datetime2 NULL,
        CONSTRAINT [PK_Asignacion] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Asignacion_Cliente_ClienteId] FOREIGN KEY ([ClienteId]) REFERENCES [Cliente] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Asignacion_Periodo_PeriodoId] FOREIGN KEY ([PeriodoId]) REFERENCES [Periodo] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_Asignacion_Usuario_ModificadoPorId] FOREIGN KEY ([ModificadoPorId]) REFERENCES [Usuario] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Asignacion_Usuario_UsuarioId] FOREIGN KEY ([UsuarioId]) REFERENCES [Usuario] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE TABLE [HistorialAsignacion] (
        [Id] bigint NOT NULL IDENTITY,
        [AsignacionId] int NOT NULL,
        [Campo] nvarchar(50) NOT NULL,
        [ValorAnterior] nvarchar(2000) NULL,
        [ValorNuevo] nvarchar(2000) NULL,
        [UsuarioId] int NOT NULL,
        [Fecha] datetime2 NOT NULL,
        CONSTRAINT [PK_HistorialAsignacion] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_HistorialAsignacion_Asignacion_AsignacionId] FOREIGN KEY ([AsignacionId]) REFERENCES [Asignacion] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_HistorialAsignacion_Usuario_UsuarioId] FOREIGN KEY ([UsuarioId]) REFERENCES [Usuario] ([Id]) ON DELETE NO ACTION
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Codigo', N'AplicaFisica', N'AplicaSociedad', N'Descripcion', N'Orden', N'Periodicidad', N'ResumeA') AND [object_id] = OBJECT_ID(N'[Modelo]'))
        SET IDENTITY_INSERT [Modelo] ON;
    EXEC(N'INSERT INTO [Modelo] ([Codigo], [AplicaFisica], [AplicaSociedad], [Descripcion], [Orden], [Periodicidad], [ResumeA])
    VALUES (N''100'', CAST(1 AS bit), CAST(0 AS bit), N''Declaración de la Renta'', 150, N''Anual'', NULL),
    (N''111'', CAST(1 AS bit), CAST(1 AS bit), N''Retenciones trabajo / profesionales'', 30, N''Trimestral'', NULL),
    (N''115'', CAST(1 AS bit), CAST(1 AS bit), N''Retenciones alquileres'', 40, N''Trimestral'', NULL),
    (N''130'', CAST(1 AS bit), CAST(0 AS bit), N''Pago fraccionado IRPF (estimación directa)'', 10, N''Trimestral'', NULL),
    (N''131'', CAST(1 AS bit), CAST(0 AS bit), N''Pago fraccionado IRPF (módulos)'', 20, N''Trimestral'', NULL),
    (N''180'', CAST(1 AS bit), CAST(1 AS bit), N''Resumen anual alquileres'', 130, N''Anual'', N''115''),
    (N''190'', CAST(1 AS bit), CAST(1 AS bit), N''Resumen anual retenciones'', 120, N''Anual'', N''111''),
    (N''200'', CAST(0 AS bit), CAST(1 AS bit), N''Impuesto de Sociedades'', 80, N''Trimestral'', NULL),
    (N''202'', CAST(0 AS bit), CAST(1 AS bit), N''Pago fraccionado Impuesto de Sociedades'', 70, N''Trimestral'', NULL),
    (N''303'', CAST(1 AS bit), CAST(1 AS bit), N''IVA'', 50, N''Trimestral'', NULL),
    (N''347'', CAST(1 AS bit), CAST(1 AS bit), N''Operaciones con terceros'', 140, N''Anual'', NULL),
    (N''349'', CAST(1 AS bit), CAST(1 AS bit), N''Operaciones intracomunitarias'', 60, N''Trimestral'', NULL),
    (N''390'', CAST(1 AS bit), CAST(1 AS bit), N''Resumen anual IVA'', 110, N''Anual'', N''303'')');
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Codigo', N'AplicaFisica', N'AplicaSociedad', N'Descripcion', N'Orden', N'Periodicidad', N'ResumeA') AND [object_id] = OBJECT_ID(N'[Modelo]'))
        SET IDENTITY_INSERT [Modelo] OFF;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE INDEX [IX_AltaCliente_ClienteId_FechaAlta] ON [AltaCliente] ([ClienteId], [FechaAlta]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE INDEX [IX_Asignacion_ClienteId] ON [Asignacion] ([ClienteId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE INDEX [IX_Asignacion_ModificadoPorId] ON [Asignacion] ([ModificadoPorId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Asignacion_PeriodoId_ClienteId] ON [Asignacion] ([PeriodoId], [ClienteId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE INDEX [IX_Asignacion_PeriodoId_UsuarioId_Estado] ON [Asignacion] ([PeriodoId], [UsuarioId], [Estado]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE INDEX [IX_Asignacion_UsuarioId] ON [Asignacion] ([UsuarioId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE INDEX [IX_Cliente_Nif] ON [Cliente] ([Nif]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE INDEX [IX_Cliente_Nombre] ON [Cliente] ([Nombre]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE INDEX [IX_ClienteModelo_ClienteId_ModeloCodigo] ON [ClienteModelo] ([ClienteId], [ModeloCodigo]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE INDEX [IX_ClienteModelo_ModeloCodigo] ON [ClienteModelo] ([ModeloCodigo]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE INDEX [IX_HistorialAsignacion_AsignacionId_Fecha] ON [HistorialAsignacion] ([AsignacionId], [Fecha]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE INDEX [IX_HistorialAsignacion_UsuarioId] ON [HistorialAsignacion] ([UsuarioId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Periodo_Anio_Trimestre] ON [Periodo] ([Anio], [Trimestre]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Usuario_NombreUsuario] ON [Usuario] ([NombreUsuario]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124151827_Inicial'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261124151827_Inicial', N'8.0.11');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124152259_Hito1Autenticacion'
)
BEGIN
    ALTER TABLE [Usuario] ADD [DebeCambiarPassword] bit NOT NULL DEFAULT CAST(0 AS bit);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261124152259_Hito1Autenticacion'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261124152259_Hito1Autenticacion', N'8.0.11');
END;
GO

COMMIT;
GO

