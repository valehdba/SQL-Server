# Run on SQL1 and SQL2 as CORP\Administrator: data disk, firewall, clustering feature.
#Requires -RunAsAdministrator
$ErrorActionPreference = 'Stop'

# The DVD drive usually owns D: - move it away first.
$dvd = Get-CimInstance Win32_Volume -Filter "DriveType = 5 AND DriveLetter = 'D:'"
if ($dvd) { Set-CimInstance -InputObject $dvd -Property @{ DriveLetter = 'Z:' } }

# Only an empty (RAW) disk is initialized; existing data is never touched.
$disk = Get-Disk | Where-Object PartitionStyle -EQ 'RAW' | Select-Object -First 1
if ($disk) {
    $disk | Initialize-Disk -PartitionStyle GPT -PassThru |
        New-Partition -DriveLetter D -UseMaximumSize |
        Format-Volume -FileSystem NTFS -AllocationUnitSize 65536 -NewFileSystemLabel 'SQLDATA' -Confirm:$false
}
# The same paths on every replica - otherwise AG redo gets suspended later.
foreach ($dir in 'D:\SQLData', 'D:\SQLLog', 'D:\SQLBackup') { New-Item -ItemType Directory -Path $dir -Force | Out-Null }

New-NetFirewallRule -DisplayName 'SQL Server 1433' -Direction Inbound -Protocol TCP -LocalPort 1433 -Action Allow
New-NetFirewallRule -DisplayName 'SQL AG endpoint 5022' -Direction Inbound -Protocol TCP -LocalPort 5022 -Action Allow

Install-WindowsFeature Failover-Clustering -IncludeManagementTools

# Needed by 08-enable-alwayson.ps1; install now, while the NAT adapter (internet) is still enabled.
Install-PackageProvider -Name NuGet -MinimumVersion 2.8.5.201 -Force
Install-Module SqlServer -Scope AllUsers -Force -AllowClobber
