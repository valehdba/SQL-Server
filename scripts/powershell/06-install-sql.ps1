# Run on SQL1 and SQL2: unattended install of the database engine from the mounted ISO.
#   .\06-install-sql.ps1 -SetupPath E:\setup.exe
#Requires -RunAsAdministrator
param([Parameter(Mandatory)][string]$SetupPath)
$ErrorActionPreference = 'Stop'

$cred = Get-Credential -UserName 'CORP\svc_sql' -Message 'SQL Server service account'
$pw = $cred.GetNetworkCredential().Password

& $SetupPath /Q /ACTION=Install /IACCEPTSQLSERVERLICENSETERMS /FEATURES=SQLENGINE /INSTANCENAME=MSSQLSERVER `
    /SQLSVCACCOUNT="CORP\svc_sql" /SQLSVCPASSWORD="$pw" /SQLSVCSTARTUPTYPE=Automatic `
    /AGTSVCACCOUNT="CORP\svc_sql" /AGTSVCPASSWORD="$pw" /AGTSVCSTARTUPTYPE=Automatic `
    /SQLSYSADMINACCOUNTS="CORP\Domain Admins" /SQLSVCINSTANTFILEINIT=True /TCPENABLED=1 /UPDATEENABLED=False `
    /SQLUSERDBDIR="D:\SQLData" /SQLUSERDBLOGDIR="D:\SQLLog" /SQLBACKUPDIR="D:\SQLBackup"
if ($LASTEXITCODE -notin 0, 3010) { throw "SQL setup failed with exit code $LASTEXITCODE. See %ProgramFiles%\Microsoft SQL Server\160\Setup Bootstrap\Log\Summary.txt" }
Write-Host 'SQL Server installed.'
