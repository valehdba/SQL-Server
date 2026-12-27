#!/usr/bin/env bash
# T01: "Login failed for user" (18456) - read the State from the error log.
source "$(dirname "$0")/lib.sh"
PW="Lab_Demo_$(date +%s)!x"
run sql1 "IF SUSER_ID('report_user') IS NOT NULL DROP LOGIN report_user; CREATE LOGIN report_user WITH PASSWORD = '$PW'"
step "PROBLEM A: wrong password"
login sql1 report_user 'wrong-password-1!' master
step "PROBLEM B: disabled login"
run sql1 "ALTER LOGIN report_user DISABLE"
login sql1 report_user "$PW" master
step "DIAGNOSE: the client message hides the reason, the error log has the State"
run sql1 "EXEC sys.xp_readerrorlog 0, 1, N'report_user'"
run sql1 "SELECT name, is_disabled, default_database_name, LOGINPROPERTY(name, 'IsLocked') AS is_locked FROM sys.sql_logins WHERE name = 'report_user'"
step "FIX"
run sql1 "ALTER LOGIN report_user ENABLE"
login sql1 report_user "$PW" master
run sql1 "DROP LOGIN report_user"
