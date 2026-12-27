# Run on DC01 after the reboot. Creates the corp.lab forest (the server reboots).
#Requires -RunAsAdministrator
$ErrorActionPreference = 'Stop'
Install-WindowsFeature AD-Domain-Services -IncludeManagementTools
$dsrm = Read-Host -AsSecureString 'DSRM password'
Install-ADDSForest -DomainName 'corp.lab' -DomainNetbiosName 'CORP' -InstallDns -SafeModeAdministratorPassword $dsrm -Force
