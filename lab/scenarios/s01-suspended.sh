#!/usr/bin/env bash
# S01: data movement suspended on a secondary.
source "$(dirname "$0")/lib.sh"
wait_healthy
step "PROBLEM: suspend data movement on sql2"
run sql2 "ALTER DATABASE SalesDB SET HADR SUSPEND"
run sql1 "INSERT INTO SalesDB.dbo.orders (customer, amount) SELECT TOP 2000 N'load', 1 FROM sys.all_objects"
sleep 8
step "DIAGNOSE"
state sql1
step "FIX"
run sql2 "ALTER DATABASE SalesDB SET HADR RESUME"
wait_healthy
step "VERIFY"
state sql1
