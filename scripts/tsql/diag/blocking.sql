-- Who is blocked, and by whom.
SELECT r.session_id, r.blocking_session_id AS blocker, r.wait_type, r.wait_time / 1000 AS wait_s,
       DB_NAME(r.database_id) AS db, t.text AS query
FROM sys.dm_exec_requests AS r
CROSS APPLY sys.dm_exec_sql_text(r.sql_handle) AS t
WHERE r.blocking_session_id <> 0;
