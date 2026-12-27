#!/usr/bin/env bash
# S06: a long query on a readable secondary blocks the redo thread.
source "$(dirname "$0")/lib.sh"
wait_healthy
step "PROBLEM: long report on sql2, then DDL on the primary"
"$LAB_DIR/q.sh" sql2 "SET NOCOUNT ON; SELECT COUNT_BIG(CASE WHEN CHECKSUM(o.order_id, a.name, b.name) = 0 THEN 1 END) FROM SalesDB.dbo.orders o CROSS JOIN sys.all_columns a CROSS JOIN sys.all_columns b OPTION (MAXDOP 1)" >/dev/null 2>&1 &
sleep 8
run sql1 "ALTER TABLE SalesDB.dbo.orders ADD note nvarchar(100) NULL"
run sql1 "INSERT INTO SalesDB.dbo.orders (customer, amount) SELECT TOP 2000 N'after-ddl', 1 FROM sys.all_objects"
sleep 10
step "DIAGNOSE"
state sql1
run sql2 "SELECT session_id, command, wait_type, wait_time AS wait_ms, blocking_session_id FROM sys.dm_exec_requests WHERE command IN ('DB STARTUP', 'PARALLEL REDO TASK', 'PARALLEL REDO HELP') AND blocking_session_id <> 0"
run sql2 "SELECT r.session_id, r.command, r.total_elapsed_time / 1000 AS seconds, LEFT(t.text, 80) AS query FROM sys.dm_exec_requests r CROSS APPLY sys.dm_exec_sql_text(r.sql_handle) t WHERE r.session_id IN (SELECT blocking_session_id FROM sys.dm_exec_requests WHERE blocking_session_id <> 0)"
step "FIX: kill the blocking report"
sid=$("$LAB_DIR/q.sh" sql2 "SET NOCOUNT ON; SELECT TOP 1 blocking_session_id FROM sys.dm_exec_requests WHERE blocking_session_id > 50 AND command <> 'SELECT'" | tail -1)
[[ "$sid" =~ ^[0-9]+$ ]] && run sql2 "KILL $sid"
wait $! 2>/dev/null || true
sleep 10
step "VERIFY"
state sql1
run sql1 "ALTER TABLE SalesDB.dbo.orders DROP COLUMN note"
