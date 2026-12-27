-- Top 10 statements by total CPU since they entered the plan cache.
SELECT TOP 10 qs.execution_count,
       qs.total_worker_time / 1000 AS cpu_ms,
       qs.total_logical_reads / qs.execution_count AS reads_per_exec,
       SUBSTRING(t.text, qs.statement_start_offset / 2 + 1,
           (CASE qs.statement_end_offset WHEN -1 THEN DATALENGTH(t.text) ELSE qs.statement_end_offset END
            - qs.statement_start_offset) / 2 + 1) AS statement_text,
       p.query_plan
FROM sys.dm_exec_query_stats AS qs
CROSS APPLY sys.dm_exec_sql_text(qs.sql_handle) AS t
CROSS APPLY sys.dm_exec_query_plan(qs.plan_handle) AS p
ORDER BY qs.total_worker_time DESC;
