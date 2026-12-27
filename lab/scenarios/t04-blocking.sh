#!/usr/bin/env bash
# T04: blocking chain caused by an open transaction.
source "$(dirname "$0")/lib.sh"
run sql1 "IF DB_ID('BlockDemo') IS NOT NULL DROP DATABASE BlockDemo; CREATE DATABASE BlockDemo"
run sql1 "CREATE TABLE BlockDemo.dbo.account (id int PRIMARY KEY, balance int); INSERT INTO BlockDemo.dbo.account VALUES (1, 100), (2, 200)"
step "PROBLEM: session 1 updates and never commits, session 2 waits"
"$LAB_DIR/q.sh" sql1 "USE BlockDemo; BEGIN TRAN; UPDATE dbo.account SET balance = balance - 10 WHERE id = 1; WAITFOR DELAY '00:01:30'; ROLLBACK" >/dev/null 2>&1 &
sleep 5
"$LAB_DIR/q.sh" sql1 "USE BlockDemo; UPDATE dbo.account SET balance = balance + 10 WHERE id = 1" >/dev/null 2>&1 &
sleep 8
step "DIAGNOSE"
run sql1 "SELECT r.session_id, r.blocking_session_id AS blocker, r.wait_type, r.wait_time / 1000 AS wait_s, LEFT(t.text, 70) AS query FROM sys.dm_exec_requests r CROSS APPLY sys.dm_exec_sql_text(r.sql_handle) t WHERE r.blocking_session_id <> 0"
run sql1 "SELECT s.session_id AS head_blocker, s.status, s.open_transaction_count AS open_tran, s.login_name, LEFT(t.text, 90) AS last_query FROM sys.dm_exec_sessions s JOIN sys.dm_exec_connections c ON c.session_id = s.session_id CROSS APPLY sys.dm_exec_sql_text(c.most_recent_sql_handle) t WHERE s.session_id IN (SELECT blocking_session_id FROM sys.dm_exec_requests WHERE blocking_session_id <> 0) AND s.session_id NOT IN (SELECT session_id FROM sys.dm_exec_requests WHERE blocking_session_id <> 0)"
step "FIX: kill the head blocker (its transaction rolls back)"
sid=$("$LAB_DIR/q.sh" sql1 "SET NOCOUNT ON; SELECT TOP 1 blocking_session_id FROM sys.dm_exec_requests WHERE blocking_session_id > 50" | tail -1)
[[ "$sid" =~ ^[0-9]+$ ]] && run sql1 "KILL $sid"
wait 2>/dev/null || true
step "VERIFY"
run sql1 "SELECT id, balance FROM BlockDemo.dbo.account ORDER BY id"
run sql1 "SELECT COUNT(*) AS blocked_sessions FROM sys.dm_exec_requests WHERE blocking_session_id <> 0"
run sql1 "DROP DATABASE BlockDemo"
