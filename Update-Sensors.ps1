param([Parameter(Mandatory=$true)][string]$PlanPath,[switch]$Rollback)
$ErrorActionPreference='Stop'
$changed=$false;$wasRunning=$false;$task=$null;$statePath=Join-Path (Split-Path -Parent $PlanPath) 'sensor-task-state.json'
function Stop-Collector {
 $previous=@(Get-Process -Name PCMonitor.Sensors -ErrorAction SilentlyContinue|Where-Object {$_.Path -in @($old,$new)})
 Stop-ScheduledTask -TaskName $task.TaskName
 foreach($process in $previous){try{if(-not $process.WaitForExit(15000)){throw 'O processo do coletor não encerrou a tempo.'}}finally{$process.Dispose()}}
 $deadline=(Get-Date).AddSeconds(15)
 do{$current=Get-ScheduledTask -TaskName $task.TaskName;if($current.State -ne 'Running'){return};Start-Sleep -Milliseconds 150}while((Get-Date) -lt $deadline)
 throw 'A tarefa do coletor não encerrou a tempo.'
}
function Start-Collector {
 $started=[DateTime]::UtcNow
 Start-ScheduledTask -TaskName $task.TaskName
 do{
  Start-Sleep -Milliseconds 300
  $current=Get-ScheduledTask -TaskName $task.TaskName
  $sample=Get-Item -LiteralPath (Join-Path $plan.data_root 'sensors-current.json') -ErrorAction SilentlyContinue
  if($current.State -eq 'Running' -and $sample -and $sample.LastWriteTimeUtc -ge $started){return}
  if($current.State -ne 'Running' -and ([DateTime]::UtcNow-$started).TotalSeconds -gt 3){throw 'O coletor encerrou antes de confirmar uma leitura.'}
 }while(([DateTime]::UtcNow-$started).TotalSeconds -lt 25)
 throw 'O coletor não confirmou uma leitura após a atualização.'
}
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
 if($task.State -eq 'Running'){Stop-Collector}
 $target=if($Rollback){$old}else{$new}
 $updated=New-ScheduledTaskAction -Execute $target -Argument $arguments -WorkingDirectory (Split-Path -Parent $target)
 Set-ScheduledTask -TaskName $task.TaskName -Action $updated|Out-Null
 $changed=$true
 if($wasRunning){Start-Collector}
 exit 0
}catch{
 if(-not $Rollback -and $task){try{if($changed){Stop-Collector;$original=New-ScheduledTaskAction -Execute $old -Argument $arguments -WorkingDirectory (Split-Path -Parent $old);Set-ScheduledTask -TaskName $task.TaskName -Action $original|Out-Null};if($wasRunning){Start-Collector}}catch{}}
 $_.Exception.Message|Set-Content -LiteralPath (Join-Path (Split-Path -Parent $PlanPath) 'sensor-update-error.txt') -Encoding UTF8
 exit 1
}
