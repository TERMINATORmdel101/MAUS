# Essai de la branche d'essai seulement : installe la version publiée, passe à la version fabriquée par-dessus, la compare à une
# installation neuve, l'ouvre, lance le benchmark sans carte graphique, puis désinstalle. Machine jetable de GitHub uniquement.
#   ./tools/essai-mise-a-jour.ps1 -Ancienne <dossier> -Nouvelle <dossier>
param([string]$Ancienne, [string]$Nouvelle)

$ErrorActionPreference = 'Stop'
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'Cet essai installe et retire MAUS : il ne tourne que sur une machine jetable de GitHub.' }
. (Join-Path $PSScriptRoot 'essai-installation.ps1')

$installed = Join-Path $env:ProgramFiles 'MAUS'
$data = Join-Path $env:LOCALAPPDATA 'MAUS'
$ecarts = [Collections.Generic.List[string]]::new()

function Invoke-Silent([string]$File, [int]$Seconds) {
    $program = Start-Process -FilePath $File -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru
    $null = $program.Handle
    if (-not $program.WaitForExit($Seconds * 1000)) { throw "$(Split-Path -Leaf $File) : pas fini après $Seconds s" }
    if ($program.ExitCode -ne 0) { throw "$(Split-Path -Leaf $File) : code $($program.ExitCode)" }
}

function Get-Setup([string]$Folder) {
    $setup = @(Get-ChildItem -LiteralPath $Folder -Filter 'MAUS-*-installation.exe' -File)
    if ($setup.Count -ne 1) { throw "Un seul installateur attendu dans $Folder, $($setup.Count) trouvé(s)" }
    $setup[0]
}

# Chemin relatif -> empreinte, sans le désinstallateur (il change à chaque installation).
function Get-Content2([string]$Folder) {
    $table = @{}
    Get-ChildItem -LiteralPath $Folder -Recurse -File | Where-Object { $_.Name -notlike 'unins*' } | ForEach-Object {
        $table[$_.FullName.Substring($Folder.Length + 1)] = (Get-FileHash -Algorithm SHA256 -LiteralPath $_.FullName).Hash
    }
    $table
}

function Open-Maus([string]$Step) {
    $env:DOTNET_DISABLE_GUI_ERRORS = '1'
    $before = @(Get-ErrorFile (Get-LogFolder)).Count
    $maus = Start-Process -FilePath (Join-Path $installed 'MAUS.exe') -PassThru
    $null = $maus.Handle
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $title = ''
    while ($watch.Elapsed.TotalSeconds -lt 60 -and -not $maus.HasExited) {
        $maus.Refresh()
        if ($maus.MainWindowTitle) { $title = $maus.MainWindowTitle }
        if ($title -and $watch.Elapsed.TotalSeconds -ge 15) { break }
        Start-Sleep -Milliseconds 500
    }
    $errors = @(Get-ErrorFile (Get-LogFolder))
    "$Step : fenêtre « $title » après $([int]$watch.Elapsed.TotalSeconds) s, arrêté tout seul : $($maus.HasExited), erreurs notées : $($errors.Count - $before)"
    if ($maus.HasExited -or -not $title -or $errors.Count -gt $before) {
        $ecarts.Add("$Step : MAUS ne s'ouvre pas bien")
        $errors | ForEach-Object { "----- $_"; Get-Content -LiteralPath $_ -Encoding UTF8 | Select-Object -First 40 }
    }
    if (-not $maus.HasExited) { $maus.Kill(); $null = $maus.WaitForExit(15000) }
}

$old = Get-Setup $Ancienne
$new = Get-Setup $Nouvelle
"Avant : $($old.Name) $([math]::Round($old.Length / 1MB, 1)) Mo ; après : $($new.Name) $([math]::Round($new.Length / 1MB, 1)) Mo"

# 1. L'ancienne version, ouverte une fois ; des données de la personne à retrouver ensuite.
Invoke-Silent $old.FullName 300
"Installé : $((Get-Item (Join-Path $installed 'MAUS.exe')).VersionInfo.FileVersion)"
Open-Maus 'Ancienne version'
$null = New-Item -ItemType Directory -Force (Join-Path $data 'bench-shaders')
Set-Content -LiteralPath (Join-Path $data 'essai-a-garder.txt') -Value 'à garder'
$dataBefore = @(Get-ChildItem -LiteralPath $data -Recurse -File | ForEach-Object { $_.FullName.Substring($data.Length + 1) })
"Données de la personne avant : $($dataBefore -join ', ')"

# 2. La nouvelle par-dessus.
$watch = [Diagnostics.Stopwatch]::StartNew()
Invoke-Silent $new.FullName 600
"Mise à jour faite en $([int]$watch.Elapsed.TotalSeconds) s : $((Get-Item (Join-Path $installed 'MAUS.exe')).VersionInfo.FileVersion)"
$updated = Get-Content2 $installed
"Installé : $($updated.Count) fichiers, $([math]::Round(((Get-ChildItem -LiteralPath $installed -Recurse -File | Measure-Object Length -Sum).Sum) / 1MB, 1)) Mo"
foreach ($file in $dataBefore) { if (-not (Test-Path -LiteralPath (Join-Path $data $file))) { $ecarts.Add("donnée perdue pendant la mise à jour : $file") } }
Open-Maus 'Mise à jour'

# 3. Le benchmark sur une machine sans carte graphique : il doit s'arrêter seul, avec un code expliqué, jamais avec un score.
$bench = Start-Process -FilePath (Join-Path $installed 'MAUS.exe') -ArgumentList '--benchmark', '--only', 'demo', '--auto-close', '--lang', 'fr' -PassThru
$null = $bench.Handle
if ($bench.WaitForExit(120000)) { "Benchmark sans carte graphique : code $($bench.ExitCode) (7 = aucune carte utilisable)"; if ($bench.ExitCode -ne 7) { $ecarts.Add("benchmark sans carte : code $($bench.ExitCode) au lieu de 7") } }
else { $bench.Kill(); $ecarts.Add('benchmark sans carte : toujours ouvert après deux minutes') }

# 4. Désinstaller : tout le dossier part, les données restent.
Invoke-Silent (Join-Path $installed 'unins000.exe') 180
$watch.Restart()
while ((Test-Path -LiteralPath $installed) -and $watch.Elapsed.TotalSeconds -lt 30) { Start-Sleep -Seconds 1 }
if (Test-Path -LiteralPath $installed) { $ecarts.Add("la désinstallation a laissé : $((Get-ChildItem -LiteralPath $installed -Recurse -Name | Select-Object -First 10) -join ', ')") }
if (-not (Test-Path -LiteralPath (Join-Path $data 'essai-a-garder.txt'))) { $ecarts.Add('la désinstallation a effacé les données de la personne') }

# 5. Une installation neuve doit donner exactement les mêmes fichiers que la mise à jour.
Invoke-Silent $new.FullName 600
$fresh = Get-Content2 $installed
foreach ($file in $fresh.Keys) { if (-not $updated.ContainsKey($file)) { $ecarts.Add("absent après la mise à jour : $file") } elseif ($updated[$file] -ne $fresh[$file]) { $ecarts.Add("différent après la mise à jour : $file") } }
foreach ($file in $updated.Keys) { if (-not $fresh.ContainsKey($file)) { $ecarts.Add("resté de l'ancienne version : $file") } }
"Installation neuve : $($fresh.Count) fichiers ; mise à jour : $($updated.Count) fichiers"
Invoke-Silent (Join-Path $installed 'unins000.exe') 180

if ($ecarts.Count) { $ecarts | Select-Object -First 30 | ForEach-Object { "::error title=Mise à jour::$_" }; exit 1 }
'TOUT EST BON : mise à jour, ouverture, benchmark sans carte, désinstallation.'
