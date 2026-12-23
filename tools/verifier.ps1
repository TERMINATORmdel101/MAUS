# Vérification complète avant d'enregistrer : compile MAUS sans avertissement, lance toutes les séries de tests, puis répond
# « PRÊT » ou « PAS PRÊT » avec le nom des essais tombés. Même contrôle que .github/workflows/tests.yml. Ne change rien au PC.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\verifier.ps1
#
# Code de sortie : 0 = prêt, 1 = pas prêt. Détails : artifacts\verifier (dossier refait à chaque fois, jamais enregistré).
# Enregistré en UTF-8 avec BOM : sans lui, PowerShell 5.1 lit mal les accents.

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'artifacts\verifier'
$problems = @()

# dotnet écrit en UTF-8.
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false
Set-Location $root
if (Test-Path $out) { Remove-Item -Recurse -Force $out }
New-Item -ItemType Directory -Force $out | Out-Null

function Write-Verdict([string[]]$Reasons) {
    ''
    if ($Reasons.Count -eq 0) { 'PRÊT : tout compile sans avertissement et tous les tests passent.'; return }
    'PAS PRÊT :'
    $Reasons | ForEach-Object { "  - $_" }
    'Corriger la cause, jamais le test, puis relancer. Si un test semble faux, demander à l''auteur.'
    "Détails : $out"
}

# 1. Compilation, tout refait à chaque fois (--no-incremental) : un projet déjà compilé ne redonne pas ses avertissements.
'Compilation (quelques minutes)...'
$build = Join-Path $out 'compilation.log'
dotnet build Maus.slnx -c Release --no-incremental -warnaserror --disable-build-servers -nologo -v q | Out-File -Encoding utf8 $build
if ($LASTEXITCODE -ne 0) {
    $errors = @(Get-Content -Encoding UTF8 $build | Where-Object { $_ -match ': (error|warning) ' } |
        ForEach-Object { ($_ -replace '\s*\[[^\]]*\]\s*$', '').Trim().Replace("$root\", '') } | Select-Object -Unique)
    $errors | Select-Object -First 15 | ForEach-Object { "  $_" }
    if ($errors.Count -gt 15) { "  ... et $($errors.Count - 15) autre(s)" }
    $reason = "la compilation a échoué ($($errors.Count) erreur(s) ou avertissement(s)) ; les tests n'ont pas été lancés"
    if ($errors -match 'NU190[1-4]') {
        $reason += ". NU1901 à NU1904 : une bibliothèque a une faille connue. Ce n'est pas le code : changer sa version (CLAUDE.md, « Bibliothèque NuGet »), ou demander à l'auteur. Ne pas masquer l'alerte"
    }
    Write-Verdict @($reason)
    exit 1
}
'  compilé, aucun avertissement'

# 2. Tests : toutes les séries en même temps, chacune avec son fichier de résultats. Une série absente de Maus.slnx ou du dossier tests compte.
# Chaque série passe deux fois : avec le réglage régional de ce PC, et avec l'anglais des machines de GitHub (tests/UserDataOfTests.cs).
$cultures = [ordered]@{ '' = ''; '-en-US' = ', réglage anglais' }
$onDisk = @(Get-ChildItem tests -Recurse -Filter *.Tests.csproj | ForEach-Object { $_.FullName.Substring($root.Length + 1).Replace('\', '/') })
$inSolution = @([regex]::Matches((Get-Content -Raw -Encoding UTF8 Maus.slnx), 'Path="(tests/[^"]+\.csproj)"') | ForEach-Object { $_.Groups[1].Value })
$series = @($onDisk + $inSolution | Sort-Object -Unique)
if ($series.Count -eq 0) { $problems += 'aucune série de tests trouvée' }
'Tests (quelques minutes)...'
$running = @{}
foreach ($path in $series | Where-Object { $onDisk -contains $_ -and $inSolution -contains $_ }) {
    foreach ($culture in $cultures.Keys) {
        $name = [IO.Path]::GetFileNameWithoutExtension($path) + $culture
        $arguments = 'test "{0}" -c Release --no-build -nologo --logger "trx;LogFileName={1}.trx" --results-directory "{2}"' -f $path, $name, $out
        $env:MAUS_ESSAIS_CULTURE = $culture.TrimStart('-')
        $running["$path$culture"] = Start-Process dotnet -ArgumentList $arguments -NoNewWindow -PassThru -RedirectStandardOutput (Join-Path $out "$name.log") -RedirectStandardError (Join-Path $out "$name.erreurs.log")
        $null = $running["$path$culture"].Handle # Sans cette lecture, PowerShell 5.1 ne garde pas le code de sortie.
    }
}
$env:MAUS_ESSAIS_CULTURE = $null

foreach ($path in $series) {
    $name = [IO.Path]::GetFileNameWithoutExtension($path)
    if ($onDisk -notcontains $path -or $inSolution -notcontains $path) {
        $problems += "$name : la série manque dans Maus.slnx ou dans le dossier tests"
        continue
    }

    foreach ($culture in $cultures.Keys) {
        $name = [IO.Path]::GetFileNameWithoutExtension($path) + $culture
        $label = [IO.Path]::GetFileNameWithoutExtension($path) + $cultures[$culture]
        $running["$path$culture"].WaitForExit()
        $code = $running["$path$culture"].ExitCode
        $file = Join-Path $out "$name.trx"
        if (-not (Test-Path $file)) { $problems += "$label : aucun résultat, la série n'a pas tourné (voir $name.log)"; continue }
        try {
            $trx = New-Object System.Xml.XmlDocument
            $trx.Load($file)
            $counters = $trx.TestRun.ResultSummary.Counters
            $total = [int]$counters.total
            $passed = [int]$counters.passed
        }
        catch { $problems += "$label : résultat illisible (voir $name.log)"; continue }

        "  $label : $passed réussi(s) sur $total"
        if ($total -eq 0) { $problems += "$label : aucun test n'a tourné"; continue }
        if ($passed -ne $total) {
            $fallen = @($trx.TestRun.Results.ChildNodes | Where-Object { $_.outcome -ne 'Passed' } | ForEach-Object { $_.testName } | Sort-Object -Unique)
            $problems += "$label : $($total - $passed) essai(s) tombé(s) ou sauté(s)"
            $problems += @($fallen | Select-Object -First 20)
            if ($fallen.Count -gt 20) { $problems += "... et $($fallen.Count - 20) autre(s), voir $name.log" }
        }
        elseif ($code -ne 0) { $problems += "$label : la série s'est arrêtée avant la fin (code $code, voir $name.log)" }
    }
}

# 3. À savoir, sans bloquer.
$locks = @(git status --porcelain -- '*packages.lock.json')
if ($locks.Count -gt 0) {
    ''
    'À savoir : ces fichiers de bibliothèques ont changé. Normal seulement si une version a été changée exprès :'
    $locks | ForEach-Object { "  $_" }
}

Write-Verdict $problems
if ($problems.Count -gt 0) { exit 1 }
exit 0
