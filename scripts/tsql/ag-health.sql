-- AG health overview. Run on the PRIMARY to see every replica.
SET NOCOUNT ON;
SELECT ar.replica_server_name            AS replica_name,
       rs.role_desc                      AS role,
       ar.availability_mode_desc         AS commit_mode,
       rs.connected_state_desc           AS connected,
       DB_NAME(drs.database_id)          AS database_name,
       drs.synchronization_state_desc    AS sync_state,
       drs.synchronization_health_desc   AS health,
       drs.suspend_reason_desc           AS suspend_reason,
       drs.log_send_queue_size           AS send_queue_kb,
       drs.redo_queue_size               AS redo_queue_kb
FROM sys.availability_replicas AS ar
LEFT JOIN sys.dm_hadr_availability_replica_states AS rs
       ON rs.replica_id = ar.replica_id
LEFT JOIN sys.dm_hadr_database_replica_states AS drs
       ON drs.replica_id = ar.replica_id
ORDER BY ar.replica_server_name, database_name;
