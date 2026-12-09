[CmdletBinding(SupportsShouldProcess=$true)]
param([switch]$InstallDriver,[string]$DataRoot=(Join-Path $env:LOCALAPPDATA 'PCMonitor'))
$ErrorActionPreference='Stop'
$identity=[Security.Principal.WindowsIdentity]::GetCurrent()
$principal=New-Object Security.Principal.WindowsPrincipal($identity)
if(-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Execute este instalador como administrador na mesma conta usada pelo PC Monitor.'}
$helper=Join-Path $PSScriptRoot 'sensors\PCMonitor.Sensors.exe'
if(-not (Test-Path -LiteralPath $helper)){throw 'O coletor não está no pacote. Extraia o ZIP inteiro ou compile com -SensorsDependency.'}
$DataRoot=[IO.Path]::GetFullPath($DataRoot)
$taskName='PCMonitor Hardware Sensors'
$existing=Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
if($existing){
 $owner=$existing.Principal.UserId
 if($owner -notmatch '^S-1-'){$owner=(New-Object Security.Principal.NTAccount($owner)).Translate([Security.Principal.SecurityIdentifier]).Value}
 if($owner -ne $identity.User.Value){throw 'Já existe uma tarefa de sensores pertencente a outra conta; ela não será alterada.'}
}
if(-not $PSCmdlet.ShouldProcess($DataRoot,'Configurar leitura local de sensores e tarefa elevada de logon; instalar PawnIO se solicitado')){return}
New-Item -ItemType Directory -Path $DataRoot -Force|Out-Null
$driver=Get-CimInstance Win32_SystemDriver -Filter "Name='PawnIO'" -ErrorAction SilentlyContinue
if(-not $driver){
 if(-not $InstallDriver){throw 'PawnIO não está instalado. Leia SENSORES.md e execute com -InstallDriver para autorizar o instalador oficial.'}
 $dependency=Join-Path $DataRoot 'dependencies'
 New-Item -ItemType Directory -Path $dependency -Force|Out-Null
 $installer=Join-Path $dependency 'PawnIO_setup-2.2.0.exe'
 Invoke-WebRequest -UseBasicParsing -Uri 'https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe' -OutFile $installer
 if((Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash -ne '1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032'){throw 'O hash do instalador oficial não corresponde à versão verificada.'}
 if((Get-AuthenticodeSignature -LiteralPath $installer).Status -ne 'Valid'){throw 'A assinatura digital do instalador não é válida.'}
 $process=Start-Process -FilePath $installer -ArgumentList '-install' -WindowStyle Hidden -PassThru -Wait
 if($process.ExitCode -ne 0){throw ('O instalador PawnIO retornou '+$process.ExitCode+'.')}
}
if($existing){Export-ScheduledTask -TaskName $taskName|Set-Content -LiteralPath (Join-Path $DataRoot 'sensor-task-before.xml') -Encoding UTF8}
$action=New-ScheduledTaskAction -Execute $helper -Argument ('--data-dir "'+$DataRoot+'"') -WorkingDirectory (Split-Path -Parent $helper)
$trigger=New-ScheduledTaskTrigger -AtLogOn -User $identity.Name
$taskPrincipal=New-ScheduledTaskPrincipal -UserId $identity.Name -LogonType Interactive -RunLevel Highest
$settings=New-ScheduledTaskSettingsSet -Hidden -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $taskPrincipal -Settings $settings -Description 'Leitura local de temperatura e RPM para o PC Monitor. Sem controle de fans; conta do usuário, sem SYSTEM.' -Force|Out-Null
Start-ScheduledTask -TaskName $taskName
Write-Output 'Coletor configurado. Abra Temperaturas e fans no PC Monitor e aguarde a primeira leitura.'
