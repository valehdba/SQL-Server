#!/usr/bin/env bash
# S04: a replica is unreachable, the primary cannot truncate its log, the log fills up (error 9002).
source "$(dirname "$0")/lib.sh"
wait_healthy
NET=sqlag-lab_default
trap 'docker network connect --alias sql3 $NET sqlag-sql3 >/dev/null 2>&1 || true' EXIT
run sql1 "BACKUP LOG SalesDB TO DISK = '/var/opt/mssql/data/SalesDB_s04.trn' WITH INIT"
run sql1 "ALTER DATABASE SalesDB MODIFY FILE (NAME = SalesDB_log, FILEGROWTH = 8MB)"
run sql1 "DECLARE @sql nvarchar(400); SELECT @sql = N'ALTER DATABASE SalesDB MODIFY FILE (NAME = SalesDB_log, MAXSIZE = ' + CAST(size / 128 + 16 AS nvarchar(10)) + N'MB)' FROM sys.master_files WHERE database_id = DB_ID('SalesDB') AND type = 1; EXEC (@sql)"
step "PROBLEM: sql3 loses the network"
docker network disconnect $NET sqlag-sql3
sleep 20
run sql1 "CREATE TABLE SalesDB.dbo.filler (id int IDENTITY, pad char(8000) NOT NULL DEFAULT 'x')"
run sql1 "SET XACT_ABORT ON; DECLARE @i int = 0; WHILE @i < 200 BEGIN INSERT INTO SalesDB.dbo.filler (pad) SELECT TOP 200 'x' FROM sys.all_objects; SET @i += 1; END"
step "DIAGNOSE"
run sql1 "SELECT name, log_reuse_wait_desc FROM sys.databases WHERE name = 'SalesDB'"
run sql1 "SELECT total_log_size_in_bytes / 1048576 AS log_mb, CAST(used_log_space_in_percent AS decimal(5,1)) AS used_pct FROM SalesDB.sys.dm_db_log_space_usage"
step "DIAGNOSE (2): a log backup does not help - now the real blocker shows"
run sql1 "BACKUP LOG SalesDB TO DISK = '/var/opt/mssql/data/SalesDB_s04.trn' WITH NOINIT"
run sql1 "SELECT name, log_reuse_wait_desc FROM sys.databases WHERE name = 'SalesDB'"
state sql1
step "FIX: restore the network, then back up the log"
docker network connect --alias sql3 $NET sqlag-sql3
wait_healthy
run sql1 "BACKUP LOG SalesDB TO DISK = '/var/opt/mssql/data/SalesDB_s04b.trn' WITH INIT"
sleep 15
run sql1 "USE SalesDB; CHECKPOINT; BACKUP LOG SalesDB TO DISK = '/var/opt/mssql/data/SalesDB_s04c.trn' WITH INIT"
step "VERIFY"
run sql1 "SELECT name, log_reuse_wait_desc FROM sys.databases WHERE name = 'SalesDB'"
state sql1
run sql1 "ALTER DATABASE SalesDB MODIFY FILE (NAME = SalesDB_log, MAXSIZE = UNLIMITED); DROP TABLE SalesDB.dbo.filler"
