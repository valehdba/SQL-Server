# SQL Server Always On: quruluş və troubleshooting

SQL Server Always On Availability Group üçün Azərbaycan dilində praktik bələdçilər, skriptlər və Docker test lab-ı.

## Sənədlər

| Sənəd | Nə üçün |
|---|---|
| [1. VirtualBox-da Always On quruluşu](docs/01-alwayson-virtualbox-qurulus.md) | Sıfırdan: VM → AD → WSFC → SQL Server → AG → Listener → failover |
| [2. SQL Server troubleshooting](docs/02-sqlserver-troubleshooting.md) | Qoşulma, login, log/disk dolması, bloklanma, deadlock, CPU, korrupsiya, klaster |
| [3. Always On sinxronizasiya problemləri](docs/03-alwayson-sinxronizasiya-problemleri.md) | 10 real ssenari: simptom, diaqnoz, həll |
| [Docker lab](lab/README.md) | Problemləri öz kompüterinizdə təkrarlamaq |

## Struktur

```text
docs/       bələdçilər
images/     diaqramlar, sxematik pəncərələr, lab çıxışları (SVG)
lab/        docker compose, AG quruluşu, 19 ssenari, nəticələr
scripts/
  vbox/         VM yaratma (VBoxManage)
  powershell/   AD, node hazırlığı, SQL quraşdırma, klaster
  tsql/         Windows AG skriptləri və diaqnostika sorğuları
tools/      şəkil generatoru
```

## Nə yoxlanılıb, nə yoxlanılmayıb

| Hissə | Vəziyyət |
|---|---|
| AG yaratma, 10 sinxronizasiya ssenarisi, 9 troubleshooting ssenarisi | ✅ Docker-də işlədilib (SQL Server 2025 Linux, `CLUSTER_TYPE = NONE`) |
| Windows T-SQL skriptləri | ⚠️ Yalnız sintaksis (`SET PARSEONLY`) |
| PowerShell skriptləri | ⚠️ Yalnız sintaksis |
| VirtualBox skripti | ⚠️ `bash -n` və `--dry-run`; VM yaradılmayıb |
| Windows Server, AD, WSFC, Listener addımları | ❌ Test edilməyib (test maşını ARM idi) |

Pəncərə şəkilləri **sxematikdir**, real ekran görüntüsü deyil.

> ⚠️ Buradakı skriptlər **lab üçündür**. Production-da istifadədən əvvəl test edin və rollback planı hazırlayın.
