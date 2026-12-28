#!/usr/bin/env bash
# End to end test on throwaway containers. Usage: run.sh [pg_major ...]
set -euo pipefail
cd "$(dirname "$0")/../.."

export SQL2PG_SOURCE_PASSWORD="It-$(openssl rand -hex 12)-Aa1"
export SQL2PG_TARGET_PASSWORD="$(openssl rand -hex 16)"
versions=("${@:-14}")
net=sql2pg-it
started=()

cleanup() {
  for c in ${started[@]+"${started[@]}"}; do docker rm -f -v "$c" >/dev/null; done
  docker network rm "$net" >/dev/null
}
docker network create "$net" >/dev/null
trap cleanup EXIT

MSSQL_SA_PASSWORD="$SQL2PG_SOURCE_PASSWORD" docker run -d --name sql2pg-it-mssql --network "$net" --platform linux/amd64 \
  -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD mcr.microsoft.com/mssql/server:2022-latest >/dev/null
started+=(sql2pg-it-mssql)

mssql() {
  SQLCMDPASSWORD="$SQL2PG_SOURCE_PASSWORD" docker exec -i -e SQLCMDPASSWORD sql2pg-it-mssql \
    /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b "$@"
}
for _ in $(seq 60); do mssql -Q 'SELECT 1' >/dev/null 2>&1 && break; sleep 2; done
mssql < tests/integration/seed.sql

mkdir -p out
failed=0
for v in "${versions[@]}"; do
  pg="sql2pg-it-pg$v"
  POSTGRES_PASSWORD="$SQL2PG_TARGET_PASSWORD" docker run -d --name "$pg" --network "$net" \
    -e POSTGRES_PASSWORD -e POSTGRES_DB=it "postgres:$v" >/dev/null
  started+=("$pg")
  for _ in $(seq 60); do docker exec "$pg" pg_isready -h 127.0.0.1 -U postgres -d it >/dev/null 2>&1 && break; sleep 1; done
  sed "s/PGHOST/$pg/" tests/integration/job.json > "out/job-$v.json"

  cli() {
    docker run --rm --network "$net" -v "$PWD":/src -w /src -e SQL2PG_SOURCE_PASSWORD -e SQL2PG_TARGET_PASSWORD \
      mcr.microsoft.com/dotnet/sdk:10.0 dotnet src/Sql2Pg.Cli/bin/Release/net10.0/sql2pg.dll "$@"
  }
  sql() { docker exec -i "$pg" psql -U postgres -d it -v ON_ERROR_STOP=1 -At "$@"; }

  echo "=== PostgreSQL $v: dry run"
  cli "out/job-$v.json" --dry-run >/dev/null
  [[ "$(sql -c "SELECT count(*) FROM pg_tables WHERE schemaname IN ('public','sales')")" == 0 ]] || { echo "dry run changed the target"; failed=1; }

  echo "=== PostgreSQL $v: migrate"
  cli "out/job-$v.json" || failed=1
  echo "--- verify"
  sql < tests/integration/verify.sql || failed=1

  echo "--- second run must refuse existing tables"
  if cli "out/job-$v.json"; then echo "expected a failure"; failed=1; fi

  for mode in Truncate Recreate; do
    echo "--- $mode"
    sed "s/\"outputDirectory\"/\"existingTables\": \"$mode\", \"parallelism\": 4, \"consistency\": \"ReadCommitted\", \"outputDirectory\"/" \
      "out/job-$v.json" > "out/job-$v-$mode.json"
    cli "out/job-$v-$mode.json" --confirm-recreate | grep -E '^\[Error\]|not applied' || true
    sql < tests/integration/verify.sql || failed=1
  done

  echo "--- a failed table is rolled back and keeps its data and foreign keys"
  mssql -d sql2pg_it -Q "SET QUOTED_IDENTIFIER ON; UPDATE sales.Orders SET Note = 'a' + CHAR(0) WHERE OrderId = 1000"
  status=0
  cli "out/job-$v-Recreate.json" --confirm-recreate >"out/failure-$v.log" || status=$?
  [[ $status == 1 ]] || { echo "expected exit code 1, got $status"; failed=1; }
  grep -q 'contains a NUL character' "out/failure-$v.log" || { echo "missing NUL error"; failed=1; }
  sql < tests/integration/verify.sql || failed=1
  mssql -d sql2pg_it -Q "SET QUOTED_IDENTIFIER ON; UPDATE sales.Orders SET Note = 'x' WHERE OrderId = 1000"
done

[[ $failed == 0 ]] && echo "ALL CHECKS PASSED" || { echo "CHECKS FAILED"; exit 1; }
