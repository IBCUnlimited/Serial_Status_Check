IF COL_LENGTH('dbo.Serial_Status_Check', 'OperStatus') IS NULL
    ALTER TABLE dbo.Serial_Status_Check ADD OperStatus NVARCHAR(50) NULL;

IF COL_LENGTH('dbo.Serial_Status_Check', 'LastChange') IS NULL
    ALTER TABLE dbo.Serial_Status_Check ADD LastChange DATETIME NULL;
