#!/usr/bin/env bash
# Shared helpers for the failure scenarios. Source from a scenario script.
set -euo pipefail
LAB_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT_DIR="$LAB_DIR/out"
mkdir -p "$OUT_DIR"

# step "title": section header in the log.
step() { printf '\n=== %s ===\n' "$*"; }
# run NODE "T-SQL": show the statement, then its result. SQL errors do not stop the scenario.
run() {
    printf '\n%s> %s\n' "$1" "$2"
    "$LAB_DIR/q.sh" "$1" "SET NOCOUNT ON; $2" 2>&1 || true
}
# Compact AG state as seen from a node.
state() {
    run "$1" "SELECT ar.replica_server_name AS replica_name, rs.role_desc AS role, rs.connected_state_desc AS connected, DB_NAME(d.database_id) AS db, d.synchronization_state_desc AS sync_state, d.suspend_reason_desc AS suspend_reason, d.log_send_queue_size AS send_kb, d.redo_queue_size AS redo_kb FROM sys.availability_replicas ar JOIN sys.dm_hadr_availability_replica_states rs ON rs.replica_id = ar.replica_id LEFT JOIN sys.dm_hadr_database_replica_states d ON d.replica_id = ar.replica_id ORDER BY 1, 4"
}
# wait_for NODE "query returning 1 when done" [seconds]
wait_for() {
    local node="$1" query="$2" limit="${3:-90}" i
    for ((i = 0; i < limit; i += 3)); do
        if "$LAB_DIR/q.sh" "$node" "SET NOCOUNT ON; $query" 2>/dev/null | grep -qx '1'; then return 0; fi
        sleep 3
    done
    echo "TIMEOUT waiting on $node: $query" >&2
    return 1
}
# Wait until every database replica is healthy again (run against the primary).
wait_healthy() {
    wait_for "${1:-sql1}" "SELECT CASE WHEN COUNT(*) > 0 AND SUM(CASE WHEN synchronization_health = 2 THEN 0 ELSE 1 END) = 0 THEN 1 ELSE 0 END FROM sys.dm_hadr_database_replica_states" 150
}
# login NODE USER PASSWORD DB: try to connect as an application login.
login() {
    local node="$1" user="$2" pass="$3" db="$4"
    printf '\n%s> sqlcmd -U %s -d %s\n' "$node" "$user" "$db"
    docker exec -e SQLCMDPASSWORD="$pass" "sqlag-$node" /opt/mssql-tools18/bin/sqlcmd -S localhost -U "$user" -d "$db" -C -b -W -s "|" \
        -Q "SET NOCOUNT ON; SELECT SUSER_SNAME() AS login_name, DB_NAME() AS db" 2>&1 || true
}
