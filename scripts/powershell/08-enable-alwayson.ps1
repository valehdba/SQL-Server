# Run on SQL1 as CORP\Administrator. Enables Always On on both instances (restarts SQL Server).
# GUI alternative: SQL Server Configuration Manager > service Properties > Always On Availability Groups.
#Requires -RunAsAdministrator
$ErrorActionPreference = 'Stop'
if (-not (Get-Module -ListAvailable SqlServer)) {
    throw 'SqlServer module is missing (see 05-node-prepare.ps1). Use Configuration Manager instead.'
}
Import-Module SqlServer
foreach ($node in 'SQL1', 'SQL2') { Enable-SqlAlwaysOn -ServerInstance $node -Force }
