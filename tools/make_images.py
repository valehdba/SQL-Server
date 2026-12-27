#!/usr/bin/env python3
"""Generate every picture used by the guides (SVG, standard library only).

* Terminal pictures are rendered from the real scenario logs in lab/out/.
* Diagrams and window sketches are drawings, and are labelled as such.

Usage:  python3 tools/make_images.py
"""
from __future__ import annotations

import re
import textwrap
from html import escape
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
IMG = ROOT / "images"
OUT = ROOT / "lab" / "out"
RESULTS = ROOT / "lab" / "results"

SANS = "-apple-system,Segoe UI,Helvetica,Arial,sans-serif"
MONO = "SFMono-Regular,Menlo,Consolas,DejaVu Sans Mono,monospace"
CHAR_W = 7.85
LINE_H = 18


def save(path: str, width: int, height: int, body: list[str]) -> None:
    target = IMG / path
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_text(
        f'<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}" '
        f'viewBox="0 0 {width} {height}" font-family="{SANS}">\n'
        + "\n".join(body)
        + "\n</svg>\n",
        encoding="utf-8",
    )


def rect(x: float, y: float, w: float, h: float, fill: str, stroke: str = "none", rx: int = 6, extra: str = "") -> str:
    return f'<rect x="{x}" y="{y}" width="{w}" height="{h}" rx="{rx}" fill="{fill}" stroke="{stroke}" {extra}/>'


def text(x: float, y: float, value: str, size: int = 14, fill: str = "#1f2933", weight: int = 400,
         anchor: str = "start", font: str = "") -> str:
    family = f' font-family="{font}"' if font else ""
    return (f'<text x="{x}" y="{y}" font-size="{size}" fill="{fill}" font-weight="{weight}" '
            f'text-anchor="{anchor}"{family} xml:space="preserve">{escape(value)}</text>')


def arrow(x1: float, y1: float, x2: float, y2: float, color: str = "#52606d", dashed: bool = False,
          both: bool = False) -> str:
    dash = ' stroke-dasharray="6 4"' if dashed else ""
    start = ' marker-start="url(#a)"' if both else ""
    return (f'<line x1="{x1}" y1="{y1}" x2="{x2}" y2="{y2}" stroke="{color}" stroke-width="2"{dash} '
            f'marker-end="url(#a)"{start}/>')


DEFS = ('<defs><marker id="a" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" '
        'orient="auto-start-reverse"><path d="M0 0L10 5L0 10z" fill="#52606d"/></marker></defs>')


def canvas(width: int, height: int, title: str) -> list[str]:
    return [DEFS, rect(0, 0, width, height, "#ffffff", "#d9e2ec", 10),
            text(24, 34, title, 18, weight=700)]


def node(x: int, y: int, w: int, h: int, title: str, lines: list[str], color: str = "#2563eb") -> list[str]:
    out = [rect(x, y, w, h, "#f8fafc", color, 8, 'stroke-width="2"'), rect(x, y, w, 30, color, rx=8),
           text(x + w / 2, y + 20, title, 14, "#ffffff", 700, "middle")]
    out += [text(x + 12, y + 52 + i * 19, line, 12.5) for i, line in enumerate(lines)]
    return out


# --------------------------------------------------------------------------- terminal pictures
def align_tables(lines: list[str]) -> list[str]:
    """Pad the '|' separated output of sqlcmd into readable columns."""
    result: list[str] = []
    i = 0
    while i < len(lines):
        if i + 1 < len(lines) and re.fullmatch(r"[-|]+", lines[i + 1] or "x"):
            header = lines[i].split("|")
            rows = []
            j = i + 2
            while j < len(lines) and lines[j].count("|") == len(header) - 1 and lines[j].strip():
                rows.append(lines[j].split("|"))
                j += 1
            cells = [header] + rows
            widths = [min(62, max(len(r[c]) if c < len(r) else 0 for r in cells)) for c in range(len(header))]

            def fmt(row: list[str]) -> str:
                return "  ".join(v[:widths[c]].ljust(widths[c]) for c, v in enumerate(row)).rstrip()

            result.append(fmt(header))
            result.append("  ".join("-" * w for w in widths))
            result += [fmt(r) for r in rows]
            i = j
        else:
            result.append(lines[i])
            i += 1
    return result


NOISE = re.compile(r"^(Processed \d+|BACKUP (DATABASE|LOG) successfully|RESTORE .*successfully|"
                   r"Changed database context|\(\d+ rows? affected\))")


def clean_log(raw: str) -> list[str]:
    raw = re.sub(r"(PASSWORD = )'[^']*'", r"\1'********'", raw)
    lines = []
    for line in raw.splitlines():
        if NOISE.match(line):
            continue
        if re.match(r"^sql\d> SELECT ar\.replica_server_name", line):
            line = line[:5] + " <AG vəziyyəti sorğusu: scripts/tsql/ag-health.sql>"
        lines.append(line.rstrip())
    return lines


def sections(lines: list[str]) -> list[tuple[str, list[str]]]:
    found: list[tuple[str, list[str]]] = [("", [])]
    for line in lines:
        match = re.match(r"^=== (.*) ===$", line)
        if match:
            found.append((match.group(1), []))
        else:
            found[-1][1].append(line)
    return [(t, b) for t, b in found if t or any(b)]


def terminal(path: str, title: str, lines: list[str]) -> None:
    rows: list[tuple[str, str]] = []
    for line in align_tables(lines):
        if line.startswith("=== "):
            kind, limit = "step", 130
        elif re.match(r"^(sql\d|host|sql\d shell|sql\d errorlog)>", line):
            kind, limit = "cmd", 118
        elif line.startswith(("Msg ", "Sqlcmd: Error")) or "Error:" in line or "failed" in line.lower():
            kind, limit = "err", 130
        else:
            kind, limit = "out", 130
        if kind == "cmd" and len(line) > 330:
            line = line[:327] + "..."
        if len(line) > limit:
            wrapped = textwrap.wrap(line, limit, subsequent_indent="    ", break_long_words=True,
                                    drop_whitespace=True)
        else:
            wrapped = [line]
        if kind == "out" and len(wrapped) > 1 and "  " in line:
            wrapped = [line[:limit - 3] + "..."]
        if not line and rows and not rows[-1][1]:
            continue
        rows += [(kind, w) for w in wrapped]
    while rows and not rows[-1][1]:
        rows.pop()
    width = int(max([len(t) for _, t in rows] + [len(title) + 10, 70]) * CHAR_W + 48)
    height = len(rows) * LINE_H + 70
    colors = {"step": "#fbbf24", "cmd": "#7dd3fc", "err": "#fca5a5", "out": "#e5e7eb"}
    body = [rect(0, 0, width, height, "#111827", rx=10), rect(0, 0, width, 36, "#1f2937", rx=10),
            '<circle cx="20" cy="18" r="6" fill="#ef4444"/><circle cx="40" cy="18" r="6" fill="#f59e0b"/>'
            '<circle cx="60" cy="18" r="6" fill="#10b981"/>',
            text(82, 23, title, 13, "#d1d5db", 600)]
    for i, (kind, value) in enumerate(rows):
        body.append(text(20, 60 + i * LINE_H, value, 13, colors[kind], 700 if kind == "step" else 400, font=MONO))
    save(path, width, height, body)


def terminal_images() -> None:
    RESULTS.mkdir(parents=True, exist_ok=True)
    for log in sorted(OUT.glob("[st][0-9][0-9]-*.log")):
        lines = clean_log(log.read_text(encoding="utf-8", errors="replace"))
        (RESULTS / log.name.replace(".log", ".txt")).write_text(
            "\n".join(l.replace("<AG vəziyyəti sorğusu", "<AG state query") for l in lines) + "\n", encoding="utf-8")
        parts = sections(lines)
        folder = "sync" if log.name.startswith("s") else "troubleshooting"
        first_fix = next((i for i, (t, _) in enumerate(parts) if t.startswith("FIX")), len(parts))
        if log.stem.startswith("s10"):  # show one direction of the failover, not the failback
            second = [i for i, (t, _) in enumerate(parts) if t.startswith("FAILOVER")]
            if len(second) > 1:
                parts = parts[:second[1]]
        groups = [("a", "problem və diaqnoz", parts[:first_fix]), ("b", "həll və yoxlama", parts[first_fix:])]
        for suffix, label, group in groups:
            if not group:
                continue
            flat: list[str] = []
            for heading, content in group:
                if heading:
                    flat += [f"=== {heading} ==="]
                flat += content
            if not any(l.strip() for l in flat):
                continue
            terminal(f"{folder}/{log.stem}-{suffix}.svg", f"Docker lab, real çıxış: {log.stem} ({label})", flat)


# --------------------------------------------------------------------------- diagrams
def topology() -> None:
    body = canvas(900, 520, "Lab topologiyası: 1 host, 3 virtual maşın")
    body.append(rect(20, 55, 860, 445, "none", "#94a3b8", 12, 'stroke-dasharray="8 5"'))
    body.append(text(36, 78, "Fiziki host (x86-64, VirtualBox) · host-only adapter: 192.168.56.1", 13, "#52606d"))
    body += node(330, 95, 240, 110, "DC01  .10", ["AD DS + DNS (corp.lab)", "File Share Witness", "3 GB RAM, 2 vCPU"], "#7c3aed")
    body += node(70, 280, 280, 150, "SQL1  .11", ["SQL Server (PRIMARY)", "WSFC node", "C: OS    D: SQL data/log", "endpoint 5022, TDS 1433"])
    body += node(550, 280, 280, 150, "SQL2  .12", ["SQL Server (SECONDARY)", "WSFC node", "C: OS    D: SQL data/log", "endpoint 5022, TDS 1433"], "#059669")
    body += [arrow(350, 345, 550, 345, both=True), text(450, 335, "log axını (5022)", 12, anchor="middle"),
             arrow(360, 205, 250, 280, both=True), arrow(540, 205, 650, 280, both=True)]
    body.append(rect(230, 450, 440, 36, "#fef3c7", "#d97706"))
    body.append(text(450, 473, "Cluster IP: 192.168.56.20 · Listener AG1-LSN: 192.168.56.21", 13, anchor="middle", weight=700))
    save("setup/01-topologiya.svg", 900, 520, body)


def network() -> None:
    body = canvas(900, 330, "Hər VM-də iki şəbəkə kartı")
    body += node(330, 70, 240, 110, "VM (məs. SQL1)", ["Adapter 1: Host-only  → LAN", "Adapter 2: NAT  → NAT", ""])
    body += node(40, 210, 330, 100, "Host-only 192.168.56.0/24", ["VM-lər və host bir-birini görür", "Statik IP, DNS = 192.168.56.10", ""], "#059669")
    body += node(530, 210, 330, 100, "NAT (10.0.x.x, internet)", ["Yalnız yeniləmə və yükləmə üçün", "Klaster yaratmazdan əvvəl SÖNDÜRÜLÜR", ""], "#dc2626")
    body += [arrow(350, 180, 230, 210), arrow(550, 180, 670, 210, dashed=True)]
    save("setup/02-sebeke.svg", 900, 330, body)


def roadmap() -> None:
    steps = ["VirtualBox + ISO", "3 VM yarat", "Windows Server", "DC01: AD + DNS", "SQL1/2 domain-ə",
             "SQL Server quraşdır", "WSFC klaster", "Witness/quorum", "Always On aktiv et", "AG + baza",
             "Listener", "Failover testi"]
    body = canvas(900, 330, "Yol xəritəsi: 12 addım")
    for i, step in enumerate(steps):
        row, col = divmod(i, 4)
        col = col if row % 2 == 0 else 3 - col
        x, y = 40 + col * 215, 65 + row * 88
        body += [rect(x, y, 180, 52, "#eff6ff", "#2563eb", 8), text(x + 20, y + 32, f"{i + 1}. {step}", 13.5, weight=600)]
        if i < len(steps) - 1:
            nrow = (i + 1) // 4
            if nrow == row:
                d = 1 if row % 2 == 0 else -1
                sx = x + 180 if d == 1 else x
                body.append(arrow(sx, y + 26, sx + d * 35, y + 26))
            else:
                body.append(arrow(x + 90, y + 52, x + 90, y + 88))
    save("setup/00-yol-xeritesi.svg", 900, 330, body)


def dataflow() -> None:
    body = canvas(980, 400, "Sinxronizasiya necə işləyir və harada ilişir")
    body.append(rect(20, 60, 420, 260, "#eff6ff", "#2563eb", 10))
    body.append(rect(540, 60, 420, 260, "#ecfdf5", "#059669", 10))
    body += [text(230, 84, "PRIMARY", 15, weight=700, anchor="middle"), text(750, 84, "SECONDARY", 15, weight=700, anchor="middle")]
    boxes = [(40, 105, "1. COMMIT → log buffer"), (40, 175, "2. Log diskə yazılır (LDF)"), (40, 245, "3. Log capture → send queue"),
             (560, 245, "4. Log receive → diskə (hardened)"), (560, 175, "5. Redo queue"), (560, 105, "6. Redo → data faylları")]
    for x, y, label in boxes:
        body += [rect(x, y, 380, 48, "#ffffff", "#94a3b8"), text(x + 16, y + 29, label, 13.5)]
    body += [arrow(230, 153, 230, 175), arrow(230, 223, 230, 245), arrow(420, 269, 560, 269),
             arrow(750, 245, 750, 223), arrow(750, 175, 750, 153)]
    body.append(text(490, 259, "5022", 12, anchor="middle"))
    body += [arrow(560, 292, 420, 292, dashed=True), text(490, 312, "ACK (sync)", 12, anchor="middle")]
    notes = [("#dc2626", "Şəbəkə / endpoint problemi → send queue böyüyür, DISCONNECTED (S02, S03, S04)"),
             ("#d97706", "SYNC replika cavab vermir → commit gözləyir: HADR_SYNC_COMMIT (S07)"),
             ("#7c3aed", "Redo ilişir (bloklanma, disk) → redo queue böyüyür, data köhnə qalır (S05, S06)")]
    for i, (color, note) in enumerate(notes):
        body += [rect(30, 336 + i * 20, 10, 10, color, rx=2), text(48, 345 + i * 20, note, 12.5)]
    save("sync/00-data-axini.svg", 980, 400, body)


def decision_tree() -> None:
    body = canvas(980, 440, "AG sinxron deyil: haradan başlamalı?")

    def box(x: int, y: int, w: int, label: str, sub: str, color: str) -> None:
        body.extend([rect(x, y, w, 56, "#ffffff", color, 8, 'stroke-width="2"'),
                     text(x + w / 2, y + 24, label, 13.5, weight=700, anchor="middle"),
                     text(x + w / 2, y + 43, sub, 12, "#52606d", anchor="middle")])

    box(340, 55, 300, "ag-health.sql (primary-də)", "connected / sync_state / suspend_reason", "#2563eb")
    box(30, 165, 280, "DISCONNECTED", "endpoint, firewall, icazə", "#dc2626")
    box(350, 165, 280, "CONNECTED + NOT SYNCHRONIZING", "suspend_reason-a bax", "#d97706")
    box(670, 165, 280, "SYNCHRONIZ..., növbə böyüyür", "send_kb / redo_kb", "#7c3aed")
    box(30, 280, 280, "S02 · S03 · S04", "errorlog + endpoint state", "#dc2626")
    box(350, 280, 280, "S01 (USER) · S05 (REDO)", "S10 (PARTNER) → RESUME", "#d97706")
    box(670, 280, 280, "S06 (redo bloklanıb)", "S07 (commit gözləyir)", "#7c3aed")
    box(350, 370, 280, "Baza replikada yoxdur?", "S08 (seeding) · S09 (manual join)", "#059669")
    body.extend([arrow(420, 111, 170, 165), arrow(490, 111, 490, 165), arrow(560, 111, 810, 165),
                 arrow(170, 221, 170, 280), arrow(490, 221, 490, 280), arrow(810, 221, 810, 280)])
    save("sync/00-qerar-agaci.svg", 980, 440, body)


def troubleshooting_method() -> None:
    body = canvas(980, 200, "Hər problemdə eyni 5 addım")
    steps = [("1. Simptom", "xəta nömrəsi, vaxt"), ("2. Error log", "xp_readerrorlog"), ("3. DMV", "sys.dm_*"),
             ("4. Həll", "rollback planı ilə"), ("5. Yoxlama", "simptom itdimi?")]
    for i, (name, sub) in enumerate(steps):
        x = 30 + i * 190
        body += [rect(x, 75, 160, 75, "#eff6ff", "#2563eb", 10), text(x + 80, 108, name, 15, weight=700, anchor="middle"),
                 text(x + 80, 132, sub, 12, "#52606d", anchor="middle")]
        if i < 4:
            body.append(arrow(x + 160, 112, x + 190, 112))
    save("troubleshooting/00-metod.svg", 980, 200, body)


# --------------------------------------------------------------------------- window sketches
def window(path: str, title: str, width: int, rows: list[tuple[str, ...]], buttons: tuple[str, ...] = ()) -> None:
    """Draw a simplified dialog. Row kinds: h, label, field, check, radio, table, hl, gap."""
    y = 78
    body: list[str] = []
    for row in rows:
        kind, *args = row
        if kind == "h":
            body.append(text(32, y + 8, args[0], 15, weight=700))
            y += 32
        elif kind == "label":
            body.append(text(32, y + 8, args[0], 13, "#52606d"))
            y += 24
        elif kind == "field":
            body += [text(32, y + 17, args[0], 13), rect(260, y, width - 300, 26, "#ffffff", "#94a3b8", 3),
                     text(270, y + 18, args[1], 13, font=MONO)]
            y += 34
        elif kind in ("check", "radio"):
            on = args[1] == "1"
            shape = 8 if kind == "radio" else 2
            body.append(rect(34, y + 2, 15, 15, "#2563eb" if on else "#ffffff", "#64748b", shape))
            if on:
                body.append(text(41.5, y + 14, "✓" if kind == "check" else "●", 11, "#ffffff", 700, "middle"))
            body.append(text(60, y + 14, args[0], 13, weight=700 if on else 400))
            y += 27
        elif kind == "table":
            data = [a.split("|") for a in args]
            col = (width - 64) / len(data[0])
            for r, cells in enumerate(data):
                body.append(rect(32, y, width - 64, 26, "#e2e8f0" if r == 0 else "#ffffff", "#cbd5e1", 0))
                body += [text(40 + c * col, y + 17, v, 12, weight=700 if r == 0 else 400) for c, v in enumerate(cells)]
                y += 26
            y += 10
        elif kind == "hl":
            body += [rect(32, y, width - 64, 28, "#fef3c7", "#d97706", 4), text(42, y + 19, args[0], 12.5, "#92400e", 700)]
            y += 38
        elif kind == "gap":
            y += 12
    if buttons:
        x = width - 32
        for label in reversed(buttons):
            w = len(label) * 8 + 34
            x -= w
            primary = label == buttons[-2 if len(buttons) > 1 else -1]
            body += [rect(x, y + 6, w, 30, "#2563eb" if primary else "#e2e8f0", "#94a3b8", 4),
                     text(x + w / 2, y + 26, label, 13, "#ffffff" if primary else "#1f2933", anchor="middle")]
            x -= 10
        y += 46
    height = y + 36
    frame = [rect(0, 0, width, height, "#f1f5f9", "#64748b", 8), rect(0, 0, width, 40, "#334155", rx=8),
             text(16, 26, title, 14, "#ffffff", 600), text(width - 16, 26, "—  ▢  ✕", 13, "#cbd5e1", anchor="end"),
             text(32, 62, "SXEMATİK ŞƏKİL (real ekran görüntüsü deyil)", 11, "#b91c1c", 700)]
    footer = [text(width - 16, height - 12, "Sarı sətir = diqqət ediləcək yer", 11, "#64748b", anchor="end")]
    save(path, width, height, frame + body + footer)


def windows() -> None:
    window("setup/03-vbox-new-vm.svg", "Oracle VirtualBox · Create Virtual Machine", 700, [
        ("field", "Name", "SQL1"), ("field", "ISO Image", "WindowsServer2022_x64.iso"),
        ("field", "Version", "Windows 2022 (64-bit)"),
        ("check", "Skip Unattended Installation", "1"), ("h", "Hardware / Hard Disk"),
        ("field", "Base Memory", "6144 MB"), ("field", "Processors", "2"), ("field", "Disk", "60 GB (VDI, dynamic)"),
        ("hl", "Skip Unattended Installation işarələnsin, yoxsa parol və edition avtomatik seçilir"),
    ], ("Back", "Finish", "Cancel"))
    window("setup/04-vbox-network.svg", "SQL1 · Settings · Network", 700, [
        ("h", "Adapter 1"), ("check", "Enable Network Adapter", "1"), ("field", "Attached to", "Host-only Adapter"),
        ("field", "Name", "vboxnet0"),
        ("h", "Adapter 2"), ("check", "Enable Network Adapter", "1"), ("field", "Attached to", "NAT"),
        ("hl", "Host-only: VM-lərin bir-biri ilə əlaqəsi. NAT: yalnız internet."),
    ], ("OK", "Cancel"))
    window("setup/05-windows-edition.svg", "Microsoft Server Operating System Setup", 760, [
        ("h", "Select the operating system you want to install"),
        ("table", "Operating system|Architecture", "Windows Server 2022 Standard Evaluation|x64",
         "Windows Server 2022 Standard Evaluation (Desktop Experience)|x64",
         "Windows Server 2022 Datacenter Evaluation|x64"),
        ("hl", "(Desktop Experience) seçin. Onsuz GUI olmur (Server Core)."),
    ], ("Next", "Cancel"))
    window("setup/06-sql-features.svg", "SQL Server Setup · Feature Selection / Server Configuration", 760, [
        ("check", "Database Engine Services", "1"), ("check", "SQL Server Replication", "0"),
        ("check", "Analysis Services", "0"), ("h", "Service Accounts"),
        ("table", "Service|Account Name|Startup Type", "SQL Server Agent|CORP\\svc_sql|Automatic",
         "SQL Server Database Engine|CORP\\svc_sql|Automatic"),
        ("check", "Grant Perform Volume Maintenance Task privilege", "1"),
        ("hl", "İki node-da eyni domain hesabı. NT Service\\... ilə qalmasın."),
    ], ("Back", "Next", "Cancel"))
    window("setup/07-failover-cluster.svg", "Failover Cluster Manager · Create Cluster Wizard", 700, [
        ("field", "Servers", "SQL1.corp.lab; SQL2.corp.lab"), ("field", "Cluster Name", "SQLCLU"),
        ("field", "Address", "192.168.56.20"),
        ("check", "Add all eligible storage to the cluster", "0"),
        ("hl", "Storage checkbox SÖNDÜRÜLSÜN: Always On AG shared disk istifadə etmir."),
    ], ("Previous", "Next", "Cancel"))
    window("setup/08-enable-alwayson.svg", "SQL Server (MSSQLSERVER) Properties · Configuration Manager", 700, [
        ("label", "Tabs: Log On | Service | FILESTREAM | Always On Availability Groups | Startup Parameters"),
        ("field", "Cluster name", "SQLCLU"),
        ("check", "Enable Always On Availability Groups", "1"),
        ("hl", "OK-dan sonra SQL Server servisini restart edin (hər iki node-da)."),
    ], ("OK", "Cancel", "Apply"))
    window("setup/09-ag-wizard-replicas.svg", "New Availability Group · Specify Replicas", 860, [
        ("label", "Addımlar: Specify Name → Select Databases → Specify Replicas → Data Synchronization → Validation"),
        ("table", "Server Instance|Initial Role|Automatic Failover|Availability Mode|Readable Secondary",
         "SQL1|Primary|✓|Synchronous commit|Yes", "SQL2|Secondary|✓|Synchronous commit|Yes"),
        ("label", "Tabs: Replicas | Endpoints | Backup Preferences | Listener | Read-Only Routing"),
        ("hl", "Endpoints tab: port 5022, Encrypt Data = işarəli, Service Account = CORP\\svc_sql"),
    ], ("Previous", "Next", "Cancel"))
    window("setup/10-ag-wizard-sync.svg", "New Availability Group · Select Initial Data Synchronization", 760, [
        ("radio", "Automatic seeding", "1"), ("radio", "Full database and log backup", "0"),
        ("radio", "Join only", "0"), ("radio", "Skip initial data synchronization", "0"),
        ("hl", "Automatic seeding üçün data/log qovluqları hər iki node-da eyni olmalıdır."),
    ], ("Previous", "Next", "Cancel"))
    window("setup/11-listener.svg", "New Availability Group Listener", 700, [
        ("field", "Listener DNS Name", "AG1-LSN"), ("field", "Port", "1433"), ("field", "Network Mode", "Static IP"),
        ("table", "Subnet|IP Address", "192.168.56.0/24|192.168.56.21"),
        ("hl", "Xəta 19471 alsanız: SQLCLU$ hesabına computer object yaratmaq icazəsi verin."),
    ], ("OK", "Cancel"))


if __name__ == "__main__":
    topology()
    network()
    roadmap()
    dataflow()
    decision_tree()
    troubleshooting_method()
    windows()
    terminal_images()
    print(f"{len(list(IMG.rglob('*.svg')))} images in {IMG}")
