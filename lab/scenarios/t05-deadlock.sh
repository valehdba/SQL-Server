#!/usr/bin/env bash
# T05: deadlock (1205) - reproduce it and read the graph from system_health.
source "$(dirname "$0")/lib.sh"
run sql1 "IF DB_ID('DeadDemo') IS NOT NULL DROP DATABASE DeadDemo; CREATE DATABASE DeadDemo"
run sql1 "CREATE TABLE DeadDemo.dbo.a (id int PRIMARY KEY, v int); CREATE TABLE DeadDemo.dbo.b (id int PRIMARY KEY, v int); INSERT INTO DeadDemo.dbo.a VALUES (1, 0); INSERT INTO DeadDemo.dbo.b VALUES (1, 0)"
step "PROBLEM: two sessions lock the tables in opposite order"
"$LAB_DIR/q.sh" sql1 "USE DeadDemo; BEGIN TRAN; UPDATE dbo.a SET v = 1 WHERE id = 1; WAITFOR DELAY '00:00:05'; UPDATE dbo.b SET v = 1 WHERE id = 1; COMMIT" > "$OUT_DIR/t05-s1.txt" 2>&1 &
"$LAB_DIR/q.sh" sql1 "USE DeadDemo; BEGIN TRAN; UPDATE dbo.b SET v = 2 WHERE id = 1; WAITFOR DELAY '00:00:05'; UPDATE dbo.a SET v = 2 WHERE id = 1; COMMIT" > "$OUT_DIR/t05-s2.txt" 2>&1 &
wait || true
printf '\nsession output (the victim):\n'; grep -h -A1 '1205' "$OUT_DIR"/t05-s?.txt || true
sleep 8
step "DIAGNOSE: last deadlock recorded by the system_health session"
run sql1 "WITH rb AS (SELECT CAST(t.target_data AS xml) AS d FROM sys.dm_xe_session_targets t JOIN sys.dm_xe_sessions s ON s.address = t.event_session_address WHERE s.name = 'system_health' AND t.target_name = 'ring_buffer'), last_dl AS (SELECT TOP 1 ev.query('.') AS e FROM rb CROSS APPLY d.nodes('RingBufferTarget/event[@name=\"xml_deadlock_report\"]') x(ev) ORDER BY ev.value('@timestamp', 'datetime2') DESC) SELECT p.value('@spid', 'int') AS spid, p.value('@waitresource', 'varchar(60)') AS wait_resource, p.value('@lockMode', 'varchar(5)') AS lock_mode, LTRIM(REPLACE(REPLACE(p.value('(inputbuf)[1]', 'varchar(200)'), CHAR(10), ' '), CHAR(13), ' ')) AS statement FROM last_dl CROSS APPLY e.nodes('//deadlock/process-list/process') n(p)"
step "FIX: access objects in the same order in every transaction (and retry error 1205 in the application)"
run sql1 "DROP DATABASE DeadDemo"
