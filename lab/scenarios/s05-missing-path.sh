#!/usr/bin/env bash
# S05: a file is added on the primary in a folder a secondary cannot write to -> redo fails.
source "$(dirname "$0")/lib.sh"
wait_healthy
DIR=/var/opt/mssql/data/extra
docker exec sqlag-sql1 mkdir -p $DIR
docker exec sqlag-sql3 mkdir -p $DIR
docker exec -u root sqlag-sql2 bash -c "rm -rf $DIR && install -d -o root -g root -m 500 $DIR"
step "PROBLEM: add a data file in a folder that sql2 cannot write to"
run sql1 "ALTER DATABASE SalesDB ADD FILE (NAME = SalesDB_2, FILENAME = '$DIR/SalesDB_2.ndf', SIZE = 8MB)"
sleep 20
step "DIAGNOSE"
state sql1
printf '\nsql2 errorlog> grep -iE "error: 5123|suspended|CREATE FILE"\n'
docker exec sqlag-sql2 bash -c "grep -iE 'CREATE FILE encountered|data movement|Error: (5123|5105)|Operating system error' /var/opt/mssql/log/errorlog | tail -6 | cut -c1-230" || true
step "FIX: repair the folder, then resume"
docker exec -u root sqlag-sql2 bash -c "chown mssql $DIR && chmod 770 $DIR"
printf '\nsql2 shell> chown mssql %s && chmod 770 %s\n' "$DIR" "$DIR"
run sql2 "ALTER DATABASE SalesDB SET HADR RESUME"
sleep 25
state sql1
if ! wait_healthy 2>/dev/null; then
    step "FIX (2): still not healthy - restart the secondary instance"
    docker restart sqlag-sql2 >/dev/null
    wait_for sql2 "SELECT 1"
    run sql2 "ALTER DATABASE SalesDB SET HADR RESUME"
    wait_healthy
fi
step "VERIFY"
state sql1
run sql2 "SELECT name, physical_name, state_desc FROM sys.master_files WHERE database_id = DB_ID('SalesDB')"
