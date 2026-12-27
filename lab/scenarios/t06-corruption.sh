#!/usr/bin/env bash
# T06: page corruption (824) repaired with a page restore.
# DBCC WRITEPAGE deliberately destroys data. LAB ONLY - never run it on a real server.
source "$(dirname "$0")/lib.sh"
D=/var/opt/mssql/data
run sql1 "IF DB_ID('CorruptDemo') IS NOT NULL DROP DATABASE CorruptDemo; CREATE DATABASE CorruptDemo"
run sql1 "ALTER DATABASE CorruptDemo SET RECOVERY FULL"
run sql1 "CREATE TABLE CorruptDemo.dbo.t (id int PRIMARY KEY, name varchar(100)); INSERT INTO CorruptDemo.dbo.t SELECT TOP 500 ROW_NUMBER() OVER (ORDER BY (SELECT 1)), 'row' FROM sys.all_objects"
run sql1 "BACKUP DATABASE CorruptDemo TO DISK = '$D/CorruptDemo.bak' WITH INIT, CHECKSUM"
page=$("$LAB_DIR/q.sh" sql1 "SET NOCOUNT ON; SELECT TOP 1 allocated_page_page_id FROM sys.dm_db_database_page_allocations(DB_ID('CorruptDemo'), OBJECT_ID('CorruptDemo.dbo.t'), 1, NULL, 'DETAILED') WHERE page_type_desc = 'DATA_PAGE' ORDER BY allocated_page_page_id" | tail -1)
step "SETUP (lab only): damage data page 1:$page"
"$LAB_DIR/q.sh" sql1 "ALTER DATABASE CorruptDemo SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DBCC WRITEPAGE ('CorruptDemo', 1, $page, 200, 4, 0xDEADBEEF, 1) WITH NO_INFOMSGS; ALTER DATABASE CorruptDemo SET MULTI_USER" > "$OUT_DIR/t06-writepage.txt" 2>&1 || true
step "PROBLEM"
run sql1 "SELECT COUNT(name) AS rows_read FROM CorruptDemo.dbo.t"
step "DIAGNOSE"
run sql1 "SELECT DB_NAME(database_id) AS db, file_id, page_id, event_type, error_count FROM msdb.dbo.suspect_pages"
run sql1 "DBCC CHECKDB ('CorruptDemo') WITH NO_INFOMSGS, ALL_ERRORMSGS"
step "FIX: page restore (no data loss) - not REPAIR_ALLOW_DATA_LOSS"
run sql1 "USE master; RESTORE DATABASE CorruptDemo PAGE = '1:$page' FROM DISK = '$D/CorruptDemo.bak' WITH NORECOVERY"
run sql1 "BACKUP LOG CorruptDemo TO DISK = '$D/CorruptDemo_tail.trn' WITH INIT"
run sql1 "RESTORE LOG CorruptDemo FROM DISK = '$D/CorruptDemo_tail.trn' WITH RECOVERY"
step "VERIFY"
run sql1 "SELECT COUNT(name) AS rows_read FROM CorruptDemo.dbo.t"
run sql1 "DBCC CHECKDB ('CorruptDemo') WITH NO_INFOMSGS; SELECT 'CHECKDB clean' AS result"
run sql1 "DROP DATABASE CorruptDemo"
