#!/usr/bin/env bash
# Run T-SQL on a lab node:  ./q.sh sql1 "SELECT @@SERVERNAME"   or   ./q.sh sql1 < file.sql
set -euo pipefail
node="${1:?usage: q.sh sql1|sql2|sql3 [query]}"
shift
# The password is read inside the container, so it never shows up in the host process list.
if [[ $# -gt 0 ]]; then
  docker exec "sqlag-${node}" bash -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -I -b -W -s "|" -Q "$1"' _ "$1"
else
  docker exec -i "sqlag-${node}" bash -c 'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -I -b -W -s "|"'
fi
