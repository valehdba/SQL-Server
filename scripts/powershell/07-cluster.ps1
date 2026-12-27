# Run on SQL1 as CORP\Administrator. Builds the WSFC cluster and sets the file share witness.
# Rollback: Remove-Cluster -CleanupAD -Force
#Requires -RunAsAdministrator
$ErrorActionPreference = 'Stop'

# All VMs get the same NAT address, which confuses the cluster. Switch NAT off on both nodes.
Invoke-Command -ComputerName SQL1, SQL2 -ScriptBlock { Disable-NetAdapter -Name 'NAT' -Confirm:$false }

Test-Cluster -Node SQL1, SQL2 -Include 'Inventory', 'Network', 'System Configuration'
New-Cluster -Name SQLCLU -Node SQL1, SQL2 -StaticAddress 192.168.56.20 -NoStorage

# The cluster computer object needs access to the witness share and the right to create the listener object.
Invoke-Command -ComputerName DC01 -ScriptBlock {
    Grant-SmbShareAccess -Name SQLWitness -AccountName 'CORP\SQLCLU$' -AccessRight Full -Force
    icacls C:\Witness /grant 'CORP\SQLCLU$:(OI)(CI)M'
    dsacls 'CN=Computers,DC=corp,DC=lab' /G 'CORP\SQLCLU$:CC;computer'
}
Set-ClusterQuorum -FileShareWitness \\DC01\SQLWitness
Get-ClusterQuorum | Format-List
