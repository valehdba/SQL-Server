#!/usr/bin/env bash
# S10: planned manual failover without data loss for a CLUSTER_TYPE = NONE group, and failback.
# Order: OFFLINE on the old primary, force on the target, SET ROLE on the others, RESUME.
# (With WSFC the whole procedure is one statement on the target: ALTER AVAILABILITY GROUP AG1 FAILOVER.)
source "$(dirname "$0")/lib.sh"
wait_healthy

failover() {  # failover OLD_PRIMARY NEW_PRIMARY
    local old="$1" new="$2" node db
    step "FAILOVER $old -> $new: require a synchronized secondary, then take the group offline"
    run "$old" "ALTER AVAILABILITY GROUP AG1 SET (REQUIRED_SYNCHRONIZED_SECONDARIES_TO_COMMIT = 1)"
    wait_healthy "$old"
    run "$old" "ALTER AVAILABILITY GROUP AG1 OFFLINE"
    run "$new" "ALTER AVAILABILITY GROUP AG1 FORCE_FAILOVER_ALLOW_DATA_LOSS"
    for node in sql1 sql2 sql3; do
        [[ "$node" == "$new" ]] && continue
        run "$node" "ALTER AVAILABILITY GROUP AG1 SET (ROLE = SECONDARY)"
    done
    sleep 20
    step "DIAGNOSE: what is left after the role switch"
    state "$new"
    step "FIX: resume data movement on every secondary database"
    for node in sql1 sql2 sql3; do
        [[ "$node" == "$new" ]] && continue
        for db in SalesDB HrDB; do run "$node" "ALTER DATABASE $db SET HADR RESUME"; done
    done
    wait_healthy "$new"
    run "$new" "ALTER AVAILABILITY GROUP AG1 SET (REQUIRED_SYNCHRONIZED_SECONDARIES_TO_COMMIT = 0)"
    step "VERIFY"
    state "$new"
}

failover sql1 sql2
failover sql2 sql1
