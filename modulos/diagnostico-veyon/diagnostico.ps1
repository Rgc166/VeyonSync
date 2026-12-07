#requires -Version 5.1
# Diagnóstico do Veyon — módulo do Toolkit do Veyon Sync (2.2.4).
# SOMENTE LEITURA: consulta serviços, portas, versões e rede; não muda nada no computador.
# Salva o relatório na Área de Trabalho e abre no Bloco de Notas.
param([switch]$NoOpen, [string]$OutDir = '')
$ErrorActionPreference = 'Continue'
$Host.UI.RawUI.WindowTitle = 'Veyon Sync — Diagnóstico do Veyon'

$lines = New-Object System.Collections.Generic.List[string]
$problems = 0
function Line([string]$t = '') { $lines.Add($t); Write-Host $t }
function Check([string]$name, [bool]$ok, [string]$detail, [switch]$Warn) {
    $mark = if ($ok) { '[ OK ]' } elseif ($Warn) { '[AVISO]' } else { '[FALHA]' }
    $color = if ($ok) { 'Green' } elseif ($Warn) { 'Yellow' } else { 'Red' }
    if (-not $ok) { $script:problems++ }
    $t = '{0,-8} {1,-34} {2}' -f $mark, $name, $detail
    $lines.Add($t); Write-Host $t -ForegroundColor $color
}
function Svc([string]$name) {
    $s = Get-Service -Name $name -ErrorAction SilentlyContinue
    if (-not $s) { return $null }
    return $s
}
function FileVer([string]$path) {
    try { return (Get-Item $path -ErrorAction Stop).VersionInfo.ProductVersion -replace '\+.*$', '' } catch { return '' }
}
function Listening([int]$port) {
    try { return [bool](Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction Stop) } catch { return $false }
}

Line 'VEYON SYNC — DIAGNÓSTICO DO VEYON'
Line ("Computador: {0}   Usuário: {1}   Data: {2:dd/MM/yyyy HH:mm}" -f $env:COMPUTERNAME, $env:USERNAME, (Get-Date))
$os = Get-CimInstance Win32_OperatingSystem -ErrorAction SilentlyContinue
if ($os) { Line ("Windows: {0} (build {1})" -f $os.Caption, $os.BuildNumber) }
Line ''

# ---------------------------------------------------------------- Veyon
Line '== VEYON'
$veyonDir = @("$env:ProgramFiles\Veyon", "${env:ProgramFiles(x86)}\Veyon") | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
if ($veyonDir) {
    Check 'Veyon instalado' $true "$veyonDir (versão $(FileVer (Join-Path $veyonDir 'veyon-cli.exe')))"
    foreach ($exe in 'veyon-master.exe', 'veyon-configurator.exe', 'veyon-cli.exe', 'veyon-wcli.exe') {
        Check "  $exe" (Test-Path (Join-Path $veyonDir $exe)) $(if (Test-Path (Join-Path $veyonDir $exe)) { 'encontrado' } else { 'não encontrado' }) -Warn
    }
} else {
    Check 'Veyon instalado' $false 'pasta do Veyon não encontrada em Arquivos de Programas'
}
$vs = Svc 'VeyonService'
if ($vs) { Check 'Serviço do Veyon (VeyonService)' ($vs.Status -eq 'Running') ("{0} · início {1}" -f $vs.Status, $vs.StartType) }
else { Check 'Serviço do Veyon (VeyonService)' $false 'não instalado' }
Check 'Porta 11100 (Veyon Server)' (Listening 11100) $(if (Listening 11100) { 'escutando' } else { 'não está escutando (normal no computador do professor sem o Veyon Server)' }) -Warn
Line ''

# ---------------------------------------------------------------- Veyon Sync
Line '== VEYON SYNC'
$root = Join-Path $env:ProgramFiles 'VeyonSync'
$thc = Join-Path $root 'Teacher\VeyonSync.Teacher.exe'
$std = Join-Path $root 'Student\VeyonSync.Student.exe'
$roles = 0
if (Test-Path $thc) {
    $roles++
    Check 'Veyon Sync THC (professor)' $true ("versão {0}" -f (FileVer $thc))
    $s = Svc 'VeyonSyncTeacher'
    Check '  Serviço VeyonSyncTeacher' ($s -and $s.Status -eq 'Running') $(if ($s) { "{0} · início {1}" -f $s.Status, $s.StartType } else { 'não instalado' })
    Check '  Porta 5443 (alunos -> professor)' (Listening 5443) $(if (Listening 5443) { 'escutando' } else { 'não está escutando: os alunos não conseguem se comunicar' })
    $panel = Join-Path $root 'Teacher\App\VeyonSync.Teacher.Panel.exe'
    Check '  Quick Panel' (Test-Path $panel) $(if (Test-Path $panel) { 'instalado' } else { 'não encontrado' }) -Warn
}
if (Test-Path $std) {
    $roles++
    Check 'Veyon Sync STD (aluno)' $true ("versão {0}" -f (FileVer $std))
    $s = Svc 'VeyonSyncStudent'
    Check '  Serviço VeyonSyncStudent' ($s -and $s.Status -eq 'Running') $(if ($s) { "{0} · início {1}" -f $s.Status, $s.StartType } else { 'não instalado' })
}
if ($roles -eq 0) { Check 'Veyon Sync' $false 'nem o THC nem o STD estão instalados neste computador' }
# O registro em ProgramData só é legível por administradores: a pasta de programas basta para saber se está instalado.
$tkDir = Join-Path $env:ProgramFiles 'VeyonSync ToolKit\app'
$tkConsole = Join-Path $tkDir 'VeyonSync.ToolKit.Console.exe'
$tkService = Join-Path $tkDir 'VeyonSync.ToolKit.Service.exe'
if (Test-Path $tkConsole) { Check 'Extensão VeyonSync ToolKit' $true ("versão {0} · Teacher Console" -f (FileVer $tkConsole)) }
elseif (Test-Path $tkService) { Check 'Extensão VeyonSync ToolKit' $true ("versão {0} · perfil aluno" -f (FileVer $tkService)) }
else { Line ('{0,-8} {1,-34} {2}' -f '[ -- ]', 'Extensão VeyonSync ToolKit', 'não instalada (opcional)') }
$s = Svc 'VeyonSyncToolKit'
if ($s) { Check '  Serviço VeyonSyncToolKit' ($s.Status -eq 'Running') ("{0} · início {1}" -f $s.Status, $s.StartType) -Warn }
Line ''

# ---------------------------------------------------------------- Rede
Line '== REDE'
$ips = Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object { $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.254.*' }
if ($ips) { foreach ($ip in $ips) { Check ("  Endereço ({0})" -f $ip.InterfaceAlias) $true ("{0}/{1}" -f $ip.IPAddress, $ip.PrefixLength) } }
else { Check 'Endereço IPv4' $false 'nenhum endereço de rede válido' }
$gw = Get-NetRoute -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue | Sort-Object RouteMetric | Select-Object -First 1
if ($gw) {
    $ping = Test-Connection -ComputerName $gw.NextHop -Count 1 -Quiet -ErrorAction SilentlyContinue
    Check 'Gateway' $ping ("{0} {1}" -f $gw.NextHop, $(if ($ping) { 'responde' } else { 'não responde ao ping (pode estar bloqueado)' })) -Warn
} else { Check 'Gateway' $false 'sem rota padrão' -Warn }
$fw = Get-NetFirewallProfile -ErrorAction SilentlyContinue
if ($fw) { Line ('{0,-8} {1,-34} {2}' -f '[INFO]', 'Firewall do Windows', (($fw | ForEach-Object { "$($_.Name): $(if ($_.Enabled) { 'ligado' } else { 'desligado' })" }) -join ' · ')) }
Line ''

# ---------------------------------------------------------------- Disco
Line '== DISCO'
$c = Get-CimInstance Win32_LogicalDisk -Filter "DeviceID='C:'" -ErrorAction SilentlyContinue
if ($c) {
    $free = [math]::Round($c.FreeSpace / 1GB, 1); $pct = [math]::Round(100 * $c.FreeSpace / $c.Size)
    Check 'Espaço livre em C:' ($pct -ge 10) ("{0} GB livres ({1}%)" -f $free, $pct) -Warn
}
Line ''

# ---------------------------------------------------------------- Resumo
$summary = if ($problems -eq 0) { 'RESUMO: nenhum problema encontrado.' } else { "RESUMO: $problems item(ns) com falha ou aviso — veja as linhas marcadas acima." }
Line $summary
$desk = if ($OutDir) { $OutDir } else { [Environment]::GetFolderPath('Desktop') }
if (-not (Test-Path $desk)) { $desk = $env:TEMP }
$file = Join-Path $desk ("diagnostico-veyon_{0}_{1:yyyyMMdd-HHmm}.txt" -f $env:COMPUTERNAME, (Get-Date))
$lines | Set-Content -Path $file -Encoding UTF8
Write-Host ''
Write-Host "Relatório salvo em: $file" -ForegroundColor Cyan
if (-not $NoOpen) {
    Start-Process notepad.exe -ArgumentList "`"$file`""
    Write-Host 'Pressione Enter para fechar esta janela.'
    [void][Console]::ReadLine()
}
