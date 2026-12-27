# Docker lab

3 SQL Server replikası və `AG1` availability group (`CLUSTER_TYPE = NONE`): `sql1` primary, `sql2` sync, `sql3` async.

## Tələblər

- Docker (Compose v2), Docker-ə ən azı 10 GB RAM
- Apple Silicon-da: Docker Desktop, **Rosetta** aktiv

## Başlatmaq

```bash
cd lab
cp .env.example .env            # güclü parol yazın; .env git-ə düşmür
docker compose up -d
./setup-ag.sh
./q.sh sql1 < ../scripts/tsql/ag-health.sql
```

`setup-ag.sh` təmiz konteynerlər üçündür. Sıfırlamaq: `docker compose down -v` (lab datası **silinir**).

## Ssenarilər

```bash
./scenarios/s07-sync-commit.sh   # tək ssenari
./run-all.sh s                   # bütün sinxronizasiya ssenariləri (s01–s10)
./run-all.sh t                   # bütün troubleshooting ssenariləri (t01–t09)
```

`run-all.sh`-də `PASS` skriptin sona çatması deməkdir; nəticəni `out/*.log`-da yoxlayın. Sinxronizasiya ssenarilərini təmiz lab-da sıra ilə işlədin (`s08` `HrDB` yaradır, `s09` və `s10` ondan istifadə edir). Ssenarilər təkrar işlətmək üçün nəzərdə tutulmayıb: yenidən işlətməzdən əvvəl lab-ı sıfırlayın.

Nümunə çıxışlar: [results/](results/). Şəkilləri yeniləmək: `python3 ../tools/make_images.py`.

## Apple Silicon-da məlum problemlər (2026-12, bu lab-da müşahidə)

| Problem | Həll |
|---|---|
| SQL Server **2022** image-i ilə secondary-lər 100% CPU-da ilişir | Default image **2025**-dir (`MSSQL_IMAGE` ilə dəyişmək olar) |
| Şifrəli endpoint primary-ni çökdürür: `EVP PKEY generate failed` (2022-də) | Lab endpoint-ləri `ENCRYPTION = DISABLED`. **Production-da həmişə AES** |

## Portlar

`127.0.0.1:14331` (sql1), `14332` (sql2), `14333` (sql3), istifadəçi `sa`.
