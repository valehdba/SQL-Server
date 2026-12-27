#!/usr/bin/env bash
# S02: the HADR endpoint is stopped on a secondary.
source "$(dirname "$0")/lib.sh"
wait_healthy
step "PROBLEM: stop the endpoint on sql2"
run sql2 "ALTER ENDPOINT Hadr_endpoint STATE = STOPPED"
sleep 20
step "DIAGNOSE"
state sql1
run sql1 "SELECT replica_id, last_connect_error_number AS err, LEFT(last_connect_error_description, 120) AS description FROM sys.dm_hadr_availability_replica_states WHERE last_connect_error_number IS NOT NULL"
run sql2 "SELECT e.name, e.state_desc, t.port FROM sys.database_mirroring_endpoints e JOIN sys.tcp_endpoints t ON t.endpoint_id = e.endpoint_id"
step "FIX"
run sql2 "ALTER ENDPOINT Hadr_endpoint STATE = STARTED"
wait_healthy
step "VERIFY"
state sql1
