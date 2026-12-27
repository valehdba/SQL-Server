# SQL Server və Always On: troubleshooting bələdçisi

Ən tez-tez rast gəlinən problemlər: simptom → diaqnoz → həll → yoxlama.

- Terminal şəkilləri Docker lab-da (SQL Server 2025, Linux) **real işlədilmiş** ssenarilərin çıxışıdır. Hər birini özünüz təkrarlaya bilərsiniz: [lab/README.md](../lab/README.md).
- "📘 Lab-da test edilməyib" işarəli bölmələr Windows-a xasdır.
- Always On sinxronizasiya problemləri ayrıca, detallı sənəddədir: [03-alwayson-sinxronizasiya-problemleri.md](03-alwayson-sinxronizasiya-problemleri.md).

## Mündəricat

| # | Problem | Xəta |
|---|---|---|
| [T00](#t00) | İlk 5 dəqiqə: ümumi yanaşma | |
| [T10](#t10) | Serverə qoşulmaq olmur | 26, 40, 53, 10060 |
| [T01](#t01) | Login failed | 18456 |
| [T02](#t02) | Failover-dən sonra tətbiq qoşulmur (orphaned user) | 4060, 18456 |
| [T03](#t03) | Transaction log dolub | 9002 |
| [T07](#t07) | Data faylı / disk dolub | 1105 |
| [T04](#t04) | Bloklanma ("sistem donub") | |
| [T05](#t05) | Deadlock | 1205 |
| [T08](#t08) | Yüksək CPU / yavaş sorğu | |
| [T09](#t09) | Gündəlik sağlamlıq yoxlaması: wait, yaddaş, tempdb, backup | |
| [T06](#t06) | Page korrupsiyası | 824 |
| [T11](#t11) | SQL Server servisi start olmur | |
| [T12](#t12) | Always On və klaster problemləri | 976, 3906, 19471, 41131 |

> [!CAUTION]
> Production-da: `KILL`, `RESTORE`, `ALTER DATABASE` etməzdən əvvəl backup-ın olduğunu yoxlayın və dəyişikliyi qeyd edin. `REPAIR_ALLOW_DATA_LOSS` **son çarədir**.

---

<a id="t00"></a>
## T00. İlk 5 dəqiqə

![Metod](../images/troubleshooting/00-metod.svg)

```sql
-- 1) Error log-da son xətalar
EXEC sys.xp_readerrorlog 0, 1, N'Error';
-- 2) Bazaların vəziyyəti
SELECT name, state_desc, recovery_model_desc, log_reuse_wait_desc FROM sys.databases;
-- 3) İndi nə işləyir və nəyi gözləyir
SELECT session_id, status, command, wait_type, wait_time, blocking_session_id, cpu_time
FROM sys.dm_exec_requests WHERE session_id > 50;
-- 4) Disk yeri
SELECT DISTINCT v.volume_mount_point, v.available_bytes / 1073741824 AS free_gb
FROM sys.master_files f CROSS APPLY sys.dm_os_volume_stats(f.database_id, f.file_id) v;
-- 5) AG varsa: scripts/tsql/ag-health.sql
```

```mermaid
flowchart TD
    A[Problem] --> B{Qoşulmaq olur?}
    B -- xeyr --> C{Hansı mesaj?}
    C -- şəbəkə --> T10
    C -- Login failed --> T01[T01 / T02]
    B -- bəli --> D{Simptom?}
    D -- yazmaq olmur --> E[T03 / T07 / T12]
    D -- donur --> T04
    D -- yavaş --> T08
    D -- xəta 1205 --> T05
    D -- xəta 824 --> T06
```

---

<a id="t10"></a>
## T10. Serverə qoşulmaq olmur 📘 Lab-da test edilməyib

**Simptom:** `A network-related or instance-specific error... (provider: Named Pipes / TCP, error: 26 / 40 / 53 / 10060)`

| Addım | Yoxlama | Həll |
|---|---|---|
| 1. Server əlçatandır? | `Test-NetConnection SQL1 -Port 1433` | DNS / şəbəkə |
| 2. Servis işləyir? | `Get-Service MSSQLSERVER` | `Start-Service MSSQLSERVER`, işləmirsə [T11](#t11) |
| 3. TCP aktivdir? | Configuration Manager → Protocols → TCP/IP | Enable + servis restart |
| 4. Hansı portu dinləyir? | error log: `Server is listening on` | Connection string-də port göstərin |
| 5. Firewall | `Get-NetFirewallRule -DisplayName 'SQL*'` | TCP 1433 (named instance: UDP 1434 + port) |
| 6. Certificate xətası | `certificate chain was issued by an authority that is not trusted` | Düzgün sertifikat; lab-da `TrustServerCertificate=True` |

```sql
EXEC sys.xp_readerrorlog 0, 1, N'Server is listening on';
SELECT local_net_address, local_tcp_port, net_transport FROM sys.dm_exec_connections WHERE session_id = @@SPID;
```

Listener-ə qoşulmursa: `Get-ClusterGroup`, `Resolve-DnsName AG1-LSN`, multi-subnet üçün `MultiSubnetFailover=True`.

---

<a id="t01"></a>
## T01. Login failed (18456)

**Simptom:** klient yalnız `Login failed for user 'x'` görür. Əsl səbəb error log-dadır.

![T01 problem](../images/troubleshooting/t01-login-18456-a.svg)

**Diaqnoz:**

```sql
EXEC sys.xp_readerrorlog 0, 1, N'Login failed';
EXEC sys.xp_readerrorlog 0, 1, N'18456';      -- State nömrəsi
```

| State | Səbəb |
|---|---|
| 5 | Belə login yoxdur |
| 7 | Login disabled və parol səhv |
| 8 | Parol səhvdir |
| 38 / 40 | Göstərilən / default baza açılmır |
| 58 | SQL authentication söndürülüb (yalnız Windows auth) |

![T01 həll](../images/troubleshooting/t01-login-18456-b.svg)

**Həll:**

```sql
ALTER LOGIN report_user ENABLE;                                   -- disabled
ALTER LOGIN report_user WITH PASSWORD = '<yeni>' UNLOCK;          -- bloklanıb / parol
ALTER LOGIN report_user WITH DEFAULT_DATABASE = master;           -- default baza yoxdur
```

---

<a id="t02"></a>
## T02. Failover-dən sonra tətbiq qoşulmur (orphaned user)

**Simptom:** primary-də hər şey işləyir, failover-dən sonra `Cannot open database "SalesDB" requested by the login`.

**Səbəb:** baza user-i login-ə **ad ilə yox, SID ilə** bağlıdır. SQL login hər serverdə ayrıca yaradılanda SID fərqli olur.

![T02 problem](../images/troubleshooting/t02-orphaned-user-a.svg)

**Diaqnoz** (hər replikada):

```sql
SELECT dp.name AS orphaned_user
FROM SalesDB.sys.database_principals dp
LEFT JOIN sys.server_principals sp ON sp.sid = dp.sid
WHERE dp.type = 'S' AND dp.authentication_type = 1 AND sp.sid IS NULL;
```

![T02 həll](../images/troubleshooting/t02-orphaned-user-b.svg)

**Həll:** secondary-də login-i primary-dəki SID ilə yenidən yaradın:

```sql
DROP LOGIN app_user;
CREATE LOGIN app_user WITH PASSWORD = '<parol>', SID = 0x<primary-dəki SID>;
```

- `ALTER USER app_user WITH LOGIN = app_user;` yalnız primary-də (baza yazıla biləndə) işləyir və digər replikalardakı SID fərqini həll etmir. AG-də **SID-i bərabərləşdirmək** düzgün yoldur.
- **Rollback:** `DROP`-dan əvvəl login-in server rol və icazələrini skriptləyin.
- Alternativ: contained database user (login ümumiyyətlə lazım olmur).

---

<a id="t03"></a>
## T03. Transaction log dolub (9002)

**Simptom:** yazma əməliyyatları `The transaction log for database '...' is full due to '...'` ilə dayanır.

![T03 problem](../images/troubleshooting/t03-log-full-a.svg)

**Diaqnoz:** `log_reuse_wait_desc` səbəbi deyir:

```sql
SELECT name, recovery_model_desc, log_reuse_wait_desc FROM sys.databases;
DBCC SQLPERF (LOGSPACE);
```

| log_reuse_wait_desc | Mənası | Həll |
|---|---|---|
| `LOG_BACKUP` | FULL recovery, log backup alınmır | `BACKUP LOG` + job qurun |
| `ACTIVE_TRANSACTION` | Uzun açıq tranzaksiya | `DBCC OPENTRAN;` → tətbiqlə razılaşıb commit/`KILL` |
| `AVAILABILITY_REPLICA` | Replika log-u qəbul etmir / redo etmir | [S04](03-alwayson-sinxronizasiya-problemleri.md#s04) |
| `REPLICATION` | Replication/CDC geridə qalıb | Log reader job-u yoxlayın |
| `NOTHING` | Problem yoxdur | |

![T03 həll](../images/troubleshooting/t03-log-full-b.svg)

**Həll:**

```sql
BACKUP LOG LogDemo TO DISK = N'D:\SQLBackup\LogDemo.trn' WITH CHECKSUM, COMPRESSION;
-- Disk boşdursa limiti artırın və ya ikinci log faylı əlavə edin
ALTER DATABASE LogDemo MODIFY FILE (NAME = LogDemo_log, MAXSIZE = 20GB);
```

> [!CAUTION]
> `ALTER DATABASE ... SET RECOVERY SIMPLE` log backup zəncirini qırır, AG bazasında isə ümumiyyətlə icazə verilmir. `BACKUP LOG ... TO DISK = 'NUL'` də zənciri faydasız edir.

---

<a id="t07"></a>
## T07. Data faylı və ya disk dolub (1105)

![T07 problem](../images/troubleshooting/t07-data-file-full-a.svg)

**Diaqnoz:**

```sql
USE SalesDB;
SELECT f.name, f.size / 128 AS size_mb, FILEPROPERTY(f.name, 'SpaceUsed') / 128 AS used_mb,
       f.max_size / 128 AS max_mb, v.available_bytes / 1073741824 AS disk_free_gb
FROM sys.database_files f CROSS APPLY sys.dm_os_volume_stats(DB_ID(), f.file_id) v;
```

![T07 həll](../images/troubleshooting/t07-data-file-full-b.svg)

**Həll:**

```sql
ALTER DATABASE FullDemo MODIFY FILE (NAME = FullDemo, MAXSIZE = 256MB);
-- disk doludursa, başqa volume-da fayl
ALTER DATABASE FullDemo ADD FILE (NAME = FullDemo_2, FILENAME = N'E:\SQLData\FullDemo_2.ndf', SIZE = 1GB);
```

> AG-də `ADD FILE` yolu **bütün replikalarda** mövcud olmalıdır, yoxsa secondary dayanır: [S05](03-alwayson-sinxronizasiya-problemleri.md#s05).

`DBCC SHRINKFILE`-ı adi həll kimi işlətməyin: indeksləri fraqmentləşdirir.

---

<a id="t04"></a>
## T04. Bloklanma ("sistem donub")

**Simptom:** sorğular asılı qalır, CPU isə aşağıdır. `wait_type` = `LCK_M_*`.

![T04 problem](../images/troubleshooting/t04-blocking-a.svg)

**Diaqnoz:** zəncirin **başındakı** sessiyanı tapın ([blocking.sql](../scripts/tsql/diag/blocking.sql)). Başdakı sessiya çox vaxt `sleeping` + `open_transaction_count > 0` olur: tətbiq tranzaksiyanı açıb commit etməyib.

![T04 həll](../images/troubleshooting/t04-blocking-b.svg)

**Həll:**

```sql
KILL 63;                        -- head blocker; tranzaksiyası rollback olur
KILL 63 WITH STATUSONLY;        -- rollback gedişatı
```

> `KILL`-dən sonra böyük tranzaksiyanın rollback-i uzun çəkə bilər. Bu zaman servisi restart **etməyin**, rollback startup-da davam edəcək.

**Qarşısını almaq:** qısa tranzaksiyalar, düzgün indeks, oxu-yazı konflikti üçün `READ_COMMITTED_SNAPSHOT` (əvvəlcə tətbiqlə test edin).

---

<a id="t05"></a>
## T05. Deadlock (1205)

**Simptom:** `Transaction (Process ID ..) was deadlocked ... chosen as the deadlock victim`.

![T05 problem](../images/troubleshooting/t05-deadlock-a.svg)

**Diaqnoz:** `system_health` sessiyası deadlock qrafını avtomatik yazır:

```sql
-- XML qrafları; SSMS-də .xdl kimi saxlayıb açsanız şəkil kimi görünür
SELECT CAST(event_data AS xml) AS deadlock_xml
FROM sys.fn_xe_file_target_read_file('system_health*.xel', NULL, NULL, NULL)
WHERE object_name = 'xml_deadlock_report';
```

Təzə deadlock faylda bir az gec görünə bilər; dərhal baxmaq üçün `ring_buffer` istifadə edin ([t05 skripti](../lab/scenarios/t05-deadlock.sh)).

![T05 həll](../images/troubleshooting/t05-deadlock-b.svg)

**Həll:**

1. Cədvəllərə **hər yerdə eyni ardıcıllıqla** müraciət.
2. Tətbiqdə 1205 üçün retry.
3. Qrafdakı resurslara uyğun indeks (az sətir kilidlənsin).
4. Tranzaksiyanı qısaldın.

---

<a id="t08"></a>
## T08. Yüksək CPU / yavaş sorğu

![T08 problem](../images/troubleshooting/t08-slow-query-a.svg)

**Diaqnoz:**

1. CPU-nu SQL Server yeyir? (Task Manager / `sys.dm_os_ring_buffers`)
2. Ən bahalı sorğular: [top-cpu.sql](../scripts/tsql/diag/top-cpu.sql)
3. Çatışmayan indeks təklifləri: `sys.dm_db_missing_index_details`
4. Sorğu "dünən sürətli idi"sə: Query Store → **Regressed Queries** (statistika / parameter sniffing)

![T08 həll](../images/troubleshooting/t08-slow-query-b.svg)

**Həll:**

```sql
CREATE INDEX ix_sales_customer ON dbo.sales (customer_id) INCLUDE (amount);  -- rollback: DROP INDEX
UPDATE STATISTICS dbo.sales WITH FULLSCAN;
-- Query Store-da köhnə yaxşı planı məcbur etmək
EXEC sys.sp_query_store_force_plan @query_id = 1, @plan_id = 1;              -- rollback: sp_query_store_unforce_plan
```

Lab nəticəsi: eyni sorğu üçün `logical reads` **8787 → 3–4**.

> Missing index DMV təklifdir, hökm deyil: oxşar indeksləri birləşdirin, yazma xərcini nəzərə alın. Production-da `WITH (ONLINE = ON)` (Enterprise).

---

<a id="t09"></a>
## T09. Gündəlik sağlamlıq yoxlaması

![T09](../images/troubleshooting/t09-health-check-a.svg)

| Sahə | Nəyə baxmalı |
|---|---|
| Wait-lər | `PAGEIOLATCH_*` disk/indeks · `WRITELOG` log diski · `LCK_*` bloklanma · `CXPACKET/CXCONSUMER` paralellik · `SOS_SCHEDULER_YIELD` CPU · `RESOURCE_SEMAPHORE` memory grant · `HADR_SYNC_COMMIT` sync replika |
| Yaddaş | `max server memory` default (2147483647) qalmasın: OS-ə ən azı 4 GB və ya ~10% saxlayın |
| Paralellik | `cost threshold for parallelism` default 5 azdır, 50-dən başlayın; `MAXDOP` adətən ≤ 8 |
| tempdb | Bərabər ölçülü bir neçə data faylı; `version_store` böyüyürsə uzun tranzaksiya var |
| Backup | FULL recovery bazada `last_log` NULL = mütləq [T03](#t03) olacaq. AG-də backup tarixçəsi onu alan replikanın `msdb`-sindədir |

```sql
EXEC sys.sp_configure 'show advanced options', 1; RECONFIGURE;
EXEC sys.sp_configure 'max server memory (MB)', 12288; RECONFIGURE;   -- rollback: köhnə dəyəri qeyd edin
```

---

<a id="t06"></a>
## T06. Page korrupsiyası (824)

**Simptom:** `SQL Server detected a logical consistency-based I/O error: incorrect checksum ... page (1:344)`

> [!WARNING]
> Lab ssenarisi səhifəni qəsdən `DBCC WRITEPAGE` ilə korlayır. Bu əmri **heç vaxt** real serverdə işlətməyin.

![T06 problem](../images/troubleshooting/t06-corruption-a.svg)

**Diaqnoz:**

```sql
SELECT * FROM msdb.dbo.suspect_pages;
DBCC CHECKDB ('CorruptDemo') WITH NO_INFOMSGS, ALL_ERRORMSGS;
```

![T06 həll](../images/troubleshooting/t06-corruption-b.svg)

**Həll (data itkisiz page restore):**

```sql
RESTORE DATABASE CorruptDemo PAGE = '1:344' FROM DISK = N'...full.bak' WITH NORECOVERY;
-- full backup-dan sonrakı bütün log backup-ları NORECOVERY ilə
BACKUP LOG CorruptDemo TO DISK = N'...tail.trn';
RESTORE LOG CorruptDemo FROM DISK = N'...tail.trn' WITH RECOVERY;
```

- AG-də bəzi korlanmış səhifələr avtomatik partnyordan bərpa olunur: `sys.dm_hadr_auto_page_repair`.
- Online page restore Enterprise/Developer-dədir; digər editionlarda baza offline olur.
- `REPAIR_ALLOW_DATA_LOSS` yalnız backup yoxdursa.
- **Kök səbəbi** mütləq tapın: disk, controller, driver.

---

<a id="t11"></a>
## T11. SQL Server servisi start olmur 📘 Lab-da test edilməyib

**Əvvəlcə error log:** `...\MSSQL\Log\ERRORLOG` (mətn faylı) və Windows Event Viewer → Application.

| Log-da | Səbəb | Həll |
|---|---|---|
| Logon failure (System log) | Service hesabının parolu dəyişib | Configuration Manager-də parolu yeniləyin |
| `OS error 5(Access is denied)` | Fayla NTFS icazəsi yoxdur | Service hesabına icazə verin |
| `TDSSNIClient initialization failed` | Port tutulub / sertifikat xətası | Portu, sertifikatı yoxlayın |
| tempdb faylı yaradıla bilmir | Qovluq/disk yoxdur | Aşağıda |
| `master` açılmır | master korlanıb | `setup /ACTION=REBUILDDATABASE`, sonra master restore |

tempdb yolunu düzəltmək üçün minimal rejim:

```cmd
net start MSSQLSERVER /f /T3608
sqlcmd -S . -E -C
```

```sql
ALTER DATABASE tempdb MODIFY FILE (NAME = tempdev, FILENAME = N'D:\SQLData\tempdb.mdf');
ALTER DATABASE tempdb MODIFY FILE (NAME = templog, FILENAME = N'D:\SQLLog\templog.ldf');
```

Sonra servisi normal restart edin.

---

<a id="t12"></a>
## T12. Always On və klaster problemləri

| Simptom | Səbəb | Harada |
|---|---|---|
| `NOT SYNCHRONIZING`, `SUSPENDED` | Data movement dayanıb | [S01](03-alwayson-sinxronizasiya-problemleri.md#s01), [S05](03-alwayson-sinxronizasiya-problemleri.md#s05), [S10](03-alwayson-sinxronizasiya-problemleri.md#s10) |
| `DISCONNECTED` | Endpoint / icazə / şəbəkə | [S02](03-alwayson-sinxronizasiya-problemleri.md#s02)–[S04](03-alwayson-sinxronizasiya-problemleri.md#s04) |
| Commit-lər yavaş | Sync replika ləngidir | [S07](03-alwayson-sinxronizasiya-problemleri.md#s07) |
| Secondary köhnə data göstərir | Redo geridə qalıb | [S06](03-alwayson-sinxronizasiya-problemleri.md#s06) |
| Baza secondary-də yoxdur | Seeding / join | [S08](03-alwayson-sinxronizasiya-problemleri.md#s08), [S09](03-alwayson-sinxronizasiya-problemleri.md#s09) |
| `976`: database is participating in an AG and is currently not accessible | Secondary oxuma üçün bağlıdır və ya baza sync deyil | `ALLOW_CONNECTIONS`, listener ilə primary-yə qoşulun |
| `3906`: database is read-only | Tətbiq secondary-yə yazır | Connection string-də server adı yox, **listener** olsun |

### 📘 WSFC tərəfi (lab-da test edilməyib)

**Quorum itib** (hər iki replika `RESOLVING`, klaster servisi dayanır):

1. Əvvəlcə node-ları və witness-i qaytarmağa çalışın.
2. Mümkün deyilsə, **ən yeni datası olan** node-da:

```powershell
Stop-ClusterNode -Name SQL2
Start-ClusterNode -Name SQL2 -ForceQuorum
```

```sql
ALTER AVAILABILITY GROUP AG1 FORCE_FAILOVER_ALLOW_DATA_LOSS;   -- data itkisi mümkündür
```

**Gözlənilməz failover / lease timeout:** error log-da `lease` sözünü, klaster logunda həmin vaxtı axtarın. Tipik səbəblər: CPU 100%, yaddaş paging, VM snapshot/backup zamanı "donma", disk ləngiməsi.

```powershell
Get-ClusterLog -Destination C:\Temp -TimeSpan 60 -UseLocalTime
```

```sql
SELECT ag.name, ag.failure_condition_level, ag.health_check_timeout FROM sys.availability_groups ag;
```

**Avtomatik failover olmur:**

```sql
SELECT ar.replica_server_name, cs.database_name, cs.is_failover_ready
FROM sys.dm_hadr_database_replica_cluster_states cs
JOIN sys.availability_replicas ar ON ar.replica_id = cs.replica_id;
```

Yoxlayın: replika `SYNCHRONOUS_COMMIT` + `AUTOMATIC`, `is_failover_ready = 1`, `FailoverThreshold` dolmayıb, quorum sağlamdır.

Listener (`19471`) və `41131` xətaları: [quruluş sənədi, bölmə 13](01-alwayson-virtualbox-qurulus.md#13-quraşdırma-zamanı-tez-tez-çıxan-xətalar).
