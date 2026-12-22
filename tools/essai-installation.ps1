# Installe MAUS avec le fichier fabriqué, l'ouvre, le ferme, puis le désinstalle, sur une machine jetable de GitHub (travail
# « essai » de .github/workflows/build-installer.yml). Ailleurs, il refuse : il changerait les programmes de ce PC.
#
#   ./tools/essai-installation.ps1 -Dossier <dossier de l'installateur> [-Panne aucune | fichier-manquant | boite-erreur]
#
# Ce que cela prouve : l'installateur va au bout, MAUS.exe démarre et montre son écran de bienvenue, la désinstallation retire
# tout son dossier. Seule cette fenêtre est prouvée, avec les droits administrateur, sur Windows Server : ni la fenêtre
# principale, ni une correction, ni Windows 11.
#
# -Panne retire un fichier de MAUS après l'installation : l'essai doit alors échouer. À employer pour vérifier l'essai lui-même.
#
# Les fonctions qui décident sont essayées par InstallationTrialTests, qui charge ce fichier (« . fichier ») sans rien lancer.
# Enregistré en UTF-8 avec BOM : sans lui, PowerShell 5.1 lit mal les accents.
param([string]$Dossier, [string]$Panne)

$ErrorActionPreference = 'Stop'

# Langue que MAUS prend à sa première ouverture, d'après celle de Windows : mêmes choix que Texts.FromLanguage.
function Get-MausLanguage([string]$TwoLetters) {
    switch ($TwoLetters) {
        'fr' { 'fr' }
        'es' { 'es' }
        'de' { 'de' }
        'pt' { 'pt-BR' }
        default { 'en' }
    }
}

# Titre de l'écran de bienvenue dans une langue, lu dans le code de cette version : jamais recopié ici.
function Get-WelcomeTitle([string]$Root, [string]$Language) {
    $window = [IO.File]::ReadAllText((Join-Path $Root 'src\Maus.App\Views\WelcomeWindow.cs'))
    $found = [regex]::Matches($window, '(?m)^\s*Title = T\("([^"\\]+)"\);')
    if ($found.Count -ne 1) { throw "Titre de l'écran de bienvenue introuvable dans WelcomeWindow.cs ($($found.Count) trouvé(s))" }
    $title = $found[0].Groups[1].Value
    if ($Language -eq 'fr') { return $title }

    # Une ligne par texte. Pas de ConvertFrom-Json sur tout le fichier : il refuse deux textes qui ne diffèrent que par une majuscule.
    $translations = [IO.File]::ReadAllText((Join-Path $Root "src\Maus.Core\Localization\i18n\$Language.json"))
    $line = [regex]::Match($translations, '(?m)^\s*"' + [regex]::Escape($title) + '":\s*("(?:[^"\\]|\\.)+")')
    if (-not $line.Success) { throw "Titre de l'écran de bienvenue sans traduction ($Language)" }
    ConvertFrom-Json $line.Groups[1].Value
}

# Exactement ce titre, majuscules comprises : une boîte d'erreur de MAUS ou de son lanceur est aussi une fenêtre.
function Test-Title([string]$Title, [string]$Expected) {
    $Expected.Length -gt 0 -and [string]::Equals($Title, $Expected, [StringComparison]::Ordinal)
}

# Les deux dossiers des journaux d'erreurs : processus élevé, puis processus sans droits (CrashLog.cs).
function Get-LogFolder {
    Join-Path $env:ProgramData 'MAUS\logs'
    Join-Path $env:LOCALAPPDATA 'MAUS\logs'
}

function Get-ErrorFile([string[]]$Folders) {
    foreach ($folder in $Folders) {
        if (Test-Path -LiteralPath $folder) { Get-ChildItem -LiteralPath $folder -Filter 'erreur-*.txt' -File | ForEach-Object { $_.FullName } }
    }
}

function Test-Running($Process) { $null -ne $Process -and -not $Process.HasExited }

# Ce qui ne va pas, une phrase par raison ; rien si MAUS est ouvert sur son écran de bienvenue, sans erreur notée.
function Get-Problem([bool]$Running, $ExitCode, [string]$Title, [string]$Expected, [string[]]$ErrorFiles) {
    if (-not $Running) { "MAUS s'est arrêté tout seul (code $ExitCode)." }
    elseif (-not (Test-Title $Title $Expected)) {
        $seen = if ($Title) { "fenêtre « $Title »" } else { 'aucune fenêtre' }
        "L'écran de bienvenue n'est pas là. Attendu : « $Expected ». Vu : $seen."
    }

    if ($ErrorFiles) { "MAUS a noté une erreur : $(($ErrorFiles | Split-Path -Leaf) -join ', ')." }
}

# Fichier retiré par une panne provoquée ; rien sans panne. Sans hostfxr.dll, le lanceur (MausHost.cpp) montre une boîte d'erreur.
function Get-RemovedFile([string]$Name) {
    switch ($Name) {
        { $_ -in '', 'aucune' } { return }
        'fichier-manquant' { 'Maus.Core.dll' }
        'boite-erreur' { 'hostfxr.dll' }
        default { throw "Panne inconnue : $Name" }
    }
}

# Chargé par les essais : les fonctions seulement.
if ($MyInvocation.InvocationName -eq '.') { return }

# Variable posée par GitHub (« Variables reference », docs.github.com) : « github-hosted » = machine neuve, jetée ensuite.
if ($env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'Cet essai installe et retire MAUS : il ne tourne que sur une machine jetable de GitHub.' }

# Lance un programme et exige le code 0 avant la fin du délai : une boîte de dialogue que personne ne voit ne bloque rien.
function Invoke-Program([string]$File, [int]$Seconds) {
    $program = Start-Process -FilePath $File -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru
    $null = $program.Handle
    if (-not $program.WaitForExit($Seconds * 1000)) { throw "$(Split-Path -Leaf $File) : pas fini après $Seconds s" }
    if ($program.ExitCode -ne 0) { throw "$(Split-Path -Leaf $File) : code $($program.ExitCode)" }
}

try {
    $expected = Get-WelcomeTitle (Split-Path -Parent $PSScriptRoot) (Get-MausLanguage ([Globalization.CultureInfo]::CurrentUICulture.TwoLetterISOLanguageName))
    $removed = Get-RemovedFile $Panne

    # 1. Installer.
    $setup = @(Get-ChildItem -LiteralPath $Dossier -Filter 'MAUS-*-installation.exe' -File)
    if ($setup.Count -ne 1) { throw "Un seul installateur attendu dans $Dossier, $($setup.Count) trouvé(s)" }
    Invoke-Program $setup[0].FullName 300
    $installed = Join-Path $env:ProgramFiles 'MAUS'
    "Installé : $($setup[0].Name)"
    if ($removed) {
        Remove-Item -LiteralPath (Join-Path $installed $removed)
        "Panne provoquée : $removed retiré. L'essai doit échouer."
    }

    # 2. Ouvrir, comme un double-clic. Le lanceur livré retire lui-même les variables DOTNET_ (MausHost.cpp) et montre sa propre
    # boîte d'erreur, titrée « MAUS » : celle-ci ne ferait taire que le lanceur ordinaire de .NET, s'il était livré par erreur.
    $env:DOTNET_DISABLE_GUI_ERRORS = '1'
    $maus = Start-Process -FilePath (Join-Path $installed 'MAUS.exe') -PassThru
    $null = $maus.Handle

    # 3. Attendre l'écran de bienvenue, 60 s au plus. L'image de démarrage passe avant lui : un autre titre n'est jugé qu'à la fin.
    # 4. Dix secondes plus tard, tout doit encore être vrai.
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $opened = $false
    while ($true) {
        $maus.Refresh()
        $running = Test-Running $maus
        $title = if ($running) { $maus.MainWindowTitle } else { '' }
        $exitCode = if ($running) { $null } else { $maus.ExitCode }
        $errors = @(Get-ErrorFile (Get-LogFolder))
        $problems = @(Get-Problem $running $exitCode $title $expected $errors)
        if ($opened -or -not $running) { break }
        if ($problems.Count -eq 0) {
            "Écran de bienvenue ouvert après $([int]$watch.Elapsed.TotalSeconds) s : « $title »"
            $opened = $true
            Start-Sleep -Seconds 10
            continue
        }

        if ($watch.Elapsed.TotalSeconds -ge 60) { break }
        Start-Sleep -Seconds 1
    }

    if ($problems.Count -gt 0) {
        $errors | ForEach-Object { "----- $_"; Get-Content -LiteralPath $_ -Encoding UTF8 }
        throw ($problems -join ' ')
    }
    'Dix secondes plus tard : MAUS tourne toujours, aucune erreur notée.'

    # 5. Arrêter, puis désinstaller : ouvert, MAUS ferait refuser la désinstallation (AppMutex de MAUS.iss).
    $maus.Kill()
    if (-not $maus.WaitForExit(15000) -or (Get-Process -Name MAUS -ErrorAction SilentlyContinue)) { throw 'MAUS tourne encore après son arrêt' }
    Invoke-Program (Join-Path $installed 'unins000.exe') 120
    $watch.Restart()
    while ((Test-Path -LiteralPath $installed) -and $watch.Elapsed.TotalSeconds -lt 30) { Start-Sleep -Seconds 1 }
    if (Test-Path -LiteralPath $installed) { throw "La désinstallation a laissé : $((Get-ChildItem -LiteralPath $installed -Recurse -Name | Select-Object -First 10) -join ', ')" }
    'Désinstallé : le dossier de MAUS a disparu.'
}
catch {
    # Visible sur la page du passage, même quand l'essai ne bloque rien.
    "::error title=Essai de l'installateur::$($_.Exception.Message -replace '\s+', ' ')"
    exit 1
}
