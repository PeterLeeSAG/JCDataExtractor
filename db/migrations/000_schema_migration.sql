/* =====================================================================
   JCDataExtractor DB schema migration
   000 - migration tracking table
   Run scripts in numeric order. Every script is idempotent: running it
   again is a no-op. Each script records itself in dbo.SchemaMigration.
   Target: SQL Server 2016+ (uses CREATE OR ALTER / DROP IF EXISTS era
   syntax only where guarded). Database must already exist:
       CREATE DATABASE JCDataExtractor;
   ===================================================================== */
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.SchemaMigration', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.SchemaMigration
    (
        Version     INT           NOT NULL PRIMARY KEY,
        Name        NVARCHAR(200) NOT NULL,
        AppliedAt   DATETIME2     NOT NULL
            CONSTRAINT DF_SchemaMigration_AppliedAt DEFAULT SYSUTCDATETIME(),
        AppliedBy   NVARCHAR(128) NOT NULL
            CONSTRAINT DF_SchemaMigration_AppliedBy DEFAULT SUSER_SNAME()
    );
END
GO

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaMigration WHERE Version = 0)
    INSERT INTO dbo.SchemaMigration (Version, Name)
    VALUES (0, N'000_schema_migration');
GO
