#!/usr/bin/env bash
# Build availability group AG1 (sql1 primary, sql2 sync, sql3 async) with certificate endpoints.
set -euo pipefail
cd "$(dirname "$0")"
set -a; source .env; set +a
nodes=(sql1 sql2 sql3)
mkdir -p out

for n in "${nodes[@]}"; do
  until ./q.sh "$n" "SELECT 1" >/dev/null 2>&1; do sleep 3; done
  ./q.sh "$n" <<SQL
CREATE MASTER KEY ENCRYPTION BY PASSWORD = '${MSSQL_SA_PASSWORD}';
CREATE CERTIFICATE ${n}_cert WITH SUBJECT = '${n} HADR endpoint', EXPIRY_DATE = '2036-01-01';
BACKUP CERTIFICATE ${n}_cert TO FILE = '/var/opt/mssql/data/${n}_cert.cer';
CREATE ENDPOINT Hadr_endpoint
    STATE = STARTED
    AS TCP (LISTENER_PORT = 5022)
    FOR DATABASE_MIRRORING (ROLE = ALL,
        AUTHENTICATION = CERTIFICATE ${n}_cert,
        ENCRYPTION = DISABLED);   -- LAB ONLY: encrypted endpoints crash SQL Server under
                                  -- Apple Silicon emulation ("EVP PKEY generate failed").
SQL
  docker cp "sqlag-${n}:/var/opt/mssql/data/${n}_cert.cer" "out/${n}_cert.cer"
done

# Every node trusts the certificates of the two other nodes.
for n in "${nodes[@]}"; do
  for peer in "${nodes[@]}"; do
    [[ "$n" == "$peer" ]] && continue
    docker cp "out/${peer}_cert.cer" "sqlag-${n}:/var/opt/mssql/data/${peer}_cert.cer"
    docker exec -u root "sqlag-${n}" chown mssql "/var/opt/mssql/data/${peer}_cert.cer"
    ./q.sh "$n" <<SQL
CREATE LOGIN ${peer}_login WITH PASSWORD = '${MSSQL_SA_PASSWORD}';
CREATE USER ${peer}_user FOR LOGIN ${peer}_login;
CREATE CERTIFICATE ${peer}_cert AUTHORIZATION ${peer}_user FROM FILE = '/var/opt/mssql/data/${peer}_cert.cer';
GRANT CONNECT ON ENDPOINT::Hadr_endpoint TO ${peer}_login;
SQL
  done
done

./q.sh sql1 <<'SQL'
CREATE DATABASE SalesDB;
GO
ALTER DATABASE SalesDB SET RECOVERY FULL;
GO
CREATE TABLE SalesDB.dbo.orders (
    order_id   int IDENTITY PRIMARY KEY,
    customer   nvarchar(50) NOT NULL,
    amount     decimal(10,2) NOT NULL,
    created_at datetime2 NOT NULL DEFAULT SYSUTCDATETIME()
);
INSERT INTO SalesDB.dbo.orders (customer, amount) VALUES (N'Aysel', 120), (N'Murad', 75.5), (N'Nigar', 310);
BACKUP DATABASE SalesDB TO DISK = '/var/opt/mssql/data/SalesDB.bak' WITH INIT;
GO
CREATE AVAILABILITY GROUP AG1
    WITH (CLUSTER_TYPE = NONE)
    FOR DATABASE SalesDB
    REPLICA ON
        N'sql1' WITH (ENDPOINT_URL = N'tcp://sql1:5022', AVAILABILITY_MODE = SYNCHRONOUS_COMMIT,
            FAILOVER_MODE = MANUAL, SEEDING_MODE = AUTOMATIC, SECONDARY_ROLE (ALLOW_CONNECTIONS = ALL)),
        N'sql2' WITH (ENDPOINT_URL = N'tcp://sql2:5022', AVAILABILITY_MODE = SYNCHRONOUS_COMMIT,
            FAILOVER_MODE = MANUAL, SEEDING_MODE = AUTOMATIC, SECONDARY_ROLE (ALLOW_CONNECTIONS = ALL)),
        N'sql3' WITH (ENDPOINT_URL = N'tcp://sql3:5022', AVAILABILITY_MODE = ASYNCHRONOUS_COMMIT,
            FAILOVER_MODE = MANUAL, SEEDING_MODE = AUTOMATIC, SECONDARY_ROLE (ALLOW_CONNECTIONS = ALL));
SQL

for n in sql2 sql3; do
  ./q.sh "$n" "ALTER AVAILABILITY GROUP AG1 JOIN WITH (CLUSTER_TYPE = NONE); ALTER AVAILABILITY GROUP AG1 GRANT CREATE ANY DATABASE;"
done
echo "AG1 created. Check with: ./q.sh sql1 < ../scripts/tsql/ag-health.sql"
