#requires -Version 5.1
#requires -RunAsAdministrator
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('stable','develop')][string]$Channel,
    [Parameter(Mandatory)][ValidatePattern('^http://127\.0\.0\.1:[0-9]{1,5}(/[A-Za-z0-9_-]+)*$')][string]$HealthBase,
    [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$TrustedUpdaterSha256,
    [switch]$Apply
)
$ErrorActionPreference = 'Stop'
if (-not [Environment]::Is64BitProcess -or $env:ProgramFiles -ne 'C:\Program Files') {
    throw 'Requires native 64-bit PowerShell with the default Program Files directory.'
}
if (-not [Uri]::IsWellFormedUriString($HealthBase,[UriKind]::Absolute) -or
    $HealthBase -match '[\r\n]' -or ([uri]$HealthBase).Port -lt 1) { throw 'Invalid loopback base.' }
$root = 'C:\Program Files\ReqestraBroker'
$source = 'C:\Reqestra\updater\Ombi.Updater.exe'
$name = 'ReqestraIsolatedUpdate'
$sid = ([Security.Principal.NTAccount]::new($env:COMPUTERNAME,'reqestra_svc')).Translate([Security.Principal.SecurityIdentifier]).Value
if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne $TrustedUpdaterSha256) {
    throw 'The updater does not match the independently verified release.'
}
if (Test-Path -LiteralPath $root) { throw 'Broker directory already exists. Review the prior installation.' }
$scheduler = New-Object -ComObject Schedule.Service
$scheduler.Connect()
$folder = $scheduler.GetFolder('\')
if (@($folder.GetTasks(1) | Where-Object { $_.Name -eq $name }).Count) { throw 'Task already exists.' }
Write-Output "Create $name for $sid, channel $Channel, probe $HealthBase. No service or application ACL changes."
if (-not $Apply) { return }

# Only use a new directory under a trusted, administrator-controlled Program Files.
$directory = New-Item -Path $root -ItemType Directory
$acl = Get-Acl -LiteralPath $root
$acl.SetSecurityDescriptorSddlForm('O:BAG:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)')
Set-Acl -LiteralPath $root -AclObject $acl
$exe = Join-Path $root 'Ombi.Updater.exe'
[IO.File]::Copy($source, $exe, $false)
if ((Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash -ne $TrustedUpdaterSha256) {
    throw 'Broker copy verification failed. No task created.'
}
$fileAcl = Get-Acl -LiteralPath $exe
$fileAcl.SetOwner([Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'))
Set-Acl -LiteralPath $exe -AclObject $fileAcl

& $exe --isolatedCheck
if ($LASTEXITCODE -ne 0) { throw 'Preflight failed. No task created. Review the protected broker directory before retrying.' }

$definition = $scheduler.NewTask(0)
$definition.Principal.UserId = 'SYSTEM'
$definition.Principal.LogonType = 5
$definition.Principal.RunLevel = 1
$definition.Settings.AllowDemandStart = $true
$definition.Settings.MultipleInstances = 2
$definition.Settings.DisallowStartIfOnBatteries = $false
$definition.Settings.StopIfGoingOnBatteries = $false
$definition.Settings.ExecutionTimeLimit = 'PT1H'
$action = $definition.Actions.Create(0)
$action.Path = $exe
$action.WorkingDirectory = $root
$action.Arguments = '--isolatedBroker ' + $Channel.ToLowerInvariant() + ' ' + $HealthBase
# TASK_CREATE only. Never overwrite an existing task. No triggers or argument substitutions.
$sddl = "O:BAG:BAD:P(A;;FA;;;SY)(A;;FA;;;BA)(A;;GRGX;;;$sid)"
$task = $folder.RegisterTaskDefinition($name,$definition,2,'SYSTEM',$null,5,$sddl)
Write-Output $task.GetSecurityDescriptor(7)
Write-Output 'Task registered. Service migration is a separate administrator operation.'
