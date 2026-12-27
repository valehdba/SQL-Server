# Always On sinxronizasiya problemləri: real nümunələr və həllər

10 ssenari. Hər biri Docker lab-da (SQL Server 2025, 3 replika) **real yaradılıb, diaqnoz qoyulub və həll edilib**. Şəkillər həmin icranın çıxışıdır, tam mətn: [lab/results/](../lab/results/).

```bash
cd lab && docker compose up -d && ./setup-ag.sh
./scenarios/s05-missing-path.sh     # istənilən ssenarini tək işlədin
```

> [!NOTE]
> Lab `CLUSTER_TYPE = NONE` istifadə edir (WSFC yoxdur). S01–S09-dakı T-SQL Windows/WSFC AG-də də eynidir; fərq yalnız endpoint login-indədir (lab: `sql1_login`, domain mühitində: `CORP\svc_sql`). Failover (S10) WSFC-də fərqlidir, orada qeyd olunub.

## Mündəricat

| # | Simptom | Əsas göstərici |
|---|---|---|
| [S01](#s01) | Data movement əl ilə dayandırılıb | `SUSPEND_FROM_USER` |
| [S02](#s02) | Endpoint dayanıb | `DISCONNECTED`, 10061 |
| [S03](#s03) | Endpoint icazəsi yoxdur | handshake failed, `CONNECT permission` |
| [S04](#s04) | Replika əlçatmaz, primary-də log dolur | 9002, `AVAILABILITY_REPLICA` |
| [S05](#s05) | Secondary faylı yarada bilmir | `SUSPEND_FROM_REDO`, 5123 |
| [S06](#s06) | Redo bloklanıb | `DB STARTUP` `LCK_M_SCH_M` |
| [S07](#s07) | Commit-lər gözləyir / rədd edilir | `HADR_SYNC_COMMIT`, 988 |
| [S08](#s08) | Yeni baza secondary-yə gəlmir | seeding `FAILED` |
| [S09](#s09) | Əl ilə join alınmır | 1412 |
| [S10](#s10) | Failover-dən sonra `SUSPENDED` | `SUSPEND_FROM_PARTNER` |

---

## Əsaslar

### Data necə axır

![Data axını](../images/sync/00-data-axini.svg)

| Vəziyyət | Mənası | Normaldır? |
|---|---|---|
| `SYNCHRONIZED` | Sync replika tam bərabərdir | ✅ sync replikada |
| `SYNCHRONIZING` | Log axır, tam bərabərlik zəmanəti yoxdur | ✅ async replikada · ⚠️ sync replikada |
| `NOT SYNCHRONIZING` | Data getmir | ❌ |
| `REVERTING` / `INITIALIZING` | Failover və ya join-dan sonra bərpa | ⚠️ müvəqqəti |

| Növbə | Nəyi göstərir |
|---|---|
| `log_send_queue_size` (KB) | Hələ göndərilməmiş log → **data itkisi riski (RPO)** |
| `redo_queue_size` (KB) | Göndərilib, hələ tətbiq edilməmiş → **failover müddəti (RTO)** və köhnə oxu |

### Haradan başlamalı

![Qərar ağacı](../images/sync/00-qerar-agaci.svg)

**1. Ümumi mənzərə** (primary-də): [ag-health.sql](../scripts/tsql/ag-health.sql)

**2. Bağlantı xətası:**

```sql
SELECT ar.replica_server_name, s.connected_state_desc,
       s.last_connect_error_number, s.last_connect_error_description, s.last_connect_error_timestamp
FROM sys.dm_hadr_availability_replica_states s
JOIN sys.availability_replicas ar ON ar.replica_id = s.replica_id;
```

**3. Gecikmə təxmini:**

```sql
SELECT ar.replica_server_name, DB_NAME(d.database_id) AS db,
       d.log_send_queue_size AS send_kb,
       d.log_send_queue_size / NULLIF(d.log_send_rate, 0) AS est_send_seconds,
       d.redo_queue_size AS redo_kb,
       d.redo_queue_size / NULLIF(d.redo_rate, 0) AS est_redo_seconds,
       d.secondary_lag_seconds, d.last_commit_time
FROM sys.dm_hadr_database_replica_states d
JOIN sys.availability_replicas ar ON ar.replica_id = d.replica_id;
```

**4. Problemli replikanın öz error log-u.** Səbəb çox vaxt primary-də yox, **secondary-də** yazılır.

```sql
EXEC sys.xp_readerrorlog 0, 1, N'Always On';
EXEC sys.xp_readerrorlog 0, 1, N'Database Mirroring';
```

---

<a id="s01"></a>
## S01. Data movement əl ilə dayandırılıb

**Real həyatda:** kimsə maintenance zamanı `SUSPEND` edib və `RESUME` etməyi unudub.

**Simptom:** replika `CONNECTED`, baza `NOT SYNCHRONIZING`, `suspend_reason = SUSPEND_FROM_USER`.

![S01 problem](../images/sync/s01-suspended-a.svg)

**Həll** (dayandırılan replikada):

```sql
ALTER DATABASE SalesDB SET HADR RESUME;
```

![S01 həll](../images/sync/s01-suspended-b.svg)

> Suspend müddətində primary-nin log-u kəsilmir və böyüyür. Uzun saxlamayın ([S04](#s04)).

---

<a id="s02"></a>
## S02. Endpoint dayanıb

**Real həyatda:** restartdan sonra endpoint start olmayıb, kimsə `STOP` edib, port tutulub, firewall qaydası dəyişib.

**Simptom:** `DISCONNECTED`; primary-də `last_connect_error_number = 10061` (bağlantı rədd edilib).

![S02 problem](../images/sync/s02-endpoint-stopped-a.svg)

**Diaqnoz** (problemli replikada):

```sql
SELECT e.name, e.state_desc, t.port
FROM sys.database_mirroring_endpoints e
JOIN sys.tcp_endpoints t ON t.endpoint_id = e.endpoint_id;
```

```powershell
Test-NetConnection SQL2 -Port 5022     # Windows: firewall yoxlaması
```

**Həll:**

```sql
ALTER ENDPOINT Hadr_endpoint STATE = STARTED;
```

![S02 həll](../images/sync/s02-endpoint-stopped-b.svg)

---

<a id="s03"></a>
## S03. Endpoint-ə CONNECT icazəsi yoxdur

**Real həyatda:** service hesabı dəyişdirilib, amma yeni hesaba `GRANT CONNECT` verilməyib; sertifikat login-i silinib.

**Simptom:** `DISCONNECTED`. Endpoint işləyir, port açıqdır. Error log: `Connection handshake failed. The login '...' does not have CONNECT permission on the endpoint`.

![S03 problem](../images/sync/s03-endpoint-permission-a.svg)

**Həll:**

```sql
GRANT CONNECT ON ENDPOINT::Hadr_endpoint TO sql1_login;      -- domain mühitində: [CORP\svc_sql]
```

![S03 həll](../images/sync/s03-endpoint-permission-b.svg)

Oxşar xətalar:

| Error log mesajı | Həll |
|---|---|
| `certificate ... expired` | Yeni sertifikat yaradıb partnyorlara köçürün (`sys.certificates.expiry_date`-i monitorinq edin) |
| Authentication method uyğun deyil | Hər iki endpoint eyni `AUTHENTICATION` olmalıdır |
| Encryption alqoritmi uyğun deyil | Eyni `ENCRYPTION ... ALGORITHM` |

---

<a id="s04"></a>
## S04. Replika əlçatmaz, primary-də log dolur

**Real həyatda:** DR saytla əlaqə kəsilib, secondary server söndürülüb və bir neçə gün fərq edilməyib. Nəticədə **production primary dayanır**.

**Simptom:** bir replika `DISCONNECTED`, primary-də log böyüyür və sonda `9002`.

![S04 problem](../images/sync/s04-network-log-growth-a.svg)

**Diqqət:** `log_reuse_wait_desc` əvvəlcə `LOG_BACKUP` göstərə bilər. Log backup alın və **yenidən baxın**: əsl bloklayan `AVAILABILITY_REPLICA`-dır.

**Həll, üstünlük sırası ilə:**

1. **Replikanı qaytarın** (şəbəkə, servis). Növbə özü boşalacaq, sonra `BACKUP LOG`.
2. Qayıtmayacaqsa, log-a yer verin: `MODIFY FILE ... MAXSIZE` və ya ikinci log faylı.
3. Yenə mümkün deyilsə, replikanı (və ya bazanı) AG-dən çıxarın:

```sql
ALTER AVAILABILITY GROUP AG1 REMOVE REPLICA ON N'sql3';
```

> [!CAUTION]
> 3-cü addımdan sonra həmin replika **yenidən seed edilməlidir** (rollback: `ADD REPLICA` + seeding). Terabaytlıq bazada bu saatlar çəkir.

![S04 həll](../images/sync/s04-network-log-growth-b.svg)

**Qarşısını almaq:** `connected_state_desc <> 'CONNECTED'` və log istifadəsi > 70% üçün alert.

---

<a id="s05"></a>
## S05. Secondary faylı yarada bilmir (redo dayanır)

**Real həyatda:** primary-də `ADD FILE` edilib, secondary-də isə həmin disk/qovluq yoxdur, dolu və ya icazəsizdir.

**Simptom:** replika `CONNECTED`, baza `NOT SYNCHRONIZING`, `SUSPEND_FROM_REDO`. Secondary error log: `5123 ... operating system error 5(Access is denied.)` (Windows-da qovluq yoxdursa `OS error 3`).

![S05 problem](../images/sync/s05-missing-path-a.svg)

**Həll:**

1. Secondary-də səbəbi aradan qaldırın: eyni yolu yaradın, SQL service hesabına icazə verin, disk yeri açın.
2. `RESUME`:

```sql
ALTER DATABASE SalesDB SET HADR RESUME;
```

![S05 həll](../images/sync/s05-missing-path-b.svg)

Resume-dan sonra yenə suspend olursa, secondary instance-ı restart edin və ya bazanı yenidən seed edin ([S09](#s09)).

**Qarşısını almaq:** bütün replikalarda eyni disk hərfləri və qovluq strukturu.

---

<a id="s06"></a>
## S06. Redo bloklanıb: secondary köhnə data göstərir

**Real həyatda:** readable secondary-də ağır hesabat işləyir, primary-də `ALTER TABLE` / index rebuild edilir. Redo thread schema lock gözləyir.

**Simptom:** hər şey `CONNECTED`, amma `redo_queue_size` durmadan böyüyür.

![S06 problem](../images/sync/s06-redo-blocked-a.svg)

**Diaqnoz** (secondary-də):

```sql
SELECT session_id, command, wait_type, wait_time, blocking_session_id
FROM sys.dm_exec_requests
WHERE command IN ('DB STARTUP', 'PARALLEL REDO TASK', 'PARALLEL REDO HELP')
  AND blocking_session_id <> 0;
```

**Həll:** bloklayan sorğunu dayandırın:

```sql
KILL 69;   -- yuxarıdakı blocking_session_id
```

![S06 həll](../images/sync/s06-redo-blocked-b.svg)

**Redo yavaşdır, amma bloklanmayıbsa:** secondary-nin disk və CPU-sunu yoxlayın (zəif DR hardware), böyük batch əməliyyatlarını hissələrə bölün.

**Qarşısını almaq:** ağır hesabatlar və DDL/maintenance eyni vaxta düşməsin.

---

<a id="s07"></a>
## S07. Commit-lər gözləyir və ya rədd edilir

**Real həyatda:** sync secondary "donub" (VM snapshot, disk problemi). Tətbiq "baza yavaşladı" deyir.

**Simptom A (default):** commit-lər `HADR_SYNC_COMMIT`-də gözləyir. `session_timeout` (default 10 san) keçəndən sonra primary replikanı ayırıb davam edir. Lab-da tək insert **~9 saniyə** çəkdi.

**Simptom B (`REQUIRED_SYNCHRONIZED_SECONDARIES_TO_COMMIT = 1`):** data itkisinə qarşı bu ayar varsa, sync replika yoxdursa yazmaq **qadağandır**: `Msg 988 ... lacks a quorum`.

![S07 problem](../images/sync/s07-sync-commit-a.svg)

**Diaqnoz:**

```sql
SELECT wait_type, waiting_tasks_count, wait_time_ms / NULLIF(waiting_tasks_count, 0) AS avg_ms
FROM sys.dm_os_wait_stats WHERE wait_type = 'HADR_SYNC_COMMIT';

SELECT name, required_synchronized_secondaries_to_commit FROM sys.availability_groups;
SELECT replica_server_name, availability_mode_desc, session_timeout FROM sys.availability_replicas;
```

**Həll:**

1. Secondary-ni sağaldın (əsas yol).
2. Təcili hallarda tələbi azaldın:

```sql
ALTER AVAILABILITY GROUP AG1 SET (REQUIRED_SYNCHRONIZED_SECONDARIES_TO_COMMIT = 0);
```

3. Uzunmüddətli problemdə replikanı async edin:

```sql
ALTER AVAILABILITY GROUP AG1 MODIFY REPLICA ON N'sql2' WITH (AVAILABILITY_MODE = ASYNCHRONOUS_COMMIT);
-- rollback: SYNCHRONOUS_COMMIT
```

![S07 həll](../images/sync/s07-sync-commit-b.svg)

> 2 və 3 data qorumasını zəiflədir. Problem bitəndə **mütləq geri qaytarın**.

---

<a id="s08"></a>
## S08. Yeni baza secondary-yə gəlmir (automatic seeding)

**Real həyatda:** AG-yə baza əlavə edilib, bir replikada görünmür.

**Simptom:** `sys.dm_hadr_automatic_seeding` → `FAILED`.

![S08 problem](../images/sync/s08-seeding-a.svg)

| failure_state_desc | Həll |
|---|---|
| `Request Denied` / icazə | `GRANT CREATE ANY DATABASE` (lab nümunəsi) |
| Fayl yolu xətası | Qovluqları eyniləşdirin ([S05](#s05)) |
| Disk yeri | Yer açın |
| Baza artıq mövcuddur | Secondary-dəki köhnə nüsxəni **yoxlayıb** silin |

**Həll** — icazə verin, sonra seeding-i yenidən tətikləyin:

```sql
-- secondary-də
ALTER AVAILABILITY GROUP AG1 GRANT CREATE ANY DATABASE;
-- primary-də
ALTER AVAILABILITY GROUP AG1 MODIFY REPLICA ON N'sql2' WITH (SEEDING_MODE = MANUAL);
ALTER AVAILABILITY GROUP AG1 MODIFY REPLICA ON N'sql2' WITH (SEEDING_MODE = AUTOMATIC);
```

![S08 həll](../images/sync/s08-seeding-b.svg)

Gedişat: `sys.dm_hadr_physical_seeding_stats` (`transferred_size_bytes` / `database_size_bytes`).

---

<a id="s09"></a>
## S09. Əl ilə join: `1412` xətası

**Real həyatda:** böyük baza backup/restore ilə seed edilir, amma full backup-dan sonra alınmış log backup restore edilməyib.

**Simptom:** `Msg 1412 ... has not been rolled forward to a point in time that is encompassed in the local copy of the database log`.

![S09 problem](../images/sync/s09-manual-join-a.svg)

**Düzgün ardıcıllıq:**

```sql
-- primary
BACKUP DATABASE HrDB TO DISK = N'...full.bak';
BACKUP LOG HrDB TO DISK = N'...log.trn';
-- secondary (hamısı NORECOVERY)
RESTORE DATABASE HrDB FROM DISK = N'...full.bak' WITH NORECOVERY;
RESTORE LOG HrDB FROM DISK = N'...log.trn' WITH NORECOVERY;
ALTER DATABASE HrDB SET HADR AVAILABILITY GROUP = AG1;
```

![S09 həll](../images/sync/s09-manual-join-b.svg)

- Arada log backup **job** işləyibsə, onun fayllarını da ardıcıllıqla restore edin, yoxsa zəncir qırılır (`4305`). Seeding müddətində job-u müvəqqəti dayandırmaq olar (sonra aktiv etməyi unutmayın).
- Windows-da restore yolu fərqlidirsə `WITH MOVE` lazımdır, amma AG-də yolların eyni olması tövsiyə edilir.

---

<a id="s10"></a>
## S10. Failover-dən sonra bazalar `SUSPENDED`

**Simptom:** failover uğurludur, amma digər replikalarda `NOT SYNCHRONIZING`, `SUSPEND_FROM_PARTNER`.

### WSFC AG (Windows)

```sql
ALTER AVAILABILITY GROUP AG1 FAILOVER;                           -- planlı, itkisiz: yeni primary olacaq serverdə
ALTER AVAILABILITY GROUP AG1 FORCE_FAILOVER_ALLOW_DATA_LOSS;     -- yalnız fəlakətdə
```

Planlı failover-də suspend olmur. **Forced** failover-dən sonra isə olur.

### Cluster-siz AG (`CLUSTER_TYPE = NONE`, lab)

Sıra vacibdir:

| Addım | Harada | Əmr |
|---|---|---|
| 1 | köhnə primary | `SET (REQUIRED_SYNCHRONIZED_SECONDARIES_TO_COMMIT = 1)` və `SYNCHRONIZED` gözləyin |
| 2 | köhnə primary | `ALTER AVAILABILITY GROUP AG1 OFFLINE` |
| 3 | yeni primary | `ALTER AVAILABILITY GROUP AG1 FORCE_FAILOVER_ALLOW_DATA_LOSS` |
| 4 | **bütün** digər replikalar | `ALTER AVAILABILITY GROUP AG1 SET (ROLE = SECONDARY)` |
| 5 | **bütün** digər replikalar | `ALTER DATABASE <db> SET HADR RESUME` |
| 6 | yeni primary | `SET (REQUIRED_SYNCHRONIZED_SECONDARIES_TO_COMMIT = 0)` |

Lab-da 4-cü addım üçüncü replikada buraxılanda, `RESUME`-dan sonra da o, `NOT SYNCHRONIZING` qaldı. `SET (ROLE = SECONDARY)` + `RESUME` ilə düzəldi.

![S10 problem](../images/sync/s10-failover-a.svg)

![S10 həll](../images/sync/s10-failover-b.svg)

### Forced failover-dən sonra: `RESUME` etməzdən əvvəl

> [!CAUTION]
> Köhnə primary-də `RESUME` onun yeni primary-yə göndərilməmiş tranzaksiyalarını **geri alır (silir)**.

Data lazımdırsa, `RESUME`-dan **əvvəl**:

```sql
-- köhnə primary-də (Enterprise/Developer): itən sətirləri oxumaq üçün snapshot
CREATE DATABASE SalesDB_snap ON (NAME = SalesDB, FILENAME = N'D:\SQLData\SalesDB_snap.ss') AS SNAPSHOT OF SalesDB;
```

Bazanın bir neçə data faylı varsa, hər biri `ON (...)` siyahısında olmalıdır. Snapshot varkən resume alınmırsa, məlumatı köçürüb snapshot-u silin.

---

## Monitorinq: problemi tətbiqdən əvvəl görün

```sql
SELECT ar.replica_server_name, DB_NAME(d.database_id) AS db,
       d.synchronization_state_desc, d.synchronization_health_desc, d.suspend_reason_desc,
       d.log_send_queue_size, d.redo_queue_size
FROM sys.dm_hadr_database_replica_states d
JOIN sys.availability_replicas ar ON ar.replica_id = d.replica_id
WHERE d.synchronization_health_desc <> 'HEALTHY'
   OR d.log_send_queue_size > 102400      -- 100 MB
   OR d.redo_queue_size > 102400;
```

Boş nəticə = yaxşı. Bunu SQL Agent job-a qoyub primary-də hər dəqiqə işlədin. Əlavə olaraq error nömrələri `1480` (rol dəyişikliyi), `35264` (suspend), `35265` (resume), `35206` (connection timeout) üçün Agent alert qurun.

## Qısa xatırlatma

| Görürsünüz | Edirsiniz |
|---|---|
| `SUSPEND_FROM_USER` | `RESUME` |
| `SUSPEND_FROM_PARTNER` | Data itkisini düşünün → `RESUME` |
| `SUSPEND_FROM_REDO` | Secondary error log → səbəbi düzəldin → `RESUME` |
| `DISCONNECTED` | Endpoint state → icazə → port/firewall |
| `send_kb` böyüyür | Şəbəkə / secondary log diski |
| `redo_kb` böyüyür | Redo bloklanması / secondary disk, CPU |
| `HADR_SYNC_COMMIT` yüksək | Sync replikanın latency-si |
