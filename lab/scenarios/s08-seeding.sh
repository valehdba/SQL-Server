#!/usr/bin/env bash
# S08: a new database does not appear on a secondary - automatic seeding fails.
source "$(dirname "$0")/lib.sh"
wait_healthy
step "PROBLEM: sql2 lost the CREATE ANY DATABASE permission of the AG"
run sql2 "ALTER AVAILABILITY GROUP AG1 DENY CREATE ANY DATABASE"
run sql1 "CREATE DATABASE HrDB"
run sql1 "ALTER DATABASE HrDB SET RECOVERY FULL"
run sql1 "BACKUP DATABASE HrDB TO DISK = '/var/opt/mssql/data/HrDB.bak' WITH INIT"
run sql1 "ALTER AVAILABILITY GROUP AG1 ADD DATABASE HrDB"
sleep 40
step "DIAGNOSE"
run sql1 "SELECT TOP 6 d.name AS db, ar.replica_server_name AS replica_name, s.current_state, s.failure_state_desc FROM sys.dm_hadr_automatic_seeding s JOIN sys.databases d ON d.group_database_id = s.ag_db_id JOIN sys.availability_replicas ar ON ar.replica_id = s.ag_remote_replica_id ORDER BY s.start_time DESC"
run sql2 "SELECT name FROM sys.databases WHERE database_id > 4"
step "FIX: grant the permission and restart seeding"
run sql2 "ALTER AVAILABILITY GROUP AG1 GRANT CREATE ANY DATABASE"
run sql1 "ALTER AVAILABILITY GROUP AG1 MODIFY REPLICA ON N'sql2' WITH (SEEDING_MODE = MANUAL)"
run sql1 "ALTER AVAILABILITY GROUP AG1 MODIFY REPLICA ON N'sql2' WITH (SEEDING_MODE = AUTOMATIC)"
wait_for sql2 "SELECT COUNT(*) FROM sys.databases WHERE name = 'HrDB'" 150
wait_healthy
step "VERIFY"
state sql1
