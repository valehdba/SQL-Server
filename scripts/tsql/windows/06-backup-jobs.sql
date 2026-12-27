-- Run on BOTH replicas: the same job everywhere, only the preferred replica takes the backup.
USE msdb;
GO
EXEC dbo.sp_add_job @job_name = N'AG1 - log backup SalesDB';
EXEC dbo.sp_add_jobstep @job_name = N'AG1 - log backup SalesDB', @step_name = N'backup log',
    @subsystem = N'TSQL', @database_name = N'master',
    @command = N'IF sys.fn_hadr_backup_is_preferred_replica(N''SalesDB'') = 1
BEGIN
    DECLARE @file nvarchar(260) = N''D:\SQLBackup\SalesDB_'' + FORMAT(SYSDATETIME(), ''yyyyMMdd_HHmmss'') + N''.trn'';
    BACKUP LOG SalesDB TO DISK = @file WITH CHECKSUM, COMPRESSION;
END';
EXEC dbo.sp_add_jobschedule @job_name = N'AG1 - log backup SalesDB', @name = N'every 15 minutes',
    @freq_type = 4, @freq_interval = 1, @freq_subday_type = 4, @freq_subday_interval = 15;
EXEC dbo.sp_add_jobserver @job_name = N'AG1 - log backup SalesDB';
