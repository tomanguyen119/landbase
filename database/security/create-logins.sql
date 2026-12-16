-- =============================================================================
-- LANDBASE – server logins (run ONCE per environment by the DBA, with sqlcmd variables; never commit passwords)
--
--   sqlcmd -S <server> -U <dba> -i create-logins.sql \
--     -v RuntimeLogin="landbase_api" RuntimePassword="<from secret store>" \
--        SystemLogin="landbase_worker" SystemPassword="<from secret store>" \
--        MigratorLogin="landbase_migrator" MigratorPassword="<from secret store>" DatabaseName="LandBase"
--
-- Then run LandBase.Migrator with Database__MigrationConnectionString (migrator login), Database__RuntimeUser=landbase_api and
-- Database__SystemUser=landbase_worker: it maps the logins into the database and adds them to landbase_runtime / landbase_system.
-- The migrator login owns the schema (db_owner of this database only); the API and Worker logins never get DDL rights.
-- =============================================================================
SET NOCOUNT ON;
IF DB_ID(N'$(DatabaseName)') IS NULL CREATE DATABASE [$(DatabaseName)];
GO
IF SUSER_ID(N'$(RuntimeLogin)') IS NULL
    CREATE LOGIN [$(RuntimeLogin)] WITH PASSWORD = N'$(RuntimePassword)', CHECK_POLICY = ON, DEFAULT_DATABASE = [$(DatabaseName)];
IF SUSER_ID(N'$(SystemLogin)') IS NULL
    CREATE LOGIN [$(SystemLogin)] WITH PASSWORD = N'$(SystemPassword)', CHECK_POLICY = ON, DEFAULT_DATABASE = [$(DatabaseName)];
IF SUSER_ID(N'$(MigratorLogin)') IS NULL
    CREATE LOGIN [$(MigratorLogin)] WITH PASSWORD = N'$(MigratorPassword)', CHECK_POLICY = ON;
GO
USE [$(DatabaseName)];
IF DATABASE_PRINCIPAL_ID(N'$(MigratorLogin)') IS NULL CREATE USER [$(MigratorLogin)] FOR LOGIN [$(MigratorLogin)];
ALTER ROLE db_owner ADD MEMBER [$(MigratorLogin)];
GO
