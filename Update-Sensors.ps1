param([Parameter(Mandatory=$true)][string]$PlanPath,[switch]$Rollback)
$ErrorActionPreference='Stop'
$changed=$false;$wasRunning=$false;$task=$null;$statePath=Join-Path (Split-Path -Parent $PlanPath) 'sensor-task-state.json'
try {
 $plan=Get-Content -LiteralPath $PlanPath -Raw -Encoding UTF8|ConvertFrom-Json
 $identity=[Security.Principal.WindowsIdentity]::GetCurrent()
 if($identity.User.Value -ne $plan.user_sid){throw 'A atualização deve usar a mesma conta do PC Monitor.'}
 if(-not (New-Object Security.Principal.WindowsPrincipal($identity)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'É necessária permissão administrativa para atualizar a tarefa de sensores.'}
 $old=Join-Path (Split-Path -Parent $plan.old_executable) 'sensors\PCMonitor.Sensors.exe'
 $new=Join-Path $plan.target_root 'sensors\PCMonitor.Sensors.exe'
 $allowed=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\PCMonitor'
 $absolute=[IO.Path]::GetFullPath($plan.target_root)
 if(-not $absolute.StartsWith($allowed+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'Destino de atualização inválido.'}
 if(-not (Test-Path -LiteralPath $old) -or -not (Test-Path -LiteralPath $new)){throw 'Coletor esperado não encontrado.'}
 $task=Get-ScheduledTask -TaskName 'PCMonitor Hardware Sensors' -ErrorAction Stop
 $owner=$task.Principal.UserId
 if($owner -notmatch '^S-1-'){$owner=(New-Object Security.Principal.NTAccount($owner)).Translate([Security.Principal.SecurityIdentifier]).Value}
 if($owner -ne $identity.User.Value -or $task.Actions.Count -ne 1){throw 'A tarefa existente pertence a outra conta ou tem ações inesperadas.'}
 $action=$task.Actions[0]
 if($action.Execute -notin @($old,$new)){throw 'A tarefa existente aponta para outra instalação; nada foi alterado.'}
 $arguments='--data-dir "'+$plan.data_root+'"'
 if($action.Arguments -ne $arguments){throw 'A tarefa existente usa outra pasta de dados; nada foi alterado.'}
 if($Rollback){$state=Get-Content -LiteralPath $statePath -Raw|ConvertFrom-Json;$wasRunning=[bool]$state.WasRunning}
 else{$wasRunning=$task.State -eq 'Running';[pscustomobject]@{WasRunning=$wasRunning}|ConvertTo-Json|Set-Content -LiteralPath $statePath -Encoding UTF8}
 if($task.State -eq 'Running'){Stop-ScheduledTask -TaskName $task.TaskName;$deadline=(Get-Date).AddSeconds(15);do{Start-Sleep -Milliseconds 150;$task=Get-ScheduledTask -TaskName $task.TaskName}while($task.State -eq 'Running' -and (Get-Date) -lt $deadline);if($task.State -eq 'Running'){throw 'O coletor não encerrou a tempo.'}}
 $target=if($Rollback){$old}else{$new}
 $updated=New-ScheduledTaskAction -Execute $target -Argument $arguments -WorkingDirectory (Split-Path -Parent $target)
 Set-ScheduledTask -TaskName $task.TaskName -Action $updated|Out-Null
 $changed=$true
 if($wasRunning){Start-ScheduledTask -TaskName $task.TaskName}
 exit 0
}catch{
 if(-not $Rollback -and $task){try{if($changed){Stop-ScheduledTask -TaskName $task.TaskName -ErrorAction SilentlyContinue;$original=New-ScheduledTaskAction -Execute $old -Argument $arguments -WorkingDirectory (Split-Path -Parent $old);Set-ScheduledTask -TaskName $task.TaskName -Action $original|Out-Null};if($wasRunning){Start-ScheduledTask -TaskName $task.TaskName}}catch{}}
 $_.Exception.Message|Set-Content -LiteralPath (Join-Path (Split-Path -Parent $PlanPath) 'sensor-update-error.txt') -Encoding UTF8
 exit 1
}
