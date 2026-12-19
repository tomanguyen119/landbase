-- LandCore – dedicated backup login (ADR-101). Run once by the DBA with sqlcmd variables; never commit the password.
--   sqlcmd -S <server> -U <dba> -C -i deploy/backup/create-backup-login.sql \
--     -v BackupLogin="landbase_backup" BackupPassword="<from secret store>" DatabaseName="LandBase"
-- Rights: back up the application database (db_backupoperator), check each backup with RESTORE VERIFYONLY (needs CREATE DATABASE, hence
-- dbcreator), read backup history (msdb) and the source's row counts / schema version for the drill report (VIEW DATABASE STATE + VIEW DEFINITION).
-- It cannot read application data through the application's tables (no db_datareader). Restores and the restore drill (DBCC CHECKDB on the
-- copy) need sysadmin: run them with RESTORE_SQL_USER / RESTORE_SQL_PASSWORD (e.g. sa, from the secret store), not with this login.
SET NOCOUNT ON;
IF SUSER_ID(N'$(BackupLogin)') IS NULL
    CREATE LOGIN [$(BackupLogin)] WITH PASSWORD = N'$(BackupPassword)', CHECK_POLICY = ON, DEFAULT_DATABASE = [master];
ALTER SERVER ROLE dbcreator ADD MEMBER [$(BackupLogin)];
GO
USE [$(DatabaseName)];
IF DATABASE_PRINCIPAL_ID(N'$(BackupLogin)') IS NULL CREATE USER [$(BackupLogin)] FOR LOGIN [$(BackupLogin)];
ALTER ROLE db_backupoperator ADD MEMBER [$(BackupLogin)];
GRANT VIEW DATABASE STATE TO [$(BackupLogin)];
GRANT VIEW DEFINITION TO [$(BackupLogin)];
GRANT SELECT ON dbo.SchemaVersion TO [$(BackupLogin)];
GO
USE msdb;
IF DATABASE_PRINCIPAL_ID(N'$(BackupLogin)') IS NULL CREATE USER [$(BackupLogin)] FOR LOGIN [$(BackupLogin)];
GRANT SELECT ON dbo.backupset TO [$(BackupLogin)];
GO
