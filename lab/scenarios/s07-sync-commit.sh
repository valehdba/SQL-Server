#!/usr/bin/env bash
# S07: the synchronous secondary hangs - commits on the primary wait (HADR_SYNC_COMMIT).
source "$(dirname "$0")/lib.sh"
wait_healthy
trap 'docker unpause sqlag-sql2 >/dev/null 2>&1 || true' EXIT
ins="SET NOCOUNT ON; DECLARE @t datetime2 = SYSUTCDATETIME(); INSERT INTO SalesDB.dbo.orders (customer, amount) VALUES (N'sync-test', 1); SELECT DATEDIFF(MILLISECOND, @t, SYSUTCDATETIME()) AS commit_ms"
step "PART A: sql2 freezes, default settings"
docker pause sqlag-sql2 >/dev/null; echo "host> docker pause sqlag-sql2"
run sql1 "$ins"
state sql1
docker unpause sqlag-sql2 >/dev/null; echo "host> docker unpause sqlag-sql2"
wait_healthy
step "PART B: REQUIRED_SYNCHRONIZED_SECONDARIES_TO_COMMIT = 1"
run sql1 "ALTER AVAILABILITY GROUP AG1 SET (REQUIRED_SYNCHRONIZED_SECONDARIES_TO_COMMIT = 1)"
docker pause sqlag-sql2 >/dev/null; echo "host> docker pause sqlag-sql2"
sleep 20
run sql1 "$ins"
step "DIAGNOSE"
run sql1 "SELECT name, required_synchronized_secondaries_to_commit AS required_sync FROM sys.availability_groups"
state sql1
step "FIX: bring the replica back, or lower the requirement"
run sql1 "ALTER AVAILABILITY GROUP AG1 SET (REQUIRED_SYNCHRONIZED_SECONDARIES_TO_COMMIT = 0)"
run sql1 "$ins"
docker unpause sqlag-sql2 >/dev/null; echo "host> docker unpause sqlag-sql2"
wait_healthy
step "VERIFY"
state sql1
