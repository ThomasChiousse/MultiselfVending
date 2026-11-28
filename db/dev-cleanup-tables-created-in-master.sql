-- One-off cleanup: removes the kiosk tables created in [master] by a run whose connection string had no
-- "Database=" part. Run it in SSMS ONLY against master, after checking the list printed by step 1.
-- None of these tables exist in a fresh master; they all belong to this application.

USE [master];

-- 1) What is there? (review before running step 2)
SELECT name, create_date FROM sys.tables
WHERE name IN ('DispenseAttempts','SaleUnits','SaleLines','Sales','StockMovements','StockBatches','Channels',
               'MenuOptions','MenuSteps','Menus','HappyHourProducts','HappyHours','GlobalRecommendations',
               'ProductAssociations','Products','Categories','VatRates','__EFMigrationsHistory')
ORDER BY create_date;

-- 2) Drop them, children first (foreign keys).
DROP TABLE IF EXISTS [DispenseAttempts];
DROP TABLE IF EXISTS [SaleUnits];
DROP TABLE IF EXISTS [SaleLines];
DROP TABLE IF EXISTS [Sales];
DROP TABLE IF EXISTS [StockMovements];
DROP TABLE IF EXISTS [StockBatches];
DROP TABLE IF EXISTS [Channels];
DROP TABLE IF EXISTS [MenuOptions];
DROP TABLE IF EXISTS [MenuSteps];
DROP TABLE IF EXISTS [Menus];
DROP TABLE IF EXISTS [HappyHourProducts];
DROP TABLE IF EXISTS [HappyHours];
DROP TABLE IF EXISTS [GlobalRecommendations];
DROP TABLE IF EXISTS [ProductAssociations];
DROP TABLE IF EXISTS [Products];
DROP TABLE IF EXISTS [Categories];
DROP TABLE IF EXISTS [VatRates];
DROP TABLE IF EXISTS [__EFMigrationsHistory];
