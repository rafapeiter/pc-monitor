param([Parameter(Mandatory=$true)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$releaseRoot=$PSScriptRoot
$releaseVersion=[Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $releaseRoot 'PCMonitor.exe')).FileVersion
$releaseVersion=([version]$releaseVersion).ToString(3)
$releaseOutput=[IO.Path]::GetFullPath($OutputDirectory)
$releaseFolder=Join-Path $releaseOutput ('PCMonitor-v'+$releaseVersion)
if(Test-Path -LiteralPath $releaseFolder){throw 'A pasta de saída já existe. Use uma pasta de saída nova.'}
New-Item -ItemType Directory -Path $releaseFolder -Force|Out-Null
# Only explicitly listed application files are distributed; never include local data.
$releaseFiles=@('PCMonitor.exe','PCMonitor.exe.config','PCMonitor.Core.dll','PCMonitor.Mcp.exe','PCMonitor.Mcp.exe.config','PCMonitor.Update.exe','PCMonitor.Update.exe.config','ModernWpf.dll','ModernWpf.Controls.dll','Dashboard.xaml','Install-Sensors.ps1','Update-Sensors.ps1','README.md','AJUDA.txt','ATUALIZACOES.md','SENSORES.md','NOVIDADES.txt','THIRD-PARTY.txt','MODERNWPF-LICENSE.txt','build.ps1','package.ps1')
foreach($releaseFile in $releaseFiles){Copy-Item -LiteralPath (Join-Path $releaseRoot $releaseFile) -Destination $releaseFolder}
foreach($releaseSubfolder in @('src','pt-BR','licenses','integration','sensors')){
 if(-not (Test-Path -LiteralPath (Join-Path $releaseRoot $releaseSubfolder))){throw ('Componente necessário ausente: '+$releaseSubfolder)}
 Copy-Item -LiteralPath (Join-Path $releaseRoot $releaseSubfolder) -Destination $releaseFolder -Recurse
}
if(-not (Test-Path -LiteralPath (Join-Path $releaseFolder 'sensors\PCMonitor.Sensors.exe'))){throw 'Compile o coletor de sensores antes de empacotar.'}
$releaseZip=Join-Path $releaseOutput ('PCMonitor-v'+$releaseVersion+'-win-x64.zip')
if(Test-Path -LiteralPath $releaseZip){throw 'O ZIP de saída já existe.'}
Compress-Archive -LiteralPath $releaseFolder -DestinationPath $releaseZip -CompressionLevel Optimal
$releaseHash=(Get-FileHash -LiteralPath $releaseZip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $releaseOutput ('PCMonitor-v'+$releaseVersion+'-SHA256SUMS.txt')),($releaseHash+'  '+[IO.Path]::GetFileName($releaseZip)+"`n"),(New-Object Text.UTF8Encoding($false)))
[pscustomobject]@{Version=$releaseVersion;ZIP=$releaseZip;SHA256=$releaseHash}
