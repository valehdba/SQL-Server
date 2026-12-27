#!/usr/bin/env bash
# T02: the application works on the old primary but not on the new one (SID mismatch).
source "$(dirname "$0")/lib.sh"
wait_healthy
PW="Lab_Demo_$(date +%s)!x"
step "SETUP: login + user on the primary, a same-named login with a different SID on sql2"
run sql1 "CREATE LOGIN app_user WITH PASSWORD = '$PW'"
run sql1 "USE SalesDB; CREATE USER app_user FOR LOGIN app_user; ALTER ROLE db_datareader ADD MEMBER app_user"
run sql2 "CREATE LOGIN app_user WITH PASSWORD = '$PW'"
sleep 5
step "PROBLEM"
login sql1 app_user "$PW" SalesDB
login sql2 app_user "$PW" SalesDB
step "DIAGNOSE: compare the SIDs"
run sql1 "SELECT name, CONVERT(varchar(100), sid, 1) AS login_sid FROM sys.server_principals WHERE name = 'app_user'"
run sql2 "SELECT name, CONVERT(varchar(100), sid, 1) AS login_sid FROM sys.server_principals WHERE name = 'app_user'"
run sql2 "SELECT dp.name AS orphaned_user FROM SalesDB.sys.database_principals dp LEFT JOIN sys.server_principals sp ON sp.sid = dp.sid WHERE dp.type = 'S' AND dp.authentication_type = 1 AND sp.sid IS NULL"
step "FIX: recreate the login on the secondary with the SID of the primary"
sid=$("$LAB_DIR/q.sh" sql1 "SET NOCOUNT ON; SELECT CONVERT(varchar(100), sid, 1) FROM sys.server_principals WHERE name = 'app_user'" | tail -1)
run sql2 "DROP LOGIN app_user; CREATE LOGIN app_user WITH PASSWORD = '$PW', SID = $sid"
step "VERIFY"
login sql2 app_user "$PW" SalesDB
run sql1 "USE SalesDB; DROP USER app_user"
run sql1 "DROP LOGIN app_user"
run sql2 "DROP LOGIN app_user"
