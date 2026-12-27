#!/usr/bin/env bash
# S03: the primary is no longer allowed to CONNECT to the secondary's endpoint.
source "$(dirname "$0")/lib.sh"
wait_healthy
step "PROBLEM: revoke CONNECT from sql1_login on sql2 and reconnect"
run sql2 "REVOKE CONNECT ON ENDPOINT::Hadr_endpoint FROM sql1_login"
run sql2 "ALTER ENDPOINT Hadr_endpoint STATE = STOPPED; ALTER ENDPOINT Hadr_endpoint STATE = STARTED"
sleep 30
step "DIAGNOSE"
state sql1
printf '\nsql2 errorlog> grep -i mirroring\n'
docker exec sqlag-sql2 bash -c "grep -iE 'login attempt|CONNECT permission|permission on the endpoint' /var/opt/mssql/log/errorlog | tail -3" || true
run sql2 "SELECT p.permission_name, p.state_desc, SUSER_NAME(p.grantee_principal_id) AS grantee FROM sys.server_permissions p WHERE p.class_desc = 'ENDPOINT' AND p.major_id = (SELECT endpoint_id FROM sys.endpoints WHERE name = 'Hadr_endpoint')"
step "FIX"
run sql2 "GRANT CONNECT ON ENDPOINT::Hadr_endpoint TO sql1_login"
wait_healthy
step "VERIFY"
state sql1
