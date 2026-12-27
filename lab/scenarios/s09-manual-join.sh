#!/usr/bin/env bash
# S09: manual (backup/restore) reseed, including the classic "log chain" error.
source "$(dirname "$0")/lib.sh"
wait_healthy
step "SETUP: remove HrDB from the secondary sql2 and reseed it by hand"
run sql1 "ALTER AVAILABILITY GROUP AG1 MODIFY REPLICA ON N'sql2' WITH (SEEDING_MODE = MANUAL)"
run sql2 "ALTER DATABASE HrDB SET HADR OFF"
run sql2 "DROP DATABASE HrDB"
run sql1 "BACKUP DATABASE HrDB TO DISK = '/var/opt/mssql/data/HrDB_full.bak' WITH INIT"
run sql1 "CREATE TABLE HrDB.dbo.t (id int)"
run sql1 "BACKUP LOG HrDB TO DISK = '/var/opt/mssql/data/HrDB_log.trn' WITH INIT"
copy() { docker cp "sqlag-sql1:/var/opt/mssql/data/$1" "$OUT_DIR/$1" && docker cp "$OUT_DIR/$1" "sqlag-sql2:/var/opt/mssql/data/$1" && docker exec -u root sqlag-sql2 chown mssql "/var/opt/mssql/data/$1"; }
copy HrDB_full.bak; copy HrDB_log.trn
step "PROBLEM: restore only the full backup and try to join"
run sql2 "RESTORE DATABASE HrDB FROM DISK = '/var/opt/mssql/data/HrDB_full.bak' WITH NORECOVERY, REPLACE"
run sql2 "ALTER DATABASE HrDB SET HADR AVAILABILITY GROUP = AG1"
step "FIX: restore the log backup too (NORECOVERY), then join"
run sql2 "RESTORE LOG HrDB FROM DISK = '/var/opt/mssql/data/HrDB_log.trn' WITH NORECOVERY"
run sql2 "ALTER DATABASE HrDB SET HADR AVAILABILITY GROUP = AG1"
wait_healthy
step "VERIFY"
state sql1
run sql1 "ALTER AVAILABILITY GROUP AG1 MODIFY REPLICA ON N'sql2' WITH (SEEDING_MODE = AUTOMATIC)"
