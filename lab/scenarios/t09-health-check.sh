#!/usr/bin/env bash
# T09: routine checks - waits, memory, tempdb, backups.
source "$(dirname "$0")/lib.sh"
step "Top waits since startup"
run sql1 "SELECT TOP 6 wait_type, waiting_tasks_count AS tasks, wait_time_ms / 1000 AS wait_s, signal_wait_time_ms / 1000 AS signal_s FROM sys.dm_os_wait_stats WHERE wait_type NOT LIKE '%SLEEP%' AND wait_type NOT LIKE '%QUEUE%' AND wait_type NOT LIKE 'XE%' AND wait_type NOT LIKE 'BROKER%' AND wait_type NOT IN ('WAITFOR', 'DIRTY_PAGE_POLL', 'HADR_FILESTREAM_IOMGR_IOCOMPLETION', 'REQUEST_FOR_DEADLOCK_SEARCH', 'CHECKPOINT_QUEUE', 'SP_SERVER_DIAGNOSTICS_SLEEP', 'HADR_WORK_QUEUE', 'HADR_NOTIFICATION_DEQUEUE', 'CLR_AUTO_EVENT', 'HADR_TIMER_TASK', 'HADR_CLUSAPI_CALL', 'SOS_WORK_DISPATCHER', 'VDI_CLIENT_OTHER', 'HADR_LOGCAPTURE_WAIT', 'PWAIT_EXTENSIBILITY_CLEANUP_TASK', 'AZURE_IMDS_VERSIONS', 'HADR_DB_COMMAND', 'PREEMPTIVE_XE_DISPATCHER') ORDER BY wait_time_ms DESC"
step "Memory"
run sql1 "SELECT name, value_in_use FROM sys.configurations WHERE name IN ('max server memory (MB)', 'min server memory (MB)', 'max degree of parallelism', 'cost threshold for parallelism')"
run sql1 "SELECT total_physical_memory_kb / 1024 AS os_total_mb, available_physical_memory_kb / 1024 AS os_free_mb, system_memory_state_desc FROM sys.dm_os_sys_memory"
step "tempdb usage"
run sql1 "SELECT SUM(user_object_reserved_page_count) / 128 AS user_mb, SUM(internal_object_reserved_page_count) / 128 AS internal_mb, SUM(version_store_reserved_page_count) / 128 AS version_store_mb, SUM(unallocated_extent_page_count) / 128 AS free_mb FROM tempdb.sys.dm_db_file_space_usage"
step "Databases without a recent backup"
run sql1 "SELECT d.name, d.recovery_model_desc AS recovery, MAX(CASE WHEN b.type = 'D' THEN b.backup_finish_date END) AS last_full, MAX(CASE WHEN b.type = 'L' THEN b.backup_finish_date END) AS last_log FROM sys.databases d LEFT JOIN msdb.dbo.backupset b ON b.database_name = d.name WHERE d.name <> 'tempdb' GROUP BY d.name, d.recovery_model_desc ORDER BY d.name"
