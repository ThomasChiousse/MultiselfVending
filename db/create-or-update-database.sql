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
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [Categories] (
        [Id] int NOT NULL IDENTITY,
        [ParentId] int NULL,
        [Name] nvarchar(max) NOT NULL,
        [SortOrder] int NOT NULL,
        [ImagePath] nvarchar(400) NULL,
        [IsVisible] bit NOT NULL,
        CONSTRAINT [PK_Categories] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Categories_Categories_ParentId] FOREIGN KEY ([ParentId]) REFERENCES [Categories] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [Channels] (
        [Id] int NOT NULL IDENTITY,
        [Machine] int NOT NULL,
        [Tray] int NOT NULL,
        [Channel] int NOT NULL,
        [IsBlocked] bit NOT NULL,
        [IsPresent] bit NOT NULL DEFAULT CAST(1 AS bit),
        CONSTRAINT [PK_Channels] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [HappyHours] (
        [Id] int NOT NULL IDENTITY,
        [Name] nvarchar(100) NOT NULL,
        [Percent] decimal(10,2) NOT NULL,
        [DaysMask] int NOT NULL,
        [Start] time NOT NULL,
        [End] time NOT NULL,
        [ValidFrom] date NULL,
        [ValidUntil] date NULL,
        [IsEnabled] bit NOT NULL,
        CONSTRAINT [PK_HappyHours] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [HomeVideos] (
        [Id] int NOT NULL IDENTITY,
        [FileName] nvarchar(400) NOT NULL,
        [IsEnabled] bit NOT NULL,
        [SortOrder] int NOT NULL,
        [ShowFrom] int NULL,
        [ShowUntil] int NULL,
        CONSTRAINT [PK_HomeVideos] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [MediaServer] (
        [Id] int NOT NULL,
        [IsEnabled] bit NOT NULL,
        [Host] nvarchar(200) NOT NULL,
        [Port] int NOT NULL,
        [UserName] nvarchar(200) NOT NULL,
        [Password] nvarchar(200) NOT NULL,
        [UseTls] bit NOT NULL,
        [ImageFolder] nvarchar(400) NOT NULL,
        [VideoFolder] nvarchar(400) NOT NULL,
        CONSTRAINT [PK_MediaServer] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [Menus] (
        [Id] int NOT NULL IDENTITY,
        [Name] nvarchar(max) NOT NULL,
        [Description] nvarchar(max) NULL,
        [PriceInclVat] decimal(10,2) NOT NULL,
        [ImagePath] nvarchar(max) NULL,
        [IsActive] bit NOT NULL,
        CONSTRAINT [PK_Menus] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [Sales] (
        [Id] uniqueidentifier NOT NULL,
        [StartedAt] datetimeoffset NOT NULL,
        [FinishedAt] datetimeoffset NULL,
        [Status] int NOT NULL,
        [PaymentMethod] int NOT NULL,
        [Total] decimal(10,2) NOT NULL,
        [Charged] decimal(10,2) NOT NULL,
        [Refunded] decimal(10,2) NOT NULL,
        [CustomerId] int NULL,
        [AuthorizationReference] nvarchar(100) NULL,
        [AuthorizedAmount] decimal(10,2) NOT NULL,
        [TransactionId] nvarchar(100) NULL,
        [CustomerReceipt] nvarchar(max) NULL,
        [MerchantReceipt] nvarchar(max) NULL,
        [Note] nvarchar(500) NULL,
        [Synced] bit NOT NULL,
        CONSTRAINT [PK_Sales] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [TemperatureReadings] (
        [Id] bigint NOT NULL IDENTITY,
        [Machine] int NOT NULL,
        [At] datetimeoffset NOT NULL,
        [Temperature] decimal(10,2) NULL,
        [Setpoint] decimal(10,2) NULL,
        [CoolUnitOn] bit NULL,
        [DoorOpen] bit NOT NULL,
        [Synced] bit NOT NULL,
        CONSTRAINT [PK_TemperatureReadings] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [VatRates] (
        [Id] int NOT NULL IDENTITY,
        [Code] nvarchar(20) NOT NULL,
        [Percent] decimal(10,2) NOT NULL,
        CONSTRAINT [PK_VatRates] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [StockMovements] (
        [Id] bigint NOT NULL IDENTITY,
        [At] datetimeoffset NOT NULL,
        [ChannelId] int NOT NULL,
        [ProductId] int NOT NULL,
        [Delta] int NOT NULL,
        [Reason] int NOT NULL,
        [SaleId] uniqueidentifier NULL,
        [DispenseAttemptId] uniqueidentifier NULL,
        [Synced] bit NOT NULL,
        CONSTRAINT [PK_StockMovements] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_StockMovements_Channels_ChannelId] FOREIGN KEY ([ChannelId]) REFERENCES [Channels] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [MenuSteps] (
        [Id] int NOT NULL IDENTITY,
        [MenuId] int NOT NULL,
        [Name] nvarchar(max) NOT NULL,
        [SortOrder] int NOT NULL,
        [MinChoices] int NOT NULL,
        [MaxChoices] int NOT NULL,
        CONSTRAINT [PK_MenuSteps] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_MenuSteps_Menus_MenuId] FOREIGN KEY ([MenuId]) REFERENCES [Menus] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [DispenseAttempts] (
        [Id] uniqueidentifier NOT NULL,
        [SaleId] uniqueidentifier NULL,
        [ProductId] int NOT NULL,
        [ChannelId] int NOT NULL,
        [StartedAt] datetimeoffset NOT NULL,
        [Token] nvarchar(5) NULL,
        [LeftChannelAt] datetimeoffset NULL,
        [FinishedAt] datetimeoffset NULL,
        [Outcome] int NULL,
        [ChannelUnusable] bit NOT NULL,
        [Detail] nvarchar(200) NULL,
        CONSTRAINT [PK_DispenseAttempts] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_DispenseAttempts_Channels_ChannelId] FOREIGN KEY ([ChannelId]) REFERENCES [Channels] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_DispenseAttempts_Sales_SaleId] FOREIGN KEY ([SaleId]) REFERENCES [Sales] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [SaleLines] (
        [Id] int NOT NULL IDENTITY,
        [SaleId] uniqueidentifier NOT NULL,
        [LineId] uniqueidentifier NOT NULL,
        [ProductId] int NULL,
        [MenuId] int NULL,
        [Label] nvarchar(200) NOT NULL,
        [Quantity] int NOT NULL,
        [UnitPrice] decimal(10,2) NOT NULL,
        [RegularUnitPrice] decimal(10,2) NOT NULL,
        [PriceReason] int NOT NULL,
        [Total] decimal(10,2) NOT NULL,
        CONSTRAINT [PK_SaleLines] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_SaleLines_Sales_SaleId] FOREIGN KEY ([SaleId]) REFERENCES [Sales] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [SaleUnits] (
        [Id] int NOT NULL IDENTITY,
        [SaleId] uniqueidentifier NOT NULL,
        [LineId] uniqueidentifier NOT NULL,
        [ProductId] int NOT NULL,
        [Amount] decimal(10,2) NOT NULL,
        [VatPercent] decimal(10,2) NOT NULL,
        CONSTRAINT [PK_SaleUnits] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_SaleUnits_Sales_SaleId] FOREIGN KEY ([SaleId]) REFERENCES [Sales] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [Products] (
        [Id] int NOT NULL IDENTITY,
        [CategoryId] int NOT NULL,
        [Barcode] nvarchar(64) NULL,
        [Name] nvarchar(max) NOT NULL,
        [Description] nvarchar(max) NULL,
        [ImagePaths] nvarchar(max) NOT NULL,
        [PurchasePriceExclVat] decimal(10,2) NOT NULL,
        [SalePriceInclVat] decimal(10,2) NOT NULL,
        [VatRateId] int NOT NULL,
        [DiscountKind] int NOT NULL,
        [DiscountValue] decimal(10,2) NOT NULL,
        [RecreditAmount] decimal(10,2) NOT NULL,
        [MinimumAge] int NULL,
        [IsPerishable] bit NOT NULL,
        [MicrowaveSeconds] int NULL,
        [IsHeavyOrFragile] bit NOT NULL,
        [DispenseSpeed] int NULL,
        [PostDispenseTenths] int NULL,
        [IsActive] bit NOT NULL,
        CONSTRAINT [PK_Products] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Products_Categories_CategoryId] FOREIGN KEY ([CategoryId]) REFERENCES [Categories] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_Products_VatRates_VatRateId] FOREIGN KEY ([VatRateId]) REFERENCES [VatRates] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [GlobalRecommendations] (
        [ProductId] int NOT NULL,
        [SortOrder] int NOT NULL,
        CONSTRAINT [PK_GlobalRecommendations] PRIMARY KEY ([ProductId]),
        CONSTRAINT [FK_GlobalRecommendations_Products_ProductId] FOREIGN KEY ([ProductId]) REFERENCES [Products] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [HappyHourProducts] (
        [HappyHourId] int NOT NULL,
        [ProductId] int NOT NULL,
        CONSTRAINT [PK_HappyHourProducts] PRIMARY KEY ([HappyHourId], [ProductId]),
        CONSTRAINT [FK_HappyHourProducts_HappyHours_HappyHourId] FOREIGN KEY ([HappyHourId]) REFERENCES [HappyHours] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_HappyHourProducts_Products_ProductId] FOREIGN KEY ([ProductId]) REFERENCES [Products] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [MenuOptions] (
        [MenuStepId] int NOT NULL,
        [ProductId] int NOT NULL,
        [Supplement] decimal(10,2) NOT NULL,
        CONSTRAINT [PK_MenuOptions] PRIMARY KEY ([MenuStepId], [ProductId]),
        CONSTRAINT [FK_MenuOptions_MenuSteps_MenuStepId] FOREIGN KEY ([MenuStepId]) REFERENCES [MenuSteps] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_MenuOptions_Products_ProductId] FOREIGN KEY ([ProductId]) REFERENCES [Products] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [ProductAssociations] (
        [ProductId] int NOT NULL,
        [AssociatedProductId] int NOT NULL,
        [SortOrder] int NOT NULL,
        CONSTRAINT [PK_ProductAssociations] PRIMARY KEY ([ProductId], [AssociatedProductId]),
        CONSTRAINT [FK_ProductAssociations_Products_AssociatedProductId] FOREIGN KEY ([AssociatedProductId]) REFERENCES [Products] ([Id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_ProductAssociations_Products_ProductId] FOREIGN KEY ([ProductId]) REFERENCES [Products] ([Id]) ON DELETE CASCADE
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE TABLE [StockBatches] (
        [Id] int NOT NULL IDENTITY,
        [ChannelId] int NOT NULL,
        [Position] int NOT NULL,
        [ProductId] int NOT NULL,
        [Quantity] int NOT NULL,
        [ExpiresOn] date NULL,
        CONSTRAINT [PK_StockBatches] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_StockBatches_Channels_ChannelId] FOREIGN KEY ([ChannelId]) REFERENCES [Channels] ([Id]) ON DELETE CASCADE,
        CONSTRAINT [FK_StockBatches_Products_ProductId] FOREIGN KEY ([ProductId]) REFERENCES [Products] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Categories_ParentId] ON [Categories] ([ParentId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Channels_Machine_Tray_Channel] ON [Channels] ([Machine], [Tray], [Channel]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_DispenseAttempts_ChannelId] ON [DispenseAttempts] ([ChannelId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_DispenseAttempts_SaleId] ON [DispenseAttempts] ([SaleId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_HappyHourProducts_ProductId] ON [HappyHourProducts] ([ProductId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_MenuOptions_ProductId] ON [MenuOptions] ([ProductId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_MenuSteps_MenuId] ON [MenuSteps] ([MenuId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_ProductAssociations_AssociatedProductId] ON [ProductAssociations] ([AssociatedProductId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Products_Barcode] ON [Products] ([Barcode]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Products_CategoryId] ON [Products] ([CategoryId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Products_VatRateId] ON [Products] ([VatRateId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_SaleLines_SaleId] ON [SaleLines] ([SaleId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Sales_Status] ON [Sales] ([Status]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Sales_Synced] ON [Sales] ([Synced]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_SaleUnits_SaleId] ON [SaleUnits] ([SaleId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_StockBatches_ChannelId_Position] ON [StockBatches] ([ChannelId], [Position]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_StockBatches_ProductId] ON [StockBatches] ([ProductId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_StockMovements_ChannelId] ON [StockMovements] ([ChannelId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_StockMovements_Synced] ON [StockMovements] ([Synced]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_TemperatureReadings_Machine_At] ON [TemperatureReadings] ([Machine], [At]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_TemperatureReadings_Synced] ON [TemperatureReadings] ([Synced]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_VatRates_Code] ON [VatRates] ([Code]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261129144343_InitialCreate'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261129144343_InitialCreate', N'10.0.15');
END;

COMMIT;
GO

BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261211215207_CustomerAccounts'
)
BEGIN
    ALTER TABLE [Sales] ADD [BalanceCharged] decimal(10,2) NOT NULL DEFAULT 0.0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261211215207_CustomerAccounts'
)
BEGIN
    ALTER TABLE [Sales] ADD [BalancePart] decimal(10,2) NOT NULL DEFAULT 0.0;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261211215207_CustomerAccounts'
)
BEGIN
    CREATE TABLE [Customers] (
        [Id] int NOT NULL IDENTITY,
        [RemoteId] int NULL,
        [CardNumber] nvarchar(50) NOT NULL,
        [PinHash] nvarchar(64) NULL,
        [FirstName] nvarchar(100) NULL,
        [LastName] nvarchar(100) NULL,
        [Email] nvarchar(200) NULL,
        [BirthDate] date NULL,
        [Balance] decimal(10,2) NOT NULL,
        [SyncedBalance] decimal(10,2) NULL,
        [CreatedAt] datetimeoffset NOT NULL,
        [LastVisitAt] datetimeoffset NULL,
        CONSTRAINT [PK_Customers] PRIMARY KEY ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261211215207_CustomerAccounts'
)
BEGIN
    CREATE TABLE [CustomerMovements] (
        [Id] bigint NOT NULL IDENTITY,
        [CustomerId] int NOT NULL,
        [At] datetimeoffset NOT NULL,
        [Amount] decimal(10,2) NOT NULL,
        [BalanceAfter] decimal(10,2) NOT NULL,
        [Reason] nvarchar(200) NOT NULL,
        [SaleId] uniqueidentifier NULL,
        CONSTRAINT [PK_CustomerMovements] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_CustomerMovements_Customers_CustomerId] FOREIGN KEY ([CustomerId]) REFERENCES [Customers] ([Id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261211215207_CustomerAccounts'
)
BEGIN
    CREATE INDEX [IX_CustomerMovements_CustomerId] ON [CustomerMovements] ([CustomerId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261211215207_CustomerAccounts'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Customers_CardNumber] ON [Customers] ([CardNumber]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261211215207_CustomerAccounts'
)
BEGIN
    CREATE INDEX [IX_Customers_RemoteId] ON [Customers] ([RemoteId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261211215207_CustomerAccounts'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261211215207_CustomerAccounts', N'10.0.15');
END;

COMMIT;
GO

