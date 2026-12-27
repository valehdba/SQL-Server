-- Why can't the log be truncated, and how full is it.
SELECT name, recovery_model_desc, log_reuse_wait_desc FROM sys.databases ORDER BY name;
DBCC SQLPERF (LOGSPACE);
