# VirtualBox-da SQL Server Always On Availability Group: addım-addım quruluş

Bu sənədlə sıfırdan 3 virtual maşında tam bir Always On lab quracaqsınız: Active Directory, Windows Failover Cluster (WSFC), File Share Witness, iki SQL Server replikası, Listener və failover testi.

> [!IMPORTANT]
> **Host kompüter x86-64 (Intel/AMD) olmalıdır.** Apple Silicon (M1/M2/M3/M4) Mac-də VirtualBox yalnız ARM qonaq sistemlər işlədir, SQL Server-in Windows versiyası isə yalnız x64-dür. Apple Silicon-da təlim üçün [Docker lab-dan](../lab/README.md) istifadə edin (WSFC və Listener olmadan).

> [!NOTE]
> **Nə test edilib?** T-SQL tərəfi (AG, seeding, failover, problemlər) Docker lab-da SQL Server 2025 (Linux) üzərində işlədilib. VirtualBox, Windows, AD və WSFC addımları bu repoda **real Windows maşınında işlədilməyib**: PowerShell skriptləri yalnız sintaksis, `.sql` faylları `SET PARSEONLY` ilə yoxlanıb. Pəncərə şəkilləri **sxematikdir**, real ekran görüntüsü deyil. Sizdə düymə adı və ya ardıcıllıq bir az fərqlənə bilər.

## Mündəricat

0. [Yol xəritəsi və tələblər](#0-yol-xəritəsi-və-tələblər)
1. [VirtualBox və şəbəkə](#1-virtualbox-və-şəbəkə)
2. [Virtual maşınların yaradılması](#2-virtual-maşınların-yaradılması)
3. [Windows Server quraşdırılması](#3-windows-server-quraşdırılması)
4. [DC01: Active Directory və DNS](#4-dc01-active-directory-və-dns)
5. [SQL1 və SQL2: şəbəkə, domain, disk](#5-sql1-və-sql2-şəbəkə-domain-disk)
6. [SQL Server quraşdırılması](#6-sql-server-quraşdırılması)
7. [Windows Failover Cluster və Witness](#7-windows-failover-cluster-və-witness)
8. [Always On-u aktiv etmək](#8-always-on-u-aktiv-etmək)
9. [Endpoint, baza və Availability Group](#9-endpoint-baza-və-availability-group)
10. [Listener və read-only routing](#10-listener-və-read-only-routing)
11. [Failover testləri](#11-failover-testləri)
12. [Qurulduqdan sonra: login, backup, monitorinq](#12-qurulduqdan-sonra-login-backup-monitorinq)
13. [Quraşdırma zamanı tez-tez çıxan xətalar](#13-quraşdırma-zamanı-tez-tez-çıxan-xətalar)
14. [Yekun checklist](#14-yekun-checklist)

---

## 0. Yol xəritəsi və tələblər

![Yol xəritəsi](../images/setup/00-yol-xeritesi.svg)

![Topologiya](../images/setup/01-topologiya.svg)

| VM | Rol | IP | RAM | vCPU | Disk |
|---|---|---|---|---|---|
| DC01 | AD DS, DNS, File Share Witness | 192.168.56.10 | 3 GB | 2 | 50 GB |
| SQL1 | SQL Server + WSFC node | 192.168.56.11 | 6 GB | 2 | 60 GB + 40 GB (data) |
| SQL2 | SQL Server + WSFC node | 192.168.56.12 | 6 GB | 2 | 60 GB + 40 GB (data) |
| — | WSFC cluster IP | 192.168.56.20 | | | |
| — | AG Listener `AG1-LSN` | 192.168.56.21 | | | |

**Host:** minimum 16 GB RAM (onda DC01 = 2 GB, SQL = 4 GB), rahat iş üçün 32 GB; ~200 GB boş SSD.

**Yükləmələr** (rəsmi Microsoft və Oracle saytlarından):

| Nə | Qeyd |
|---|---|
| Oracle VirtualBox 7.x | + Guest Additions ISO (VirtualBox ilə gəlir) |
| Windows Server 2022 Evaluation ISO | 180 günlük pulsuz |
| SQL Server Developer edition ISO | 2022 Developer və ya 2025 Enterprise Developer. Pulsuz, **yalnız test üçün** |
| SSMS | SQL Server Management Studio, ayrıca quraşdırılır |

> SQL Server 2025 seçsəniz, `06-install-sql.ps1` xəta mesajındakı `160` qovluğu `170` olacaq. Qalan addımlar eynidir.

---

## 1. VirtualBox və şəbəkə

Hər VM-də iki şəbəkə kartı olacaq:

![Şəbəkə](../images/setup/02-sebeke.svg)

**Host-only şəbəkəni yaradın:** VirtualBox → **File → Tools → Network Manager → Host-only Networks → Create**

- IPv4 Address: `192.168.56.1`
- Network Mask: `255.255.255.0`
- **DHCP Server: söndürülü**

Adapterin adını yadda saxlayın: Linux-da `vboxnet0`, Windows-da `VirtualBox Host-Only Ethernet Adapter`.

---

## 2. Virtual maşınların yaradılması

### Variant A: skriptlə (tövsiyə olunur)

Linux, Intel Mac və ya Windows (Git Bash) host-da:

```bash
# Əvvəlcə nə edəcəyinə baxın
ISO=/path/to/WindowsServer2022.iso ./scripts/vbox/create-vms.sh --dry-run

# Yaradın (Windows host-da HOSTONLY_IF dəyişənini verin)
ISO=/path/to/WindowsServer2022.iso ./scripts/vbox/create-vms.sh
```

Skript: [scripts/vbox/create-vms.sh](../scripts/vbox/create-vms.sh). Mövcud VM-ə toxunmur.

**Rollback:** `VBoxManage unregistervm SQL1 --delete` (VM və diskləri silinir).

### Variant B: GUI ilə

**Machine → New**, hər VM üçün yuxarıdakı cədvəldəki resurslar:

![Yeni VM](../images/setup/03-vbox-new-vm.svg)

Sonra **Settings → Network**:

![VM şəbəkəsi](../images/setup/04-vbox-network.svg)

SQL1 və SQL2 üçün **Settings → Storage** bölməsindən ikinci disk (40 GB) əlavə edin.

---

## 3. Windows Server quraşdırılması

Hər üç VM-də eyni addımlar:

1. VM-i başladın, ISO-dan boot olacaq.
2. Dil və klaviatura → **Next → Install now**.
3. Edition:

![Windows edition](../images/setup/05-windows-edition.svg)

4. **Custom: Install Windows only** → yalnız **60 GB** (və ya 50 GB) OS diskini seçin. 40 GB data diskinə toxunmayın.
5. `Administrator` parolu təyin edin.
6. Daxil olandan sonra: **Devices → Insert Guest Additions CD image** → `VBoxWindowsAdditions.exe` → restart.
7. **Devices → Shared Clipboard → Bidirectional** (əmrləri yapışdırmaq üçün).

> [!TIP]
> VM-ləri **klonlayırsınızsa**, klondan əvvəl `C:\Windows\System32\Sysprep\sysprep.exe /generalize /oobe /shutdown` işlədin. Eyni SID-li klonlar domain-ə qoşulanda problem yaradır. Hər VM-i ayrıca quraşdırsanız, sysprep lazım deyil.

**Skriptləri VM-ə gətirmək** (NAT ilə internet var):

```powershell
Set-ExecutionPolicy -Scope Process Bypass -Force
Invoke-WebRequest https://github.com/valehdba/SQL-Server/archive/refs/heads/main.zip -OutFile C:\lab.zip -UseBasicParsing
Expand-Archive C:\lab.zip C:\ -Force
cd C:\SQL-Server-main\scripts\powershell
```

📸 **Snapshot:** hər VM-i söndürüb `01-clean-windows` adlı snapshot alın. Səhv etsəniz bura qayıdacaqsınız.

---

## 4. DC01: Active Directory və DNS

```powershell
.\01-dc-network.ps1      # ad, statik IP .10, restart
.\02-dc-forest.ps1       # corp.lab forest, restart
.\03-dc-accounts.ps1     # svc_sql hesabı, SPN-lər, SQLWitness share, DNS ayarı
```

(PowerShell-i **Run as administrator** açın; restartdan sonra `Set-ExecutionPolicy`-ni təkrar edin.)

**Yoxlama:**

```powershell
Get-ADDomain | Select-Object DNSRoot                 # corp.lab
Resolve-DnsName dc01.corp.lab                        # yalnız 192.168.56.10
setspn -L CORP\svc_sql                               # 3 MSSQLSvc SPN
Get-SmbShare SQLWitness
```

---

## 5. SQL1 və SQL2: şəbəkə, domain, disk

**SQL1-də:**

```powershell
.\04-node-network.ps1 -Name SQL1 -IP 192.168.56.11
# restartdan sonra CORP\Administrator ilə daxil olun
.\05-node-prepare.ps1
```

**SQL2-də:**

```powershell
.\04-node-network.ps1 -Name SQL2 -IP 192.168.56.12
.\05-node-prepare.ps1
```

`05-node-prepare.ps1` nə edir:

| Addım | Niyə vacibdir |
|---|---|
| `D:` diskini 64 KB cluster ölçüsü ilə formatlayır | SQL data faylları üçün tövsiyə olunan ölçü |
| `D:\SQLData`, `D:\SQLLog`, `D:\SQLBackup` yaradır | **Qovluqlar bütün replikalarda eyni olmalıdır**, yoxsa redo dayanır ([S05](03-alwayson-sinxronizasiya-problemleri.md#s05)) |
| Firewall: 1433, 5022 | Klient və AG trafiki |
| Failover-Clustering feature | WSFC üçün |
| `SqlServer` PowerShell modulu | 8-ci addım üçün (internet lazımdır) |

**Yoxlama:**

```powershell
(Get-CimInstance Win32_ComputerSystem).Domain        # corp.lab
Test-NetConnection DC01.corp.lab -Port 445           # True
Get-Volume D                                         # SQLDATA
```

---

## 6. SQL Server quraşdırılması

SQL ISO-nu VM-ə qoşun (**Devices → Optical Drives**), sonra **hər iki node-da**:

```powershell
.\06-install-sql.ps1 -SetupPath E:\setup.exe      # hərf fərqli ola bilər
```

GUI ilə quraşdırırsınızsa, bu səhifələrə diqqət edin:

![SQL Setup](../images/setup/06-sql-features.svg)

- Hər iki node-da **eyni instance adı** (default `MSSQLSERVER`) və **eyni collation**.
- **Failover Cluster Instance (FCI) seçməyin.** "New SQL Server stand-alone installation" seçilməlidir. Always On AG stand-alone instance-lar üzərində qurulur.

SSMS-i SQL1-ə (və ya host-a) quraşdırın.

**Yoxlama:**

```sql
SELECT @@SERVERNAME, SERVERPROPERTY('Edition'), SERVERPROPERTY('Collation');
```

📸 **Snapshot:** `02-sql-installed`.

---

## 7. Windows Failover Cluster və Witness

**SQL1-də, `CORP\Administrator` ilə:**

```powershell
.\07-cluster.ps1
```

Skript nə edir:

1. Hər iki node-da **NAT adapterini söndürür** (hər VM-də NAT IP eyni olduğu üçün klaster çaşır).
2. `Test-Cluster` ilə validasiya (tək şəbəkə barədə warning lab-da normaldır).
3. `SQLCLU` klasterini `192.168.56.20` IP-si ilə, **shared storage olmadan** yaradır.
4. `SQLCLU$` hesabına witness share və computer object yaratmaq icazəsi verir.
5. File Share Witness qurur.

GUI ilə:

![Cluster wizard](../images/setup/07-failover-cluster.svg)

**Yoxlama:**

```powershell
Get-ClusterNode                  # SQL1 Up, SQL2 Up
Get-ClusterQuorum                # File Share Witness
```

> **Niyə witness?** 2 node-luq klasterdə biri düşəndə səs çoxluğu (quorum) üçün 3-cü səs lazımdır. Witness olmasa klaster tamamilə dayana bilər.

> [!TIP]
> VM-lər host yüklənəndə "donur" və klaster bunu nəsazlıq sayır. Lab-da tolerantlığı artırın:
> `(Get-Cluster).SameSubnetThreshold = 20`

---

## 8. Always On-u aktiv etmək

```powershell
.\08-enable-alwayson.ps1     # SQL Server servisini restart edir
```

Və ya **hər iki node-da** SQL Server Configuration Manager ilə:

![Enable Always On](../images/setup/08-enable-alwayson.svg)

**Yoxlama:**

```sql
SELECT SERVERPROPERTY('IsHadrEnabled') AS hadr_enabled;   -- 1
```

---

## 9. Endpoint, baza və Availability Group

SSMS-də hər SQL skriptini göstərilən serverdə işlədin:

| Sıra | Skript | Harada |
|---|---|---|
| 1 | [01-endpoint.sql](../scripts/tsql/windows/01-endpoint.sql) | SQL1 **və** SQL2 |
| 2 | [02-create-database.sql](../scripts/tsql/windows/02-create-database.sql) | SQL1 |
| 3 | [03-create-ag.sql](../scripts/tsql/windows/03-create-ag.sql) | SQL1 |
| 4 | [04-join-secondary.sql](../scripts/tsql/windows/04-join-secondary.sql) | SQL2 |

Əsas hissə:

```sql
CREATE AVAILABILITY GROUP AG1
    WITH (CLUSTER_TYPE = WSFC, AUTOMATED_BACKUP_PREFERENCE = SECONDARY, DB_FAILOVER = ON)
    FOR DATABASE SalesDB
    REPLICA ON
        N'SQL1' WITH (ENDPOINT_URL = N'TCP://SQL1.corp.lab:5022',
            AVAILABILITY_MODE = SYNCHRONOUS_COMMIT, FAILOVER_MODE = AUTOMATIC, SEEDING_MODE = AUTOMATIC,
            SECONDARY_ROLE (ALLOW_CONNECTIONS = ALL)),
        N'SQL2' WITH (ENDPOINT_URL = N'TCP://SQL2.corp.lab:5022',
            AVAILABILITY_MODE = SYNCHRONOUS_COMMIT, FAILOVER_MODE = AUTOMATIC, SEEDING_MODE = AUTOMATIC,
            SECONDARY_ROLE (ALLOW_CONNECTIONS = ALL));
```

| Parametr | Mənası |
|---|---|
| `SYNCHRONOUS_COMMIT` | Commit secondary log-u diskə yazandan sonra təsdiqlənir. Data itkisi yoxdur |
| `ASYNCHRONOUS_COMMIT` | Gözləmir. Uzaq DR sayt üçün; failover-də data itə bilər |
| `FAILOVER_MODE = AUTOMATIC` | Yalnız synchronous replikada və WSFC ilə |
| `SEEDING_MODE = AUTOMATIC` | Baza şəbəkə ilə özü köçürülür, backup/restore lazım deyil |
| `DB_FAILOVER = ON` | Baza səviyyəli problem də failover-ə səbəb olur |

### GUI alternativi: New Availability Group Wizard

SSMS → **Always On High Availability → New Availability Group Wizard**

![Replicas](../images/setup/09-ag-wizard-replicas.svg)

![Data sync](../images/setup/10-ag-wizard-sync.svg)

**Yoxlama** (primary-də, [ag-health.sql](../scripts/tsql/ag-health.sql)):

Gözlənilən: hər iki replika `CONNECTED`, `SYNCHRONIZED`, `HEALTHY`. Docker lab-da eyni sorğunun çıxışını [sinxronizasiya sənədindəki şəkillərdə](03-alwayson-sinxronizasiya-problemleri.md) görə bilərsiniz.

---

## 10. Listener və read-only routing

Listener tətbiqlərin qoşulduğu virtual ad və IP-dir. Failover olanda tətbiqin connection string-i dəyişmir.

Primary-də [05-listener-routing.sql](../scripts/tsql/windows/05-listener-routing.sql):

![Listener](../images/setup/11-listener.svg)

**Yoxlama:**

```powershell
Resolve-DnsName AG1-LSN.corp.lab
Test-NetConnection AG1-LSN -Port 1433
```

**Connection string:**

```text
# Yazma (primary)
Server=tcp:AG1-LSN.corp.lab,1433;Database=SalesDB;Integrated Security=true;MultiSubnetFailover=True;TrustServerCertificate=True

# Oxuma (secondary-yə yönləndirilir)
...;ApplicationIntent=ReadOnly
```

`Database=` mütləq göstərilməlidir, yoxsa read-only routing işləmir. `TrustServerCertificate=True` yalnız lab üçündür.

```bash
# Test: hansı serverə düşdüyünüzü göstərir
sqlcmd -S AG1-LSN -d SalesDB -E -C -K ReadOnly -Q "SELECT @@SERVERNAME"
```

📸 **Snapshot:** bütün VM-ləri söndürüb `03-ag-ready`.

---

## 11. Failover testləri

```mermaid
sequenceDiagram
    participant App
    participant LSN as AG1-LSN
    participant S1 as SQL1
    participant S2 as SQL2
    App->>LSN: qoşulur
    LSN->>S1: primary
    S1--xS1: nəsazlıq
    S2->>S2: WSFC: PRIMARY olur
    App->>LSN: yenidən qoşulur (retry)
    LSN->>S2: yeni primary
```

### 11.1 Planlı (manual) failover, data itkisiz

**SQL2-də** (yeni primary olacaq serverdə):

```sql
ALTER AVAILABILITY GROUP AG1 FAILOVER;
```

Geri qaytarmaq (rollback) üçün eyni əmri SQL1-də işlədin.

### 11.2 Avtomatik failover testi

Primary VM-i qəfil söndürün (host-da):

```bash
VBoxManage controlvm SQL1 poweroff
```

**SQL2-də yoxlayın:**

```powershell
Get-ClusterGroup AG1             # OwnerNode = SQL2, Online
```

```sql
SELECT @@SERVERNAME, role_desc FROM sys.dm_hadr_availability_replica_states WHERE is_local = 1;
```

SQL1-i yenidən başladın: secondary kimi qayıdıb özü sinxronlaşmalıdır.

> [!WARNING]
> Lab-da dalbadal failover etsəniz, klaster limiti (müəyyən müddətdə maksimum failover sayı) dolur və avtomatik failover **dayanır**. Lab üçün: `(Get-ClusterGroup AG1).FailoverThreshold = 10`

### 11.3 Forced failover (fəlakət halı, DATA İTKİSİ mümkündür)

Yalnız primary tam itibsə:

```sql
ALTER AVAILABILITY GROUP AG1 FORCE_FAILOVER_ALLOW_DATA_LOSS;
```

Sonra köhnə primary qayıdanda onun bazaları `SUSPENDED` olur. `RESUME` etməzdən **əvvəl** düşünün: resume edəndə köhnə primary-dəki göndərilməmiş tranzaksiyalar silinir. Lazımdırsa, əvvəlcə onları çıxarın ([S10](03-alwayson-sinxronizasiya-problemleri.md#s10)).

---

## 12. Qurulduqdan sonra: login, backup, monitorinq

### 12.1 Login-ləri sinxronlaşdırın

AG yalnız **bazaları** köçürür. Login, Agent job, linked server köçmür. Login-i secondary-də **eyni SID** ilə yaradın:

```sql
-- primary-də
SELECT name, CONVERT(varchar(100), sid, 1) AS sid FROM sys.server_principals WHERE type = 'S' AND name = N'app_user';
-- secondary-də
CREATE LOGIN app_user WITH PASSWORD = '<parol>', SID = 0x...;
```

Real nümunə: [orphaned user](02-sqlserver-troubleshooting.md#t02).

### 12.2 Backup

Hər iki node-da [06-backup-jobs.sql](../scripts/tsql/windows/06-backup-jobs.sql): job hər yerdə var, amma yalnız **preferred replica** backup alır (`sys.fn_hadr_backup_is_preferred_replica`). Full backup-ı da eyni prinsiplə qurun (secondary-də yalnız `COPY_ONLY` full mümkündür).

### 12.3 Monitorinq

- [ag-health.sql](../scripts/tsql/ag-health.sql): replika və növbə vəziyyəti
- `AlwaysOn_health` Extended Events sessiyası (01-endpoint.sql aktiv edir)
- SSMS → AG üzərində sağ klik → **Show Dashboard**

---

## 13. Quraşdırma zamanı tez-tez çıxan xətalar

| Simptom | Səbəb | Həll |
|---|---|---|
| Domain-ə qoşulmur: "domain could not be contacted" | LAN adapterinin DNS-i DC deyil | `Set-DnsClientServerAddress -InterfaceAlias LAN -ServerAddresses 192.168.56.10` |
| `Test-Cluster` eyni IP xətası | NAT adapterləri aktivdir | `Disable-NetAdapter -Name NAT` |
| Join zamanı `35250` (connection to primary not active) | 5022 bağlı, endpoint dayanıb, `GRANT CONNECT` yoxdur | `Test-NetConnection SQL1 -Port 5022`; [S02](03-alwayson-sinxronizasiya-problemleri.md#s02), [S03](03-alwayson-sinxronizasiya-problemleri.md#s03) |
| Listener yaratma: `19471` | `SQLCLU$` computer object yarada bilmir | 7-ci addımdakı `dsacls` əmri, və ya `AG1-LSN` obyektini əvvəlcədən yaradın |
| `41131` failed to bring availability group online | `NT AUTHORITY\SYSTEM` icazəsi yoxdur | `GRANT ALTER ANY AVAILABILITY GROUP, CONNECT SQL, VIEW SERVER STATE TO [NT AUTHORITY\SYSTEM];` |
| Baza wizard-da seçilmir | FULL recovery və ya full backup yoxdur | [02-create-database.sql](../scripts/tsql/windows/02-create-database.sql) |
| Secondary-də baza görünmür | Seeding uğursuz | [S08](03-alwayson-sinxronizasiya-problemleri.md#s08) |
| Avtomatik failover olmur | Replika sync deyil, limit dolub, quorum yoxdur | `sys.dm_hadr_database_replica_cluster_states.is_failover_ready`, `Get-ClusterLog` |
| Listener-ə Kerberos xətası (SSPI) | SPN yoxdur və ya təkrarlanır | `setspn -L CORP\svc_sql`, `setspn -X` |

Klaster logu: `Get-ClusterLog -Destination C:\Temp -TimeSpan 30 -UseLocalTime`

---

## 14. Yekun checklist

- [ ] `Get-ClusterNode`: hər iki node `Up`
- [ ] `Get-ClusterQuorum`: File Share Witness
- [ ] `ag-health.sql`: `SYNCHRONIZED` / `HEALTHY`
- [ ] Listener adı resolve olunur və 1433 açıqdır
- [ ] Manual failover işləyir və geri qayıdır
- [ ] Primary-ni söndürəndə avtomatik failover işləyir
- [ ] Login-lər eyni SID ilə hər replikadadır
- [ ] Log backup job işləyir
- [ ] Snapshot `03-ag-ready` alınıb

> [!CAUTION]
> Işləyən klaster VM-lərində snapshot-a qayıtmaq lazımdırsa, **hər üçünü birlikdə** (söndürülmüş halda alınmış eyni snapshot-a) qaytarın. Tək node-u qaytarmaq AD parol uyğunsuzluğu və AG-nin parçalanmasına səbəb olur. Production-da SQL node-larını snapshot ilə geri qaytarmayın.

**Növbəti:** [Troubleshooting](02-sqlserver-troubleshooting.md) · [Sinxronizasiya problemləri](03-alwayson-sinxronizasiya-problemleri.md)
