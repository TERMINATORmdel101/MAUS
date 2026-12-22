# Contrôle d'une version avant ou après sa publication : les trois fichiers sont là, leurs empreintes sont justes, l'installateur
# porte le bon numéro, sa provenance est celle du dépôt, et la liste des pilotes graphiques a été relue. Le script LIT et COMPARE :
# il ne crée aucune page, n'envoie rien, ne change rien dans le dépôt. Les fichiers qu'il récupère de la page publique vont dans un
# dossier temporaire qu'il efface à la fin.
#
#   Avant de créer la page : les trois fichiers du workflow « Installateur » (gh run download), le jour de la publication
#     powershell -NoProfile -ExecutionPolicy Bypass -File tools\verifier-publication.ps1 -Dossier C:\chemin\MAUS-installation
#   Après : la page publique de la version (par défaut, la version de Directory.Build.props)
#     powershell -NoProfile -ExecutionPolicy Bypass -File tools\verifier-publication.ps1 -Version 0.8.8.1
#
# Options : -Version X.Y.Z (sinon Directory.Build.props) ; -Dossier (fichiers déjà téléchargés : aucune page n'est lue) ;
# -SansProvenance (saute « gh attestation verify » ; sans gh connecté, la provenance reste « indéterminée »).
#
# Chaque contrôle finit par OK, ÉCHEC ou INDÉTERMINÉ (lecture impossible : réseau coupé, gh non connecté). Un INDÉTERMINÉ n'est jamais
# compté comme une réussite. Code de sortie : 0 = tout est OK ; 1 = au moins un ÉCHEC ; 2 = aucun échec, mais au moins un INDÉTERMINÉ.
# Même famille : tools\fiches-winget.ps1 (fiches de winget). Enregistré en UTF-8 avec BOM : sans lui, PowerShell 5.1 lit mal les accents.

[CmdletBinding()]
param(
    [string]$Version,
    [string]$Dossier,
    [switch]$SansProvenance
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$repo = 'TERMINATORmdel101/MAUS'
$script:ok = 0
$script:failed = @()
$script:unknown = @()
$temp = $null

function Add-Result([string]$State, [string]$Text) {
    switch ($State) {
        'OK' { $script:ok++; "  OK          $Text" }
        'ECHEC' { $script:failed += $Text; "  ÉCHEC       $Text" }
        default { $script:unknown += $Text; "  INDÉTERMINÉ $Text" }
    }
}

# Lance un programme sans que PowerShell 5.1 transforme ce qu'il écrit sur sa sortie d'erreur en faute. Rend le code, la sortie et l'erreur.
function Invoke-Program([string]$File, [string[]]$Arguments) {
    $out = [IO.Path]::GetTempFileName()
    $err = [IO.Path]::GetTempFileName()
    try {
        $quoted = ($Arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
        $p = Start-Process -FilePath $File -ArgumentList $quoted -NoNewWindow -Wait -PassThru -RedirectStandardOutput $out -RedirectStandardError $err
        [pscustomobject]@{
            Code = $p.ExitCode
            Output = [IO.File]::ReadAllText($out)
            Error = [IO.File]::ReadAllText($err)
        }
    }
    finally { Remove-Item -Force $out, $err -ErrorAction SilentlyContinue }
}

if (-not $Version) {
    $props = Get-Content -Raw -Encoding UTF8 (Join-Path $root 'Directory.Build.props')
    if ($props -match '<Version>([^<]+)</Version>') { $Version = $Matches[1].Trim() }
    else { throw 'Version introuvable dans Directory.Build.props : donner -Version.' }
}
if ($Version -notmatch '^\d+\.\d+\.\d+(\.\d+)?$') { throw "Numéro de version inattendu : $Version" }
$installer = "MAUS-$Version-installation.exe"
$expected = @($installer, "$installer.sha256", "MAUS-$Version-programme.sha256")
$beforePage = [bool]$Dossier
$mode = if ($beforePage) { "fichiers de $Dossier (avant la page publique)" } else { "page publique de la version $Version" }
"Contrôle de la version $Version : $mode"
''

try {
    # 1. Où sont les fichiers ?
    $dir = $Dossier
    $assets = @{}
    $notDownloaded = @{}
    if (-not $beforePage) {
        $page = $null
        try {
            $page = Invoke-RestMethod -Uri "https://api.github.com/repos/$repo/releases/tags/$Version" -Headers @{ 'User-Agent' = 'verifier-publication' } -TimeoutSec 60
        }
        catch {
            $status = $null
            if ($_.Exception.Response) { $status = [int]$_.Exception.Response.StatusCode }
            if ($status -eq 404) { Add-Result 'ECHEC' "aucune page publique pour la version $Version" }
            else { Add-Result 'INDETERMINE' "la page publique de la version $Version n'a pas pu être lue ($($_.Exception.Message))" }
        }
        if ($page) {
            if ($page.draft) { Add-Result 'ECHEC' 'la page est encore un brouillon' } else { Add-Result 'OK' 'la page est publiée' }
            if ($page.prerelease) { Add-Result 'ECHEC' 'la page est marquée « pre-release »' } else { Add-Result 'OK' 'la page n''est pas marquée « pre-release »' }
            if ($page.PSObject.Properties.Name -contains 'immutable') {
                if ($page.immutable) { '  À savoir    la page est figée (immutable)' } else { '  À savoir    la page n''est pas figée : un fichier faux se corrige par une nouvelle version' }
            }
            foreach ($a in $page.assets) { $assets[$a.name] = $a }
            $temp = Join-Path ([IO.Path]::GetTempPath()) ('verifier-publication-' + [guid]::NewGuid().ToString('N'))
            New-Item -ItemType Directory -Force $temp | Out-Null
            $dir = $temp
            foreach ($name in $expected) {
                if ($assets.ContainsKey($name)) {
                    try { Invoke-WebRequest -Uri $assets[$name].browser_download_url -OutFile (Join-Path $temp $name) -TimeoutSec 600 -UseBasicParsing }
                    catch {
                        # Un téléchargement coupé n'est ni « absent » (la page l'a) ni réussi : le fichier partiel est retiré.
                        Remove-Item -LiteralPath (Join-Path $temp $name) -Force -ErrorAction SilentlyContinue
                        $notDownloaded[$name] = $true
                        Add-Result 'INDETERMINE' "$name n'a pas pu être téléchargé ($($_.Exception.Message))"
                    }
                }
            }
        }
    }

    if ($dir) {
        # 2. Les trois fichiers.
        foreach ($name in $expected) {
            $file = Join-Path $dir $name
            if ($notDownloaded.ContainsKey($name)) { continue }
            if (-not (Test-Path -LiteralPath $file)) { Add-Result 'ECHEC' "fichier absent : $name" }
            elseif ((Get-Item -LiteralPath $file).Length -eq 0) { Add-Result 'ECHEC' "fichier vide : $name" }
            else { Add-Result 'OK' "présent : $name" }
        }

        # 3. L'empreinte de l'installateur : celle du fichier .sha256, et celle que GitHub dit avoir reçue (page publique).
        $exe = Join-Path $dir $installer
        $exeHashFile = Join-Path $dir "$installer.sha256"
        if ((Test-Path -LiteralPath $exe) -and (Test-Path -LiteralPath $exeHashFile)) {
            $computed = (Get-FileHash -Algorithm SHA256 -LiteralPath $exe).Hash
            $line = (Get-Content -Encoding UTF8 -LiteralPath $exeHashFile | Where-Object { $_.Trim() } | Select-Object -First 1)
            if ($line -match '^([0-9A-Fa-f]{64})\s+(\S+)\s*$') {
                if ($Matches[2] -ne $installer) { Add-Result 'ECHEC' "$installer.sha256 parle d'un autre fichier : $($Matches[2])" }
                elseif ($Matches[1] -ne $computed) { Add-Result 'ECHEC' "l'empreinte écrite dans $installer.sha256 n'est pas celle du fichier" }
                else { Add-Result 'OK' "empreinte de l'installateur : $computed" }
            }
            else { Add-Result 'ECHEC' "$installer.sha256 n'a pas la forme « empreinte  nom »" }
            if ($assets.ContainsKey($installer) -and ($assets[$installer].PSObject.Properties.Name -contains 'digest') -and $assets[$installer].digest) {
                if ($assets[$installer].digest -eq "sha256:$($computed.ToLowerInvariant())") { Add-Result 'OK' 'l''empreinte reçue par GitHub est la même' }
                else { Add-Result 'ECHEC' "GitHub annonce une autre empreinte pour l'installateur : $($assets[$installer].digest)" }
            }

            # Le numéro écrit dans l'installateur (Inno Setup, VersionInfoProductVersion).
            $productVersion = (Get-Item -LiteralPath $exe).VersionInfo.ProductVersion
            if (-not $productVersion) { Add-Result 'INDETERMINE' "le numéro de version écrit dans $installer n'a pas pu être lu" }
            elseif ($productVersion.Trim() -eq $Version) { Add-Result 'OK' "l'installateur porte le numéro $Version" }
            else { Add-Result 'ECHEC' "l'installateur porte le numéro $productVersion, pas $Version" }
        }

        # 4. L'empreinte du programme (affichée par « Vérifier mon installation »).
        $programFile = Join-Path $dir "MAUS-$Version-programme.sha256"
        if (Test-Path -LiteralPath $programFile) {
            $line = (Get-Content -Encoding UTF8 -LiteralPath $programFile | Where-Object { $_.Trim() } | Select-Object -First 1)
            if ($line -match '^[0-9A-Fa-f]{64}\s+MAUS\.dll\s*$') { Add-Result 'OK' 'empreinte du programme : forme juste (MAUS.dll)' }
            else { Add-Result 'ECHEC' "MAUS-$Version-programme.sha256 n'a pas la forme « empreinte  MAUS.dll »" }
        }

        # 5. La provenance : fabriqué par le workflow du dépôt, à partir du bon commit.
        if ($SansProvenance) { Add-Result 'INDETERMINE' 'provenance non contrôlée (option -SansProvenance)' }
        elseif (-not (Test-Path -LiteralPath $exe)) { Add-Result 'INDETERMINE' 'provenance non contrôlée : installateur absent' }
        elseif (-not (Get-Command gh -ErrorAction SilentlyContinue)) { Add-Result 'INDETERMINE' 'provenance non contrôlée : gh (GitHub CLI) n''est pas installé' }
        else {
            # Même avec GH_TOKEN ou GITHUB_TOKEN : « gh auth status » dit si le jeton est accepté, une variable seule ne prouve rien.
            $connected = (Invoke-Program 'gh' @('auth', 'status')).Code -eq 0
            if (-not $connected) { Add-Result 'INDETERMINE' 'provenance non contrôlée : gh n''est pas connecté, ou son jeton est refusé (gh auth login, ou la variable GH_TOKEN)' }
            else {
                $verify = Invoke-Program 'gh' @('attestation', 'verify', $exe, '-R', $repo, '--format', 'json')
                $reason = ($verify.Error + $verify.Output).Trim()
                if ($verify.Code -ne 0) {
                    # ÉCHEC seulement si gh dit que l'attestation manque ou ne correspond pas ; réseau coupé, jeton refusé,
                    # commande inconnue d'une vieille version de gh : INDÉTERMINÉ, avec le message de gh.
                    if ($reason -match '(?i)no attestations? found|no matching attestations?|verification failed|failed to verify|did not verify|does not match|not match') { Add-Result 'ECHEC' "gh attestation verify refuse $installer : $reason" }
                    else { Add-Result 'INDETERMINE' "provenance non contrôlée : gh attestation verify n'a pas pu conclure ($reason)" }
                }
                else {
                    Add-Result 'OK' "provenance vérifiée par gh attestation verify ($repo)"
                    $commit = $null
                    try { $commit = @($verify.Output | ConvertFrom-Json)[0].verificationResult.signature.certificate.sourceRepositoryDigest }
                    catch { $commit = $null }
                    $refs = if ($beforePage) { @('refs/heads/main') } else { @("refs/tags/$Version", "refs/tags/$Version^{}") }
                    $remote = [pscustomobject]@{ Code = 1; Output = ''; Error = '' }
                    if (Get-Command git -ErrorAction SilentlyContinue) {
                        try { $remote = Invoke-Program 'git' (@('ls-remote', "https://github.com/$repo.git") + $refs) } catch { $remote = [pscustomobject]@{ Code = 1; Output = ''; Error = '' } }
                    }
                    $lines = @($remote.Output -split "`n" | Where-Object { $_.Trim() } | ForEach-Object { ($_ -split '\s+')[0] })
                    $wanted = if ($lines.Count -gt 0) { $lines[$lines.Count - 1] } else { $null }
                    $what = if ($beforePage) { 'la branche main' } else { "l'étiquette $Version" }
                    if (-not $commit) { Add-Result 'INDETERMINE' 'le commit de l''attestation n''a pas pu être lu dans la réponse de gh' }
                    elseif ($remote.Code -ne 0 -or -not $wanted) { Add-Result 'INDETERMINE' "le commit de $what n'a pas pu être lu sur GitHub" }
                    elseif ($commit -eq $wanted) { Add-Result 'OK' "l'attestation vient du commit de $what ($commit)" }
                    else { Add-Result 'ECHEC' "l'attestation vient du commit $commit, mais $what est au commit $wanted" }
                }
            }
        }
    }

    # 6. Le numéro du dépôt, avant la page : la version que l'on s'apprête à publier est celle du code.
    if ($beforePage) {
        $props = Get-Content -Raw -Encoding UTF8 (Join-Path $root 'Directory.Build.props')
        if ($props -match '<Version>([^<]+)</Version>' -and $Matches[1].Trim() -eq $Version) { Add-Result 'OK' "Directory.Build.props porte aussi $Version" }
        else { Add-Result 'ECHEC' "Directory.Build.props ne porte pas $Version" }
    }

    # 7. La relecture des pilotes graphiques (CLAUDE.md : le jour même ; passé catalogMaxAgeDays, MAUS ne dit plus « à jour »).
    $catalogFile = Join-Path $root 'src\Maus.Core\Catalog\m09-gpu-drivers.json'
    $catalog = Get-Content -Raw -Encoding UTF8 $catalogFile
    if ($catalog -match '"checkedOn"\s*:\s*"(\d{4}-\d{2}-\d{2})"') {
        $checked = [datetime]::ParseExact($Matches[1], 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
        $maxAge = 45
        if ($catalog -match '"catalogMaxAgeDays"\s*:\s*(\d+)') { $maxAge = [int]$Matches[1] }
        $age = [int]((Get-Date).Date - $checked.Date).TotalDays
        $when = $checked.ToString('dd/MM/yyyy')
        if ($age -lt 0) { Add-Result 'ECHEC' "la liste des pilotes porte une date de relecture dans le futur ($when)" }
        elseif ($age -gt $maxAge) { Add-Result 'ECHEC' "la liste des pilotes a été relue le $when, il y a $age jours : au-delà de $maxAge jours, MAUS ne dit plus « à jour »" }
        elseif ($beforePage -and $age -ne 0) { Add-Result 'ECHEC' "la liste des pilotes a été relue le $when : la relire le jour de la publication (docs/entretien.md)" }
        else { Add-Result 'OK' "liste des pilotes relue le $when" }
    }
    else { Add-Result 'INDETERMINE' 'la date de relecture des pilotes (checkedOn) n''a pas pu être lue' }
}
finally {
    if ($temp -and (Test-Path $temp)) { Remove-Item -Recurse -Force $temp -ErrorAction SilentlyContinue }
}

''
if ($script:failed.Count -gt 0) {
    "ÉCHEC : $($script:failed.Count) contrôle(s) en échec, $($script:unknown.Count) indéterminé(s), $($script:ok) réussi(s)."
    exit 1
}
if ($script:unknown.Count -gt 0) {
    "NON CONCLUANT : aucun échec, mais $($script:unknown.Count) contrôle(s) indéterminé(s) ($($script:ok) réussi(s)). Ne pas publier sans les avoir faits à la main."
    exit 2
}
"TOUT EST OK : $($script:ok) contrôle(s) réussi(s)."
exit 0
